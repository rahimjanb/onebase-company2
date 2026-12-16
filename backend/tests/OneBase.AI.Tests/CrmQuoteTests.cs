using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Цена КП (CrmQuoteMath): маржа в цене (÷ (1 − маржа)), доля сертификата и логистики пропорционально закупке, пошлина от закупки с долей,
/// округление вверх до шага, цена вручную, НДС сверху, курсы; номер «ДД/ММ-N» и срок действия.
/// </summary>
public class CrmQuoteMathTests
{
    private static QuoteCalcParams Params(decimal margin = 40, decimal? eur = 14_000, decimal overhead = 0, decimal roundTo = 1000) =>
        new(margin, 10, roundTo, 12, eur, 12_800, overhead, "EUR");

    [Fact]
    public void Order_parts_share_certificate_and_logistics_by_cost_then_duty_then_margin_in_price()
    {
        // Пример владельца: A 100 €, B 300 €, сертификат и логистика 80 € → доли 20 и 60; пошлина 10 % от (закупка + доля); маржа 40 % в цене.
        var r = CrmQuoteMath.Calculate(Params(overhead: 80), [
            new(CrmQuoteLineSource.Order, 1, 100, "EUR", null, null),
            new(CrmQuoteLineSource.Order, 1, 300, "EUR", null, null),
        ]);
        Assert.Equal(1_848_000m, r.Lines[0].LandedCost);  // (100 + 20) × 1,1 = 132 € × 14 000
        Assert.Equal(5_544_000m, r.Lines[1].LandedCost);  // (300 + 60) × 1,1 = 396 €
        Assert.Equal(3_080_000m, r.Lines[0].Price);       // 132 € ÷ 0,6 = 220 €
        Assert.Equal(9_240_000m, r.Lines[1].Price);       // 396 € ÷ 0,6 = 660 €
        Assert.Equal((12_320_000m, 1_478_400m, 13_798_400m), (r.Subtotal, r.VatAmount, r.Total));
        Assert.Equal(40m, r.Margin);
    }

    [Fact]
    public void Overhead_follows_line_cost_times_quantity()
    {
        // 2 × 100 € и 1 × 200 €: закупка 200 и 200 → по 40 € из 80; на единицу первой — 20 €.
        var r = CrmQuoteMath.Calculate(Params(overhead: 80, margin: 0, roundTo: 0), [
            new(CrmQuoteLineSource.Order, 2, 100, "EUR", null, null),
            new(CrmQuoteLineSource.Order, 1, 200, "EUR", null, null),
        ]);
        Assert.Equal(120m * 1.1m * 14_000, r.Lines[0].LandedCost);
        Assert.Equal(240m * 1.1m * 14_000, r.Lines[1].LandedCost);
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
        await Crm(c => c.AddEquipmentAsync(Anna(p), new CrmEquipmentInput(client, null, "TT 1512 Compact", "857.099", null, null, new DateOnly(2027, 6, 1), null, null),
            default));

        // Заготовка: номер за день, срок — до конца месяца, покупатель и город — из карточки, оборудование — строкой.
        var draft = await Crm(c => c.QuoteDraftAsync(Anna(p), client, default));
        Assert.Equal(new DateOnly(2026, 12, 31), draft.ValidUntil);
        Assert.Equal(($"Мясокомбинат {p.Tag}", "г. Ташкент"), (draft.BuyerName, draft.BuyerCity));
        Assert.Equal("TT 1512 Compact, S/N 857.099", Assert.Single(draft.Equipment).Text);

        var first = await Crm(c => c.CreateQuoteAsync(Anna(p), Quote(client, draft, Parts), default));
        var second = await Crm(c => c.CreateQuoteAsync(Anna(p), Quote(client, draft, Parts), default));
        var q1 = await Crm(c => c.GetQuoteAsync(Anna(p), first, default));
        var q2 = await Crm(c => c.GetQuoteAsync(Anna(p), second, default));
        Assert.Matches(@"^15/12-\d+$", q1.Number);
        Assert.Equal(int.Parse(q1.Number.Split('-')[1]) + 1, int.Parse(q2.Number.Split('-')[1]));
        Assert.Equal(("Draft", 12_320_000m, 1_478_400m, 13_798_400m, 40m), (q1.Status, q1.Subtotal, q1.VatAmount, q1.Total, q1.Margin));
        Assert.Equal((3_080_000m, 9_240_000m), (q1.Lines[0].Price, q1.Lines[1].Price));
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
        Assert.Equal(2_640_000m, (await Crm(c => c.GetQuoteAsync(Anna(p), first, default))).Lines[0].Price); // 1 848 000 ÷ 0,7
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
}
