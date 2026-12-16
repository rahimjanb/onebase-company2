using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Crm;

/// <summary>
/// Склад из листа «СТОК» (остатки по ОСВ 1С на дату в заголовке): позиции и начальный остаток на складе по умолчанию. Остаток = по листу минус
/// продажи из журналов таблицы после даты ОСВ (кроме списанных вручную — они перечислены в шапке листа). «Не списано в 1С» — физически
/// товара нет, не переносится. Начальный остаток вводится один раз; дальше склад ведётся в OneBase, повторная загрузка только сравнивает.
/// </summary>
internal sealed partial class SheetsImportSession
{
    private const string StockSheet = "СТОК";

    private sealed class StockRow
    {
        public required string Name { get; init; }
        public required string Category { get; init; }
        public required string Group { get; init; }
        public required string Unit { get; init; }
        public required int Row { get; init; }
        public decimal Quantity { get; set; }
        public decimal Amount { get; set; }
        public decimal SoldAfter { get; set; }
        public string? Sku { get; set; }
    }

    public async Task ReadStockAsync(ReportDocument doc, IProcurementNumbers numbers, string fileName, CancellationToken ct)
    {
        var section = Open("stock", "Склад: позиции и начальный остаток (лист «СТОК»)", StockSheet);
        if (SheetGrid.Find(doc, StockSheet, "Категория") is not { HeaderRow: > 0 } g)
        {
            return;
        }

        var head = Enumerable.Range(1, g.HeaderRow - 1).Select(r => g.Cell(r, 0)).Where(t => t.Length > 0).ToList();
        var stockDate = head.Select(t => Regex.Match(t, @"на (\d{2}\.\d{2}\.\d{4})")).Where(m => m.Success)
            .Select(m => (DateOnly?)DateOnly.ParseExact(m.Groups[1].Value, "dd.MM.yyyy", CultureInfo.InvariantCulture)).FirstOrDefault();
        foreach (var text in head.Skip(1))
        {
            Notes.Add(new SheetsImportIssue(g.Name, 0, $"Шапка листа: {Text(text, 700)}"));
        }

        if (stockDate is null)
        {
            Errors.Add(new SheetsImportIssue(g.Name, 1, "В заголовке листа нет даты остатков («… на ДД.ММ.ГГГГ») — склад не загружен: без даты не вычесть продажи после неё."));
            return;
        }

        int category = g.Col("Категория"), group = g.Col("Группа 1С"), name = g.Col("Номенклатура"), qty = g.Col("Остаток"), sum = g.Col("Сумма остатка");
        var rows = new Dictionary<string, StockRow>(StringComparer.Ordinal);
        foreach (var row in g.DataRows())
        {
            var title = g.Cell(row, name);
            if (title.Length == 0)
            {
                continue;
            }

            section.Rows++;
            var cat = g.Cell(row, category);
            if (TableImport.Norm(cat).StartsWith("не списано", StringComparison.Ordinal))
            {
                section.Skipped++;
                Notes.Add(new SheetsImportIssue(g.Name, row, $"«{Text(title, 80)}»: категория «{cat}» — товара на складе нет (продан, в 1С не списан), остаток не переносится."));
                continue;
            }

            if (Number(g.Cell(row, qty)) is not { } q)
            {
                section.Skipped++;
                Errors.Add(new SheetsImportIssue(g.Name, row, $"«{Text(title, 80)}»: остаток «{g.Cell(row, qty)}» не узнан — строка пропущена."));
                continue;
            }

            var key = TableImport.Norm(title);
            if (rows.TryGetValue(key, out var same))
            {
                // Одна номенклатура 1С в двух строках листа — одна позиция склада.
                same.Quantity += q;
                same.Amount += Number(g.Cell(row, sum)) ?? 0;
                Notes.Add(new SheetsImportIssue(g.Name, row, $"«{Text(title, 80)}» уже есть в строке {same.Row} — остатки сложены."));
                continue;
            }

            rows[key] = new StockRow
            {
                Name = Text(title, 300)!, Category = cat, Group = g.Cell(row, group), Row = row, Quantity = q, Amount = Number(g.Cell(row, sum)) ?? 0,
                Unit = TableImport.Norm(cat).StartsWith("кур", StringComparison.Ordinal) ? "кг" : "шт",
            };
        }

        ProductsFound = rows.Count;
        SubtractLaterSales(doc, g, head, stockDate.Value, rows.Values.ToList());
        SkuFromPlans(doc, rows.Values.ToList());

        Guid warehouseId;
        try
        {
            warehouseId = await stock.DefaultWarehouseIdAsync(ct);
            var warehouse = await db.ProcurementWarehouses.AsNoTracking().FirstAsync(w => w.Id == warehouseId, ct);
            ProcurementStockLedger.CheckOwner(warehouse, ProcurementWarehouseUse.Manual);
        }
        catch (FieldConflictException e)
        {
            Errors.Add(new SheetsImportIssue(g.Name, 0, $"Начальный остаток не вводится: {e.Message}"));
            return;
        }

        var items = await db.ProcurementItems.ToListAsync(ct);
        var byName = items.GroupBy(i => TableImport.Norm(i.Name)).ToDictionary(x => x.Key, x => x.ToList());
        var skus = items.Select(i => i.Sku.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var categories = await db.ProcurementCategories.ToListAsync(ct);
        var balances = await db.ProcurementStockBalances.Where(b => b.WarehouseId == warehouseId).ToDictionaryAsync(b => b.ItemId, ct);
        ProcurementStockDocument? document = null;
        foreach (var (key, r) in rows.OrderBy(x => x.Value.Row))
        {
            var line = new Line<StockRow>(r.Row, "item|" + key, SheetGrid.Hash(r.Name, r.Category, r.Group, r.Unit), r);
            var (_, itemLink) = Match(g.Name, Entities.Item, line, []);
            var item = itemLink is not null ? items.FirstOrDefault(i => i.Id == itemLink.EntityId) : null;
            var isNew = false;
            var known = item is not null;
            if (item is null)
            {
                item = byName.GetValueOrDefault(key) is [var single] ? single : null;
                if (item is null)
                {
                    isNew = true;
                    var sku = r.Sku is { } s && skus.Add(s.ToLowerInvariant()) ? s : null;
                    item = new ProcurementItem
                    {
                        Sku = sku ?? (apply ? await numbers.NextAsync(ProcurementPurchaseService.SkuPrefix, ct) : "(новый)"),
                        Name = r.Name,
                        CategoryId = StockCategory(categories, r.Category),
                        UnitCode = r.Unit,
                        Description = Text(Lines(("Категория в таблице", r.Category), ("Группа 1С", r.Group)) ?? "", 1000),
                    };
                    items.Add(item);
                    if (apply)
                    {
                        db.ProcurementItems.Add(item);
                    }
                }

                if (itemLink is null)
                {
                    Link(g.Name, line.Key, line.Row, Entities.Item, item.Id, line.Hash);
                }
            }
            else
            {
                Relink(itemLink!, line);
            }

            if (item.UnitCode != r.Unit)
            {
                Warnings.Add(new SheetsImportIssue(g.Name, r.Row, $"«{Text(r.Name, 80)}»: в OneBase позиция в «{item.UnitCode}», в листе — «{r.Unit}»; остаток не вводится, проверьте единицу."));
                StockLines.Add(new SheetsImportStockLine(r.Name, r.Category, r.Unit, r.Quantity, r.SoldAfter, 0, null, "Другая единица в OneBase — не введён"));
                section.Skipped++;
                continue;
            }

            var opening = r.Quantity - r.SoldAfter;
            decimal? cost = r.Quantity > 0 && r.Amount > 0 ? Math.Round(r.Amount / r.Quantity, 4) : null;
            var stockLine = new Line<StockRow>(r.Row, "opening|" + key, SheetGrid.Hash(Invariant(opening)), r);
            var (_, stockLink) = Match(g.Name, Entities.Stock, stockLine, []);
            var onHand = balances.GetValueOrDefault(item.Id)?.OnHand ?? 0;
            string action;
            if (stockLink is not null)
            {
                action = onHand == opening ? "Введён раньше, совпадает" : $"Введён раньше; сейчас в OneBase {SheetGrid.Qty(onHand)} — склад ведётся в OneBase, не меняется";
                section.Same++;
            }
            else if (!isNew && onHand != 0)
            {
                action = $"В OneBase уже есть остаток {SheetGrid.Qty(onHand)} — не введён";
                section.Matched++;
                Warnings.Add(new SheetsImportIssue(g.Name, r.Row, $"«{Text(r.Name, 80)}»: на складе OneBase уже {SheetGrid.Qty(onHand)} {r.Unit} — начальный остаток из таблицы ({SheetGrid.Qty(opening)}) не введён, сверьте вручную."));
            }
            else if (opening <= 0)
            {
                action = opening < 0 ? "Продано больше остатка — не введён" : "Остаток 0";
                Count(section, known, isNew);
                if (opening < 0)
                {
                    Warnings.Add(new SheetsImportIssue(g.Name, r.Row, $"«{Text(r.Name, 80)}»: по ОСВ {SheetGrid.Qty(r.Quantity)}, продано после {Fmt(stockDate.Value)} — {SheetGrid.Qty(r.SoldAfter)}: остаток отрицательный, не введён. Проверьте продажи и приход."));
                }
            }
            else
            {
                action = "Будет введён";
                Count(section, known, isNew);
                if (apply)
                {
                    if (document is null)
                    {
                        document = await stock.DocumentAsync(ProcurementStockDocumentKind.Receipt, warehouseId, ctx.UserId, ct);
                        document.Reference = Text($"Начальный остаток: ОСВ 1С на {Fmt(stockDate.Value)}", 200);
                        document.Comment = Text($"Загрузка из таблицы «{fileName}», лист «{StockSheet}»: остаток по ОСВ минус продажи из журналов таблицы после {Fmt(stockDate.Value)}.", 1000);
                        document.PostedAt = now;
                    }

                    var balance = balances.GetValueOrDefault(item.Id);
                    if (balance is null)
                    {
                        balance = new ProcurementStockBalance { WarehouseId = warehouseId, ItemId = item.Id };
                        db.ProcurementStockBalances.Add(balance);
                        balances[item.Id] = balance;
                    }

                    var movement = stock.Move(document, balance, ProcurementMovementKind.Receipt, opening, r.Name, cost);
                    Link(g.Name, stockLine.Key, stockLine.Row, Entities.Stock, movement.Id, stockLine.Hash);
                    action = "Введён";
                }
            }

            StockLines.Add(new SheetsImportStockLine(r.Name, r.Category, r.Unit, r.Quantity, r.SoldAfter, Math.Max(0, opening), cost, action));
        }
    }

    /// <summary>
    /// Продажи из журналов таблицы после даты ОСВ: клипсы — по столбцу «Как искать в листе СТОК» плана закупок клипс, курица — единственная
    /// позиция категории «Курица». Записанные в шапке листа как списанные вручную (дата — клиент) уже учтены в остатке.
    /// </summary>
    private void SubtractLaterSales(ReportDocument doc, SheetGrid g, List<string> head, DateOnly stockDate, List<StockRow> rows)
    {
        var writtenOff = new HashSet<(int Month, int Day, string Client)>();
        foreach (Match m in Regex.Matches(string.Join(" ", head), @"(\d{1,2})\.(\d{2})\s*[—–-]\s*([^,;(]+)"))
        {
            writtenOff.Add((int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value), TableImport.Norm(m.Groups[3].Value)));
        }

        bool WrittenOff(DateOnly day, string client) => writtenOff.Contains((day.Month, day.Day, TableImport.Norm(client)));

        var clipSearch = new Dictionary<string, string>(StringComparer.Ordinal);
        if (SheetGrid.Find(doc, "Клипсы план закупок", "Артикул") is { HeaderRow: > 0 } plan)
        {
            int a = plan.Col("Артикул"), s = plan.Col("Как искать в листе СТОК");
            foreach (var row in plan.DataRows())
            {
                if (plan.Cell(row, a) is { Length: > 0 } article && plan.Cell(row, s) is { Length: > 0 } search)
                {
                    clipSearch.TryAdd(TableImport.Norm(article), TableImport.Norm(search));
                }
            }
        }

        List<StockRow> Find(string search) => rows.Where(r => $" {TableImport.Norm(r.Name)} ".Contains($" {search} ", StringComparison.Ordinal)).ToList();

        void Later(string sheet, string firstTitle, string dateTitle, string clientTitle, string articleTitle, string qtyTitle, Func<string, List<StockRow>?> map)
        {
            if (SheetGrid.Find(doc, sheet, firstTitle) is not { HeaderRow: > 0 } s)
            {
                return;
            }

            int d = s.Col(dateTitle), c = s.Col(clientTitle), a = s.Col(articleTitle), q = s.Col(qtyTitle);
            foreach (var row in s.DataRows())
            {
                var n = Number(s.Cell(row, q));
                if (Date(s.Cell(row, d)) is not { } day || day <= stockDate || n is not > 0)
                {
                    continue;
                }

                var client = s.Cell(row, c);
                var article = s.Cell(row, a);
                if (WrittenOff(day, client))
                {
                    Notes.Add(new SheetsImportIssue(s.Name, row, $"Продажа {Fmt(day)} «{client}» ({Text(article, 60)}) после ОСВ уже списана вручную в листе «{StockSheet}» — из остатка не вычитается повторно."));
                    continue;
                }

                var found = map(article);
                if (found is [var one])
                {
                    one.SoldAfter += n!.Value;
                    Notes.Add(new SheetsImportIssue(s.Name, row, $"Продажа {Fmt(day)} «{client}»: {SheetGrid.Qty(n.Value)} {one.Unit} «{Text(article, 60)}» после ОСВ — вычтено из остатка «{Text(one.Name, 60)}»."));
                }
                else
                {
                    Warnings.Add(new SheetsImportIssue(s.Name, row, found is null or []
                        ? $"Продажа {Fmt(day)} «{client}» ({Text(article, 60)}, {SheetGrid.Qty(n!.Value)}) после ОСВ: позиция в листе «{StockSheet}» не найдена — из остатка не вычтена, проверьте остаток вручную."
                        : $"Продажа {Fmt(day)} «{client}» ({Text(article, 60)}) после ОСВ подходит к нескольким позициям листа «{StockSheet}» ({string.Join(", ", found.Select(f => $"«{Text(f.Name, 40)}»"))}) — из остатка не вычтена, проверьте вручную."));
                }
            }
        }

        Later("Клипсы продажи", "Дата", "Дата", "Клиент", "Артикул", "Кол-во", article => clipSearch.TryGetValue(TableImport.Norm(article), out var search) ? Find(search) : null);
        Later("Запчасти продажи", "Дата", "Дата", "Клиент", "Наименование", "Кол-во", _ => null);
        var chicken = rows.Where(r => r.Unit == "кг").ToList();
        Later("Курица продажи", "Дата отгрузки", "Дата отгрузки", "Клиент", "Продукт", "Кол-во", _ => chicken);
    }

