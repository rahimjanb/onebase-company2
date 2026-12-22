using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Procurement.Process;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Security;
using OneBase.Application.Workflow;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Платежи закупок на PostgreSQL (сценарии ТЗ 3–6 и 13): график по закреплённым условиям — строки платёжного календаря (поставщику — к
/// заказу, клиенту — к заявке), даты от событий со смещением, повтор без дублей; предоплата клиента ждёт оплаты, подтверждённой финансами;
/// гарантия — без предоплаты; клипсы — 50 % / 50 % после отгрузки, продажа со склада по отсрочке клиента; правка условий в настройках не
/// меняет заявки в пути; права на платежи и сводка финансов закупок.
/// </summary>
public partial class ProcurementPaymentDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly string[] Employee = [Permissions.ProcurementRequest];
    private static readonly string[] Supply = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementManage];
    private static readonly string[] Finance = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementFinance];
    private static readonly string[] Accountant = [Permissions.ProcurementRequest, Permissions.FinancePlan];
    private static readonly string[] Setup = [Permissions.ProcurementWorkflow, Permissions.ProcurementTerms, Permissions.ProcurementSettings];

    private sealed record Org(User Initiator, User Supply, User Director, User Finance, User Keeper, User Owner, Guid Category, Guid SupplierId, string S);

    private async Task<Org> SeedAsync()
    {
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await DbSeeder.SeedProcurementAsync(db, Ct);
        var dept = new Department { Code = $"pay-{s}", Name = $"Сервис {s}" };
        Role RoleWith(string name, string permission)
        {
            var role = new Role { Name = $"{name} {s}" };
            role.Permissions.Add(new RolePermission { Code = permission });
            return role;
        }

        User Person(string login, string name, Department? department, Role? role = null)
        {
            var u = new User { Login = $"{login}-{s}", FullName = $"{name} {s}", Department = department };
            if (role is not null)
            {
                u.Roles.Add(new UserRole { Role = role });
            }

            return u;
        }

        var supplier = new ProcurementSupplier { Name = $"Поставщик {s}", Inn = $"3{Random.Shared.Next(10_000_000, 99_999_999)}" };
        db.ProcurementSuppliers.Add(supplier);
        var org = new Org(Person("pay-ini", "Инженер", dept), Person("pay-sup", "Снабженец", null, RoleWith("Снабжение", Permissions.ProcurementManage)),
            Person("pay-dir", "Директор", null), Person("pay-fin", "Финансист", null), Person("pay-keep", "Кладовщик", null, RoleWith("Склад", Permissions.ProcurementWarehouse)),
            Person("pay-own", "Настройщик", null), Guid.Empty, supplier.Id, s);
        db.Users.AddRange(org.Initiator, org.Supply, org.Director, org.Finance, org.Keeper, org.Owner);
        await db.SaveChangesAsync();
        var settings = await db.ProcurementSettings.FirstOrDefaultAsync() ?? db.ProcurementSettings.Add(new ProcurementSettings()).Entity;
        (settings.DirectorApproverId, settings.FinanceApproverId) = (org.Director.Id, org.Finance.Id);
        await db.SaveChangesAsync();
        var category = await db.ProcurementCategories.Where(c => c.Code == "stationery").Select(c => c.Id).SingleAsync();
        return org with { Category = category };
    }

    // ---------- Помощники ----------

    private async Task<T> As<T>(User user, string[] permissions, Func<ProcurementProcessService, ProcurementContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        var ctx = await scope.ServiceProvider.GetRequiredService<ProcurementRequestService>().ContextAsync(user.Id, permissions.ToHashSet(), Ct);
        return await act(scope.ServiceProvider.GetRequiredService<ProcurementProcessService>(), ctx);
    }

    private Task As(User user, string[] permissions, Func<ProcurementProcessService, ProcurementContext, Task> act) => As(user, permissions, async (s, c) =>
    {
        await act(s, c);
        return true;
    });

    private async Task<T> Pay<T>(User user, string[] permissions, Func<ProcurementPaymentService, ProcurementContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        var ctx = await scope.ServiceProvider.GetRequiredService<ProcurementRequestService>().ContextAsync(user.Id, permissions.ToHashSet(), Ct);
        return await act(scope.ServiceProvider.GetRequiredService<ProcurementPaymentService>(), ctx);
    }

    private Task Pay(User user, string[] permissions, Func<ProcurementPaymentService, ProcurementContext, Task> act) => Pay(user, permissions, async (s, c) =>
    {
        await act(s, c);
        return true;
    });

    private async Task<T> Db<T>(Func<OneBaseDbContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private Task<Guid> TypeAsync(string code) => Db(db => db.ProcurementTypes.Where(t => t.Code == code).Select(t => t.Id).SingleAsync());

    private Task<Guid> ClientAsync(Org org, string name, int? termDays = null) => Db(async db =>
    {
        var c = new CrmClient { Name = $"{name} {org.S}", PaymentTermDays = termDays };
        db.CrmClients.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    });

    private static ProcurementRequestInput Input(Org org, Guid typeId, Guid? clientId = null, bool? warranty = null, decimal qty = 2, Guid? itemId = null,
        string name = "Нож отрезной") =>
        new("Закупка для клиента", null, ProcurementPriority.High, FieldClock.Today.AddDays(10), "Нужно клиенту", null,
            [new ProcurementItemInput(null, name, org.Category, "шт", qty, 150_000, ItemId: itemId)], true, null, null, null, typeId, clientId, warranty);

    private Task<ProcurementProcessView> ViewAsync(Org org, Guid id) => As(org.Supply, Supply, (s, c) => s.GetAsync(c, id, Ct));

    private static WorkflowStepView Active(ProcurementProcessView v) => Assert.Single(v.Process!.Steps, s => s.Status == WorkflowStepStatus.Active);

    private Task CompleteAsync(User user, string[] permissions, Guid id, Guid stepId) =>
        As(user, permissions, (s, c) => s.CompleteAsync(c, id, stepId, new WorkflowCompleteInput(null), Ct));

    private Task CheckAsync(Org org, Guid id) => As(org.Supply, Supply, (s, c) => s.CheckAsync(c, id, Ct));

    private async Task ApproveAsync(Org org, Guid id)
    {
        var step = Active(await ViewAsync(org, id));
        Assert.Equal("approve", step.NodeKey);
        await As(org.Director, Employee, (s, c) => s.DecideAsync(c, id, step.Id, new WorkflowDecisionInput(WorkflowDecisionKind.Approved, null), Ct));
    }

    private Task OfferAsync(Org org, Guid id) => Db(async db =>
    {
        db.ProcurementDocuments.Add(new ProcurementDocument
        {
            OwnerType = ProcurementRules.RequestDoc, OwnerId = id, Kind = "offer", FileName = "kp.pdf", ContentType = "application/pdf", SizeBytes = 10,
            ObjectKey = $"test/{Guid.NewGuid():N}", UploadedById = org.Supply.Id,
        });
        return await db.SaveChangesAsync();
    });

    /// <summary>Заказ поставщику по всем позициям заявки (как оформленный снабжением): дата заказа, итог, отгрузка.</summary>
    private Task<Guid> OrderAsync(Org org, Guid requestId, decimal total, DateOnly orderDate, DateOnly? shipped = null) => Db(async db =>
    {
        var items = await db.ProcurementRequestItems.Where(i => i.RequestId == requestId).ToListAsync();
        var order = new ProcurementPurchaseOrder
        {
            Number = $"PO-{Guid.NewGuid().ToString("N")[..8]}", SupplierId = org.SupplierId, ResponsibleId = org.Supply.Id, Status = ProcurementOrderStatus.Ordered,
            OrderDate = orderDate, OrderedAt = DateTimeOffset.UtcNow, Subtotal = total, Total = total, ShippedOn = shipped,
        };
        var line = 0;
        foreach (var i in items)
        {
            order.Items.Add(new ProcurementPurchaseOrderItem
            {
                RequestItemId = i.Id, LineNo = ++line, Name = i.Name, UnitCode = i.UnitCode, Quantity = i.Quantity, UnitPrice = Math.Round(total / items.Count / i.Quantity, 2),
            });
            i.OrderedQty = i.Quantity;
        }

        db.ProcurementPurchaseOrders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    });

    private Task<List<FinancePlannedPayment>> RowsAsync(Guid requestId) =>
        Db(db => db.FinancePlannedPayments.AsNoTracking().Where(p => p.ProcurementRequestId == requestId).OrderBy(p => p.Date).ThenBy(p => p.ScheduleKey).ToListAsync());

    // ---------- Сценарии ----------

    /// <summary>
    /// Сценарий 4: запчасти с предоплатой — клиент 100 % до согласования (строка на день этапа, от суммы продажи), оплату ставят только финансы;
    /// после согласования и заказа — 100 % предоплата поставщику от даты заказа; процесс идёт дальше по оплате, подтверждённой финансами.
    /// </summary>
    [PostgresFact]
    public async Task Parts_wait_for_client_and_supplier_prepayment_confirmed_by_finance()
    {
        var org = await SeedAsync();
        var client = await ClientAsync(org, "Колбасный цех");
        var partsType = await TypeAsync(ProcurementSetupDefaults.Parts);
        var id = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, partsType, client, false), Ct));
        var offer = Active(await ViewAsync(org, id));
        Assert.Equal("offer", offer.NodeKey);
        await OfferAsync(org, id);
        await CompleteAsync(org.Supply, Supply, id, offer.Id);

        var prepay = Active(await ViewAsync(org, id));
        Assert.Equal("client_prepay", prepay.NodeKey);
        var payments = await Pay(org.Supply, Supply, (s, c) => s.GetAsync(c, id, Ct));
        Assert.True(payments.PrepaymentRequired);
        Assert.Equal(100, payments.PrepaymentPercent);
        Assert.Empty(payments.Rows); // без суммы продажи строк нет
        Assert.True(await Db(db => db.ProcurementRequests.Where(r => r.Id == id).Select(r => r.SchedulePending).SingleAsync()));

        // Права: платежи видит не каждый; сумму продажи — автор, снабжение, финансы закупок.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Pay(org.Keeper, Employee, (s, c) => s.GetAsync(c, id, Ct)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Pay(org.Initiator, Employee, (s, c) => s.SetSaleAsync(c, id, new ProcurementSaleInput(-5, null), Ct)));
        await Pay(org.Initiator, Employee, (s, c) => s.SetSaleAsync(c, id, new ProcurementSaleInput(2_000_000, "UZS"), Ct));
        await CheckAsync(org, id);
        var rows = await RowsAsync(id);
        var row = Assert.Single(rows);
        Assert.Equal((FinanceFlow.In, FinancePaymentCategory.Customer, 2_000_000m, "UZS"), (row.Flow, row.Category, row.Amount, row.Currency));
        Assert.Equal(WorkflowCalendar.Today(prepay.EnteredAt), row.Date); // предоплата, которую ждёт этап, — на день этапа
        Assert.Null(row.PurchaseOrderId);
        Assert.Equal("client_prepay", Active(await ViewAsync(org, id)).NodeKey); // не оплачено — ждём
        await CheckAsync(org, id);
        Assert.Single(await RowsAsync(id)); // повтор не дублирует
        // Закупки ещё нет — себестоимость неизвестна: разницы и валовой прибыли нет (а не «вся продажа»).
        var early = Assert.Single((await Pay(org.Finance, Finance, (s, c) => s.FinanceAsync(c, new ProcurementFinanceFilter(null, null, null, client, null), Ct))).Rows);
        Assert.Equal((0m, (decimal?)2_000_000m, (decimal?)null, (decimal?)null), (early.Purchase, early.Sale, early.Difference, early.GrossProfit));

        // Оплату не ставят ни снабжение, ни финансы закупок — только «Финансы: план»; без неё процесс стоит.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Pay(org.Supply, Supply, (s, c) => s.MarkAsync(c, id, row.Id, new ProcurementPaymentMarkInput(true, null), Ct)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Pay(org.Finance, Finance, (s, c) => s.MarkAsync(c, id, row.Id, new ProcurementPaymentMarkInput(true, null), Ct)));
        await Pay(org.Finance, Accountant, (s, c) => s.MarkAsync(c, id, row.Id, new ProcurementPaymentMarkInput(true, null), Ct));
        Assert.Equal("approve", Active(await ViewAsync(org, id)).NodeKey); // отметка финансов сразу двигает этап оплаты — без ожидания обработчика
        await ApproveAsync(org, id);

        var order = Active(await ViewAsync(org, id));
        Assert.Equal("order", order.NodeKey);
        await CompleteAsync(org.Supply, Supply, id, order.Id);
        var supplierPay = Active(await ViewAsync(org, id));
        Assert.Equal(("supplier_prepay", WorkflowNodeKinds.Payment), (supplierPay.NodeKey, supplierPay.Kind));
        Assert.DoesNotContain(await RowsAsync(id), p => p.Flow == FinanceFlow.Out); // заказа ещё нет

        var orderDate = FieldClock.Today.AddDays(-1);
        var orderId = await OrderAsync(org, id, 1_200_000, orderDate);
        await CheckAsync(org, id);
        var supplierRow = Assert.Single(await RowsAsync(id), p => p.Flow == FinanceFlow.Out);
        Assert.Equal((orderId, 1_200_000m, orderDate, FinancePaymentCategory.Supplier), (supplierRow.PurchaseOrderId!.Value, supplierRow.Amount, supplierRow.Date,
            supplierRow.Category));
        Assert.Equal($"Поставщик {org.S}", supplierRow.Counterparty);
        Assert.Equal("supplier_prepay", Active(await ViewAsync(org, id)).NodeKey);

        // Сверка с выпиской (MatchedAmount) — тоже подтверждение оплаты.
        await Db(db => db.FinancePlannedPayments.Where(p => p.Id == supplierRow.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.MatchedAmount, p => p.Amount)));
        await CheckAsync(org, id);
        Assert.Equal("shipped", Active(await ViewAsync(org, id)).NodeKey);

        payments = await Pay(org.Supply, Supply, (s, c) => s.GetAsync(c, id, Ct));
        Assert.Equal(new string?[] { "mark", "bank" }, payments.Rows.Select(r => r.Confirmation).ToArray());
        Assert.All(payments.Rows, r => Assert.Equal("paid", r.Status));

        // Финансы закупок: предоплаты клиента и поставщику, закупка, продажа, разница.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Pay(org.Supply, Supply, (s, c) => s.FinanceAsync(c, new ProcurementFinanceFilter(null, null, null, client, null), Ct)));
        var finance = await Pay(org.Finance, Finance, (s, c) => s.FinanceAsync(c, new ProcurementFinanceFilter(null, null, null, client, null), Ct));
        var line = Assert.Single(finance.Rows);
        Assert.Equal((1_200_000m, 2_000_000m, 800_000m, 2_000_000m, 1_200_000m), (line.Purchase, line.Sale!.Value, line.Difference!.Value, line.ClientPrepaid,
            line.SupplierPrepaid));
        Assert.Equal(0, line.InOverdue + line.OutOverdue);
    }

    /// <summary>Сценарий 3: гарантийные запчасти — без предоплаты клиента: этапа оплаты клиента нет, график клиента не создаёт предоплату.</summary>
    [PostgresFact]
    public async Task Warranty_parts_have_no_client_prepayment()
    {
        var org = await SeedAsync();
        var client = await ClientAsync(org, "Мясокомбинат");
        var partsType = await TypeAsync(ProcurementSetupDefaults.Parts);
        var id = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, partsType, client, true), Ct));
        var offer = Active(await ViewAsync(org, id));
        await OfferAsync(org, id);
        await CompleteAsync(org.Supply, Supply, id, offer.Id);
        Assert.Equal("approve", Active(await ViewAsync(org, id)).NodeKey);

        var payments = await Pay(org.Supply, Supply, (s, c) => s.GetAsync(c, id, Ct));
        Assert.False(payments.PrepaymentRequired);
        await Pay(org.Supply, Supply, (s, c) => s.SetSaleAsync(c, id, new ProcurementSaleInput(500_000, null), Ct));
        var text = await Pay(org.Supply, Supply, (s, c) => s.ScheduleAsync(c, id, ProcurementPaymentSchedule.Client, Ct));
        Assert.Contains("гарантия — предоплата клиента не требуется", text);
        Assert.Empty(await RowsAsync(id));
    }

    /// <summary>
    /// Сценарии 5 и 6: клипсы. Со склада — без предоплаты, к выдаче; оплата клиента — после отгрузки клиенту + отсрочка клиента из CRM.
    /// При нехватке — согласование, заказ, отгрузка поставщиком → график поставщику 50 % через 20 и 50 % через 30 календарных дней.
    /// </summary>
    [PostgresFact]
    public async Task Clips_sale_from_stock_and_supplier_schedule_after_shipment()
    {
        var org = await SeedAsync();
        var typeId = await TypeAsync(ProcurementSetupDefaults.Clips);
        var client = await ClientAsync(org, "Колбасный завод", termDays: 15);
        var name = $"Клипса {org.S}";
        var (item, warehouse) = await Db(async db =>
        {
            using var scope = fixture.Services.CreateScope();
            var w = await scope.ServiceProvider.GetRequiredService<ProcurementStockLedger>().DefaultWarehouseIdAsync(Ct);
            var i = new ProcurementItem { Sku = $"CL-{org.S}", Name = name, CategoryId = org.Category, UnitCode = "шт" };
            db.ProcurementItems.Add(i);
            db.ProcurementStockBalances.Add(new ProcurementStockBalance { WarehouseId = w, ItemId = i.Id, OnHand = 10 });
            await db.SaveChangesAsync();
            return (i.Id, w);
        });

        // Со склада: резерв и выдача, этапов оплаты и согласования нет.
        var fromStock = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, client, qty: 4, itemId: item, name: name), Ct));
        var view = await ViewAsync(org, fromStock);
        Assert.Equal("issue", Active(view).NodeKey);
        Assert.DoesNotContain(view.Process!.Steps, s => s.Kind is WorkflowNodeKinds.Payment or WorkflowNodeKinds.Approval);
        var payments = await Pay(org.Supply, Supply, (s, c) => s.GetAsync(c, fromStock, Ct));
        Assert.False(payments.PrepaymentRequired);
        await Pay(org.Supply, Supply, (s, c) => s.SetSaleAsync(c, fromStock, new ProcurementSaleInput(400_000, null), Ct));
        var text = await Pay(org.Supply, Supply, (s, c) => s.ScheduleAsync(c, fromStock, ProcurementPaymentSchedule.Client, Ct));
        Assert.Contains("после события «отгрузка клиенту»", text);
        Assert.Empty(await RowsAsync(fromStock));

        // Выдали клиенту — фоновый обработчик досоздаёт оплату клиента: день выдачи + отсрочка 15 дней.
        var issuedOn = FieldClock.Today.AddDays(-3);
        await Db(async db =>
        {
            foreach (var i in await db.ProcurementRequestItems.Where(x => x.RequestId == fromStock).ToListAsync())
            {
                i.IssuedQty = i.Quantity;
            }

            db.ProcurementStockDocuments.Add(new ProcurementStockDocument
            {
                Number = $"IS-{org.S}", Kind = ProcurementStockDocumentKind.Issue, WarehouseId = warehouse, RequestId = fromStock,
                PostedAt = WorkflowCalendar.DayStart(issuedOn).AddHours(3), ActorId = org.Keeper.Id,
            });
            return await db.SaveChangesAsync();
        });
        using (var scope = fixture.Services.CreateScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<ProcurementPaymentSchedule>().TickAsync(Ct) >= 1);
        }

        var clientRow = Assert.Single(await RowsAsync(fromStock));
        Assert.Equal((issuedOn.AddDays(15), 400_000m, FinanceFlow.In), (clientRow.Date, clientRow.Amount, clientRow.Flow));
        Assert.False(await Db(db => db.ProcurementRequests.Where(r => r.Id == fromStock).Select(r => r.SchedulePending).SingleAsync()));

        // Не хватает: согласование, заказ, отгрузка — график 50/50 от даты отгрузки.
        var shortage = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, client, qty: 500, name: $"Клипса большая {org.S}"), Ct));
        await ApproveAsync(org, shortage);
        var order = Active(await ViewAsync(org, shortage));
        Assert.Equal("order", order.NodeKey);
        await CompleteAsync(org.Supply, Supply, shortage, order.Id);
        Assert.Equal("shipped", Active(await ViewAsync(org, shortage)).NodeKey);
        var shippedOn = FieldClock.Today.AddDays(-1);
        await OrderAsync(org, shortage, 1_000_001, FieldClock.Today.AddDays(-5), shippedOn);
        await CheckAsync(org, shortage);
        Assert.Equal("received", Active(await ViewAsync(org, shortage)).NodeKey); // оплата не ждёт — только график
        var rows = await RowsAsync(shortage);
        Assert.Equal(2, rows.Count);
        Assert.Equal([shippedOn.AddDays(20), shippedOn.AddDays(30)], rows.Select(r => r.Date).ToArray());
        Assert.Equal([500_000.50m, 500_000.50m], rows.Select(r => r.Amount).ToArray());
        Assert.Equal(1_000_001m, rows.Sum(r => r.Amount)); // остаток округления — в последней части
        Assert.All(rows, r => Assert.Equal((FinanceFlow.Out, FinancePaymentCategory.Supplier), (r.Flow, r.Category)));

        // Повтор вручную — без дублей.
        await Pay(org.Supply, Supply, (s, c) => s.ScheduleAsync(c, shortage, ProcurementPaymentSchedule.Supplier, Ct));
        Assert.Equal(2, (await RowsAsync(shortage)).Count);
    }

    /// <summary>Сценарий 13: правка условий оплаты в настройках — для новых заявок; заявка в пути идёт по закреплённым условиям.</summary>
    [PostgresFact]
    public async Task Changed_terms_apply_to_new_requests_only()
    {
        var org = await SeedAsync();
        var typeId = await TypeAsync(ProcurementSetupDefaults.Clips);
        var old = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, qty: 100, name: $"Клипса A {org.S}"), Ct));

        using (var scope = fixture.Services.CreateScope())
        {
            var setup = scope.ServiceProvider.GetRequiredService<ProcurementSetupService>();
            var ctx = ProcurementSetupService.Context(org.Owner.Id, Setup);
            var term = (await setup.TermsAsync(ctx, false, Ct)).Single(t => t.Name.StartsWith("Поставщику: 50 %"));
            await setup.UpdateTermAsync(ctx, term.Id, new ProcurementTermInput(term.Name, term.Party, term.Currency, "Business", false, null,
            [
                new ProcurementTermPartInput(30, null, nameof(ProcurementPaymentBase.SupplierShipment), 5),
                new ProcurementTermPartInput(70, null, nameof(ProcurementPaymentBase.SupplierShipment), 10),
            ], term.Version), Ct);
        }

        var fresh = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, qty: 100, name: $"Клипса B {org.S}"), Ct));
        var shippedOn = new DateOnly(2026, 12, 4); // пятница
        await Db(async db =>
        {
            db.WorkflowHolidays.RemoveRange(db.WorkflowHolidays.Where(h => h.Date == new DateOnly(2026, 12, 8)));
            db.WorkflowHolidays.Add(new WorkflowHoliday { Date = new DateOnly(2026, 12, 8), Name = "День Конституции" });
            return await db.SaveChangesAsync();
        });
        foreach (var id in new[] { old, fresh })
        {
            await ApproveAsync(org, id);
            await CompleteAsync(org.Supply, Supply, id, Active(await ViewAsync(org, id)).Id);
            await OrderAsync(org, id, 1_000_000, shippedOn.AddDays(-3), shippedOn);
            await CheckAsync(org, id);
        }

        var oldRows = await RowsAsync(old);
        Assert.Equal([shippedOn.AddDays(20), shippedOn.AddDays(30)], oldRows.Select(r => r.Date).ToArray());
        Assert.Equal([500_000m, 500_000m], oldRows.Select(r => r.Amount).ToArray());
        var freshRows = await RowsAsync(fresh);
        Assert.Equal([300_000m, 700_000m], freshRows.Select(r => r.Amount).ToArray());
        // Рабочие дни: от пятницы 04.12 — 5 рабочих (8.12 — праздник): 7, 9, 10, 11, 14; 10 рабочих — 21.12.
        Assert.Equal([new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 21)], freshRows.Select(r => r.Date).ToArray());
    }

    /// <summary>Индивидуальные условия сделки (оборудование): части задаются в заявке, пока по стороне нет строк графика.</summary>
    [PostgresFact]
    public async Task Individual_terms_are_set_in_the_request()
    {
        var org = await SeedAsync();
        var client = await ClientAsync(org, "Молокозавод");
        var equipmentType = await TypeAsync(ProcurementSetupDefaults.Equipment);
        var id = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, equipmentType, client, qty: 1, name: "Термоупаковочная машина"), Ct));
        var payments = await Pay(org.Supply, Supply, (s, c) => s.GetAsync(c, id, Ct));
        Assert.True(payments.CanEditTerms);
        Assert.True(payments.SupplierTerms!.Individual);
        Assert.Empty(payments.SupplierTerms.Parts);

        await Assert.ThrowsAsync<FieldForbiddenException>(() => Pay(org.Initiator, Employee, (s, c) => s.SetTermsAsync(c, id, "supplier",
            new ProcurementDealTermsInput([new ProcurementTermPartInput(30, null, "OrderDate", 0)]), Ct)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Pay(org.Supply, Supply, (s, c) => s.SetTermsAsync(c, id, "supplier",
            new ProcurementDealTermsInput([new ProcurementTermPartInput(130, null, "OrderDate", 0)]), Ct)));
        await Pay(org.Supply, Supply, (s, c) => s.SetTermsAsync(c, id, "supplier", new ProcurementDealTermsInput(
        [
            new ProcurementTermPartInput(30, null, nameof(ProcurementPaymentBase.OrderDate), 0),
            new ProcurementTermPartInput(70, null, nameof(ProcurementPaymentBase.Receipt), 10),
        ]), Ct));
        var terms = ProcurementTermsSnapshot.Parse(await Db(db => db.ProcurementRequests.Where(r => r.Id == id).Select(r => r.TermsSnapshot).SingleAsync()))!.Supplier!;
        Assert.Equal([30m, 70m], terms.Parts.Select(p => p.Percent!.Value).ToArray());

        // Строки созданы — части больше не меняются.
        var orderDate = FieldClock.Today.AddDays(-2);
        await OrderAsync(org, id, 10_000_000, orderDate);
        var text = await Pay(org.Supply, Supply, (s, c) => s.ScheduleAsync(c, id, ProcurementPaymentSchedule.Supplier, Ct));
        Assert.Contains("после события «приёмка»", text);
        var row = Assert.Single(await RowsAsync(id));
        Assert.Equal((3_000_000m, orderDate), (row.Amount, row.Date));
        await Assert.ThrowsAsync<FieldConflictException>(() => Pay(org.Supply, Supply, (s, c) => s.SetTermsAsync(c, id, "supplier",
            new ProcurementDealTermsInput([new ProcurementTermPartInput(100, null, "OrderDate", 0)]), Ct)));
    }
}
