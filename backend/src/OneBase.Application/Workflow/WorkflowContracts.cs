using System.Text.Json;

namespace OneBase.Application.Workflow;

// ---------- Процессы и версии ----------

public sealed record WorkflowVersionRow(
    Guid Id,
    int Number,
    string Status,
    string? Comment,
    string? Checksum,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    DateTimeOffset? PublishedAt,
    string? PublishedBy);

/// <summary>Процесс: опубликованная схема, черновик (если есть) и история версий.</summary>
public sealed record WorkflowDefinitionView(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    Guid? PublishedVersionId,
    int? PublishedNumber,
    JsonElement? Published,
    JsonElement? Draft,
    uint? DraftVersion,
    DateTimeOffset? DraftUpdatedAt,
    List<WorkflowVersionRow> Versions);

/// <summary>Черновик схемы. Version — версия черновика, которую видел пользователь (нет черновика — пусто).</summary>
public sealed record WorkflowDraftInput(JsonElement Graph, uint? Version = null);

/// <summary>Черновик сохранён (даже с ошибками схемы — их список); опубликовать можно только без ошибок.</summary>
public sealed record WorkflowDraftResult(Guid VersionId, uint Version, List<WorkflowProblem> Problems);

public sealed record WorkflowPublishInput(string? Comment, uint? Version = null);

/// <summary>Published=false — схема с ошибками, ничего не опубликовано (Problems).</summary>
public sealed record WorkflowPublishResult(bool Published, Guid? VersionId, int? Number, List<WorkflowProblem> Problems);

// ---------- Журнал настроек ----------

public sealed record WorkflowSettingChangeRow(
    long Id,
    string Entity,
    Guid? EntityId,
    string Action,
    string? Title,
    string? Actor,
    DateTimeOffset At,
    string? Comment,
    bool CanRestore,
    JsonElement? Before,
    JsonElement? After);
