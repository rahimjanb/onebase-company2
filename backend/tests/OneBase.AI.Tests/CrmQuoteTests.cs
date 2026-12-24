using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Цена КП (CrmQuoteMath, ТЗ «Новое КП»): маржа в цене (÷ (1 − маржа)), своя у строки и может быть меньше нуля; пошлина — от закупки; доля
/// сертификата и логистики пропорционально закупке; округление вверх до шага; цена вручную и маржа от неё; прибыль и наценка; НДС сверху;
/// курсы; контрольный пример ТЗ; номер «ДД/ММ-N» и срок действия; курс ЦБ из ответа cbu.uz.
/// </summary>
public class CrmQuoteMathTests
{
    private static QuoteCalcParams Params(decimal margin = 40, decimal? eur = 14_000, decimal overhead = 0, decimal roundTo = 1000) =>
        new(margin, 10, roundTo, 12, eur, 12_800, overhead, "EUR");

    [Fact]
    public void Order_parts_get_duty_on_purchase_and_share_of_certificate_and_logistics_then_margin_in_price()
    {
        // A 100 €, B 300 €, сертификат и логистика 80 € → доли 20 и 60; пошлина 10 % от закупки; маржа 40 % в цене.
        var r = CrmQuoteMath.Calculate(Params(overhead: 80), [
            new(CrmQuoteLineSource.Order, 1, 100, "EUR", null, null),
            new(CrmQuoteLineSource.Order, 1, 300, "EUR", null, null),
        ]);
        Assert.Equal(1_820_000m, r.Lines[0].LandedCost);  // 100 + 10 + 20 = 130 € × 14 000
        Assert.Equal(5_460_000m, r.Lines[1].LandedCost);  // 300 + 30 + 60 = 390 €
        Assert.Equal(3_034_000m, r.Lines[0].Price);       // 130 € ÷ 0,6 = 3 033 333,33 → вверх до тысячи
        Assert.Equal(9_100_000m, r.Lines[1].Price);       // 390 € ÷ 0,6 = 650 €
        Assert.Equal((12_134_000m, 1_456_080m, 13_590_080m), (r.Subtotal, r.VatAmount, r.Total));
        Assert.Equal(40m, r.Margin);
    }

    [Fact]
    public void Control_example_of_the_spec_gives_exact_numbers()
    {
        // ТЗ «Новое КП», «Контрольный пример»: EUR 13 900, пошлина 10 %, логистика 3 900 000 сум, округление 1 000, НДС 12 %, маржа КП 40 %.
        var p = new QuoteCalcParams(40, 10, 1000, 12, 13_900, null, 3_900_000, "UZS");
        var r = CrmQuoteMath.Calculate(p, [
            new(CrmQuoteLineSource.Order, 2, 1_850, "EUR", 35, null),        // A — нож куттера, под заказ, маржа 35 %
            new(CrmQuoteLineSource.Stock, 4, 1_700_000, "UZS", 50, null),    // B — решётка, со склада, маржа 50 %
            new(CrmQuoteLineSource.Order, 1, 1_150, "EUR", null, 30_000_000), // C — ремкомплект, под заказ, цена вручную
        ]);
        var (a, b, c) = (r.Lines[0], r.Lines[1], r.Lines[2]);
        // Доли логистики точно: A 3 900 000 × 51 430 000 ÷ 67 415 000 = 2 975 257,73, C 924 742,27 (в ТЗ округлены до 2 975 259 и 924 741 —
        // себестоимость и прибыль строк расходятся с ТЗ на 1–2 сум; цены, итоги, маржа, наценка и НДС совпадают точно).
        Assert.Equal(29_774_128.87m, a.LandedCost);                     // 25 715 000 + 2 571 500 + 1 487 628,87
        Assert.Equal((45_807_000m, 91_614_000m), (a.Price, a.Amount));  // 45 806 352 → вверх до 1 000
        Assert.Equal(32_065_742m, Math.Round(a.Profit!.Value));
        Assert.Equal((1_700_000m, 3_400_000m, 13_600_000m, 6_800_000m), (b.LandedCost!.Value, b.Price, b.Amount, b.Profit!.Value));
        Assert.Equal(18_508_242.27m, c.LandedCost);                     // 15 985 000 + 1 598 500 + 924 742,27
        Assert.Equal((30_000_000m, 38.3m), (c.Price, c.Margin!.Value)); // маржа от цены вручную
        Assert.Equal(11_491_758m, Math.Round(c.Profit!.Value));
        Assert.Equal((135_214_000m, 84_856_500m, 50_357_500m), (r.Subtotal, r.CostTotal, r.Profit!.Value));
        Assert.Equal((37.2m, 59.3m), (r.Margin!.Value, r.Markup!.Value));
        Assert.Equal((16_225_680m, 151_439_680m), (r.VatAmount, r.Total));
        // До плана 40 %: −2,8 п. п., не хватает 3 728 100 сум прибыли.
        Assert.Equal(-2.8m, Math.Round(r.Margin.Value - p.MarginPercent, 1));
        Assert.Equal(3_728_100m, r.Subtotal * p.MarginPercent / 100 - r.Profit.Value);
    }

