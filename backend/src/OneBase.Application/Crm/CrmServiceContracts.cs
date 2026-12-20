namespace OneBase.Application.Crm;

/// <summary>
/// Кто работает с сервисом: Engineer — сервисный инженер (на него назначают заявки, он ведёт выезды; service.engineer), Manages — все заявки,
/// назначение инженеров, интервалы ТО, удаление (service.manage).
/// </summary>
public sealed record ServiceContext(Guid UserId, bool Manages, bool Engineer, bool Cash = false);

/// <summary>
/// Отбор заявок: поиск (номер, суть, клиент, модель, серийный №), статус (open — все открытые, closed — закрытые, или конкретный), вид,
/// срочность, инженер (mine — мои), клиент, оборудование, только просроченные.
/// </summary>
public sealed record ServiceSearch(
    string? Search = null,
    string? Status = null,
    string? Kind = null,
    string? Priority = null,
    string? Engineer = null,
    Guid? ClientId = null,
    Guid? EquipmentId = null,
    bool OverdueOnly = false,
    string? Sort = null,
    bool Desc = false,
    int Page = 1,
    int PageSize = 50);

/// <summary>Оборудование в заявке: модель, производитель, серийный №, гарантия до.</summary>
public sealed record ServiceEquipmentRef(Guid Id, string Model, string? Manufacturer, string? SerialNumber, DateOnly? WarrantyUntil);

/// <summary>
/// Строка заявки: номер, суть, клиент, оборудование, вид, срочность, статус, даты (обращение, срок, выезд, закрытие), инженер, просрочена
/// (открыта и срок прошёл), часы и деньги по выездам и запчастям (сум): работы, запчасти, всего для клиента, расходы на выезды.
/// </summary>
public sealed record ServiceRow(
    Guid Id,
    int Number,
    string Title,
    CrmRef Client,
    ServiceEquipmentRef? Equipment,
    string Kind,
    string Priority,
    string Status,
    DateOnly OpenedOn,
    DateOnly? DueDate,
    DateOnly? PlannedOn,
    DateOnly? ClosedOn,
    CrmRef? Engineer,
    bool Billable,
    bool Overdue,
    int Visits,
    decimal Hours,
    decimal Labor,
    decimal Parts,
    decimal Total,
    decimal Expenses,
    decimal Fees = 0,
    string? StatusLabel = null,
    bool? Warranty = null);

/// <summary>Итоги: открытые, из них авария, просрочены, ждут запчасти, без инженера; выполнено и часы за текущий месяц.</summary>
public sealed record ServiceTotals(int Open, int Urgent, int Overdue, int WaitingParts, int Unassigned, int DoneThisMonth, decimal HoursThisMonth);

public sealed record ServicePage(IReadOnlyList<ServiceRow> Items, int Total, int Page, int PageSize, ServiceTotals Totals);

/// <summary>Данные форм: инженеры (право service.engineer), ведёт ли пользователь все заявки, инженер ли он сам, касса ли (service.cash).</summary>
public sealed record ServiceOptions(IReadOnlyList<CrmRef> Engineers, bool Manages, bool Engineer, Guid UserId, bool Cash = false);

/// <summary>Выезд: проведённый или запланированный (Status), стоимость выезда и диагностики для клиента.</summary>
public sealed record ServiceVisitRow(Guid Id, DateOnly Date, CrmRef? Engineer, decimal Hours, decimal LaborAmount, decimal Expenses, string? Summary,
    string Status = "Done", decimal VisitFee = 0, decimal DiagnosticsFee = 0);

/// <summary>
/// Запчасть заявки. Строка до полного цикла — позиция 1С (ItemId, Code) или название. Строка карточкой склада: StockItemId, артикул,
/// себестоимость и её источник (Stock, Invoice, Manual), выдано и возвращено, отменена, заявка снабжения, на складе и доступно (склад по
/// умолчанию), в резерве под заявку, заказано у поставщика и не поступило; Stage — new (не передана на склад), reserved (всё в резерве),
/// ordered (недостающее заказано), purchase (ждёт закупки), issued (выдано), returned (всё возвращено), cancelled.
/// </summary>
public sealed record ServicePartRow(
    Guid Id,
    string? ItemId,
    string Name,
    string? Code,
    string? Unit,
    decimal Quantity,
    decimal? Price,
    decimal Amount,
    Guid? StockItemId = null,
    string? Article = null,
    decimal? UnitCost = null,
    string? CostSource = null,
    decimal IssuedQty = 0,
    decimal ReturnedQty = 0,
    bool Cancelled = false,
    Guid? RequestId = null,
    string? RequestNumber = null,
    decimal OnHand = 0,
    decimal Available = 0,
    decimal Reserved = 0,
    decimal OnOrder = 0,
    string? Stage = null,
    decimal? InvoiceCost = null,
    string? PriceSource = null,
    IReadOnlyList<string>? Models = null,
    decimal? QuoteCost = null,
    string? QuoteCurrency = null);

