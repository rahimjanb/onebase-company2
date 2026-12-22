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

/// <summary>Статус сервисной заявки по фактам — без базы: до диагноза, гарантийные запчасти, платный путь до КП, закрытие.</summary>
public class ServiceFlowRulesTests
{
    private static ServiceFacts Facts(bool diagnosed = true, bool? warranty = true, params ServicePartFacts[] parts) =>
        new(CrmServiceStatus.InProgress, true, false, 1, 0, diagnosed, warranty, false, parts);

    private static ServicePartFacts Part(decimal qty, decimal issued = 0, decimal reserved = 0, decimal onOrder = 0, bool sent = true, bool priced = false,
        bool arrived = false) => new(qty, issued, reserved, onOrder, sent, priced, arrived);

    [Fact]
    public void Before_diagnosis_the_status_follows_the_engineer_and_the_visits()
    {
        var none = new ServiceFacts(CrmServiceStatus.New, false, false, 0, 0, false, null, false, []);
        Assert.Equal(CrmServiceStatus.New, ServiceFlow.Status(none));
        Assert.Equal(CrmServiceStatus.Assigned, ServiceFlow.Status(none with { HasEngineer = true }));
        Assert.Equal(CrmServiceStatus.Planned, ServiceFlow.Status(none with { HasEngineer = true, HasPlannedDate = true }));
        Assert.Equal(CrmServiceStatus.InProgress, ServiceFlow.Status(none with { DoneVisits = 1 }));
        Assert.Equal(CrmServiceStatus.AwaitingRevisit, ServiceFlow.Status(none with { DoneVisits = 1, PlannedVisits = 1 }));
        // «Ждём запчасти», поставленное вручную до полного цикла, сохраняется, пока у заявки нет запчастей со склада.
        Assert.Equal(CrmServiceStatus.WaitingParts, ServiceFlow.Status(none with { Current = CrmServiceStatus.WaitingParts, DoneVisits = 1 }));
        Assert.Equal(CrmServiceStatus.InProgress, ServiceFlow.Status(none with { Current = CrmServiceStatus.WaitingParts, DoneVisits = 1, Parts = [Part(1, sent: false)] }));
    }

    [Fact]
    public void Warranty_parts_move_from_diagnosis_through_supply_to_issue()
    {
        Assert.Equal(CrmServiceStatus.Diagnosed, ServiceFlow.Status(Facts()));
        Assert.Equal(CrmServiceStatus.Diagnosed, ServiceFlow.Status(Facts(parts: Part(2, sent: false))));
        Assert.Equal(CrmServiceStatus.ReadyToIssue, ServiceFlow.Status(Facts(parts: Part(2, reserved: 2))));
        Assert.Equal(CrmServiceStatus.AwaitingInvoice, ServiceFlow.Status(Facts(parts: Part(3, reserved: 1))));
        Assert.Equal(CrmServiceStatus.AwaitingInvoice, ServiceFlow.Status(Facts(parts: Part(3, reserved: 1, priced: true))));
        Assert.Equal(CrmServiceStatus.WaitingParts, ServiceFlow.Status(Facts(parts: Part(3, reserved: 1, onOrder: 2, priced: true))));
        Assert.Equal(CrmServiceStatus.ReadyToIssue, ServiceFlow.Status(Facts(parts: Part(3, reserved: 3, priced: true, arrived: true))));
        Assert.Equal(CrmServiceStatus.PartsIssued, ServiceFlow.Status(Facts(parts: Part(3, issued: 3))));
        Assert.Equal(CrmServiceStatus.AwaitingRevisit, ServiceFlow.Status(Facts(parts: Part(3, issued: 3)) with { PlannedVisits = 1 }));
        Assert.Equal(CrmServiceStatus.Repaired, ServiceFlow.Status(Facts(parts: Part(3, issued: 3)) with { Repaired = true }));
        Assert.Equal(CrmServiceStatus.Done, ServiceFlow.Status(Facts() with { Current = CrmServiceStatus.Done, Repaired = true }));
    }

