using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.Procurement;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Деньги сервиса без базы: цены продажи из КП с НДС ровно в итог КП, возврат денег в расчётах, что мешает выполнить заявку.</summary>
public class ServicePaymentRulesTests
{
    private static CrmQuoteLine Line(int no, decimal amount) => new() { LineNo = no, Name = $"Строка {no}", Unit = "шт", Amount = amount };

    private static CrmQuote Quote(decimal vat) => new() { Number = "КП-1", BuyerName = "Клиент", VatAmount = vat };

    [Fact]
    public void Quote_vat_is_spread_over_lines_by_whole_sums_and_adds_up_to_the_quote_total()
    {
        var lines = new[] { Line(1, 100), Line(2, 100), Line(3, 100) };
        var gross = CrmService.GrossOf(Quote(10), lines);

        // 10 ÷ 3 = 3,33 на строку: по 3 сума, оставшийся 1 — первой строке (дробные части равны).
        Assert.Equal([104m, 103m, 103m], lines.Select(l => gross[l.Id]));
        Assert.Equal(310m, gross.Values.Sum());
        Assert.Equal([100m, 100m, 100m], CrmService.GrossOf(Quote(0), lines).Values);

        var uneven = new[] { Line(1, 554_000 - 4_000), Line(2, 4_000) };
        var vat = CrmService.GrossOf(Quote(66_480), uneven);
        Assert.Equal((616_000m, 4_480m), (vat[uneven[0].Id], vat[uneven[1].Id]));
    }

    [Fact]
    public void A_part_sold_in_portions_costs_exactly_its_quote_amount()
    {
        // 100 сум за 3 шт.: по одной — 33,33 + 33,34 + 33,33; сразу две после одной — 66,67.
        var portions = new[] { CrmService.PartSaleAmount(100, 3, 0, 1), CrmService.PartSaleAmount(100, 3, 1, 1), CrmService.PartSaleAmount(100, 3, 2, 1) };
        Assert.Equal([33.33m, 33.34m, 33.33m], portions);
        Assert.Equal(100m, portions.Sum());
        Assert.Equal(66.67m, CrmService.PartSaleAmount(100, 3, 1, 2));
        Assert.Equal(0m, CrmService.PartSaleAmount(100, 0, 0, 1));
    }

    [Fact]
    public void A_refund_takes_the_advance_first_and_then_reopens_the_latest_debt()
    {
        var client = Guid.NewGuid();
        var day = new DateOnly(2026, 11, 1);
        var (early, late) = (new CrmLedgerSale(Guid.CreateVersion7(), client, null, day, day.AddDays(10), 100),
            new CrmLedgerSale(Guid.CreateVersion7(), client, null, day, day.AddDays(20), 100));
        CrmLedgerReceipt Money(int d, decimal amount) => new(client, null, day.AddDays(d), amount, DateTimeOffset.UnixEpoch.AddDays(d));

        var ledger = CrmLedger.Build([early, late], [Money(1, 250), Money(2, -30)]);
        Assert.Equal((20m, 0m), (ledger.Advance(client), ledger.Debt(client, day).Debt));

        // Вернули больше аванса — остаток снова долг, по самой поздней по сроку отгрузке.
        ledger = CrmLedger.Build([early, late], [Money(1, 250), Money(2, -90)]);
        Assert.Equal((0m, 40m), (ledger.Advance(client), ledger.Debt(client, day).Debt));
        Assert.Equal((0m, 40m), (ledger.Remaining(early.Id), ledger.Remaining(late.Id)));
    }

    [Fact]
    public void A_paid_ticket_is_not_completed_without_the_agreed_price()
    {
        var facts = new ServiceFacts(CrmServiceStatus.Diagnosed, true, false, 1, 0, true, false, false, []) { RepairPriced = true };
        Assert.Contains(ServiceFlow.CompletionProblems(facts), p => p.Contains("не согласована"));
        Assert.Contains(ServiceFlow.CompletionProblems(facts with { Quote = ServiceQuoteState.Sent }), p => p.Contains("не согласована"));
        Assert.Empty(ServiceFlow.CompletionProblems(facts with { Quote = ServiceQuoteState.Accepted }));
        Assert.Empty(ServiceFlow.CompletionProblems(facts with { RepairPriced = false }));
        Assert.Contains(ServiceFlow.CompletionProblems(facts with { Quote = ServiceQuoteState.Accepted, QuoteOutdated = true }), p => p.Contains("изменились"));
        Assert.Empty(ServiceFlow.CompletionProblems(facts with { Warranty = true }));
    }
}

