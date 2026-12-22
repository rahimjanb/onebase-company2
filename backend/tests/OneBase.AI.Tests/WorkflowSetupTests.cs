using System.Text.Json;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Security;
using OneBase.Application.Workflow;

namespace OneBase.AI.Tests;

/// <summary>
/// Движок процессов и настройки закупок без базы: процессы по умолчанию проходят проверку схемы; проверка ловит ошибки схем (старт,
/// завершение, выходы, достижимость, тупики, петли из автоматических этапов, исполнители, документы, действия); условия проверяются и
/// вычисляются; правила условий оплаты, типов, клиентов и уведомлений; правила редактора ролей.
/// </summary>
public class WorkflowSetupTests
{
    private static readonly Guid ActiveUser = Guid.NewGuid();
    private static readonly Guid SomeRole = Guid.NewGuid();

    private static readonly WorkflowCheckContext Ctx = new(
        ProcurementWorkflowCatalog.Catalog,
        new HashSet<Guid> { ActiveUser },
        new HashSet<Guid> { SomeRole },
        Permissions.All.ToHashSet(),
        ProcurementSetupDefaults.DocumentTypes.Select(d => d.Code).ToHashSet());

    private static WorkflowNode N(string key, string kind, string? name = null) => new() { Key = key, Kind = kind, Name = name ?? key };

    private static WorkflowNode Task(string key) => N(key, WorkflowNodeKinds.Task) with
    {
        Assignees = [new WorkflowAssignee(WorkflowAssigneeKinds.User, UserId: ActiveUser)],
    };

    private static WorkflowEdge E(string key, string from, string to, string kind = WorkflowEdgeKinds.Next) => new(key, from, to, kind);

    /// <summary>Простейшая верная схема: старт → задача → завершение.</summary>
    private static WorkflowGraph Simple() => new(
        [N("start", WorkflowNodeKinds.Start), Task("work"), N("end", WorkflowNodeKinds.End)],
        [E("e1", "start", "work"), E("e2", "work", "end")]);

    private static List<string> Problems(WorkflowGraph g) => WorkflowGraphCheck.Check(g, Ctx).Select(p => p.Message).ToList();

    [Fact]
    public void Default_processes_pass_the_check()
    {
        foreach (var (code, _, _, _, graph) in ProcurementSetupDefaults.Types(5_000_000m))
        {
            Assert.True(Problems(graph).Count == 0, $"{code}: {string.Join("; ", Problems(graph))}");
        }

        Assert.Empty(Problems(ProcurementSetupDefaults.StarterGraph()));
    }

    [Fact]
    public void Graph_survives_json_round_trip_and_drops_unknown_fields()
    {
        var graph = ProcurementSetupDefaults.PartsGraph();
        var (parsed, error) = WorkflowGraph.Parse(graph.Serialize());
        Assert.Null(error);
        Assert.Equal(graph.Serialize(), parsed!.Serialize());

        var (withJunk, _) = WorkflowGraph.Parse("""{"nodes":[{"key":"start","kind":"start","script":"alert(1)"}],"edges":[],"sql":"drop table x"}""");
        Assert.DoesNotContain("script", withJunk!.Serialize());
        Assert.DoesNotContain("sql", withJunk.Serialize());

        Assert.NotNull(WorkflowGraph.Parse("{не json").Error);
        Assert.NotNull(WorkflowGraph.Parse("").Error);
    }

    [Fact]
    public void Check_requires_one_start_and_an_end()
    {
        Assert.Empty(Problems(Simple()));
        Assert.Contains("Нет начала процесса.", Problems(Simple() with { Nodes = [Task("work"), N("end", WorkflowNodeKinds.End)], Edges = [E("e2", "work", "end")] }));
        Assert.Contains("Нет завершения процесса.", Problems(new WorkflowGraph([N("start", WorkflowNodeKinds.Start), Task("work")], [E("e1", "start", "work")])));

        var twoStarts = new WorkflowGraph([N("start", WorkflowNodeKinds.Start), N("start2", WorkflowNodeKinds.Start), Task("work"), N("end", WorkflowNodeKinds.End)],
            [E("e1", "start", "work"), E("e0", "start2", "work"), E("e2", "work", "end")]);
        Assert.Contains("Начало процесса должно быть одно.", Problems(twoStarts));

        var backToStart = Simple() with { Edges = [E("e1", "start", "work"), E("e2", "work", "end"), E("e3", "work", "start")] };
        Assert.Contains(Problems(backToStart), p => p.Contains("нельзя вернуться"));
    }

