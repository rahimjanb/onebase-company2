using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Расчёты плана без базы: график кредита, неделя календаря, итоговые строки бюджета.</summary>
public class FinancePlanMathTests
{
    [Fact]
    public void Annuity_schedule_has_equal_payments_and_repays_the_whole_principal()
    {
        var schedule = FinancePlanMath.Schedule(1_200_000, 12, new DateOnly(2026, 1, 15), new DateOnly(2027, 1, 15), FinancePlanMath.Annuity);
        Assert.Equal(12, schedule.Count);
        Assert.Equal(1_200_000m, schedule.Sum(x => x.Principal));
        Assert.Equal((new DateOnly(2026, 2, 15), 12_000m, 94_618.55m), (schedule[0].Date, schedule[0].Interest, schedule[0].Principal));
        Assert.All(schedule.Take(11), x => Assert.Equal(106_618.55m, x.Principal + x.Interest));
        Assert.Equal(new DateOnly(2027, 1, 15), schedule[^1].Date);
        Assert.InRange(schedule[^1].Principal + schedule[^1].Interest, 106_618m, 106_619.5m); // копейки округления — в последнем платеже
    }

    [Fact]
    public void Equal_and_bullet_schedules_split_the_principal_differently()
    {
        var equal = FinancePlanMath.Schedule(1_000, 0, new DateOnly(2026, 1, 31), new DateOnly(2026, 4, 30), FinancePlanMath.Equal);
        Assert.Equal([333.33m, 333.33m, 333.34m], equal.Select(x => x.Principal));
        Assert.Equal([new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 31), new DateOnly(2026, 4, 30)], equal.Select(x => x.Date));
        Assert.All(equal, x => Assert.Equal(0, x.Interest));

        var bullet = FinancePlanMath.Schedule(1_000_000, 24, new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 1), FinancePlanMath.Bullet);
        Assert.Equal([0m, 0m, 1_000_000m], bullet.Select(x => x.Principal));
        Assert.All(bullet, x => Assert.Equal(20_000m, x.Interest)); // долг весь срок — проценты каждый месяц одинаковые

        Assert.Equal(1, FinancePlanMath.Months(new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 20)));
        Assert.Equal(11, FinancePlanMath.Months(new DateOnly(2026, 1, 31), new DateOnly(2026, 12, 30)));
    }

    [Fact]
    public void Week_starts_on_monday_and_budget_totals_follow_the_pnl_form()
    {
        Assert.Equal(new DateOnly(2026, 12, 7), FinancePlanMath.WeekStart(new DateOnly(2026, 12, 10)));
        Assert.Equal(new DateOnly(2026, 12, 7), FinancePlanMath.WeekStart(new DateOnly(2026, 12, 13)));
        Assert.Equal(new DateOnly(2026, 12, 14), FinancePlanMath.WeekStart(new DateOnly(2026, 12, 14)));

        var totals = FinancePlanMath.Totals(new Dictionary<string, decimal?>
        {
            ["revenue"] = 1_000, ["reductions"] = 50, ["cost_of_sales"] = 600, ["selling"] = 100, ["administrative"] = 80, ["other_income"] = 30,
            ["financial_expense"] = 20, ["income_tax"] = 30, ["cash_expenses"] = 15,
        });
        Assert.Equal((950m, 350m, 200m, 180m, 150m, 135m),
            (totals["net_revenue"]!.Value, totals["gross_profit"]!.Value, totals["operating_profit"]!.Value, totals["profit_before_tax"]!.Value,
                totals["net_profit"]!.Value, totals["net_after_cash"]!.Value));
        Assert.All(FinancePlanMath.Totals(new Dictionary<string, decimal?> { ["revenue"] = null }).Values, Assert.Null);
    }
}

