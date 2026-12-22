using System.Text.Json;
using System.Text.Json.Serialization;

namespace OneBase.Application.Workflow;

/// <summary>Типы узлов схемы процесса.</summary>
public static class WorkflowNodeKinds
{
    public const string Start = "start";
    public const string Task = "task";
    public const string Check = "check";
    public const string Approval = "approval";
    public const string Condition = "condition";
    public const string Wait = "wait";
    public const string Payment = "payment";
    public const string Document = "document";
    public const string Notify = "notify";
    public const string Action = "action";
    public const string End = "end";
    public const string Cancel = "cancel";

    public sealed record Info(string Kind, string Title, string Description, IReadOnlyList<string> Exits, bool Blocking);

    /// <summary>
    /// Каталог узлов: подпись, что делает, какие выходы (связи) у него обязательны, ждёт ли он человека, срок или событие (Blocking) — петля
    /// только из неждущих узлов зациклила бы процесс, такая схема не публикуется.
    /// </summary>
    public static readonly IReadOnlyList<Info> All =
    [
        new(Start, "Начало", "Начало процесса: заявка создана.", [WorkflowEdgeKinds.Next], false),
        new(Task, "Рабочий этап", "Работа исполнителей: срок, документы, подтверждение выполнения, автоматические действия.", [WorkflowEdgeKinds.Next], true),
        new(Check, "Проверка", "Исполнитель проверяет и отвечает «Да» или «Нет».", [WorkflowEdgeKinds.Yes, WorkflowEdgeKinds.No], true),
        new(Approval, "Согласование", "Согласующие по правилам или по уровням этапа: согласовать, отклонить, вернуть на доработку.",
            [WorkflowEdgeKinds.Approved, WorkflowEdgeKinds.Rejected], true),
        new(Condition, "Развилка «Да / Нет»", "Автоматически по условию: суммы, даты, признаки, статусы.", [WorkflowEdgeKinds.Yes, WorkflowEdgeKinds.No], false),
        new(Wait, "Ожидание", "Ждать событие, срок или дату.", [WorkflowEdgeKinds.Next], true),
        new(Payment, "Оплата", "Создать график платежей по условиям оплаты и при необходимости ждать оплаты.", [WorkflowEdgeKinds.Next], true),
        new(Document, "Получение документа", "Ждать, пока приложат документы нужного вида.", [WorkflowEdgeKinds.Next], true),
        new(Notify, "Уведомление", "Отправить уведомление в OneBase и на устройство.", [WorkflowEdgeKinds.Next], false),
        new(Action, "Автоматическое действие", "Действия из каталога: резерв, задача, график платежей и другие.", [WorkflowEdgeKinds.Next], false),
        new(End, "Завершение", "Процесс завершён.", [], true),
        new(Cancel, "Отмена процесса", "Процесс отменён.", [], true),
    ];

    public static Info? Find(string? kind) => All.FirstOrDefault(k => k.Kind == kind);
}

/// <summary>Виды связей: обычная, «да» / «нет» (проверка и развилка), итоги согласования.</summary>
public static class WorkflowEdgeKinds
{
    public const string Next = "next";
    public const string Yes = "yes";
    public const string No = "no";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Returned = "returned";

    public static readonly IReadOnlyList<string> All = [Next, Yes, No, Approved, Rejected, Returned];

    public static string Title(string kind) => kind switch
    {
        Yes => "Да",
        No => "Нет",
        Approved => "Согласовано",
        Rejected => "Отклонено",
        Returned => "На доработку",
        _ => "Далее",
    };
}

/// <summary>Как назначается исполнитель или согласующий.</summary>
public static class WorkflowAssigneeKinds
{
    /// <summary>Конкретный сотрудник (UserId).</summary>
    public const string User = "user";

    /// <summary>Все сотрудники с ролью (RoleId).</summary>
    public const string Role = "role";

    /// <summary>Руководитель отдела автора заявки.</summary>
    public const string DepartmentHead = "department_head";

    /// <summary>Сотрудники с правом (Permission).</summary>
    public const string Permission = "permission";

    /// <summary>Динамически — сотрудник из поля предмета (Field: автор, ответственный за заказ, менеджер клиента …).</summary>
    public const string Field = "field";

    /// <summary>Место из настроек модуля (Slot: директор, финансист …): выбранный сотрудник, а пока не выбран — по роли.</summary>
    public const string Slot = "slot";

    /// <summary>Автор заявки.</summary>
    public const string Initiator = "initiator";

    public static readonly IReadOnlyList<string> All = [User, Role, DepartmentHead, Permission, Field, Slot, Initiator];
}

/// <summary>Роль исполнителя в этапе: главный, соисполнитель, резервный (получает этап, если главный отключён или не назначен).</summary>
public static class WorkflowAssigneeRoles
{
    public const string Main = "main";
    public const string Co = "co";
    public const string Backup = "backup";