    [Fact]
    public void Check_validates_keys_and_edges()
    {
        Assert.Contains(Problems(Simple() with { Nodes = [N("Старт", WorkflowNodeKinds.Start), Task("work"), N("end", WorkflowNodeKinds.End)] }),
            p => p.Contains("Ключ этапа"));
        Assert.Contains("Связь ведёт к этапу, которого нет.", Problems(Simple() with { Edges = [E("e1", "start", "work"), E("e2", "work", "nowhere")] }));
        Assert.Contains("Связь этапа с самим собой.", Problems(Simple() with { Edges = [E("e1", "start", "work"), E("e2", "work", "end"), E("e3", "work", "work")] }));
        Assert.Contains(Problems(Simple() with { Edges = [E("e1", "start", "work"), E("e2", "work", "end", "maybe")] }), p => p.Contains("Неизвестный вид связи"));
    }

    [Fact]
    public void Check_requires_exits_by_node_kind()
    {
        // Развилка без «Нет».
        var condition = N("cond", WorkflowNodeKinds.Condition) with { Condition = WorkflowCondition.Compare("request.warranty", "is_true") };
        var g = new WorkflowGraph([N("start", WorkflowNodeKinds.Start), condition, N("end", WorkflowNodeKinds.End)],
            [E("e1", "start", "cond"), E("e2", "cond", "end", WorkflowEdgeKinds.Yes)]);
        Assert.Contains(Problems(g), p => p.Contains("нет выхода «Нет»"));

        // Согласование без «Отклонено», и «Далее» у согласования не бывает.
        var approval = N("ok", WorkflowNodeKinds.Approval) with { Approval = new WorkflowApproval() };
        g = new WorkflowGraph([N("start", WorkflowNodeKinds.Start), approval, N("end", WorkflowNodeKinds.End)],
            [E("e1", "start", "ok"), E("e2", "ok", "end", WorkflowEdgeKinds.Approved), E("e3", "ok", "end")]);
        var problems = Problems(g);
        Assert.Contains(problems, p => p.Contains("нет выхода «Отклонено»"));
        Assert.Contains(problems, p => p.Contains("не бывает выхода «Далее»"));

        // Два выхода «Далее» у задачи.
        g = Simple() with { Nodes = [.. Simple().Nodes, N("end2", WorkflowNodeKinds.End)], Edges = [.. Simple().Edges, E("e3", "work", "end2")] };
        Assert.Contains(Problems(g), p => p.Contains("должен быть один"));
    }

    [Fact]
    public void Check_finds_unreachable_nodes_dead_ends_and_auto_loops()
    {
        var lonely = Simple() with { Nodes = [.. Simple().Nodes, Task("lonely") with { Name = "Забытый" }], Edges = [.. Simple().Edges, E("e3", "lonely", "end")] };
        Assert.Contains("«Забытый»: до этапа нельзя дойти от начала.", Problems(lonely));

        // Ожидание, которое ведёт только к задаче, а задача — обратно к ожиданию: до завершения не дойти.
        var wait = N("wait", WorkflowNodeKinds.Wait, "Ждём") with { Wait = new WorkflowWait(Days: 1) };
        var loop = new WorkflowGraph(
            [N("start", WorkflowNodeKinds.Start), N("cond", WorkflowNodeKinds.Condition) with { Condition = WorkflowCondition.Compare("stock.available", "is_true") },
                wait, Task("work"), N("end", WorkflowNodeKinds.End)],
            [E("e1", "start", "cond"), E("e2", "cond", "wait", WorkflowEdgeKinds.Yes), E("e3", "cond", "end", WorkflowEdgeKinds.No), E("e4", "wait", "work"),
                E("e5", "work", "wait")]);
        Assert.Contains(Problems(loop), p => p.Contains("нельзя дойти до завершения"));

        // Петля из развилки и действия без ожидания.
        var action = N("act", WorkflowNodeKinds.Action, "Проверить") with { Actions = [new WorkflowAction("check_stock")] };
        var autoLoop = new WorkflowGraph(
            [N("start", WorkflowNodeKinds.Start), action, N("cond", WorkflowNodeKinds.Condition) with { Condition = WorkflowCondition.Compare("stock.available", "is_true") },
                N("end", WorkflowNodeKinds.End)],
            [E("e1", "start", "act"), E("e2", "act", "cond"), E("e3", "cond", "end", WorkflowEdgeKinds.Yes), E("e4", "cond", "act", WorkflowEdgeKinds.No)]);
        Assert.Contains(Problems(autoLoop), p => p.Contains("Петля из автоматических этапов"));

        // Та же петля через этап с исполнителем — можно (человек решает, когда идти дальше).
        var humanLoop = autoLoop with
        {
            Nodes = [.. autoLoop.Nodes, Task("buy")],
            Edges = [E("e1", "start", "act"), E("e2", "act", "cond"), E("e3", "cond", "end", WorkflowEdgeKinds.Yes), E("e4", "cond", "buy", WorkflowEdgeKinds.No),
                E("e5", "buy", "act")],
        };
        Assert.Empty(Problems(humanLoop));
    }