/// <summary>
/// КП по заявке (платная): номер, дата, статус, итог с НДС, предоплата (% и сумма до выдачи запчастей), устарело ли (запчасти заявки изменились
/// после КП — нужна новая редакция), когда отменено и почему.
/// </summary>
public sealed record ServiceQuoteRow(Guid Id, string Number, DateOnly Date, string Status, decimal Subtotal, decimal Total, decimal PrepaymentPercent,
    decimal Prepayment, bool Outdated, bool Active, string? CancelReason);

/// <summary>
/// Заявка подробно: телефон и адрес обращения, решение по гарантии (null — не решено) и подсказка по оборудованию (гарантия не истекла на
/// дату обращения), диагноз и нужные работы, кто и когда записал, ремонт завершён — кто и когда, название статуса; стоимость работ по
/// ремонту для клиента (платная).
/// </summary>
public sealed record ServiceDetails(
    string? ContactPhone,
    string? Address,
    bool? Warranty,
    bool WarrantyHint,
    string? Diagnosis,
    string? RequiredWork,
    DateTimeOffset? DiagnosedAt,
    string? DiagnosedBy,
    DateTimeOffset? RepairedAt,
    string? RepairedBy,
    string StatusLabel,
    decimal? RepairPrice = null);

/// <summary>Запись истории заявки: когда, вид, текст, кто, статус до и после, документ.</summary>
public sealed record ServiceEventRow(Guid Id, DateTimeOffset At, string Kind, string Text, string? Actor, string? FromStatus, string? ToStatus, string? RefType, Guid? RefId);

/// <summary>Заявка снабжения по заявке сервиса: номер, статус, когда создана.</summary>
public sealed record ServiceSupplyRow(Guid Id, string Number, string Status, string StatusLabel, DateTimeOffset CreatedAt);

/// <summary>Позиция заявки в закупке: наименование, артикул, количество, цена поставщика за единицу (сум), принято на склад.</summary>
public sealed record ServicePurchaseLine(string Name, string? Article, decimal Quantity, decimal UnitPrice, decimal Received);

/// <summary>Сумма в валюте.</summary>
public sealed record ServiceMoney(string Currency, decimal Amount);

/// <summary>
/// Закупка запчастей по заявке — блок «Закупки и инвойсы»: Kind — Offer (цена и инвойс поставщика, заказа ещё нет) или Order (заказ
/// поставщику); номер и статус; поставщик; заявка снабжения; дата заказа, ожидается, срок поставки; инвойс (номер, дата, валюта, сумма);
/// оплачено поставщику и к оплате по валютам; затраты в себестоимость (сум); отгружено, растаможено, ГТД; статус доставки словами; приходы
/// на склад; позиции заявки; затраты по заказу.
/// </summary>
public sealed record ServicePurchaseRow(string Kind, Guid Id, string? Number, string Status, string StatusLabel, string Supplier, Guid RequestId, string RequestNumber,
    DateOnly? OrderDate, DateOnly? ExpectedDate, int? DeliveryDays, string? InvoiceNumber, DateOnly? InvoiceDate, string? InvoiceCurrency, decimal? InvoiceAmount,
    IReadOnlyList<ServiceMoney> Paid, IReadOnlyList<ServiceMoney> Unpaid, decimal CostsUzs, DateOnly? ShippedOn, DateOnly? ClearedOn, string? CustomsDeclaration,
    string Delivery, IReadOnlyList<string> Receipts, IReadOnlyList<ServicePurchaseLine> Lines, IReadOnlyList<ServicePurchaseCost>? Costs = null);

