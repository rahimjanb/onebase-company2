using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.DataManager;
using OneBase.Application.Field;
using OneBase.Application.Finance;
using OneBase.Application.Procurement;
using OneBase.Domain.Audit;
using OneBase.Domain.Crm;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;

namespace OneBase.Application.Crm;

public sealed partial class GoodsImportService
{
    private const int MaxSalesRows = 100_000;

    private static readonly TableImport.Column[] SalesColumns = TableImport.Columns(
        ("date", "Дата", ["дата", "дата документа", "дата продажи", "дата реализации", "дата отгрузки", "период"]),
        ("number", "Документ", ["номер", "номер документа", "№ документа", "№", "документ", "регистратор"]),
        ("customer", "Покупатель", ["покупатель", "контрагент", "клиент", "заказчик"]),
        ("code", "Код", ["код", "код 1с", "код номенклатуры", "код товара"]),
        ("article", "Артикул", ["артикул", "номенклатура артикул", "арт", "каталожный номер", "part number"]),
        ("name", "Номенклатура", ["номенклатура", "наименование", "наименование товара", "товар", "название", "позиция"]),
        ("group", "Группа", ["группа", "группа номенклатуры", "номенклатура входит в", "входит в", "родитель", "папка"]),
        ("unit", "Единица", ["ед", "ед изм", "единица", "единица измерения"]),
        ("qty", "Количество", ["количество", "кол во", "кол", "продано", "продано количество", "отгружено", "количество продано"]),
        ("revenue", "Сумма", ["сумма", "сумма продажи", "сумма реализации", "выручка", "сумма с ндс", "сумма без ндс", "стоимость", "сумма сум"]));

