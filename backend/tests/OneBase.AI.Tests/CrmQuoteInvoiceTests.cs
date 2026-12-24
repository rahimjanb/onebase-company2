using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Documents;
using OneBase.Infrastructure.Persistence;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace OneBase.AI.Tests;

/// <summary>
/// Инвойс поставщика → КП: разбор двух видов PDF по образцам двух видов (Quote Tipper Tie и Offer REX-Technologie; в Fixtures — слова
/// с координатами в той же раскладке, что даёт PdfWordReader; номера, даты, серийные номера, цены и реквизиты вымышленные), чтение слов PDF, единицы, артикулы, проверка сумм.
/// </summary>
public class SupplierInvoiceParserTests
{
    private static IReadOnlyList<PdfTextPage> Fixture(string name)
    {
        var json = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));
        return json.EnumerateArray().Select(p => new PdfTextPage(p.GetProperty("n").GetInt32(),
            p.GetProperty("w").EnumerateArray().Select(w => new PdfTextWord(w[0].GetString()!, w[1].GetDouble(), w[2].GetDouble())).ToList())).ToList();
    }

    [Fact]
    public void Tipper_Tie_quote_gives_lines_equipment_terms_and_totals()
    {
        var inv = SupplierInvoiceParser.Parse(Fixture("invoice-jbt.json"))!;
        Assert.Equal(("jbt", "TIPPER TIE TECHNOPACK GmbH", "10000555", new DateOnly(2026, 11, 18), "EUR", 4_091.00m),
            (inv.Format, inv.Supplier, inv.Number, inv.Date!.Value, inv.Currency, inv.Total!.Value));
        Assert.Equal(("payment in advance", "ex work"), (inv.PaymentTerms, inv.DeliveryTerms));
        var group = Assert.Single(inv.Groups);
        Assert.Equal(("TT 1815 SWIPER", "100.201"), (group.Label, group.Serial));

        Assert.Equal(["490017360", "772225", "286242", "SK2751"], inv.Lines.Select(l => l.Article));
        Assert.All(inv.Lines, l => Assert.Equal((SupplierInvoiceKind.Item, 0, 1m, "St"), (l.Kind, l.Group, l.Quantity, l.Unit)));
        var first = inv.Lines[0];
        Assert.Equal(("casing brake 36 TT18, compl.", 815m, 815m, "DE", "84229090", 0.55m, "replacemewnt for 65G660"),
            (first.Name, first.UnitPrice, first.Total, first.Country, first.Tariff, first.Weight, first.Note));
        Assert.Equal(("Wartungssatz TT1815", 3_242m), (inv.Lines[3].Name, inv.Lines[3].Total));
        Assert.Equal(inv.Total, inv.Lines.Sum(l => l.Total));
        Assert.DoesNotContain(inv.Lines, CrmService.InvoiceMismatch);
    }

    [Fact]
    public void Rex_offer_reads_all_pages_with_discount_machines_notes_and_fees()
    {
        var inv = SupplierInvoiceParser.Parse(Fixture("invoice-rex.json"))!;
        Assert.Equal(("rex", "REX-Technologie GmbH & Co. KG", "AN-1000101", new DateOnly(2026, 11, 3), "EUR", 4_685.28m),
            (inv.Format, inv.Supplier, inv.Number, inv.Date!.Value, inv.Currency, inv.Total!.Value));
        Assert.Equal(("100% pre-payment", "CPT - Carriage paid to"), (inv.PaymentTerms, inv.DeliveryTerms));
        Assert.Equal([("RVF 327", "1201 0125"), ("FB 100", "202 0125"), ("UFM 300", "303 0225")], inv.Groups.Select(g => (g.Label, g.Serial!)));

        // 45 позиций с 8 страниц, суммы — после скидки 25 %; сумма строк = «Total price in EUR».
        Assert.Equal(Enumerable.Range(1, 45), inv.Lines.Select(l => l.Pos));
        Assert.Equal(inv.Total, inv.Lines.Sum(l => l.Total));
        Assert.DoesNotContain(inv.Lines, CrmService.InvoiceMismatch);
        var oring = inv.Lines[0];
        Assert.Equal(("8OR00006,A1", "o-ring", 1m, "PCS", 1.05m, 25m, 0.79m, 0, "VN"),
            (oring.Article, oring.Name, oring.Quantity, oring.Unit, oring.UnitPrice, oring.Discount!.Value, oring.Total, oring.Group!.Value, oring.Country));
        Assert.Equal(("L", "Preference valid with exception of GB and JP"), (inv.Lines[2].Unit, inv.Lines[2].Note));
        Assert.Equal((3m, 2.70m, 6.08m), (inv.Lines[20].Quantity, inv.Lines[20].UnitPrice, inv.Lines[20].Total)); // 3 × 2,70 × 0,75 = 6,075 → 6,08
        Assert.Equal(("M", 8.10m), (inv.Lines[37].Unit, inv.Lines[37].Total));
        Assert.Equal([0, 6, 21, 14], new[] { -1, 0, 1, 2 }.Select(g => inv.Lines.Take(41).Count(l => (l.Group ?? -1) == g)));

        // Расходы — позициями без тарифа с весом 0: сертификат происхождения ×2, упаковка, фрахт; остальные 41 — позиции.
        Assert.Equal(41, inv.Lines.Count(l => l.Kind == SupplierInvoiceKind.Item));
        Assert.Equal([SupplierInvoiceKind.Certificate, SupplierInvoiceKind.Certificate, SupplierInvoiceKind.Packing, SupplierInvoiceKind.Freight],
            inv.Lines.Skip(41).Select(l => l.Kind));
        Assert.Equal("Adjustment for AB-1000102", inv.Lines[42].Note);
        Assert.Equal(693m, inv.Lines.Skip(41).Sum(l => l.Total));
    }

    [Fact]
    public void Other_layouts_are_not_guessed()
    {
        var page = new PdfTextPage(1, [new("Invoice", 50, 800), new("No.", 100, 800), new("123", 130, 800), new("1", 50, 700), new("Bolt", 80, 700), new("10,00", 300, 700)]);
        Assert.Null(SupplierInvoiceParser.Parse([page]));
    }

    [Fact]
    public void Article_keys_units_makers_and_line_check()
    {
        Assert.Equal(["8OR00006A1", "8OR00006"], CrmService.ArticleKeys("8OR00006,A1"));
        Assert.Equal(["SK2751"], CrmService.ArticleKeys("SK2751"));
        Assert.True(CrmService.IsMaker("REX-Technologie GmbH & Co. KG", "REX"));
        Assert.True(CrmService.IsMaker("TIPPER TIE TECHNOPACK GmbH", "Tipper Tie"));
        Assert.False(CrmService.IsMaker("TIPPER TIE TECHNOPACK GmbH", "ULMA"));
        Assert.False(CrmService.IsMaker("REXROTH AG", "REX"));
        Assert.Equal(["шт.", "шт.", "л", "м", "тыс. шт.", "Box"], new[] { "PCS", "St", "L", "M", "kst", "Box" }.Select(CrmService.QuoteUnit));

        SupplierInvoiceLine Line(decimal qty, decimal price, decimal? discount, decimal total) =>
            new(1, null, SupplierInvoiceKind.Item, "A", "A", qty, "PCS", price, discount, total, null, null, null, null);
        Assert.False(CrmService.InvoiceMismatch(Line(3, 2.70m, 25, 6.08m)));
        Assert.False(CrmService.InvoiceMismatch(Line(1, 815, null, 815)));
        Assert.True(CrmService.InvoiceMismatch(Line(2, 9.45m, 25, 18.90m)));
    }

    [Fact]
    public void Pdf_reader_gives_words_with_baselines_and_refuses_what_is_not_a_text_pdf()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        page.AddText("Quote:", 12, new PdfPoint(27, 780), font);
        page.AddText("Grand Total: EUR 4.091,00", 10, new PdfPoint(374, 276), font);
        var pages = new PdfWordReader().Read(builder.Build(), 50);
        var words = Assert.Single(pages).Words;
        Assert.Equal(["Quote:", "Grand", "Total:", "EUR", "4.091,00"], words.Select(w => w.Text));
        Assert.InRange(words[0].X, 27d, 28.5d); // левый край глифа «Q» — чуть правее точки начала строки
        Assert.Equal(780d, words[0].Y);
        Assert.All(words.Skip(1), w => Assert.Equal(276d, w.Y));

        var reader = new PdfWordReader();
        Assert.Contains("не PDF", Assert.Throws<FieldValidationException>(() => reader.Read("PK\u0003\u0004 таблица"u8.ToArray(), 50)).Message);
        var blank = new PdfDocumentBuilder();
        blank.AddPage(PageSize.A4);
        Assert.Contains("нет текста", Assert.Throws<FieldValidationException>(() => reader.Read(blank.Build(), 50)).Message);
        var two = new PdfDocumentBuilder();
        two.AddPage(PageSize.A4);
        two.AddPage(PageSize.A4);
        Assert.Contains("до 1 страниц", Assert.Throws<FieldValidationException>(() => reader.Read(two.Build(), 1)).Message);
    }
}

