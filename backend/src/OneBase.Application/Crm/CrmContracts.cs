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
    bool Archived,
    decimal Sales12m,
    decimal Debt);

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
    IReadOnlyList<Guid>? DirectionIds,
    int? PaymentTermDays = null);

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
    IReadOnlyList<CrmActivityRow> Activities,
    int? PaymentTermDays,
    CrmClientSales Sales);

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
    /// <summary>Тип договора: ThroughUs (через нас) или Direct (прямой договор с заводом).</summary>
    string Scheme,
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
    string? Notes,
    /// <summary>
    /// Тип договора: ThroughUs или Direct. Не задан — прежний; если при этом указана комиссия — прямой договор. Через нас комиссия не хранится.
    /// </summary>
    string? Scheme = null);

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
    string Scheme,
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
    string? Notes,
    int Quotes = 0);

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
    IReadOnlyList<CrmPaymentDue> PaymentsDue,
    CrmReceivables Receivables,
    IReadOnlyList<int> Years);

/// <summary>Платёж клиента по графику сделки, срок которого прошёл или наступит в ближайшие 30 дней.</summary>
public sealed record CrmPaymentDue(Guid DealId, string Deal, CrmRef Client, DateOnly DueDate, decimal Amount, string Currency, bool Overdue);

// ---------- Продажи расходников: журнал отгрузок, оплаты, долги ----------

/// <summary>Pay: "unpaid" — с долгом, "overdue" — просроченные, "paid" — оплаченные полностью; пусто — все.</summary>
public sealed record CrmSaleSearch(
    string? Search = null,
    Guid? ClientId = null,
    Guid? DirectionId = null,
    Guid? ManagerId = null,
    bool Mine = false,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Pay = null,
    int Page = 1,
    int PageSize = 100);

public sealed record CrmSaleRow(
    Guid Id,
    CrmRef Client,
    CrmRef? Direction,
    DateOnly Date,
    string Article,
    decimal Quantity,
    string? Unit,
    decimal? Price,
    decimal Amount,
    DateOnly DueDate,
    decimal Paid,
    decimal Debt,
    bool Overdue,
    string? DocumentNumber,
    CrmRef? Manager,
    string? Notes,
    bool CanEdit,
    Guid? SaleDocumentId = null,
    string? SaleNumber = null,
    Guid? ItemId = null);

/// <summary>Страница журнала и итоги по всем найденным отгрузкам: количество, сумма, долг, просрочено.</summary>
public sealed record CrmSalePage(IReadOnlyList<CrmSaleRow> Items, int Total, int Page, int PageSize, decimal Quantity, decimal Amount, decimal Debt, decimal Overdue);

/// <summary>
/// Отгрузка (продажа из одной позиции). Amount пусто — количество × цена; DueDate пусто — дата + отсрочка клиента; ManagerId пусто —
/// менеджер клиента. ItemId — товар склада: списывается со склада, позиция и единица — из карточки. ClientKey — ключ повтора формы.
/// Reason — причина исправления (обязательна при правке).
/// </summary>
public sealed record CrmSaleInput(
    Guid? ClientId,
    Guid? DirectionId,
    DateOnly? Date,
    string? Article,
    decimal? Quantity,
    string? Unit,
    decimal? Price,
    decimal? Amount,
    DateOnly? DueDate,
    string? DocumentNumber,
    Guid? ManagerId,
    string? Notes,
    Guid? ItemId = null,
    Guid? ClientKey = null,
    string? Reason = null);

/// <summary>Позиция продажи: товар склада (ItemId — списывается со склада) или позиция без склада (Article). Amount пусто — количество × цена.</summary>
public sealed record CrmSaleLineInput(Guid? ItemId, string? Article, decimal? Quantity, string? Unit, decimal? Price, decimal? Amount, Guid? DirectionId = null, string? Notes = null);

/// <summary>
/// Продажа с позициями. DirectionId — направление позиций, у которых своё не указано. ClientKey — ключ повтора формы: повторная отправка
/// возвращает уже проведённую продажу. Reason — причина исправления (обязательна для исправления).
/// </summary>
public sealed record CrmSaleDocumentInput(
    Guid? ClientId,
    DateOnly? Date,
    DateOnly? DueDate,
    Guid? DirectionId,
    Guid? ManagerId,
    string? DocumentNumber,
    string? Notes,
    IReadOnlyList<CrmSaleLineInput>? Lines,
    Guid? ClientKey = null,
    string? Reason = null);

/// <summary>Проведённая продажа: id, номер, id первой строки журнала.</summary>
public sealed record CrmSalePosted(Guid Id, string Number, Guid FirstLineId);

/// <summary>Отмена продажи или оплаты: причина обязательна.</summary>
public sealed record CrmCancelInput(string? Reason);

public sealed record CrmSaleDocumentLine(Guid Id, CrmRef? Item, string Article, decimal Quantity, string? Unit, decimal? Price, decimal Amount, CrmRef? Direction,
    DateOnly DueDate, string? Notes, string? DocumentNumber = null, CrmRef? Manager = null);

