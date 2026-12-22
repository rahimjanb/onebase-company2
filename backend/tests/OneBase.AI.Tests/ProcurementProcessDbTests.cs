using System.Text.Json;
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
using OneBase.Domain.Work;
using OneBase.Domain.Workflow;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Процессы закупок на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): заявка по типу идёт по опубликованной версии
/// процесса — уровни согласования, отказ, возврат на доработку, смена исполнителя и передача работы отключённого сотрудника, этап без
/// исполнителя, новая версия — только для новых заявок, старые идут по своей; процессы по умолчанию (оборудование, гарантийные запчасти,
/// резерв со склада); просрочка этапа — одно уведомление; прежний маршрут для заявки по типу закрыт, обычные заявки работают как раньше.
/// </summary>
public class ProcurementProcessDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly string[] Employee = [Permissions.ProcurementRequest];
    private static readonly string[] Supply = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementManage];
    private static readonly string[] Assigner = [Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementAssign];
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];
    private static readonly string[] Setup = [Permissions.ProcurementWorkflow, Permissions.ProcurementTerms, Permissions.ProcurementSettings];

    private sealed record Org(
        Department Dept, User Initiator, User Head, User Supply, User Director, User Finance, User Keeper, User Assigner, User Deputy, User Owner,
        Guid Category, string S);

    private async Task<Org> SeedAsync()
    {
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await DbSeeder.SeedProcurementAsync(db, Ct);

        var dept = new Department { Code = $"wf-{s}", Name = $"Сервис {s}" };
        Role RoleWith(string name, string permission)
        {
            var role = new Role { Name = $"{name} {s}" };
            role.Permissions.Add(new RolePermission { Code = permission });
            return role;
        }

        var supplyRole = RoleWith("Снабжение", Permissions.ProcurementManage);
        var keeperRole = RoleWith("Склад", Permissions.ProcurementWarehouse);
        var assignRole = RoleWith("Назначает", Permissions.ProcurementAssign);
        User Person(string login, string name, Department? department, Role? role = null)
        {
            var u = new User { Login = $"{login}-{s}", FullName = $"{name} {s}", Department = department };
            if (role is not null)
            {
                u.Roles.Add(new UserRole { Role = role });
            }

            return u;
        }

        var org = new Org(dept, Person("wf-ini", "Инженер Азизов", dept), Person("wf-head", "Руководитель Рахимов", dept),
            Person("wf-sup", "Снабженец Ташкентов", null, supplyRole), Person("wf-dir", "Директор Компании", null), Person("wf-fin", "Финансист Каримова", null),
            Person("wf-keep", "Кладовщик Юсупов", null, keeperRole), Person("wf-asg", "Начальник снабжения", null, assignRole), Person("wf-dep", "Заместитель Ли", dept),
            Person("wf-own", "Настройщик", null), Guid.Empty, s);
        db.Users.AddRange(org.Initiator, org.Head, org.Supply, org.Director, org.Finance, org.Keeper, org.Assigner, org.Deputy, org.Owner);
        db.WorkDepartmentHeads.Add(new WorkDepartmentHead { Department = dept, UserId = org.Head.Id });
        await db.SaveChangesAsync();
        // Слоты «директор» и «финансист» — из настроек закупок (тесты класса идут по очереди, у каждого — свои люди).
        var settings = await db.ProcurementSettings.FirstOrDefaultAsync() ?? db.ProcurementSettings.Add(new ProcurementSettings()).Entity;
        (settings.DirectorApproverId, settings.FinanceApproverId, settings.DirectorLimit) = (org.Director.Id, org.Finance.Id, ProcurementSettings.DefaultDirectorLimit);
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

    private async Task<T> Requests<T>(User user, string[] permissions, Func<ProcurementRequestService, ProcurementContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ProcurementRequestService>();
        return await act(service, await service.ContextAsync(user.Id, permissions.ToHashSet(), Ct));
    }

    private async Task<T> Configure<T>(Org org, Func<ProcurementSetupService, ProcurementSetupContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<ProcurementSetupService>(), ProcurementSetupService.Context(org.Owner.Id, Setup));
    }

    private async Task<T> Db<T>(Func<OneBaseDbContext, Task<T>> act)
    {
        using var scope = fixture.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private Task<ProcurementProcessView> ViewAsync(User user, string[] permissions, Guid id) => As(user, permissions, (s, c) => s.GetAsync(c, id, Ct));

    private Task DecideAsync(User user, string[] permissions, Guid id, Guid stepId, WorkflowDecisionKind decision, string? comment = null, uint? version = null) =>
        As(user, permissions, (s, c) => s.DecideAsync(c, id, stepId, new WorkflowDecisionInput(decision, comment, version), Ct));

    private Task CompleteAsync(User user, string[] permissions, Guid id, Guid stepId, string? comment = null) =>
        As(user, permissions, (s, c) => s.CompleteAsync(c, id, stepId, new WorkflowCompleteInput(comment), Ct));

    private static WorkflowStepView Active(WorkflowInstanceView p) => Assert.Single(p.Steps, s => s.Status == WorkflowStepStatus.Active);

    private static List<Guid> ActiveUsers(WorkflowStepView step) =>
        step.Assignees.Where(a => a.Status == WorkflowAssignmentStatus.Active).Select(a => a.UserId).ToList();

    private static ProcurementRequestInput Input(Org org, Guid? typeId, bool submit = true, decimal qty = 2, Guid? itemId = null, string name = "Нож отрезной",
        Guid? clientId = null, bool? warranty = null) =>
        new("Запчасти для упаковочной линии", null, ProcurementPriority.High, FieldClock.Today.AddDays(10), "Нужно для ремонта линии", null,
            [new ProcurementItemInput(null, name, org.Category, "шт", qty, 150_000, ItemId: itemId)], submit, null, null, null, typeId, clientId, warranty);

    private Task<Guid> CreateAsync(Org org, Guid typeId, bool submit = true) =>
        As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, submit), Ct));

    private static WorkflowNode N(string key, string kind, string name) => new() { Key = key, Kind = kind, Name = name };

    private static WorkflowNode Work(string key, string name, params WorkflowAssignee[] who) => N(key, WorkflowNodeKinds.Task, name) with { Assignees = [.. who] };

    private static WorkflowEdge E(string key, string from, string to, string kind = WorkflowEdgeKinds.Next) => new(key, from, to, kind);

    private static WorkflowAssignee UserOf(User user) => new(WorkflowAssigneeKinds.User, UserId: user.Id);

    private static WorkflowApprovalLevel Level(WorkflowAssignee who) => new([who]);

    /// <summary>Согласование: руководитель отдела → директор; согласовано — закупка (снабженец, можно передать), отказ — отмена, возврат — автору.</summary>
    private static WorkflowGraph ApprovalGraph(Org org) => new(
    [
        N("start", WorkflowNodeKinds.Start, "Заявка создана"),
        N("approve", WorkflowNodeKinds.Approval, "Согласование") with
        {
            DueDays = 2,
            Approval = new WorkflowApproval("levels",
                [Level(new WorkflowAssignee(WorkflowAssigneeKinds.DepartmentHead)), Level(new WorkflowAssignee(WorkflowAssigneeKinds.Slot, Slot: "director"))]),
        },
        Work("purchase", "Закупка", UserOf(org.Supply)) with { CanDelegate = true, DueDays = 3 },
        Work("rework", "Доработка заявки", new WorkflowAssignee(WorkflowAssigneeKinds.Initiator)),
        N("end", WorkflowNodeKinds.End, "Закупка завершена"),
        N("cancel", WorkflowNodeKinds.Cancel, "Отклонена"),
    ],
    [
        E("e1", "start", "approve"), E("e2", "approve", "purchase", WorkflowEdgeKinds.Approved), E("e3", "approve", "cancel", WorkflowEdgeKinds.Rejected),
        E("e4", "approve", "rework", WorkflowEdgeKinds.Returned), E("e5", "rework", "approve"), E("e6", "purchase", "end"),
    ]);

    /// <summary>Одно согласование указанным уровнем → (необязательно) закупка → завершение.</summary>
    private static WorkflowGraph SimpleGraph(WorkflowAssignee approver, User? buyer = null)
    {
        List<WorkflowNode> nodes =
        [
            N("start", WorkflowNodeKinds.Start, "Заявка создана"),
            N("approve", WorkflowNodeKinds.Approval, "Согласование") with { Approval = new WorkflowApproval("levels", [Level(approver)]) },
            N("end", WorkflowNodeKinds.End, "Закупка завершена"),
            N("cancel", WorkflowNodeKinds.Cancel, "Отклонена"),
        ];
        List<WorkflowEdge> edges = [E("e1", "start", "approve"), E("e3", "approve", "cancel", WorkflowEdgeKinds.Rejected)];
        if (buyer is null)
        {
            edges.Add(E("e2", "approve", "end", WorkflowEdgeKinds.Approved));
        }
        else
        {
            nodes.Add(Work("purchase", "Закупка", UserOf(buyer)));
            edges.AddRange([E("e2", "approve", "purchase", WorkflowEdgeKinds.Approved), E("e4", "purchase", "end")]);
        }

        return new WorkflowGraph(nodes, edges);
    }

    /// <summary>Новый тип закупки (настройки) с опубликованной схемой процесса.</summary>
    private async Task<Guid> TypeAsync(Org org, WorkflowGraph graph, string baseKind = "Regular")
    {
        var code = Guid.NewGuid().ToString("N")[..6];
        var id = await Configure(org, (s, c) => s.CreateTypeAsync(c,
            new ProcurementTypeInput($"wf-{code}", $"Тип {code}", "Тестовый процесс", baseKind, 900, null, null, null, null, false, null), Ct));
        await PublishAsync(org, id, graph, "Схема теста");
        return id;
    }

    private async Task<WorkflowPublishResult> PublishAsync(Org org, Guid typeId, WorkflowGraph graph, string comment)
    {
        var draft = await Configure(org, (s, c) => s.SaveDraftAsync(c, typeId, new WorkflowDraftInput(JsonSerializer.SerializeToElement(graph, WorkflowGraph.Json)), Ct));
        Assert.Empty(draft.Problems);
        var published = await Configure(org, (s, c) => s.PublishAsync(c, typeId, new WorkflowPublishInput(comment, draft.Version), Ct));
        Assert.True(published.Published, string.Join("; ", published.Problems.Select(p => p.Message)));
        return published;
    }

    private Task<List<UserNotification>> NotificationsAsync(User user, Guid requestId) => Db(db =>
        db.UserNotifications.AsNoTracking().Where(n => n.RecipientId == user.Id && n.Link == $"/requests/{requestId}").OrderBy(n => n.CreatedAt).ToListAsync());

    // ---------- Сценарии ----------

    /// <summary>Сценарии 7, 12, 15: новый тип закупки — уровни согласования по очереди, закупка, завершение; история; прежний маршрут закрыт.</summary>
    [PostgresFact]
    public async Task Typed_request_goes_through_approval_levels_and_keeps_history()
    {
        var org = await SeedAsync();
        var typeId = await TypeAsync(org, ApprovalGraph(org));

        // Черновик по типу: процесса ещё нет; прежняя отправка («на согласование» без процесса) закрыта.
        var id = await CreateAsync(org, typeId, submit: false);
        var draft = await ViewAsync(org.Initiator, Employee, id);
        Assert.Equal(ProcurementRequestStatus.Draft, draft.Status);
        Assert.True(draft.CanStart);
        Assert.Null(draft.Process);
        await Assert.ThrowsAsync<FieldConflictException>(() => Requests(org.Initiator, Employee, async (s, c) =>
        {
            await s.SubmitAsync(c, id, Ct);
            return true;
        }));

        // Отправить может только автор; повтор не запускает второй процесс.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(org.Supply, Supply, (s, c) => s.StartAsync(c, id, Ct)));
        await As(org.Initiator, Employee, (s, c) => s.StartAsync(c, id, Ct));
        await As(org.Initiator, Employee, (s, c) => s.StartAsync(c, id, Ct));
        Assert.Equal(1, await Db(db => db.WorkflowInstances.CountAsync(i => i.SubjectId == id)));

        var view = await ViewAsync(org.Initiator, Employee, id);
        Assert.Equal(ProcurementRequestStatus.HeadApproval, view.Status);
        Assert.False(view.CanStart);
        var p = view.Process!;
        Assert.Equal(WorkflowInstanceStatus.Running, p.Status);
        Assert.Equal(p.PublishedNumber, p.VersionNumber); // новый тип: версия 1 — стартовая схема, схема теста — следующая
        var step = Active(p);
        Assert.Equal("approve", step.NodeKey);
        Assert.Equal(2, step.Levels);
        Assert.Equal([org.Head.Id], ActiveUsers(step));
        Assert.NotNull(step.DueAt);
        Assert.Contains(p.Events, e => e.Kind == "process.started");
        Assert.NotEmpty(await NotificationsAsync(org.Head, id)); // руководителю — «нужно согласовать»

        // Директор не решает за первый уровень; устаревшая версия процесса — 409.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => DecideAsync(org.Director, Employee, id, step.Id, WorkflowDecisionKind.Approved));
        await Assert.ThrowsAsync<FieldConflictException>(() =>
            DecideAsync(org.Head, Employee, id, step.Id, WorkflowDecisionKind.Approved, version: p.Version + 7));
        var heads = await As(org.Head, Employee, (s, c) => s.MyStepsAsync(c, Ct));
        Assert.Contains(heads, m => m.SubjectId == id && m.StepId == step.Id);

        await DecideAsync(org.Head, Employee, id, step.Id, WorkflowDecisionKind.Approved, "Нужно");
        view = await ViewAsync(org.Initiator, Employee, id);
        Assert.Equal(ProcurementRequestStatus.DirectorApproval, view.Status);
        step = Active(view.Process!);
        Assert.Equal("approve", step.NodeKey);
        Assert.Equal([org.Director.Id], ActiveUsers(step));

        // Директор видит заявку как согласующий этапа (без права «видеть все заявки»).
        var asDirector = await ViewAsync(org.Director, Employee, id);
        Assert.True(asDirector.Process!.Can.Decide);
        await DecideAsync(org.Director, Employee, id, step.Id, WorkflowDecisionKind.Approved);

        view = await ViewAsync(org.Initiator, Employee, id);
        Assert.Equal(ProcurementRequestStatus.Approved, view.Status);
        step = Active(view.Process!);
        Assert.Equal("purchase", step.NodeKey);
        var buyer = Assert.Single(step.Assignees, a => a.Status == WorkflowAssignmentStatus.Active);
        Assert.Equal(org.Supply.Id, buyer.UserId);
        Assert.NotNull(buyer.TaskId); // задача в «Задачах» у снабженца

        // Чужой этап не выполнить; исполнитель выполняет — процесс завершён, заявка остаётся утверждённой (ничего не выдано).
        await Assert.ThrowsAsync<FieldForbiddenException>(() => CompleteAsync(org.Assigner, Assigner, id, step.Id));
        await CompleteAsync(org.Supply, Supply, id, step.Id, "Заказали");
        view = await ViewAsync(org.Initiator, Employee, id);
        Assert.Equal(WorkflowInstanceStatus.Completed, view.Process!.Status);
        Assert.Equal(ProcurementRequestStatus.Approved, view.Status);
        Assert.DoesNotContain(view.Process.Steps, s => s.Status == WorkflowStepStatus.Active);
        await Assert.ThrowsAsync<FieldConflictException>(() => CompleteAsync(org.Supply, Supply, id, step.Id));

        // История: решения обоих уровней, события процесса, записи в истории заявки, закрытая задача.
        Assert.Equal(2, view.Process.Decisions.Count(d => d.Decision == WorkflowDecisionKind.Approved));
        Assert.Contains(view.Process.Events, e => e.Kind == "process.completed" || e.Text.Contains("заверш", StringComparison.OrdinalIgnoreCase));
        var log = await Db(db => db.ProcurementAuditLogs.AsNoTracking().Where(l => l.DocId == id).Select(l => l.Action).ToListAsync());
        Assert.Contains("submitted", log);
        Assert.Contains("process", log);
        Assert.Equal(WorkTaskStatus.Done, await Db(db => db.WorkTasks.Where(t => t.Id == buyer.TaskId).Select(t => t.Status).SingleAsync()));
        Assert.NotEmpty(await NotificationsAsync(org.Initiator, id));

        // Обычная заявка (без типа) идёт прежним маршрутом, процесса у неё нет.
        var plain = await Requests(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, null), Ct));
        Assert.Equal(ProcurementRequestStatus.HeadApproval, (await Requests(org.Initiator, Employee, (s, c) => s.GetAsync(c, plain, Ct))).Status);
        Assert.Equal(0, await Db(db => db.WorkflowInstances.CountAsync(i => i.SubjectId == plain)));
    }

    /// <summary>Сценарии 8 и 9: отказ — с комментарием, заявка отклонена, процесс отменён; возврат — автору на доработку и снова на согласование.</summary>
    [PostgresFact]
    public async Task Rejection_cancels_and_return_goes_back_for_rework()
    {
        var org = await SeedAsync();
        var typeId = await TypeAsync(org, ApprovalGraph(org));

        var rejected = await CreateAsync(org, typeId);
        var step = Active((await ViewAsync(org.Initiator, Employee, rejected)).Process!);
        await Assert.ThrowsAsync<FieldValidationException>(() => DecideAsync(org.Head, Employee, rejected, step.Id, WorkflowDecisionKind.Rejected));
        await DecideAsync(org.Head, Employee, rejected, step.Id, WorkflowDecisionKind.Rejected, "Дорого — ищите другого поставщика");
        var view = await ViewAsync(org.Initiator, Employee, rejected);
        Assert.Equal(ProcurementRequestStatus.Rejected, view.Status);
        Assert.Equal(WorkflowInstanceStatus.Cancelled, view.Process!.Status);
        Assert.Equal(WorkflowStepStatus.Rejected, Assert.Single(view.Process.Steps, s => s.NodeKey == "approve").Status);
        var decision = Assert.Single(view.Process.Decisions);
        Assert.Equal(("Дорого — ищите другого поставщика", WorkflowDecisionKind.Rejected), (decision.Comment, decision.Decision));
        Assert.Contains(await NotificationsAsync(org.Initiator, rejected), n => n.Title.StartsWith("Отказано в согласовании", StringComparison.Ordinal));
        await Assert.ThrowsAsync<FieldConflictException>(() => DecideAsync(org.Director, Employee, rejected, step.Id, WorkflowDecisionKind.Approved));

        // Возврат: без комментария — 400; с комментарием — автору, затем снова с первого уровня.
        var returned = await CreateAsync(org, typeId);
        step = Active((await ViewAsync(org.Initiator, Employee, returned)).Process!);
        await DecideAsync(org.Head, Employee, returned, step.Id, WorkflowDecisionKind.Approved);
        await Assert.ThrowsAsync<FieldValidationException>(() => DecideAsync(org.Director, Employee, returned, step.Id, WorkflowDecisionKind.Returned, "  "));
        await DecideAsync(org.Director, Employee, returned, step.Id, WorkflowDecisionKind.Returned, "Уточните модель ножа");
        view = await ViewAsync(org.Initiator, Employee, returned);
        Assert.Equal(ProcurementRequestStatus.RevisionRequired, view.Status);
        var rework = Active(view.Process!);
        Assert.Equal("rework", rework.NodeKey);
        Assert.Equal([org.Initiator.Id], ActiveUsers(rework));
        Assert.Equal(WorkflowStepStatus.Returned, view.Process!.Steps.Single(s => s.Id == step.Id).Status);

        await CompleteAsync(org.Initiator, Employee, returned, rework.Id, "Указал модель");
        view = await ViewAsync(org.Initiator, Employee, returned);
        Assert.Equal(ProcurementRequestStatus.HeadApproval, view.Status);
        var again = Active(view.Process!);
        Assert.Equal("approve", again.NodeKey);
        Assert.NotEqual(step.Id, again.Id);
        Assert.Equal([org.Head.Id], ActiveUsers(again));
        await DecideAsync(org.Head, Employee, returned, again.Id, WorkflowDecisionKind.Approved);
        await DecideAsync(org.Director, Employee, returned, again.Id, WorkflowDecisionKind.Approved);
        view = await ViewAsync(org.Initiator, Employee, returned);
        Assert.Equal(ProcurementRequestStatus.Approved, view.Status);
        Assert.Equal("purchase", Active(view.Process!).NodeKey);
        Assert.Equal([WorkflowDecisionKind.Approved, WorkflowDecisionKind.Returned, WorkflowDecisionKind.Approved, WorkflowDecisionKind.Approved],
            view.Process!.Decisions.OrderBy(d => d.At).Select(d => d.Decision));
    }

    /// <summary>Сценарий 10: смена исполнителя, передача своего этапа, работа отключённого сотрудника и этап без исполнителя.</summary>
    [PostgresFact]
    public async Task Responsible_can_be_changed_and_problems_are_listed()
    {
        var org = await SeedAsync();
        var typeId = await TypeAsync(org, SimpleGraph(new WorkflowAssignee(WorkflowAssigneeKinds.DepartmentHead), org.Supply));
        var id = await CreateAsync(org, typeId);
        var step = Active((await ViewAsync(org.Initiator, Employee, id)).Process!);
        await DecideAsync(org.Head, Employee, id, step.Id, WorkflowDecisionKind.Approved);
        var view = await ViewAsync(org.Supply, Supply, id);
        step = Active(view.Process!);
        var first = Assert.Single(step.Assignees, a => a.Status == WorkflowAssignmentStatus.Active);
        Assert.Equal(org.Supply.Id, first.UserId);
        Assert.False(view.Process!.Can.Delegate); // передача своего этапа в этой схеме не разрешена

        // Сменить исполнителя: исполнитель сам (передача не разрешена) — 403; начальник снабжения — да.
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            As(org.Supply, Supply, (s, c) => s.ReassignAsync(c, id, first.Id, new WorkflowReassignInput(org.Deputy.Id), Ct)));
        await As(org.Assigner, Assigner, (s, c) => s.ReassignAsync(c, id, first.Id, new WorkflowReassignInput(org.Deputy.Id, "Снабженец в отпуске"), Ct));
        view = await ViewAsync(org.Assigner, Assigner, id);
        step = Active(view.Process!);
        Assert.Equal(WorkflowAssignmentStatus.Removed, step.Assignees.Single(a => a.Id == first.Id).Status);
        var deputy = Assert.Single(step.Assignees, a => a.Status == WorkflowAssignmentStatus.Active);
        Assert.Equal(org.Deputy.Id, deputy.UserId);
        Assert.Equal(org.Supply.FullName, deputy.ReassignedFromName);
        Assert.NotNull(deputy.TaskId);
        Assert.Equal(org.Deputy.Id, await Db(db => db.WorkTasks.Where(t => t.Id == deputy.TaskId).Select(t => t.AssigneeId).SingleAsync()));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => CompleteAsync(org.Supply, Supply, id, step.Id));
        Assert.Contains(view.Process!.Events, e => e.Text.Contains("Снабженец в отпуске"));

        // Заместитель отключён — его работа видна начальнику снабжения и передаётся одной командой.
        await Db(db => db.Users.Where(u => u.Id == org.Deputy.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(org.Supply, Supply, (s, c) => s.AssignmentProblemsAsync(c, Ct)));
        var problems = await As(org.Assigner, Assigner, (s, c) => s.AssignmentProblemsAsync(c, Ct));
        Assert.Contains(problems.Inactive, w => w.AssignmentId == deputy.Id && w.SubjectId == id);
        Assert.Equal(1, await As(org.Assigner, Assigner, (s, c) => s.ReassignUserAsync(c, new WorkflowReassignUserInput(org.Deputy.Id, org.Supply.Id), Ct)));
        problems = await As(org.Assigner, Assigner, (s, c) => s.AssignmentProblemsAsync(c, Ct));
        Assert.DoesNotContain(problems.Inactive, w => w.SubjectId == id);
        await CompleteAsync(org.Supply, Supply, id, step.Id, "Закупили");
        Assert.Equal(WorkflowInstanceStatus.Completed, (await ViewAsync(org.Initiator, Employee, id)).Process!.Status);

        // Этап без исполнителя (в роли никого): виден в «без исполнителя», назначение — тому, у кого право назначать.
        var empty = await Db(async db =>
        {
            var role = new Role { Name = $"Пустая роль {org.S}" };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            return role.Id;
        });
        var lonely = await TypeAsync(org, SimpleGraph(new WorkflowAssignee(WorkflowAssigneeKinds.Role, RoleId: empty)));
        var orphan = await CreateAsync(org, lonely);
        step = Active((await ViewAsync(org.Initiator, Employee, orphan)).Process!);
        Assert.Empty(ActiveUsers(step));
        problems = await As(org.Assigner, Assigner, (s, c) => s.AssignmentProblemsAsync(c, Ct));
        Assert.Contains(problems.Unassigned, u => u.StepId == step.Id);
        Assert.NotEmpty(await NotificationsAsync(org.Assigner, orphan));
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            As(org.Supply, Supply, (s, c) => s.AddAssigneeAsync(c, orphan, step.Id, new WorkflowAddAssigneeInput(org.Director.Id), Ct)));
        await As(org.Assigner, Assigner, (s, c) => s.AddAssigneeAsync(c, orphan, step.Id, new WorkflowAddAssigneeInput(org.Director.Id), Ct));
        problems = await As(org.Assigner, Assigner, (s, c) => s.AssignmentProblemsAsync(c, Ct));
        Assert.DoesNotContain(problems.Unassigned, u => u.StepId == step.Id);
        await DecideAsync(org.Director, Employee, orphan, step.Id, WorkflowDecisionKind.Approved);
        Assert.Equal(WorkflowInstanceStatus.Completed, (await ViewAsync(org.Initiator, Employee, orphan)).Process!.Status);
    }

    /// <summary>Сценарии 11, 14, 16: этапы меняются в настройках — новая версия для новых заявок, запущенные идут по своей версии.</summary>
    [PostgresFact]
    public async Task New_version_applies_to_new_requests_and_old_ones_keep_theirs()
    {
        var org = await SeedAsync();
        var typeId = await TypeAsync(org, SimpleGraph(new WorkflowAssignee(WorkflowAssigneeKinds.DepartmentHead)));
        var old = await CreateAsync(org, typeId);
        var started = (await ViewAsync(org.Initiator, Employee, old)).Process!;
        var oldStep = Active(started);
        var v1 = started.VersionNumber;

        // Добавили этап «Закупка» и поменяли согласующего на директора — следующая версия.
        var next = await PublishAsync(org, typeId, SimpleGraph(new WorkflowAssignee(WorkflowAssigneeKinds.Slot, Slot: "director"), org.Supply), "Добавили закупку");
        var v2 = next.Number!.Value;
        Assert.Equal(v1 + 1, v2);
        var fresh = await CreateAsync(org, typeId);
        var view = await ViewAsync(org.Initiator, Employee, fresh);
        Assert.Equal((v2, v2), (view.Process!.VersionNumber, view.Process.PublishedNumber!.Value));
        Assert.Equal(ProcurementRequestStatus.DirectorApproval, view.Status);
        var freshStep = Active(view.Process);
        Assert.Equal([org.Director.Id], ActiveUsers(freshStep));

        // Старая заявка: своя версия и её согласующий; согласована — завершена без нового этапа.
        view = await ViewAsync(org.Initiator, Employee, old);
        Assert.Equal((v1, v2), (view.Process!.VersionNumber, view.Process.PublishedNumber!.Value));
        Assert.Equal(ProcurementRequestStatus.HeadApproval, view.Status);
        Assert.Equal([org.Head.Id], ActiveUsers(Active(view.Process)));
        Assert.DoesNotContain(view.Process.Graph.GetProperty("nodes").EnumerateArray(), n => n.GetProperty("key").GetString() == "purchase");
        await DecideAsync(org.Head, Employee, old, oldStep.Id, WorkflowDecisionKind.Approved);
        view = await ViewAsync(org.Initiator, Employee, old);
        Assert.Equal(WorkflowInstanceStatus.Completed, view.Process!.Status);
        Assert.DoesNotContain(view.Process.Steps, s => s.NodeKey == "purchase");

        // Новая заявка идёт по версии 2 — после согласования этап «Закупка».
        await DecideAsync(org.Director, Employee, fresh, freshStep.Id, WorkflowDecisionKind.Approved);
        Assert.Equal("purchase", Active((await ViewAsync(org.Initiator, Employee, fresh)).Process!).NodeKey);

        // Черновик в конструкторе не действует ни на запущенные, ни на новые заявки: новые идут по опубликованной версии.
        var draft = await Configure(org, (s, c) => s.SaveDraftAsync(c, typeId,
            new WorkflowDraftInput(JsonSerializer.SerializeToElement(SimpleGraph(new WorkflowAssignee(WorkflowAssigneeKinds.Initiator)), WorkflowGraph.Json)), Ct));
        var third = await CreateAsync(org, typeId);
        view = await ViewAsync(org.Initiator, Employee, third);
        Assert.Equal((v2, v2), (view.Process!.VersionNumber, view.Process.PublishedNumber!.Value));
        var thirdStep = Active(view.Process);
        Assert.Equal([org.Director.Id], ActiveUsers(thirdStep));
        Assert.Equal("purchase", Active((await ViewAsync(org.Initiator, Employee, fresh)).Process!).NodeKey);
        await Configure(org, async (s, c) =>
        {
            await s.DiscardDraftAsync(c, typeId, draft.Version, Ct);
            return true;
        });

        // Откат на версию 1 публикует её схему новой версией; заявки, запущенные по версии 2, продолжают по ней, новые — по откату.
        var v1Id = (await Configure(org, (s, c) => s.WorkflowAsync(c, typeId, Ct))).Versions.Single(v => v.Number == v1).Id;
        var rolled = await Configure(org, (s, c) => s.RollbackAsync(c, typeId, v1Id, "Вернули прежний порядок", Ct));
        Assert.True(rolled.Published, string.Join("; ", rolled.Problems.Select(p => p.Message)));
        var v3 = rolled.Number!.Value;
        Assert.Equal(v2 + 1, v3);
        view = await ViewAsync(org.Initiator, Employee, fresh);
        Assert.Equal((v2, v3), (view.Process!.VersionNumber, view.Process.PublishedNumber!.Value));
        Assert.Equal("purchase", Active(view.Process).NodeKey);
        view = await ViewAsync(org.Initiator, Employee, third);
        Assert.Equal(v2, view.Process!.VersionNumber);
        Assert.Equal([org.Director.Id], ActiveUsers(Active(view.Process)));
        await DecideAsync(org.Director, Employee, third, thirdStep.Id, WorkflowDecisionKind.Approved);
        Assert.Equal("purchase", Active((await ViewAsync(org.Initiator, Employee, third)).Process!).NodeKey);

        var fourth = await CreateAsync(org, typeId);
        view = await ViewAsync(org.Initiator, Employee, fourth);
        Assert.Equal((v3, v3), (view.Process!.VersionNumber, view.Process.PublishedNumber!.Value));
        Assert.Equal(ProcurementRequestStatus.HeadApproval, view.Status);
        Assert.Equal([org.Head.Id], ActiveUsers(Active(view.Process)));

        // Сценарий 15: журнал настроек хранит публикации, удаление черновика и откат.
        var definition = (await Configure(org, (s, c) => s.WorkflowAsync(c, typeId, Ct))).Id;
        var journal = await Configure(org, (s, c) => s.JournalAsync(c, WorkflowDefinitionService.Entity, definition, 1, 50, Ct));
        Assert.True(journal.Items.Count(j => j.Action == "published") >= 2);
        Assert.Contains(journal.Items, j => j.Action == "draft_discarded");
        Assert.Contains(journal.Items, j => j.Action == "rolled_back" && j.Comment == "Вернули прежний порядок");
    }

    /// <summary>Сценарий 1: оборудование по процессу по умолчанию — условия сделки, согласование директора, график клиента, заказ, ожидание отгрузки.</summary>
    [PostgresFact]
    public async Task Equipment_goes_through_terms_approval_and_waits_for_shipment()
    {
        var org = await SeedAsync();
        var typeId = await Db(db => db.ProcurementTypes.Where(t => t.Code == ProcurementSetupDefaults.Equipment).Select(t => t.Id).SingleAsync());
        var client = await Db(async db =>
        {
            var c = new CrmClient { Name = $"Мясокомбинат {org.S}" };
            db.CrmClients.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        });
        var id = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c,
            Input(org, typeId, name: "Термоупаковочная машина", qty: 1, clientId: client), Ct));
        var view = await ViewAsync(org.Initiator, Employee, id);
        Assert.Equal(ProcurementRequestKind.Equipment, (await Requests(org.Initiator, Employee, (s, c) => s.GetAsync(c, id, Ct))).Kind);
        var terms = Active(view.Process!);
        Assert.Equal("terms", terms.NodeKey);
        Assert.Contains(org.Supply.Id, ActiveUsers(terms));
        var snapshot = await Db(db => db.ProcurementRequests.Where(r => r.Id == id).Select(r => r.TermsSnapshot).SingleAsync());
        Assert.False(string.IsNullOrWhiteSpace(snapshot)); // условия оплаты закреплены при отправке

        await CompleteAsync(org.Supply, Supply, id, terms.Id, "Условия согласованы с поставщиком");
        view = await ViewAsync(org.Initiator, Employee, id);
        var approve = Active(view.Process!);
        Assert.Equal("approve", approve.NodeKey);
        Assert.Equal(ProcurementRequestStatus.DirectorApproval, view.Status);
        Assert.NotNull(approve.Rule); // уровни — из правил согласования
        Assert.Contains(org.Director.Id, ActiveUsers(approve));
        await DecideAsync(org.Director, Employee, id, approve.Id, WorkflowDecisionKind.Approved);

        view = await ViewAsync(org.Initiator, Employee, id);
        Assert.Equal(ProcurementRequestStatus.Approved, view.Status);
        Assert.Contains(view.Process!.Steps, s => s.NodeKey == "client_pay" && s.Status == WorkflowStepStatus.Done);
        var order = Active(view.Process);
        Assert.Equal("order", order.NodeKey);
        await CompleteAsync(org.Supply, Supply, id, order.Id);
        view = await ViewAsync(org.Initiator, Employee, id);
        var shipped = Active(view.Process!);
        Assert.Equal(("shipped", WorkflowNodeKinds.Wait), (shipped.NodeKey, shipped.Kind));
        await As(org.Supply, Supply, (s, c) => s.CheckAsync(c, id, Ct)); // заказа нет — ждём дальше
        Assert.Equal(shipped.Id, Active((await ViewAsync(org.Initiator, Employee, id)).Process!).Id);
        await Assert.ThrowsAsync<FieldConflictException>(() => CompleteAsync(org.Supply, Supply, id, shipped.Id));
    }

    /// <summary>Сценарии 2 и 3: запчасти — нужного нет на складе: КП поставщика; гарантия — без предоплаты клиента, обычная — ждёт предоплату.</summary>
    [PostgresFact]
    public async Task Warranty_parts_skip_client_prepayment()
    {
        var org = await SeedAsync();
        var typeId = await Db(db => db.ProcurementTypes.Where(t => t.Code == ProcurementSetupDefaults.Parts).Select(t => t.Id).SingleAsync());
        var client = await Db(async db =>
        {
            var c = new CrmClient { Name = $"Колбасный цех {org.S}" };
            db.CrmClients.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        });

        async Task<Guid> OfferedAsync(bool warranty)
        {
            var id = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, clientId: client, warranty: warranty), Ct));
            var view = await ViewAsync(org.Initiator, Employee, id);
            Assert.Equal(ProcurementRequestKind.Parts, (await Requests(org.Initiator, Employee, (s, c) => s.GetAsync(c, id, Ct))).Kind);
            Assert.Contains(view.Process!.Steps, s => s.NodeKey == "stock" && s.Status == WorkflowStepStatus.Done);
            var offer = Active(view.Process);
            Assert.Equal("offer", offer.NodeKey);
            // КП обязательно: без него этап не выполнить.
            await Assert.ThrowsAsync<FieldValidationException>(() => CompleteAsync(org.Supply, Supply, id, offer.Id));
            await Db(async db =>
            {
                db.ProcurementDocuments.Add(new ProcurementDocument
                {
                    OwnerType = ProcurementRules.RequestDoc, OwnerId = id, Kind = "offer", FileName = "kp.pdf", ContentType = "application/pdf", SizeBytes = 10,
                    ObjectKey = $"test/{Guid.NewGuid():N}", UploadedById = org.Supply.Id,
                });
                return await db.SaveChangesAsync();
            });
            await CompleteAsync(org.Supply, Supply, id, offer.Id, "КП получено");
            return id;
        }

        var warrantyId = await OfferedAsync(warranty: true);
        var view = await ViewAsync(org.Initiator, Employee, warrantyId);
        Assert.Equal("approve", Active(view.Process!).NodeKey);
        Assert.Equal(ProcurementRequestStatus.DirectorApproval, view.Status);
        Assert.DoesNotContain(view.Process!.Steps, s => s.NodeKey == "client_prepay");

        var paidId = await OfferedAsync(warranty: false);
        view = await ViewAsync(org.Initiator, Employee, paidId);
        var prepay = Active(view.Process!);
        Assert.Equal(("client_prepay", WorkflowNodeKinds.Payment), (prepay.NodeKey, prepay.Kind));
        Assert.Equal(ProcurementRequestStatus.Submitted, view.Status);
        await Assert.ThrowsAsync<FieldConflictException>(() => CompleteAsync(org.Supply, Supply, paidId, prepay.Id));
    }

    /// <summary>Резерв со склада по процессу «как сейчас»: всё есть — после руководителя выдача; не хватает — резерв части и финансист; отмена снимает резерв.</summary>
    [PostgresFact]
    public async Task Current_process_reserves_stock_and_cancel_releases_it()
    {
        var org = await SeedAsync();
        var typeId = await Db(db => db.ProcurementTypes.Where(t => t.Code == ProcurementSetupDefaults.Regular).Select(t => t.Id).SingleAsync());
        var name = $"Лента {org.S}";
        var item = await Db(async db =>
        {
            using var scope = fixture.Services.CreateScope();
            var warehouse = await scope.ServiceProvider.GetRequiredService<ProcurementStockLedger>().DefaultWarehouseIdAsync(Ct);
            var i = new ProcurementItem { Sku = $"WF-{org.S}", Name = name, CategoryId = org.Category, UnitCode = "шт" };
            db.ProcurementItems.Add(i);
            db.ProcurementStockBalances.Add(new ProcurementStockBalance { WarehouseId = warehouse, ItemId = i.Id, OnHand = 10 });
            await db.SaveChangesAsync();
            return i.Id;
        });

        var inStock = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, qty: 4, itemId: item, name: name), Ct));
        var partly = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, qty: 20, itemId: item, name: name), Ct));
        Task<decimal> HeldAsync(Guid requestId) => Db(db => db.ProcurementStockReservations
            .Where(r => r.RequestId == requestId && r.Status == ProcurementReservationStatus.Active).SumAsync(r => r.Quantity - r.Issued));
        Assert.Equal(4, await HeldAsync(inStock));
        Assert.Equal(6, await HeldAsync(partly)); // свободно 10 − 4
        Assert.Equal(6, await Db(db => db.ProcurementRequestItems.Where(i => i.RequestId == partly).Select(i => i.FromStock).SingleAsync()));

        foreach (var id in new[] { inStock, partly })
        {
            var step = Active((await ViewAsync(org.Initiator, Employee, id)).Process!);
            Assert.Equal("head", step.NodeKey);
            await DecideAsync(org.Head, Employee, id, step.Id, WorkflowDecisionKind.Approved);
        }

        var view = await ViewAsync(org.Initiator, Employee, inStock);
        var issue = Active(view.Process!);
        Assert.Equal("issue", issue.NodeKey);
        Assert.Contains(org.Keeper.Id, ActiveUsers(issue));
        Assert.Equal(ProcurementRequestStatus.Approved, view.Status);

        view = await ViewAsync(org.Initiator, Employee, partly);
        Assert.Equal("finance", Active(view.Process!).NodeKey);
        Assert.Equal([org.Finance.Id], ActiveUsers(Active(view.Process!)));
        Assert.Equal(ProcurementRequestStatus.FinanceApproval, view.Status);

        // Отмена: автор — до утверждения (утверждённую — нет), тот, кто назначает, — в любой момент; резерв снимается.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(org.Initiator, Employee, (s, c) => s.CancelAsync(c, inStock, new WorkflowCancelInput("Не нужно"), Ct)));
        await As(org.Initiator, Employee, (s, c) => s.CancelAsync(c, partly, new WorkflowCancelInput("Нашли у себя"), Ct));
        await As(org.Assigner, Assigner, (s, c) => s.CancelAsync(c, inStock, new WorkflowCancelInput("Отменили"), Ct));
        foreach (var id in new[] { inStock, partly })
        {
            view = await ViewAsync(org.Initiator, Employee, id);
            Assert.Equal(ProcurementRequestStatus.Cancelled, view.Status);
            Assert.Equal(WorkflowInstanceStatus.Cancelled, view.Process!.Status);
            Assert.Equal(0, await HeldAsync(id));
        }

        Assert.Equal(0, await Db(db => db.ProcurementStockBalances.Where(b => b.ItemId == item).Select(b => b.Reserved).SingleAsync()));
    }

    /// <summary>
    /// Возможности этапов: вопрос «Да/Нет», передача своего этапа (если разрешена), пропуск необязательного, возврат на прошлый этап; согласование,
    /// где согласующий — сам автор, проходит автоматически.
    /// </summary>
    [PostgresFact]
    public async Task Step_features_question_delegate_skip_return_and_self_approval()
    {
        var org = await SeedAsync();
        var graph = new WorkflowGraph(
        [
            N("start", WorkflowNodeKinds.Start, "Заявка создана"),
            N("ask", WorkflowNodeKinds.Check, "Проверка") with { Question = "Нужен монтаж?", Assignees = [UserOf(org.Supply)], CanDelegate = true },
            Work("mount", "Монтаж", UserOf(org.Keeper)) with { Optional = true },
            Work("docs", "Документы", UserOf(org.Supply)) with { ReturnTo = ["ask"] },
            N("approve", WorkflowNodeKinds.Approval, "Согласование руководителя") with
            {
                Approval = new WorkflowApproval("levels", [Level(new WorkflowAssignee(WorkflowAssigneeKinds.DepartmentHead))]),
            },
            N("end", WorkflowNodeKinds.End, "Готово"),
            N("cancel", WorkflowNodeKinds.Cancel, "Отклонена"),
        ],
        [
            E("e1", "start", "ask"), E("e2", "ask", "mount", WorkflowEdgeKinds.Yes), E("e3", "ask", "docs", WorkflowEdgeKinds.No), E("e4", "mount", "docs"),
            E("e5", "docs", "approve"), E("e6", "approve", "end", WorkflowEdgeKinds.Approved), E("e7", "approve", "cancel", WorkflowEdgeKinds.Rejected),
        ]);
        var typeId = await TypeAsync(org, graph);
        // Заявку создаёт сам руководитель отдела — его согласование не нужно.
        var id = await As(org.Head, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId), Ct));
        var ask = Active((await ViewAsync(org.Supply, Supply, id)).Process!);
        Assert.Equal("ask", ask.NodeKey);
        var view = await ViewAsync(org.Supply, Supply, id);
        Assert.Equal(("Нужен монтаж?", true), (view.Process!.Can.Question, view.Process.Can.Delegate));

        // Снабженец передаёт свой этап заместителю; тот отвечает (без ответа — 400).
        var mine = Assert.Single(ask.Assignees, a => a.Status == WorkflowAssignmentStatus.Active);
        await As(org.Supply, Supply, (s, c) => s.ReassignAsync(c, id, mine.Id, new WorkflowReassignInput(org.Deputy.Id), Ct));
        await Assert.ThrowsAsync<FieldValidationException>(() => CompleteAsync(org.Deputy, Employee, id, ask.Id));
        await As(org.Deputy, Employee, (s, c) => s.CompleteAsync(c, id, ask.Id, new WorkflowCompleteInput("Да, монтаж нужен", Answer: true), Ct));
        var mount = Active((await ViewAsync(org.Supply, Supply, id)).Process!);
        Assert.Equal("mount", mount.NodeKey);

        // Необязательный этап пропускает исполнитель.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => As(org.Deputy, Employee, (s, c) => s.SkipAsync(c, id, mount.Id, new WorkflowSkipInput("не мой"), Ct)));
        await As(org.Keeper, Keeper, (s, c) => s.SkipAsync(c, id, mount.Id, new WorkflowSkipInput("Монтаж сделает сервис"), Ct));
        view = await ViewAsync(org.Supply, Supply, id);
        Assert.Equal(WorkflowStepStatus.Skipped, view.Process!.Steps.Single(s => s.Id == mount.Id).Status);
        var docs = Active(view.Process);
        Assert.Equal("docs", docs.NodeKey);
        Assert.Equal(["ask"], view.Process.Can.ReturnTo.Select(t => t.Key));

        // Возврат на проверку — с комментарием; повторный ответ «Нет» ведёт сразу к документам.
        await Assert.ThrowsAsync<FieldValidationException>(() => As(org.Supply, Supply, (s, c) => s.ReturnAsync(c, id, docs.Id, new WorkflowReturnInput("ask"), Ct)));
        await As(org.Supply, Supply, (s, c) => s.ReturnAsync(c, id, docs.Id, new WorkflowReturnInput("ask", "Монтаж не нужен — уточнили"), Ct));
        view = await ViewAsync(org.Supply, Supply, id);
        Assert.Equal(WorkflowStepStatus.Returned, view.Process!.Steps.Single(s => s.Id == docs.Id).Status);
        var again = Active(view.Process);
        Assert.Equal("ask", again.NodeKey);
        Assert.Equal([org.Supply.Id], ActiveUsers(again));
        await As(org.Supply, Supply, (s, c) => s.CompleteAsync(c, id, again.Id, new WorkflowCompleteInput(Answer: false), Ct));
        docs = Active((await ViewAsync(org.Supply, Supply, id)).Process!);
        Assert.Equal("docs", docs.NodeKey);
        await CompleteAsync(org.Supply, Supply, id, docs.Id);

        // Согласующий уровня — сам автор: уровень пройден автоматически, процесс завершён, заявка утверждена.
        view = await ViewAsync(org.Head, Employee, id);
        Assert.Equal(WorkflowInstanceStatus.Completed, view.Process!.Status);
        Assert.Equal(ProcurementRequestStatus.Approved, view.Status);
        var approve = view.Process.Steps.Single(s => s.NodeKey == "approve");
        Assert.Equal(WorkflowStepStatus.Done, approve.Status);
        Assert.Null(approve.FinishedByName); // никто не согласовывал — этап не записан на того, кто закрыл прошлый этап
        Assert.StartsWith("Пройден без согласующих", approve.Comment);
        Assert.Equal(2, view.Process.Steps.Count(s => s.NodeKey == "ask"));
    }

    /// <summary>
    /// Рабочий раздел: типы для формы, справочники, колонки процесса в списке (тип, клиент, этап, ответственные, просрочка), фильтры по
    /// процессу; в карточке заявки по типу — тип, клиент, оборудование и условия, а кнопок прежнего маршрута нет.
    /// </summary>
    [PostgresFact]
    public async Task List_and_card_show_the_process()
    {
        var org = await SeedAsync();
        var typeId = await TypeAsync(org, ApprovalGraph(org));
        var (client, equipment) = await Db(async db =>
        {
            var c = new CrmClient { Name = $"Молокозавод {org.S}", Phone = "+998 90 111 22 33" };
            var e = new CrmEquipment { Client = c, Model = $"Сепаратор {org.S}", SerialNumber = "SN-77" };
            db.CrmClients.Add(c);
            db.CrmEquipment.Add(e);
            await db.SaveChangesAsync();
            return (c.Id, e.Id);
        });

        // Справочники формы: тип готов к отправке; клиент находится по телефону, его оборудование — с серийным номером.
        var types = await As(org.Initiator, Employee, (s, c) => s.TypesAsync(c, Ct));
        Assert.Contains(types, t => t.Id == typeId && t.Ready);
        Assert.Contains(types, t => t.Code == ProcurementSetupDefaults.Equipment);
        Assert.Contains(await As(org.Initiator, Employee, (s, c) => s.ClientsAsync(c, "111 22", Ct)), x => x.Id == client);
        var equipmentList = await As(org.Initiator, Employee, (s, c) => s.EquipmentAsync(c, client, Ct));
        Assert.Equal(("SN-77", equipment), (Assert.Single(equipmentList).Hint, equipmentList[0].Id));
        Assert.Contains(await As(org.Assigner, Assigner, (s, c) => s.UsersAsync(c, org.S, Ct)), u => u.Id == org.Deputy.Id);

        var id = await As(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, typeId, clientId: client) with { EquipmentId = equipment }, Ct));
        var plain = await Requests(org.Initiator, Employee, (s, c) => s.CreateAsync(c, Input(org, null), Ct));

        // Список: у заявки по типу — колонки процесса, у обычной — нет.
        var page = await Requests(org.Supply, Supply, (s, c) => s.SearchAsync(c, new ProcurementRequestSearch(Search: org.S, PageSize: 50), Ct));
        var row = Assert.Single(page.Items, r => r.Id == id).Process!;
        Assert.Null(Assert.Single(page.Items, r => r.Id == plain).Process);
        Assert.Equal((typeId, $"Молокозавод {org.S}", 2m, "Согласование", WorkflowNodeKinds.Approval, false, "Running"),
            (row.TypeId, row.ClientName, row.Quantity, row.StepName, row.StepKind, row.StepOverdue, row.ProcessStatus));
        Assert.Equal([org.Head.FullName], row.Responsible);

        // Фильтры по процессу.
        async Task<List<Guid>> FindAsync(ProcurementProcessFilter f) =>
            (await Requests(org.Supply, Supply, (s, c) => s.SearchAsync(c, new ProcurementRequestSearch(Search: org.S, PageSize: 50, Process: f), Ct)))
            .Items.Select(r => r.Id).ToList();
        Assert.Equal([id], await FindAsync(new ProcurementProcessFilter(TypeId: typeId)));
        Assert.Equal([id], await FindAsync(new ProcurementProcessFilter(ClientId: client)));
        Assert.Equal([id], await FindAsync(new ProcurementProcessFilter(ResponsibleId: org.Head.Id)));
        Assert.Empty(await FindAsync(new ProcurementProcessFilter(ResponsibleId: org.Director.Id)));
        Assert.Equal([id], await FindAsync(new ProcurementProcessFilter(Step: "Согласование")));
        Assert.Empty(await FindAsync(new ProcurementProcessFilter(Overdue: true)));
        Assert.Equal(2, (await FindAsync(new ProcurementProcessFilter(MinTotal: 300_000, MaxTotal: 300_000))).Count); // 2 × 150 000
        Assert.Empty(await FindAsync(new ProcurementProcessFilter(MinTotal: 300_001)));
        var filters = await As(org.Supply, Supply, (s, c) => s.FiltersAsync(c, Ct));
        Assert.Contains("Согласование", filters.Steps);
        Assert.Contains(filters.Responsible, p => p.Id == org.Head.Id);
        Assert.Empty((await As(org.Initiator, Employee, (s, c) => s.FiltersAsync(c, Ct))).Steps);

        // Карточка: тип, клиент, оборудование, условия; прежние кнопки маршрута скрыты.
        var detail = await Requests(org.Initiator, Employee, (s, c) => s.GetAsync(c, id, Ct));
        Assert.Equal((typeId, $"Молокозавод {org.S}", equipment), (detail.Typed!.TypeId, detail.Typed.ClientName, detail.Typed.EquipmentId));
        Assert.Contains("SN-77", detail.Typed.EquipmentName);
        Assert.NotNull(detail.Typed.Terms);
        Assert.False(detail.Can.Submit || detail.Can.Cancel || detail.Can.Return || detail.Can.Approve || detail.Can.Forward);
        Assert.Empty(detail.Route ?? []);
        var head = await Requests(org.Head, Employee, (s, c) => s.GetAsync(c, id, Ct));
        Assert.False(head.Can.Approve || head.Can.Return);
        Assert.Null((await Requests(org.Initiator, Employee, (s, c) => s.GetAsync(c, plain, Ct))).Typed);

        // Шапка: у руководителя — этап процесса («Мои этапы»); в прежних «Согласованиях» заявки по типу нет, хотя статус — согласование.
        Assert.Equal(ProcurementRequestStatus.HeadApproval, detail.Status);
        var nav = await Requests(org.Head, Employee, (s, c) => s.NavAsync(c, Ct));
        Assert.Equal((true, 1, false), (nav.Process, nav.ProcessSteps, nav.AssignsProcess));
        Assert.True(nav.NeedsAction >= 1);
        var approvals = await Requests(org.Head, Employee, (s, c) => s.SearchAsync(c, new ProcurementRequestSearch(Scope: "approvals", PageSize: 50), Ct));
        Assert.DoesNotContain(approvals.Items, r => r.Id == id);
        Assert.Equal(0, (await Requests(org.Initiator, Employee, (s, c) => s.NavAsync(c, Ct))).ProcessSteps);
        Assert.True((await Requests(org.Assigner, Assigner, (s, c) => s.NavAsync(c, Ct))).AssignsProcess);
    }

    /// <summary>Просрочка этапа: фоновый обработчик отмечает её один раз — событие и уведомление исполнителю без повторов.</summary>
    [PostgresFact]
    public async Task Overdue_step_is_reported_once()
    {
        var org = await SeedAsync();
        var typeId = await TypeAsync(org, ApprovalGraph(org));
        var id = await CreateAsync(org, typeId);
        var step = Active((await ViewAsync(org.Initiator, Employee, id)).Process!);
        var past = DateTimeOffset.UtcNow.AddHours(-1);
        await Db(async db =>
        {
            await db.WorkflowTimers.Where(t => t.StepId == step.Id && t.Kind == WorkflowTimerKind.Due).ExecuteUpdateAsync(t => t.SetProperty(x => x.DueAt, past));
            return await db.WorkflowSteps.Where(s => s.Id == step.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DueAt, past));
        });

        for (var i = 0; i < 2; i++)
        {
            using var scope = fixture.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<WorkflowEngine>().TickAsync(Ct);
        }

        var view = await ViewAsync(org.Initiator, Employee, id);
        Assert.Single(view.Process!.Events, e => e.Kind == "step.overdue");
        Assert.True(Active(view.Process).Overdue);
        Assert.Single(await NotificationsAsync(org.Head, id), n => n.Title.StartsWith("Просрочен", StringComparison.Ordinal));
        var mine = await As(org.Head, Employee, (s, c) => s.MyStepsAsync(c, Ct));
        Assert.True(mine.Single(m => m.StepId == step.Id).Overdue);
    }

    [Fact]
    public void Calendar_counts_business_days_and_holidays()
    {
        var friday = new DateOnly(2026, 12, 25);
        var holidays = new HashSet<DateOnly> { new(2026, 12, 29) };
        Assert.Equal(new DateOnly(2026, 12, 28), WorkflowCalendar.AddDays(friday, 1, business: true, holidays)); // пятница + 1 рабочий = понедельник
        Assert.Equal(new DateOnly(2026, 12, 30), WorkflowCalendar.AddDays(friday, 2, business: true, holidays)); // вторник — праздник
        Assert.Equal(new DateOnly(2026, 12, 27), WorkflowCalendar.AddDays(friday, 2, business: false, holidays));
        Assert.Equal(new DateOnly(2026, 12, 24), WorkflowCalendar.AddDays(new DateOnly(2026, 12, 28), -2, business: true, holidays));
        Assert.Null(WorkflowCalendar.Due(DateTimeOffset.UtcNow, null, null, business: false, holidays));

        // Пятница 18:00 по Ташкенту + 1 рабочий день + 2 часа = понедельник 20:00 по Ташкенту = 15:00 UTC.
        var from = new DateTimeOffset(2026, 12, 25, 18, 0, 0, WorkflowCalendar.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero), WorkflowCalendar.Due(from, 1, 2, business: true, holidays));
        Assert.Equal(new DateOnly(2026, 12, 26), WorkflowCalendar.Today(new DateTimeOffset(2026, 12, 25, 20, 30, 0, TimeSpan.Zero)));
    }
}
