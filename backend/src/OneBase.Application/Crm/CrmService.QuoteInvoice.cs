using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;

namespace OneBase.Application.Crm;

/// <summary>Группа позиций инвойса: оборудование («RVF 327») и его серийный номер — для привязки позиций к единице оборудования клиента.</summary>
public sealed record CrmQuoteInvoiceGroup(int Index, string Label, string? Serial);

/// <summary>
/// Строка распознанного инвойса для КП. Kind: Item — позиция «под заказ»; Freight, Packing, Certificate, Fee — расходы (в «Сертификат и
/// логистика»). Name — как в инвойсе; CatalogName — русское название из каталога запчастей по артикулу (null — не нашлось). Unit — единица
/// КП («шт.»). UnitPrice — цена поставщика за единицу, Discount — скидка, %; UnitCost — закупка за единицу после скидки (сумма ÷ количество,
/// до 4 знаков); Total — сумма строки в инвойсе. Mismatch — кол-во × цена со скидкой не равно сумме строки: проверьте строку в PDF.
/// </summary>
public sealed record CrmQuoteInvoiceLine(int Pos, int? Group, string Kind, string? Article, string Name, string? CatalogName, decimal Quantity, string Unit,
    decimal UnitPrice, decimal? Discount, decimal UnitCost, decimal Total, string? Note, bool Mismatch);

/// <summary>
/// Распознанный инвойс (предложение) поставщика: вид разметки (jbt, rex), поставщик, номер, дата, валюта, итог к оплате по документу и
/// сумма распознанных строк (должны совпасть), условия оплаты и поставки, группы по оборудованию и строки. В базе ничего не меняется.
/// </summary>
public sealed record CrmQuoteInvoice(string Format, string? Supplier, string? Number, DateOnly? Date, string? Currency, decimal? Total, decimal LinesTotal,
    string? PaymentTerms, string? DeliveryTerms, IReadOnlyList<CrmQuoteInvoiceGroup> Groups, IReadOnlyList<CrmQuoteInvoiceLine> Lines);

/// <summary>
/// Инвойс поставщика → строки КП «под заказ»: разбор PDF (<see cref="SupplierInvoiceParser"/>), русские названия из каталога запчастей
/// по артикулу (у REX артикул «8OR00006,A1» есть в каталоге как «8OR00006»), единицы КП, проверка сумм строк. Записывает в КП только
/// сотрудник — после проверки на экране.
/// </summary>
public sealed partial class CrmService
{
    public const int MaxInvoiceBytes = 15 * 1024 * 1024;
    public const int MaxInvoicePages = 50;

    private sealed record CatalogHit(string Key, string? NameRu, string? Maker);

