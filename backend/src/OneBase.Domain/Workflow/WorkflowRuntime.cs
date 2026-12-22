namespace OneBase.Domain.Workflow;

/// <summary>Экземпляр процесса: идёт, завершён, отменён, остановлен ошибкой (её текст — в Error, продолжить можно после исправления).</summary>
public enum WorkflowInstanceStatus
{
    Running,
    Completed,
    Cancelled,
    Error,
}

/// <summary>Этап экземпляра: идёт (ждёт человека, срок или событие), выполнен, пропущен, отклонён, возвращён, отменён.</summary>
public enum WorkflowStepStatus
{
    Active,
    Done,
    Skipped,
    Rejected,
    Returned,
    Cancelled,
}

/// <summary>Исполнитель этапа: работает, выполнил свою часть (или решил), снят (передал, переназначен, решение уже принято другим, этап закрыт).</summary>
public enum WorkflowAssignmentStatus
{
    Active,
    Done,
    Removed,
}

/// <summary>Решение согласующего.</summary>
public enum WorkflowDecisionKind
{
    Approved,
    Rejected,
    Returned,
}

/// <summary>Таймер: срок этапа (просрочка) или ожидание по времени.</summary>
public enum WorkflowTimerKind
{
    Due,
    Wait,
}

/// <summary>
/// Экземпляр процесса для предмета (заявка на закупку и т. п.). VersionId — закреплённая версия: экземпляр идёт по ней до конца, публикация
/// новой версии его не меняет. Data — данные процесса JSON (признаки хода, ответы развилок, итоги проверок склада). Один экземпляр на предмет.
/// </summary>
public class WorkflowInstance
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid DefinitionId { get; set; }
    public WorkflowDefinition? Definition { get; set; }
    public Guid VersionId { get; set; }
    public WorkflowVersion? PinnedVersion { get; set; }

    /// <summary>Модуль (procurement).</summary>
    public required string Module { get; set; }

    /// <summary>Предмет процесса (procurement.request).</summary>
    public required string Subject { get; set; }

    public Guid SubjectId { get; set; }
    public WorkflowInstanceStatus Status { get; set; } = WorkflowInstanceStatus.Running;
    public string Data { get; set; } = "{}";

    /// <summary>Почему процесс остановился (статус Error): текст для того, кто настраивает процесс.</summary>
    public string? Error { get; set; }

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? StartedById { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }
}

/// <summary>
/// Пройденный или текущий этап экземпляра: узел схемы (ключ, тип, название на момент входа), статус, срок, итог (по какой связи ушли), кто и
/// когда закрыл. Seq — порядок входа (этап мог повториться после возврата). Согласование: Data — закреплённые при входе уровни, Level —
/// текущий уровень.
/// </summary>
public class WorkflowStep
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid InstanceId { get; set; }
    public WorkflowInstance? Instance { get; set; }
    public int Seq { get; set; }
    public required string NodeKey { get; set; }
    public required string Kind { get; set; }
    public required string Name { get; set; }
    public WorkflowStepStatus Status { get; set; } = WorkflowStepStatus.Active;

    /// <summary>Выход, по которому ушли: next, yes, no, approved, rejected, returned, return (возврат на этап), skip.</summary>
    public string? Outcome { get; set; }

    public DateTimeOffset EnteredAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DueAt { get; set; }

    /// <summary>Ожидание по времени или дате: до какого момента ждать.</summary>
    public DateTimeOffset? WaitUntil { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }
    public Guid? FinishedById { get; set; }
    public string? Comment { get; set; }
    public int Level { get; set; }
    public string? Data { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Исполнитель (согласующий) этапа: сотрудник, роль в этапе (main, co, backup), уровень согласования, статус, задача в «Задачах», от кого
/// передан (переназначение, передача, работа отключённого сотрудника).
/// </summary>
public class WorkflowAssignment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StepId { get; set; }
    public WorkflowStep? Step { get; set; }
    public Guid InstanceId { get; set; }
    public Guid UserId { get; set; }
    public required string Role { get; set; }
    public int Level { get; set; }
    public WorkflowAssignmentStatus Status { get; set; } = WorkflowAssignmentStatus.Active;
    public Guid? TaskId { get; set; }
    public Guid? ReassignedFromId { get; set; }
    public Guid? AssignedById { get; set; }
    public DateTimeOffset AssignedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ClosedAt { get; set; }
    public string? Comment { get; set; }
    public uint Version { get; set; }
}

/// <summary>Решение согласования: этап, уровень, кто, что решил, комментарий, сумма на момент решения.</summary>
public class WorkflowDecision
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid InstanceId { get; set; }
    public Guid StepId { get; set; }
    public WorkflowStep? Step { get; set; }
    public int Level { get; set; }
    public Guid UserId { get; set; }
    public WorkflowDecisionKind Decision { get; set; }
    public string? Comment { get; set; }
    public decimal? Amount { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Журнал процесса: кто (сотрудник или система), что произошло, на каком узле, текст и данные.</summary>
public class WorkflowEvent
{
    public long Id { get; set; }
    public Guid InstanceId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public Guid? ActorId { get; set; }

    /// <summary>user, system.</summary>
    public required string ActorKind { get; set; }

    /// <summary>Код события: process.started, step.entered, step.completed, approval.approved …</summary>
    public required string Kind { get; set; }

    public string? NodeKey { get; set; }
    public required string Text { get; set; }
    public string? Data { get; set; }
}

/// <summary>Таймер: когда сработать и что сделать; FiredAt ставится один раз (повторный проход его не выполнит).</summary>
public class WorkflowTimer
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid InstanceId { get; set; }
    public Guid StepId { get; set; }
    public WorkflowTimerKind Kind { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? FiredAt { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Что уже сделано по правилу (уведомлению или правилу «ЕСЛИ → ТО») для процесса: правило, процесс, ключ повода (событие, платёж и его
/// дата, заказ …). Уникальность (правило, процесс, ключ) — повторный проход фонового обработчика не отправит и не выполнит второй раз.
/// </summary>
public class WorkflowAutomationLog
{
    public long Id { get; set; }
    public Guid InstanceId { get; set; }
    public Guid RuleId { get; set; }

    /// <summary>notification или rule.</summary>
    public required string RuleKind { get; set; }

    public required string Key { get; set; }

    /// <summary>Итог для журнала: кому ушло, что выполнено.</summary>
    public string? Text { get; set; }

    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}