/// <summary>Затрата по заказу (таможня, пошлина, фрахт…): вид, название, сумма, валюта, оплачено, в себестоимости.</summary>
public sealed record ServicePurchaseCost(string Kind, string Label, decimal Amount, string Currency, DateOnly? PaidOn, bool InCost);

/// <summary>Складской документ по заявке: гарантийная выдача, возврат, отгрузка по продаже — номер, вид, когда, получатель, строки текстом.</summary>
public sealed record ServiceStockDocRow(Guid Id, string Number, string Kind, DateTimeOffset At, string? Receiver, string? Comment, string Lines);

/// <summary>Расходы компании по заявке: запчасти гарантийной выдачей по себестоимости (за вычетом возвратов) и расходы на выезды, сум.</summary>
public sealed record ServiceCosts(decimal WarrantyParts, decimal Expenses);

/// <summary>Клиент в карточке заявки: телефон, адрес, основной контакт — чтобы инженеру не нужен был раздел CRM.</summary>
public sealed record ServiceClientInfo(Guid Id, string Name, string? Phone, string? Address, string? ContactName, string? ContactPhone);

/// <summary>Карточка заявки: строка, описание, контакт, сделка, что сделано, автор, выезды и запчасти, может ли пользователь менять.</summary>
public sealed record ServiceCard(
    ServiceRow Ticket,
    string? Description,
    string? Contact,
    string? Resolution,
    CrmRef? Deal,
    CrmRef? CreatedBy,
    DateTimeOffset CreatedAt,
    ServiceClientInfo Client,
    IReadOnlyList<ServiceVisitRow> Visits,
    IReadOnlyList<ServicePartRow> PartLines,
    bool CanEdit,
    ServiceDetails? Details = null,
    IReadOnlyList<ServiceEventRow>? Events = null,
    IReadOnlyList<ServiceSupplyRow>? Supply = null,
    IReadOnlyList<ServiceStockDocRow>? Documents = null,
    IReadOnlyList<string>? CloseProblems = null,
    ServiceCosts? Costs = null,
    IReadOnlyList<ServiceQuoteRow>? Quotes = null,
    IReadOnlyList<ServicePurchaseRow>? Purchases = null,
    ServiceMoneyInfo? Money = null);

/// <summary>
/// Оплата по заявке в карточке: способ (Cash, Bank), состояние (AtEngineer — наличные у инженера, Posted — проведена, Cancelled) и его название,
/// сумма (возврат — меньше нуля), дата, счёт на оплату, документ (ПКО, чек, платёжное поручение), примечание, кто принял у клиента, кто и
/// когда провёл, оплата клиента в журнале, исходная оплата (у возврата), сколько уже возвращено по оплате, причина отмены; что можно сделать.
/// </summary>
public sealed record ServicePaymentRow(
    Guid Id,
    string Method,
    string Status,
    string StatusLabel,
    decimal Amount,
    DateOnly Date,
    string? InvoiceNumber,
    string? DocumentNumber,
    string? Note,
    string? ReceivedBy,
    string? PostedBy,
    DateTimeOffset? PostedAt,
    Guid? ReceiptId,
    Guid? RefundOfId,
    decimal Refunded,
    string? CancelReason,
    bool CanPost,
    bool CanCancel,
    bool CanRefund);

/// <summary>Продажа по заявке: номер, дата, что продано (Parts — запчасти при выдаче, Services — выезд, диагностика, работы), статус, сумма с НДС, позиции, документ склада.</summary>
public sealed record ServiceSaleRow(Guid Id, string Number, DateOnly Date, string Kind, string Status, decimal Amount, string Lines, string? StockDocument, string? CancelReason);

/// <summary>Услуга к продаже при выполнении (сум с НДС): выезд, диагностика, работы — из согласованного КП или выезда.</summary>
public sealed record ServiceChargeLine(string Kind, string Name, decimal Amount);

