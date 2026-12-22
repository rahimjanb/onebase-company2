using System.Text.Json;
using OneBase.Application.Workflow;

namespace OneBase.Application.Procurement.Setup;

/// <summary>
/// Кто настраивает закупки: процессы, типы, согласование, уведомления, автоматизация — procurement.workflow; условия оплаты, клиентов и
/// поставщиков — procurement.terms; виды документов и производственный календарь — procurement.settings. Смотреть настройки может любой из них.
/// </summary>
public sealed record ProcurementSetupContext(Guid UserId, IReadOnlySet<string> Permissions)
{
    public bool Workflow => Permissions.Contains(Security.Permissions.ProcurementWorkflow);
    public bool Terms => Permissions.Contains(Security.Permissions.ProcurementTerms);
    public bool Settings => Permissions.Contains(Security.Permissions.ProcurementSettings);
    public bool Reads => Workflow || Terms || Settings;
}

/// <summary>Правила склада типа закупки: проверять остаток, резервировать имеющееся, учитывать серийные номера, проверять качество при приёмке.</summary>
public sealed record ProcurementStockRules(bool CheckStock = true, bool Reserve = true, bool SerialNumbers = false, bool QualityCheck = false);

/// <summary>Снятие с архива или перевод в архив.</summary>
public sealed record ProcurementArchiveInput(bool Archived);

// ---------- Типы закупок ----------

/// <summary>Тип закупки. Version — версия строки, которую видел пользователь (защита от одновременной правки); при создании не нужна.</summary>
public sealed record ProcurementTypeInput(
    string Code,
    string Name,
    string? Description,
    string BaseKind,
    int SortOrder,
    List<string>? RequiredFields,
    Guid? SupplierTermId,
    Guid? ClientTermId,
    Guid? WarrantyClientTermId,
    bool WarrantyAllowed,
    ProcurementStockRules? StockRules,
    uint? Version = null);

public sealed record ProcurementTypeRow(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    string BaseKind,
    bool IsActive,
    DateTimeOffset? ArchivedAt,
    int SortOrder,
    Guid DefinitionId,
    int? PublishedNumber,
    bool HasDraft,
    List<string> RequiredFields,
    Guid? SupplierTermId,
    Guid? ClientTermId,
    Guid? WarrantyClientTermId,
    bool WarrantyAllowed,
    ProcurementStockRules StockRules,
    int Requests,
    DateTimeOffset? UpdatedAt,
    uint Version);

public sealed record ProcurementTypeCopyInput(string Code, string Name);

// ---------- Условия оплаты ----------

/// <summary>Часть оплаты: процент или сумма, от какого события считать (Base) и через сколько дней (OffsetDays, отрицательное — до события).</summary>
public sealed record ProcurementTermPartInput(decimal? Percent, decimal? Amount, string Base, int OffsetDays, string? Note = null);

public sealed record ProcurementTermInput(
    string Name,
    string Party,
    string? Currency,
    string DayKind,
    bool Individual,
    string? Note,
    List<ProcurementTermPartInput>? Parts,
    uint? Version = null);

public sealed record ProcurementTermRow(
    Guid Id,
    string Name,
    string Party,
    string? Currency,
    string DayKind,
    bool Individual,
    bool IsActive,
    string? Note,
    List<ProcurementTermPartInput> Parts,
    string Summary,
    int Uses,
    DateTimeOffset? UpdatedAt,
    uint Version);

// ---------- Правила согласования ----------

/// <summary>
/// Правило согласования: при каких условиях (тип, отдел, поставщик, сумма от и до) и кто согласует по уровням. Подходящее правило с
/// наименьшим приоритетом выбирается движком при запуске согласования.
/// </summary>
public sealed record ProcurementApprovalRuleInput(
    string Name,
    bool IsActive,
    int Priority,
    Guid? TypeId,
    Guid? DepartmentId,
    Guid? SupplierId,
    decimal? MinAmount,
    decimal? MaxAmount,
    List<WorkflowApprovalLevel>? Levels,
    uint? Version = null);

public sealed record ProcurementApprovalRuleRow(
    Guid Id,
    string Name,
    bool IsActive,
    int Priority,
    Guid? TypeId,
    Guid? DepartmentId,
    Guid? SupplierId,
    decimal? MinAmount,
    decimal? MaxAmount,
    List<WorkflowApprovalLevel> Levels,
    DateTimeOffset? UpdatedAt,
    uint Version);

// ---------- Условия клиента и поставщика ----------

/// <summary>
/// Условия клиента в закупках: предоплата (нужна ли, процент), можно ли без неё, гарантия без предоплаты, минимальная сумма, предел долга,
/// приоритет над правилами типа (Overrides), шаблон оплаты. Отсрочка платежа — поле клиента в CRM (PaymentTermDays), здесь не дублируется.
/// </summary>
public sealed record ProcurementClientTermsInput(
    bool? RequirePrepayment,
    decimal? PrepaymentPercent,
    bool AllowWithoutPrepayment,
    bool WarrantyWithoutPrepayment,
    decimal? MinOrderAmount,
    decimal? DebtLimit,
    bool Overrides,
    Guid? PaymentTermId,
    string? Note,
    uint? Version = null);

