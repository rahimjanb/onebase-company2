namespace OneBase.Application.Crm;

/// <summary>
/// Строка КП из формы. Source: Stock (со склада), Order (под заказ), Manual (услуга, работа). Валюта закупки: UZS, EUR, USD. MarginPercent —
/// маржа строки (null — маржа КП), PriceOverride — цена вручную (тогда маржа считается от цены). Id — строка сохранённого КП: у того, кто не
/// видит себестоимость, закупка и маржа строки не приходят с формы и берутся из сохранённой строки. EquipmentId — для какой единицы
/// оборудования клиента позиция (null — без привязки); единица сама добавляется в оборудование КП.
/// </summary>
public sealed record CrmQuoteLineInput(
    Guid? ItemId,
    string? Source,
    string? Article,
    string? Name,
    decimal? Quantity,
    string? Unit,
    decimal? UnitCost,
    string? CostCurrency,
    decimal? MarginPercent,
    decimal? PriceOverride,
    Guid? Id = null,
    Guid? EquipmentId = null);

/// <summary>
/// КП из формы. Number пусто — следующий за день («ДД/ММ-N»). Reason — обязательна при правке выставленного КП. Warranty и Remark —
/// гарантия и примечание для клиента (печатаются в «Условиях»); Notes — заметка для своих (не печатается). EquipmentIds — единицы
/// оборудования клиента, для которых КП, по порядку (null — прежняя форма: одна единица EquipmentId). SupplierInvoice — инвойсы
/// поставщиков, по которым считана закупка (для своих, не печатается); null — не менять, пусто — стереть. DealId — сделка клиента, в ходе
/// которой КП (только при создании; у сохранённого КП привязка меняется отдельно — <c>PUT quotes/{id}/deal</c>, с записью в журнал).
/// </summary>
public sealed record CrmQuoteInput(
    Guid? ClientId,
    Guid? EquipmentId,
    string? Number,
    DateOnly? Date,
    DateOnly? ValidUntil,
    string? BuyerName,
    string? BuyerCity,
    string? EquipmentText,
    decimal? VatPercent,
    decimal? MarginPercent,
    decimal? DutyPercent,
    decimal? RoundTo,
    decimal? EurRate,
    decimal? UsdRate,
    decimal? OrderOverhead,
    string? OverheadCurrency,
    string? PaymentTerms,
    string? DeliveryTime,
    string? DeliveryTerms,
    string? Notes,
    IReadOnlyList<CrmQuoteLineInput>? Lines,
    string? Reason = null,
    string? Warranty = null,
    string? Remark = null,
    IReadOnlyList<Guid>? EquipmentIds = null,
    string? SupplierInvoice = null,
    Guid? DealId = null);

/// <summary>Смена статуса: Sent (выставлено), Accepted, Rejected, Draft (вернуть в черновик); Reason — для отказа и возврата.</summary>
public sealed record CrmQuoteStatusInput(string? Status, string? Reason);

/// <summary>Реквизиты поставщика для КП: шапка, блок «Поставщик», подпись, подвал; логотип — data URL; цвет — #RRGGBB.</summary>
public sealed record CrmQuoteSupplier(
    string? Name,
    string? Inn,
    string? LegalAddress,
    string? BankAccount,
    string? BankName,
    string? Mfo,
    string? OfficeAddress,
    string? Phone,
    string? Email,
    string? Website,
    string? SignerName,
    string? SignerTitle,
    string? Logo,
    string AccentColor);

/// <summary>Настройки КП: реквизиты и значения по умолчанию; курсы — ручные курсы «Финансы: план» (подставляются в новое КП).</summary>
public sealed record CrmQuoteSettingsView(
    CrmQuoteSupplier Supplier,
    decimal VatPercent,
    decimal MarginPercent,
    decimal DutyPercent,
    decimal RoundTo,
    string? PaymentTerms,
    string? DeliveryTime,
    string? DeliveryTerms,
    int? ValidDays,
    decimal? EurRate,
    decimal? UsdRate,
    bool CanEdit,
    string? Warranty = null);

public sealed record CrmQuoteSettingsInput(
    string? SupplierName,
    string? Inn,
    string? LegalAddress,
    string? BankAccount,
    string? BankName,
    string? Mfo,
    string? OfficeAddress,
    string? Phone,
    string? Email,
    string? Website,
    string? SignerName,
    string? SignerTitle,
    string? Logo,
    string? AccentColor,
    decimal? VatPercent,
    decimal? MarginPercent,
    decimal? DutyPercent,
    decimal? RoundTo,
    string? PaymentTerms,
    string? DeliveryTime,
    string? DeliveryTerms,
    int? ValidDays,
    string? Warranty = null);

