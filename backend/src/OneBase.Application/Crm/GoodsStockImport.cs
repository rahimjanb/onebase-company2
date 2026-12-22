using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.DataManager;
using OneBase.Application.Field;
using OneBase.Application.Finance;
using OneBase.Application.Procurement;
using OneBase.Domain.Audit;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;

namespace OneBase.Application.Crm;

/// <summary>
/// Остатки склада из файла (ведомость 1С по счёту товаров), пока 1С не подключена. Номенклатура и остатки пишутся в те же таблицы, что
/// и данные 1С (onec.Items, onec.Balances), но с источником «file»: финансовые отчёты, платёжный календарь и служба 1С их не видят, «Товары»
/// берут их, только пока из 1С не пришло ни одного остатка склада. Как только остатки придут из 1С, файл не учитывается — двойного счёта нет.
/// </summary>
public static class GoodsStockFile
{
    /// <summary>Источник записей (SourceSystem): не «1C».</summary>
    public const string Source = "file";

    public const string Organization = "file";
    public const string ItemPrefix = "file:";
    public const string GroupPrefix = "file-group:";

    /// <summary>Счёт, если в файле его нет: товары (ведомость по счёту 2910).</summary>
    public const string DefaultAccount = "2910";

    /// <summary>
    /// Остатки склада уже приходят из 1С: есть ведомость 1С по товару на счетах 29xx / 10xx или проводки 1С по таким товарам. Тогда остатки
    /// из файла не учитываются.
    /// </summary>
    public static async Task<bool> From1CAsync(IAppDbContext db, CancellationToken ct) =>
        await db.OneCBalances.AnyAsync(b => b.SourceSystem == OneCEntityTypes.SourceSystem && !b.IsDeleted && b.ItemId != null
                                            && (b.Account.StartsWith("29") || b.Account.StartsWith("10")), ct)
        || await db.OneCEntries.AnyAsync(e => e.SourceSystem == OneCEntityTypes.SourceSystem && !e.IsDeleted && e.Active
                                              && ((e.DebitItemId != null && (e.DebitAccount.StartsWith("29") || e.DebitAccount.StartsWith("10")))
                                                  || (e.CreditItemId != null && (e.CreditAccount.StartsWith("29") || e.CreditAccount.StartsWith("10")))), ct);

    /// <summary>Ключ товара из файла: группа, артикул и название без регистра и лишних знаков — тот же товар в следующем файле получит тот же ключ.</summary>
    public static string ItemKey(string? group, string? article, string name) =>
        ItemPrefix + OneCFormat.Sha256($"{TableImport.Norm(group)}|{TableImport.Norm(article)}|{TableImport.Norm(name)}")[..24];

    public static string GroupKey(string group) => GroupPrefix + OneCFormat.Sha256(TableImport.Norm(group))[..24];
}

public sealed partial class GoodsImportService
{
    private const int MaxStockRows = 50_000;

    private static readonly TableImport.Column[] StockColumns = TableImport.Columns(
        ("name", "Номенклатура", ["номенклатура", "наименование", "наименование товара", "товар", "название", "позиция"]),
        ("article", "Артикул", ["артикул", "номенклатура артикул", "арт", "каталожный номер", "part number"]),
        ("group", "Группа", ["группа", "входит в", "номенклатура входит в", "группа номенклатуры", "родитель", "папка"]),
        ("account", "Счёт", ["счет", "счет учета", "субсчет"]),
        ("unit", "Единица", ["ед", "ед изм", "единица", "единица измерения"]),
        ("qty", "Количество", ["количество", "кол во", "кол", "остаток", "остаток количество", "количество на конец", "кол во на конец", "конечный остаток"]),
        ("amount", "Сумма", ["сумма", "сумма бу", "стоимость", "себестоимость", "остаток сумма", "сумма на конец", "сальдо на конец"]));

