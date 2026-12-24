using System.Globalization;
using System.Text.RegularExpressions;
using OneBase.Application.Abstractions;

namespace OneBase.Application.Crm;

/// <summary>Что за строка инвойса: позиция (товар, запчасть) или расход — фрахт, упаковка, сертификат, прочий сбор.</summary>
public enum SupplierInvoiceKind
{
    Item,
    Freight,
    Packing,
    Certificate,
    Fee,
}

/// <summary>Группа позиций инвойса — оборудование, для которого они: «RVF 327» и серийный номер «1201 0125».</summary>
public sealed record SupplierInvoiceGroup(int Index, string Label, string? Serial);

/// <summary>
/// Строка инвойса как напечатана: № позиции, группа (null — без группы), вид, артикул, название, количество и единица поставщика
/// («PCS», «St»), цена за единицу (у REX — до скидки), скидка в процентах (25 — минус 25 %), сумма строки (после скидки), примечание,
/// код ТН ВЭД, страна происхождения, вес нетто единицы, кг.
/// </summary>
public sealed record SupplierInvoiceLine(int Pos, int? Group, SupplierInvoiceKind Kind, string? Article, string Name, decimal Quantity, string Unit,
    decimal UnitPrice, decimal? Discount, decimal Total, string? Note, string? Tariff, string? Country, decimal? Weight);

/// <summary>Инвойс поставщика: вид разметки, поставщик, номер, дата, валюта, итог к оплате, условия оплаты и поставки, группы и строки.</summary>
public sealed record SupplierInvoice(string Format, string? Supplier, string? Number, DateOnly? Date, string? Currency, decimal? Total,
    string? PaymentTerms, string? DeliveryTerms, IReadOnlyList<SupplierInvoiceGroup> Groups, IReadOnlyList<SupplierInvoiceLine> Lines);

/// <summary>
/// Разбор PDF-предложений и инвойсов поставщиков по словам с координатами (без AI: только то, что напечатано). Два вида — по образцам
/// владельца от 23.12.2026:
/// <list type="bullet">
/// <item>«jbt» — Quote Tipper Tie (JBT Marel): строка позиции «кол-во ед. Part ID вес kg тариф», под ней «дата наличия, описание, страна,
/// цена, сумма», дальше — примечание; оборудование — строка «… S/N: …» над таблицей; итоги Subtotal, Packaging, Freight, Grand Total.</item>
/// <item>«rex» — Offer REX-Technologie: «№. артикул [машина] кол-во ед. цена сумма», описание, строка «страна … тариф вес kg скидка»,
/// примечания; группы «For модель, s/n: …»; переносы «Transfer» между страницами; расходы (сертификат, упаковка, фрахт) — позициями без
/// тарифа с весом 0; итог «Total price in EUR».</item>
/// </list>
/// Числа — в европейской записи («3.242,50», «-25,00»). Не тот вид — null.
/// </summary>
public static partial class SupplierInvoiceParser
{
    /// <summary>Слова одной строки — с базовой линией в пределах 2 пт; у каждой строки слова слева направо.</summary>
    private const double RowTolerance = 2.0;

    private sealed record Row(int Page, double Y, IReadOnlyList<PdfTextWord> Words)
    {
        public string Text { get; } = string.Join(' ', Words.Select(w => w.Text));
        public string First => Words[0].Text;
    }

    public static SupplierInvoice? Parse(IReadOnlyList<PdfTextPage> pages)
    {
        var rows = pages.Select(Rows).Where(r => r.Count > 0).ToList();
        var all = rows.SelectMany(r => r).ToList();
        if (all.Any(r => r.First == "OFFER-NO.") && all.Any(r => r.First == "Pos." && r.Text.Contains("Article", StringComparison.Ordinal)))
        {
            return Rex(rows, all);
        }

        if (all.Any(r => r.First == "Quote:") && all.Any(r => r.Text.Contains("Part ID", StringComparison.Ordinal))
            && all.Any(r => r.Text.StartsWith("Grand Total", StringComparison.Ordinal)))
        {
            return Jbt(rows, all);
        }

        return null;
    }

