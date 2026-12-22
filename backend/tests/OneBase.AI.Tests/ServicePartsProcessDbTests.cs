using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Procurement;
using OneBase.Application.Procurement.Process;
using OneBase.Application.Security;
using OneBase.Application.Workflow;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Запчасти сервисной заявки по процессу типа (решение владельца 4, этап 6): тип для сервиса выбран в настройках — заявка снабжения
/// создаётся по типу «Запчасти» и идёт процессом (склад и резерв, КП поставщика, предоплата клиента — по КП и оплатам сервиса, выдача
/// кладовщиком); снятие запчасти в сервисе закрывает процесс. Без выбранного типа — прежний путь (CrmService*Tests).
/// </summary>
public class ServicePartsProcessDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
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
        var department = new Department { Code = $"spp-{s}", Name = $"Сервис {s}" };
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

        var head = Person("spp-head", "Руководитель сервиса", Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage);
        var engineer = Person("spp-eng", "Инженер", Permissions.ServiceUse, Permissions.ServiceEngineer);
        var keeper = Person("spp-kpr", "Кладовщик", Keeper);
        var supply = Person("spp-sup", "Снабженец", Supply);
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

    private async Task<T> DbAsync<T>(Func<OneBaseDbContext, Task<T>> read)
    {
        using var scope = fixture.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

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

    private async Task<(decimal OnHand, decimal Reserved)> BalanceAsync(Guid item) =>
        await DbAsync(async db =>
        {
            var rows = await db.ProcurementStockBalances.AsNoTracking().Where(b => b.ItemId == item).ToListAsync();
            return (rows.Sum(b => b.OnHand), rows.Sum(b => b.Reserved));
        });

    private Task<ProcurementProcessView> ViewAsync(World w, Guid id) =>
        As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementProcessService>().GetAsync(c, id, default));

    private static WorkflowStepView Active(ProcurementProcessView v) => Assert.Single(v.Process!.Steps, s => s.Status == WorkflowStepStatus.Active);

    private Task<ServiceCard> CardAsync(World w, Guid id) => Crm(c => c.GetTicketAsync(w.HeadCtx, id, default));

    private static ServiceTicketInput Warranty(World w) =>
        new(w.Client, w.Machine, null, "Warranty", "High", null, "Не режет клипсатор", "Обрыв клипсы", "Технолог", Today.AddDays(-2), Today.AddDays(5), null,
            w.Engineer.Id, null, null, "+998 90 123 45 67", "Ташкент, Чиланзар");

    [PostgresFact]
    public async Task Warranty_part_in_stock_is_reserved_by_the_process_and_issued_by_the_keeper()
    {
        var w = await SeedAsync();
        var parts = await DbAsync(db => db.ProcurementTypes.Where(t => t.Code == "parts").Select(t => t.Id).SingleAsync());
        Assert.Equal(parts, await DbAsync(db => db.ProcurementSettings.Select(x => x.ServiceTypeId).FirstAsync()));
        var knife = await StockItemAsync(w, "Нож клипсатора", 5, 700);
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, Warranty(w), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 2, 0, 80_000, "Осмотр"), default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ ножа", "Заменить нож", true), default));
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 2, null, null, knife), default));

        // Передать на склад и в снабжение: заявка по типу «Запчасти» с клиентом, оборудованием и гарантией; процесс проверил склад,
        // зарезервировал и ждёт выдачи кладовщиком (заявка не «утверждена сразу», как на прежнем пути).
        var request = (await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(Guid.NewGuid()), default)))!.Value;
        var r = await DbAsync(db => db.ProcurementRequests.AsNoTracking().Include(x => x.Items).SingleAsync(x => x.Id == request));
        Assert.Equal((ProcurementRequestKind.Service, (Guid?)parts, (Guid?)w.Client, (Guid?)w.Machine, true, (Guid?)id),
            (r.Kind, r.TypeId, r.ClientId, r.EquipmentId, r.Warranty, r.ServiceTicketId));
        Assert.NotNull(r.TermsSnapshot);
        Assert.Equal((5m, 2m), await BalanceAsync(knife));
        var view = await ViewAsync(w, request);
        Assert.Equal(WorkflowInstanceStatus.Running, view.Process!.Status);
        var issue = Active(view);
        Assert.Equal("issue", issue.NodeKey);
        Assert.Contains(view.Process.Steps, s => s.NodeKey == "stock" && s.Status == WorkflowStepStatus.Done);
        Assert.Equal("ReadyToIssue", (await CardAsync(w, id)).Ticket.Status);

        // Оплата клиента за гарантийные запчасти не нужна: в «Платежах» заявки — пояснение про КП сервиса, без строк клиента.
        var payments = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementPaymentService>().GetAsync(c, request, default));
        Assert.False(payments.PrepaymentRequired);
        Assert.NotNull(payments.ServiceNote);
        Assert.DoesNotContain(payments.Rows, x => x.Party == "client");

        // Инженер получает запчасть (выдача по гарантии списывает резерв), кладовщик подтверждает этап «Выдача» — процесс завершён.
        await Crm(c => c.IssuePartsAsync(w.Eng, id, new ServiceIssueInput([new(part, 2)], null, "Замена ножа", Guid.NewGuid()), default));
        Assert.Equal((3m, 0m), await BalanceAsync(knife));
        await As(w.KeeperUser, Keeper, async (sp, c) =>
        {
            await sp.GetRequiredService<ProcurementProcessService>().CompleteAsync(c, request, issue.Id, new WorkflowCompleteInput(null), default);
            return true;
        });
        view = await ViewAsync(w, request);
        Assert.Equal(WorkflowInstanceStatus.Completed, view.Process!.Status);
        Assert.Equal(ProcurementRequestStatus.Fulfilled, await DbAsync(db => db.ProcurementRequests.Where(x => x.Id == request).Select(x => x.Status).SingleAsync()));
        Assert.Equal("PartsIssued", (await CardAsync(w, id)).Ticket.Status);
    }

    [PostgresFact]
    public async Task Paid_part_waits_for_the_service_quote_payment_and_cancelling_the_part_cancels_the_process()
    {
        var w = await SeedAsync();
        var valve = await StockItemAsync(w, "Клапан", 0, 0);
        var id = await Crm(c => c.CreateTicketAsync(w.Eng, new ServiceTicketInput(w.Client, w.Machine, null, "Repair", "Normal", null, "Течёт гидравлика", null, null,
            Today.AddDays(-2), null, null, w.Engineer.Id, null, null), default));
        await Crm(c => c.AddVisitAsync(w.Eng, id, new ServiceVisitInput(Today.AddDays(-1), null, 3, 0, 120_000, "Осмотр", VisitFee: 150_000, DiagnosticsFee: 100_000),
            default));
        await Crm(c => c.SetDiagnosisAsync(w.Eng, id, new ServiceDiagnosisInput("Износ клапана", "Заменить клапан", false, 200_000), default));
        var part = await Crm(c => c.AddPartAsync(w.Eng, id, new ServicePartInput(null, null, 1, null, null, valve), default));

        // Нет на складе: процесс — «Запрос и КП поставщика» (снабжению).
        var request = (await Crm(c => c.SupplyPartsAsync(w.Eng, id, new ServiceSupplyInput(), default)))!.Value;
        var offer = Active(await ViewAsync(w, request));
        Assert.Equal("offer", offer.NodeKey);

        // КП приложено, этап выполнен: не гарантия и есть клиент — этап «Предоплата клиента» ждёт оплаты по КП сервиса.
        await DbAsync(async db =>
        {
            db.ProcurementDocuments.Add(new ProcurementDocument
            {
                OwnerType = ProcurementRules.RequestDoc, OwnerId = request, Kind = "offer", FileName = "kp.pdf", ContentType = "application/pdf", SizeBytes = 10,
                ObjectKey = $"test/{Guid.NewGuid():N}", UploadedById = w.SupplyUser.Id,
            });
            return await db.SaveChangesAsync();
        });
        await As(w.SupplyUser, Supply, async (sp, c) =>
        {
            await sp.GetRequiredService<ProcurementProcessService>().CompleteAsync(c, request, offer.Id, new WorkflowCompleteInput(null), default);
            return true;
        });
        var prepay = Active(await ViewAsync(w, request));
        Assert.Equal("client_prepay", prepay.NodeKey);
        await As(w.SupplyUser, Supply, async (sp, c) =>
        {
            await sp.GetRequiredService<ProcurementProcessService>().CheckAsync(c, request, default);
            return true;
        });
        Assert.Equal("client_prepay", Active(await ViewAsync(w, request)).NodeKey);
        var payments = await As(w.SupplyUser, Supply, (sp, c) => sp.GetRequiredService<ProcurementPaymentService>().GetAsync(c, request, default));
        Assert.Contains("КП", payments.ServiceNote);
        Assert.False(payments.CanEditSale);

        // Запчасть снята в сервисе: заявка снабжения отменена, процесс отменён, этап закрыт.
        await Crm(c => c.CancelPartAsync(w.Eng, part, new ServicePartCancelInput("Клиент отказался"), default));
        var view = await ViewAsync(w, request);
        Assert.Equal(WorkflowInstanceStatus.Cancelled, view.Process!.Status);
        Assert.DoesNotContain(view.Process.Steps, s => s.Status == WorkflowStepStatus.Active);
        Assert.Equal(ProcurementRequestStatus.Cancelled, await DbAsync(db => db.ProcurementRequests.Where(x => x.Id == request).Select(x => x.Status).SingleAsync()));
    }
}
