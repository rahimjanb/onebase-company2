using System.Text.Json;
using System.Text.Json.Nodes;
using OneBase.Domain.Work;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Workflow;

/// <summary>Кто действует: сотрудник (Manages — может назначать и переназначать исполнителей модуля) или система (таймеры, ожидания).</summary>
public sealed record WorkflowActor(Guid? UserId, bool Manages = false)
{
    public static readonly WorkflowActor System = new(null, true);

    public bool IsSystem => UserId is null;
}

/// <summary>Согласование по правилам модуля: какое правило подошло и его уровни (закрепляются в этапе при входе).</summary>
public sealed record WorkflowApprovalPlan(string Rule, IReadOnlyList<WorkflowApprovalLevel> Levels);

/// <summary>Состояние оплаты для узла «Оплата»: есть ли строки графика и оплачено ли нужное; Text — для журнала.</summary>
public sealed record WorkflowPaymentState(bool Satisfied, string Text);

/// <summary>
/// Предмет процесса (заявка на закупку и т. п.): то, что движок не знает сам. Поля для условий, кто стоит за слотами и руководителем отдела,
/// выполнение действий из каталога, наступление событий, оплаты и документы, правила согласования, перенос хода процесса в сам предмет
/// (статус заявки). Методы вызываются внутри операции движка; изменения сохраняет вызывающий вместе с ходом процесса.
/// </summary>
public interface IWorkflowSubject
{
    string Subject { get; }
    string Module { get; }
    WorkflowCatalog Catalog { get; }

    /// <summary>Вид уведомления «ждёт вашего действия» и «изменился ход вашего предмета».</summary>
    UserNotificationKind ActionKind { get; }

    UserNotificationKind StatusKind { get; }

    /// <summary>Загрузить предмет для операции (run.State). Нет предмета — FieldNotFoundException.</summary>
    Task LoadAsync(WorkflowRun run, CancellationToken ct);

    /// <summary>Значение поля из каталога: decimal, bool, string, Guid, DateOnly или null (пусто, неизвестно).</summary>
    Task<object?> FieldAsync(WorkflowRun run, string field, CancellationToken ct);

    Task<decimal?> AmountAsync(WorkflowRun run, CancellationToken ct);

    Task<Guid?> InitiatorAsync(WorkflowRun run, CancellationToken ct);

    Task<IReadOnlyList<Guid>> DepartmentHeadsAsync(WorkflowRun run, CancellationToken ct);

    Task<IReadOnlyList<Guid>> SlotAsync(WorkflowRun run, string slot, CancellationToken ct);

    /// <summary>Кто назначает исполнителей вручную (этап без исполнителя, работа отключённых).</summary>
    Task<IReadOnlyList<Guid>> AssignersAsync(CancellationToken ct);

    /// <summary>Отдел для задачи в «Задачах», если у исполнителя отдела нет; null — задачу не создавать.</summary>
    Task<Guid?> TaskDepartmentAsync(WorkflowRun run, CancellationToken ct);

    /// <summary>Выполнить действие каталога. Возвращает текст для журнала (null — нечего записать).</summary>
    Task<string?> ActAsync(WorkflowRun run, WorkflowStep step, WorkflowAction action, CancellationToken ct);

    /// <summary>Наступило ли событие каталога (для узла «Ожидание»): по состоянию предмета.</summary>
    Task<bool> HappenedAsync(WorkflowRun run, string @event, CancellationToken ct);

    /// <summary>Узел «Оплата»: entering — при входе (создать график, если предмет умеет); ответ — выполнено ли условие ожидания.</summary>
    Task<WorkflowPaymentState> PaymentAsync(WorkflowRun run, WorkflowStep step, WorkflowPayment payment, bool entering, CancellationToken ct);

    /// <summary>Каких видов документов (кодов) из списка ещё нет у предмета.</summary>
    Task<IReadOnlyList<string>> MissingDocumentsAsync(WorkflowRun run, IReadOnlyList<string> types, CancellationToken ct);

    /// <summary>Подходящее правило согласования модуля; null — ни одно не подошло.</summary>
    Task<WorkflowApprovalPlan?> ApprovalPlanAsync(WorkflowRun run, CancellationToken ct);

    /// <summary>Перенести ход процесса в предмет (статус заявки, резерв при отмене). Вызывается в конце каждой операции движка.</summary>
    Task SyncAsync(WorkflowRun run, CancellationToken ct);

    string Link(Guid subjectId);