    [Fact]
    public void Line_margin_below_zero_sells_at_a_loss_and_manual_price_below_cost_is_a_negative_margin()
    {
        var r = CrmQuoteMath.Calculate(Params(roundTo: 0), [
            new(CrmQuoteLineSource.Stock, 1, 100_000, "UZS", -25, null),
            new(CrmQuoteLineSource.Stock, 2, 100_000, "UZS", null, 80_000),
        ]);
        Assert.Equal((80_000m, -25m, -20_000m), (r.Lines[0].Price, r.Lines[0].Margin!.Value, r.Lines[0].Profit!.Value)); // 100 000 ÷ 1,25
        Assert.Equal((-25m, -40_000m), (r.Lines[1].Margin!.Value, r.Lines[1].Profit!.Value));
        Assert.Equal((-60_000m, -25m, -20m), (r.Profit!.Value, r.Margin!.Value, r.Markup!.Value));
        var tooLow = Assert.Throws<FieldValidationException>(() => CrmQuoteMath.Calculate(Params(), [new(CrmQuoteLineSource.Stock, 1, 10, "UZS", -101, null)]));
        Assert.Contains("от -100 до 95", tooLow.Message);
        Assert.Equal(100_000m, CrmQuoteMath.PriceAt(70_000, 30, 1000));
        Assert.Equal(166_667m, CrmQuoteMath.PriceAt(100_000, 40, 0));
    }

    [Fact]
    public void Central_bank_rate_is_read_per_unit_with_its_own_date()
    {
        const string eur = """[{"id":1,"Code":"978","Ccy":"EUR","Nominal":"1","Rate":"13022.56","Diff":"-49.43","Date":"18.12.2026"}]""";
        Assert.Equal(new CrmQuoteRate(13_022.56m, new DateOnly(2026, 12, 18)), CbuRates.Parse(eur, "EUR"));
        Assert.Equal(new CrmQuoteRate(1_234.5m, new DateOnly(2026, 12, 19)),
            CbuRates.Parse("""[{"Ccy":"RUB","Nominal":"10","Rate":"12345","Date":"19.12.2026"}]""", "RUB"));
        Assert.Null(CbuRates.Parse(eur, "USD"));
        Assert.Null(CbuRates.Parse("<html>", "EUR"));
        Assert.Null(CbuRates.Parse("""{"error":"x"}""", "EUR"));
        Assert.Equal("https://cbu.uz/ru/arkhiv-kursov-valyut/json/EUR/2026-12-21/", CbuRates.Url("EUR", new DateOnly(2026, 12, 21)));
    }

    [Fact]
    public void Overhead_follows_line_cost_times_quantity()
    {
        // 2 × 100 € и 1 × 200 €: закупка 200 и 200 → по 40 € из 80; на единицу первой — 20 €; пошлина 10 % — от закупки.
        var r = CrmQuoteMath.Calculate(Params(overhead: 80, margin: 0, roundTo: 0), [
            new(CrmQuoteLineSource.Order, 2, 100, "EUR", null, null),
            new(CrmQuoteLineSource.Order, 1, 200, "EUR", null, null),
        ]);
        Assert.Equal((100m + 10 + 20) * 14_000, r.Lines[0].LandedCost);
        Assert.Equal((200m + 20 + 40) * 14_000, r.Lines[1].LandedCost);
    }

    [Fact]
    public void Stock_parts_have_no_duty_and_price_is_rounded_up_to_the_step()
    {
        var r = CrmQuoteMath.Calculate(Params(overhead: 50), [
            new(CrmQuoteLineSource.Stock, 1, 38_953_800, "UZS", null, null),
            new(CrmQuoteLineSource.Stock, 3, 100_000, "UZS", null, null),
            new(CrmQuoteLineSource.Order, 1, 10, "EUR", null, null),
        ]);
        Assert.Equal(64_923_000m, r.Lines[0].Price);   // 38 953 800 ÷ 0,6 — ровно
        Assert.Equal(167_000m, r.Lines[1].Price);      // 166 666,67 → вверх до тысячи
        Assert.Equal(501_000m, r.Lines[1].Amount);
        Assert.Equal(100_000m, r.Lines[1].LandedCost); // доля логистики — только позициям под заказ
        Assert.Equal(40.1m, r.Lines[1].Margin);        // округление вверх не уменьшает маржу
    }