    [Fact]
    public void Check_validates_node_settings()
    {
        Problem(Task("work") with { Assignees = null }, "назначьте исполнителей");
        Problem(Task("work") with { Assignees = [new WorkflowAssignee(WorkflowAssigneeKinds.User, UserId: Guid.NewGuid())] }, "отключён");
        Problem(Task("work") with { Assignees = [new WorkflowAssignee(WorkflowAssigneeKinds.Role, RoleId: Guid.NewGuid())] }, "роль не выбрана");
        Problem(Task("work") with { Assignees = [new WorkflowAssignee(WorkflowAssigneeKinds.Permission, Permission: "nope.nope")] }, "неизвестное право");
        Problem(Task("work") with { Assignees = [new WorkflowAssignee(WorkflowAssigneeKinds.Field, Field: "request.amount")] }, "не указывает на сотрудника");
        Problem(Task("work") with { Assignees = [new WorkflowAssignee(WorkflowAssigneeKinds.Slot, Slot: "king")] }, "неизвестное место");
        Problem(Task("work") with { Assignees = [new WorkflowAssignee(WorkflowAssigneeKinds.Initiator, Role: WorkflowAssigneeRoles.Backup)] }, "кроме резервных");
        Problem(Task("work") with { Documents = [new WorkflowDocumentRequirement("passport")] }, "вид документа «passport»");
        Problem(Task("work") with { OnEnter = [new WorkflowAction("format_disk")] }, "неизвестное действие");
        Problem(Task("work") with { OnEnter = [new WorkflowAction("create_task")] }, "заполните «Название»");
        Problem(Task("work") with
        {
            OnEnter = [new WorkflowAction("create_payment_schedule", new Dictionary<string, JsonElement> { ["party"] = JsonSerializer.SerializeToElement("bank") })],
        }, "поставщик или клиент");
        Problem(Task("work") with { DueDays = 400 }, "срок");
        Problem(N("work", WorkflowNodeKinds.Wait) with { Wait = new WorkflowWait(Event: "order.shipped", Days: 2) }, "что-то одно");
        Problem(N("work", WorkflowNodeKinds.Wait) with { Wait = new WorkflowWait(Event: "moon.full") }, "неизвестное событие");
        Problem(N("work", WorkflowNodeKinds.Wait) with { Wait = new WorkflowWait(Days: 0, Hours: 0) }, "срок ожидания");
        Problem(N("work", WorkflowNodeKinds.Wait) with { Wait = new WorkflowWait(Field: "request.amount") }, "не дата заявки");
        Problem(N("work", WorkflowNodeKinds.Payment) with { Payment = new WorkflowPayment("bank") }, "чей график");
        Problem(N("work", WorkflowNodeKinds.Document), "выберите виды документов");
        Problem(N("work", WorkflowNodeKinds.Notify) with { Notify = new WorkflowNotify([new WorkflowAssignee(WorkflowAssigneeKinds.Initiator)], "") }, "заголовок");
        Problem(N("work", WorkflowNodeKinds.Action), "хотя бы одно действие");
        Problem(Task("work") with { Name = "" }, "Укажите название этапа.");

        // Хорошие варианты тех же этапов проходят.
        Assert.Empty(Problems(Replace(N("work", WorkflowNodeKinds.Wait) with { Wait = new WorkflowWait(Field: "request.desired_date", OffsetDays: -2) })));
        Assert.Empty(Problems(Replace(N("work", WorkflowNodeKinds.Document) with { Documents = [new WorkflowDocumentRequirement("invoice")] })));
        Assert.Empty(Problems(Replace(Task("work") with
        {
            Assignees = [new WorkflowAssignee(WorkflowAssigneeKinds.Field, Field: "client.manager"), new WorkflowAssignee(WorkflowAssigneeKinds.Slot, Slot: "finance",
                Role: WorkflowAssigneeRoles.Backup)],
            OnComplete = [new WorkflowAction("create_task", new Dictionary<string, JsonElement>
            {
                ["title"] = JsonSerializer.SerializeToElement("Позвонить клиенту"),
                ["assignees"] = JsonSerializer.SerializeToElement(new[] { new WorkflowAssignee(WorkflowAssigneeKinds.Initiator) }, WorkflowGraph.Json),
                ["dueDays"] = JsonSerializer.SerializeToElement(2),
            })],
        })));
    }

