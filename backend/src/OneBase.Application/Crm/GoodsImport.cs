using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Audit;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Загрузка настроек товаров из таблицы (Excel, CSV): минимум, срок поставки, закупочная цена и валюта, поставщик, направление, износная
/// деталь, примечание, штук в коробке, страховой запас в месяцах. Товар 1С ищется по коду, затем артикулу, затем названию (без регистра) — только если найден ровно один. Меняются только
/// заполненные ячейки: пустая ячейка настройку не стирает. Поставщик и направление ищутся в справочниках CRM, нового — добавляется.
/// Загружает сотрудник с правом goods.manage; dryRun — только проверка.
/// </summary>
public sealed partial class GoodsImportService(IAppDbContext db, IReportReader reader, TimeProvider clock)
{
    private const int MaxRows = 20_000;
    private const int MaxMessages = 50;

    private static readonly TableImport.Column[] Columns = TableImport.Columns(
        ("code", "Код", ["код", "код 1с", "код номенклатуры", "код товара"]),
        ("article", "Артикул", ["артикул", "арт", "каталожный номер", "part number"]),
        ("name", "Название", ["наименование", "номенклатура", "товар", "позиция", "название", "запчасть"]),
        ("min", "Минимум", ["минимум", "мин", "мин остаток", "минимальный остаток", "страховой запас", "неснижаемый остаток"]),
        ("lead", "Срок поставки", ["срок поставки", "срок поставки дней", "срок поставки дн", "дней поставки", "поставка дней", "срок"]),
        ("price", "Закупочная цена", ["закупочная цена", "цена закупки", "цена поставщика", "закупка", "цена"]),
        ("currency", "Валюта", ["валюта"]),
        ("supplier", "Поставщик", ["поставщик", "производитель"]),
        ("direction", "Направление", ["направление"]),
        ("wear", "Износная деталь", ["износная", "износная деталь", "износ", "расходная деталь"]),
        ("notes", "Примечание", ["примечание", "комментарий"]),
        ("pack", "В коробке", ["в коробке", "в коробке шт", "шт в коробке", "штук в коробке", "в упаковке", "упаковка", "кратность", "кратность заказа"]),
        ("safety", "Страховой запас, мес", ["страховой запас мес", "страховой запас месяцев", "страховой запас в месяцах", "страховой месяц", "запас мес"]));

    private static readonly string[] Settings = ["min", "lead", "price", "supplier", "direction", "wear", "notes", "pack", "safety"];

    private static readonly HashSet<string> Yes = ["да", "+", "1", "x", "х", "yes", "true", "ха", "ha", "v", "✓", "✔", "износная"];

