using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Расчёты с клиентами без базы: оплаты гасят отгрузки по срокам, оплата с направлением — сначала его, остаток — аванс.</summary>
public class CrmLedgerTests
{
    private static readonly DateOnly Day = new(2026, 11, 1);
    private static readonly Guid Client = Guid.NewGuid();
    private static readonly Guid Clips = Guid.NewGuid();
    private static readonly Guid Parts = Guid.NewGuid();

    private static CrmLedgerSale Sale(int day, decimal amount, Guid? direction = null, int term = 30, Guid? client = null) =>
        new(Guid.CreateVersion7(), client ?? Client, direction, Day.AddDays(day), Day.AddDays(day + term), amount);

    private static CrmLedgerReceipt Paid(int day, decimal amount, Guid? direction = null, Guid? client = null) =>
        new(client ?? Client, direction, Day.AddDays(day), amount, DateTimeOffset.UnixEpoch.AddDays(day));

    [Fact]
    public void Receipts_pay_the_earliest_due_shipments_first_and_the_rest_stays_debt()
    {
        var (late, early) = (Sale(10, 50, term: 5), Sale(0, 100, term: 30));
        var ledger = CrmLedger.Build([late, early], [Paid(20, 30), Paid(21, 30)]);

        // Срок «поздней по дате» отгрузки — 16.11, раньше срока первой (01.12): гасится она.
        Assert.Equal((50m, 0m), (ledger.Paid(late.Id), ledger.Remaining(late.Id)));
        Assert.Equal((10m, 90m), (ledger.Paid(early.Id), ledger.Remaining(early.Id)));
        var debt = ledger.Debt(Client, Day.AddDays(31));
        Assert.Equal((90m, 90m, 0m, early.DueDate), (debt.Debt, debt.Overdue, debt.Advance, debt.OldestDue));
        Assert.Equal(0m, ledger.Debt(Client, early.DueDate).Overdue);
        Assert.False(ledger.IsOverdue(late.Id, Day.AddDays(60)));
        Assert.True(ledger.IsOverdue(early.Id, early.DueDate.AddDays(1)));
    }

    [Fact]
    public void A_receipt_for_a_direction_pays_that_direction_first_and_an_overpayment_is_an_advance()
    {
        var (clips, parts) = (Sale(0, 100, Clips), Sale(5, 80, Parts));
        var ledger = CrmLedger.Build([clips, parts], [Paid(6, 60, Parts)]);
        Assert.Equal((0m, 60m), (ledger.Paid(clips.Id), ledger.Paid(parts.Id)));
        Assert.Equal(100m, ledger.Debt(Client, Day, Clips).Debt);
        Assert.Equal(20m, ledger.Debt(Client, Day, Parts).Debt);

        // Направленная оплата больше долга направления — остаток гасит другие отгрузки, а сверх всех — аванс.
        ledger = CrmLedger.Build([clips, parts], [Paid(6, 200, Parts)]);
        Assert.Equal((100m, 80m), (ledger.Paid(clips.Id), ledger.Paid(parts.Id)));
        var debt = ledger.Debt(Client, Day.AddDays(90));
        Assert.Equal((0m, 0m, 20m, (DateOnly?)null), (debt.Debt, debt.Overdue, debt.Advance, debt.OldestDue));
        Assert.Equal(0m, ledger.Debt(Client, Day, Parts).Advance);
        Assert.Empty(ledger.Open());
    }

    [Fact]
    public void A_prepayment_covers_a_later_shipment_and_clients_do_not_share_payments()
    {
        var other = Guid.NewGuid();
        var (mine, theirs) = (Sale(10, 100), Sale(10, 100, client: other));
        var ledger = CrmLedger.Build([mine, theirs], [Paid(0, 150)]);
        Assert.Equal(0m, ledger.Remaining(mine.Id));
        Assert.Equal(50m, ledger.Advance(Client));
        Assert.Equal(100m, ledger.Debt(other, Day).Debt);
        Assert.Equal([theirs.Id], ledger.Open().Select(x => x.Sale.Id));
    }