public sealed record CrmQuoteLineView(
    Guid Id,
    int LineNo,
    string Source,
    Guid? ItemId,
    string? Sku,
    string? Article,
    string Name,
    decimal Quantity,
    string Unit,
    decimal? UnitCost,
    string CostCurrency,
    decimal? MarginPercent,
    decimal? PriceOverride,
    decimal? LandedCost,
    decimal Price,
    decimal Amount,
    decimal? Margin,
    decimal? Profit = null,
    decimal? PriceFloor = null,
    Guid? EquipmentId = null);

public sealed record CrmQuoteView(
    Guid Id,
    string Number,
    DateOnly Date,
    DateOnly ValidUntil,
    string Status,
    CrmRef Client,
    Guid? EquipmentId,
    string BuyerName,
    string? BuyerCity,
    string? EquipmentText,
    decimal VatPercent,
    decimal MarginPercent,
    decimal DutyPercent,
    decimal RoundTo,
    decimal? EurRate,
    decimal? UsdRate,
    decimal OrderOverhead,
    string OverheadCurrency,
    string? PaymentTerms,
    string? DeliveryTime,
    string? DeliveryTerms,
    string? Notes,
    decimal Subtotal,
    decimal VatAmount,
    decimal Total,
    decimal CostTotal,
    decimal? Margin,
    CrmQuoteSupplier Supplier,
    CrmRef? Manager,
    CrmRef? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    DateTimeOffset? CancelledAt,
    CrmRef? CancelledBy,
    string? CancelReason,
    CrmRef? CopiedFrom,
    bool CanEdit,
    IReadOnlyList<CrmQuoteLineView> Lines,
    IReadOnlyList<CrmChangeRow> Changes,
    string? Warranty = null,
    string? Remark = null,
    CrmRef? ServiceTicket = null,
    bool SeesCost = true,
    decimal? Profit = null,
    decimal? Markup = null,
    IReadOnlyList<CrmQuoteEquipment>? Units = null,
    string? SupplierInvoice = null,
    CrmRef? Deal = null);

public sealed record CrmQuoteRow(
    Guid Id,
    string Number,
    DateOnly Date,
    DateOnly ValidUntil,
    string Status,
    CrmRef Client,
    string? EquipmentText,
    decimal Total,
    CrmRef? Manager,
    int Lines,
    bool Expired,
    CrmRef? Deal = null);

public sealed record CrmQuotePage(IReadOnlyList<CrmQuoteRow> Items, int Total, int Page, int PageSize);

/// <summary>Отбор КП; EquipmentId — КП для этой единицы оборудования (в оборудовании КП или в строке).</summary>
public sealed record CrmQuoteSearch(string? Query, Guid? ClientId, string? Status, Guid? ManagerId, bool Mine, DateOnly? From, DateOnly? To, int Page, int PageSize,
    Guid? EquipmentId = null);

/// <summary>
/// Оборудование клиента для КП: id и строка «Производитель Модель, S/N …»; Label — для выбора («Модель · S/N …»), Print — что подставить в
/// «Оборудование в КП»: тип из каталога моделей и модель («Вакуумный куттер REX RVF 760»); Serial — серийный номер; InUse — в работе у клиента.
/// </summary>
public sealed record CrmQuoteEquipment(Guid Id, string Text, DateOnly? WarrantyUntil, string? Label = null, string? Print = null, string? Serial = null,
    bool InUse = true);

/// <summary>История КП по единице оборудования: единица, клиент и КП для неё (кроме отменённых), новые — выше.</summary>
public sealed record CrmEquipmentQuotes(CrmQuoteEquipment Equipment, CrmRef Client, IReadOnlyList<CrmEquipmentQuote> Quotes);

/// <summary>
/// КП в истории единицы: номер, дата, статус, итог КП с НДС; позиции, привязанные к единице, и их сумма без НДС; сколько позиций в КП всего
/// и для каких ещё единиц оно.
/// </summary>
public sealed record CrmEquipmentQuote(
    Guid Id,
    string Number,
    DateOnly Date,
    string Status,
    bool Expired,
    decimal Total,
    decimal Amount,
    int Lines,
    IReadOnlyList<CrmEquipmentQuoteLine> Items,
    IReadOnlyList<string> Others);