/// <summary>Общее для тестов плана на базе: пользователь с правом плана и без него.</summary>
internal static class FinancePlanSeed
{
    public static (PlanContext Editor, PlanContext Viewer) Users(OneBaseDbContext db, string s)
    {
        var editor = new User { Login = $"plan-editor-{s}", FullName = $"Финансист {s}" };
        var viewer = new User { Login = $"plan-viewer-{s}", FullName = $"Наблюдатель {s}" };
        db.Users.AddRange(editor, viewer);
        return (new PlanContext(editor.Id, true), new PlanContext(viewer.Id, false));
    }

    public static OneCEntry Entry(string org, DateOnly date, string debit, string credit, decimal amount, string? debitItem = null, string? creditItem = null) => new()
    {
        SourceEntityType = OneCEntityTypes.Entry, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = org, RegistrarSourceId = Guid.NewGuid().ToString(),
        RegistrarType = "manual", Period = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), PeriodDate = date, Amount = amount,
        DebitAccount = debit, CreditAccount = credit, DebitItemId = debitItem, CreditItemId = creditItem,
    };
}

/// <summary>Платёжный календарь: остаток по 1С, графики сделок, долги по журналу продаж, плановые платежи, кредиты; курсы плана.</summary>
public class FinancePlanCalendarDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    [PostgresFact]
    public async Task Calendar_collects_deals_sales_planned_payments_and_loans_by_week_from_the_1c_cash_balance()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        PlanContext editor, viewer;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            (editor, viewer) = FinancePlanSeed.Users(db, s);
            var (org, org2) = ($"org-{s}", $"org2-{s}");
            // Деньги: ведомость за ноябрь (касса 1 000 000; расчёты с поставщиками не деньги) + проводки декабря до сегодня; вторая организация — без ведомости.
            OneCBalance Balance(string account, decimal debit) => new()
            {
                SourceEntityType = OneCEntityTypes.Balance, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = org, Period = new DateOnly(2026, 11, 1),
                Account = account, ClosingDebit = debit, SnapshotId = Guid.NewGuid(),
            };
            db.OneCBalances.AddRange(Balance("5110", 1_000_000), Balance("6010", 5_000_000));
            db.OneCEntries.AddRange(
                FinancePlanSeed.Entry(org, new DateOnly(2026, 11, 20), "5110", "4010", 777), // уже в ноябрьской ведомости
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 3), "5110", "4010", 200_000),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 4), "6010", "5110", 50_000),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 11), "5110", "4010", 999), // завтра
                FinancePlanSeed.Entry(org2, new DateOnly(2026, 12, 2), "5010", "4010", 30_000));

            var client = new CrmClient { Name = $"Мясокомбинат {s}" };
            db.CrmClients.Add(client);
            CrmDeal Deal(string currency, CrmDealStage stage, decimal? rate, params (DateOnly Due, decimal Amount, bool Paid)[] payments) => new()
            {
                Client = client, Title = $"Линия {currency} {s}", Currency = currency, Stage = stage, ExchangeRate = rate,
                Payments = payments.Select(p => new CrmDealPayment { DueDate = p.Due, Amount = p.Amount, PaidOn = p.Paid ? p.Due : null }).ToList(),
            };
            db.CrmDeals.AddRange(
                Deal("USD", CrmDealStage.Contract, null, (new DateOnly(2026, 12, 1), 1_000, false), (new DateOnly(2026, 12, 20), 2_000, false),
                    (new DateOnly(2026, 12, 8), 500, true), (new DateOnly(2027, 1, 10), 9_000, false)),
                Deal("USD", CrmDealStage.Lost, null, (new DateOnly(2026, 12, 18), 777, false)),
                Deal("EUR", CrmDealStage.Prepayment, 13_000, (new DateOnly(2026, 12, 22), 100, false)),
                Deal("EUR", CrmDealStage.Negotiation, null, (new DateOnly(2026, 12, 23), 50, false)));
            db.CrmSales.AddRange(
                new CrmSale { Client = client, Date = new DateOnly(2026, 11, 20), DueDate = new DateOnly(2026, 12, 9), Article = "Клипса", Quantity = 1, Amount = 500_000 },
                new CrmSale { Client = client, Date = new DateOnly(2026, 12, 1), DueDate = new DateOnly(2027, 3, 1), Article = "Петля", Quantity = 1, Amount = 100_000 });
            db.CrmReceipts.Add(new CrmReceipt { Client = client, Date = new DateOnly(2026, 12, 1), Amount = 200_000 });
            await db.SaveChangesAsync();
        }

        using var scope2 = fixture.Services.CreateScope();
        var crm = scope2.ServiceProvider.GetRequiredService<CrmService>();
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.SetRateAsync(viewer, new PlanRateInput("USD", 12_000), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetRateAsync(editor, new PlanRateInput("UZS", 1), default));
        await crm.SetRateAsync(editor, new PlanRateInput("usd", 12_000), default);
        Assert.Equal([("EUR", (decimal?)null), ("USD", 12_000m)], (await crm.PlanOptionsAsync(viewer, default)).Rates.Select(r => (r.Currency, r.Rate)));

        // Плановые платежи: поставщику ежемесячно 16-го (3 платежа), налог — уже оплачен.
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            crm.CreatePlannedAsync(viewer, new PlannedInput(new DateOnly(2026, 12, 16), "Out", "Supplier", 400_000, "UZS", null, null, null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.CreatePlannedAsync(editor, new PlannedInput(new DateOnly(2026, 12, 16), "Out", "Supplier", 400_000, "UZS", null, null, null, null, new DateOnly(2030, 1, 1)), default));
        var supplier = await crm.CreatePlannedAsync(editor,
            new PlannedInput(new DateOnly(2026, 12, 16), "Out", "Supplier", 400_000, "UZS", $"Завод {s}", "PI-1", null, null, new DateOnly(2027, 2, 16)), default);
        await crm.CreatePlannedAsync(editor, new PlannedInput(new DateOnly(2026, 12, 25), "Out", "Tax", 100_000, "UZS", "Налоговая", null, null, new DateOnly(2026, 12, 9), null), default);

        // Кредит: 1 200 000 под 0 % на год равными долями (28-го числа); выданный заём: 1 000 USD вернут 30.12.
        await crm.CreateLoanAsync(editor, new LoanInput("BankCredit", $"Банк {s}", "КД-1", "UZS", 1_200_000, 0, new DateOnly(2026, 11, 28), new DateOnly(2027, 11, 28), null, "equal"), default);
        await crm.CreateLoanAsync(editor, new LoanInput("LoanGiven", $"Партнёр {s}", null, "USD", 1_000, 0, new DateOnly(2026, 6, 30), new DateOnly(2026, 12, 30), null, "bullet"), default);

        var calendar = await crm.CalendarAsync(null, 4, default);
        Assert.Equal((new DateOnly(2026, 12, 7), 1_180_000m, (DateOnly?)new DateOnly(2026, 12, 10)), (calendar.From, calendar.Opening, calendar.OpeningAsOf));
        Assert.Equal(["EUR"], calendar.MissingRates);
        Assert.Equal(
            [
                ("In", "deals", 12_000_000m, 24_000_000m, 1_300_000m, 0m),
                ("In", "sales", 300_000m, 0m, 0m, 0m),
                ("In", "loans_given", 0m, 0m, 0m, 12_000_000m),
                ("Out", "supplier", 0m, 400_000m, 0m, 0m),
                ("Out", "loans", 0m, 0m, 0m, 100_000m),
            ],
            calendar.Rows.Select(r => (r.Flow, r.Category, r.Weeks[0], r.Weeks[1], r.Weeks[2], r.Weeks[3])));
        Assert.Equal([12_300_000m, 24_000_000m, 1_300_000m, 12_000_000m], calendar.In);
        Assert.Equal([0m, 400_000m, 0m, 100_000m], calendar.Out);
        Assert.Equal([13_480_000m, 37_080_000m, 38_380_000m, 50_280_000m], calendar.Closing);
        Assert.Equal((12_300_000m, 0m), (calendar.OverdueIn, calendar.OverdueOut));
        Assert.Equal(8, calendar.Items.Count);
        var missing = calendar.Items.Single(i => i.Currency == "EUR" && i.AmountUzs is null);
        Assert.Equal((new DateOnly(2026, 12, 23), 50m), (missing.Date, missing.Amount));
        var sale = calendar.Items.Single(i => i.Source == "sale");
        Assert.Equal((true, 300_000m, $"Мясокомбинат {s}"), (sale.Overdue, sale.Amount, sale.Counterparty));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CalendarAsync(null, 27, default));

        // Плановые платежи: итоги не оплаченного, оплата, удаление серии.
        var open = await crm.SearchPlannedAsync(new PlannedSearch(Status: "open"), default);
        Assert.Equal((3, "UZS", 1_200_000m), (open.Total, open.OpenOut.Single().Currency, open.OpenOut.Single().Amount));
        Assert.Empty(open.OpenIn);
        await crm.PayPlannedAsync(editor, supplier, true, null, default);
        Assert.Equal(2, (await crm.SearchPlannedAsync(new PlannedSearch(Status: "paid"), default)).Total);
        Assert.DoesNotContain((await crm.CalendarAsync(null, 4, default)).Items, i => i.Source == "planned");
        await crm.DeletePlannedAsync(editor, supplier, true, default);
        var left = await crm.SearchPlannedAsync(new PlannedSearch(), default);
        Assert.Equal(("Tax", 1), (left.Items.Single().Category, left.Total));
    }
}