/// <summary>
/// Блок «Оплаты» карточки: КП (итог с НДС, предоплата к выдаче), счёт на оплату по КП, оплачено (у инженеров, проведено, возвращено), продано по
/// заявке (запчасти и услуги, с НДС), остаток к оплате (меньше нуля — переплата), услуги к продаже при выполнении, решение по деньгам при
/// отмене и сколько вернуть; оплаты, возвраты и продажи; что можно сделать: записать наличные, отметить поступление, выставить счёт.
/// </summary>
public sealed record ServiceMoneyInfo(
    decimal? QuoteTotal,
    decimal Required,
    string? InvoiceNumber,
    DateOnly? InvoicedOn,
    decimal Paid,
    decimal AtEngineer,
    decimal Posted,
    decimal Refunded,
    decimal Sold,
    decimal Balance,
    IReadOnlyList<ServiceChargeLine> Charges,
    decimal ChargesTotal,
    string? CancelMoney,
    decimal ToRefund,
    IReadOnlyList<ServicePaymentRow> Payments,
    IReadOnlyList<ServiceSaleRow> Sales,
    bool CanRecordCash,
    bool CanRecordBank,
    bool CanInvoice);

/// <summary>
/// Записать оплату по заявке: способ (Cash — наличные, Bank — по счёту), сумма, дата (пусто — сегодня), документ (ПКО, чек, платёжное поручение),
/// счёт на оплату (пусто — счёт по КП), примечание. Posted — проведено кассой сразу (только касса; пусто — касса проводит сразу, инженер —
/// «у инженера»; безнал — всегда сразу). Ключ повтора формы.
/// </summary>
public sealed record ServicePaymentInput(
    string? Method,
    decimal? Amount,
    DateOnly? Date = null,
    string? DocumentNumber = null,
    string? InvoiceNumber = null,
    string? Note = null,
    bool? Posted = null,
    Guid? ClientKey = null);

/// <summary>Провести наличные инженера через кассу: номер ПКО или чека (обязательно).</summary>
public sealed record ServicePaymentPostInput(string? DocumentNumber);

/// <summary>Отменить ошибочную оплату или возврат: причина (обязательно).</summary>
public sealed record ServicePaymentCancelInput(string? Reason);

/// <summary>Вернуть деньги клиенту по проведённой оплате: сумма, способ (пусто — как оплачено), дата (пусто — сегодня), документ (РКО, платёжное поручение), причина, ключ повтора.</summary>
public sealed record ServiceRefundInput(decimal? Amount, string? Method, DateOnly? Date, string? DocumentNumber, string? Reason, Guid? ClientKey = null);

/// <summary>Счёт на оплату по действующему КП заявки: номер (обязательно), дата (пусто — сегодня).</summary>
public sealed record ServiceInvoiceInput(string? Number, DateOnly? Date = null);

/// <summary>Наличные у инженера, ещё не сданные в кассу: оплата, заявка, клиент, сумма, дата получения, кто получил, сколько дней у инженера.</summary>
public sealed record ServiceCashRow(Guid PaymentId, Guid TicketId, int TicketNumber, string Client, decimal Amount, DateOnly Date, string? ReceivedBy, int Days, string? Note);

/// <summary>Отменённая заявка, деньги по которой решили вернуть: сколько ещё вернуть и оплаты, по которым можно вернуть.</summary>
public sealed record ServiceRefundDue(Guid TicketId, int TicketNumber, string Client, decimal Amount, DateOnly? CancelledOn);

/// <summary>Касса сервиса: наличные у инженеров (итог) и возвраты клиентам по отменённым заявкам (итог).</summary>
public sealed record ServiceCashDesk(IReadOnlyList<ServiceCashRow> AtEngineers, decimal AtEngineersTotal, IReadOnlyList<ServiceRefundDue> Refunds, decimal RefundsTotal);

/// <summary>
/// Заявка: клиент, оборудование (этого клиента), сделка, вид, срочность, статус, суть, описание, контакт, даты, инженер, платная, что сделано.
/// Пустая дата обращения — сегодня; пустая «платная» — по виду (гарантия и пусконаладка — бесплатно).
/// </summary>
public sealed record ServiceTicketInput(
    Guid? ClientId,
    Guid? EquipmentId,
    Guid? DealId,
    string? Kind,
    string? Priority,
    string? Status,
    string? Title,
    string? Description,
    string? Contact,
    DateOnly? OpenedOn,
    DateOnly? DueDate,
    DateOnly? PlannedOn,
    Guid? EngineerId,
    bool? Billable,
    string? Resolution,
    string? ContactPhone = null,
    string? Address = null,
    bool? Warranty = null);