    [Fact]
    public void Return_to_must_point_to_a_work_stage()
    {
        var approval = N("ok", WorkflowNodeKinds.Approval) with { Approval = new WorkflowApproval(), ReturnTo = ["start"] };
        var g = new WorkflowGraph([N("start", WorkflowNodeKinds.Start), Task("work"), approval, N("end", WorkflowNodeKinds.End), N("no", WorkflowNodeKinds.Cancel)],
            [E("e1", "start", "work"), E("e2", "work", "ok"), E("e3", "ok", "end", WorkflowEdgeKinds.Approved), E("e4", "ok", "no", WorkflowEdgeKinds.Rejected)]);
        Assert.Contains(Problems(g), p => p.Contains("вернуть можно только"));
        Assert.Empty(Problems(g with { Nodes = [.. g.Nodes.Where(n => n.Key != "ok"), approval with { ReturnTo = ["work"] }] }));
    }

    private static WorkflowGraph Replace(WorkflowNode work) =>
        Simple() with { Nodes = [N("start", WorkflowNodeKinds.Start), work, N("end", WorkflowNodeKinds.End)] };

    private static void Problem(WorkflowNode work, string fragment)
    {
        var problems = Problems(Replace(work));
        Assert.True(problems.Any(p => p.Contains(fragment)), $"Ждали «{fragment}», а есть: {string.Join("; ", problems)}");
    }

    [Fact]
    public void Conditions_are_checked_and_evaluated()
    {
        var fields = ProcurementWorkflowCatalog.Fields;
        Assert.Empty(WorkflowConditions.Check(WorkflowCondition.Compare("request.amount", "gt", 5_000_000m), fields));
        Assert.NotEmpty(WorkflowConditions.Check(WorkflowCondition.Compare("request.secret", "eq", 1), fields));
        Assert.NotEmpty(WorkflowConditions.Check(WorkflowCondition.Compare("request.warranty", "gt", 1), fields));
        Assert.NotEmpty(WorkflowConditions.Check(WorkflowCondition.Compare("request.amount", "gt", "много"), fields));
        Assert.NotEmpty(WorkflowConditions.Check(new WorkflowCondition(), fields));

        var deep = WorkflowCondition.Compare("request.warranty", "is_true");
        for (var i = 0; i < 6; i++)
        {
            deep = WorkflowCondition.AllOf(deep);
        }

        Assert.NotEmpty(WorkflowConditions.Check(deep, fields));

        var today = new DateOnly(2026, 12, 22);
        var values = new Dictionary<string, object?>
        {
            ["request.amount"] = 6_000_000m,
            ["request.warranty"] = false,
            ["request.has_client"] = true,
            ["request.desired_date"] = new DateOnly(2026, 12, 25),
        };
        object? Resolve(string f) => values.GetValueOrDefault(f);
        Assert.True(WorkflowConditions.Evaluate(WorkflowCondition.Compare("request.amount", "gt", 5_000_000m), Resolve, today));
        Assert.False(WorkflowConditions.Evaluate(WorkflowCondition.Compare("request.amount", "lte", 5_000_000m), Resolve, today));
        var noPrepay = WorkflowCondition.AnyOf(WorkflowCondition.Compare("request.warranty", "is_true"), WorkflowCondition.Compare("request.has_client", "is_false"));
        Assert.False(WorkflowConditions.Evaluate(noPrepay, Resolve, today));
        values["request.warranty"] = true;
        Assert.True(WorkflowConditions.Evaluate(noPrepay, Resolve, today));
        Assert.True(WorkflowConditions.Evaluate(WorkflowCondition.Compare("request.desired_date", "within_days", 3), Resolve, today));
        Assert.False(WorkflowConditions.Evaluate(WorkflowCondition.Compare("request.desired_date", "overdue"), Resolve, today));
        Assert.True(WorkflowConditions.Evaluate(WorkflowCondition.Compare("request.client", "empty"), Resolve, today));
    }