    [Fact]
    public void Line_margin_overrides_quote_margin_and_manual_price_is_taken_as_is()
    {
        var p = Params(margin: 30);
        var r = CrmQuoteMath.Calculate(p, [
            new(CrmQuoteLineSource.Stock, 1, 70_000, "UZS", null, null),
            new(CrmQuoteLineSource.Stock, 1, 70_000, "UZS", 50, null),
            new(CrmQuoteLineSource.Stock, 1, 70_000, "UZS", null, 400_000),
            new(CrmQuoteLineSource.Manual, 8, null, "UZS", null, 700_000),
        ]);
        Assert.Equal(100_000m, r.Lines[0].Price);
        Assert.Equal(140_000m, r.Lines[1].Price);
        Assert.Equal((400_000m, 82.5m), (r.Lines[2].Price, r.Lines[2].Margin!.Value));
        Assert.Equal((5_600_000m, (decimal?)null), (r.Lines[3].Amount, r.Lines[3].Margin));
        Assert.Equal(210_000m, r.CostTotal);
        Assert.Equal(Math.Round((640_000m - 210_000m) / 640_000m * 100, 1), r.Margin); // маржа КП — по строкам с закупкой
    }

    [Fact]
    public void Sample_totals_vat_on_top()
    {
        var r = CrmQuoteMath.Calculate(Params(), [
            new(CrmQuoteLineSource.Order, 1, null, "EUR", null, 64_923_000),
            new(CrmQuoteLineSource.Order, 1, null, "EUR", null, 400_000),
            new(CrmQuoteLineSource.Order, 1, null, "EUR", null, 357_000),
            new(CrmQuoteLineSource.Order, 1, null, "EUR", null, 18_040_000),
        ]);
        Assert.Equal((83_720_000m, 10_046_400m, 93_766_400m), (r.Subtotal, r.VatAmount, r.Total));
    }

    [Fact]
    public void Missing_rate_cost_or_order_lines_are_explained()
    {
        var noRate = Assert.Throws<FieldValidationException>(() => CrmQuoteMath.Calculate(Params(eur: null), [new(CrmQuoteLineSource.Order, 1, 10, "EUR", null, null)]));
        Assert.Contains("курс EUR", noRate.Message);
        var noCost = Assert.Throws<FieldValidationException>(() => CrmQuoteMath.Calculate(Params(), [new(CrmQuoteLineSource.Stock, 1, null, "UZS", null, null)]));
        Assert.Contains("Строка 1: укажите закупку или цену", noCost.Message);
        var noOrder = Assert.Throws<FieldValidationException>(() => CrmQuoteMath.Calculate(Params(overhead: 80), [new(CrmQuoteLineSource.Stock, 1, 10, "UZS", null, null)]));
        Assert.Contains("под заказ", noOrder.Message);
        Assert.Throws<FieldValidationException>(() => CrmQuoteMath.Calculate(Params(), [new(CrmQuoteLineSource.Stock, 1, 10, "UZS", 100, null)]));
    }

    [Fact]
    public void Number_and_default_validity()
    {
        Assert.Equal("15/12-2", CrmQuoteMath.Number(new DateOnly(2026, 12, 15), 2));
        Assert.Equal("05/01-11", CrmQuoteMath.Number(new DateOnly(2027, 1, 5), 11));
        Assert.Equal(new DateOnly(2026, 12, 31), CrmQuoteMath.ValidUntil(new DateOnly(2026, 12, 15), null));
        Assert.Equal(new DateOnly(2026, 12, 29), CrmQuoteMath.ValidUntil(new DateOnly(2026, 12, 15), 14));
    }
}