    [Fact]
    public void A_paid_repair_waits_for_the_quote_and_the_payment_before_the_parts()
    {
        var paid = Facts(warranty: false, parts: Part(2, reserved: 2));
        Assert.Equal(CrmServiceStatus.Diagnosed, ServiceFlow.Status(paid));
        Assert.Equal(CrmServiceStatus.AwaitingInvoice, ServiceFlow.Status(Facts(warranty: false, parts: Part(2))));
        Assert.Equal(CrmServiceStatus.QuoteSent, ServiceFlow.Status(paid with { Quote = ServiceQuoteState.Sent }));
        Assert.Equal(CrmServiceStatus.AwaitingPayment, ServiceFlow.Status(paid with { Quote = ServiceQuoteState.Accepted, Required = 100 }));
        Assert.Equal(CrmServiceStatus.ReadyToIssue, ServiceFlow.Status(paid with { Quote = ServiceQuoteState.Accepted, Required = 100, Paid = 100 }));
        Assert.Equal(CrmServiceStatus.QuoteAccepted, ServiceFlow.Status(Facts(warranty: false) with { Quote = ServiceQuoteState.Accepted }));
    }

    [Fact]
    public void A_ticket_closes_only_when_parts_are_issued_and_no_visit_is_planned()
    {
        Assert.Empty(ServiceFlow.CompletionProblems(Facts(parts: Part(2, issued: 2))));
        Assert.Single(ServiceFlow.CompletionProblems(Facts(parts: Part(2, issued: 1))));
        Assert.Equal(2, ServiceFlow.CompletionProblems(Facts(parts: Part(2)) with { PlannedVisits = 1 }).Count);
        Assert.Equal("Ремонт завершён", ServiceFlow.Label(CrmServiceStatus.Repaired));
        Assert.Equal("AB123", CrmService.ArticleKeyOf(" ab-12.3 "));
    }
}

