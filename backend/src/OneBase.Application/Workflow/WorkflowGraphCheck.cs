using System.Text.Json;
using System.Text.RegularExpressions;

namespace OneBase.Application.Workflow;

public sealed record WorkflowCatalogItem(string Code, string Title, string? Description = null);

/// <summary>Параметр действия: text, int, assignees (список исполнителей), party (supplier / client).</summary>
public sealed record WorkflowParam(string Name, string Title, string Type, bool Required = false);

public sealed record WorkflowActionSpec(string Code, string Title, string Description, IReadOnlyList<WorkflowParam> Params);

/// <summary>
/// Каталог модуля для движка: поля (условия, динамические исполнители), события (ожидания, правила, уведомления), действия, слоты (места
/// из настроек модуля: директор, финансист …). Модуль закупок — ProcurementWorkflowCatalog.
/// </summary>
public sealed record WorkflowCatalog(
    string Module,
    IReadOnlyList<WorkflowField> Fields,
    IReadOnlyList<WorkflowCatalogItem> Events,
    IReadOnlyList<WorkflowActionSpec> Actions,
    IReadOnlyList<WorkflowCatalogItem> Slots);

/// <summary>Что известно при проверке схемы: каталог, активные сотрудники, роли, коды прав, активные виды документов.</summary>
public sealed record WorkflowCheckContext(
    WorkflowCatalog Catalog,
    IReadOnlySet<Guid> ActiveUsers,
    IReadOnlySet<Guid> Roles,
    IReadOnlySet<string> Permissions,
    IReadOnlySet<string> DocumentTypes);

/// <summary>Проблема схемы: у какого узла или связи и что не так.</summary>
public sealed record WorkflowProblem(string? Node, string? Edge, string Message);

/// <summary>
/// Проверка схемы процесса перед сохранением и публикацией (чистые функции, проверяются тестами): один старт, есть завершение, связи и их
/// виды по типу узла, каждый узел достижим и ведёт к завершению, нет петель из одних автоматических узлов, заполнены обязательные настройки
/// узлов (исполнители, условия, действия, документы), ссылки на сотрудников, роли, права и виды документов существуют.
/// </summary>
public static partial class WorkflowGraphCheck
{
    public const int MaxNodes = 200;
    public const int MaxEdges = 400;
    public const int MaxList = 20;
    public const int NameMax = 120;

    [GeneratedRegex("^[a-z0-9_-]{1,40}$")]
    private static partial Regex KeyPattern();

    public static bool ValidKey(string? key) => key is not null && KeyPattern().IsMatch(key);