    private static List<Row> Rows(PdfTextPage page)
    {
        var rows = new List<Row>();
        List<PdfTextWord>? current = null;
        var y = 0d;
        foreach (var w in page.Words.OrderByDescending(w => w.Y).ThenBy(w => w.X))
        {
            if (current is null || y - w.Y > RowTolerance)
            {
                if (current is not null)
                {
                    rows.Add(new Row(page.Number, y, current.OrderBy(x => x.X).ToList()));
                }

                current = [];
                y = w.Y;
            }

            current.Add(w);
        }

        if (current is { Count: > 0 })
        {
            rows.Add(new Row(page.Number, y, current.OrderBy(x => x.X).ToList()));
        }

        return rows;
    }

    // ---------- REX-Technologie: Offer ----------

    private sealed class RexItem(int pos, string article, double column, decimal quantity, string unit, decimal price, decimal total, string? machine, int? group)
    {
        public double Column { get; } = column;
        public List<string> Name { get; } = [];
        public List<string> Notes { get; } = machine is null ? [] : [$"Machine no. {machine}"];
        public bool HasOrigin { get; private set; }
        private decimal? weight;
        private decimal? discount;
        private string? tariff;
        private string? country;

        /// <summary>Строка «VN EU preferencial origin: no 40169300 0,001 kg -25,00» (у расходов — только «0,000 kg»).</summary>
        public void Origin(Row row)
        {
            var w = row.Words;
            var kg = w.ToList().FindIndex(x => x.Text == "kg");
            weight = kg > 0 ? Number(w[kg - 1].Text) : null;
            discount = kg >= 0 && kg + 1 < w.Count && Number(w[kg + 1].Text) is { } d && d != 0 ? Math.Abs(d) : null;
            tariff = w.FirstOrDefault(x => TariffRe().IsMatch(x.Text))?.Text;
            country = CountryRe().IsMatch(w[0].Text) && !(w[0].Text == "EU" && w.Count > 1 && w[1].Text.StartsWith("prefer", StringComparison.OrdinalIgnoreCase))
                ? w[0].Text
                : null;
            HasOrigin = true;
        }

        public SupplierInvoiceLine Line()
        {
            var name = Name.Count > 0 ? string.Join(' ', Name) : article;
            return new SupplierInvoiceLine(pos, group, Classify(name, tariff, weight), article, name, quantity, unit, price, discount, total,
                Notes.Count > 0 ? string.Join("; ", Notes) : null, tariff, country, weight);
        }
    }

    private static SupplierInvoice Rex(List<List<Row>> pages, List<Row> all)
    {
        var head = all.First(r => r.First == "OFFER-NO.");
        var number = head.Words.Count > 1 ? head.Words[1].Text : null;
        var date = head.Words.Select(w => Date(w.Text)).FirstOrDefault(d => d is not null);
        var supplier = all.FirstOrDefault(r => r.Text.Contains("GmbH", StringComparison.Ordinal) && !r.Text.Contains("address", StringComparison.OrdinalIgnoreCase))?.Text;
        var totalRow = all.LastOrDefault(r => RexTotalRe().IsMatch(r.Text));
        var currency = totalRow is not null
            ? RexTotalRe().Match(totalRow.Text).Groups["cur"].Value
            : all.Select(r => InCurrencyRe().Match(r.Text)).FirstOrDefault(m => m.Success)?.Groups["cur"].Value;
        var total = totalRow?.Words.Select(w => Number(w.Text)).LastOrDefault(n => n is not null);

        var groups = new List<SupplierInvoiceGroup>();
        var lines = new List<SupplierInvoiceLine>();
        foreach (var page in pages)
        {
            var table = false;
            RexItem? item = null;
            void Flush()
            {
                if (item is not null)
                {
                    lines.Add(item.Line());
                }

                item = null;
            }

            foreach (var row in page)
            {
                if (row.First == "Pos." && row.Text.Contains("Article", StringComparison.Ordinal))
                {
                    table = true;
                    continue;
                }

                if (!table)
                {
                    continue;
                }

                if (RexGroupRe().Match(row.Text) is { Success: true } g)
                {
                    Flush();
                    groups.Add(new SupplierInvoiceGroup(groups.Count, g.Groups["label"].Value.Trim(), g.Groups["serial"].Value.Trim()));
                    continue;
                }

                if (RexItemStart(row, groups.Count > 0 ? groups.Count - 1 : null) is { } start)
                {
                    Flush();
                    item = start;
                    continue;
                }

                // «Transfer» — перенос суммы между страницами; строка левее колонки описания — подвал страницы или итоги: позиция кончилась.
                if (row.First == "Transfer" || item is null || row.Words[0].X < item.Column - 3)
                {
                    Flush();
                    continue;
                }

                if (row.Words.Any(w => w.Text == "kg"))
                {
                    item.Origin(row);
                }
                else if (!item.HasOrigin)
                {
                    item.Name.Add(row.Text);
                }
                else
                {
                    item.Notes.Add(row.Text);
                }
            }

            Flush();
        }

        return new SupplierInvoice("rex", supplier, number, date, currency, total, Tail(all, "Terms of payment:"), Tail(all, "Terms of delivery:"), groups, lines);
    }