/// <summary>Запись журнала исправлений: кто, когда, что, действие, причина, было и стало (JSON).</summary>
public sealed record CrmChangeRow(Guid Id, DateTimeOffset At, CrmRef? Actor, string Entity, Guid EntityId, string Action, string Reason, string? Before, string? After);

/// <summary>
/// Продажа целиком: позиции, складской документ списания и сторно, отмена (кто, когда, причина), исправление (какую заменяет и чем заменена),
/// журнал исправлений.
/// </summary>
public sealed record CrmSaleDocumentView(
    Guid Id,
    string Number,
    CrmRef Client,
    DateOnly Date,
    string Status,
    decimal Amount,
    string? StockNumber,
    string? ReversalNumber,
    DateTimeOffset? CancelledAt,
    CrmRef? CancelledBy,
    string? CancelReason,
    CrmRef? Replaces,
    CrmRef? ReplacedBy,
    CrmRef? CreatedBy,
    DateTimeOffset CreatedAt,
    IReadOnlyList<CrmSaleDocumentLine> Lines,
    IReadOnlyList<CrmChangeRow> Changes,
    bool CanEdit);

/// <summary>Товар склада продаж для формы: на складе, в резерве, доступно к продаже, последняя цена продажи.</summary>
public sealed record CrmStockItem(Guid Id, string Sku, string Name, string Unit, decimal OnHand, decimal Reserved, decimal Available, decimal? LastPrice,
    decimal? UnitCost = null);

/// <summary>Позиция из прошлых отгрузок для подсказки: последняя цена, единица и направление; сколько раз отгружалась.</summary>
public sealed record CrmSaleArticle(string Article, string? Unit, decimal? Price, Guid? DirectionId, int Count);

/// <summary>
/// Данные формы отгрузки: позиции (для выбранного клиента — его цены), обычная отсрочка, отсрочка и направления клиента; Client — карточка
/// выбранного клиента для окна отгрузки.
/// </summary>
public sealed record CrmSaleForm(IReadOnlyList<CrmSaleArticle> Articles, int DefaultTermDays, int? ClientTermDays, IReadOnlyList<Guid> ClientDirections,
    CrmSaleClient? Client = null);

/// <summary>
/// Клиент в окне отгрузки: долг и просрочка на сегодня — тем же расчётом, что «Долги» (оплаты гасят самые ранние по сроку отгрузки), дней
/// просрочки самой старой неоплаченной; отсрочка — своя (OwnTerm) или обычная; менеджер — продавец по умолчанию.
/// </summary>
public sealed record CrmSaleClient(Guid Id, string Name, decimal Debt, decimal Overdue, int DaysOverdue, int TermDays, bool OwnTerm, CrmRef? Manager);

public sealed record CrmReceiptSearch(
    string? Search = null,
    Guid? ClientId = null,
    Guid? DirectionId = null,
    Guid? ManagerId = null,
    bool Mine = false,
    string? Method = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int Page = 1,
    int PageSize = 100);

public sealed record CrmReceiptRow(
    Guid Id,
    CrmRef Client,
    CrmRef? Direction,
    DateOnly Date,
    decimal Amount,
    string Method,
    string? DocumentNumber,
    string? Notes,
    bool CanEdit);

public sealed record CrmReceiptPage(IReadOnlyList<CrmReceiptRow> Items, int Total, int Page, int PageSize, decimal Amount);

/// <summary>Оплата клиента. ClientKey — ключ повтора формы; Reason — причина исправления (обязательна при правке).</summary>
public sealed record CrmReceiptInput(Guid? ClientId, Guid? DirectionId, DateOnly? Date, decimal? Amount, string? Method, string? DocumentNumber, string? Notes,
    Guid? ClientKey = null, string? Reason = null);

/// <summary>Долг по срокам: ещё не просрочен, просрочен на 1–30, 31–60, 61–90 и больше 90 дней.</summary>
public sealed record CrmAging(decimal Current, decimal Days30, decimal Days60, decimal Days90, decimal Over90);

/// <summary>Sort: "debt" (по умолчанию), "overdue", "days", "sales", "lastSale", "client".</summary>
public sealed record CrmDebtSearch(
    string? Search = null,
    Guid? DirectionId = null,
    Guid? ManagerId = null,
    bool Mine = false,
    bool OverdueOnly = false,
    string? Sort = null,
    bool Desc = true);

/// <summary>Долг клиента на сегодня: всего, просрочено, аванс, самый старый неоплаченный срок и дней просрочки, продажи за 12 месяцев.</summary>
public sealed record CrmDebtRow(
    CrmRef Client,
    CrmRef? Manager,
    int TermDays,
    decimal Debt,
    decimal Overdue,
    decimal Advance,
    DateOnly? OldestDue,
    int DaysOverdue,
    CrmAging Aging,
    DateOnly? LastSale,
    decimal Sales12m,
    DateOnly? LastReceipt);