public sealed record CrmEquipmentQuoteLine(string? Article, string Name, decimal Quantity, string Unit, decimal Price, decimal Amount);

/// <summary>Заготовка нового КП: следующий номер, срок действия, покупатель, оборудование клиента, параметры по умолчанию и курсы.</summary>
public sealed record CrmQuoteDraft(
    string Number,
    DateOnly Date,
    DateOnly ValidUntil,
    CrmRef? Client,
    string? BuyerName,
    string? BuyerCity,
    IReadOnlyList<CrmQuoteEquipment> Equipment,
    CrmQuoteSettingsView Settings,
    CrmQuoteClient? ClientCard = null,
    bool SeesCost = true,
    CrmRef? Deal = null);

/// <summary>
/// Клиент в шапке КП: название и юр. название (по умолчанию — «Покупатель в КП»), ИНН, город (регион), статус клиента, сколько единиц
/// оборудования и когда было последнее КП; оборудование клиента для выбора.
/// </summary>
public sealed record CrmQuoteClient(
    Guid Id,
    string Name,
    string? LegalName,
    string? Inn,
    string? City,
    string Status,
    int EquipmentCount,
    DateOnly? LastQuote,
    IReadOnlyList<CrmQuoteEquipment> Equipment,
    IReadOnlyList<CrmQuoteDeal>? Deals = null);

/// <summary>Сделка клиента для привязки КП: название, этап, сумма; Closed — завершена или проиграна (в списке — в конце).</summary>
public sealed record CrmQuoteDeal(Guid Id, string Title, string Stage, decimal Amount, string Currency, bool Closed);

/// <summary>Привязать КП к сделке его клиента (DealId) или отвязать (null).</summary>
public sealed record CrmQuoteDealInput(Guid? DealId);

/// <summary>
/// КП по сделке (карточка сделки): привязанные КП, события КП для «Истории по сделке» (новые — выше), КП клиента, которые можно привязать
/// (кроме отменённых; Deal — к какой сделке привязано сейчас), и можно ли привязывать — менять КП клиента может его менеджер или руководитель.
/// </summary>
public sealed record CrmDealQuotes(IReadOnlyList<CrmDealQuoteRow> Quotes, IReadOnlyList<CrmDealQuoteEvent> Events, IReadOnlyList<CrmDealQuoteRow> Candidates, bool CanLink);

/// <summary>КП в карточке сделки: номер, дата, срок, статус, итог с НДС в сумах, когда выставлено; Deal — сделка, к которой привязано.</summary>
public sealed record CrmDealQuoteRow(Guid Id, string Number, DateOnly Date, DateOnly ValidUntil, string Status, decimal Total, DateTimeOffset? SentAt, bool Expired,
    CrmRef? Deal = null);

/// <summary>
/// Событие КП в истории сделки. Kind: created (создано; Reason — номер КП-источника копии или пусто), sent, accepted, rejected, draft (возвращено в
/// черновик), cancelled, updated (исправлено выставленное), linked (привязано к этой сделке), unlinked (отвязано от неё). Reason — причина из журнала.
/// </summary>
public sealed record CrmDealQuoteEvent(Guid QuoteId, string Number, DateTimeOffset At, string Kind, string? Reason, CrmRef? Actor);

/// <summary>Курс ЦБ Узбекистана: сколько сумов за единицу валюты и на какую дату (в выходные и праздники — последний установленный).</summary>
public sealed record CrmQuoteRate(decimal Rate, DateOnly Date);

/// <summary>Курсы ЦБ на дату КП: EUR и USD (null — ЦБ не ответил по этой валюте).</summary>
public sealed record CrmQuoteRates(DateOnly Date, CrmQuoteRate? Eur, CrmQuoteRate? Usd);

/// <summary>Подсказки для «Условий»: из настроек КП, из прежних КП (чаще используемые — выше) и типовые.</summary>
public sealed record CrmQuoteTerms(IReadOnlyList<string> Payment, IReadOnlyList<string> Delivery, IReadOnlyList<string> DeliveryTerms, IReadOnlyList<string> Warranty);

/// <summary>
/// Позиция для строки «под заказ»: модель оборудования, деталь каталога завода или товар склада — артикул, название, единица, ориентир
/// закупочной цены и её валюта (если известны и пользователь видит себестоимость).
/// </summary>
public sealed record CrmQuoteCatalogItem(string Kind, Guid? ItemId, string? Article, string Name, string? Unit, decimal? PurchasePrice, string? Currency, string? Note);