    /// <summary>Названия предметов для лент («Заявка ЗК-2026-00012 — Подшипники»).</summary>
    Task<Dictionary<Guid, string>> TitlesAsync(IReadOnlyCollection<Guid> subjectIds, CancellationToken ct);
}

/// <summary>
/// Одна операция движка над экземпляром: экземпляр, закреплённая схема, предмет, кто действует, данные процесса (Data), текущий этап, счётчик
/// автоматических переходов (защита от петли), состояние предмета (State — его загружает предмет).
/// </summary>
public sealed class WorkflowRun
{
    public required WorkflowInstance Instance { get; init; }
    public required WorkflowGraph Graph { get; init; }
    public required IWorkflowSubject Subject { get; init; }
    public required WorkflowActor Actor { get; init; }
    public required JsonObject Data { get; init; }

    /// <summary>Номер закреплённой версии (для журнала и карточки).</summary>
    public int VersionNumber { get; init; }

    public object? State { get; set; }

    /// <summary>Текущий этап (ждёт человека, срок или событие); null — процесс завершён или ещё не дошёл до этапа.</summary>
    public WorkflowStep? Current { get; set; }

    public int Hops { get; set; }

    /// <summary>Номер последнего этапа экземпляра (новый этап получает следующий).</summary>
    public int Seq { get; set; }

    /// <summary>Название предмета для уведомлений и задач (кэш на операцию).</summary>
    public string? Title { get; set; }

    /// <summary>Операцию выполняет правило модуля (название): события журнала помечаются им, правила на них не срабатывают.</summary>
    public string? Rule { get; set; }

    /// <summary>Последний, кто согласовал (для «утверждена кем»).</summary>
    public Guid? LastApproverId { get; set; }

    /// <summary>Решение последнего согласования в этой операции — отказ (для статуса «Отклонена» при отмене).</summary>
    public bool Rejected { get; set; }

    public DateTimeOffset Now { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Кто стоит за списком исполнителей (действующие сотрудники) — для действий предмета; задаёт движок.</summary>
    public Func<IReadOnlyList<WorkflowAssignee>, CancellationToken, Task<IReadOnlyList<Guid>>>? Resolve { get; set; }

    public bool Flag(string key) => Data[key]?.GetValueKind() == JsonValueKind.True;

    public void SetFlag(string key, bool value) => Data[key] = value;

    public void Save() => Instance.Data = Data.ToJsonString();

    public static JsonObject ParseData(string? json)
    {
        try
        {
            return JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>Ключи данных процесса, которые ведёт движок.</summary>
public static class WorkflowData
{
    /// <summary>Узел, на который вернули на доработку: пока он не выполнен, процесс «на доработке».</summary>
    public const string ReturnedTo = "returnedTo";

    /// <summary>Ответственные по процессу (действие «Назначить ответственного»).</summary>
    public const string Responsible = "responsible";

    /// <summary>Согласование пройдено (последнее согласование — «согласовано»).</summary>
    public const string Approved = "approved";

    /// <summary>Возвращено на доработку и ещё не согласовано снова.</summary>
    public const string Returned = "returned";

    /// <summary>Последнее решение согласования — отказ.</summary>
    public const string Rejected = "rejected";
}

/// <summary>Закреплённое в этапе согласования: правило (если по правилам) и уровни.</summary>
public sealed record WorkflowApprovalData(string? Rule, List<WorkflowApprovalLevel> Levels)
{
    public static WorkflowApprovalData Of(WorkflowStep step)
    {
        if (string.IsNullOrWhiteSpace(step.Data))
        {
            return new WorkflowApprovalData(null, []);
        }

        try
        {
            var data = JsonSerializer.Deserialize<WorkflowApprovalData>(step.Data, WorkflowGraph.Json);
            return data is null ? new WorkflowApprovalData(null, []) : data with { Levels = data.Levels ?? [] };
        }
        catch (JsonException)
        {
            return new WorkflowApprovalData(null, []);
        }
    }

    /// <summary>Текущий уровень этапа; null — уровней нет (согласующего назначили вручную).</summary>
    public WorkflowApprovalLevel? Level(int index) => index >= 0 && index < Levels.Count ? Levels[index] : null;
}

/// <summary>
/// Периодическая работа модуля для фонового обработчика процессов (раз в минуту после таймеров движка): досоздать график платежей,
/// уведомления о сроках, правила «ЕСЛИ → ТО» по событиям вне движка. Сохраняет сама; повтор прохода ничего не дублирует.
/// </summary>
public interface IWorkflowTick
{
    string Name { get; }

    /// <summary>Сколько сделано за проход (для журнала).</summary>
    Task<int> TickAsync(CancellationToken ct);
}