    // ---------- Условия оплаты, типы, клиенты, уведомления ----------

    private static ProcurementTermInput Term(string party, bool individual, params ProcurementTermPartInput[] parts) =>
        new("Условия", party, null, "Calendar", individual, null, [.. parts]);

    private static ProcurementTermPartInput P(decimal percent, string basis = "SupplierShipment", int days = 0) => new(percent, null, basis, days);

    [Fact]
    public void Payment_terms_are_validated()
    {
        Assert.Null(ProcurementSetupRules.TermError(Term("Supplier", false, P(50, days: 20), P(50, days: 30))));
        Assert.Contains("должна быть 100", ProcurementSetupRules.TermError(Term("Supplier", false, P(50), P(40)))!);
        Assert.Contains("что-то одно", ProcurementSetupRules.TermError(Term("Supplier", false, new ProcurementTermPartInput(50, 100, "OrderDate", 0)))!);
        Assert.Contains("только в индивидуальных", ProcurementSetupRules.TermError(Term("Supplier", false, new ProcurementTermPartInput(null, 100, "OrderDate", 0)))!);
        Assert.Null(ProcurementSetupRules.TermError(Term("Supplier", true, new ProcurementTermPartInput(null, 1_000_000, "OrderDate", 0), P(60))));
        Assert.Contains("больше 100", ProcurementSetupRules.TermError(Term("Supplier", true, new ProcurementTermPartInput(null, 100, "OrderDate", 0), P(70), P(40)))!);
        Assert.Contains("отгрузки поставщиком", ProcurementSetupRules.TermError(Term("Client", false, P(100)))!);
        Assert.Contains("отгрузки клиенту", ProcurementSetupRules.TermError(Term("Supplier", false, P(100, "ClientShipment")))!);
        Assert.Null(ProcurementSetupRules.TermError(Term("Client", true)));
        Assert.Contains("хотя бы одну часть", ProcurementSetupRules.TermError(Term("Supplier", false))!);
        Assert.Contains("Сдвиг", ProcurementSetupRules.TermError(Term("Supplier", false, P(100, days: 400)))!);
        Assert.Contains("Валюта", ProcurementSetupRules.TermError(Term("Supplier", false, P(100)) with { Currency = "usd1" })!);
        Assert.Contains("поставщика или клиента", ProcurementSetupRules.TermError(Term("Bank", false, P(100)))!);
        Assert.Contains("Процент части", ProcurementSetupRules.TermError(Term("Supplier", false, P(0.001m), P(99.999m)))!);

        Assert.Equal("50 % через 20 дн. после события «отгрузка поставщиком»; 50 % через 30 дн. после события «отгрузка поставщиком»",
            ProcurementSetupRules.TermSummary(Term("Supplier", false, P(50, days: 20), P(50, days: 30))));
        Assert.Equal("100 % за 2 раб. дн. до события «отгрузка клиенту»",
            ProcurementSetupRules.TermSummary(Term("Client", false, P(100, "ClientShipment", -2)) with { DayKind = "Business" }));
        Assert.Equal("Индивидуально в каждой сделке", ProcurementSetupRules.TermSummary(Term("Client", true)));
    }