/// <summary>
/// Гарантийный сервис на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): запчасть со склада — резерв, гарантийная выдача
/// по себестоимости и закрытие; запчасти нет — заявка снабжения без согласования, заказ, приёмка, статус и уведомление инженеру; повтор
/// формы без двойной выдачи; возврат на склад; отмена заявки и строки снимает резерв; артикул без дублей карточек.
/// </summary>
public class CrmServiceWarrantyDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];
    private static readonly string[] Supply = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementManage];

    private sealed record World(string S, Guid Client, Guid Machine, Guid Category, User Head, User Engineer, User KeeperUser, User SupplyUser)
    {
        public ServiceContext HeadCtx => new(Head.Id, true, true);
        public ServiceContext Eng => new(Engineer.Id, false, true);
    }

    private async Task<World> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await DbSeeder.SeedProcurementAsync(db, CancellationToken.None);
        await ServiceSupplyRoute.OldAsync(db); // прежний путь запчастей сервиса (без процесса); путь через процесс — ServicePartsProcessDbTests
        var department = new Department { Code = $"svc-{s}", Name = $"Сервис {s}" };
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

        var head = Person("sw-head", "Руководитель сервиса", Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage);
        var engineer = Person("sw-eng", "Инженер", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var keeper = Person("sw-kpr", "Кладовщик", Keeper);
        var supply = Person("sw-sup", "Снабженец", Supply);
        db.Users.AddRange(head, engineer, keeper, supply);
        var client = new CrmClient { Name = $"Мясокомбинат {s}" };
        var machine = new CrmEquipment { Client = client, Model = $"Клипсатор {s}", SerialNumber = $"SN-{s}", WarrantyUntil = new DateOnly(2027, 6, 1) };
        db.CrmClients.Add(client);
        db.CrmEquipment.Add(machine);
        await db.SaveChangesAsync();
        var category = await db.ProcurementCategories.Where(c => c.Code == "components").Select(c => c.Id).SingleAsync();
        return new World(s, client.Id, machine.Id, category, head, engineer, keeper, supply);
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

    /// <summary>Запчасть на складе: карточка и приход qty по цене cost на склад по умолчанию.</summary>
    private Task<Guid> StockItemAsync(World w, string name, decimal qty, decimal cost) => As(w.KeeperUser, Keeper, async (sp, c) =>
    {
        var stock = sp.GetRequiredService<ProcurementStockService>();
        var id = await stock.CreateItemAsync(c, new ProcurementCatalogInput($"SP-{Guid.NewGuid():N}"[..12], $"{name} {w.S}", w.Category, "шт", null, null, 0), default);
        if (qty > 0)
        {
            await stock.ReceiptAsync(c, new ProcurementStockOperationInput([new(id, qty, cost)], "Начальный остаток", "ОСВ"), default);
        }

        return id;
    });

    private async Task<(decimal OnHand, decimal Reserved)> BalanceAsync(Guid item)
    {
        using var scope = fixture.Services.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().ProcurementStockBalances.AsNoTracking().Where(b => b.ItemId == item).ToListAsync();
        return (rows.Sum(b => b.OnHand), rows.Sum(b => b.Reserved));
    }

    private async Task<T> DbAsync<T>(Func<OneBaseDbContext, Task<T>> read)
    {
        using var scope = fixture.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private static ServiceTicketInput Ticket(World w, string title = "Не режет клипсатор") =>
        new(w.Client, w.Machine, null, "Warranty", "High", null, title, "Обрыв клипсы", "Технолог", Today.AddDays(-2), Today.AddDays(5), null, w.Engineer.Id, null, null,
            "+998 90 123 45 67", "Ташкент, Чиланзар");

    /// <summary>Гарантийная заявка после выезда и диагноза.</summary>
    private async Task<Guid> DiagnosedAsync(World w, string title = "Не режет клипсатор")
    {
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, Ticket(w, title), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 2, 0, 80_000, "Осмотр"), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ ножа", "Заменить нож", true), default));
        return id;
    }

    private Task<ServiceCard> CardAsync(World w, Guid id) => Crm(c => c.GetTicketAsync(w.HeadCtx, id, default));

    [PostgresFact]
    public async Task A_warranty_part_in_stock_is_reserved_issued_at_cost_and_the_ticket_closes()
    {
        var w = await SeedAsync();
        var knife = await StockItemAsync(w, "Нож клипсатора", 5, 700);

        // Обращение: инженер назначен — «назначен инженер»; выезд проведён — «в работе».
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, Ticket(w), default));
        Assert.Equal("Assigned", (await CardAsync(w, id)).Ticket.Status);
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 2, 0, 80_000, "Осмотр", VisitFee: 150_000), default));
        Assert.Equal("InProgress", (await CardAsync(w, id)).Ticket.Status);

        // Гарантия бесплатна для клиента: с ценой выезда диагноз «гарантия» не записать; без цены — «диагностика завершена».
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ ножа", null, true), default)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ ножа", null, null), default)));
        var visit = (await CardAsync(w, id)).Visits.Single();
        await Crm(c => c.UpdateVisitAsync(w.Eng, visit.Id, new ServiceVisitInput(visit.Date, null, 2, 0, 80_000, "Осмотр"), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ ножа", "Заменить нож", true), default));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today, null, 1, 0, 0, null, VisitFee: 50_000), default)));
        var card = await CardAsync(w, id);
        Assert.Equal(("Diagnosed", true, false, true), (card.Ticket.Status, card.Details!.Warranty, card.Ticket.Billable, card.Details.WarrantyHint));

        // Запчасть со склада: цена для клиента 0, себестоимость — цена прихода; пока не передана на склад — не выдать.
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 2, 99_000, null, knife), default));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 1, null, null, knife), default)));
        await Assert.ThrowsAsync<FieldConflictException>(() =>
            Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 2)]), default)));
        var line = (await CardAsync(w, id)).PartLines.Single();
        Assert.Equal((0m, 0m, 700m, "Stock", "new"), (line.Price, line.Amount, line.UnitCost, line.CostSource, line.Stage));

        // Передать на склад и в снабжение: всё есть — резерв, заявка снабжения «Запчасти для сервиса» сразу утверждена; повтор формы — ничего.
        var key = Guid.NewGuid();
        var request = await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(key), default));
        Assert.Null(await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(key), default)));
        Assert.Equal((5m, 2m), await BalanceAsync(knife));
        var r = await DbAsync(db => db.ProcurementRequests.AsNoTracking().Include(x => x.Items).SingleAsync(x => x.Id == request));
        Assert.Equal((ProcurementRequestKind.Service, ProcurementRequestStatus.Approved, (Guid?)id, 2m, 0m),
            (r.Kind, r.Status, r.ServiceTicketId, r.Items.Single().FromStock, r.Items.Single().ToPurchase));
        card = await CardAsync(w, id);
        Assert.Equal(("ReadyToIssue", "reserved", 2m), (card.Ticket.Status, card.PartLines.Single().Stage, card.PartLines.Single().Reserved));

        // Гарантийная выдача: больше нужного — нельзя; выдача списывает со склада и резерва; повтор с тем же ключом — тот же документ.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 3)]), default)));
        var issueKey = Guid.NewGuid();
        var doc = await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 2)], null, "Замена ножа", issueKey), default));
        Assert.Equal(doc, await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 2)], null, "Замена ножа", issueKey), default)));
        Assert.Equal((3m, 0m), await BalanceAsync(knife));
        var issued = await DbAsync(db => db.ProcurementStockDocuments.AsNoTracking().SingleAsync(d => d.Id == doc));
        var issuedMoves = await DbAsync(db => db.ProcurementStockMovements.AsNoTracking().Where(m => m.DocumentId == doc).ToListAsync());
        Assert.Equal((ProcurementStockDocumentKind.WarrantyIssue, (Guid?)id, -2m, 700m, ProcurementMovementKind.WarrantyIssue),
            (issued.Kind, issued.ServiceTicketId, issuedMoves.Sum(m => m.Quantity), issuedMoves.Single().UnitCost!.Value, issuedMoves.Single().Kind));
        Assert.StartsWith("WR-", issued.Number);
        Assert.Equal($"Инженер {w.S}", issued.Receiver);
        Assert.Equal(ProcurementRequestStatus.Fulfilled, await DbAsync(db => db.ProcurementRequests.Where(x => x.Id == request).Select(x => x.Status).SingleAsync()));

        // Решение по гарантии после выдачи не меняется.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ ножа", null, false), default)));

        card = await CardAsync(w, id);
        Assert.Equal(("PartsIssued", "issued", 1400m, 80_000m), (card.Ticket.Status, card.PartLines.Single().Stage, card.Costs!.WarrantyParts, card.Costs.Expenses));
        Assert.Equal([issued.Number], card.Documents!.Select(d => d.Number));
        Assert.Equal([r.Number], card.Supply!.Select(x => x.Number));
        Assert.Empty(card.CloseProblems!);
        Assert.Equal(("+998 90 123 45 67", "Ташкент, Чиланзар", "Износ ножа"), (card.Details!.ContactPhone, card.Details.Address, card.Details.Diagnosis));

        // Ремонт завершён, затем выполнена: оборудование получает «последний сервис», история — все шаги.
        await Crm(c => c.MarkRepairedAsync(w.Eng, id, new ServiceResultInput("Заменён нож, отрегулирован прижим"), default));
        Assert.Equal("Repaired", (await CardAsync(w, id)).Ticket.Status);
        await Crm(c => c.CompleteTicketAsync(w.Eng, id, new ServiceCloseInput(null), default));
        card = await CardAsync(w, id);
        Assert.Equal(("Done", Today, "Заменён нож, отрегулирован прижим"), (card.Ticket.Status, card.Ticket.ClosedOn!.Value, card.Resolution));
        Assert.Equal(Today, await DbAsync(db => db.CrmEquipment.Where(e => e.Id == w.Machine).Select(e => e.LastServiceOn).SingleAsync()));
        var kinds = card.Events!.Select(e => e.Kind).ToHashSet();
        foreach (var kind in new[] { "Created", "Visit", "Diagnosis", "Parts", "Supply", "Issued", "Repaired", "Closed", "Status" })
        {
            Assert.Contains(kind, kinds);
        }

        // Заявку со складом и снабжением не удалить — только отменить (выполненную — вернуть в работу).
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.DeleteTicketAsync(w.HeadCtx, id, default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CancelTicketAsync(w.Eng, id, new ServiceCancelInput("Ошибка"), default)));
    }

    [PostgresFact]
    public async Task A_missing_warranty_part_goes_through_supply_order_and_receipt_back_to_the_ticket()
    {
        var w = await SeedAsync();
        var belt = await StockItemAsync(w, "Ремень привода", 1, 500);
        var id = await DiagnosedAsync(w);
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 3, null, null, belt), default));

        // 1 есть — в резерв, 2 к закупке без согласования: «ожидает инвойс».
        var request = (await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(), default)))!.Value;
        Assert.Equal((1m, 1m), await BalanceAsync(belt));
        var card = await CardAsync(w, id);
        Assert.Equal(("AwaitingInvoice", "purchase"), (card.Ticket.Status, card.PartLines.Single().Stage));
        var requestItem = await DbAsync(db => db.ProcurementRequestItems.AsNoTracking().SingleAsync(i => i.RequestId == request));
        Assert.Equal((1m, 2m), (requestItem.FromStock, requestItem.ToPurchase));

        // Снабжение заказывает недостающее в пределах ориентира цены (себестоимость 500; дороже — к директору, как у любой закупки): заказ
        // оформлен — «ожидает поступления запчастей».
        var supplier = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementSupplierService>().CreateAsync(c,
            new ProcurementSupplierInput($"ООО Запчасть {w.S}", null, null, null, null, null, null, null, null, null, 3, null, [w.Category]), default));
        var order = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().CreateAsync(c,
            new ProcurementOrderInput(supplier, null, w.SupplyUser.Id, Today.AddDays(3), null, 0, 12, true, 0, null, [new ProcurementOrderLineInput(requestItem.Id, 2, 480)],
                Submit: true), default));
        await As(w.SupplyUser, Supply, async (sp, c) =>
        {
            await sp.GetRequiredService<ProcurementOrderService>().MarkOrderedAsync(c, order, null, default);
            return true;
        });
        card = await CardAsync(w, id);
        Assert.Equal(("WaitingParts", "ordered", 2m), (card.Ticket.Status, card.PartLines.Single().Stage, card.PartLines.Single().OnOrder));

        // Приёмка: поступившее резервируется под заявку — «готово к выдаче»; в истории — поступление.
        var o = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementOrderService>().GetAsync(c, order, default));
        await As(w.KeeperUser, Keeper, (sp, c) => sp.GetRequiredService<ProcurementReceiptService>().CreateAsync(c,
            new ProcurementReceiptInput(o.Id, "НАКЛ-7", null, [new(o.Items[0].Id, 2)], Post: true), default));
        Assert.Equal((3m, 3m), await BalanceAsync(belt));
        card = await CardAsync(w, id);
        Assert.Equal(("ReadyToIssue", "reserved"), (card.Ticket.Status, card.PartLines.Single().Stage));
        Assert.Contains(card.Events!, e => e.Kind == "Received");
        Assert.Contains(card.Events!, e => e.Kind == "Ordered");
        Assert.Contains(card.Events!, e => e.Kind == "Invoice");
        Assert.True(await DbAsync(db => db.UserNotifications.AnyAsync(n => n.RecipientId == w.Engineer.Id)));

        // Выдача всего: склад пуст, резерв снят.
        await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 3)]), default));
        Assert.Equal((0m, 0m), await BalanceAsync(belt));
        card = await CardAsync(w, id);
        Assert.Equal(("PartsIssued", 3m), (card.Ticket.Status, card.PartLines.Single().IssuedQty));
        Assert.True(card.Costs!.WarrantyParts > 0);
    }

    [PostgresFact]
    public async Task Issued_parts_come_back_to_stock_and_cancelling_releases_the_reserve()
    {
        var w = await SeedAsync();
        var seal = await StockItemAsync(w, "Уплотнение", 6, 300);

        // Выдано 2, одно не пригодилось — возврат от инженера с причиной, в свободный остаток; больше выданного не вернуть.
        var id = await DiagnosedAsync(w);
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 2, null, null, seal), default));
        await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(), default));
        await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 2)]), default));
        Assert.Equal((4m, 0m), await BalanceAsync(seal));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.ReturnPartsAsync(w.Eng, id, new ServiceReturnInput([new(part, 1)], "engineer", null), default)));
        var returned = await Crm(c => c.ReturnPartsAsync(w.Eng, id, new ServiceReturnInput([new(part, 1)], "engineer", "Не понадобилось"), default));
        Assert.Equal((5m, 0m), await BalanceAsync(seal));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.ReturnPartsAsync(w.Eng, id, new ServiceReturnInput([new(part, 2)], "client", "Брак"), default)));
        var doc = await DbAsync(db => db.ProcurementStockDocuments.AsNoTracking().SingleAsync(d => d.Id == returned));
        var back = await DbAsync(db => db.ProcurementStockMovements.AsNoTracking().SingleAsync(m => m.DocumentId == returned));
        Assert.Equal((ProcurementStockDocumentKind.ServiceReturn, 1m, 300m), (doc.Kind, back.Quantity, back.UnitCost!.Value));
        Assert.StartsWith("RT-", doc.Number);
        var card = await CardAsync(w, id);
        Assert.Equal((1m, 300m), (card.PartLines.Single().ReturnedQty, card.Costs!.WarrantyParts));

        // Отменить заявку с выданным и не возвращённым нельзя; после возврата — можно.
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CancelTicketAsync(w.Eng, id, new ServiceCancelInput("Клиент отказался"), default)));
        await Crm(c => c.ReturnPartsAsync(w.Eng, id, new ServiceReturnInput([new(part, 1)], "client", "Клиент отказался"), default));
        await Crm(c => c.CancelTicketAsync(w.Eng, id, new ServiceCancelInput("Клиент отказался"), default));
        Assert.Equal((6m, 0m), await BalanceAsync(seal));
        Assert.Equal("Cancelled", (await CardAsync(w, id)).Ticket.Status);

        // Отмена заявки с резервом: резерв возвращается в доступное, позиция снабжения отменена, строки отменены.
        var second = await DiagnosedAsync(w, "Течёт уплотнение");
        await Crm(c => c.AddPartAsync(w.Eng, second, new ServicePartInput(null, null, 3, null, null, seal), default));
        var request = (await Crm(c => c.SupplyPartsAsync(w.Eng, second, new ServiceSupplyInput(), default)))!.Value;
        Assert.Equal((6m, 3m), await BalanceAsync(seal));
        await Assert.ThrowsAsync<FieldValidationException>(() => Crm(c => c.CancelTicketAsync(w.Eng, second, new ServiceCancelInput(null), default)));
        await Crm(c => c.CancelTicketAsync(w.Eng, second, new ServiceCancelInput("Ремонт не нужен"), default));
        Assert.Equal((6m, 0m), await BalanceAsync(seal));
        Assert.Equal(ProcurementRequestStatus.Cancelled, await DbAsync(db => db.ProcurementRequests.Where(x => x.Id == request).Select(x => x.Status).SingleAsync()));
        card = await CardAsync(w, second);
        Assert.Equal(("Cancelled", true, "cancelled"), (card.Ticket.Status, card.PartLines.Single().Cancelled, card.PartLines.Single().Stage));
        Assert.Equal(0m, card.Ticket.Parts);

        // Отмена одной строки: резерв снят, статус — по оставшимся строкам.
        var third = await DiagnosedAsync(w, "Замена уплотнения");
        var keep = await Crm(c => c.AddPartAsync(w.Eng, third, new ServicePartInput(null, null, 1, null, null, seal), default));
        await Crm(c => c.SupplyPartsAsync(w.Eng, third, new ServiceSupplyInput(), default));
        var extra = await Crm(c => c.AddPartAsync(w.Eng, third, new ServicePartInput(null, null, 2, null, null, seal), default));
        await Crm(c => c.SupplyPartsAsync(w.Eng, third, new ServiceSupplyInput(), default));
        Assert.Equal((6m, 3m), await BalanceAsync(seal));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.DeletePartAsync(w.Eng, extra, default)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.UpdatePartAsync(w.Eng, extra, new ServicePartInput(null, null, 5, null, null, seal), default)));
        await Crm(c => c.CancelPartAsync(w.Eng, extra, new ServicePartCancelInput("Хватит одного"), default));
        Assert.Equal((6m, 1m), await BalanceAsync(seal));
        card = await CardAsync(w, third);
        Assert.Equal("ReadyToIssue", card.Ticket.Status);

        // Выполнить нельзя, пока запчасть не выдана и есть запланированный выезд.
        await Crm(c => c.AddVisitAsync(w.Eng, third, new ServiceVisitInput(Today.AddDays(2), null, null, null, null, null, "Planned"), default));
        Assert.Equal("ReadyToIssue", (await CardAsync(w, third)).Ticket.Status); // запчасть ещё не выдана — выезд потом
        var conflict = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.CompleteTicketAsync(w.Eng, third, new ServiceCloseInput("Готово"), default)));
        Assert.Contains("не выданы запчасти", conflict.Message);
        Assert.Contains("запланированный выезд", conflict.Message);
        Assert.Equal(2, (await CardAsync(w, third)).CloseProblems!.Count);
        await Crm(c => c.IssuePartsAsync(w.Eng, third, new ServiceIssueInput([new(keep, 1)]), default));
        Assert.Equal("AwaitingRevisit", (await CardAsync(w, third)).Ticket.Status);
    }

    [PostgresFact]
    public async Task A_part_by_article_reuses_the_stock_card_and_paid_tickets_do_not_issue_as_warranty()
    {
        var w = await SeedAsync();
        var id = await DiagnosedAsync(w);

        // Новая запчасть по артикулу заводит карточку склада; тот же артикул в другом написании — та же карточка.
        var article = $"BLT-{w.S}.1";
        var first = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, $"Ремень {w.S}", 1, null, null, null, article), default));
        var second = await DiagnosedAsync(w, "Ещё ремень");
        await Crm(c => c.AddPartAsync(w.Eng, second, new ServicePartInput(null, "Другое название", 2, null, null, null, $" blt {w.S} 1 ".ToLowerInvariant()), default));
        var items = await DbAsync(db => db.CrmServiceParts.AsNoTracking().Where(p => p.TicketId == id || p.TicketId == second).Select(p => p.ItemId).Distinct().ToListAsync());
        Assert.Single(items);
        var item = await DbAsync(db => db.ProcurementItems.AsNoTracking().SingleAsync(i => i.Id == items[0]));
        Assert.Equal((article, $"Ремень {w.S}", "шт"), (item.Sku, item.Name, item.UnitCode));
        Assert.Equal((0m, 0m), await BalanceAsync(item.Id));

        // Поиск запчастей видит карточку; нет на складе — вся к закупке.
        var options = await Crm(c => c.ServicePartOptionsAsync(w.S, id, 20, default));
        Assert.Contains(options, o => o.ItemId == item.Id && o.Available == 0);
        await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(), default));
        Assert.Equal("AwaitingInvoice", (await CardAsync(w, id)).Ticket.Status);
        Assert.Equal(first, (await CardAsync(w, id)).PartLines.Single().Id);

        // Платный ремонт: гарантийной выдачей не выдаётся.
        var paid = await Crm(c => c.CreateTicketAsync(w.Eng, Ticket(w, "Платный ремонт") with { Kind = "Repair" }, default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, paid, new ServiceDiagnosisInput("Сломан вал", null, false), default));
        var shaft = await StockItemAsync(w, "Вал", 2, 1000);
        var paidPart = await Crm(c => c.AddPartAsync(w.Eng, paid, new ServicePartInput(null, null, 1, 250_000, null, shaft), default));
        await Crm(c => c.SupplyPartsAsync(w.Eng, paid, new ServiceSupplyInput(), default));
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.IssuePartsAsync(w.Eng, paid, new ServiceIssueInput([new(paidPart, 1)]), default)));
        var card = await CardAsync(w, paid);
        Assert.Equal(("Diagnosed", 250_000m, true), (card.Ticket.Status, card.PartLines.Single().Amount, card.Ticket.Billable));

        // Статус не выбирается вручную: выбрать можно только текущий; «выполнена» — через проверки.
        var wrong = await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.SetTicketStatusAsync(w.Eng, paid, new ServiceStatusInput("PartsIssued", null, null), default)));
        Assert.Contains("Диагностика завершена", wrong.Message);
        await Assert.ThrowsAsync<FieldConflictException>(() => Crm(c => c.SetTicketStatusAsync(w.Eng, paid, new ServiceStatusInput("Done", "Готово", null), default)));
    }

    [PostgresFact]
    public async Task Two_simultaneous_issues_of_the_same_reserve_write_off_once()
    {
        var w = await SeedAsync();
        var filter = await StockItemAsync(w, "Фильтр", 4, 250);
        var id = await DiagnosedAsync(w);
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 2, null, null, filter), default));
        await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(), default));

        // Две выдачи одновременно (разные формы, без общего ключа): проходит одна, вторая — конфликт; склад списан один раз.
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
            await Record.ExceptionAsync(() => Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 2)]), default))))));
        Assert.Single(results, e => e is null);
        Assert.Single(results, e => e is FieldConflictException);
        Assert.Equal((2m, 0m), await BalanceAsync(filter));
        Assert.Equal(2m, (await CardAsync(w, id)).PartLines.Single().IssuedQty);
        Assert.Equal(1, await DbAsync(db => db.ProcurementStockDocuments.CountAsync(d => d.ServiceTicketId == id && d.Kind == ProcurementStockDocumentKind.WarrantyIssue)));
    }

    [PostgresFact]
    public async Task A_ticket_without_stock_parts_keeps_the_manual_waiting_status()
    {
        var w = await SeedAsync();
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, Ticket(w), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today, null, 1, 0, 0, null), default));
        await Crm(c => c.SetTicketStatusAsync(w.Eng, id, new ServiceStatusInput("WaitingParts", null, null), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today, null, 1, 0, 0, "Ещё раз"), default));
        Assert.Equal("WaitingParts", (await CardAsync(w, id)).Ticket.Status);
        await Crm(c => c.SetTicketStatusAsync(w.Eng, id, new ServiceStatusInput("InProgress", null, null), default));
        Assert.Equal("InProgress", (await CardAsync(w, id)).Ticket.Status);

        // Закрытую заявку прежний выбор статуса возвращает в работу — статус по фактам.
        await Crm(c => c.SetTicketStatusAsync(w.Eng, id, new ServiceStatusInput("Done", "Отрегулирован", null), default));
        await Crm(c => c.SetTicketStatusAsync(w.Eng, id, new ServiceStatusInput("New", null, null), default));
        var card = await CardAsync(w, id);
        Assert.Equal(("InProgress", (DateOnly?)null), (card.Ticket.Status, card.Ticket.ClosedOn));
        Assert.Contains(card.Events!, e => e.Kind == "Reopened");
    }
}
