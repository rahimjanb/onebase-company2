using System.Text.Json;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Workflow;

/// <summary>Исполнитель этапа в карточке: кто, активен ли сотрудник, роль в этапе, уровень, статус, от кого передан, задача в «Задачах».</summary>
public sealed record WorkflowAssigneeView(
    Guid Id,
    Guid UserId,
    string Name,
    bool UserActive,
    string Role,
    int Level,
    WorkflowAssignmentStatus Status,
    string? ReassignedFromName,
    DateTimeOffset AssignedAt,
    DateTimeOffset? ClosedAt,
    string? Comment,
    Guid? TaskId);

/// <summary>Этап в ходе процесса: узел, статус, итог, срок (просрочен ли), ожидание, кто закрыл, уровни согласования и исполнители.</summary>
public sealed record WorkflowStepView(
    Guid Id,
    int Seq,
    string NodeKey,
    string Kind,
    string Name,
    WorkflowStepStatus Status,
    string? Outcome,
    DateTimeOffset EnteredAt,
    DateTimeOffset? DueAt,
    bool Overdue,
    DateTimeOffset? WaitUntil,
    DateTimeOffset? FinishedAt,
    string? FinishedByName,
    string? Comment,
    int Level,
    int Levels,
    string? Rule,
    IReadOnlyList<WorkflowAssigneeView> Assignees);

public sealed record WorkflowDecisionView(Guid Id, Guid StepId, string StepName, int Level, string UserName, WorkflowDecisionKind Decision, string? Comment, decimal? Amount,
    DateTimeOffset At);

public sealed record WorkflowEventView(long Id, DateTimeOffset At, string ActorName, string Kind, string? NodeKey, string Text);

public sealed record WorkflowReturnTarget(string Key, string Name);

/// <summary>
/// Что может сделать смотрящий на текущем этапе: выполнить (или отметить свою часть — PartOnly), ответить да/нет (Question), решить
/// согласование (вернуть — Return), вернуть на этап из настройки, пропустить, передать этап, назначать исполнителей, отменить, продолжить
/// после ошибки.
/// </summary>
public sealed record WorkflowAbilities(
    bool Complete,
    bool PartOnly,
    string? Question,
    bool Decide,
    bool Return,
    IReadOnlyList<WorkflowReturnTarget> ReturnTo,
    bool Skip,
    bool Delegate,
    bool Assign,
    bool Cancel,
    bool Resume,
    IReadOnlyList<string> MissingDocuments);

/// <summary>
/// Процесс предмета: определение, закреплённая версия (и текущая опубликованная — если процесс уже изменили), статус, ошибка, этапы,
/// решения, журнал, схема закреплённой версии (для отрисовки), что может смотрящий; Version — для одновременной работы (409).
/// </summary>
public sealed record WorkflowInstanceView(
    Guid Id,
    Guid DefinitionId,
    string DefinitionName,
    Guid VersionId,
    int VersionNumber,
    int? PublishedNumber,
    WorkflowInstanceStatus Status,
    string? Error,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    Guid? CurrentStepId,
    IReadOnlyList<WorkflowStepView> Steps,
    IReadOnlyList<WorkflowDecisionView> Decisions,
    IReadOnlyList<WorkflowEventView> Events,
    IReadOnlyList<string> Responsible,
    WorkflowAbilities Can,
    JsonElement Graph,
    uint Version);

/// <summary>Строка ленты «Мои этапы»: назначение, этап, предмет и ссылка, роль, срок и просрочка.</summary>
public sealed record WorkflowMyStep(
    Guid AssignmentId,
    Guid StepId,
    Guid InstanceId,
    Guid SubjectId,
    string SubjectTitle,
    string Link,
    string StepName,
    string Kind,
    string Role,
    int Level,
    DateTimeOffset EnteredAt,
    DateTimeOffset? DueAt,
    bool Overdue);

/// <summary>Работа отключённого сотрудника: активное назначение на этапе идущего процесса.</summary>
public sealed record WorkflowInactiveWork(
    Guid AssignmentId,
    Guid UserId,
    string UserName,
    Guid SubjectId,
    string SubjectTitle,
    string Link,
    string StepName,
    string Kind,
    DateTimeOffset AssignedAt);

/// <summary>Этап без исполнителя (никто не подошёл): назначить вручную.</summary>
public sealed record WorkflowUnassignedStep(Guid StepId, Guid InstanceId, Guid SubjectId, string SubjectTitle, string Link, string StepName, string Kind, DateTimeOffset EnteredAt);

public sealed record WorkflowCompleteInput(string? Comment = null, bool? Answer = null, uint? Version = null);

public sealed record WorkflowDecisionInput(WorkflowDecisionKind Decision, string? Comment = null, uint? Version = null);

public sealed record WorkflowReturnInput(string Target, string? Comment = null, uint? Version = null);

public sealed record WorkflowSkipInput(string? Comment = null, uint? Version = null);

public sealed record WorkflowReassignInput(Guid UserId, string? Comment = null);

public sealed record WorkflowAddAssigneeInput(Guid UserId, string Role = WorkflowAssigneeRoles.Co);

public sealed record WorkflowReassignUserInput(Guid FromUserId, Guid ToUserId);

public sealed record WorkflowCancelInput(string? Comment = null, uint? Version = null);

/// <summary>Проход фонового обработчика: сработавшие таймеры, проверенные ожидания, продвинутые процессы, ошибки.</summary>
public sealed record WorkflowTickResult(int Timers, int Checked, int Advanced, int Failed);