public sealed record CrmDebtReport(DateOnly Today, IReadOnlyList<CrmDebtRow> Rows, decimal Debt, decimal Overdue, decimal Advance, CrmAging Aging);

/// <summary>
/// Дебиторка в сводке CRM: долг, просрочено, авансы, сколько клиентов должны (из них с просрочкой), крупнейшие должники — все и с просрочкой.
/// </summary>
public sealed record CrmReceivables(decimal Debt, decimal Overdue, decimal Advance, int Debtors, IReadOnlyList<CrmDebtRow> Top, int OverdueDebtors,
    IReadOnlyList<CrmDebtRow> TopOverdue);

/// <summary>Продажи клиента для карточки: отсрочка, продажи за 12 месяцев, последняя отгрузка, долг; последние отгрузки, оплаты и запросы.</summary>
public sealed record CrmClientSales(
    int TermDays,
    decimal Sales12m,
    DateOnly? LastSale,
    decimal Debt,
    decimal Overdue,
    decimal Advance,
    IReadOnlyList<CrmSaleRow> Sales,
    IReadOnlyList<CrmReceiptRow> Receipts,
    IReadOnlyList<CrmRequestRow> Requests);

// ---------- Сводка продаж ----------

public sealed record CrmDirectionAmount(Guid? DirectionId, decimal Amount);

/// <summary>Направление за период: продано, доля, количество, оплачено из этих продаж, долг по ним, процент оплаты.</summary>
public sealed record CrmDirectionSales(CrmRef? Direction, decimal Sales, decimal Share, decimal Quantity, decimal Paid, decimal Debt, decimal? PaidPercent);

/// <summary>Месяц: продажи по направлениям и всего, поступило денег за месяц, не оплачено из продаж месяца.</summary>
public sealed record CrmSalesMonth(DateOnly Month, IReadOnlyList<CrmDirectionAmount> ByDirection, decimal Sales, decimal Received, decimal Debt);

public sealed record CrmSalesTop(Guid? Id, string Name, decimal Quantity, decimal Amount, decimal Debt);

/// <summary>
/// Сводка продаж за период: продано, поступило денег от клиентов (без возвратов товара), не оплачено из продаж периода, весь долг и
/// просрочка на сегодня, процент оплаты продаж периода; по направлениям, по месяцам, лучшие позиции и клиенты.
/// </summary>
public sealed record CrmSalesOverview(
    DateOnly From,
    DateOnly To,
    decimal Sales,
    decimal Received,
    decimal PeriodDebt,
    decimal TotalDebt,
    decimal Overdue,
    decimal? PaidPercent,
    IReadOnlyList<CrmDirectionSales> Directions,
    IReadOnlyList<CrmSalesMonth> Months,
    IReadOnlyList<CrmSalesTop> Articles,
    IReadOnlyList<CrmSalesTop> Clients);

// ---------- Сверка с 1С ----------

/// <summary>Status: "match" — сходится (до 1 сума), "diff" — расходится, "journal" — только в журнале, "oneC" — только в 1С.</summary>
public sealed record CrmReconcileRow(CrmRef? Client, string? Counterparty, string? Inn, int JournalSales, decimal Journal, int OneCDocuments, decimal OneC, decimal Difference, string Status);

/// <summary>Сверка журнала продаж с реализациями 1С за месяц (реализации минус возвраты, в сумах); Item — только строки 1С с этим текстом в названии товара.</summary>
public sealed record CrmReconcileReport(DateOnly Month, string? Item, bool HasOneC, decimal Journal, decimal OneC, IReadOnlyList<CrmReconcileRow> Rows);

// ---------- Запросы на расходники ----------

/// <summary>Status: "open" (по умолчанию: новые, с ценой, заказанные), "closed", "all" или код статуса.</summary>
public sealed record CrmRequestSearch(
    string? Search = null,
    string? Status = null,
    Guid? ClientId = null,
    Guid? ManufacturerId = null,
    Guid? ManagerId = null,
    bool Mine = false,
    int Page = 1,
    int PageSize = 100);

public sealed record CrmRequestRow(
    Guid Id,
    CrmRef Client,
    DateOnly Date,
    CrmRef? Manufacturer,
    string? Product,
    string Text,
    decimal? Quantity,
    decimal? Price,
    string Currency,
    DateOnly? NeededBy,
    string Status,
    DateOnly? ClosedOn,
    CrmRef? Manager,
    string? Comment,
    bool Late,
    bool CanEdit);

public sealed record CrmRequestInput(
    Guid? ClientId,
    DateOnly? Date,
    Guid? ManufacturerId,
    string? Product,
    string? Text,
    decimal? Quantity,
    decimal? Price,
    string? Currency,
    DateOnly? NeededBy,
    string? Status,
    Guid? ManagerId,
    string? Comment);

public sealed record CrmRequestStatusInput(string? Status, string? Comment = null);