/// <summary>
/// Выезд: Status — Done (проведён: дата не позже сегодня) или Planned (запланирован, в том числе повторный: дата не раньше обращения);
/// инженер (пусто — ответственный за заявку), часы, стоимость работ, выезда и диагностики для клиента (гарантия — пусто) и расходы
/// компании (сум), что сделано.
/// </summary>
public sealed record ServiceVisitInput(DateOnly? Date, Guid? EngineerId, decimal? Hours, decimal? LaborAmount, decimal? Expenses, string? Summary,
    string? Status = null, decimal? VisitFee = null, decimal? DiagnosticsFee = null);

/// <summary>
/// Запчасть: карточка склада (StockItemId) или новая — артикул и название (карточка с тем же артикулом без учёта пробелов, дефисов и
/// регистра уже есть — берётся она); количество, цена продажи (сум; гарантия — 0), сумма (пусто — количество × цена). ItemId — позиция 1С,
/// только у строк до полного цикла.
/// </summary>
public sealed record ServicePartInput(string? ItemId, string? Name, decimal? Quantity, decimal? Price, decimal? Amount, Guid? StockItemId = null, string? Article = null);

/// <summary>
/// Диагноз: причина неисправности, какие работы нужны, гарантийный ли случай (обязательно), стоимость работ по ремонту для клиента (платная;
/// сум без НДС — идёт в КП отдельной строкой от выезда, диагностики и запчастей).
/// </summary>
public sealed record ServiceDiagnosisInput(string? Diagnosis, string? RequiredWork, bool? Warranty, decimal? RepairPrice = null);

/// <summary>Своя закупка запчасти для КП (нет на складе и нет цены поставщика, или цена другая): за единицу и валюта (UZS, EUR, USD).</summary>
public sealed record ServiceQuoteCost(Guid PartId, decimal? UnitCost, string? Currency = null);

/// <summary>
/// Собрать КП из заявки: предоплата до выдачи запчастей, % (пусто — как в прежней редакции, иначе 100); маржа, пошлина и НДС (пусто — как в
/// прежней редакции или в настройках КП); условия оплаты и срок поставки (пусто — по предоплате и ценам поставщика); своя закупка по
/// запчастям; причина новой редакции, если прежнее КП уже выставлено клиенту.
/// </summary>
public sealed record ServiceQuoteInput(
    decimal? PrepaymentPercent = null,
    decimal? MarginPercent = null,
    decimal? DutyPercent = null,
    decimal? VatPercent = null,
    string? PaymentTerms = null,
    string? DeliveryTime = null,
    IReadOnlyList<ServiceQuoteCost>? Costs = null,
    string? Reason = null);

/// <summary>Передать запчасти на склад и в снабжение; ключ повтора формы.</summary>
public sealed record ServiceSupplyInput(Guid? ClientKey = null);

/// <summary>Строка выдачи или возврата: запчасть заявки и количество.</summary>
public sealed record ServicePartQuantity(Guid PartId, decimal Quantity);

/// <summary>Выдача запчастей по заявке из резерва: строки, кто получил (пусто — инженер заявки), комментарий, ключ повтора формы.</summary>
public sealed record ServiceIssueInput(IReadOnlyList<ServicePartQuantity>? Lines, string? Receiver = null, string? Comment = null, Guid? ClientKey = null);

/// <summary>Возврат запчастей на склад: строки, от кого (engineer — не пригодилось, client — от клиента), причина (обязательно), ключ повтора.</summary>
public sealed record ServiceReturnInput(IReadOnlyList<ServicePartQuantity>? Lines, string? From, string? Reason, Guid? ClientKey = null);

/// <summary>Результат ремонта (обязательно).</summary>
public sealed record ServiceResultInput(string? Result);

/// <summary>Выполнить заявку: что сделано (пусто — результат ремонта) и дата закрытия (пусто — сегодня).</summary>
public sealed record ServiceCloseInput(string? Resolution, DateOnly? ClosedOn = null);

/// <summary>
/// Отменить заявку: причина (обязательно); деньги клиента, которые остаются по заявке, — Advance (оставить авансом) или Refund (вернуть — оформит
/// касса), обязательно, если такие есть; BillServices — выставить клиенту проведённые выезды и диагностику (продажей).
/// </summary>
public sealed record ServiceCancelInput(string? Reason, string? Money = null, bool BillServices = false);