    /// <summary>«1. 8OR00006,A1 [машина] 1,00 PCS 1,05 0,79» — № позиции, артикул, (номер машины), количество, единица, цена, сумма.</summary>
    private static RexItem? RexItemStart(Row row, int? group)
    {
        var w = row.Words;
        if (w.Count < 6 || !PosRe().IsMatch(w[0].Text))
        {
            return null;
        }

        if (Number(w[^1].Text) is not { } total || Number(w[^2].Text) is not { } price || !UnitRe().IsMatch(w[^3].Text) || Number(w[^4].Text) is not { } qty)
        {
            return null;
        }

        var machine = w.Count > 6 ? string.Join(' ', w.Skip(2).Take(w.Count - 6).Select(x => x.Text)) : null;
        return new RexItem(int.Parse(w[0].Text.TrimEnd('.'), CultureInfo.InvariantCulture), w[1].Text, w[1].X, qty, w[^3].Text, price, total, machine, group);
    }

    // ---------- Tipper Tie (JBT Marel): Quote ----------

    private sealed class JbtItem(int pos, string article, decimal quantity, string unit, decimal? weight, string? tariff, int? group)
    {
        public bool HasPrice { get; private set; }
        public List<string> Name { get; } = [];
        public List<string> Notes { get; } = [];
        private decimal price;
        private decimal total;
        private string? country;

        /// <summary>Вторая строка: «23.11.2026 casing brake 36 TT18, compl. DE 815,00 815,00» — дата наличия, описание, страна, цена, сумма.</summary>
        public void Second(Row row, double countryX)
        {
            var w = row.Words.SkipWhile(x => Date(x.Text) is not null).ToList();
            if (w.Count >= 2 && Number(w[^1].Text) is { } t && Number(w[^2].Text) is { } p)
            {
                (price, total, HasPrice) = (p, t, true);
                var end = w.Count - 2;
                if (end > 0 && CountryRe().IsMatch(w[end - 1].Text) && w[end - 1].X >= countryX - 20)
                {
                    country = w[end - 1].Text;
                    end--;
                }

                if (end > 0)
                {
                    Name.Add(string.Join(' ', w.Take(end).Select(x => x.Text)));
                }
            }
            else if (w.Count > 0)
            {
                Name.Add(string.Join(' ', w.Select(x => x.Text)));
            }
        }

        public SupplierInvoiceLine Line()
        {
            var name = Name.Count > 0 ? string.Join(' ', Name) : article;
            return new SupplierInvoiceLine(pos, group, Classify(name, tariff, weight), article, name, quantity, unit, price, null, total,
                Notes.Count > 0 ? string.Join("; ", Notes) : null, tariff, country, weight);
        }
    }