public sealed record ProcurementClientTermsView(
    Guid ClientId,
    string ClientName,
    int? PaymentTermDays,
    bool Exists,
    ProcurementClientTermsInput Terms,
    DateTimeOffset? UpdatedAt,
    uint Version);

/// <summary>
/// Условия поставщика: шаблон оплаты, валюта, минимальная сумма заказа, условия доставки, ответственный менеджер, договорённости. Seen —
/// когда карточку поставщика изменили в последний раз по данным пользователя (защита от одновременной правки).
/// </summary>
public sealed record ProcurementSupplierTermsInput(
    Guid? PaymentTermId,
    string? Currency,
    decimal? MinOrderAmount,
    string? DeliveryTerms,
    Guid? ManagerId,
    string? Agreements,
    DateTimeOffset? Seen = null);

public sealed record ProcurementSupplierTermsView(Guid SupplierId, string SupplierName, string? PaymentTermsNote, ProcurementSupplierTermsInput Terms, DateTimeOffset? UpdatedAt);

// ---------- Виды документов и календарь ----------

/// <summary>Вид документа. Seen — когда его изменили в последний раз по данным пользователя (при создании не нужно).</summary>
public sealed record ProcurementDocumentTypeInput(string Code, string Name, string? Formats, bool IsActive, int SortOrder, DateTimeOffset? Seen = null);

public sealed record ProcurementDocumentTypeRow(Guid Id, string Code, string Name, string Formats, bool IsActive, int SortOrder, bool System, DateTimeOffset? UpdatedAt);

public sealed record WorkflowHolidayRow(DateOnly Date, string Name);

public sealed record WorkflowHolidayInput(string Name);

// ---------- Автоматизация и уведомления ----------

/// <summary>Правило «ЕСЛИ → ТО»: событие-запуск, условие (необязательно), действия из каталога. TypeId — только для этого типа закупки.</summary>
public sealed record WorkflowRuleInput(
    string Name,
    Guid? TypeId,
    string Trigger,
    WorkflowCondition? Condition,
    List<WorkflowAction>? Actions,
    int SortOrder,
    bool IsActive,
    uint? Version = null);

public sealed record WorkflowRuleRow(
    Guid Id,
    string Name,
    Guid? TypeId,
    string Trigger,
    WorkflowCondition? Condition,
    List<WorkflowAction> Actions,
    int SortOrder,
    bool IsActive,
    DateTimeOffset? UpdatedAt,
    uint Version);

/// <summary>
/// Уведомление: событие, получатели (как исполнители этапа), сдвиг в днях (для сроков: за сколько дней до платежа, через сколько после
/// просрочки), заголовок и текст. Канал один — уведомление в OneBase и на устройство.
/// </summary>
public sealed record WorkflowNotificationRuleInput(
    string Name,
    Guid? TypeId,
    string Event,
    List<WorkflowAssignee>? Recipients,
    int? OffsetDays,
    string Title,
    string? Body,
    bool IsActive,
    uint? Version = null);

public sealed record WorkflowNotificationRuleRow(
    Guid Id,
    string Name,
    Guid? TypeId,
    string Event,
    List<WorkflowAssignee> Recipients,
    int? OffsetDays,
    string Title,
    string? Body,
    bool IsActive,
    DateTimeOffset? UpdatedAt,
    uint Version);

// ---------- Каталог для настроек ----------

public sealed record SetupOption(string Value, string Title);

/// <summary>
/// Всё, что нужно экранам настроек и конструктору: каталог движка (поля, события, действия, места), виды этапов и связей, способы
/// назначения, операторы по типу поля, обязательные поля типа, базовые виды, события начала отсчёта платежей, документы, роли, сотрудники,
/// отделы, права, типы и шаблоны оплаты.
/// </summary>
public sealed record ProcurementSetupCatalog(
    WorkflowCatalog Workflow,
    IReadOnlyList<WorkflowNodeKinds.Info> NodeKinds,
    IReadOnlyList<SetupOption> EdgeKinds,
    IReadOnlyList<SetupOption> AssigneeKinds,
    IReadOnlyList<WorkflowConditions.Operator> Operators,
    IReadOnlyDictionary<string, IReadOnlyList<string>> OperatorsByType,
    IReadOnlyList<SetupOption> RequiredFields,
    IReadOnlyList<SetupOption> BaseKinds,
    IReadOnlyList<SetupOption> PaymentBases,
    IReadOnlyList<SetupOption> DocumentTypes,
    IReadOnlyList<SetupOption> Roles,
    IReadOnlyList<SetupOption> Users,
    IReadOnlyList<SetupOption> Departments,
    IReadOnlyList<SetupOption> Permissions,
    IReadOnlyList<SetupOption> Types,
    IReadOnlyList<SetupOption> Terms,
    bool CanWorkflow,
    bool CanTerms,
    bool CanSettings);

/// <summary>Тип закупки для запчастей сервисных заявок: null — прежним путём (сразу в снабжение, без процесса).</summary>
public sealed record ProcurementServiceTypeView(Guid? TypeId, string? TypeName);

public sealed record ProcurementServiceTypeInput(Guid? TypeId);