    private static ProcurementTypeInput Type(string code = "parts-2", string kind = "Parts") =>
        new(code, "Запчасти 2", null, kind, 10, ["client"], null, null, null, false, null);

    [Fact]
    public void Types_client_terms_and_notifications_are_validated()
    {
        Assert.Null(ProcurementSetupRules.TypeError(Type()));
        Assert.Contains("Код типа", ProcurementSetupRules.TypeError(Type("Запчасти"))!);
        Assert.Contains("базовый вид", ProcurementSetupRules.TypeError(Type(kind: "Raw"))!);
        Assert.Contains("базовый вид", ProcurementSetupRules.TypeError(Type(kind: "Service"))!);
        Assert.Contains("Обязательные поля", ProcurementSetupRules.TypeError(Type() with { RequiredFields = ["client", "client"] })!);
        Assert.Contains("Обязательные поля", ProcurementSetupRules.TypeError(Type() with { RequiredFields = ["passport"] })!);
        Assert.Contains("гарантийные", ProcurementSetupRules.TypeError(Type() with { WarrantyClientTermId = Guid.NewGuid() })!);

        var client = new ProcurementClientTermsInput(true, 30, false, true, null, null, false, null, null);
        Assert.Null(ProcurementSetupRules.ClientTermsError(client));
        Assert.NotNull(ProcurementSetupRules.ClientTermsError(client with { PrepaymentPercent = 120 }));
        Assert.NotNull(ProcurementSetupRules.ClientTermsError(client with { RequirePrepayment = false }));
        Assert.NotNull(ProcurementSetupRules.ClientTermsError(client with { DebtLimit = -1 }));

        var finance = new WorkflowAssignee(WorkflowAssigneeKinds.Slot, Slot: "finance");
        var notify = new WorkflowNotificationRuleInput("Скоро платёж", null, "payment.due_soon", [finance], 3, "Платёж через 3 дня", null, true);
        Assert.Null(ProcurementSetupRules.NotificationRuleError(notify, Ctx));
        Assert.Contains("только для сроков", ProcurementSetupRules.NotificationRuleError(notify with { Event = "request.created" }, Ctx)!);
        Assert.Contains("событие", ProcurementSetupRules.NotificationRuleError(notify with { Event = "moon.full" }, Ctx)!);
        Assert.Contains("Получатели", ProcurementSetupRules.NotificationRuleError(notify with { Recipients = [] }, Ctx)!);

        var rule = new WorkflowRuleInput("Гарантия без предоплаты", null, "request.created", WorkflowCondition.Compare("request.warranty", "is_true"),
            [new WorkflowAction("skip_client_prepayment")], 10, true);
        Assert.Null(ProcurementSetupRules.RuleError(rule, Ctx));
        Assert.Contains("Условие", ProcurementSetupRules.RuleError(rule with { Condition = WorkflowCondition.Compare("request.warranty", "gt", 1) }, Ctx)!);
        Assert.Contains("хотя бы одно действие", ProcurementSetupRules.RuleError(rule with { Actions = [] }, Ctx)!);
        Assert.Contains("Действия", ProcurementSetupRules.RuleError(rule with { Actions = [new WorkflowAction("approve_everything")] }, Ctx)!);

        var levels = new ProcurementApprovalRuleInput("Крупные", true, 10, null, null, null, 5_000_000m, null,
            [new WorkflowApprovalLevel([finance]), new WorkflowApprovalLevel([new WorkflowAssignee(WorkflowAssigneeKinds.Slot, Slot: "director")])]);
        Assert.Null(ProcurementSetupRules.ApprovalRuleError(levels, Ctx));
        Assert.Contains("«от» не больше «до»", ProcurementSetupRules.ApprovalRuleError(levels with { MaxAmount = 1 }, Ctx)!);
        Assert.Contains("уровень", ProcurementSetupRules.ApprovalRuleError(levels with { Levels = [] }, Ctx)!);
        Assert.Contains("Уровень 1", ProcurementSetupRules.ApprovalRuleError(levels with { Levels = [new WorkflowApprovalLevel([finance], "some")] }, Ctx)!);
    }