    public static List<WorkflowProblem> Check(WorkflowGraph graph, WorkflowCheckContext ctx)
    {
        var problems = new List<WorkflowProblem>();
        void Node(string? node, string message) => problems.Add(new WorkflowProblem(node, null, message));
        void Edge(string? edge, string message) => problems.Add(new WorkflowProblem(null, edge, message));

        if (graph.Nodes.Count == 0)
        {
            Node(null, "В схеме нет этапов.");
            return problems;
        }

        if (graph.Nodes.Count > MaxNodes || graph.Edges.Count > MaxEdges)
        {
            Node(null, $"Схема слишком большая: не больше {MaxNodes} этапов и {MaxEdges} связей.");
            return problems;
        }

        // Ключи узлов и связей.
        var nodes = new Dictionary<string, WorkflowNode>(StringComparer.Ordinal);
        foreach (var n in graph.Nodes)
        {
            if (!ValidKey(n.Key))
            {
                Node(n.Key, "Ключ этапа — латиница, цифры, «_» и «-», до 40 символов.");
            }
            else if (!nodes.TryAdd(n.Key, n))
            {
                Node(n.Key, "Два этапа с одним ключом.");
            }
        }

        var edgeKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in graph.Edges)
        {
            if (!ValidKey(e.Key) || !edgeKeys.Add(e.Key))
            {
                Edge(e.Key, "Ключ связи — латиница, цифры, «_» и «-», без повторов.");
            }

            if (!nodes.ContainsKey(e.From) || !nodes.ContainsKey(e.To))
            {
                Edge(e.Key, "Связь ведёт к этапу, которого нет.");
            }
            else if (e.From == e.To)
            {
                Edge(e.Key, "Связь этапа с самим собой.");
            }

            if (!WorkflowEdgeKinds.All.Contains(e.Kind))
            {
                Edge(e.Key, $"Неизвестный вид связи «{e.Kind}».");
            }

            if ((e.Label?.Length ?? 0) > NameMax)
            {
                Edge(e.Key, $"Подпись связи — не длиннее {NameMax} символов.");
            }
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        // Начало и завершение.
        var starts = graph.Nodes.Where(n => n.Kind == WorkflowNodeKinds.Start).ToList();
        if (starts.Count != 1)
        {
            Node(starts.Count > 1 ? starts[1].Key : null, starts.Count == 0 ? "Нет начала процесса." : "Начало процесса должно быть одно.");
        }
        else if (graph.Edges.Any(e => e.To == starts[0].Key))
        {
            Node(starts[0].Key, "В начало процесса нельзя вернуться связью — для возврата есть «Возврат на этап».");
        }

        if (graph.Nodes.All(n => n.Kind != WorkflowNodeKinds.End))
        {
            Node(null, "Нет завершения процесса.");
        }

        // Узлы: тип, выходы, настройки.
        foreach (var n in graph.Nodes)
        {
            var info = WorkflowNodeKinds.Find(n.Kind);
            if (info is null)
            {
                Node(n.Key, $"Неизвестный тип этапа «{n.Kind}».");
                continue;
            }

            if (string.IsNullOrWhiteSpace(n.Name) && n.Kind is not (WorkflowNodeKinds.Start or WorkflowNodeKinds.End or WorkflowNodeKinds.Cancel))
            {
                Node(n.Key, "Укажите название этапа.");
            }

            if ((n.Name?.Length ?? 0) > NameMax || (n.Description?.Length ?? 0) > 2000)
            {
                Node(n.Key, $"Название этапа — до {NameMax} символов, описание — до 2000.");
            }

            var outs = graph.From(n.Key).ToList();
            foreach (var exit in info.Exits)
            {
                var count = outs.Count(e => e.Kind == exit);
                if (count != 1)
                {
                    Node(n.Key, count == 0
                        ? $"«{Title(n)}»: нет выхода «{WorkflowEdgeKinds.Title(exit)}»."
                        : $"«{Title(n)}»: выход «{WorkflowEdgeKinds.Title(exit)}» должен быть один.");
                }
            }

            var allowed = info.Exits.Concat(n.Kind == WorkflowNodeKinds.Approval ? [WorkflowEdgeKinds.Returned] : []).ToHashSet();
            foreach (var e in outs.Where(e => !allowed.Contains(e.Kind)))
            {
                Edge(e.Key, $"У этапа «{Title(n)}» не бывает выхода «{WorkflowEdgeKinds.Title(e.Kind)}».");
            }

            if (n.Kind == WorkflowNodeKinds.Approval && outs.Count(e => e.Kind == WorkflowEdgeKinds.Returned) > 1)
            {
                Node(n.Key, $"«{Title(n)}»: выход «На доработку» должен быть один.");
            }

            CheckSettings(n, nodes, ctx, msg => Node(n.Key, $"«{Title(n)}»: {msg}"));
        }

        if (problems.Count > 0 || starts.Count != 1)
        {
            return problems;
        }

        // Достижимость: от начала до каждого этапа и от каждого этапа до завершения (возвраты — тоже пути).
        var forward = graph.Nodes.ToDictionary(n => n.Key, n => Targets(graph, n).ToList());
        var reached = Reach(starts[0].Key, forward);
        foreach (var n in graph.Nodes.Where(n => !reached.Contains(n.Key)))
        {
            Node(n.Key, $"«{Title(n)}»: до этапа нельзя дойти от начала.");
        }

        var backward = graph.Nodes.ToDictionary(n => n.Key, _ => new List<string>());
        foreach (var (from, targets) in forward)
        {
            foreach (var to in targets)
            {
                backward[to].Add(from);
            }
        }

        var finishing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var end in graph.Nodes.Where(n => n.Kind is WorkflowNodeKinds.End or WorkflowNodeKinds.Cancel))
        {
            finishing.UnionWith(Reach(end.Key, backward));
        }