/// <summary>Отменить строку запчасти: причина.</summary>
public sealed record ServicePartCancelInput(string? Reason);

/// <summary>
/// Запчасть для выбора: карточка склада (ItemId) или деталь каталога завода без карточки (CatalogPartId — карточка заведётся при выборе);
/// артикул, название, единица, на складе и доступно, себестоимость (последняя цена прихода), подходит ли к модели оборудования заявки.
/// </summary>
public sealed record ServicePartOption(Guid? ItemId, Guid? CatalogPartId, string Article, string Name, string? Unit, decimal OnHand, decimal Available, decimal? UnitCost,
    bool Fits);

/// <summary>Смена статуса; при «выполнена» и «отменена» — что сделано (причина) и дата закрытия (пусто — сегодня).</summary>
public sealed record ServiceStatusInput(string? Status, string? Resolution, DateOnly? ClosedOn);

/// <summary>Отбор планового ТО: поиск (клиент, модель, серийный №), состояние (overdue, soon, planned, ok, nointerval), производитель.</summary>
public sealed record ServicePlanSearch(string? Search = null, string? State = null, Guid? ManufacturerId = null);

/// <summary>
/// Оборудование в плане ТО: клиент, модель, интервал (мес.), последний сервис (или установка), следующее ТО, дней до него, состояние
/// (overdue — просрочено, soon — в ближайшие 30 дней, planned — есть открытая заявка, ok, nointerval — интервал не задан), открытая заявка.
/// </summary>
public sealed record ServicePlanRow(
    Guid EquipmentId,
    CrmRef Client,
    string Model,
    string? Manufacturer,
    string? SerialNumber,
    int? IntervalMonths,
    DateOnly? LastServiceOn,
    DateOnly? InstalledOn,
    DateOnly? NextService,
    int? DaysLeft,
    DateOnly? WarrantyUntil,
    string State,
    Guid? OpenTicketId,
    int? OpenTicketNumber);

/// <summary>План ТО: строки и счётчики по состояниям.</summary>
public sealed record ServicePlan(IReadOnlyList<ServicePlanRow> Rows, int Overdue, int Soon, int Planned, int NoInterval);

/// <summary>Интервал планового ТО оборудования, мес. (1–60); пусто — без планового ТО.</summary>
public sealed record ServiceIntervalInput(int? Months);

/// <summary>Создать заявку на ТО из плана: инженер, дата выезда.</summary>
public sealed record ServicePlanTicketInput(Guid? EngineerId, DateOnly? PlannedOn);

/// <summary>
/// Инженер за период: выездов, часов, стоимость работ, расходы; заявок выполнено (как ответственный), открыто сейчас и из них просрочено.
/// </summary>
public sealed record ServiceEngineerRow(CrmRef Engineer, int Visits, decimal Hours, decimal Labor, decimal Expenses, int Done, int Open, int Overdue);

/// <summary>Сводка по виду работ за период: заявок открыто и выполнено, часов, сумма работ и запчастей.</summary>
public sealed record ServiceKindRow(string Kind, int Opened, int Done, decimal Hours, decimal Labor, decimal Parts);

/// <summary>
/// Загрузка инженеров и сводка по видам работ за период [From; To]; деньги сервиса за период: выручка по заявкам (продажи с НДС — запчасти и
/// услуги), расходы на гарантию (выданные запчасти по себестоимости за вычетом возвратов и расходы на выезды гарантийных заявок), оплаты по
/// заявкам (проведённые, за вычетом возвратов); наличные у инженеров сейчас.
/// </summary>
public sealed record ServiceReport(DateOnly From, DateOnly To, IReadOnlyList<ServiceEngineerRow> Engineers, IReadOnlyList<ServiceKindRow> Kinds,
    decimal Hours, decimal Labor, decimal Parts, decimal Expenses, double? AvgCloseDays, ServiceMoneyReport? Money = null);

/// <summary>Деньги сервиса за период (сум): выручка — запчасти и услуги; гарантия — запчасти и выезды; оплаты; наличные у инженеров сейчас.</summary>
public sealed record ServiceMoneyReport(decimal PartsRevenue, decimal ServicesRevenue, decimal WarrantyParts, decimal WarrantyVisits, decimal Received, decimal AtEngineers);