    public static readonly IReadOnlyList<string> All = [Main, Co, Backup];
}

public sealed record WorkflowAssignee(
    string Kind,
    Guid? UserId = null,
    Guid? RoleId = null,
    string? Permission = null,
    string? Field = null,
    string? Slot = null,
    string Role = WorkflowAssigneeRoles.Main);

public sealed record WorkflowDocumentRequirement(string Type, bool Required = true);

public sealed record WorkflowAction(string Code, Dictionary<string, JsonElement>? Params = null);

/// <summary>Уровень согласования: согласующие и «любой из» (any) или «все» (all).</summary>
public sealed record WorkflowApprovalLevel(List<WorkflowAssignee> Approvers, string Mode = "any");

/// <summary>
/// Согласование: rules — уровни из правил согласования модуля (тип, сумма, отдел, поставщик), закрепляются при входе в этап; levels — уровни
/// заданы в самом этапе.
/// </summary>
public sealed record WorkflowApproval(string Source = "rules", List<WorkflowApprovalLevel>? Levels = null);

/// <summary>Ожидание: событие (Event), срок от входа (Days/Hours) или дата из поля предмета со сдвигом (Field, OffsetDays) — ровно одно.</summary>
public sealed record WorkflowWait(string? Event = null, int? Days = null, int? Hours = null, string? Field = null, int OffsetDays = 0, bool BusinessDays = false);

/// <summary>Оплата: чей график (supplier, client) и ждать ли оплаты: none — нет, first — первого платежа, all — всех.</summary>
public sealed record WorkflowPayment(string Party, string Await = "none");

public sealed record WorkflowNotify(List<WorkflowAssignee> Recipients, string Title, string? Body = null);

/// <summary>Узел схемы. Какие поля нужны — по Kind (проверяет WorkflowGraphCheck); X, Y — место на холсте конструктора.</summary>
public sealed record WorkflowNode
{
    public required string Key { get; init; }
    public required string Kind { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }
    public double X { get; init; }
    public double Y { get; init; }

    /// <summary>Исполнители (рабочий этап, проверка).</summary>
    public List<WorkflowAssignee>? Assignees { get; init; }

    public int? DueDays { get; init; }
    public int? DueHours { get; init; }
    public bool BusinessDays { get; init; }

    /// <summary>Этап можно пропустить (необязательный).</summary>
    public bool Optional { get; init; }

    /// <summary>Исполнитель может передать этап другому сотруднику.</summary>
    public bool CanDelegate { get; init; }

    /// <summary>Выполнение подтверждает главный исполнитель (соисполнители отмечают свою часть).</summary>
    public bool Confirm { get; init; }

    public List<WorkflowDocumentRequirement>? Documents { get; init; }
    public List<WorkflowAction>? OnEnter { get; init; }
    public List<WorkflowAction>? OnComplete { get; init; }

    /// <summary>На какие этапы можно вернуть с этого (рабочий этап, проверка, согласование).</summary>
    public List<string>? ReturnTo { get; init; }

    public WorkflowApproval? Approval { get; init; }
    public WorkflowCondition? Condition { get; init; }

    /// <summary>Вопрос проверки («Документы в порядке?»).</summary>
    public string? Question { get; init; }

    public WorkflowWait? Wait { get; init; }
    public WorkflowPayment? Payment { get; init; }
    public WorkflowNotify? Notify { get; init; }

    /// <summary>Действия узла «Автоматическое действие».</summary>
    public List<WorkflowAction>? Actions { get; init; }
}

public sealed record WorkflowEdge(string Key, string From, string To, string Kind = WorkflowEdgeKinds.Next, string? Label = null);

/// <summary>Схема процесса: узлы и связи. Хранится JSON в workflow.Versions.Graph.</summary>
public sealed record WorkflowGraph(List<WorkflowNode> Nodes, List<WorkflowEdge> Edges)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    /// <summary>Разбор JSON схемы; ошибка — текстом (неверный JSON, нет узлов или связей).</summary>
    public static (WorkflowGraph? Graph, string? Error) Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, "Схема процесса пуста.");
        }

        try
        {
            var graph = JsonSerializer.Deserialize<WorkflowGraph>(json, Json);
            return graph is null ? (null, "Схема процесса пуста.") : (graph with { Nodes = graph.Nodes ?? [], Edges = graph.Edges ?? [] }, null);
        }
        catch (JsonException e)
        {
            return (null, "Схема процесса не читается: " + e.Message);
        }
    }

    public WorkflowNode? Node(string key) => Nodes.FirstOrDefault(n => n.Key == key);

    public IEnumerable<WorkflowEdge> From(string key) => Edges.Where(e => e.From == key);
}