        foreach (var n in graph.Nodes.Where(n => reached.Contains(n.Key) && !finishing.Contains(n.Key)))
        {
            Node(n.Key, $"«{Title(n)}»: от этапа нельзя дойти до завершения.");
        }

        // Петля из одних автоматических этапов зациклила бы процесс.
        var auto = graph.Nodes.Where(n => WorkflowNodeKinds.Find(n.Kind) is { Blocking: false }).Select(n => n.Key).ToHashSet(StringComparer.Ordinal);
        if (FindCycle(auto, graph) is { } loop)
        {
            Node(loop, "Петля из автоматических этапов (развилки, действия, уведомления) без ожидания — процесс зациклится. Добавьте в петлю этап с исполнителем или ожидание.");
        }

        return problems;
    }

    private static string Title(WorkflowNode n) =>
        string.IsNullOrWhiteSpace(n.Name) ? WorkflowNodeKinds.Find(n.Kind)?.Title ?? n.Key : n.Name!;

    /// <summary>Куда можно перейти из этапа: связи и возвраты.</summary>
    private static IEnumerable<string> Targets(WorkflowGraph graph, WorkflowNode n) =>
        graph.From(n.Key).Select(e => e.To).Concat(n.ReturnTo ?? []).Distinct();

    private static HashSet<string> Reach(string start, IReadOnlyDictionary<string, List<string>> next)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { start };
        var queue = new Queue<string>([start]);
        while (queue.TryDequeue(out var key))
        {
            foreach (var to in next.GetValueOrDefault(key) ?? [])
            {
                if (seen.Add(to))
                {
                    queue.Enqueue(to);
                }
            }
        }

        return seen;
    }

    /// <summary>Узел петли, проходящей только по автоматическим узлам; null — таких петель нет.</summary>
    private static string? FindCycle(IReadOnlySet<string> auto, WorkflowGraph graph)
    {
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 1 — в пути, 2 — проверен
        foreach (var key in auto)
        {
            if (Visit(key) is { } found)
            {
                return found;
            }
        }

        return null;

        string? Visit(string key)
        {
            if (state.TryGetValue(key, out var s))
            {
                return s == 1 ? key : null;
            }

            state[key] = 1;
            foreach (var to in graph.From(key).Select(e => e.To).Where(auto.Contains))
            {
                if (Visit(to) is { } found)
                {
                    return found;
                }
            }

            state[key] = 2;
            return null;
        }
    }

    private static void CheckSettings(WorkflowNode n, IReadOnlyDictionary<string, WorkflowNode> nodes, WorkflowCheckContext ctx, Action<string> problem)
    {
        if (n.DueDays is < 0 or > 365 || n.DueHours is < 0 or > 999)
        {
            problem("срок — от 0 до 365 дней и от 0 до 999 часов.");
        }

        foreach (var target in n.ReturnTo ?? [])
        {
            if (!nodes.TryGetValue(target, out var t) || t.Kind is not (WorkflowNodeKinds.Task or WorkflowNodeKinds.Check or WorkflowNodeKinds.Document))
            {
                problem($"вернуть можно только на рабочий этап, проверку или получение документа — «{target}» не подходит.");
            }
            else if (target == n.Key)
            {
                problem("возврат на этот же этап.");
            }
        }

        if (n.ReturnTo is { Count: > 0 } && n.Kind is not (WorkflowNodeKinds.Task or WorkflowNodeKinds.Check or WorkflowNodeKinds.Approval))
        {
            problem("возврат на этап настраивается только у рабочего этапа, проверки и согласования.");
        }

        CheckDocuments(n.Documents, ctx, problem);
        CheckActions(n.OnEnter, ctx, problem);
        CheckActions(n.OnComplete, ctx, problem);

        switch (n.Kind)
        {
            case WorkflowNodeKinds.Task:
                CheckAssignees(n.Assignees, ctx, problem, required: true);
                break;
            case WorkflowNodeKinds.Check:
                CheckAssignees(n.Assignees, ctx, problem, required: true);
                if (string.IsNullOrWhiteSpace(n.Question) || n.Question.Length > 300)
                {
                    problem("укажите вопрос проверки (до 300 символов).");
                }

                break;
            case WorkflowNodeKinds.Approval:
                if (n.Approval is null || n.Approval.Source is not ("rules" or "levels"))
                {
                    problem("выберите, кто согласует: по правилам согласования или уровни этапа.");
                }
                else if (n.Approval.Source == "levels")
                {
                    if (n.Approval.Levels is not { Count: > 0 } levels || levels.Count > 10)
                    {
                        problem("нужен хотя бы один уровень согласования (не больше 10).");
                    }
                    else
                    {
                        foreach (var level in levels)
                        {
                            if (level.Mode is not ("any" or "all"))
                            {
                                problem("уровень согласования — «любой из» или «все».");
                            }

                            CheckAssignees(level.Approvers, ctx, problem, required: true);
                        }
                    }
                }

                break;
            case WorkflowNodeKinds.Condition:
                foreach (var error in WorkflowConditions.Check(n.Condition, ctx.Catalog.Fields))
                {
                    problem(error);
                }

                break;
            case WorkflowNodeKinds.Wait:
                CheckWait(n.Wait, ctx, problem);
                break;
            case WorkflowNodeKinds.Payment:
                if (n.Payment is null || n.Payment.Party is not ("supplier" or "client") || n.Payment.Await is not ("none" or "first" or "all"))
                {
                    problem("выберите, чей график (поставщик или клиент) и ждать ли оплаты.");
                }

                break;
            case WorkflowNodeKinds.Document:
                if (n.Documents is not { Count: > 0 })
                {
                    problem("выберите виды документов, которые нужно получить.");
                }

                break;
            case WorkflowNodeKinds.Notify:
                if (n.Notify is null || string.IsNullOrWhiteSpace(n.Notify.Title) || n.Notify.Title.Length > 200 || (n.Notify.Body?.Length ?? 0) > 2000)
                {
                    problem("укажите заголовок уведомления (до 200 символов, текст — до 2000).");
                }
                else
                {
                    CheckAssignees(n.Notify.Recipients, ctx, problem, required: true);
                }

                break;
            case WorkflowNodeKinds.Action:
                if (n.Actions is not { Count: > 0 })
                {
                    problem("выберите хотя бы одно действие.");
                }

                CheckActions(n.Actions, ctx, problem);
                break;
        }
    }

    private static void CheckWait(WorkflowWait? wait, WorkflowCheckContext ctx, Action<string> problem)
    {
        if (wait is null)
        {
            problem("выберите, чего ждать: событие, срок или дату.");
            return;
        }

        var modes = (wait.Event is not null ? 1 : 0) + (wait.Days is not null || wait.Hours is not null ? 1 : 0) + (wait.Field is not null ? 1 : 0);
        if (modes != 1)
        {
            problem("ожидание — что-то одно: событие, срок или дата из заявки.");
            return;
        }

        if (wait.Event is not null && ctx.Catalog.Events.All(e => e.Code != wait.Event))
        {
            problem($"неизвестное событие «{wait.Event}».");
        }

        if ((wait.Days is not null || wait.Hours is not null)
            && (wait.Days is < 0 or > 365 || wait.Hours is < 0 or > 999 || (wait.Days ?? 0) + (wait.Hours ?? 0) == 0))
        {
            problem("срок ожидания — от 1 часа до 365 дней.");
        }

        if (wait.Field is not null && ctx.Catalog.Fields.FirstOrDefault(f => f.Code == wait.Field) is not { Type: WorkflowFieldTypes.Date })
        {
            problem($"«{wait.Field}» — не дата заявки.");
        }

        if (wait.OffsetDays is < -365 or > 365)
        {
            problem("сдвиг даты — от −365 до 365 дней.");
        }
    }

    public static void CheckAssignees(IReadOnlyList<WorkflowAssignee>? assignees, WorkflowCheckContext ctx, Action<string> problem, bool required)
    {
        if (assignees is not { Count: > 0 })
        {
            if (required)
            {
                problem("назначьте исполнителей.");
            }

            return;
        }

        if (assignees.Count > MaxList)
        {
            problem($"не больше {MaxList} исполнителей.");
            return;
        }

        if (assignees.All(a => a.Role == WorkflowAssigneeRoles.Backup))
        {
            problem("кроме резервных, нужен главный исполнитель или соисполнитель.");
        }

        foreach (var a in assignees)
        {
            if (!WorkflowAssigneeRoles.All.Contains(a.Role))
            {
                problem($"неизвестная роль исполнителя «{a.Role}».");
            }

            var error = a.Kind switch
            {
                WorkflowAssigneeKinds.User => a.UserId is { } u && ctx.ActiveUsers.Contains(u) ? null : "сотрудник не выбран или отключён — выберите другого.",
                WorkflowAssigneeKinds.Role => a.RoleId is { } r && ctx.Roles.Contains(r) ? null : "роль не выбрана или удалена.",
                WorkflowAssigneeKinds.Permission => a.Permission is { } p && ctx.Permissions.Contains(p) ? null : "неизвестное право.",
                WorkflowAssigneeKinds.Field => ctx.Catalog.Fields.Any(f => f.Code == a.Field && f.Type == WorkflowFieldTypes.User)
                    ? null
                    : $"поле «{a.Field}» не указывает на сотрудника.",
                WorkflowAssigneeKinds.Slot => ctx.Catalog.Slots.Any(s => s.Code == a.Slot) ? null : $"неизвестное место «{a.Slot}».",
                WorkflowAssigneeKinds.DepartmentHead or WorkflowAssigneeKinds.Initiator => null,
                _ => $"неизвестный способ назначения «{a.Kind}».",
            };
            if (error is not null)
            {
                problem(error);
            }
        }
    }

    private static void CheckDocuments(IReadOnlyList<WorkflowDocumentRequirement>? documents, WorkflowCheckContext ctx, Action<string> problem)
    {
        if (documents is null)
        {
            return;
        }

        if (documents.Count > MaxList)
        {
            problem($"не больше {MaxList} документов.");
        }

        foreach (var d in documents.Where(d => !ctx.DocumentTypes.Contains(d.Type)))
        {
            problem($"вид документа «{d.Type}» не найден или отключён.");
        }
    }

    public static void CheckActions(IReadOnlyList<WorkflowAction>? actions, WorkflowCheckContext ctx, Action<string> problem)
    {
        if (actions is null)
        {
            return;
        }

        if (actions.Count > MaxList)
        {
            problem($"не больше {MaxList} действий.");
            return;
        }

        foreach (var action in actions)
        {
            var spec = ctx.Catalog.Actions.FirstOrDefault(a => a.Code == action.Code);
            if (spec is null)
            {
                problem($"неизвестное действие «{action.Code}».");
                continue;
            }

            var values = action.Params ?? [];
            foreach (var name in values.Keys.Where(k => spec.Params.All(p => p.Name != k)))
            {
                problem($"«{spec.Title}»: лишний параметр «{name}».");
            }

            foreach (var p in spec.Params)
            {
                if (!values.TryGetValue(p.Name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    if (p.Required)
                    {
                        problem($"«{spec.Title}»: заполните «{p.Title}».");
                    }

                    continue;
                }

                switch (p.Type)
                {
                    case "text" when value.ValueKind != JsonValueKind.String || value.GetString()!.Length is 0 or > 2000:
                        problem($"«{spec.Title}»: «{p.Title}» — текст до 2000 символов.");
                        break;
                    case "int" when value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var i) || i is < 0 or > 3650:
                        problem($"«{spec.Title}»: «{p.Title}» — число от 0 до 3650.");
                        break;
                    case "party" when value.ValueKind != JsonValueKind.String || value.GetString() is not ("supplier" or "client"):
                        problem($"«{spec.Title}»: «{p.Title}» — поставщик или клиент.");
                        break;
                    case "assignees":
                        List<WorkflowAssignee>? list = null;
                        try
                        {
                            list = value.Deserialize<List<WorkflowAssignee>>(WorkflowGraph.Json);
                        }
                        catch (JsonException)
                        {
                        }

                        if (list is null)
                        {
                            problem($"«{spec.Title}»: «{p.Title}» — список сотрудников.");
                        }
                        else
                        {
                            CheckAssignees(list, ctx, msg => problem($"«{spec.Title}»: {msg}"), p.Required);
                        }

                        break;
                }
            }
        }
    }
}