/// <summary>
/// КП на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): номера за день, покупатель и оборудование клиента, права менеджера,
/// выставление только с реквизитами и снимок реквизитов, правка выставленного — с причиной и «было → стало», отказ и отмена — с причиной,
/// удаления нет, копия — новый черновик.
/// </summary>
public class CrmQuoteDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private sealed record People(User Head, User Anna, User Boris, string Tag);

    private async Task<People> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 15, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        User Person(string login, string name) => new() { Login = $"{login}-{s}", FullName = $"{name} {s}" };
        var people = new People(Person("q-head", "Руководитель"), Person("q-anna", "Анна"), Person("q-boris", "Борис"), s);
        db.Users.AddRange(people.Head, people.Anna, people.Boris);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(Head(people), default);
        return people;
    }

    private static CrmContext Head(People p) => new(p.Head.Id, true);

    private static CrmContext Anna(People p) => new(p.Anna.Id, false);

    private static CrmContext Boris(People p) => new(p.Boris.Id, false);

    private async Task<T> Crm<T>(Func<CrmService, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<CrmService>());
    }

    private async Task Crm(Func<CrmService, Task> act)
    {
        using var scope = fixture.Services.CreateScope();
        await act(scope.ServiceProvider.GetRequiredService<CrmService>());
    }

    private static CrmQuoteInput Quote(Guid client, CrmQuoteDraft draft, IReadOnlyList<CrmQuoteLineInput> lines, string? number = null, string? reason = null,
        decimal margin = 40) =>
        new(client, draft.Equipment.FirstOrDefault()?.Id, number, draft.Date, draft.ValidUntil, draft.BuyerName, draft.BuyerCity, draft.Equipment.FirstOrDefault()?.Text,
            12, margin, 10, 1000, 14_000, null, 80, "EUR", "100% предоплата", "3 недели", "До склада покупателя", null, lines, reason);

    private static readonly CrmQuoteLineInput[] Parts =
    [
        new(null, "Order", "A-1", "Деталь A", 1, "шт.", 100, "EUR", null, null),
        new(null, "Order", "B-2", "Деталь B", 1, "шт.", 300, "EUR", null, null),
    ];

    [PostgresFact]
    public async Task Quote_lifecycle_numbers_rights_snapshot_reasons_and_no_delete()
    {
        var p = await SeedAsync();
        Guid region;
        using (var scope = fixture.Services.CreateScope())
        {
            region = await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().CrmDictionary
                .Where(d => d.Kind == CrmDictionaryKind.Region && d.Name == "г. Ташкент").Select(d => d.Id).FirstAsync();
        }

        var client = await Crm(c => c.CreateClientAsync(Anna(p), new CrmClientInput($"Мясокомбинат {p.Tag}", null, null, null, null, region, null, null, null, null,
            null, null, null, null, null, null), default));
        await Crm(c => c.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, null, "TT 1512 Compact", "100.202", null, null, new DateOnly(2027, 6, 1), null, null),
            default));

        // Заготовка: номер за день, срок — до конца месяца, покупатель и город — из карточки, оборудование — строкой.
        var draft = await Crm(c => c.QuoteDraftAsync(Anna(p), client, default));
        Assert.Equal(new DateOnly(2026, 12, 31), draft.ValidUntil);
        Assert.Equal(($"Мясокомбинат {p.Tag}", "г. Ташкент"), (draft.BuyerName, draft.BuyerCity));
        Assert.Equal("TT 1512 Compact, S/N 100.202", Assert.Single(draft.Equipment).Text);

        var first = await Crm(c => c.CreateQuoteAsync(Anna(p), Quote(client, draft, Parts), default));
        var second = await Crm(c => c.CreateQuoteAsync(Anna(p), Quote(client, draft, Parts), default));
        var q1 = await Crm(c => c.GetQuoteAsync(Anna(p), first, default));
        var q2 = await Crm(c => c.GetQuoteAsync(Anna(p), second, default));
        Assert.Matches(@"^15/12-\d+$", q1.Number);
        Assert.Equal(int.Parse(q1.Number.Split('-')[1]) + 1, int.Parse(q2.Number.Split('-')[1]));
        Assert.Equal(("Draft", 12_134_000m, 1_456_080m, 13_590_080m, 40m), (q1.Status, q1.Subtotal, q1.VatAmount, q1.Total, q1.Margin));
        Assert.Equal((3_034_000m, 9_100_000m), (q1.Lines[0].Price, q1.Lines[1].Price));
        Assert.Equal((40m, (decimal?)null), (q1.Lines[0].MarginPercent!.Value, q1.Lines[0].PriceOverride)); // своя маржа не задана — маржа КП
        Assert.True(q1.CanEdit);
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CreateQuoteAsync(Anna(p), Quote(client, draft, Parts, number: q1.Number), default)));

        // Чужой клиент: Борис не правит, не выставляет; реквизиты — только руководитель.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.UpdateQuoteAsync(Boris(p), first, Quote(client, draft, Parts), default)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.SetQuoteStatusAsync(Boris(p), first, new("Sent", null), default)));
        var settings = new CrmQuoteSettingsInput($"ООО «Поставщик {p.Tag}»", "300 000 001", "г. Ташкент, ул. Первая, 1", "2020 8000 0000 0000 0001", "Банк", "00001",
            "г. Ташкент, ул. Вторая, 2", "+998 90 000 00 00", "info@example.uz", "www.example.uz", "Иванов И. И.", "Директор", null, "#2C7C58", 12, 40, 10, 1000,
            "100% предоплата", "3 недели", "До склада", null);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.SaveQuoteSettingsAsync(Anna(p), settings, default)));

        // Черновик правится без причины; выставить можно только с реквизитами.
        await Crm(c => c.UpdateQuoteAsync(Anna(p), first, Quote(client, draft, Parts, number: q1.Number, margin: 30), default));
        Assert.Equal(2_600_000m, (await Crm(c => c.GetQuoteAsync(Anna(p), first, default))).Lines[0].Price); // 1 820 000 ÷ 0,7
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            if (await db.CrmQuoteSettings.FirstOrDefaultAsync(x => x.Id == 1) is { } stale)
            {
                db.CrmQuoteSettings.Remove(stale);
                await db.SaveChangesAsync();
            }
        }

        var noSupplier = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.SetQuoteStatusAsync(Anna(p), first, new("Sent", null), default)));
        Assert.Contains("реквизиты", noSupplier.Message);
        await Crm(c => c.SaveQuoteSettingsAsync(Head(p), settings, default));
        await Crm(c => c.SetQuoteStatusAsync(Anna(p), first, new("Sent", null), default));

        // Снимок реквизитов: смена настроек не меняет выставленное КП, черновик берёт новые.
        await Crm(c => c.SaveQuoteSettingsAsync(Head(p), settings with { SupplierName = "Другое название" }, default));
        var sent = await Crm(c => c.GetQuoteAsync(Anna(p), first, default));
        Assert.Equal(("Sent", $"ООО «Поставщик {p.Tag}»", "#2c7c58"), (sent.Status, sent.Supplier.Name, sent.Supplier.AccentColor));
        Assert.Equal("Другое название", (await Crm(c => c.GetQuoteAsync(Anna(p), second, default))).Supplier.Name);

        // Правка выставленного — с причиной; без изменений — без записи; «было → стало» — в журнале.
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.UpdateQuoteAsync(Anna(p), first, Quote(client, draft, Parts, number: sent.Number), default)));
        await Crm(c => c.UpdateQuoteAsync(Anna(p), first, Quote(client, draft, Parts, number: sent.Number, margin: 30, reason: "без изменений"), default));
        var cheaper = Parts.Select(l => l with { MarginPercent = 25 }).ToList();
        await Crm(c => c.UpdateQuoteAsync(Anna(p), first, Quote(client, draft, cheaper, number: sent.Number, margin: 30, reason: "скидка клиенту"), default));
        var edited = await Crm(c => c.GetQuoteAsync(Anna(p), first, default));
        Assert.Equal(25m, edited.Lines[0].MarginPercent);
        var update = Assert.Single(edited.Changes, ch => ch.Action == "update");
        Assert.Equal("скидка клиенту", update.Reason);
        using var before = System.Text.Json.JsonDocument.Parse(update.Before!);
        using var after = System.Text.Json.JsonDocument.Parse(update.After!);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, before.RootElement.GetProperty("lines")[0].GetProperty("margin").ValueKind);
        Assert.Equal(25m, after.RootElement.GetProperty("lines")[0].GetProperty("margin").GetDecimal());
        Assert.True(after.RootElement.GetProperty("total").GetDecimal() < before.RootElement.GetProperty("total").GetDecimal());

        // Отказ — с причиной; отмена — с причиной; отменённое не правится и не удаляется; копия — новый черновик.
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.SetQuoteStatusAsync(Anna(p), first, new("Rejected", null), default)));
        await Crm(c => c.SetQuoteStatusAsync(Anna(p), first, new("Rejected", "дорого"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.CancelQuoteAsync(Anna(p), first, new CrmCancelInput(null), default)));
        await Crm(c => c.CancelQuoteAsync(Anna(p), first, new CrmCancelInput("ошибка в позициях"), default));
        await Crm(c => c.CancelQuoteAsync(Anna(p), first, new CrmCancelInput("повтор"), default));
        var cancelled = await Crm(c => c.GetQuoteAsync(Anna(p), first, default));
        Assert.Equal(("Cancelled", "ошибка в позициях", false), (cancelled.Status, cancelled.CancelReason, cancelled.CanEdit));
        Assert.Equal(["status", "update", "status", "cancel"], cancelled.Changes.Select(ch => ch.Action).Reverse());
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.UpdateQuoteAsync(Anna(p), first, Quote(client, draft, Parts, reason: "x"), default)));

        var copy = await Crm(c => c.CopyQuoteAsync(Anna(p), first, default));
        var copied = await Crm(c => c.GetQuoteAsync(Anna(p), copy, default));
        Assert.Equal(("Draft", cancelled.Number, 2), (copied.Status, copied.CopiedFrom!.Name, copied.Lines.Count));
        Assert.Equal(25m, copied.Lines[1].MarginPercent);
        var list = await Crm(c => c.SearchQuotesAsync(Anna(p), new CrmQuoteSearch(null, client, null, null, false, null, null, 1, 50), default));
        Assert.Equal(3, list.Total);
    }

    [PostgresFact]
    public async Task Old_prices_open_as_manual_and_cost_margin_profit_stay_internal_without_the_right()
    {
        var p = await SeedAsync();
        var client = await Crm(c => c.CreateClientAsync(Anna(p), new CrmClientInput($"Комбинат {p.Tag}", $"ООО «Комбинат {p.Tag}»", null, null, null, null, null, null,
            null, null, null, null, null, null, null, null), default));
        await Crm(c => c.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, null, "TT 1512 Compact", $"SN-{p.Tag}", null, null, null, null, null), default));

        // Заготовка: покупатель — юр. название; карточка клиента с оборудованием; без права — без маржи по умолчанию.
        var draft = await Crm(c => c.QuoteDraftAsync(Anna(p), client, default));
        Assert.Equal(($"ООО «Комбинат {p.Tag}»", true), (draft.BuyerName, draft.SeesCost));
        Assert.Equal((1, (DateOnly?)null), (draft.ClientCard!.EquipmentCount, draft.ClientCard.LastQuote));
        Assert.Equal($"TT 1512 Compact · S/N SN-{p.Tag}", Assert.Single(draft.ClientCard.Equipment).Label);
        var blind = await Crm(c => c.QuoteDraftAsync(Anna(p), client, default, seesCost: false));
        Assert.Equal((0m, false), (blind.Settings.MarginPercent, blind.SeesCost));

        var input = Quote(client, draft, Parts) with { Warranty = "12 месяцев", Remark = "Цены с доставкой" };
        var id = await Crm(c => c.CreateQuoteAsync(Anna(p), input, default));
        Assert.Equal(new DateOnly(2026, 12, 15), (await Crm(c => c.QuoteClientAsync(client, default))).LastQuote);

        // КП до ТЗ: цены по старой формуле пошлины (3 080 000 и 9 240 000) — открываются «ценой вручную» без потери цен и итогов.
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var lines = await db.CrmQuoteLines.Where(l => l.QuoteId == id).OrderBy(l => l.LineNo).ToListAsync();
            (lines[0].Price, lines[0].Amount, lines[1].Price, lines[1].Amount) = (3_080_000, 3_080_000, 9_240_000, 9_240_000);
            var q = await db.CrmQuotes.FirstAsync(x => x.Id == id);
            (q.Subtotal, q.VatAmount, q.Total) = (12_320_000, 1_478_400, 13_798_400);
            await db.SaveChangesAsync();
        }

        var old = await Crm(c => c.GetQuoteAsync(Anna(p), id, default));
        Assert.Equal((3_080_000m, 3_080_000m, 40m), (old.Lines[0].Price, old.Lines[0].PriceOverride!.Value, old.Lines[0].MarginPercent!.Value));
        Assert.Equal((40.9m, 1_260_000m), (old.Lines[0].Margin!.Value, old.Lines[0].Profit!.Value)); // (3 080 000 − 1 820 000) ÷ 3 080 000
        Assert.Equal((12_320_000m, 13_798_400m, 5_040_000m), (old.Subtotal, old.Total, old.Profit!.Value));
        Assert.Equal(("12 месяцев", "Цены с доставкой"), (old.Warranty, old.Remark));

        // Без права «себестоимость»: ни закупки, ни маржи, ни прибыли, ни снимков в журнале; нижняя граница цены — цена с маржой КП.
        var hidden = await Crm(c => c.GetQuoteAsync(Anna(p), id, default, seesCost: false));
        Assert.All(hidden.Lines, l => Assert.Equal((null, null, null, null, null), (l.UnitCost, l.MarginPercent, l.LandedCost, l.Margin, l.Profit)));
        Assert.Equal((3_034_000m, 9_100_000m), (hidden.Lines[0].PriceFloor!.Value, hidden.Lines[1].PriceFloor!.Value));
        Assert.Equal((0m, 0m, (decimal?)null, (decimal?)null, (decimal?)null, false), (hidden.MarginPercent, hidden.CostTotal, hidden.Margin, hidden.Profit, hidden.Markup, hidden.SeesCost));
        Assert.Equal((12_320_000m, 13_798_400m), (hidden.Subtotal, hidden.Total));
        Assert.Equal(0m, hidden.OrderOverhead); // сумма сертификата и логистики — тоже себестоимость
        Assert.All(hidden.Changes, ch => Assert.Equal((null, null), (ch.Before, ch.After)));

        // Правка без права: прежние цены проходят; закупка, маржа и логистика из формы не меняются; цена ниже границы — нельзя.
        CrmQuoteLineInput Line(CrmQuoteLineView l, decimal? price) =>
            new(l.ItemId, l.Source, l.Article, l.Name, l.Quantity, l.Unit, null, l.CostCurrency, null, price, l.Id);
        var blindInput = input with { MarginPercent = 0, DutyPercent = 0, OrderOverhead = 0, Number = hidden.Number };
        await Crm(c => c.UpdateQuoteAsync(Anna(p), id, blindInput with { Lines = hidden.Lines.Select(l => Line(l, l.PriceOverride)).ToList() }, default, seesCost: false));
        var low = await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.UpdateQuoteAsync(Anna(p), id,
            blindInput with { Lines = [Line(hidden.Lines[0], hidden.Lines[0].PriceOverride), Line(hidden.Lines[1], 9_000_000)] }, default, seesCost: false)));
        Assert.Contains("Строка 2: цена — не ниже 9 100 000 сум", low.Message.Replace('\u00A0', ' ').Replace('\u202F', ' '));
        await Crm(c => c.UpdateQuoteAsync(Anna(p), id,
            blindInput with { Lines = [Line(hidden.Lines[0], hidden.Lines[0].PriceOverride), Line(hidden.Lines[1], 9_500_000)] }, default, seesCost: false));
        var after = await Crm(c => c.GetQuoteAsync(Anna(p), id, default));
        Assert.Equal((40m, 10m, 80m), (after.MarginPercent, after.DutyPercent, after.OrderOverhead));
        Assert.Equal((100m, 300m), (after.Lines[0].UnitCost!.Value, after.Lines[1].UnitCost!.Value));
        Assert.Equal((3_080_000m, 9_500_000m, 12_580_000m), (after.Lines[0].Price, after.Lines[1].Price, after.Subtotal));

        // Копия переносит гарантию и примечание.
        var copied = await Crm(async c => await c.GetQuoteAsync(Anna(p), await c.CopyQuoteAsync(Anna(p), id, default), default));
        Assert.Equal(("12 месяцев", "Цены с доставкой"), (copied.Warranty, copied.Remark));
    }

    [PostgresFact]
    public async Task Quote_for_two_units_links_parts_to_each_unit_and_shows_in_the_unit_history()
    {
        var p = await SeedAsync();
        var client = await Crm(c => c.CreateClientAsync(Anna(p), new CrmClientInput($"Колбасный цех {p.Tag}", null, null, null, null, null, null, null, null, null,
            null, null, null, null, null, null), default));
        var other = await Crm(c => c.CreateClientAsync(Anna(p), new CrmClientInput($"Другой цех {p.Tag}", null, null, null, null, null, null, null, null, null,
            null, null, null, null, null, null), default));
        var cutter = await Crm(c => c.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, null, "RVF 760", $"RVF-{p.Tag}", null, null, null, null, null), default));
        var clipper = await Crm(c => c.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, null, "TT 1512 Compact", $"TT-{p.Tag}", null, null, null, null, null), default));
        var foreign = await Crm(c => c.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(other, null, "K 204", null, null, null, null, null, null), default));
        var draft = await Crm(c => c.QuoteDraftAsync(Anna(p), client, default));
        CrmQuoteLineInput Part(string article, decimal cost, Guid? unit) => new(null, "Order", article, $"Деталь {article}", 1, "шт.", cost, "EUR", null, null,
            EquipmentId: unit);
        var work = new CrmQuoteLineInput(null, "Manual", null, "Монтаж", 1, "усл.", null, "UZS", null, 500_000);

        // Две единицы — по порядку выбора; запчасти — каждой своей, работа — без привязки. Оборудование КП — первая единица.
        var input = Quote(client, draft, [Part("A-1", 100, cutter), Part("B-2", 300, clipper), work]) with
        {
            EquipmentId = null, EquipmentText = "Куттер RVF 760; клипсатор TT 1512", EquipmentIds = [clipper, cutter],
        };
        var id = await Crm(c => c.CreateQuoteAsync(Anna(p), input, default));
        var q = await Crm(c => c.GetQuoteAsync(Anna(p), id, default));
        Assert.Equal([clipper, cutter], q.Units!.Select(u => u.Id));
        Assert.Equal(($"RVF-{p.Tag}", $"TT 1512 Compact · S/N TT-{p.Tag}"), (q.Units![1].Serial, q.Units[0].Label));
        Assert.Equal(clipper, q.EquipmentId);
        Assert.Equal([cutter, clipper, null], q.Lines.Select(l => l.EquipmentId));

        // Чужое оборудование — ни в КП, ни в строке.
        var notOwn = await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.UpdateQuoteAsync(Anna(p), id,
            input with { Number = q.Number, EquipmentIds = [cutter, foreign] }, default)));
        Assert.Contains("не этого клиента", notOwn.Message);
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.UpdateQuoteAsync(Anna(p), id,
            input with { Number = q.Number, Lines = [Part("A-1", 100, foreign)] }, default)));

        // Новая позиция в сохранённом КП (автосохранение после добавления строки) сохраняется — и с привязкой к единице.
        var withIds = q.Lines.Select((l, i) => input.Lines![i] with { Id = l.Id }).ToList();
        await Crm(c => c.UpdateQuoteAsync(Anna(p), id, input with { Number = q.Number, Lines = [.. withIds, Part("C-3", 50, cutter)] }, default));
        q = await Crm(c => c.GetQuoteAsync(Anna(p), id, default));
        Assert.Equal([cutter, clipper, null, cutter], q.Lines.Select(l => l.EquipmentId));

        // Строка для единицы, которой нет в оборудовании КП, — единица добавляется в конец.
        await Crm(c => c.UpdateQuoteAsync(Anna(p), id, input with { Number = q.Number, EquipmentIds = [cutter] }, default));
        q = await Crm(c => c.GetQuoteAsync(Anna(p), id, default));
        Assert.Equal([cutter, clipper], q.Units!.Select(u => u.Id));
        Assert.Equal(cutter, q.EquipmentId);

        // История единицы: КП, только её позиции и их сумма, для каких ещё единиц КП; поиск КП по единице; число КП — в списке оборудования.
        var history = await Crm(c => c.EquipmentQuotesAsync(cutter, default));
        Assert.Equal((cutter, client), (history.Equipment.Id, history.Client.Id));
        var h = Assert.Single(history.Quotes);
        Assert.Equal((q.Number, "Draft", 3, q.Lines[0].Amount), (h.Number, h.Status, h.Lines, h.Amount));
        Assert.Equal(["A-1"], h.Items.Select(l => l.Article));
        Assert.Equal([$"TT 1512 Compact · S/N TT-{p.Tag}"], h.Others);
        Assert.Equal(["B-2"], Assert.Single((await Crm(c => c.EquipmentQuotesAsync(clipper, default))).Quotes).Items.Select(l => l.Article));
        Assert.Empty((await Crm(c => c.EquipmentQuotesAsync(foreign, default))).Quotes);
        var found = await Crm(c => c.SearchQuotesAsync(Anna(p), new CrmQuoteSearch(null, null, null, null, false, null, null, 1, 50, clipper), default));
        Assert.Equal(id, Assert.Single(found.Items).Id);
        var card = await Crm(c => c.GetClientAsync(Anna(p), client, default));
        Assert.All(card.Equipment, e => Assert.Equal(1, e.Quotes));

        // Копия — те же единицы и привязки строк; отменённое КП в истории не показывается.
        var copy = await Crm(c => c.CopyQuoteAsync(Anna(p), id, default));
        var copied = await Crm(c => c.GetQuoteAsync(Anna(p), copy, default));
        Assert.Equal([cutter, clipper], copied.Units!.Select(u => u.Id));
        Assert.Equal([cutter, clipper, null], copied.Lines.Select(l => l.EquipmentId));
        Assert.Equal(2, (await Crm(c => c.EquipmentQuotesAsync(cutter, default))).Quotes.Count);
        await Crm(c => c.CancelQuoteAsync(Anna(p), copy, new CrmCancelInput("дубль"), default));
        Assert.Single((await Crm(c => c.EquipmentQuotesAsync(cutter, default))).Quotes);

        // Выставленное КП: смена единицы у строки — в журнале «было → стало» названиями единиц.
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            (await db.CrmQuotes.FirstAsync(x => x.Id == id)).Status = CrmQuoteStatus.Sent;
            await db.SaveChangesAsync();
        }

        await Crm(c => c.UpdateQuoteAsync(Anna(p), id, input with
        {
            Number = q.Number, EquipmentIds = [cutter, clipper], Lines = [Part("A-1", 100, clipper), Part("B-2", 300, clipper), work], Reason = "деталь — для клипсатора",
        }, default));
        var change = Assert.Single((await Crm(c => c.GetQuoteAsync(Anna(p), id, default))).Changes, ch => ch.Action == "update");
        using var before = System.Text.Json.JsonDocument.Parse(change.Before!);
        using var after = System.Text.Json.JsonDocument.Parse(change.After!);
        Assert.Equal("RVF 760 · S/N RVF-" + p.Tag, before.RootElement.GetProperty("lines")[0].GetProperty("for").GetString());
        Assert.Equal("TT 1512 Compact · S/N TT-" + p.Tag, after.RootElement.GetProperty("lines")[0].GetProperty("for").GetString());
        Assert.Equal(2, after.RootElement.GetProperty("units").GetArrayLength());
        Assert.Empty((await Crm(c => c.EquipmentQuotesAsync(cutter, default))).Quotes.Single().Items);

        // Единицу удалили у клиента — она уходит из КП, строки остаются без привязки.
        await Crm(c => c.DeleteEquipmentAsync(Anna(p), clipper, default));
        q = await Crm(c => c.GetQuoteAsync(Anna(p), id, default));
        Assert.Equal([cutter], q.Units!.Select(u => u.Id));
        Assert.Equal(cutter, q.EquipmentId);
        Assert.All(q.Lines, l => Assert.Null(l.EquipmentId));

        // Прежняя форма (одна EquipmentId, без списка) — одна единица КП.
        var legacy = await Crm(c => c.CreateQuoteAsync(Anna(p), Quote(client, draft, Parts) with { EquipmentId = cutter, EquipmentIds = null }, default));
        Assert.Equal([cutter], (await Crm(c => c.GetQuoteAsync(Anna(p), legacy, default))).Units!.Select(u => u.Id));
    }
}