    private static void Count(Section section, bool known, bool isNew)
    {
        if (known)
        {
            section.Same++;
        }
        else if (isNew)
        {
            section.New++;
        }
        else
        {
            section.Matched++;
        }
    }

    /// <summary>Артикул позиции из планов закупок: клипсы — «Артикул (как в журнале продаж)», запчасти — артикул поставщика по «Названию в 1С».</summary>
    private static void SkuFromPlans(ReportDocument doc, List<StockRow> rows)
    {
        var byName = rows.ToDictionary(r => TableImport.Norm(r.Name), StringComparer.Ordinal);
        if (SheetGrid.Find(doc, "Клипсы план закупок", "Артикул") is { HeaderRow: > 0 } clips)
        {
            int a = clips.Col("Артикул"), s = clips.Col("Как искать в листе СТОК");
            foreach (var row in clips.DataRows())
            {
                var search = TableImport.Norm(clips.Cell(row, s));
                var hits = search.Length == 0 ? [] : rows.Where(r => $" {TableImport.Norm(r.Name)} ".Contains($" {search} ", StringComparison.Ordinal)).ToList();
                if (hits is [var one] && one.Sku is null && clips.Cell(row, a) is { Length: > 0 and <= 64 } sku)
                {
                    one.Sku = sku;
                }
            }
        }

        if (SheetGrid.Find(doc, "Запчасти план закупок", "Артикул поставщика") is { HeaderRow: > 0 } parts)
        {
            int a = parts.Col("Артикул поставщика"), n = parts.Col("Название в 1С");
            var found = new Dictionary<StockRow, HashSet<string>>();
            foreach (var row in parts.DataRows())
            {
                if (parts.Cell(row, a) is not { Length: > 0 and <= 64 } sku)
                {
                    continue;
                }

                foreach (var name in parts.Cell(row, n).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (byName.TryGetValue(TableImport.Norm(name), out var r))
                    {
                        (found.TryGetValue(r, out var set) ? set : found[r] = []).Add(sku);
                    }
                }
            }

            foreach (var (r, set) in found.Where(x => x.Value.Count == 1 && x.Key.Sku is null))
            {
                r.Sku = set.First();
            }
        }
    }

    /// <summary>Категория снабжения: с тем же названием; «Запчасти …» — «Запасные части»; нет — заводится с названием из листа.</summary>
    private Guid StockCategory(List<ProcurementCategory> categories, string name)
    {
        var key = TableImport.Norm(name);
        var target = key.StartsWith("запчаст", StringComparison.Ordinal) ? "запасные части" : key.Length == 0 ? "прочее" : key;
        if (categories.FirstOrDefault(c => TableImport.Norm(c.Name) == target) is { } found)
        {
            return found.Id;
        }

        var category = new ProcurementCategory
        {
            Name = key.Length == 0 ? "Прочее" : Text(name, 200)!,
            SortOrder = categories.Count == 0 ? 0 : categories.Max(c => c.SortOrder) + 1,
        };
        categories.Add(category);
        if (apply)
        {
            db.ProcurementCategories.Add(category);
        }

        Notes.Add(new SheetsImportIssue(StockSheet, 0, $"Новая категория снабжения «{category.Name}» (как в листе «{StockSheet}»)."));
        return category.Id;
    }
}
