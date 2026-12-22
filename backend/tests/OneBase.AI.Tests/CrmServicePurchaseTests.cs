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

/// <summary>
/// Закупки и инвойсы по сервисной заявке на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): инвойс поставщика к
/// предложению и заказу, оплата поставщику и затраты (таможня, пошлина, фрахт) строками платёжного календаря со ссылкой на заказ, повтор
/// формы, права, доставка, приход на склад с затратами в себестоимости; блок «Закупки и инвойсы» в карточке заявки и её история.
/// </summary>
public class CrmServicePurchaseDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];
    private static readonly string[] Supply = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementManage];
    private static readonly string[] Finance = [Permissions.FinancePlan];

    private sealed record World(string S, Guid Client, Guid Machine, Guid Category, User Head, User Engineer, User KeeperUser, User SupplyUser, User FinanceUser)
    {
        public ServiceContext HeadCtx => new(Head.Id, true, true);
        public ServiceContext Eng => new(Engineer.Id, false, true);
        public PlanContext Plan => new(FinanceUser.Id, true);
    }

    private async Task<World> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await DbSeeder.SeedProcurementAsync(db, CancellationToken.None);
        await ServiceSupplyRoute.OldAsync(db); // прежний путь запчастей сервиса (без процесса); путь через процесс — ServicePartsProcessDbTests
        var department = new Department { Code = $"svb-{s}", Name = $"Сервис {s}" };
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

        var head = Person("sb-head", "Руководитель сервиса", Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage);
        var engineer = Person("sb-eng", "Инженер", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var keeper = Person("sb-kpr", "Кладовщик", Keeper);
        var supply = Person("sb-sup", "Снабженец", Supply);
        var finance = Person("sb-fin", "Финансист", Finance);
        db.Users.AddRange(head, engineer, keeper, supply, finance);
        var client = new CrmClient { Name = $"Мясокомбинат {s}" };
        var machine = new CrmEquipment { Client = client, Model = $"Куттер {s}", SerialNumber = $"SN-{s}" };
        db.CrmClients.Add(client);
        db.CrmEquipment.Add(machine);
        await db.SaveChangesAsync();
        var category = await db.ProcurementCategories.Where(c => c.Code == "components").Select(c => c.Id).SingleAsync();
        return new World(s, client.Id, machine.Id, category, head, engineer, keeper, supply, finance);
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

    private async Task<T> As<T>(User user, string[] permissions, Func<IServiceProvider, ProcurementContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var ctx = await sp.GetRequiredService<ProcurementRequestService>().ContextAsync(user.Id, permissions.ToHashSet(), default);
        return await act(sp, ctx);
    }

    private Task Orders(User user, string[] permissions, Func<ProcurementOrderService, ProcurementContext, Task> act) => As(user, permissions, async (sp, c) =>
    {
        await act(sp.GetRequiredService<ProcurementOrderService>(), c);
        return true;
    });

    private async Task<T> DbAsync<T>(Func<OneBaseDbContext, Task<T>> read)
    {
        using var scope = fixture.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private Task<Guid> StockItemAsync(World w, string name, decimal qty, decimal cost) => As(w.KeeperUser, Keeper, async (sp, c) =>
    {
        var stock = sp.GetRequiredService<ProcurementStockService>();
        var id = await stock.CreateItemAsync(c, new ProcurementCatalogInput($"SB-{Guid.NewGuid():N}"[..12], $"{name} {w.S}", w.Category, "шт", null, null, 0), default);
        await stock.ReceiptAsync(c, new ProcurementStockOperationInput([new(id, qty, cost)], "Начальный остаток", "ОСВ"), default);
        return id;
    });

    private Task<ServiceCard> CardAsync(World w, Guid id) => Crm(c => c.GetTicketAsync(w.HeadCtx, id, default));

    private Task<ProcurementOrderDetail> OrderAsync(World w, Guid id) =>
        As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().GetAsync(c, id, default));

    /// <summary>Гарантийная заявка с диагнозом и ремнём: 1 на складе, 2 — к закупке; возвращает заявку, позицию снабжения и ремень.</summary>
    private async Task<(Guid Ticket, Guid Request, Guid RequestItem, Guid Belt)> SuppliedAsync(World w)
    {
        var belt = await StockItemAsync(w, "Ремень привода", 1, 500_000);
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, new ServiceTicketInput(w.Client, w.Machine, null, "Warranty", "Normal", null, "Не крутит нож", null, null,
            Today.AddDays(-2), null, null, w.Engineer.Id, null, null), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 2, 0, 80_000, "Осмотр"), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Порван ремень", "Заменить ремень", true), default));
        await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 3, null, null, belt), default));
        var request = (await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(), default)))!.Value;
        var item = await DbAsync(db => db.ProcurementRequestItems.AsNoTracking().SingleAsync(i => i.RequestId == request));
        return (id, request, item.Id, belt);
    }

    private Task<Guid> SupplierAsync(World w) => As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementSupplierService>().CreateAsync(c,
        new ProcurementSupplierInput($"Riemen GmbH {w.S}-{Guid.NewGuid():N}"[..28], null, null, null, null, null, null, null, null, null, 3, null, [w.Category]), default));

    [PostgresFact]
    public async Task Invoice_payments_customs_and_receipt_go_through_the_order_into_the_unit_cost_and_the_ticket_card()
    {
        var w = await SeedAsync();
        var (id, request, requestItem, belt) = await SuppliedAsync(w);
        var supplier = await SupplierAsync(w);

        // Инвойс к предложению: в валюте — только с курсом; с курсом — предложение в карточке заявки «инвойс получен».
        var invoice = new ProcurementOfferInput(supplier, Today.AddDays(30), 21, 0, 12, true, null, null, null, null, [new ProcurementOfferLineInput(requestItem, 480_000)],
            "INV-2026-117", Today.AddDays(-1), "EUR", 80);
        await Assert.ThrowsAsync<FieldValidationException>(() => As(w.SupplyUser, Supply, (sp, c) =>
            sp.GetRequiredService<ProcurementOrderService>().CreateOfferAsync(c, request, invoice, default)));
        var offer = await As(w.SupplyUser, Supply, (sp, c) =>
            sp.GetRequiredService<ProcurementOrderService>().CreateOfferAsync(c, request, invoice with { InvoiceRate = 12_000 }, default));
        var card = await CardAsync(w, id);
        var row = card.Purchases!.Single();
        Assert.Equal(("Offer", "Инвойс получен", "INV-2026-117", "EUR", 80m, 21), (row.Kind, row.StatusLabel, row.InvoiceNumber, row.InvoiceCurrency, row.InvoiceAmount,
            row.DeliveryDays));
        Assert.Equal((2m, 480_000m), (row.Lines.Single().Quantity, row.Lines.Single().UnitPrice));
        Assert.Contains(card.Events!, e => e.Kind == "Invoice" && e.Text.Contains("инвойс № INV-2026-117"));

        // Заказ по предложению: инвойс переходит в заказ; заказано — «заказано, ожидается».
        var order = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateAsync(c,
            new ProcurementOrderInput(supplier, offer, w.SupplyUser.Id, Today.AddDays(21), null, 0, 12, true, 0, null, [new ProcurementOrderLineInput(requestItem, 2, 480_000)],
                Submit: true), default));
        await Orders(w.SupplyUser, Supply, (o, c) => o.MarkOrderedAsync(c, order, Today.AddDays(-3), default));
        var detail = await OrderAsync(w, order);
        Assert.Equal(("INV-2026-117", "EUR", 80m, 12_000m, 960_000m), (detail.Finance!.InvoiceNumber, detail.Finance.InvoiceCurrency, detail.Finance.InvoiceAmount,
            detail.Finance.InvoiceRate, detail.Finance.InvoiceUzs));
        row = (await CardAsync(w, id)).Purchases!.Single();
        Assert.Equal(("Order", detail.Number, $"Заказано, ожидается {Today.AddDays(21):dd.MM.yyyy}"), (row.Kind, row.Number, row.Delivery));

        // Инвойс правит только снабжение; кладовщику — нет.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Orders(w.KeeperUser, Keeper, (o, c) =>
            o.SetInvoiceAsync(c, order, new ProcurementInvoiceInput("INV-X", Today, "UZS", 1, null), default)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Orders(w.SupplyUser, Supply, (o, c) =>
            o.SetInvoiceAsync(c, order, new ProcurementInvoiceInput("INV-2026-117", FieldClock.Today.AddDays(1), "EUR", 80, 12_000), default)));

        // Оплата поставщику — в валюте и по курсу инвойса, получатель — поставщик, документ — инвойс; повтор формы с тем же ключом — тот же платёж.
        var key = Guid.NewGuid();
        var pay = new ProcurementOrderMoneyInput("Payment", null, 80, null, PaidOn: Today, ClientKey: key);
        var paid = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order, pay, default));
        Assert.Equal(paid, await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order, pay, default)));
        var payment = await DbAsync(db => db.FinancePlannedPayments.AsNoTracking().SingleAsync(p => p.Id == paid));
        Assert.Equal((FinancePaymentCategory.Supplier, FinanceFlow.Out, "EUR", 12_000m, "INV-2026-117", (DateOnly?)Today, false),
            (payment.Category, payment.Flow, payment.Currency, payment.Rate, payment.DocumentNumber, payment.PaidOn, payment.InCost));
        Assert.StartsWith("Riemen GmbH", payment.Counterparty);

        // Затраты: пошлина 96 000 сум (налоги, в себестоимость); фрахт 10 € — в себестоимость только с курсом; НДС на импорт — не в
        // себестоимость (по умолчанию), к оплате позже. Финансист вносит затраты, кладовщик — нет.
        await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("Duty", null, 96_000, "UZS", PaidOn: Today), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => As(w.FinanceUser, Finance, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c,
            order, new ProcurementOrderMoneyInput("Freight", Today, 10, "EUR"), default)));
        await As(w.FinanceUser, Finance, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("Freight", Today, 10, "EUR", 12_000, Today), default));
        var vat = await As(w.FinanceUser, Finance, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("ImportVat", Today.AddDays(5), 115_200, "UZS"), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(w.KeeperUser, Keeper, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c,
            order, new ProcurementOrderMoneyInput("Storage", Today, 1_000, "UZS"), default)));
        await Assert.ThrowsAsync<FieldValidationException>(() => As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c,
            order, new ProcurementOrderMoneyInput("Bribe", Today, 1_000, "UZS"), default)));
        var rows = await DbAsync(db => db.FinancePlannedPayments.AsNoTracking().Where(p => p.PurchaseOrderId == order).ToListAsync());
        Assert.Equal(4, rows.Count);
        Assert.Equal((FinancePaymentCategory.Tax, true), rows.Where(r => r.CostKind == CrmShipmentCostKind.Duty).Select(r => (r.Category, r.InCost)).Single());
        Assert.Equal((FinancePaymentCategory.Logistics, true), rows.Where(r => r.CostKind == CrmShipmentCostKind.Freight).Select(r => (r.Category, r.InCost)).Single());
        Assert.Equal((FinancePaymentCategory.Tax, false, (DateOnly?)null), rows.Where(r => r.CostKind == CrmShipmentCostKind.ImportVat)
            .Select(r => (r.Category, r.InCost, r.PaidOn)).Single());

        // Доставка: растаможка не раньше отгрузки; ГТД — в документ пошлины по умолчанию.
        await Assert.ThrowsAsync<FieldValidationException>(() => Orders(w.SupplyUser, Supply, (o, c) =>
            o.SetDeliveryAsync(c, order, new ProcurementDeliveryInput(Today, Today.AddDays(-1), null), default)));
        await Orders(w.SupplyUser, Supply, (o, c) => o.SetDeliveryAsync(c, order, new ProcurementDeliveryInput(Today.AddDays(-1), Today, "26001/10122026/0012345"), default));
        detail = await OrderAsync(w, order);
        Assert.Equal((Today.AddDays(-1), Today, "26001/10122026/0012345"), (detail.Finance!.ShippedOn, detail.Finance.ClearedOn, detail.Finance.CustomsDeclaration));
        Assert.Equal([new ProcurementMoneyTotal("EUR", 80)], detail.Finance.PaidToSupplier);
        Assert.Equal((216_000m, true), (detail.Finance.CostsUzs, detail.Finance.CanMoney));
        Assert.Contains(detail.History, h => h.Text.Contains("Затрата «Пошлина»"));
        card = await CardAsync(w, id);
        row = card.Purchases!.Single();
        Assert.Equal(($"Растаможено {Today:dd.MM.yyyy}", 216_000m), (row.Delivery, row.CostsUzs));
        Assert.Equal([new ServiceMoney("EUR", 80)], row.Paid);
        Assert.Empty(row.Unpaid);
        Assert.Equal([("Пошлина", true, true), ("Фрахт", true, true), ("НДС на импорт", false, false)],
            row.Costs!.Select(x => (x.Label, x.InCost, x.PaidOn != null)));
        Assert.Contains(card.Events!, e => e.Text.Contains("Оплата поставщику: 80 EUR"));
        Assert.Contains(card.Events!, e => e.Text.Contains("Доставка: отгружено поставщиком"));

        // Приход на склад: себестоимость = цена заказа + затраты в себестоимости на единицу (216 000 ÷ 2 = 108 000) — 588 000 сум.
        await As(w.KeeperUser, Keeper, (sp, c) => sp.GetRequiredService<ProcurementReceiptService>().CreateAsync(c,
            new ProcurementReceiptInput(order, "CMR-55", null, [new(detail.Items[0].Id, 2)], Post: true), default));
        var cost = await DbAsync(db => db.ProcurementStockMovements.AsNoTracking()
            .Where(m => m.ItemId == belt && m.Document!.OrderId == order).Select(m => m.UnitCost).SingleAsync());
        Assert.Equal(588_000m, cost);
        card = await CardAsync(w, id);
        row = card.Purchases!.Single();
        Assert.Equal(("Принято на склад", 2m, 1), (row.Delivery, row.Lines.Single().Received, row.Receipts.Count));
        Assert.Equal("ReadyToIssue", card.Ticket.Status);
        Assert.True(await DbAsync(db => db.UserNotifications.AnyAsync(n => n.RecipientId == w.Engineer.Id && n.Title.Contains("Поступило на склад"))));

        // После прихода: затрату в себестоимости и оплаченное не удалить — ни в заказе, ни в календаре; неоплаченный НДС — можно.
        var duty = rows.Single(r => r.CostKind == CrmShipmentCostKind.Duty).Id;
        await Assert.ThrowsAsync<FieldConflictException>(() => Orders(w.SupplyUser, Supply, (o, c) => o.DeleteMoneyAsync(c, paid, default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.DeletePlannedAsync(w.Plan, duty, false, default)));
        await Orders(w.SupplyUser, Supply, (o, c) => o.PayMoneyAsync(c, duty, false, null, default));
        await Assert.ThrowsAsync<FieldConflictException>(() => Orders(w.SupplyUser, Supply, (o, c) => o.DeleteMoneyAsync(c, duty, default)));

        // В календаре сумму платежа по заказу не меняют; отметка оплаты оттуда — в истории заказа и заявки.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.UpdatePlannedAsync(w.Plan, vat,
            new PlannedInput(Today.AddDays(5), "Out", "Tax", 100_000, "UZS", null, null, null, null, null), default)));
        await Crm(c => c.PayPlannedAsync(w.Plan, vat, true, Today, default));
        Assert.Contains((await OrderAsync(w, order)).History, h => h.Text.Contains("платёжный календарь"));
        Assert.Contains((await CardAsync(w, id)).Events!, e => e.Text.Contains("НДС на импорт") && e.Text.Contains("оплачено"));
        await Crm(c => c.PayPlannedAsync(w.Plan, vat, false, null, default));
        await Orders(w.SupplyUser, Supply, (o, c) => o.DeleteMoneyAsync(c, vat, default));
        Assert.Equal(3, await DbAsync(db => db.FinancePlannedPayments.CountAsync(p => p.PurchaseOrderId == order)));
    }

    [PostgresFact]
    public async Task Costs_are_split_by_value_and_a_cancelled_or_draft_order_takes_no_money()
    {
        var w = await SeedAsync();
        var (_, request, requestItem, _) = await SuppliedAsync(w);
        var supplier = await SupplierAsync(w);
        var order = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateAsync(c,
            new ProcurementOrderInput(supplier, null, w.SupplyUser.Id, Today.AddDays(7), null, 0, 12, true, 0, null, [new ProcurementOrderLineInput(requestItem, 2, 400_000)]),
            default));

        // Черновик: инвойс записать можно, платить — после оформления; доставки у неотправленного заказа нет.
        await Orders(w.SupplyUser, Supply, (o, c) => o.SetInvoiceAsync(c, order, new ProcurementInvoiceInput("PF-9", Today, null, 800_000, null), default));
        await Assert.ThrowsAsync<FieldConflictException>(() => As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("Payment", Today, 800_000, null), default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Orders(w.SupplyUser, Supply, (o, c) =>
            o.SetDeliveryAsync(c, order, new ProcurementDeliveryInput(Today, null, null), default)));

        // Распределение затрат по стоимости строк: 2 × 300 и 1 × 600 при 120 сум затрат — по 30 и 60 на единицу.
        Assert.Equal((30m, 60m), Split([(2, 300), (1, 600)], 120));
        Assert.Equal((40m, 40m), Split([(2, 0), (1, 0)], 120));

        // Отменённому заказу платежи не вносят.
        await Orders(w.SupplyUser, Supply, (o, c) => o.SubmitAsync(c, order, default));
        await Orders(w.SupplyUser, Supply, (o, c) => o.CancelAsync(c, order, "Нашли дешевле", default));
        await Assert.ThrowsAsync<FieldConflictException>(() => As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().AddMoneyAsync(c, order,
            new ProcurementOrderMoneyInput("Payment", Today, 800_000, null), default)));
        var saved = await DbAsync(db => db.ProcurementPurchaseOrders.AsNoTracking().SingleAsync(o => o.Id == order));
        Assert.Equal(("PF-9", "UZS", 800_000m, (decimal?)null), (saved.InvoiceNumber, saved.InvoiceCurrency, saved.InvoiceAmount, saved.InvoiceRate));
        _ = request;
    }

    private static (decimal, decimal) Split(IReadOnlyList<(decimal Qty, decimal Price)> lines, decimal costs)
    {
        var ids = lines.Select(_ => Guid.NewGuid()).ToList();
        var extras = ProcurementOrderCosts.Allocate(ids.Zip(lines, (i, l) => (i, l.Qty, l.Price)).ToList(), costs);
        return (extras[ids[0]], extras[ids[1]]);
    }
}
