namespace OneBase.Application.Crm;

/// <summary>Кто работает с CRM: пользователь и право руководителя (crm.manage — все клиенты и сделки, смена менеджера, справочники, удаление).</summary>
public sealed record CrmContext(Guid UserId, bool Manages);

public sealed record CrmRef(Guid Id, string Name);

/// <summary>Сумма в валюте: суммы сделок в разных валютах не складываются между собой.</summary>
public sealed record CrmMoney(string Currency, decimal Amount);

// ---------- Справочники ----------

public sealed record CrmDictionaryRow(Guid Id, string Kind, string Name, int SortOrder, bool IsActive, int Used);

public sealed record CrmDictionaryInput(string? Kind, string? Name, int SortOrder = 0, bool IsActive = true);

/// <summary>Данные для форм CRM: справочники (с отключёнными — для показа уже выбранных), менеджеры, этапы, валюты.</summary>
public sealed record CrmFormData(
    IReadOnlyList<CrmDictionaryRow> Dictionary,
    IReadOnlyList<CrmRef> Managers,
    IReadOnlyList<CrmStageInfo> Stages,
    IReadOnlyList<string> Currencies,
    bool Manages,
    Guid UserId);

public sealed record CrmStageInfo(string Stage, int Probability, bool Open, bool Won);

public sealed record CrmSeedResult(int Added);

// ---------- Клиенты ----------

public sealed record CrmClientSearch(
    string? Search = null,
    string? Status = null,
    Guid? ManagerId = null,
    Guid? SegmentId = null,
    Guid? RegionId = null,
    Guid? DirectionId = null,
    bool Mine = false,
    bool Archived = false,
    string? Sort = null,
    bool Desc = false,
    int Page = 1,
    int PageSize = 50);

public sealed record CrmClientRow(
    Guid Id,
    string Name,
    string? LegalName,
    string? Inn,
    string Status,
    CrmRef? Segment,
    CrmRef? Region,
    CrmRef? Manager,
    IReadOnlyList<string> Directions,
    string? Phone,
    int OpenDeals,
    int Equipment,
    DateOnly? LastActivity,
    string? NextStep,
    DateOnly? NextStepDue,
    bool Overdue,
    bool Archived);

public sealed record CrmClientInput(
    string? Name,
    string? LegalName,
    string? Inn,
    string? Status,
    Guid? SegmentId,
    Guid? RegionId,
    Guid? SourceId,
    Guid? ManagerId,
    string? Phone,
    string? Email,
    string? Address,
    string? Website,
    string? ClipSupplier,
    string? ClipSizes,
    string? Notes,
    IReadOnlyList<Guid>? DirectionIds);

public sealed record CrmContactRow(Guid Id, string Name, string? Position, string? Phone, string? Email, string? Notes, bool IsPrimary);

public sealed record CrmContactInput(string? Name, string? Position, string? Phone, string? Email, string? Notes, bool IsPrimary = false);

public sealed record CrmClientCard(
    Guid Id,
    string Name,
    string? LegalName,
    string? Inn,
    string Status,
    CrmRef? Segment,
    CrmRef? Region,
    CrmRef? Source,
    CrmRef? Manager,
    string? Phone,
    string? Email,
    string? Address,
    string? Website,
    string? ClipSupplier,
    string? ClipSizes,
    string? Notes,
    IReadOnlyList<CrmRef> Directions,
    bool Archived,
    DateTimeOffset CreatedAt,
    bool CanEdit,
    IReadOnlyList<CrmContactRow> Contacts,
    IReadOnlyList<CrmEquipmentRow> Equipment,
    IReadOnlyList<CrmDealRow> Deals,
    IReadOnlyList<CrmActivityRow> Activities);

// ---------- Сделки ----------

/// <summary>Stage: "open" — открытые, "won" — выигранные (договор и дальше), "lost", "closed", "board" — для воронки, или код этапа.</summary>
public sealed record CrmDealSearch(
    string? Search = null,
    string? Stage = null,
    Guid? ManagerId = null,
    Guid? DirectionId = null,
    Guid? ClientId = null,
    bool Mine = false,
    int? Year = null,
    string? Sort = null,
    bool Desc = false,
    int Page = 1,
    int PageSize = 100);

public sealed record CrmDealRow(
    Guid Id,
    string Title,
    CrmRef Client,
    string Stage,
    int Probability,
    decimal Amount,
    string Currency,
    decimal? Commission,
    CrmRef? Direction,
    CrmRef? Manufacturer,
    CrmRef? Manager,
    DateOnly? ExpectedCloseDate,
    DateOnly? ContractDate,
    DateOnly? RevenueMonth,
    string? NextStep,
    DateOnly? NextStepDue,
    bool Overdue,
    DateTimeOffset? UpdatedAt);

public sealed record CrmDealInput(
    Guid? ClientId,
    string? Title,
    Guid? DirectionId,
    Guid? ManufacturerId,
    string? Stage,
    int? Probability,
    decimal? Amount,
    string? Currency,
    decimal? CommissionPercent,
    decimal? ExchangeRate,
    Guid? ManagerId,
    DateOnly? ExpectedCloseDate,
    DateOnly? ContractDate,
    string? ContractNumber,
    DateOnly? PrepaymentDate,
    DateOnly? ShipmentDate,
    DateOnly? InstallationDate,
    DateOnly? RevenueMonth,
    Guid? LossReasonId,
    string? LossComment,
    string? Notes);

public sealed record CrmStageInput(string? Stage, Guid? LossReasonId = null, string? LossComment = null);