/// <summary>
/// Оплаты, продажи и возвраты по сервисной заявке на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): наличные у инженера
/// и касса, безнал по счёту, выдача после оплаты продажей из резерва, продажа услуг при выполнении — в сумме ровно КП, возврат запчасти с
/// исправлением продажи, возврат денег, отмена после оплаты (аванс или возврат), возврат в работу, защита продаж и оплат заявки в CRM.
/// </summary>
public class CrmServicePaymentDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];

    /// <summary>Маржа 40 %, пошлина 10 %, НДС 12 %, цена вверх до 1 000 сум.</summary>
    private static readonly ServiceQuoteInput Pricing = new(MarginPercent: 40, DutyPercent: 10, VatPercent: 12);

    private sealed record World(string S, Guid Client, Guid Machine, Guid Category, User Head, User Engineer, User KeeperUser, User Cashier)
    {
        public ServiceContext HeadCtx => new(Head.Id, true, true);
        public ServiceContext Eng => new(Engineer.Id, false, true);
        public ServiceContext Cash => new(Cashier.Id, false, false, true);
        public CrmContext Sales => new(Head.Id, true);
    }

    private async Task<World> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await DbSeeder.SeedProcurementAsync(db, CancellationToken.None);
        await ServiceSupplyRoute.OldAsync(db); // прежний путь запчастей сервиса (без процесса); путь через процесс — ServicePartsProcessDbTests
        var department = new Department { Code = $"spm-{s}", Name = $"Сервис {s}" };
        User Person(string login, string name, params string[] permissions)
        {
            var user = new User { Login = $"{login}-{s}", FullName = $"{name} {s}", Department = department };
            var role = new Role { Name = $"{name} {s}" };
            foreach (var permission in permissions)
            {
                role.Permissions.Add(new RolePermission { Code = permission });
            }

            user.Roles.Add(new UserRole { Role = role });
            return user;
        }

        var head = Person("pm-head", "Руководитель сервиса", Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage, Permissions.CrmManage);
        var engineer = Person("pm-eng", "Инженер", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var keeper = Person("pm-kpr", "Кладовщик", Keeper);
        var cashier = Person("pm-cash", "Бухгалтер", Permissions.ServiceUse, Permissions.ServiceCash);
        db.Users.AddRange(head, engineer, keeper, cashier);
        var client = new CrmClient { Name = $"Мясокомбинат {s}" };
        var machine = new CrmEquipment { Client = client, Model = $"Куттер {s}", SerialNumber = $"SN-{s}" };
        db.CrmClients.Add(client);
        db.CrmEquipment.Add(machine);
        await db.SaveChangesAsync();
        var category = await db.ProcurementCategories.Where(c => c.Code == "components").Select(c => c.Id).SingleAsync();
        await Crm(c => c.SaveQuoteSettingsAsync(new CrmContext(head.Id, true), new CrmQuoteSettingsInput($"ООО «Сервис» {s}", "123456789", null, null, null, null, null, null,
            null, null, null, null, null, null, 12, 40, 10, 1000, null, null, null, null), default));
        return new World(s, client.Id, machine.Id, category, head, engineer, keeper, cashier);
    }

    private async Task<T> Crm<T>(Func<CrmService, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<CrmService>());
    }

    private Task Crm(Func<CrmService, Task> act) => Crm(async c =>
    {
        await act(c);
        return true;
    });

    private async Task<T> DbAsync<T>(Func<OneBaseDbContext, Task<T>> read)
    {
        using var scope = fixture.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private async Task<Guid> StockItemAsync(World w, string name, decimal qty, decimal cost)
    {
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var c = await sp.GetRequiredService<ProcurementRequestService>().ContextAsync(w.KeeperUser.Id, Keeper.ToHashSet(), default);
        var stock = sp.GetRequiredService<ProcurementStockService>();
        var id = await stock.CreateItemAsync(c, new ProcurementCatalogInput($"SM-{Guid.NewGuid():N}"[..12], $"{name} {w.S}", w.Category, "шт", null, null, 0), default);
        await stock.ReceiptAsync(c, new ProcurementStockOperationInput([new(id, qty, cost)], "Начальный остаток", "ОСВ"), default);
        return id;
    }

    private Task<(decimal OnHand, decimal Reserved)> BalanceAsync(Guid item) => DbAsync(async db =>
    {
        var rows = await db.ProcurementStockBalances.AsNoTracking().Where(b => b.ItemId == item).ToListAsync();
        return (rows.Sum(b => b.OnHand), rows.Sum(b => b.Reserved));
    });

    /// <summary>Платная заявка: выезд 150 000 и диагностика 100 000 (без НДС), диагноз со стоимостью работ.</summary>
    private async Task<Guid> PaidTicketAsync(World w, decimal? repair)
    {
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, new ServiceTicketInput(w.Client, w.Machine, null, "Repair", "Normal", null, "Не режет", null, null,
            Today.AddDays(-2), null, null, w.Engineer.Id, null, null), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 3, 0, 120_000, "Осмотр и диагностика", VisitFee: 150_000,
            DiagnosticsFee: 100_000), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ ножей", "Замена ножей", false, repair), default));
        return id;
    }

    /// <summary>
    /// КП по заявке с ножами из резерва: выезд 150 000, диагностика 100 000, работы 300 000, ножи 2 × 2 000 (700 ÷ 0,6 → 2 000); итого
    /// 554 000 + НДС 66 480 = 620 480. С НДС: выезд 168 000, диагностика 112 000, работы 336 000, ножи 4 480 (по 2 240).
    /// </summary>
    private async Task<(Guid Ticket, Guid Part, Guid Item)> AcceptedAsync(World w, decimal prepayment = 100)
    {
        var knife = await StockItemAsync(w, "Нож куттера", 5, 700);
        var id = await PaidTicketAsync(w, 300_000);
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 2, null, null, knife), default));
        await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(), default));
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing with { PrepaymentPercent = prepayment }, default));
        await Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Sent", null), default));
        return (id, part, knife);
    }

    private Task Accept(World w, Guid id) => Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Accepted", null), default));

    private Task<ServiceCard> CardAsync(World w, Guid id) => Crm(c => c.GetTicketAsync(w.HeadCtx, id, default));

    private Task<CrmClientSales> ClientAsync(World w) => Crm(async c => (await c.GetClientAsync(w.Sales, w.Client, default)).Sales);

    private Task<List<CrmSaleDocument>> SalesAsync(Guid ticket) => DbAsync(db => db.CrmSaleDocuments.AsNoTracking().IgnoreQueryFilters().Include(d => d.Lines)
        .Where(d => d.ServiceTicketId == ticket).OrderBy(d => d.CreatedAt).ThenBy(d => d.Number).ToListAsync());

    private Task<List<CrmReceipt>> ReceiptsAsync(World w) => DbAsync(db => db.CrmReceipts.AsNoTracking().IgnoreQueryFilters().Where(r => r.ClientId == w.Client)
        .OrderBy(r => r.CreatedAt).ToListAsync());

    private Task<bool> NotifiedAsync(User user, string title) => DbAsync(db => db.UserNotifications.AnyAsync(n => n.RecipientId == user.Id && n.Title.Contains(title)));

    [PostgresFact]
    public async Task Cash_at_the_engineer_counts_for_the_ticket_and_the_quote_total_is_sold_exactly_once()
    {
        var w = await SeedAsync();
        var (id, part, knife) = await AcceptedAsync(w);

        // Счёт на оплату по выставленному КП — в КП и в истории; безнал потом по нему.
        await Crm(c => c.SetQuoteInvoiceAsync(w.Eng, id, new ServiceInvoiceInput("СЧ-41"), default));
        await Accept(w, id);
        var card = await CardAsync(w, id);
        Assert.Equal(("AwaitingPayment", 620_480m, 620_480m, "СЧ-41"), (card.Ticket.Status, card.Money!.QuoteTotal!.Value, card.Money.Required, card.Money.InvoiceNumber));
        Assert.Contains(card.Events!, e => e.Kind == "Quote" && e.Text.Contains("Счёт на оплату № СЧ-41"));

        // Наличные у инженера: для заявки оплачено, в журнале оплат CRM — ещё нет, касса получает уведомление; повтор формы — та же запись.
        var key = Guid.NewGuid();
        var cash = await Crm(c => c.RecordPaymentAsync(w.Eng, id, new ServicePaymentInput("Cash", 300_000, Note: "Директор отдал на объекте", ClientKey: key), default));
        Assert.Equal(cash, await Crm(c => c.RecordPaymentAsync(w.Eng, id, new ServicePaymentInput("Cash", 300_000, ClientKey: key), default)));
        Assert.Empty(await ReceiptsAsync(w));
        Assert.True(await NotifiedAsync(w.Cashier, "Наличные у инженера"));
        card = await CardAsync(w, id);
        Assert.Equal((300_000m, 300_000m, 0m), (card.Money!.Paid, card.Money.AtEngineer, card.Money.Posted));
        Assert.Equal(("AtEngineer", true), (card.Money.Payments.Single().Status, card.Money.Payments.Single().CanCancel));
        Assert.Equal("AwaitingPayment", card.Ticket.Status);

        // Безнал и проведение — только касса; выдача до полной предоплаты — нет.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.RecordPaymentAsync(w.Eng, id, new ServicePaymentInput("Bank", 320_480, DocumentNumber: "1"), default)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.RecordPaymentAsync(w.Eng, id, new ServicePaymentInput("Cash", 1, DocumentNumber: "1", Posted: true), default)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.PostPaymentAsync(w.Eng, cash, new ServicePaymentPostInput("ПКО-1"), default)));
        var early = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 1)]), default)));
        Assert.Contains("выдача после оплаты", early.Message);
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.RecordPaymentAsync(w.Cash, id, new ServicePaymentInput("Bank", 320_480), default)));

        // Поступление по счёту: касса по выписке — сразу оплата клиента в журнале (номер счёта из КП); оплачено всё — инженеру «внесена».
        var bank = await Crm(c => c.RecordPaymentAsync(w.Cash, id, new ServicePaymentInput("Bank", 320_480, DocumentNumber: "п/п 77"), default));
        var receipt = (await ReceiptsAsync(w)).Single();
        Assert.Equal((320_480m, CrmReceiptMethod.Bank, "п/п 77", Today), (receipt.Amount, receipt.Method, receipt.DocumentNumber, receipt.Date));
        Assert.Contains("счёт № СЧ-41", receipt.Notes);
        Assert.Equal("СЧ-41", await DbAsync(db => db.CrmServicePayments.Where(p => p.Id == bank).Select(p => p.InvoiceNumber).SingleAsync()));
        Assert.True(await NotifiedAsync(w.Engineer, "внесена"));
        Assert.Equal("ReadyToIssue", (await CardAsync(w, id)).Ticket.Status);

        // Выдача — продажа SL- из резерва заявки со списанием SHP-; цена — из КП с НДС, по одной штуке — ровно сумма КП.
        var first = await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 1)], ClientKey: Guid.NewGuid()), default));
        await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 1)]), default));
        Assert.Equal((3m, 0m), await BalanceAsync(knife));
        var stockDoc = await DbAsync(db => db.ProcurementStockDocuments.AsNoTracking().SingleAsync(d => d.Id == first));
        Assert.Equal(ProcurementStockDocumentKind.Sale, stockDoc.Kind);
        Assert.StartsWith("SHP", stockDoc.Number);
        var sales = await SalesAsync(id);
        Assert.Equal([2_240m, 2_240m], sales.Select(s => s.Lines.Single().Amount));
        Assert.All(sales, s => Assert.Equal((knife, part, CrmSaleDocumentStatus.Posted), (s.Lines.Single().ItemId!.Value, s.Lines.Single().ServicePartId!.Value, s.Status)));
        Assert.Equal(first, sales[0].StockDocumentId);
        Assert.Equal((316_000m, 0m), ((await ClientAsync(w)).Advance, (await ClientAsync(w)).Debt));

        // Продажи и оплаты заявки в CRM не отменяются и не правятся — только через заявку.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CancelSaleDocumentAsync(w.Sales, sales[0].Id, new CrmCancelInput("Ошибка"), default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CancelReceiptAsync(w.Sales, receipt.Id, new CrmCancelInput("Ошибка"), default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.DeleteTicketAsync(w.HeadCtx, id, default)));

        // Выполнена: выезд, диагностика и работы — продажей услуг; всего продано ровно на итог КП; наличные ещё у инженера — долг клиента.
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Ножи заменены, куттер режет"), default));
        sales = await SalesAsync(id);
        var services = sales.Last();
        Assert.Equal([168_000m, 112_000m, 336_000m], services.Lines.OrderBy(l => l.LineNo).Select(l => l.Amount));
        Assert.All(services.Lines, l => Assert.Null(l.ItemId));
        Assert.Null(services.StockDocumentId);
        Assert.Equal(620_480m, sales.Where(s => s.Status == CrmSaleDocumentStatus.Posted).SelectMany(s => s.Lines).Sum(l => l.Amount));
        card = await CardAsync(w, id);
        Assert.Equal(("Done", 620_480m, 0m), (card.Ticket.Status, card.Money!.Sold, card.Money.Balance));
        Assert.Equal(["Parts", "Parts", "Services"], card.Money.Sales.Select(s => s.Kind));
        Assert.Contains(card.Events!, e => e.Kind == "Closed" && e.Text.Contains("Услуги проданы"));
        Assert.Equal((300_000m, 0m), ((await ClientAsync(w)).Debt, (await ClientAsync(w)).Advance));

        // Касса видит наличные у инженера и принимает их с номером ПКО (без номера — нет): оплата клиента появляется, долга нет.
        var desk = await Crm(c => c.ServiceCashDeskAsync(w.Cash, default));
        Assert.Contains(desk.AtEngineers, r => r.PaymentId == cash && r.TicketNumber == card.Ticket.Number && r.Amount == 300_000 && r.Days == 0);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.ServiceCashDeskAsync(w.HeadCtx, default)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.PostPaymentAsync(w.Cash, cash, new ServicePaymentPostInput(null), default)));
        await Crm(c => c.PostPaymentAsync(w.Cash, cash, new ServicePaymentPostInput("ПКО-17"), default));
        await Crm(c => c.PostPaymentAsync(w.Cash, cash, new ServicePaymentPostInput("ПКО-18"), default));
        var receipts = await ReceiptsAsync(w);
        Assert.Equal([320_480m, 300_000m], receipts.Select(r => r.Amount));
        Assert.Equal((CrmReceiptMethod.Cash, "ПКО-17"), (receipts[1].Method, receipts[1].DocumentNumber));
        Assert.Contains("наличные получил", receipts[1].Notes);
        Assert.DoesNotContain((await Crm(c => c.ServiceCashDeskAsync(w.Cash, default))).AtEngineers, r => r.PaymentId == cash);
        Assert.Equal((0m, 0m), ((await ClientAsync(w)).Debt, (await ClientAsync(w)).Advance));
        Assert.Equal(("Posted", 620_480m), ((await CardAsync(w, id)).Money!.Payments.First().Status, (await CardAsync(w, id)).Money!.Posted));
    }

    [PostgresFact]
    public async Task A_returned_part_corrects_its_sale_and_the_money_left_is_refunded_by_the_cash_desk()
    {
        var w = await SeedAsync();
        var (id, part, knife) = await AcceptedAsync(w);
        await Accept(w, id);
        var bank = await Crm(c => c.RecordPaymentAsync(w.Cash, id, new ServicePaymentInput("Bank", 620_480, DocumentNumber: "п/п 5"), default));
        await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 2)]), default));
        var sold = (await SalesAsync(id)).Single();
        Assert.Equal((2m, 4_480m), (sold.Lines.Single().Quantity, sold.Lines.Single().Amount));

        // Клиент вернул нож: документ возврата на склад, продажа отменена и проведена заново на одну штуку (та же отгрузка и дата).
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.ReturnPartsAsync(w.Eng, id, new ServiceReturnInput([new(part, 3)], "client", "Не подошёл"), default)));
        var back = await Crm(c => c.ReturnPartsAsync(w.Eng, id, new ServiceReturnInput([new(part, 1)], "client", "Не подошёл"), default));
        Assert.StartsWith("RT", await DbAsync(db => db.ProcurementStockDocuments.Where(d => d.Id == back).Select(d => d.Number).SingleAsync()));
        Assert.Equal((4m, 0m), await BalanceAsync(knife));
        var sales = await SalesAsync(id);
        Assert.Equal(2, sales.Count);
        Assert.Equal(CrmSaleDocumentStatus.Cancelled, sales[0].Status);
        Assert.Equal((sold.Id, CrmSaleDocumentStatus.Posted, sold.StockDocumentId, sold.Date), (sales[1].ReplacesId!.Value, sales[1].Status, sales[1].StockDocumentId, sales[1].Date));
        Assert.Equal((1m, 2_240m, part), (sales[1].Lines.Single().Quantity, sales[1].Lines.Single().Amount, sales[1].Lines.Single().ServicePartId!.Value));
        Assert.Contains((await CardAsync(w, id)).Events!, e => e.Kind == "Returned" && e.Text.Contains("исправлена"));

        // Выполнена: услуги — по КП; продано 618 240, оплачено 620 480 — у клиента аванс 2 240.
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Заменён один нож"), default));
        var card = await CardAsync(w, id);
        Assert.Equal((618_240m, -2_240m), (card.Money!.Sold, card.Money.Balance));
        Assert.Equal((0m, 2_240m), ((await ClientAsync(w)).Debt, (await ClientAsync(w)).Advance));

        // Возврат денег — касса, не больше свободных денег заявки, с номером и причиной; в журнале оплат — минус со ссылкой на оплату.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.RefundPaymentAsync(w.HeadCtx, bank, new ServiceRefundInput(2_240, "Bank", null, "п/п 9", "Нож вернули"), default)));
        var tooMuch = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(3_000, "Bank", null, "п/п 9", "Нож вернули"), default)));
        Assert.Contains("Свободных денег", tooMuch.Message);
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(2_240, "Bank", null, "п/п 9", null), default)));
        var key = Guid.NewGuid();
        var refund = await Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(2_240, "Bank", null, "п/п 9", "Нож вернули", key), default));
        Assert.Equal(refund, await Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(2_240, "Bank", null, "п/п 9", "Нож вернули", key), default)));
        var receipts = await ReceiptsAsync(w);
        Assert.Equal([620_480m, -2_240m], receipts.Select(r => r.Amount));
        Assert.Equal(receipts[0].Id, receipts[1].RefundOfId);
        Assert.Equal((0m, 0m), ((await ClientAsync(w)).Debt, (await ClientAsync(w)).Advance));
        card = await CardAsync(w, id);
        Assert.Equal((618_240m, 2_240m, 0m), (card.Money!.Paid, card.Money.Refunded, card.Money.Balance));
        Assert.Equal((2_240m, false), (card.Money.Payments[0].Refunded, card.Money.Payments[0].CanCancel));

        // Оплату с возвратом не отменить; возврат в CRM не отменить; касса отменяет ошибочный возврат — аванс снова 2 240.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CancelPaymentAsync(w.Cash, bank, new ServicePaymentCancelInput("Ошибка"), default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CancelReceiptAsync(w.Sales, receipts[1].Id, new CrmCancelInput("Ошибка"), default)));
        await Crm(c => c.CancelPaymentAsync(w.Cash, refund, new ServicePaymentCancelInput("Возврат не отправлен банком"), default));
        Assert.Single(await DbAsync(db => db.CrmReceipts.Where(r => r.ClientId == w.Client).ToListAsync()));
        Assert.Equal(2_240m, (await ClientAsync(w)).Advance);
    }

    [PostgresFact]
    public async Task Cancelling_a_paid_ticket_bills_the_visits_and_the_money_left_is_refunded_or_kept_as_advance()
    {
        var w = await SeedAsync();
        var id = await PaidTicketAsync(w, 300_000);
        await Crm(c => c.BuildServiceQuoteAsync(w.Eng, id, Pricing, default));
        await Crm(c => c.SetServiceQuoteStatusAsync(w.Eng, id, new CrmQuoteStatusInput("Sent", null), default));
        await Accept(w, id);
        var bank = await Crm(c => c.RecordPaymentAsync(w.Cash, id, new ServicePaymentInput("Bank", 616_000, DocumentNumber: "п/п 12"), default));

        // Деньги клиента остаются — без решения «аванс или вернуть» не отменить.
        var undecided = await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.CancelTicketAsync(w.Eng, id, new ServiceCancelInput("Клиент купил новый куттер"), default)));
        Assert.Contains(ProcurementRules.Money(616_000), undecided.Message);

        // Отмена с выставлением выезда и диагностики (168 000 + 112 000 с НДС), остаток 336 000 — вернуть: касса получает задачу.
        await Crm(c => c.CancelTicketAsync(w.Eng, id, new ServiceCancelInput("Клиент купил новый куттер", "Refund", true), default));
        var card = await CardAsync(w, id);
        Assert.Equal(("Cancelled", "Refund", 280_000m, 336_000m), (card.Ticket.Status, card.Money!.CancelMoney, card.Money.Sold, card.Money.ToRefund));
        var services = (await SalesAsync(id)).Single();
        Assert.Equal([168_000m, 112_000m], services.Lines.OrderBy(l => l.LineNo).Select(l => l.Amount));
        Assert.True(await NotifiedAsync(w.Cashier, "Вернуть клиенту 336"));
        Assert.Contains((await Crm(c => c.ServiceCashDeskAsync(w.Cash, default))).Refunds, r => r.TicketId == id && r.Amount == 336_000);
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CancelSaleDocumentAsync(w.Sales, services.Id, new CrmCancelInput("Ошибка"), default)));

        // Касса возвращает 336 000 (больше — нет): к возврату ничего, расчёты с клиентом закрыты.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(336_001, "Bank", null, "п/п 13", "Отмена заявки"), default)));
        await Crm(c => c.RefundPaymentAsync(w.Cash, bank, new ServiceRefundInput(336_000, "Bank", null, "п/п 13", "Отмена заявки"), default));
        Assert.DoesNotContain((await Crm(c => c.ServiceCashDeskAsync(w.Cash, default))).Refunds, r => r.TicketId == id);
        Assert.Equal((0m, 0m), ((await ClientAsync(w)).Debt, (await ClientAsync(w)).Advance));

        // Вернули в работу: продажа услуг отменена, решение по деньгам снято — оплаченное снова аванс клиента.
        await Crm(c => c.ReopenTicketAsync(w.HeadCtx, id, default));
        card = await CardAsync(w, id);
        Assert.Equal((null, 0m, 280_000m), (card.Money!.CancelMoney, card.Money.Sold, card.Money.Paid));
        Assert.Equal(CrmSaleDocumentStatus.Cancelled, (await SalesAsync(id)).Single().Status);
        Assert.Contains(card.Events!, e => e.Kind == "Reopened" && e.Text.Contains(services.Number));
        Assert.Equal(280_000m, (await ClientAsync(w)).Advance);

        // Снова отмена — без выставления, деньги остаются авансом: касса ничего не возвращает.
        await Crm(c => c.CancelTicketAsync(w.Eng, id, new ServiceCancelInput("Ремонт не нужен", "Advance"), default));
        card = await CardAsync(w, id);
        Assert.Equal(("Advance", 0m), (card.Money!.CancelMoney, card.Money.ToRefund));
        Assert.Contains(card.Events!, e => e.Kind == "Cancelled" && e.Text.Contains("остаются авансом"));
        Assert.DoesNotContain((await Crm(c => c.ServiceCashDeskAsync(w.Cash, default))).Refunds, r => r.TicketId == id);
        Assert.Equal(280_000m, (await ClientAsync(w)).Advance);
    }

    [PostgresFact]
    public async Task A_visit_only_ticket_closes_with_debt_and_is_paid_later_while_an_unagreed_repair_price_blocks_completion()
    {
        var w = await SeedAsync();

        // Стоимость работ в диагнозе без согласованного КП — выполнить нельзя.
        var priced = await PaidTicketAsync(w, 300_000);
        var blocked = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CompleteTicketAsync(w.Eng, priced, new ServiceCloseInput("Готово"), default)));
        Assert.Contains("не согласована", blocked.Message);

        // Только выезд и диагностика, без КП: при выполнении — продажа услуг с НДС из настроек (12 %); клиент должен.
        var id = await PaidTicketAsync(w, null);
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput("Ножи заточены на месте"), default));
        var services = (await SalesAsync(id)).Single();
        Assert.Equal([168_000m, 112_000m], services.Lines.OrderBy(l => l.LineNo).Select(l => l.Amount));
        Assert.Equal(280_000m, (await ClientAsync(w)).Debt);

        // Оплата по закрытой заявке: наличные у инженера долг не гасят, касса провела — долга нет.
        var cash = await Crm(c => c.RecordPaymentAsync(w.Eng, id, new ServicePaymentInput("Cash", 280_000), default));
        Assert.Equal(280_000m, (await ClientAsync(w)).Debt);
        await Crm(c => c.PostPaymentAsync(w.Cash, cash, new ServicePaymentPostInput("ПКО-3"), default));
        Assert.Equal((0m, 0m), ((await ClientAsync(w)).Debt, (await ClientAsync(w)).Advance));
        Assert.Equal(("Done", 0m), ((await CardAsync(w, id)).Ticket.Status, (await CardAsync(w, id)).Money!.Balance));

        // Касса может отменить только проведённое ею; инженер свою запись о наличных — пока она у него.
        var wrong = await Crm(c => c.RecordPaymentAsync(w.Eng, id, new ServicePaymentInput("Cash", 5_000), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.CancelPaymentAsync(w.Eng, wrong, new ServicePaymentCancelInput(null), default)));
        await Crm(c => c.CancelPaymentAsync(w.Eng, wrong, new ServicePaymentCancelInput("Ошибся суммой"), default));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.PostPaymentAsync(w.Cash, wrong, new ServicePaymentPostInput("ПКО-4"), default)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Crm(c => c.CancelPaymentAsync(w.Eng, cash, new ServicePaymentCancelInput("Ошибка"), default)));
        Assert.Equal(["Posted", "Cancelled"], (await CardAsync(w, id)).Money!.Payments.Select(p => p.Status));

        // Гарантийный случай не оплачивается.
        var warranty = await Crm(c => c.CreateTicketAsync(w.Eng, new ServiceTicketInput(w.Client, w.Machine, null, "Warranty", "Normal", null, "Гарантия", null, null,
            Today, null, null, w.Engineer.Id, null, null), default));
        await Crm(c => c.AddVisitAsync(w.Eng, warranty, new ServiceVisitInput(Today, null, 1, 0, 0, "Осмотр"), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, warranty, new ServiceDiagnosisInput("Брак", null, true), default));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.RecordPaymentAsync(w.Cash, warranty, new ServicePaymentInput("Bank", 1_000, DocumentNumber: "1"), default)));
        Assert.Null((await CardAsync(w, warranty)).Money);
    }

    /// <summary>
    /// Перенос таблиц поверх оплаты по заявке: та же оплата в таблице (клиент, дата, сумма) узнаётся и не задваивается, а изменённая строка
    /// таблицы оплату заявки не исправляет — только предупреждение (исправляют в заявке).
    /// </summary>
    [PostgresFact]
    public async Task A_sheets_import_recognizes_a_service_payment_but_does_not_correct_it()
    {
        var w = await SeedAsync();
        var id = await PaidTicketAsync(w, null);
        await Crm(c => c.RecordPaymentAsync(w.Cash, id, new ServicePaymentInput("Bank", 1_000_000, Today.AddDays(-1), "п/п 3"), default));
        var name = await DbAsync(db => db.CrmClients.Where(c => c.Id == w.Client).Select(c => c.Name).SingleAsync());
        CrmSheetsImportDbTests.Book Book(string method) => new(
            CrmSheetsImportDbTests.Sheet("Клиенты", ["Клиент", "Статус"], [name, "Клиент"]),
            CrmSheetsImportDbTests.Sheet("Клипсы оплаты", ["Дата оплаты", "Клиент", "Сумма", "Способ оплаты", "Комментарий"], ["2026-12-09", name, "1000000", method, ""]));
        var ctx = new CrmContext(w.Head.Id, true);

        var first = await CrmSheetsImportDbTests.Run(fixture, Book("Перечисление"), $"service-pay-{w.S}-1", ctx, apply: true);
        Assert.Equal((0, 1), (first.Sections.Single(x => x.Code == "clip-cash").New, first.Sections.Single(x => x.Code == "clip-cash").Matched));
        var second = await CrmSheetsImportDbTests.Run(fixture, Book("Наличные"), $"service-pay-{w.S}-2", ctx, apply: true);
        Assert.Equal((0, 0, 1), (second.Sections.Single(x => x.Code == "clip-cash").New, second.Sections.Single(x => x.Code == "clip-cash").Changed,
            second.Sections.Single(x => x.Code == "clip-cash").Same));
        Assert.Contains(second.Warnings, x => x.Text.Contains("оплата по сервисной заявке"));
        var receipt = (await ReceiptsAsync(w)).Single();
        Assert.Equal((1_000_000m, CrmReceiptMethod.Bank, "п/п 3"), (receipt.Amount, receipt.Method, receipt.DocumentNumber));
    }

    /// <summary>
    /// Отчёт сервиса за период — деньги один раз: выручка по услугам (продажа при выполнении), гарантия — запчасти по себестоимости за вычетом
    /// возвращённого и расходы на выезды, поступило — только проведённое, наличные у инженеров — отдельно. Сравнение до и после действий теста.
    /// </summary>
    [PostgresFact]
    public async Task The_service_report_counts_revenue_warranty_costs_and_money_once()
    {
        var w = await SeedAsync();
        var (from, to) = (new DateOnly(2026, 12, 1), new DateOnly(2027, 11, 30));
        var before = (await Crm(c => c.ServiceReportAsync(from, to, default))).Money!;

        var paid = await PaidTicketAsync(w, null);
        await Crm(c => c.CompleteTicketAsync(w.Eng, paid, new ServiceCloseInput("Заточены ножи"), default));
        await Crm(c => c.RecordPaymentAsync(w.Eng, paid, new ServicePaymentInput("Cash", 100_000), default));
        await Crm(c => c.RecordPaymentAsync(w.Cash, paid, new ServicePaymentInput("Bank", 150_000, DocumentNumber: "п/п 8"), default));

        var knife = await StockItemAsync(w, "Нож гарантийный", 5, 700);
        var warranty = await Crm(c => c.CreateTicketAsync(w.Eng, new ServiceTicketInput(w.Client, w.Machine, null, "Warranty", "Normal", null, "Гарантия", null, null,
            Today, null, null, w.Engineer.Id, null, null), default));
        await Crm(c => c.AddVisitAsync(w.Eng, warranty, new ServiceVisitInput(Today, null, 2, 0, 50_000, "Осмотр"), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, warranty, new ServiceDiagnosisInput("Брак ножа", null, true), default));
        var part = await Crm(c => c.AddPartAsync(w.Eng, warranty, new ServicePartInput(null, null, 2, null, null, knife), default));
        await Crm(c => c.SupplyPartsAsync(w.Eng, warranty, new ServiceSupplyInput(), default));
        await Crm(c => c.IssuePartsAsync(w.Eng, warranty, new ServiceIssueInput([new(part, 2)]), default));
        await Crm(c => c.ReturnPartsAsync(w.Eng, warranty, new ServiceReturnInput([new(part, 1)], "engineer", "Хватило одного"), default));

        var after = (await Crm(c => c.ServiceReportAsync(from, to, default))).Money!;
        Assert.Equal((0m, 280_000m, 700m, 50_000m, 150_000m, 100_000m),
            (after.PartsRevenue - before.PartsRevenue, after.ServicesRevenue - before.ServicesRevenue, after.WarrantyParts - before.WarrantyParts,
                after.WarrantyVisits - before.WarrantyVisits, after.Received - before.Received, after.AtEngineers - before.AtEngineers));
    }
}