    /// <summary>
    /// Загрузка остатков склада из таблицы (Excel, CSV): дата — из заголовка над таблицей («Остатки на 22.12.2026» или «Оборотно-сальдовая
    /// ведомость … за 01.01.2025 - 22.12.2026»), столбцы «Номенклатура», «Количество», «Сумма» и любые из «Артикул», «Группа», «Счёт» (по
    /// умолчанию 2910; только счета товаров 29xx и материалов 10xx), «Единица». Файл — остатки на дату целиком: остатки того же месяца
    /// заменяются (товаров, которых нет в файле, на складе больше нет), других месяцев — остаются. Строка с ошибкой — файл не загружается
    /// (неполные остатки хуже никаких). Повторная загрузка того же файла ничего не меняет. dryRun — только проверка.
    /// </summary>
    public async Task<GoodsStockImportResult> ImportStockAsync(GoodsContext ctx, Stream content, string fileName, CancellationToken ct, bool dryRun = false)
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Загрузить остатки может сотрудник с правом вести товары.");
        }

        if (await GoodsStockFile.From1CAsync(db, ct))
        {
            throw new FieldValidationException("Остатки склада уже приходят из 1С — загрузка из файла не нужна: её остатки не учитывались бы.");
        }

        ReportDocument document;
        try
        {
            document = reader.Read(content, fileName, MaxStockRows);
        }
        catch (NotSupportedException e)
        {
            throw new FieldValidationException(e.Message);
        }

        var table = TableImport.Find(document, StockColumns, found => found.ContainsKey("name") && found.ContainsKey("qty") && found.ContainsKey("amount"))
                    ?? throw new FieldValidationException(
                        "Не найдена строка заголовков: нужны столбцы «Номенклатура», «Количество» и «Сумма» (остаток на конец), можно ещё «Артикул», «Группа», " +
                        "«Счёт», «Единица». Ведомость 1С с вложенными строками (товар → артикул → группа) сначала сведите в такую таблицу.");

        if (table.Sheet.Truncated)
        {
            throw new FieldValidationException($"На листе больше {MaxStockRows:N0} строк — разделите файл: часть остатков не прочиталась бы.");
        }

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(5));
        var date = StockDate(table)
                   ?? throw new FieldValidationException(
                       "Не найдена дата остатков: над таблицей нужна строка «Остатки на ДД.ММ.ГГГГ» (или заголовок ведомости 1С «… за 01.01.2025 - 22.12.2026»).");
        if (date > today)
        {
            throw new FieldValidationException($"Дата остатков {date:dd.MM.yyyy} позже сегодняшней.");
        }

        if (date.Year < 2000)
        {
            throw new FieldValidationException($"Дата остатков {date:dd.MM.yyyy} — проверьте заголовок файла.");
        }

        var errors = new List<string>();
        var errorCount = 0;
        var lines = new Dictionary<(string Account, string Item), StockLine>();
        var groups = new Dictionary<string, string>();
        var (rows, zero, merged) = (0, 0, 0);
        for (var r = table.Header + 1; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            string? Cell(string field)
            {
                if (!table.Columns.TryGetValue(field, out var c) || c >= row.Count)
                {
                    return null;
                }

                var text = row[c].Trim();
                return text.Length == 0 ? null : text;
            }

            var (name, article, group, account, unit, qtyText, amountText) =
                (Cell("name"), Cell("article"), Cell("group"), Cell("account"), Cell("unit"), Cell("qty"), Cell("amount"));
            if (name is null && article is null && qtyText is null && amountText is null)
            {
                continue;
            }

            var line = r + 1;
            var norm = TableImport.Norm(name);
            if (norm.StartsWith("итого", StringComparison.Ordinal) || norm.StartsWith("всего", StringComparison.Ordinal))
            {
                continue;
            }

            rows++;
            if (name is null)
            {
                Error(line, "нет названия товара.");
                continue;
            }

            if (Regex.IsMatch(norm, @"^\d{2,4}$") && FinanceChart.Is(norm, CrmService.StockAccounts))
            {
                Error(line, $"«{name}» — похоже на строку итога по счёту, а не товар: уберите её.");
                continue;
            }

            account = account is null ? GoodsStockFile.DefaultAccount : account.Replace(" ", "").Replace(".", "");
            if (!Regex.IsMatch(account, @"^\d{2,8}$") || !FinanceChart.Is(account, CrmService.StockAccounts))
            {
                Error(line, $"счёт «{account}» — не счёт товаров (29xx) или материалов (10xx).");
                continue;
            }

            var qty = Signed(qtyText, "Количество", line, 1_000_000_000_000m);
            var amount = Signed(amountText, "Сумма", line, 1_000_000_000_000_000m);
            if (qty is null || amount is null)
            {
                continue;
            }

            if (qty == 0 && amount == 0)
            {
                zero++;
                continue;
            }

            name = Cut(name, 300);
            article = article is null ? null : Cut(article, 100);
            group = group is null ? null : Cut(group, 300);
            var item = GoodsStockFile.ItemKey(group, article, name);
            if (group is not null)
            {
                groups.TryAdd(GoodsStockFile.GroupKey(group), group);
            }

            if (lines.TryGetValue((account, item), out var same))
            {
                same.Qty += qty.Value;
                same.Amount += amount.Value;
                merged++;
                continue;
            }

            lines[(account, item)] = new StockLine(account, item, name, article, group is null ? null : GoodsStockFile.GroupKey(group),
                unit is null ? null : Cut(unit, 30)) { Qty = qty.Value, Amount = amount.Value };
        }

        if (!dryRun && errorCount > 0)
        {
            throw new FieldValidationException($"В файле ошибки ({errorCount}) — остатки не загружены. Исправьте файл и загрузите снова.");
        }

        if (!dryRun && lines.Count == 0)
        {
            throw new FieldValidationException("В файле нет строк с остатком — загружать нечего.");
        }

        await using var tx = await db.LockedTransactionAsync([OneCImportService.LockKey], ct);
        if (await GoodsStockFile.From1CAsync(db, ct))
        {
            throw new FieldValidationException("Остатки склада уже приходят из 1С — загрузка из файла не нужна: её остатки не учитывались бы.");
        }

        var now = clock.GetUtcNow();
        var (src, org) = (GoodsStockFile.Source, GoodsStockFile.Organization);

        // Номенклатура: группы, затем товары; изменилось название, артикул, единица или группа — обновляется, была удалена — восстанавливается.
        var ids = lines.Values.Select(l => l.Item).Concat(groups.Keys).Distinct().ToList();
        var items = await db.OneCItems.Where(i => i.SourceSystem == src && i.SourceOrganizationId == org && ids.Contains(i.SourceEntityId))
            .ToDictionaryAsync(i => i.SourceEntityId, ct);
        var newItems = 0;
        void Upsert(string id, string itemName, string? itemArticle, string? itemUnit, string? parent, bool isGroup, string kind)
        {
            var hash = OneCFormat.Hash(new { itemName, itemArticle, itemUnit, parent, isGroup, kind });
            if (items.TryGetValue(id, out var existing))
            {
                if (existing.ContentHash == hash && !existing.IsDeleted)
                {
                    return;
                }

                (existing.Name, existing.Article, existing.Unit, existing.ParentSourceId, existing.IsGroup, existing.Kind) = (itemName, itemArticle, itemUnit, parent, isGroup, kind);
                (existing.IsDeleted, existing.DeletedAt, existing.ContentHash, existing.UpdatedAt) = (false, null, hash, now);
                return;
            }

            var created = new OneCItem
            {
                SourceSystem = src, SourceOrganizationId = org, SourceEntityType = OneCEntityTypes.Item, SourceEntityId = id, Name = itemName, Article = itemArticle,
                Unit = itemUnit, ParentSourceId = parent, IsGroup = isGroup, Kind = kind, ImportedAt = now, UpdatedAt = now, ContentHash = hash,
            };
            db.OneCItems.Add(created);
            items[id] = created;
            if (!isGroup)
            {
                newItems++;
            }
        }

        foreach (var (key, groupName) in groups)
        {
            Upsert(key, groupName, null, null, null, true, "other");
        }

        foreach (var l in lines.Values.GroupBy(l => l.Item).Select(g => g.First()))
        {
            Upsert(l.Item, l.Name, l.Article, l.Unit, l.Group, false, FinanceChart.Is(l.Account, FinanceChart.Materials) ? "material" : "goods");
        }

        // Остатки месяца файла: та же строка — не трогается, изменилась — обновляется, нет в файле — удаляется (на складе её больше нет).
        var period = OneCFormat.MonthStart(date);
        var at = OneCFormat.DayStart(date);
        var balances = await db.OneCBalances.Where(b => b.SourceSystem == src && b.SourceOrganizationId == org && b.Period == period).ToListAsync(ct);
        var replaces = balances.Where(b => !b.IsDeleted && b.SourceUpdatedAt is not null).Select(b => (DateTimeOffset?)b.SourceUpdatedAt).Max() is { } was
            ? OneCFormat.LocalDate(was)
            : (DateOnly?)null;
        var map = balances.ToDictionary(b => b.SourceEntityId);
        var keep = new HashSet<string>();
        var (created, updated, unchanged, removed) = (0, 0, 0, 0);
        foreach (var l in lines.Values)
        {
            var key = $"{period:yyyy-MM}|{l.Account}|{l.Item}";
            keep.Add(key);
            var (qty, amount) = (Math.Round(l.Qty, 3), Math.Round(l.Amount, 2));
            var hash = OneCFormat.Hash(new { date, l.Account, l.Item, qty, amount });
            if (!map.TryGetValue(key, out var b))
            {
                b = new OneCBalance
                {
                    SourceSystem = src, SourceOrganizationId = org, SourceEntityType = OneCEntityTypes.Balance, SourceEntityId = key, Account = l.Account,
                    ImportedAt = now,
                };
                db.OneCBalances.Add(b);
                created++;
            }
            else if (b.ContentHash == hash && !b.IsDeleted)
            {
                unchanged++;
                continue;
            }
            else
            {
                updated++;
            }

            b.Period = period;
            b.ItemId = l.Item;
            b.Subconto = JsonSerializer.Serialize(new[] { new ImportSubconto { Index = 1, Type = "Номенклатура", Id = l.Item, Name = l.Name } }, OneCFormat.Json);
            (b.ClosingDebit, b.ClosingCredit) = amount >= 0 ? (amount, 0m) : (0m, -amount);
            (b.ClosingQuantityDebit, b.ClosingQuantityCredit) = qty >= 0 ? (qty, 0m) : (0m, -qty);
            (b.SourceUpdatedAt, b.IsDeleted, b.DeletedAt, b.ContentHash, b.UpdatedAt) = (at, false, null, hash, now);
        }

        foreach (var gone in balances.Where(b => !b.IsDeleted && !keep.Contains(b.SourceEntityId)))
        {
            (gone.IsDeleted, gone.DeletedAt, gone.UpdatedAt) = (true, now, now);
            removed++;
        }

        var (totalQty, totalAmount) = (lines.Values.Sum(l => Math.Round(l.Qty, 3)), lines.Values.Sum(l => Math.Round(l.Amount, 2)));
        if (dryRun)
        {
            db.ChangeTracker.Clear();
        }
        else
        {
            db.AuditLogs.Add(new AuditLog
            {
                ActorType = ActorType.User,
                ActorId = ctx.UserId.ToString(),
                Action = "goods.stock.import",
                EntityType = "goods.stock",
                EntityId = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Data = JsonSerializer.Serialize(new
                {
                    file = fileName, date, rows, positions = lines.Count, quantity = totalQty, amount = totalAmount, created, updated, unchanged, removed, newItems,
                }),
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return new GoodsStockImportResult(dryRun, table.Sheet.Name, TableImport.Mapped(StockColumns, table), date, rows, lines.Count, zero, merged, totalQty, totalAmount,
            newItems, created, updated, unchanged, removed, replaces == date ? null : replaces, errors);

        decimal? Signed(string? text, string label, int line, decimal limit)
        {
            if (text is null)
            {
                return 0;
            }

            var n = DataValues.ParseNumber(text.Replace('(', '-').Replace(")", ""), out var ok);
            if (!ok || n is null || Math.Abs(n.Value) >= limit)
            {
                Error(line, $"{label}: «{text}» — не число.");
                return null;
            }

            return n.Value;
        }

        void Error(int line, string text)
        {
            errorCount++;
            if (errors.Count < MaxMessages)
            {
                errors.Add($"Строка {line}: {text}");
            }
            else if (errors.Count == MaxMessages)
            {
                errors.Add("Ошибок больше — показаны первые.");
            }
        }

        static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
    }

    /// <summary>
    /// Дата остатков — из строк над заголовком: сначала строка со словами «остатки», «ведомость» или «сальдо» (последняя дата в ней —
    /// конец периода ведомости), иначе первая строка с датой. «22.12.2026» или «2026-12-22» (дата из ячейки Excel).
    /// </summary>
    private static DateOnly? StockDate(TableImport.Table table)
    {
        var cells = table.Rows.Take(table.Header).SelectMany(r => r).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        var marked = cells.FirstOrDefault(c => TableImport.Norm(c) is var n && (n.Contains("остат") || n.Contains("ведомост") || n.Contains("сальдо")) && LastDate(c) is not null);
        return LastDate(marked ?? cells.FirstOrDefault(c => LastDate(c) is not null));

        static DateOnly? LastDate(string? text)
        {
            if (text is null)
            {
                return null;
            }

            DateOnly? last = null;
            foreach (Match m in Regex.Matches(text, @"\b(\d{1,2})\.(\d{1,2})\.(\d{4})\b|\b(\d{4})-(\d{2})-(\d{2})\b"))
            {
                var (d, mo, y) = m.Groups[1].Success
                    ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value))
                    : (int.Parse(m.Groups[6].Value), int.Parse(m.Groups[5].Value), int.Parse(m.Groups[4].Value));
                if (mo is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, mo))
                {
                    last = new DateOnly(y, mo, d);
                }
            }

            return last;
        }
    }

    private sealed record StockLine(string Account, string Item, string Name, string? Article, string? Group, string? Unit)
    {
        public decimal Qty { get; set; }
        public decimal Amount { get; set; }
    }
}