/// <summary>Кредиты и займы: график, оплаты, просрочка, остаток долга, правка графика.</summary>
public class FinancePlanLoansDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    [PostgresFact]
    public async Task Loans_keep_a_schedule_with_payments_overdue_and_remaining_debt()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        PlanContext editor, viewer;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            (editor, viewer) = FinancePlanSeed.Users(db, s);
            await db.SaveChangesAsync();
        }

        using var scope2 = fixture.Services.CreateScope();
        var crm = scope2.ServiceProvider.GetRequiredService<CrmService>();
        LoanInput Loan(string kind = "BankCredit", decimal principal = 1_200_000, decimal? rate = 12, string currency = "UZS", DateOnly? start = null, DateOnly? end = null,
            string? schedule = "annuity", string? notes = null) =>
            new(kind, $"Банк {s}", "КД-7", currency, principal, rate, start ?? new DateOnly(2026, 1, 15), end ?? new DateOnly(2027, 1, 15), notes, schedule);

        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateLoanAsync(viewer, Loan(), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateLoanAsync(editor, Loan(rate: 150), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateLoanAsync(editor, Loan(end: new DateOnly(2026, 1, 1)), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateLoanAsync(editor, Loan(schedule: "weekly"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateLoanAsync(editor, Loan(currency: "RUB"), default));

        var id = await crm.CreateLoanAsync(editor, Loan(), default);
        var card = await crm.GetLoanAsync(viewer, id, default);
        Assert.False(card.CanEdit);
        Assert.Equal(12, card.Payments.Count);
        Assert.Equal(1_200_000m, card.Payments.Sum(p => p.Principal));
        foreach (var payment in card.Payments.Take(3))
        {
            await crm.PayLoanPaymentAsync(editor, payment.Id, true, payment.DueDate, default);
        }

        card = await crm.GetLoanAsync(editor, id, default);
        var paid = card.Payments.Take(3).Sum(p => p.Principal);
        Assert.Equal((paid, 1_200_000m - paid, 7, (DateOnly?)new DateOnly(2026, 5, 15)), (card.Loan.PaidPrincipal, card.Loan.Remaining, card.Loan.Overdue, card.Loan.NextDate));
        Assert.Equal(card.Payments.Take(3).Sum(p => p.Interest), card.Loan.InterestPaid);
        Assert.True(card.Payments[3].Overdue);
        Assert.False(card.Payments[11].Overdue);

        // По кредиту есть оплаты — график заново не строится; без графика правка проходит.
        await Assert.ThrowsAsync<FieldConflictException>(() => crm.UpdateLoanAsync(editor, id, Loan(schedule: "equal"), default));
        await crm.UpdateLoanAsync(editor, id, Loan(schedule: null, notes: "Залог — оборудование"), default);
        Assert.Equal(("Залог — оборудование", 12), ((await crm.GetLoanAsync(editor, id, default)).Loan.Notes, (await crm.GetLoanAsync(editor, id, default)).Payments.Count));

        // Строка графика вручную: дата до выдачи — ошибка; добавить, оплатить, удалить.
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddLoanPaymentAsync(editor, id, new LoanPaymentInput(new DateOnly(2025, 12, 1), 10, 0, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddLoanPaymentAsync(editor, id, new LoanPaymentInput(new DateOnly(2026, 12, 20), 0, 0, null), default));
        var extra = await crm.AddLoanPaymentAsync(editor, id, new LoanPaymentInput(new DateOnly(2026, 12, 20), 0, 5_000, null), default);
        Assert.Equal(13, (await crm.GetLoanAsync(editor, id, default)).Payments.Count);
        await crm.DeleteLoanPaymentAsync(editor, extra, default);

        // Выданный заём: в долгах не считается; 0 % «в конце срока» — один платёж (пустые не пишутся).
        var given = await crm.CreateLoanAsync(editor, Loan("LoanGiven", 1_000, 0, "USD", new DateOnly(2026, 6, 30), new DateOnly(2026, 12, 30), "bullet"), default);
        Assert.Single((await crm.GetLoanAsync(editor, given, default)).Payments);

        var list = await crm.LoansAsync(default);
        Assert.Equal(2, list.Items.Count);
        Assert.Equal([("UZS", 1_200_000m - paid)], list.Remaining.Select(m => (m.Currency, m.Amount)));
        var due = card.Payments.Skip(3).Where(p => p.DueDate <= new DateOnly(2027, 1, 9)).Sum(p => p.Total);
        Assert.Equal([("UZS", due)], list.Next30Days.Select(m => (m.Currency, m.Amount)));

        await crm.DeleteLoanAsync(editor, id, default);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.GetLoanAsync(editor, id, default));
        Assert.Single((await crm.LoansAsync(default)).Items);
    }
}

/// <summary>P&L по направлениям (группы 1С → направления), бюджет и план-факт, наличные расходы.</summary>
public class FinancePlanDirectionsDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    [PostgresFact]
    public async Task Directions_budget_and_cash_expenses_split_the_1c_result()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var org = $"org-{s}";
        PlanContext editor, viewer;
        Guid equipment, consumables;
        var (g1, g1a, g2, g3, a, b, c, d) = ($"g1-{s}", $"g1a-{s}", $"g2-{s}", $"g3-{s}", $"a-{s}", $"b-{s}", $"c-{s}", $"d-{s}");
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            (editor, viewer) = FinancePlanSeed.Users(db, s);
            var eq = new CrmDictionaryItem { Kind = CrmDictionaryKind.Direction, Name = $"Оборудование {s}" };
            var cons = new CrmDictionaryItem { Kind = CrmDictionaryKind.Direction, Name = $"Расходники {s}" };
            db.CrmDictionary.AddRange(eq, cons);
            (equipment, consumables) = (eq.Id, cons.Id);

            // Группы 1С: Оборудование / Клипсаторы (клипсатор A), Расходники (клипса B), Прочее (D — без направления); услуга C без группы —
            // направление в настройке товара.
            OneCItem Item(string id, string name, string? parent, bool group = false) =>
                new() { SourceEntityType = OneCEntityTypes.Item, SourceEntityId = id, Name = name, ParentSourceId = parent, IsGroup = group };
            db.OneCItems.AddRange(Item(g1, $"Оборудование {s}", null, true), Item(g1a, $"Клипсаторы {s}", g1, true), Item(g2, $"Расходники {s}", null, true),
                Item(g3, $"Прочее {s}", null, true), Item(a, $"Клипсатор {s}", g1a), Item(b, $"Клипса {s}", g2), Item(c, $"Пусконаладка {s}", null), Item(d, $"Нож {s}", g3));
            db.CrmGoodsItems.Add(new CrmGoodsItem { ItemSourceId = c, DirectionId = cons.Id });

            OneCDocument Document(string type, DateOnly date, decimal amount, decimal accounting, (string Item, decimal Amount)[] lines, bool posted = true,
                bool deleted = false, string currency = "UZS") => new()
            {
                SourceEntityType = OneCEntityTypes.Document, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = org, Type = type, SourceType = type,
                Number = $"{type}-{date:MMdd}", DocumentDate = date, Posted = posted, IsDeleted = deleted, Currency = currency, Amount = amount, AmountAccounting = accounting,
                Lines = lines.Select((l, i) => new OneCDocumentLine { LineNumber = i + 1, ItemSourceId = l.Item, Quantity = 1, Amount = l.Amount }).ToList(),
            };
            db.OneCDocuments.AddRange(
                Document(OneCDocumentTypes.Sale, new DateOnly(2026, 10, 10), 5_000_000, 5_000_000, [(a, 5_000_000)]), // до периода
                Document(OneCDocumentTypes.Sale, new DateOnly(2026, 11, 15), 10_000_000, 10_000_000, [(a, 10_000_000)]),
                Document(OneCDocumentTypes.Sale, new DateOnly(2026, 12, 5), 2_500_000, 2_500_000, [(b, 2_000_000), (c, 500_000)]),
                Document(OneCDocumentTypes.SaleReturn, new DateOnly(2026, 12, 6), 200_000, 200_000, [(b, 200_000)]),
                Document(OneCDocumentTypes.Sale, new DateOnly(2026, 12, 7), 300_000, 300_000, [(d, 300_000)]),
                Document(OneCDocumentTypes.Sale, new DateOnly(2026, 12, 8), 99_000, 99_000, [(a, 99_000)], posted: false),
                Document(OneCDocumentTypes.Sale, new DateOnly(2026, 12, 2), 1_000_000, 1_000_000, [(a, 1_000_000)], deleted: true),
                Document(OneCDocumentTypes.Sale, new DateOnly(2026, 12, 9), 1_000, 12_000_000, [(a, 1_000)], currency: "USD")); // в сумах учёта
            db.OneCEntries.AddRange(
                FinancePlanSeed.Entry(org, new DateOnly(2026, 11, 15), "9110", "2910", 6_000_000, creditItem: a),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 9), "9110", "2910", 7_000_000, creditItem: a),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 5), "9110", "2910", 1_200_000, creditItem: b),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 6), "2910", "9110", 100_000, debitItem: b), // возврат на склад
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 7), "9110", "2910", 200_000, creditItem: d),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 11, 15), "4010", "9010", 10_000_000),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 9), "4010", "9010", 14_800_000),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 6), "9040", "4010", 200_000),
                FinancePlanSeed.Entry(org, new DateOnly(2026, 12, 8), "9420", "6710", 1_000_000));
            await db.SaveChangesAsync();
        }

        using var scope2 = fixture.Services.CreateScope();
        var crm = scope2.ServiceProvider.GetRequiredService<CrmService>();

        // Направления групп: подгруппа наследует направление родителя.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.SetGroupDirectionAsync(viewer, new PlanGroupInput(g1, equipment), default));
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.SetGroupDirectionAsync(editor, new PlanGroupInput(a, equipment), default));
        await crm.SetGroupDirectionAsync(editor, new PlanGroupInput(g1, equipment), default);
        await crm.SetGroupDirectionAsync(editor, new PlanGroupInput(g2, consumables), default);
        await crm.SetGroupDirectionAsync(editor, new PlanGroupInput(g3, consumables), default);
        await crm.SetGroupDirectionAsync(editor, new PlanGroupInput(g3, null), default); // снять
        var groups = (await crm.PlanGroupsAsync(default)).Where(g => g.Name.EndsWith(s)).ToDictionary(g => g.GroupId);
        Assert.Equal((null, (Guid?)equipment, (Guid?)null, 1), (groups[g1].Path, groups[g1].Direction?.Id, groups[g1].Inherited?.Id, groups[g1].Items));
        Assert.Equal(($"Оборудование {s}", (Guid?)null, (Guid?)equipment, 1), (groups[g1a].Path, groups[g1a].Direction?.Id, groups[g1a].Inherited?.Id, groups[g1a].Items));
        Assert.Null(groups[g3].Direction);

        // Наличные расходы: в будущем — нельзя; статьи и направление.
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            crm.CreateCashExpenseAsync(viewer, new CashExpenseInput(new DateOnly(2026, 12, 2), 150_000, "Транспорт и топливо", equipment, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.CreateCashExpenseAsync(editor, new CashExpenseInput(new DateOnly(2026, 12, 11), 150_000, "Транспорт и топливо", equipment, null, null), default));
        await crm.CreateCashExpenseAsync(editor, new CashExpenseInput(new DateOnly(2026, 12, 2), 150_000, "Транспорт и топливо", equipment, "Водитель", "Топливо на выезд"), default);
        var other = await crm.CreateCashExpenseAsync(editor, new CashExpenseInput(new DateOnly(2026, 11, 20), 40_000, "Прочее", null, null, null), default);
        await crm.UpdateCashExpenseAsync(editor, other, new CashExpenseInput(new DateOnly(2026, 11, 20), 50_000, "Прочее", null, null, "Канцелярия"), default);
        var cash = await crm.SearchCashExpensesAsync(null, null, null, null, null, 1, 50, default);
        Assert.Equal((2, 200_000m), (cash.Total, cash.Amount));
        Assert.Equal([("Транспорт и топливо", 150_000m), ("Прочее", 50_000m)], cash.ByCategory.Select(x => (x.Category, x.Amount)));
        Assert.Equal(1, (await crm.SearchCashExpensesAsync(null, null, null, equipment, null, 1, 50, default)).Total);
        Assert.Equal(1, (await crm.SearchCashExpensesAsync(null, null, null, null, "канц", 1, 50, default)).Total);

        // P&L по направлениям за ноябрь — 10 декабря.
        var pnl = await crm.DirectionPnlAsync(null, new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 10), default);
        Assert.Equal([new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)], pnl.Months);
        Assert.Equal([(Guid?)equipment, consumables, null], pnl.Rows.Select(r => r.Direction?.Id));
        var eqRow = pnl.Rows[0];
        Assert.Equal((22_000_000m, 13_000_000m, 9_000_000m, (decimal?)40.9m, (decimal?)89.4m, 150_000m),
            (eqRow.Revenue, eqRow.Cost, eqRow.Gross, eqRow.MarginPercent, eqRow.Share, eqRow.CashExpenses));
        Assert.Equal([10_000_000m, 12_000_000m], eqRow.MonthRevenue);
        Assert.Equal([4_000_000m, 5_000_000m], eqRow.MonthGross);
        Assert.Equal((2_300_000m, 1_100_000m, 1_200_000m, (decimal?)52.2m), (pnl.Rows[1].Revenue, pnl.Rows[1].Cost, pnl.Rows[1].Gross, pnl.Rows[1].MarginPercent));
        Assert.Equal((300_000m, 200_000m, 50_000m), (pnl.Rows[2].Revenue, pnl.Rows[2].Cost, pnl.Rows[2].CashExpenses));
        Assert.Equal((24_600_000m, 14_300_000m, 10_300_000m, 200_000m), (pnl.Total.Revenue, pnl.Total.Cost, pnl.Total.Gross, pnl.Total.CashExpenses));
        Assert.Equal((24_600_000m, 14_300_000m, 1_000_000m, 9_300_000m, 1), (pnl.BookRevenue, pnl.BookCost, pnl.PeriodExpenses, pnl.NetProfit, pnl.UnmappedGroups));
        Assert.Empty((await crm.DirectionPnlAsync($"нет-{s}", new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 10), default)).Rows.Where(r => r.Revenue != 0));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.DirectionPnlAsync(null, new DateOnly(2026, 12, 10), new DateOnly(2026, 11, 1), default));

        // Бюджет: план выручки на ноябрь и декабрь, себестоимости на декабрь; итоги считаются; факт — 1С и наличные.
        decimal?[] Months(params (int Month, decimal Amount)[] values) => Enumerable.Range(1, 12).Select(m => values.Where(v => v.Month == m).Select(v => (decimal?)v.Amount).FirstOrDefault()).ToArray();
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.SaveBudgetAsync(viewer, new BudgetInput(2026, "revenue", Months((11, 1))), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SaveBudgetAsync(editor, new BudgetInput(2026, "net_profit", Months((11, 1))), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SaveBudgetAsync(editor, new BudgetInput(2026, "revenue", [1, 2, 3]), default));
        await crm.SaveBudgetAsync(editor, new BudgetInput(2026, "revenue", Months((10, 1), (11, 12_000_000), (12, 15_000_000))), default);
        await crm.SaveBudgetAsync(editor, new BudgetInput(2026, "revenue", Months((11, 12_000_000), (12, 15_000_000))), default); // перезапись: октябрь убран
        await crm.SaveBudgetAsync(editor, new BudgetInput(2026, "cost_of_sales", Months((12, 9_000_000))), default);
        var budget = await crm.BudgetAsync(viewer, 2026, null, default);
        Assert.Equal((12, true, false), (budget.MonthsWithFact, budget.HasPlan, budget.CanEdit));
        var lines = budget.Lines.ToDictionary(l => l.Code);
        Assert.Equal(CrmService.BudgetLines.Select(l => l.Code), budget.Lines.Select(l => l.Code));
        Assert.Equal((27_000_000m, 24_800_000m, (decimal?)null, (decimal?)12_000_000m), (lines["revenue"].PlanTotal, lines["revenue"].FactTotal, lines["revenue"].Plan[9], lines["revenue"].Plan[10]));
        Assert.Equal(((decimal?)null, (decimal?)12_000_000m, (decimal?)6_000_000m), (lines["net_profit"].Plan[0], lines["net_profit"].Plan[10], lines["net_profit"].Plan[11]));
        Assert.False(lines["net_profit"].Editable);
        Assert.Equal(((decimal?)4_000_000m, (decimal?)5_300_000m), (lines["net_profit"].Fact[10], lines["net_profit"].Fact[11]));
        Assert.Equal(((decimal?)50_000m, (decimal?)150_000m), (lines["cash_expenses"].Fact[10], lines["cash_expenses"].Fact[11]));
        Assert.Equal(((decimal?)3_950_000m, (decimal?)5_150_000m), (lines["net_after_cash"].Fact[10], lines["net_after_cash"].Fact[11]));
        Assert.Equal(((decimal?)200_000m, (decimal?)8_300_000m, (decimal?)1_000_000m), (lines["reductions"].Fact[11], lines["cost_of_sales"].Fact[11], lines["administrative"].Fact[11]));
        Assert.Equal((decimal?)0m, lines["revenue"].Fact[0]);
        Assert.All((await crm.BudgetAsync(viewer, 2027, null, default)).Lines, l => Assert.All(l.Fact, Assert.Null)); // будущий год — факта нет
    }
}