    public async Task<GoodsImportResult> ImportAsync(GoodsContext ctx, Stream content, string fileName, CancellationToken ct, bool dryRun = false)
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Загрузить настройки товаров может сотрудник с правом вести товары.");
        }

        ReportDocument document;
        try
        {
            document = reader.Read(content, fileName, MaxRows);
        }
        catch (NotSupportedException e)
        {
            throw new FieldValidationException(e.Message);
        }

        var table = TableImport.Find(document, Columns,
                        found => (found.ContainsKey("code") || found.ContainsKey("article") || found.ContainsKey("name")) && Settings.Any(found.ContainsKey))
                    ?? throw new FieldValidationException(
                        "Не найдена строка заголовков: нужен столбец товара («Код», «Артикул» или «Наименование») и хотя бы один из «Минимум», «Срок поставки», " +
                        "«Закупочная цена», «Поставщик», «Направление», «Износная деталь», «Примечание», «В коробке», «Страховой запас, мес».");

        // Остатки уже из 1С — товары прежних файлов остатков не участвуют (иначе тот же товар нашёлся бы дважды).
        var from1C = await GoodsStockFile.From1CAsync(db, ct);
        var items = await db.OneCItems.AsNoTracking().Where(i => !i.IsGroup && !i.IsDeleted && (!from1C || i.SourceSystem == OneBase.Finance.Integration.Contracts.OneCEntityTypes.SourceSystem))
            .Select(i => new { i.SourceEntityId, i.Code, i.Article, i.Name }).ToListAsync(ct);
        ILookup<string, string> Index(Func<(string? Code, string? Article, string Name), string?> key) =>
            items.Select(i => (Key: TableImport.Norm(key((i.Code, i.Article, i.Name))), i.SourceEntityId)).Where(x => x.Key.Length > 0).Distinct()
                .ToLookup(x => x.Key, x => x.SourceEntityId);
        var byCode = Index(i => i.Code);
        var byArticle = Index(i => i.Article);
        var byName = Index(i => i.Name);

        var settings = await db.CrmGoodsItems.ToDictionaryAsync(x => x.ItemSourceId, ct);
        var dictionary = await db.CrmDictionary.Where(x => x.Kind == CrmDictionaryKind.Manufacturer || x.Kind == CrmDictionaryKind.Direction).ToListAsync(ct);
        var dict = dictionary.GroupBy(x => (x.Kind, CrmImportService.DictionaryKey(x.Name))).ToDictionary(g => g.Key, g => g.First());
        var nextSort = dictionary.GroupBy(x => x.Kind).ToDictionary(g => g.Key, g => g.Max(x => x.SortOrder) + 1);

        Guid? Dictionary(CrmDictionaryKind kind, string? value)
        {
            var name = value?.Trim();
            var key = CrmImportService.DictionaryKey(name);
            if (string.IsNullOrEmpty(name) || key.Length == 0)
            {
                return null;
            }

            if (!dict.TryGetValue((kind, key), out var item))
            {
                item = new CrmDictionaryItem { Kind = kind, Name = name.Length <= 200 ? name : name[..200], SortOrder = nextSort.GetValueOrDefault(kind), IsActive = true };
                nextSort[kind] = item.SortOrder + 1;
                dict[(kind, key)] = item;
                db.CrmDictionary.Add(item);
            }

            return item.Id;
        }

        var (rows, matched, updated, unchanged) = (0, 0, 0, 0);
        var notFound = new List<string>();
        var errors = new List<string>();
        var seen = new HashSet<string>();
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
                return text.Length == 0 || text == "-" || TableImport.Blank.Contains(TableImport.Norm(text)) ? null : text;
            }

            var (code, article, name) = (Cell("code"), Cell("article"), Cell("name"));
            if (code is null && article is null && name is null)
            {
                continue;
            }

            rows++;
            var line = r + 1;
            string? Find(ILookup<string, string> index, string? value) =>
                value is null ? null : index[TableImport.Norm(value)].ToList() is { Count: 1 } one ? one[0] : null;
            var itemId = Find(byCode, code) ?? Find(byArticle, article) ?? Find(byName, name);
            if (itemId is null)
            {
                if (notFound.Count < MaxMessages)
                {
                    notFound.Add($"Строка {line}: {string.Join(" · ", new[] { code, article, name }.Where(x => x != null))}");
                }

                continue;
            }

            if (!seen.Add(itemId))
            {
                Error(line, "товар уже был выше в файле — строка пропущена.");
                continue;
            }

            matched++;
            decimal? Number(string field, string label)
            {
                var text = Cell(field);
                if (text is null)
                {
                    return null;
                }

                var n = CrmImportService.ParseNumber(text);
                if (n is null or < 0 or >= 999_999_999_999m)
                {
                    Error(line, $"{label}: «{text}» — не число.");
                    return null;
                }

                return n;
            }

            var min = Number("min", "Минимум");
            var lead = Number("lead", "Срок поставки");
            if (lead is > 730)
            {
                Error(line, "срок поставки больше 730 дней — не загружен.");
                lead = null;
            }

            var pack = Number("pack", "В коробке");
            if (pack is 0 or >= 1_000_000)
            {
                Error(line, "в коробке — число больше нуля; не загружено.");
                pack = null;
            }

            var safety = Number("safety", "Страховой запас");
            if (safety is > 24)
            {
                Error(line, "страховой запас больше 24 месяцев — не загружен.");
                safety = null;
            }

            var price = Number("price", "Закупочная цена");
            var currency = CrmImportService.ParseCurrency(Cell("currency")) ?? (price is not null ? CrmImportService.ParseCurrency(Cell("price")) : null);
            var wearText = Cell("wear");
            var notes = Cell("notes");

            var item = settings.GetValueOrDefault(itemId);
            var created = item is null;
            item ??= new CrmGoodsItem { ItemSourceId = itemId };
            var before = Snapshot(item);
            if (min is { } m)
            {
                item.MinQty = Math.Round(m, 3);
            }

            if (lead is { } l)
            {
                item.LeadTimeDays = (int)Math.Round(l);
            }

            if (price is { } p)
            {
                item.PurchasePrice = Math.Round(p, 2);
            }

            if (currency is not null)
            {
                item.Currency = currency;
            }

            if (Dictionary(CrmDictionaryKind.Manufacturer, Cell("supplier")) is { } supplier)
            {
                item.SupplierId = supplier;
            }

            if (Dictionary(CrmDictionaryKind.Direction, Cell("direction")) is { } direction)
            {
                item.DirectionId = direction;
            }

            if (wearText is not null)
            {
                item.WearPart = Yes.Contains(TableImport.Norm(wearText)) || Yes.Contains(wearText.Trim());
            }

            if (notes is not null)
            {
                item.Notes = notes.Length <= 2000 ? notes : notes[..2000];
            }

            if (pack is { } box)
            {
                item.PackQty = Math.Round(box, 3);
            }

            if (safety is { } months)
            {
                item.SafetyMonths = Math.Round(months, 2);
            }

            if (before == Snapshot(item))
            {
                unchanged++;
                continue;
            }

            if (created)
            {
                db.CrmGoodsItems.Add(item);
                settings[itemId] = item;
            }

            item.UpdatedAt = clock.GetUtcNow();
            item.UpdatedById = ctx.UserId;
            updated++;
        }

        if (!dryRun)
        {
            db.AuditLogs.Add(new AuditLog
            {
                ActorType = ActorType.User,
                ActorId = ctx.UserId.ToString(),
                Action = "goods.import",
                EntityType = "goods.import",
                EntityId = fileName.Length <= 100 ? fileName : fileName[..100],
                Data = JsonSerializer.Serialize(new { file = fileName, rows, matched, updated, notFound = notFound.Count, errors = errors.Count }),
            });
            await db.SaveChangesAsync(ct);
        }

        return new GoodsImportResult(dryRun, table.Sheet.Name, TableImport.Mapped(Columns, table), rows, matched, updated, unchanged, notFound, errors);

        // Кортеж, а не JSON: 100,000 из базы и 100 из файла — одно число.
        static (decimal?, int?, decimal?, string, Guid?, Guid?, bool, string?, decimal?, decimal?) Snapshot(CrmGoodsItem item) =>
            (item.MinQty, item.LeadTimeDays, item.PurchasePrice, item.Currency, item.SupplierId, item.DirectionId, item.WearPart, item.Notes, item.PackQty, item.SafetyMonths);

        void Error(int line, string text)
        {
            if (errors.Count < MaxMessages)
            {
                errors.Add($"Строка {line}: {text}");
            }
        }
    }
}