/// <summary>
/// Инвойс поставщика и КП на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): русские названия из каталога — у детали
/// производителя-поставщика, не у чужой с тем же артикулом; закупка после скидки; поле «Инвойс поставщика» в КП — сохраняется, ищется,
/// переходит в копию, null не меняет, пусто — стирает.
/// </summary>
public class CrmQuoteInvoiceDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static IEnumerable<PdfTextWord> Row(double y, params (string Text, double X)[] words) => words.Select(w => new PdfTextWord(w.Text, w.X, y));

    /// <summary>Offer REX на одной странице: две позиции (вторая — с ошибкой в сумме) и фрахт, группа по оборудованию.</summary>
    private static PdfTextPage RexPage(string tag) => new(1,
    [
        .. Row(734, ("REX-Technologie", 420), ("GmbH", 488), ("&", 515), ("Co.", 523), ("KG", 538)),
        .. Row(567, ("OFFER-NO.", 72), ("AN-1", 273), ("Thalgau,", 447), ("03.11.2026", 498)),
        .. Row(503, ("Pos.", 72), ("Article", 95), ("no.", 125), ("Quantity", 317), ("Dim.", 362), ("Price", 413), ("Total", 512)),
        .. Row(455, ("For", 95), ("RVF", 113), ("327,", 136), ("s/n:", 158), ("1201", 179), ("0125", 204)),
        .. Row(426, ("1.", 72), ($"Q{tag}01,A1", 95), ("2,00", 334), ("PCS", 362), ("10,00", 447), ("15,00", 536)),
        .. Row(414, ("o-ring", 95)),
        .. Row(403, ("VN", 95), ("EU", 126), ("preferencial", 140), ("origin:", 184), ("no", 208), ("40169300", 266), ("0,001", 363), ("kg", 386), ("-25,00", 449)),
        .. Row(374, ("2.", 72), ($"Q{tag}02,A1", 95), ("1,00", 334), ("PCS", 362), ("5,00", 447), ("4,00", 536)),
        .. Row(362, ("plate", 95)),
        .. Row(351, ("AT", 95), ("EU", 126), ("preferencial", 140), ("origin:", 184), ("no", 208), ("84389000", 266), ("0,1", 368), ("kg", 386), ("-25,00", 449)),
        .. Row(322, ("3.", 72), ("910200", 95), ("1,00", 334), ("PCS", 362), ("50,00", 441), ("50,00", 531)),
        .. Row(310, ("Freight", 95), ("charges", 128), ("DHL", 167)),
        .. Row(299, ("0,000", 363), ("kg", 386)),
        .. Row(100, ("Total", 339), ("price", 371), ("in", 403), ("EUR", 417), ("69,00", 517)),
    ]);

    [PostgresFact]
    public async Task Catalog_names_come_from_the_suppliers_own_parts_and_costs_are_after_discount()
    {
        var s = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var rex = await db.CrmDictionary.FirstOrDefaultAsync(d => d.Kind == CrmDictionaryKind.Manufacturer && d.Name == "REX");
            if (rex is null)
            {
                rex = new CrmDictionaryItem { Kind = CrmDictionaryKind.Manufacturer, Name = "REX" };
                db.CrmDictionary.Add(rex);
            }

            var other = new CrmDictionaryItem { Kind = CrmDictionaryKind.Manufacturer, Name = $"ULMA {s}" };
            db.CrmDictionary.Add(other);
            db.CrmCatalogParts.AddRange(
                new CrmCatalogPart { Manufacturer = rex, Article = $"Q{s}01", ArticleKey = $"Q{s}01", Name = "o-ring", NameRu = $"уплотнительное кольцо {s}" },
                new CrmCatalogPart { Manufacturer = other, Article = $"Q{s}01", ArticleKey = $"Q{s}01", NameRu = "чужая деталь" },
                new CrmCatalogPart { Manufacturer = other, Article = $"Q{s}02", ArticleKey = $"Q{s}02", NameRu = "только у другого завода" });
            await db.SaveChangesAsync();
        }

        CrmQuoteInvoice inv;
        using (var scope = fixture.Services.CreateScope())
        {
            inv = await scope.ServiceProvider.GetRequiredService<CrmService>().QuoteInvoiceAsync([RexPage(s)], default);
        }

        Assert.Equal(("rex", "AN-1", "EUR", 69m, 69m), (inv.Format, inv.Number, inv.Currency, inv.Total!.Value, inv.LinesTotal));
        Assert.Equal(("RVF 327", "1201 0125"), (Assert.Single(inv.Groups).Label, inv.Groups[0].Serial));
        var (a, b, fee) = (inv.Lines[0], inv.Lines[1], inv.Lines[2]);
        Assert.Equal(("Item", $"уплотнительное кольцо {s}", "шт.", 7.5m, 25m, false), (a.Kind, a.CatalogName, a.Unit, a.UnitCost, a.Discount!.Value, a.Mismatch));
        Assert.Equal(("Item", (string?)null, true), (b.Kind, b.CatalogName, b.Mismatch)); // артикул есть только у чужого завода; 5 × 0,75 ≠ 4
        Assert.Equal(("Freight", (string?)null, 50m), (fee.Kind, fee.CatalogName, fee.UnitCost));
    }

    [PostgresFact]
    public async Task Supplier_invoice_of_a_quote_is_saved_searched_copied_kept_and_cleared()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 15, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var head = new User { Login = $"qi-head-{s}", FullName = $"Руководитель {s}" };
        Guid region;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.Add(head);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(new CrmContext(head.Id, true), default);
            region = await db.CrmDictionary.Where(d => d.Kind == CrmDictionaryKind.Region && d.Name == "г. Ташкент").Select(d => d.Id).FirstAsync();
        }

        var ctx = new CrmContext(head.Id, true);
        async Task<T> Crm<T>(Func<CrmService, Task<T>> act)
        {
            using var scope = fixture.Services.CreateScope();
            return await act(scope.ServiceProvider.GetRequiredService<CrmService>());
        }

        var client = await Crm(c => c.CreateClientAsync(ctx, new CrmClientInput($"Колбасный цех {s}", null, null, null, null, region, null, null, null, null,
            null, null, null, null, null, null), default));
        var draft = await Crm(c => c.QuoteDraftAsync(ctx, client, default));
        CrmQuoteInput Input(string? invoice) => new(client, null, null, draft.Date, draft.ValidUntil, draft.BuyerName, draft.BuyerCity, null, 12, 40, 10, 1000, 14_000, null,
            602, "EUR", null, null, null, null, [new(null, "Order", "8OR00006,A1", "уплотнительное кольцо", 1, "шт.", 0.675m, "EUR", null, null)],
            SupplierInvoice: invoice);

        var ref1 = $"REX-Technologie № AN-{s}, 03.11.2026";
        var id = await Crm(c => c.CreateQuoteAsync(ctx, Input(ref1), default));
        Assert.Equal(ref1, (await Crm(c => c.GetQuoteAsync(ctx, id, default))).SupplierInvoice);
        var found = await Crm(c => c.SearchQuotesAsync(ctx, new CrmQuoteSearch($"an-{s}", null, null, null, false, null, null, 1, 50), default));
        Assert.Equal(id, Assert.Single(found.Items).Id);

        var copy = await Crm(c => c.CopyQuoteAsync(ctx, id, default));
        Assert.Equal(ref1, (await Crm(c => c.GetQuoteAsync(ctx, copy, default))).SupplierInvoice);

        await Crm(async c => { await c.UpdateQuoteAsync(ctx, id, Input(null), default); return 0; });
        Assert.Equal(ref1, (await Crm(c => c.GetQuoteAsync(ctx, id, default))).SupplierInvoice); // null — не менять
        await Crm(async c => { await c.UpdateQuoteAsync(ctx, id, Input(""), default); return 0; });
        Assert.Null((await Crm(c => c.GetQuoteAsync(ctx, id, default))).SupplierInvoice);
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(async c => { await c.UpdateQuoteAsync(ctx, id, Input(new string('x', 501)), default); return 0; }));
    }
}