    // ---------- Редактор ролей ----------

    private static readonly IReadOnlySet<string> Admin = Permissions.All.ToHashSet();

    [Fact]
    public void Role_editor_rules()
    {
        var draft = new RoleDraft("Закупщик склада", null, null, [Permissions.ProcurementRead, Permissions.ProcurementManage]);
        Assert.Null(RoleRules.Check(draft, null, ["Другая"], Admin, ownRole: false));
        Assert.Contains("занято системной ролью", RoleRules.Check(draft with { Name = SystemRoles.Director }, null, [], Admin, false)!);
        Assert.Contains("уже есть", RoleRules.Check(draft, null, ["закупщик склада"], Admin, false)!);
        Assert.Contains("Неизвестные права", RoleRules.Check(draft with { Permissions = ["root.everything"] }, null, [], Admin, false)!);
        Assert.Contains("от 2", RoleRules.Check(draft with { Name = "Я" }, null, [], Admin, false)!);

        // Устаревший код, который уже был у роли, правке не мешает.
        var stale = draft with { Permissions = [Permissions.ProcurementRead, "old.code"] };
        Assert.Null(RoleRules.Check(stale, stale, [], Admin, false));

        // Выдать можно только свои права; роль с чужими правами правит только администратор.
        var mine = new HashSet<string> { Permissions.ProcurementRead };
        Assert.Contains("только права, которые есть у вас", RoleRules.Check(draft, null, [], mine, false)!);
        Assert.Contains("может только администратор", RoleRules.Check(draft with { Permissions = [Permissions.ProcurementRead] }, draft, [], mine, false)!);

        // Системную роль нельзя переименовать, администратора — править; свою роль — менять права и отдел.
        var director = new RoleDraft(SystemRoles.Director, null, null, [Permissions.ProcurementRead]);
        Assert.Contains("нельзя переименовать", RoleRules.Check(director with { Name = "Шеф" }, director, [], Admin, false)!);
        Assert.Null(RoleRules.Check(director with { Description = "Подписывает" }, director, [], Admin, false));
        var admin = new RoleDraft(SystemRoles.Admin, null, null, [Permissions.ProcurementRead]);
        Assert.Contains("администратора не редактируется", RoleRules.Check(admin, admin, [], Admin, false)!);
        Assert.Contains("своей роли", RoleRules.Check(draft with { Permissions = [Permissions.ProcurementRead] }, draft, [], Admin, ownRole: true)!);
        Assert.Null(RoleRules.Check(draft with { Description = "Только описание" }, draft, [], Admin, ownRole: true));

        Assert.Contains("Системную роль удалить нельзя", RoleRules.CheckDelete(director, 0, Admin)!);
        Assert.Contains("назначены сотрудники (2)", RoleRules.CheckDelete(draft, 2, Admin)!);
        Assert.Contains("только администратор", RoleRules.CheckDelete(draft, 0, mine)!);
        Assert.Null(RoleRules.CheckDelete(draft, 0, Admin));

        // В редакторе ролей у каждого права подпись, а не код.
        Assert.All(Permissions.All, code => Assert.True(SystemRoles.PermissionLabels.ContainsKey(code), code));
    }

    [Fact]
    public void New_procurement_rights_are_wired()
    {
        foreach (var code in new[] { Permissions.ProcurementWorkflow, Permissions.ProcurementTerms, Permissions.ProcurementAssign, Permissions.ProcurementFinance })
        {
            Assert.Contains(code, Permissions.All);
            Assert.True(SystemRoles.PermissionLabels.ContainsKey(code), code);
            Assert.Contains((SystemRoles.Director, code), SystemRoles.Upgrades);
            Assert.Equal("procurement", RoleRules.GroupOf(code));
        }

        Assert.Contains((SystemRoles.SupplyRole, Permissions.ProcurementAssign), SystemRoles.Upgrades);
        Assert.Contains((SystemRoles.FinanceRole, Permissions.ProcurementFinance), SystemRoles.Upgrades);
    }
}
