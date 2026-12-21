using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Подсказки формы КП: условия (оплата, срок и условия поставки, гарантия), позиции «под заказ» из каталога и склада, товары склада для
/// строки «со склада». Тому, кто не видит себестоимость, закупочные цены не отдаются.
/// </summary>
public sealed partial class CrmService
{
    private const int QuoteLookupTake = 8;

    /// <summary>
    /// Подсказки «Условий»: значение из настроек КП, затем значения прежних КП (чаще используемые выше, отменённые не в счёт), затем типовые.
    /// Без повторов (регистр не важен), не больше восьми.
    /// </summary>
    public async Task<CrmQuoteTerms> QuoteTermsAsync(CancellationToken ct)
    {
        var s = await QuoteSettingsEntityAsync(ct);
        var used = await db.CrmQuotes.AsNoTracking().Where(q => q.Status != CrmQuoteStatus.Cancelled).OrderByDescending(q => q.CreatedAt).Take(300)
            .Select(q => new { q.PaymentTerms, q.DeliveryTime, q.DeliveryTerms, q.Warranty }).ToListAsync(ct);
        return new CrmQuoteTerms(
            Suggest(s.PaymentTerms, used.Select(u => u.PaymentTerms), "50% предоплата, 50% перед отгрузкой"),
            Suggest(s.DeliveryTime, used.Select(u => u.DeliveryTime), "со склада — 3 дня, под заказ — 60 дней"),
            Suggest(s.DeliveryTerms, used.Select(u => u.DeliveryTerms)),
            Suggest(s.Warranty, used.Select(u => u.Warranty), "12 месяцев"));
    }

    private static List<string> Suggest(string? setting, IEnumerable<string?> used, params string[] presets)
    {
        var often = used.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).Select(g => g.First());
        return new[] { setting?.Trim() }.Concat(often).Concat(presets).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(QuoteLookupTake).ToList();
    }

    /// <summary>
    /// Позиции для строки «под заказ» по тексту: модели оборудования из каталога (с ориентиром закупки и валютой), детали каталога завода
    /// (артикул и название), товары склада. До двух символов — пусто.
    /// </summary>
    public async Task<List<CrmQuoteCatalogItem>> QuoteCatalogAsync(string? query, bool seesCost, CancellationToken ct)
    {
        var text = query?.Trim().ToLower() ?? "";
        if (text.Length < 2)
        {
            return [];
        }

        var key = new string(text.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var models = await db.CrmCatalogModels.AsNoTracking()
            .Where(m => m.Model.ToLower().Contains(text) || (m.Type != null && m.Type.ToLower().Contains(text))
                        || (m.Manufacturer != null && m.Manufacturer.Name.ToLower().Contains(text)))
            .OrderBy(m => m.Model).Take(QuoteLookupTake)
            .Select(m => new { m.Type, Manufacturer = m.Manufacturer == null ? null : m.Manufacturer.Name, m.Model, m.PurchasePrice, m.Currency })
            .ToListAsync(ct);
        var parts = await db.CrmCatalogParts.AsNoTracking()
            .Where(p => (key.Length > 0 && p.ArticleKey.Contains(key)) || (p.NameRu != null && p.NameRu.ToLower().Contains(text))
                        || (p.Name != null && p.Name.ToLower().Contains(text)))
            .OrderBy(p => p.Article).Take(QuoteLookupTake)
            .Select(p => new { p.Article, p.NameRu, p.Name, Manufacturer = p.Manufacturer == null ? null : p.Manufacturer.Name })
            .ToListAsync(ct);
        var items = await db.ProcurementItems.AsNoTracking().Where(i => i.IsActive && (i.Sku.ToLower().Contains(text) || i.Name.ToLower().Contains(text)))
            .OrderBy(i => i.Name).Take(QuoteLookupTake).Select(i => new { i.Id, i.Sku, i.Name, i.UnitCode }).ToListAsync(ct);

        var result = new List<CrmQuoteCatalogItem>(models.Count + parts.Count + items.Count);
        result.AddRange(models.Select(m =>
        {
            var name = EquipmentName(m.Manufacturer, m.Model);
            var type = m.Type?.Trim();
            var currency = m.Currency?.Trim().ToUpperInvariant();
            return new CrmQuoteCatalogItem("model", null, null, string.IsNullOrEmpty(type) ? name : $"{type} {name}", "шт.",
                seesCost ? m.PurchasePrice : null, seesCost && currency is not null && CrmQuoteMath.Currencies.Contains(currency) ? currency : null, "каталог оборудования");
        }));
        result.AddRange(parts.Select(p => new CrmQuoteCatalogItem("part", null, p.Article, p.NameRu ?? p.Name ?? p.Article, "шт.", null, null,
            p.Manufacturer is null ? "каталог запчастей" : $"каталог запчастей · {p.Manufacturer}")));
        result.AddRange(items.Select(i => new CrmQuoteCatalogItem("item", i.Id, i.Sku, i.Name, i.UnitCode, null, null, "товар склада")));
        return result;
    }

    /// <summary>Товары склада для строки «со склада»: остаток, резерв, доступно, последняя цена продажи и закупка (только тому, кто видит себестоимость).</summary>
    public async Task<List<CrmStockItem>> QuoteStockAsync(string? query, bool seesCost, CancellationToken ct, IReadOnlyCollection<Guid>? ids = null)
    {
        var items = await StockItemsAsync(query, 20, ct, null, ids is { Count: > 0 } ? ids.Take(MaxQuoteLines).ToList() : null);
        return seesCost ? items : items.Select(i => i with { UnitCost = null }).ToList();
    }
}

/// <summary>
/// Курс ЦБ Узбекистана из открытого архива cbu.uz (JSON по валюте и дате): «Rate» — сумов за «Nominal» единиц, «Date» — дата курса
/// (на выходные и праздники ЦБ отдаёт последний установленный курс).
/// </summary>
public static class CbuRates
{
    /// <summary>Адрес архива курсов: …/json/EUR/2026-12-21/.</summary>
    public static string Url(string currency, DateOnly date) =>
        $"https://cbu.uz/ru/arkhiv-kursov-valyut/json/{currency}/{date:yyyy-MM-dd}/";

    /// <summary>Курс из ответа ЦБ: сумов за единицу валюты и его дата; ответ не тот или пустой — null.</summary>
    public static CrmQuoteRate? Parse(string json, string currency)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (!string.Equals(Text(row, "Ccy"), currency, StringComparison.OrdinalIgnoreCase)
                    || !decimal.TryParse(Text(row, "Rate"), NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) || rate <= 0
                    || !DateOnly.TryParseExact(Text(row, "Date"), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    continue;
                }

                var nominal = decimal.TryParse(Text(row, "Nominal"), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 1m;
                return new CrmQuoteRate(Math.Round(rate / nominal, 4), date);
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString() : null;
}