    /// <summary>
    /// Продажи из файла (журнал продаж или отчёт «Продажи» из 1С в Excel), пока продаж из 1С нет: столбцы «Дата», «Количество» и товар
    /// («Код», «Артикул» или «Номенклатура»), можно ещё «Сумма» (выручка, сум), «Документ», «Покупатель», «Группа», «Единица». Возврат —
    /// количество с минусом. Товар ищется по коду, артикулу, названию (только если найден ровно один); не найден — добавляется в номенклатуру
    /// файла, как в остатках из файла (если остатки уже из 1С — это ошибка: такой товар «Товары» не покажут). Файл заменяет продажи прежних
    /// файлов за свой период (с первой по последнюю дату), другие периоды остаются. Строка с ошибкой — файл не загружается. dryRun — проверка.
    /// </summary>
    public async Task<GoodsSalesImportResult> ImportSalesAsync(GoodsContext ctx, Stream content, string fileName, CancellationToken ct, bool dryRun = false)
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Загрузить продажи может сотрудник с правом вести товары.");
        }

        if (await SalesFrom1CAsync(ct))
        {
            throw new FieldValidationException("Продажи уже приходят из 1С — загрузка из файла не нужна: её продажи не учитывались бы.");
        }

        ReportDocument document;
        try
        {
            document = reader.Read(content, fileName, MaxSalesRows);
        }
        catch (NotSupportedException e)
        {
            throw new FieldValidationException(e.Message);
        }

        var table = TableImport.Find(document, SalesColumns,
                        found => found.ContainsKey("date") && found.ContainsKey("qty") && (found.ContainsKey("name") || found.ContainsKey("code") || found.ContainsKey("article")))
                    ?? throw new FieldValidationException(
                        "Не найдена строка заголовков: нужны столбцы «Дата», «Количество» и товар («Номенклатура», «Код» или «Артикул»), можно ещё «Сумма», " +
                        "«Документ», «Покупатель», «Группа».");
        if (table.Sheet.Truncated)
        {
            throw new FieldValidationException($"На листе больше {MaxSalesRows:N0} строк — разделите файл по периодам: часть продаж не прочиталась бы.");
        }

        var from1C = await GoodsStockFile.From1CAsync(db, ct);
        var catalog = await db.OneCItems.AsNoTracking().Where(i => !i.IsGroup && !i.IsDeleted && (!from1C || i.SourceSystem == OneCEntityTypes.SourceSystem))
            .Select(i => new { i.SourceEntityId, i.Code, i.Article, i.Name }).ToListAsync(ct);
        ILookup<string, string> Index(Func<(string? Code, string? Article, string Name), string?> key) =>
            catalog.Select(i => (Key: TableImport.Norm(key((i.Code, i.Article, i.Name))), i.SourceEntityId)).Where(x => x.Key.Length > 0).Distinct()
                .ToLookup(x => x.Key, x => x.SourceEntityId);
        var byCode = Index(i => i.Code);
        var byArticle = Index(i => i.Article);
        var byName = Index(i => i.Name);

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(5));
        var errors = new List<string>();
        var errorCount = 0;
        var sales = new List<CrmGoodsFileSale>();
        var newItems = new Dictionary<string, (string Name, string? Article, string? Group, string? Unit)>();
        var groups = new Dictionary<string, string>();
        var matched = new HashSet<string>();
        var rows = 0;
        var now = clock.GetUtcNow();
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

            var (dateText, code, article, name, qtyText) = (Cell("date"), Cell("code"), Cell("article"), Cell("name"), Cell("qty"));
            if (dateText is null && code is null && article is null && name is null && qtyText is null)
            {
                continue;
            }

            var norm = TableImport.Norm(name ?? dateText);
            if (norm.StartsWith("итого", StringComparison.Ordinal) || norm.StartsWith("всего", StringComparison.Ordinal))
            {
                continue;
            }

            rows++;
            var line = r + 1;
            var date = CrmImportService.ParseDate(dateText?.Split(' ')[0]) ?? CrmImportService.ParseDate(dateText);
            if (date is null)
            {
                Error(line, $"дата «{dateText}» не распознана.");
                continue;
            }

            if (date > today || date.Value.Year < 2000)
            {
                Error(line, $"дата {date:dd.MM.yyyy} — позже сегодняшней или слишком ранняя.");
                continue;
            }

            var qty = DataValues.ParseNumber(qtyText?.Replace('(', '-').Replace(")", ""), out var qtyOk);
            if (!qtyOk || qty is null || Math.Abs(qty.Value) >= 1_000_000_000m)
            {
                Error(line, $"количество «{qtyText}» — не число.");
                continue;
            }

            if (qty == 0)
            {
                continue;
            }

            decimal? revenue = null;
            if (Cell("revenue") is { } revenueText)
            {
                revenue = DataValues.ParseNumber(revenueText.Replace('(', '-').Replace(")", ""), out var ok);
                if (!ok || revenue is null || Math.Abs(revenue.Value) >= 1_000_000_000_000_000m)
                {
                    Error(line, $"сумма «{revenueText}» — не число.");
                    continue;
                }

                // Возврат с положительной суммой — сумма с тем же знаком, что количество.
                revenue = Math.Round(Math.Sign(qty.Value) * Math.Abs(revenue.Value), 2);
            }

            string? Find(ILookup<string, string> index, string? value) =>
                value is null ? null : index[TableImport.Norm(value)].ToList() is { Count: 1 } one ? one[0] : null;
            var itemId = Find(byCode, code) ?? Find(byArticle, article) ?? Find(byName, name);
            if (itemId is null)
            {
                if (from1C || name is null)
                {
                    Error(line, from1C
                        ? $"товар «{name ?? code ?? article}» не найден в номенклатуре 1С."
                        : $"товар «{code ?? article}» не найден, а названия нет — не добавить.");
                    continue;
                }

                var group = Cut(Cell("group"), 300);
                itemId = GoodsStockFile.ItemKey(group, Cut(article, 100), Cut(name, 300)!);
                if (!newItems.ContainsKey(itemId) && catalog.All(i => i.SourceEntityId != itemId))
                {
                    newItems[itemId] = (Cut(name, 300)!, Cut(article, 100), group is null ? null : GoodsStockFile.GroupKey(group), Cut(Cell("unit"), 30));
                    if (group is not null)
                    {
                        groups.TryAdd(GoodsStockFile.GroupKey(group), group);
                    }
                }
            }
            else
            {
                matched.Add(itemId);
            }

            sales.Add(new CrmGoodsFileSale
            {
                ItemSourceId = itemId, Date = date.Value, Quantity = Math.Round(qty.Value, 3), Revenue = revenue, Number = Cut(Cell("number"), 100),
                Customer = Cut(Cell("customer"), 300), LoadedAt = now, LoadedById = ctx.UserId,
            });
        }

        if (!dryRun && errorCount > 0)
        {
            throw new FieldValidationException($"В файле ошибки ({errorCount}) — продажи не загружены. Исправьте файл и загрузите снова.");
        }

        if (!dryRun && sales.Count == 0)
        {
            throw new FieldValidationException("В файле нет строк с продажами — загружать нечего.");
        }

        DateOnly? from = sales.Count > 0 ? sales.Min(x => x.Date) : null;
        DateOnly? to = sales.Count > 0 ? sales.Max(x => x.Date) : null;
        var replaced = from is null ? 0 : await db.CrmGoodsFileSales.CountAsync(x => x.Date >= from && x.Date <= to, ct);
        var (quantity, amount) = (sales.Sum(x => x.Quantity), sales.Sum(x => x.Revenue ?? 0));
        if (!dryRun)
        {
            await using var tx = await db.LockedTransactionAsync([OneCImportService.LockKey], ct);
            if (await SalesFrom1CAsync(ct))
            {
                throw new FieldValidationException("Продажи уже приходят из 1С — загрузка из файла не нужна: её продажи не учитывались бы.");
            }

            await AddFileItemsAsync(newItems, groups, now, ct);
            await db.CrmGoodsFileSales.Where(x => x.Date >= from && x.Date <= to).ExecuteDeleteAsync(ct);
            db.CrmGoodsFileSales.AddRange(sales);
            db.AuditLogs.Add(new AuditLog
            {
                ActorType = ActorType.User,
                ActorId = ctx.UserId.ToString(),
                Action = "goods.sales.import",
                EntityType = "goods.sales",
                EntityId = $"{from:yyyy-MM-dd}..{to:yyyy-MM-dd}",
                Data = JsonSerializer.Serialize(new
                {
                    file = fileName, from = from?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), to = to?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), rows,
                    lines = sales.Count, matched = matched.Count, newItems = newItems.Count, quantity, replaced,
                }),
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return new GoodsSalesImportResult(dryRun, table.Sheet.Name, TableImport.Mapped(SalesColumns, table), from, to, rows, sales.Count, matched.Count, newItems.Count,
            quantity, amount, replaced, errors);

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

        static string? Cut(string? text, int max) => text is null ? null : text.Length <= max ? text : text[..max];
    }

    /// <summary>Есть ли в 1С проведённые продажи (тогда продажи из файла не нужны).</summary>
    private Task<bool> SalesFrom1CAsync(CancellationToken ct) =>
        db.OneCDocuments.AnyAsync(d => !d.IsDeleted && d.Posted && (d.Type == OneCDocumentTypes.Sale || d.Type == OneCDocumentTypes.SaleReturn), ct);

    /// <summary>Новые товары и группы из файла продаж — в номенклатуру файла (как остатки из файла); удалённые раньше — восстанавливаются.</summary>
    private async Task AddFileItemsAsync(Dictionary<string, (string Name, string? Article, string? Group, string? Unit)> items, Dictionary<string, string> groups,
        DateTimeOffset now, CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return;
        }

        var (src, org) = (GoodsStockFile.Source, GoodsStockFile.Organization);
        var ids = items.Keys.Concat(groups.Keys).ToList();
        var existing = await db.OneCItems.Where(i => i.SourceSystem == src && i.SourceOrganizationId == org && ids.Contains(i.SourceEntityId))
            .ToDictionaryAsync(i => i.SourceEntityId, ct);
        void Upsert(string id, string name, string? article, string? unit, string? parent, bool isGroup)
        {
            var kind = isGroup ? "other" : "goods";
            var hash = OneCFormat.Hash(new { itemName = name, itemArticle = article, itemUnit = unit, parent, isGroup, kind });
            if (existing.TryGetValue(id, out var item))
            {
                if (item.IsDeleted)
                {
                    (item.IsDeleted, item.DeletedAt, item.UpdatedAt) = (false, null, now);
                }

                return;
            }

            var created = new OneCItem
            {
                SourceSystem = src, SourceOrganizationId = org, SourceEntityType = OneCEntityTypes.Item, SourceEntityId = id, Name = name, Article = article, Unit = unit,
                ParentSourceId = parent, IsGroup = isGroup, Kind = kind, ImportedAt = now, UpdatedAt = now, ContentHash = hash,
            };
            db.OneCItems.Add(created);
            existing[id] = created;
        }

        foreach (var (key, name) in groups)
        {
            Upsert(key, name, null, null, null, true);
        }

        foreach (var (key, i) in items)
        {
            Upsert(key, i.Name, i.Article, i.Unit, i.Group, false);
        }
    }
}