    public async Task<CrmQuoteInvoice> QuoteInvoiceAsync(IReadOnlyList<PdfTextPage> pages, CancellationToken ct)
    {
        var invoice = SupplierInvoiceParser.Parse(pages)
            ?? throw new FieldValidationException("Вид инвойса не распознан. Распознаются PDF-предложения и инвойсы Tipper Tie (Quote) и REX-Technologie (Offer).");
        if (invoice.Lines.Count == 0)
        {
            throw new FieldValidationException("В инвойсе не найдено ни одной позиции.");
        }

        var keys = invoice.Lines.Where(l => l.Kind == SupplierInvoiceKind.Item && l.Article is not null).SelectMany(l => ArticleKeys(l.Article!)).Distinct().ToList();
        var hits = keys.Count == 0
            ? []
            : await db.CrmCatalogParts.AsNoTracking().Where(p => keys.Contains(p.ArticleKey))
                .Select(p => new CatalogHit(p.ArticleKey, p.NameRu, p.Manufacturer == null ? null : p.Manufacturer.Name)).ToListAsync(ct);
        var makers = await db.CrmCatalogParts.AsNoTracking().Where(p => p.Manufacturer != null).Select(p => p.Manufacturer!.Name).Distinct().ToListAsync(ct);
        var own = makers.Where(m => IsMaker(invoice.Supplier, m)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Название из каталога: деталь производителя-поставщика; если поставщика в каталоге нет — единственная деталь с таким артикулом.
        string? CatalogName(string? article)
        {
            foreach (var key in article is null ? Array.Empty<string>() : ArticleKeys(article))
            {
                var found = hits.Where(h => h.Key == key).ToList();
                var pick = found.FirstOrDefault(h => h.Maker is not null && own.Contains(h.Maker)) ?? (own.Count == 0 && found.Count == 1 ? found[0] : null);
                if (pick is not null)
                {
                    return string.IsNullOrWhiteSpace(pick.NameRu) ? null : pick.NameRu.Trim();
                }
            }

            return null;
        }

        var lines = invoice.Lines.Select(l => new CrmQuoteInvoiceLine(l.Pos, l.Group, l.Kind.ToString(), l.Article, l.Name,
            l.Kind == SupplierInvoiceKind.Item ? CatalogName(l.Article) : null, Plain(l.Quantity), QuoteUnit(l.Unit), Plain(l.UnitPrice), l.Discount is { } d ? Plain(d) : null,
            l.Quantity > 0 ? Plain(Math.Round(l.Total / l.Quantity, 4)) : Plain(l.UnitPrice), Plain(l.Total), l.Note, InvoiceMismatch(l))).ToList();
        return new CrmQuoteInvoice(invoice.Format, invoice.Supplier, invoice.Number, invoice.Date, invoice.Currency, invoice.Total is { } total ? Plain(total) : null,
            Plain(lines.Sum(l => l.Total)), invoice.PaymentTerms, invoice.DeliveryTerms,
            invoice.Groups.Select(g => new CrmQuoteInvoiceGroup(g.Index, g.Label, g.Serial)).ToList(), lines);
    }

    /// <summary>Ключи артикула для каталога: весь («8OR00006,A1» → «8OR00006A1») и до запятой — без варианта исполнения («8OR00006»).</summary>
    public static IReadOnlyList<string> ArticleKeys(string article)
    {
        var keys = new List<string> { SheetsImportSession.ArticleKey(article) };
        if (article.IndexOf(',') is var comma and > 0)
        {
            keys.Add(SheetsImportSession.ArticleKey(article[..comma]));
        }

        return keys.Where(k => k.Length > 0).Distinct().ToList();
    }

    /// <summary>Производитель из каталога — это поставщик: «REX» в «REX-Technologie GmbH & Co. KG», «Tipper Tie» в «TIPPER TIE TECHNOPACK GmbH».</summary>
    public static bool IsMaker(string? supplier, string maker)
    {
        static string Words(string text) => $" {string.Join(' ', new string(text.ToUpperInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries))} ";
        var name = Words(maker);
        return supplier is not null && name.Trim().Length > 0 && Words(supplier).Contains(name, StringComparison.Ordinal);
    }

    /// <summary>Единица поставщика → единица КП: PCS, St, Stk — «шт.», L — «л», M — «м», KG — «кг», SET — «компл.», kst — «тыс. шт.».</summary>
    public static string QuoteUnit(string unit) => unit.Trim().ToUpperInvariant() switch
    {
        "" or "PCS" or "PC" or "ST" or "STK" or "STCK" or "EA" or "PZ" => "шт.",
        "L" or "LTR" => "л",
        "M" or "MTR" => "м",
        "KG" => "кг",
        "SET" => "компл.",
        "KST" => "тыс. шт.",
        "PR" or "PAA" or "PAIR" => "пара",
        _ => unit.Trim(),
    };

    /// <summary>Кол-во × цена со скидкой (до копеек, половина — вверх) расходится с суммой строки больше чем на копейку.</summary>
    public static bool InvoiceMismatch(SupplierInvoiceLine l) =>
        Math.Abs(Math.Round(l.Quantity * l.UnitPrice * (1 - (l.Discount ?? 0) / 100m), 2, MidpointRounding.AwayFromZero) - l.Total) > 0.011m;
}