    private static SupplierInvoice Jbt(List<List<Row>> pages, List<Row> all)
    {
        var head = all.First(r => r.First == "Quote:");
        var number = head.Words.Count > 1 ? head.Words[1].Text : null;
        var date = all.Where(r => r.First == "Date:" && r.Words.Count > 1).Select(r => Date(r.Words[1].Text)).FirstOrDefault(d => d is not null);
        var bar = all.FirstOrDefault(r => r.Words.Any(w => w.Text == "|"));
        var supplier = bar is null ? null : Join(bar.Words.TakeWhile(w => w.Text != "|"));

        // Условия: под заголовками «Payment Terms» и «Incoterm» — значения по колонкам заголовков.
        string? payment = null, incoterm = null;
        var termsAt = all.FindIndex(r => r.Text.Contains("Payment Terms", StringComparison.Ordinal) && r.Words.Any(w => w.Text == "Incoterm"));
        if (termsAt >= 0 && termsAt + 1 < all.Count && all[termsAt + 1].Page == all[termsAt].Page)
        {
            var (h, v) = (all[termsAt], all[termsAt + 1]);
            var payX = h.Words.First(w => w.Text == "Payment").X;
            var incX = h.Words.First(w => w.Text == "Incoterm").X;
            payment = Join(v.Words.Where(w => w.X >= payX - 40 && w.X < incX - 10));
            incoterm = Join(v.Words.Where(w => w.X >= incX - 10));
        }

        var grand = all.LastOrDefault(r => r.Text.StartsWith("Grand Total", StringComparison.Ordinal));
        var currency = grand?.Words.Select(w => w.Text).FirstOrDefault(t => CurrencyRe().IsMatch(t))
            ?? all.FirstOrDefault(r => r.Text.Contains("per UM", StringComparison.Ordinal))?.Words.Select(w => w.Text).LastOrDefault(t => CurrencyRe().IsMatch(t));
        decimal? Amount(Row? row) => row is { Words.Count: > 1 } ? Number(row.Words[^1].Text) : null;
        var total = Amount(grand);
        var packaging = Amount(all.LastOrDefault(r => r.First == "Packaging:"));
        var freight = Amount(all.LastOrDefault(r => r.First == "Freight:"));
        var countryX = all.FirstOrDefault(r => r.Text.Contains("Country of Origin", StringComparison.Ordinal))?.Words.First(w => w.Text == "Country").X ?? double.MaxValue;

        var groups = new List<SupplierInvoiceGroup>();
        var lines = new List<SupplierInvoiceLine>();
        foreach (var page in pages)
        {
            var table = false;
            JbtItem? item = null;
            void Flush()
            {
                if (item is { HasPrice: true })
                {
                    lines.Add(item.Line());
                }

                item = null;
            }

            foreach (var row in page)
            {
                if (row.First == "Quantity" && row.Text.Contains("Part", StringComparison.Ordinal))
                {
                    table = true;
                    continue;
                }

                var start = JbtItemRe().Match(row.Text);
                if (!start.Success && JbtGroupRe().Match(row.Text) is { Success: true } g && !row.Text.Contains('|'))
                {
                    Flush();
                    groups.Add(new SupplierInvoiceGroup(groups.Count, g.Groups["label"].Value.Trim(), g.Groups["serial"].Value.Trim()));
                    continue;
                }

                if (!table || row.First == "Est.")
                {
                    continue;
                }

                if (row.First is "Terms" or "Subtotal:" or "Packaging:" or "Freight:" or "Grand")
                {
                    Flush();
                    table = false;
                    continue;
                }

                if (start.Success && Number(start.Groups["qty"].Value) is { } qty)
                {
                    Flush();
                    item = new JbtItem(lines.Count + 1, start.Groups["part"].Value, qty, start.Groups["unit"].Value,
                        start.Groups["weight"].Success ? Number(start.Groups["weight"].Value) : null,
                        start.Groups["tariff"].Success ? start.Groups["tariff"].Value : null, groups.Count > 0 ? groups.Count - 1 : null);
                    continue;
                }

                if (item is null)
                {
                    continue;
                }

                if (!item.HasPrice)
                {
                    item.Second(row, countryX);
                }
                else
                {
                    item.Notes.Add(row.Text);
                }
            }

            Flush();
        }

        // Упаковка и фрахт — итогами под таблицей (пусто — не начислены).
        foreach (var (kind, name, amount) in new[] { (SupplierInvoiceKind.Packing, "Packaging", packaging), (SupplierInvoiceKind.Freight, "Freight", freight) })
        {
            if (amount is > 0)
            {
                lines.Add(new SupplierInvoiceLine(lines.Count + 1, null, kind, null, name, 1, "", amount.Value, null, amount.Value, null, null, null, null));
            }
        }

        return new SupplierInvoice("jbt", supplier, number, date, currency, total, payment, incoterm, groups, lines);
    }

    // ---------- Общее ----------

