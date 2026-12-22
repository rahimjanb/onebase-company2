namespace OneBase.Domain.Workflow;

/// <summary>Состояние версии процесса: черновик (один на процесс, правится), опубликована (не меняется), в архиве.</summary>
public enum WorkflowVersionStatus
{
    Draft,
    Published,
    Archived,
}

/// <summary>
/// Процесс движка OneBase (схема "workflow"): модуль (procurement — закупки; позже продажи, сервис, персонал), код, название. Схема процесса —
/// в версиях: черновик правится в конструкторе, публикация создаёт новую неизменяемую версию (номер 1, 2, …), её берут новые экземпляры.
/// Экземпляр закрепляет версию при старте — правка процесса не меняет запущенные.
/// </summary>
public class WorkflowDefinition
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Модуль: procurement.</summary>
    public required string Module { get; set; }

    /// <summary>Код — уникален в модуле (латиница, цифры, «_» и «-»).</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary>Текущая опубликованная версия — её получают новые экземпляры; null — процесс ещё не опубликован.</summary>
    public Guid? PublishedVersionId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public uint Version { get; set; }

    public List<WorkflowVersion> Versions { get; set; } = [];
}

/// <summary>Версия схемы процесса: граф JSON (узлы, связи, настройки узлов — модель и проверка в Application.Workflow).</summary>
public class WorkflowVersion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid DefinitionId { get; set; }
    public WorkflowDefinition Definition { get; set; } = null!;

    /// <summary>0 — черновик; опубликованные — 1, 2, … по порядку публикации.</summary>
    public int Number { get; set; }

    public WorkflowVersionStatus Status { get; set; }

    /// <summary>Схема: JSON WorkflowGraph.</summary>
    public required string Graph { get; set; }

    /// <summary>Комментарий публикации («что изменилось»).</summary>
    public string? Comment { get; set; }

    /// <summary>SHA-256 схемы при публикации — целостность опубликованной версии.</summary>
    public string? Checksum { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public Guid? PublishedById { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Правило автоматизации «ЕСЛИ → ТО»: событие-запуск, условие (JSON-дерево «И / ИЛИ» из полей каталога модуля, без кода), действия (коды
/// каталога с параметрами). DefinitionId — только для этого процесса; null — для всех процессов модуля.
/// </summary>
public class WorkflowRule
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Module { get; set; }
    public Guid? DefinitionId { get; set; }
    public required string Name { get; set; }

    /// <summary>Код события из каталога модуля (request.created, payment.due_soon, step.overdue, …).</summary>
    public required string Trigger { get; set; }

    /// <summary>JSON WorkflowCondition; null — без условия.</summary>
    public string? Condition { get; set; }

    /// <summary>JSON-список WorkflowAction.</summary>
    public required string Actions { get; set; }

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Уведомление по событию процесса: получатели (как исполнители этапов: сотрудник, роль, руководитель, поле, слот), заголовок и текст с
/// подстановками из каталога. Канал — уведомления OneBase (колокольчик и push на устройство). OffsetDays — для событий «срок приближается»:
/// за сколько дней до срока.
/// </summary>
public class WorkflowNotificationRule
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Module { get; set; }
    public Guid? DefinitionId { get; set; }
    public required string Name { get; set; }
    public required string Event { get; set; }

    /// <summary>JSON-список WorkflowAssignee.</summary>
    public required string Recipients { get; set; }

    public int? OffsetDays { get; set; }
    public required string Title { get; set; }
    public string? Body { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public uint Version { get; set; }
}

/// <summary>Нерабочий день (праздник, перенос): рабочие дни в сроках этапов и условиях оплаты — пн–пт без этих дат.</summary>
public class WorkflowHoliday
{
    public DateOnly Date { get; set; }
    public required string Name { get; set; }
}

/// <summary>
/// Журнал настроек движка и модулей: что изменили (сущность и её id), действие, снимки «до» и «после» (JSON), кто и когда. По снимку
/// настройку можно восстановить — восстановление тоже пишется сюда.
/// </summary>
public class WorkflowSettingChange
{
    public long Id { get; set; }
    public required string Module { get; set; }

    /// <summary>Вид настройки: type, payment_term, approval_rule, client_terms, document_type, rule, notification, holiday, workflow, supplier_terms.</summary>
    public required string Entity { get; set; }

    public Guid? EntityId { get; set; }

    /// <summary>created, updated, deleted, archived, restored, published, draft.</summary>
    public required string Action { get; set; }

    /// <summary>Подпись для журнала: название настройки на момент изменения.</summary>
    public string? Title { get; set; }

    public string? Before { get; set; }
    public string? After { get; set; }
    public Guid? ActorId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string? Comment { get; set; }
}