public sealed record CrmPaymentRow(Guid Id, DateOnly DueDate, decimal Amount, DateOnly? PaidOn, decimal? PaidAmount, string? Note, bool Overdue);

public sealed record CrmPaymentInput(DateOnly? DueDate, decimal? Amount, DateOnly? PaidOn, decimal? PaidAmount, string? Note);

public sealed record CrmDealCard(
    Guid Id,
    string Title,
    CrmRef Client,
    string Stage,
    int Probability,
    decimal Amount,
    string Currency,
    decimal? CommissionPercent,
    decimal? Commission,
    decimal? ExchangeRate,
    CrmRef? Direction,
    CrmRef? Manufacturer,
    CrmRef? Manager,
    DateOnly? ExpectedCloseDate,
    DateOnly? ContractDate,
    string? ContractNumber,
    DateOnly? PrepaymentDate,
    DateOnly? ShipmentDate,
    DateOnly? InstallationDate,
    DateOnly? RevenueMonth,
    CrmRef? LossReason,
    string? LossComment,
    string? Notes,
    DateOnly? ClosedOn,
    DateTimeOffset CreatedAt,
    bool CanEdit,
    decimal Scheduled,
    decimal Paid,
    IReadOnlyList<CrmPaymentRow> Payments,
    IReadOnlyList<CrmActivityRow> Activities,
    IReadOnlyList<CrmEquipmentRow> Equipment);

// ---------- История ----------

/// <summary>View: "overdue" — просроченные шаги, "today", "week" — на 7 дней вперёд, "steps" — все невыполненные шаги, "all" — вся история.</summary>
public sealed record CrmActivitySearch(string? View = null, bool Mine = true, Guid? ManagerId = null, Guid? ClientId = null, int Page = 1, int PageSize = 100);

public sealed record CrmActivityRow(
    Guid Id,
    string Kind,
    DateOnly Date,
    string Summary,
    string? NextStep,
    DateOnly? NextStepDue,
    DateTimeOffset? NextStepDoneAt,
    bool Overdue,
    CrmRef? Author,
    CrmRef Client,
    CrmRef? Deal,
    bool CanEdit,
    bool CanClose);

public sealed record CrmActivityInput(Guid? ClientId, Guid? DealId, string? Kind, DateOnly? Date, string? Summary, string? NextStep, DateOnly? NextStepDue);

// ---------- Оборудование у клиентов ----------

/// <summary>Warranty: "active" — на гарантии, "expiring" — гарантия кончается за 60 дней, "expired", "none" — без даты гарантии.</summary>
public sealed record CrmEquipmentSearch(
    string? Search = null,
    Guid? ManufacturerId = null,
    string? Warranty = null,
    bool? InUse = true,
    Guid? ClientId = null,
    int Page = 1,
    int PageSize = 100);

public sealed record CrmEquipmentRow(
    Guid Id,
    CrmRef Client,
    CrmRef? Manufacturer,
    string Model,
    string? SerialNumber,
    int? Year,
    DateOnly? InstalledOn,
    DateOnly? WarrantyUntil,
    DateOnly? LastServiceOn,
    bool InUse,
    string Warranty,
    CrmRef? Deal,
    string? Notes);

public sealed record CrmEquipmentInput(
    Guid? ClientId,
    Guid? ManufacturerId,
    string? Model,
    string? SerialNumber,
    int? Year,
    DateOnly? InstalledOn,
    DateOnly? WarrantyUntil,
    DateOnly? LastServiceOn,
    Guid? DealId,
    bool InUse = true,
    string? Notes = null);

// ---------- Сводка ----------

public sealed record CrmStageSum(string Stage, int Deals, IReadOnlyList<CrmMoney> Amount, IReadOnlyList<CrmMoney> Weighted);

public sealed record CrmMonthSum(DateOnly Month, int Deals, IReadOnlyList<CrmMoney> Amount);

public sealed record CrmManagerStat(CrmRef? Manager, int Clients, int OpenDeals, int WonDeals, IReadOnlyList<CrmMoney> Won, int Activities30, int OverdueSteps);

public sealed record CrmCount(string Name, int Count);

/// <summary>Сводка CRM за год Year: воронка открытых сделок, выигранные и проигранные, выручка по месяцам, менеджеры, шаги и гарантии.</summary>
public sealed record CrmDashboard(
    int Year,
    int Clients,
    IReadOnlyList<CrmCount> ClientsByStatus,
    int OpenDeals,
    IReadOnlyList<CrmMoney> Pipeline,
    IReadOnlyList<CrmMoney> Weighted,
    int WonDeals,
    IReadOnlyList<CrmMoney> Won,
    IReadOnlyList<CrmMoney> WonCommission,
    int LostDeals,
    IReadOnlyList<CrmStageSum> Stages,
    IReadOnlyList<CrmMonthSum> Revenue,
    IReadOnlyList<CrmCount> LossReasons,
    IReadOnlyList<CrmCount> WonByDirection,
    IReadOnlyList<CrmManagerStat> Managers,
    int OverdueSteps,
    int TodaySteps,
    IReadOnlyList<CrmActivityRow> MySteps,
    IReadOnlyList<CrmEquipmentRow> WarrantyEnding,
    IReadOnlyList<CrmPaymentDue> PaymentsDue);

/// <summary>Платёж клиента по графику сделки, срок которого прошёл или наступит в ближайшие 30 дней.</summary>
public sealed record CrmPaymentDue(Guid DealId, string Deal, CrmRef Client, DateOnly DueDate, decimal Amount, string Currency, bool Overdue);