    /// <summary>
    /// Вид строки: с кодом ТН ВЭД или весом — позиция. Без них — расход по названию (сертификат, фрахт, упаковка); без такого слова и с весом
    /// ровно 0 — прочий сбор, иначе позиция.
    /// </summary>
    private static SupplierInvoiceKind Classify(string name, string? tariff, decimal? weight)
    {
        if (tariff is not null || weight is > 0)
        {
            return SupplierInvoiceKind.Item;
        }

        if (CertificateRe().IsMatch(name))
        {
            return SupplierInvoiceKind.Certificate;
        }

        if (FreightRe().IsMatch(name))
        {
            return SupplierInvoiceKind.Freight;
        }

        if (PackingRe().IsMatch(name))
        {
            return SupplierInvoiceKind.Packing;
        }

        return weight == 0 ? SupplierInvoiceKind.Fee : SupplierInvoiceKind.Item;
    }

    /// <summary>Число в европейской записи: «3.242,50» → 3242.50, «-25,00» → −25, «1,00» → 1; не число — null.</summary>
    internal static decimal? Number(string text) =>
        NumberRe().IsMatch(text)
            ? decimal.Parse(text.Replace(".", "", StringComparison.Ordinal).Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture)
            : null;

    private static DateOnly? Date(string text) =>
        DateRe().IsMatch(text) && DateOnly.TryParseExact(text, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Текст строки после подписи («Terms of payment: 100% pre-payment» → «100% pre-payment»); нет строки или пусто — null.</summary>
    private static string? Tail(List<Row> rows, string label)
    {
        var row = rows.FirstOrDefault(r => r.Text.StartsWith(label, StringComparison.Ordinal));
        var tail = row?.Text[label.Length..].Trim();
        return string.IsNullOrEmpty(tail) ? null : tail;
    }

    private static string? Join(IEnumerable<PdfTextWord> words)
    {
        var text = string.Join(' ', words.Select(w => w.Text)).Trim();
        return text.Length > 0 ? text : null;
    }

    [GeneratedRegex(@"^-?(?:\d{1,3}(?:\.\d{3})+|\d+)(?:,\d+)?$")]
    private static partial Regex NumberRe();

    [GeneratedRegex(@"^\d{2}\.\d{2}\.\d{4}$")]
    private static partial Regex DateRe();

    [GeneratedRegex(@"^\d{6,10}$")]
    private static partial Regex TariffRe();

    [GeneratedRegex(@"^[A-Z]{2}$")]
    private static partial Regex CountryRe();

    [GeneratedRegex(@"^[A-Za-z]{1,5}$")]
    private static partial Regex UnitRe();

    [GeneratedRegex(@"^[A-Z]{3}$")]
    private static partial Regex CurrencyRe();

    [GeneratedRegex(@"^\d{1,4}\.$")]
    private static partial Regex PosRe();

    [GeneratedRegex(@"^For\s+(?<label>.+?),\s*s/n:?\s*(?<serial>\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex RexGroupRe();

    [GeneratedRegex(@"Total price in (?<cur>[A-Z]{3})")]
    private static partial Regex RexTotalRe();

    [GeneratedRegex(@"\bin (?<cur>[A-Z]{3})$")]
    private static partial Regex InCurrencyRe();

    [GeneratedRegex(@"^(?<qty>\d[\d.,]*)\s+(?<unit>[A-Za-z]{1,5})\s+(?<part>\S+)(?:\s+(?<weight>\d[\d.,]*)\s+kg)?(?:\s+(?<tariff>\d{6,10}))?$")]
    private static partial Regex JbtItemRe();

    [GeneratedRegex(@"^(?<label>.+?)\s+S/N:?\s*(?<serial>\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex JbtGroupRe();

    [GeneratedRegex(@"certific|ceritfic|zertifikat|сертификат", RegexOptions.IgnoreCase)]
    private static partial Regex CertificateRe();

    [GeneratedRegex(@"freight|fracht|shipping|courier|\bexpress\b|\bdhl\b|fedex|\bups\b|\btnt\b|доставк|перевоз", RegexOptions.IgnoreCase)]
    private static partial Regex FreightRe();

    [GeneratedRegex(@"packing|packaging|verpackung|cardboard|carton|pallet|palette|упаков", RegexOptions.IgnoreCase)]
    private static partial Regex PackingRe();
}