    [Theory]
    [InlineData("ООО «Мясной двор»", "Мясной Двор MChJ")]
    [InlineData("\"KOLBASA PRODUCT\" XK", "Kolbasa-Product")]
    [InlineData("ЧП Ёлкин", "елкин")]
    public void Company_names_are_compared_without_legal_form_case_and_punctuation(string a, string b) =>
        Assert.Equal(CrmService.CompanyKey(a), CrmService.CompanyKey(b));
}

/// <summary>
/// Продажи расходников на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): журнал отгрузок и оплат, права менеджеров, долги
/// и просрочка, сводка продаж, запросы на расходники, сверка с 1С.
/// </summary>
public class CrmSalesDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    /// <summary>«Сегодня» тестов — 10.12.2026 по Ташкенту.</summary>
    private static readonly DateOnly Today = new(2026, 12, 10);

    private sealed record People(User Head, User Anna, User Boris);

    private async Task<People> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        User Person(string login, string name) => new() { Login = $"{login}-{s}", FullName = $"{name} {s}" };
        var people = new People(Person("sales-head", "Руководитель Продаж"), Person("sales-anna", "Анна Менеджер"), Person("sales-boris", "Борис Менеджер"));
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        db.Users.AddRange(people.Head, people.Anna, people.Boris);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<CrmService>().SeedDefaultsAsync(Head(people), default);
        return people;
    }

    private static CrmContext Head(People p) => new(p.Head.Id, true);

    private static CrmContext Anna(People p) => new(p.Anna.Id, false);

    private static CrmContext Boris(People p) => new(p.Boris.Id, false);

    private static async Task<Guid> Dict(CrmService crm, CrmContext ctx, string kind, string name) =>
        (await crm.FormAsync(ctx, default)).Dictionary.Single(d => d.Kind == kind && d.Name == name).Id;

    private static CrmClientInput Client(string name, Guid? manager = null, string? inn = null, int? term = null, string? status = null) =>
        new(name, null, inn, status, null, null, null, manager, null, null, null, null, null, null, null, null, term);

    private static CrmSaleInput Sale(Guid client, DateOnly date, string article, decimal quantity, decimal? price = null, decimal? amount = null, Guid? direction = null,
        DateOnly? due = null, Guid? manager = null) =>
        new(client, direction, date, article, quantity, null, price, amount, due, null, manager, null);

    private static CrmReceiptInput Receipt(Guid client, DateOnly date, decimal amount, string method = "Bank", Guid? direction = null) =>
        new(client, direction, date, amount, method, null, null);

    [PostgresFact]
    public async Task Shipments_get_amount_and_due_date_and_only_the_client_manager_records_them()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var clips = await Dict(crm, Head(p), "direction", "Клипсы и петли");
        var client = await crm.CreateClientAsync(Anna(p), Client($"Колбасный цех {s}", term: 15), default);

        // Сумма = количество × цена, срок оплаты = отгрузка + отсрочка клиента (15 дней); лид становится действующим, направление — его.
        var id = await crm.CreateSaleAsync(Anna(p), Sale(client, Today.AddDays(-20), "Клипса 15-8", 10_000, 120.5m, direction: clips), default);
        var card = await crm.GetClientAsync(Anna(p), client, default);
        var row = Assert.Single(card.Sales.Sales);
        Assert.Equal((id, 1_205_000m, Today.AddDays(-5), 1_205_000m, true), (row.Id, row.Amount, row.DueDate, row.Debt, row.Overdue));
        Assert.Equal(("Active", 15), (card.Status, card.Sales.TermDays));
        Assert.Equal(["Клипсы и петли"], card.Directions.Select(d => d.Name));
        Assert.Equal((1_205_000m, 1_205_000m, 1_205_000m, Today.AddDays(-20)), (card.Sales.Debt, card.Sales.Overdue, card.Sales.Sales12m, card.Sales.LastSale));
        Assert.Equal(p.Anna.Id, row.Manager!.Id);

        // Без отсрочки у клиента — 30 дней; сумма, указанная явно, важнее цены.
        var plain = await crm.CreateClientAsync(Anna(p), Client($"Птицефабрика {s}"), default);
        await crm.CreateSaleAsync(Anna(p), Sale(plain, Today, "Петля 200", 5, 1000, amount: 4_500), default);
        var plainSale = Assert.Single((await crm.GetClientAsync(Anna(p), plain, default)).Sales.Sales);
        Assert.Equal((4_500m, Today.AddDays(30)), (plainSale.Amount, plainSale.DueDate));

        // Чужой клиент — только его менеджер или руководитель; неверные данные не сохраняются.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateSaleAsync(Boris(p), Sale(client, Today, "Клипса", 1, 1), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CancelSaleAsync(Boris(p), id, new CrmCancelInput("ошибка"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateSaleAsync(Anna(p), Sale(client, Today, "Клипса", 0, 1), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateSaleAsync(Anna(p), Sale(client, Today, "Клипса", 1), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateSaleAsync(Anna(p), Sale(client, Today, "Клипса", 1, 1, due: Today.AddDays(-1)), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateSaleAsync(Anna(p), Sale(client, Today.AddDays(-400), "Клипса", 1, 1), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateSaleAsync(Anna(p), Sale(client, Today, "Клипса", 1, 1, manager: p.Boris.Id), default));
        await crm.CreateSaleAsync(Head(p), Sale(client, Today, "Клипса 18-11", 1, 1, manager: p.Boris.Id), default);

        // Исправление — только с причиной: новая дата — новый срок по отсрочке, строка та же; у клиента с продажами удаление запрещено — только архив.
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.UpdateSaleAsync(Anna(p), id, Sale(client, Today.AddDays(-10), "Клипса 15-8", 10_000, 120.5m, direction: clips), default));
        Assert.Equal(id, await crm.UpdateSaleAsync(Anna(p), id, Sale(client, Today.AddDays(-10), "Клипса 15-8", 10_000, 120.5m, direction: clips) with { Reason = "перепутали дату" }, default));
        Assert.Equal(Today.AddDays(5), (await crm.GetClientAsync(Anna(p), client, default)).Sales.Sales.Single(x => x.Id == id).DueDate);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.DeleteClientAsync(Head(p), client, default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.UpdateClientAsync(Anna(p), client, Client($"Колбасный цех {s}", p.Anna.Id, term: 400), default));
    }

    [PostgresFact]
    public async Task Receipts_reduce_debt_and_the_debt_report_shows_overdue_by_age()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Anna(p), Client($"Мясной двор {s}"), default);
        var payer = await crm.CreateClientAsync(Boris(p), Client($"Аванс {s}"), default);

        // Отгрузки: 100 000 со сроком 70 дней назад, 50 000 — 20 дней назад, 30 000 — срок впереди; оплата 120 000 гасит первую и часть второй.
        var old = await crm.CreateSaleAsync(Anna(p), Sale(client, Today.AddDays(-100), "Клипса 15-8", 100, amount: 100_000), default);
        var mid = await crm.CreateSaleAsync(Anna(p), Sale(client, Today.AddDays(-50), "Клипса 15-8", 50, amount: 50_000), default);
        var fresh = await crm.CreateSaleAsync(Anna(p), Sale(client, Today.AddDays(-5), "Клипса 18-11", 30, amount: 30_000), default);
        await crm.CreateReceiptAsync(Anna(p), Receipt(client, Today.AddDays(-30), 120_000), default);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateReceiptAsync(Boris(p), Receipt(client, Today, 1), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateReceiptAsync(Anna(p), Receipt(client, Today, -5), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateReceiptAsync(Anna(p), Receipt(client, Today, 5, "Barter"), default));
        await crm.CreateReceiptAsync(Boris(p), Receipt(payer, Today, 7_000, "Cash"), default);

        var journal = await crm.SearchSalesAsync(Anna(p), new CrmSaleSearch(ClientId: client), default);
        Assert.Equal((3, 180_000m, 60_000m, 30_000m), (journal.Total, journal.Amount, journal.Debt, journal.Overdue));
        Assert.Equal([fresh, mid, old], journal.Items.Select(x => x.Id));
        Assert.Equal([mid], (await crm.SearchSalesAsync(Anna(p), new CrmSaleSearch(ClientId: client, Pay: "overdue"), default)).Items.Select(x => x.Id));
        Assert.Equal([fresh, mid], (await crm.SearchSalesAsync(Anna(p), new CrmSaleSearch(ClientId: client, Pay: "unpaid"), default)).Items.Select(x => x.Id));
        Assert.Equal([old], (await crm.SearchSalesAsync(Anna(p), new CrmSaleSearch(ClientId: client, Pay: "paid"), default)).Items.Select(x => x.Id));
        Assert.Equal(3, (await crm.SearchSalesAsync(Boris(p), new CrmSaleSearch(Search: s, Mine: false, ManagerId: p.Anna.Id), default)).Total);
        Assert.Equal(0, (await crm.SearchSalesAsync(Boris(p), new CrmSaleSearch(Search: s, Mine: true), default)).Total);

        var report = await crm.DebtsAsync(Anna(p), new CrmDebtSearch(Search: s), default);
        var row = report.Rows.Single(r => r.Client.Id == client);
        Assert.Equal((60_000m, 30_000m, 0m, 20, Today.AddDays(-20)), (row.Debt, row.Overdue, row.Advance, row.DaysOverdue, row.OldestDue));
        Assert.Equal(new CrmAging(30_000, 30_000, 0, 0, 0), row.Aging);
        Assert.Equal((180_000m, Today.AddDays(-5), Today.AddDays(-30)), (row.Sales12m, row.LastSale, row.LastReceipt));
        Assert.Equal(7_000m, report.Rows.Single(r => r.Client.Id == payer).Advance);
        Assert.Equal([client], (await crm.DebtsAsync(Anna(p), new CrmDebtSearch(Search: s, OverdueOnly: true), default)).Rows.Select(r => r.Client.Id));
        Assert.Equal([payer], (await crm.DebtsAsync(Anna(p), new CrmDebtSearch(Search: s, Mine: false, ManagerId: p.Boris.Id), default)).Rows.Select(r => r.Client.Id));

        // Список клиентов: продажи за 12 месяцев и долг, сортировка по долгу; сводка CRM — дебиторка и должники.
        var clients = await crm.SearchClientsAsync(Anna(p), new CrmClientSearch(Search: s, Sort: "debt", Desc: true), default);
        Assert.Equal([(client, 60_000m, 180_000m), (payer, 0m, 0m)], clients.Items.Select(c => (c.Id, c.Debt, c.Sales12m)));
        var dashboard = await crm.DashboardAsync(Anna(p), null, default);
        Assert.Contains(dashboard.Receivables.Top, r => r.Client.Id == client && r.Debt == 60_000);
        Assert.True(dashboard.Receivables.Debt >= 60_000 && dashboard.Receivables.Advance >= 7_000);
        // С просрочкой — отдельно: число должников и крупнейшие из них (фильтр «С просрочкой» на обзоре).
        Assert.Contains(dashboard.Receivables.TopOverdue, r => r.Client.Id == client && r.Overdue == 30_000);
        Assert.All(dashboard.Receivables.TopOverdue, r => Assert.True(r.Overdue > 0));
        Assert.True(dashboard.Receivables.OverdueDebtors >= 1 && dashboard.Receivables.OverdueDebtors <= dashboard.Receivables.Debtors);

        // Оплату исправили задним числом (с причиной) — долг пересчитан; отменили — долг вернулся.
        var receipt = (await crm.SearchReceiptsAsync(Anna(p), new CrmReceiptSearch(ClientId: client), default)).Items.Single();
        await crm.UpdateReceiptAsync(Anna(p), receipt.Id, Receipt(client, Today.AddDays(-30), 180_000) with { Reason = "сумма по выписке" }, default);
        Assert.Equal(0m, (await crm.GetClientAsync(Anna(p), client, default)).Sales.Debt);
        await crm.CancelReceiptAsync(Anna(p), receipt.Id, new CrmCancelInput("платёж вернули"), default);
        Assert.Equal((180_000m, 150_000m), ((await crm.GetClientAsync(Anna(p), client, default)).Sales.Debt, (await crm.GetClientAsync(Anna(p), client, default)).Sales.Overdue));
    }

    [PostgresFact]
    public async Task Sales_overview_counts_sales_money_received_and_unpaid_by_direction_and_month()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var (clips, parts) = (await Dict(crm, Head(p), "direction", "Клипсы и петли"), await Dict(crm, Head(p), "direction", "Запчасти"));
        var client = await crm.CreateClientAsync(Head(p), Client($"Сводка {s}"), default);
        var (from, to) = (new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 30));
        var before = await crm.SalesOverviewAsync(from, to, default);

        await crm.CreateSaleAsync(Head(p), Sale(client, new DateOnly(2026, 10, 5), "Клипса 15-8", 100, amount: 300_000, direction: clips), default);
        await crm.CreateSaleAsync(Head(p), Sale(client, new DateOnly(2026, 11, 5), "Клипса 15-8", 50, amount: 150_000, direction: clips), default);
        await crm.CreateSaleAsync(Head(p), Sale(client, new DateOnly(2026, 11, 20), "Нож куттера", 1, amount: 50_000, direction: parts), default);
        await crm.CreateSaleAsync(Head(p), Sale(client, new DateOnly(2026, 12, 1), "Клипса 15-8", 10, amount: 1_000_000, direction: clips), default);
        await crm.CreateReceiptAsync(Head(p), Receipt(client, new DateOnly(2026, 10, 20), 300_000), default);
        await crm.CreateReceiptAsync(Head(p), Receipt(client, new DateOnly(2026, 11, 25), 100_000, "Return"), default);

        var after = await crm.SalesOverviewAsync(from, to, default);
        Assert.Equal(500_000m, after.Sales - before.Sales);
        Assert.Equal(300_000m, after.Received - before.Received);
        Assert.Equal(100_000m, after.PeriodDebt - before.PeriodDebt);
        Assert.Equal([new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1)], after.Months.Select(m => m.Month));
        if (before.Sales == 0)
        {
            // Возврат товара гасит долг, но деньгами не считается; оплачено 80 % продаж периода.
            Assert.Equal(80m, after.PaidPercent);
            Assert.Equal([("Клипсы и петли", 450_000m, 150m, 50_000m), ("Запчасти", 50_000m, 1m, 50_000m)],
                after.Directions.Select(d => (d.Direction!.Name, d.Sales, d.Quantity, d.Debt)));
            Assert.Equal([(300_000m, 300_000m, 0m), (200_000m, 0m, 100_000m)], after.Months.Select(m => (m.Sales, m.Received, m.Debt)));
            Assert.Equal(("Клипса 15-8", 450_000m), (after.Articles[0].Name, after.Articles[0].Amount));
        }

        Assert.Equal(await db.CrmSales.SumAsync(x => x.Amount) - await db.CrmReceipts.SumAsync(x => x.Amount), after.TotalDebt - (await crm.DebtsAsync(Head(p), new CrmDebtSearch(), default)).Advance);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SalesOverviewAsync(to, from, default));
    }

    [PostgresFact]
    public async Task Requests_go_from_new_to_done_and_late_ones_are_flagged()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var client = await crm.CreateClientAsync(Anna(p), Client($"Запросы {s}"), default);
        CrmRequestInput Request(string text, DateOnly? needed = null, string? status = null, Guid? manager = null) =>
            new(client, Today.AddDays(-3), null, "Клипсы", text, 50_000, 95, "UZS", needed, status, manager, null);

        var late = await crm.CreateRequestAsync(Anna(p), Request($"15-8 {s}", Today.AddDays(-1)), default);
        var later = await crm.CreateRequestAsync(Anna(p), Request($"18-11 {s}", Today.AddDays(10)), default);
        var open = await crm.SearchRequestsAsync(Anna(p), new CrmRequestSearch(Search: s), default);
        Assert.Equal([(late, true), (later, false)], open.Items.OrderBy(x => x.Text).Select(x => (x.Id, x.Late)));
        Assert.All(open.Items, x => Assert.Equal(("New", p.Anna.Id), (x.Status, x.Manager!.Id)));

        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.SetRequestStatusAsync(Boris(p), late, new CrmRequestStatusInput("Done"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetRequestStatusAsync(Anna(p), late, new CrmRequestStatusInput("Shipped"), default));
        await crm.SetRequestStatusAsync(Anna(p), late, new CrmRequestStatusInput("Done", "Отгружено"), default);
        var done = (await crm.SearchRequestsAsync(Anna(p), new CrmRequestSearch(Search: s, Status: "closed"), default)).Items.Single();
        Assert.Equal((late, Today, "Отгружено", false), (done.Id, done.ClosedOn, done.Comment, done.Late));
        Assert.Equal([later], (await crm.SearchRequestsAsync(Anna(p), new CrmRequestSearch(Search: s), default)).Items.Select(x => x.Id));

        // Снова открыт — дата закрытия снимается; запросы видны в карточке клиента; Борис может завести свой запрос на клиента Анны.
        await crm.UpdateRequestAsync(Anna(p), late, Request($"15-8 {s}", Today.AddDays(-1), "Ordered", p.Anna.Id), default);
        Assert.Null((await crm.SearchRequestsAsync(Anna(p), new CrmRequestSearch(Search: s, Status: "Ordered"), default)).Items.Single().ClosedOn);
        var own = await crm.CreateRequestAsync(Boris(p), Request($"петли {s}"), default);
        Assert.Equal(3, (await crm.GetClientAsync(Anna(p), client, default)).Sales.Requests.Count);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DeleteRequestAsync(Anna(p), own, default));
        await crm.DeleteRequestAsync(Boris(p), own, default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateRequestAsync(Anna(p), Request(""), default));
    }

    [PostgresFact]
    public async Task Reconciliation_matches_1c_sales_to_clients_by_inn_or_name_for_the_head_only()
    {
        var p = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var s = Guid.NewGuid().ToString("N")[..6];
        var inn = $"30{Random.Shared.Next(1_000_000, 9_999_999)}";
        var byInn = await crm.CreateClientAsync(Head(p), Client($"Клиент по ИНН {s}", inn: inn), default);
        var byName = await crm.CreateClientAsync(Head(p), Client($"Мясная лавка {s}"), default);
        var journalOnly = await crm.CreateClientAsync(Head(p), Client($"Только журнал {s}"), default);
        var day = new DateOnly(2026, 11, 10);
        await crm.CreateSaleAsync(Head(p), Sale(byInn, day, "Клипса 15-8", 10, amount: 1_000_000), default);
        await crm.CreateSaleAsync(Head(p), Sale(byName, day, "Клипса 15-8", 10, amount: 500_000), default);
        await crm.CreateSaleAsync(Head(p), Sale(journalOnly, day, "Клипса 15-8", 1, amount: 10_000), default);

        OneCCounterparty Counterparty(string name, string? cpInn) =>
            new() { SourceEntityType = OneCEntityTypes.Counterparty, SourceEntityId = Guid.NewGuid().ToString(), Name = name, Inn = cpInn };
        OneCDocument Document(string type, OneCCounterparty cp, decimal amount, bool posted = true) =>
            new()
            {
                SourceEntityType = OneCEntityTypes.Document, SourceEntityId = Guid.NewGuid().ToString(), Type = type, SourceType = "РеализацияТоваровУслуг",
                Number = s, DocumentDate = day, Posted = posted, CounterpartySourceId = cp.SourceEntityId, Amount = amount, AmountAccounting = amount,
            };
        var (a, b, c) = (Counterparty($"ООО Другое название {s}", inn), Counterparty($"\"Мясная лавка {s}\" MChJ", null), Counterparty($"Неизвестный {s}", null));
        db.OneCCounterparties.AddRange(a, b, c);
        db.OneCDocuments.AddRange(
            Document(OneCDocumentTypes.Sale, a, 1_200_000), Document(OneCDocumentTypes.SaleReturn, a, 200_000), Document(OneCDocumentTypes.Sale, a, 999, false),
            Document(OneCDocumentTypes.Sale, b, 400_000), Document(OneCDocumentTypes.Sale, c, 70_000));
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.ReconcileAsync(Anna(p), day, null, null, default));
        var report = await crm.ReconcileAsync(Head(p), day, null, null, default);
        Assert.True(report.HasOneC);
        var rows = report.Rows.Where(r => (r.Client?.Name ?? r.Counterparty ?? "").Contains(s)).ToDictionary(r => r.Client?.Id ?? Guid.Empty);
        Assert.Equal(("match", 1_000_000m, 1_000_000m, 2), (rows[byInn].Status, rows[byInn].Journal, rows[byInn].OneC, rows[byInn].OneCDocuments));
        Assert.Equal(("diff", 100_000m), (rows[byName].Status, rows[byName].Difference));
        Assert.Equal(("journal", 10_000m), (rows[journalOnly].Status, rows[journalOnly].Difference));
        Assert.Equal(("oneC", 70_000m), (rows[Guid.Empty].Status, rows[Guid.Empty].OneC));
    }
}
