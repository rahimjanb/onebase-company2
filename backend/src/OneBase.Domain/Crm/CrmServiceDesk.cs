using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

/// <summary>Вид сервисной заявки: пусконаладка, плановое ТО, ремонт, гарантийный ремонт, консультация. Хранится строкой.</summary>
public enum CrmServiceKind
{
    Commissioning,
    Maintenance,
    Repair,
    Warranty,
    Consultation,
}

/// <summary>Срочность заявки: низкая, обычная, высокая, авария (линия стоит). Хранится строкой.</summary>
public enum CrmServicePriority
{
    Low,
    Normal,
    High,
    Urgent,
}

/// <summary>
/// Статус заявки (хранится строкой). Ставится не вручную, а по фактам заявки (<c>ServiceFlow.Status</c>): новая → назначен инженер →
/// запланирован выезд → в работе → диагностика завершена → КП и оплата (платная) → запчасти (инвойс, поступление, выдача) → повторный
/// выезд → ремонт завершён → выполнена; отменена — в любой момент до выдачи. Выполненная и отменённая — закрытые. Первые шесть значений —
/// прежние (их смысл не изменился), остальные добавлены полным циклом сервиса.
/// </summary>
public enum CrmServiceStatus
{
    New,
    Planned,
    InProgress,
    WaitingParts,
    Done,
    Cancelled,
    Assigned,
    Diagnosed,
    QuoteSent,
    QuoteAccepted,
    AwaitingPayment,
    Paid,
    AwaitingInvoice,
    PartsArrived,
    ReadyToIssue,
    PartsIssued,
    AwaitingRevisit,
    Repaired,
}

/// <summary>Выезд: запланирован (в том числе повторный) или проведён. Хранится строкой.</summary>
public enum CrmServiceVisitStatus
{
    Done,
    Planned,
}

/// <summary>Отмена оплаченной заявки: деньги остаются авансом клиента или возвращаются ему. Хранится строкой.</summary>
public enum CrmServiceCancelMoney
{
    Advance,
    Refund,
}

/// <summary>Способ оплаты по заявке: наличные (принимает инженер или касса) или перечисление по счёту. Хранится строкой.</summary>
public enum CrmServicePaymentMethod
{
    Cash,
    Bank,
}

/// <summary>
/// Состояние оплаты по заявке: наличные у инженера (для заявки уже оплачено, в журнале оплат клиента ещё нет), проведена через кассу или банк
/// (есть оплата клиента в журнале), отменена (ошибочная запись). Хранится строкой.
/// </summary>
public enum CrmServicePaymentStatus
{
    AtEngineer,
    Posted,
    Cancelled,
}

/// <summary>Откуда себестоимость запчасти: склад (последняя цена прихода), инвойс поставщика, вручную. Хранится строкой.</summary>
public enum CrmServiceCostSource
{
    Stock,
    Invoice,
    Manual,
}

/// <summary>
/// Сервисная заявка: клиент и его оборудование, вид работ, срочность, статус, ответственный инженер, срок и дата выезда. Выезды (часы, стоимость
/// работ, расходы на дорогу) и запчасти — строками. Выполненная заявка по оборудованию сдвигает его «последний сервис».
/// </summary>
public class CrmServiceTicket : Entity
{
    /// <summary>Номер заявки: сквозной, из последовательности PostgreSQL.</summary>
    public int Number { get; set; }

    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    public Guid? EquipmentId { get; set; }
    public CrmEquipment? Equipment { get; set; }

    /// <summary>Сделка (для пусконаладки проданного оборудования).</summary>
    public Guid? DealId { get; set; }
    public CrmDeal? Deal { get; set; }

    public CrmServiceKind Kind { get; set; } = CrmServiceKind.Repair;
    public CrmServicePriority Priority { get; set; } = CrmServicePriority.Normal;
    public CrmServiceStatus Status { get; set; } = CrmServiceStatus.New;

    /// <summary>Суть обращения: «Не режет клипсатор», «Плановое ТО».</summary>
    public required string Title { get; set; }

    public string? Description { get; set; }

    /// <summary>Кто обратился у клиента и как связаться.</summary>
    public string? Contact { get; set; }

    /// <summary>Дата обращения.</summary>
    public DateOnly OpenedOn { get; set; }

    /// <summary>К какому сроку выполнить.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>Дата запланированного выезда.</summary>
    public DateOnly? PlannedOn { get; set; }

    /// <summary>Когда выполнена или отменена.</summary>
    public DateOnly? ClosedOn { get; set; }

    public Guid? EngineerId { get; set; }
    public User? Engineer { get; set; }

    /// <summary>Платная для клиента; гарантия и пусконаладка по договору — обычно нет.</summary>
    public bool Billable { get; set; } = true;

    /// <summary>Что сделано: результат ремонта (или причина отмены).</summary>
    public string? Resolution { get; set; }

    /// <summary>Телефон обратившегося (по умолчанию — из карточки клиента).</summary>
    public string? ContactPhone { get; set; }

    /// <summary>Адрес выезда (по умолчанию — адрес клиента).</summary>
    public string? Address { get; set; }

    /// <summary>
    /// Решение по гарантии: null — ещё не решено, true — гарантийный случай (выезд, работы и запчасти бесплатно для клиента, запчасти —
    /// гарантийной выдачей), false — платный. Billable следует за решением.
    /// </summary>
    public bool? Warranty { get; set; }

    /// <summary>Диагноз: причина неисправности.</summary>
    public string? Diagnosis { get; set; }

    /// <summary>Какие работы нужно выполнить.</summary>
    public string? RequiredWork { get; set; }

    public DateTimeOffset? DiagnosedAt { get; set; }
    public Guid? DiagnosedById { get; set; }

    /// <summary>Инженер отметил «ремонт завершён» (результат — в Resolution); заявку закрывает подтверждение «выполнена».</summary>
    public DateTimeOffset? RepairedAt { get; set; }

    public Guid? RepairedById { get; set; }

    /// <summary>Стоимость работ по ремонту для клиента (платная заявка), сум без НДС — фиксирует инженер при диагностике, идёт в КП.</summary>
    public decimal? RepairPrice { get; set; }

    /// <summary>Отмена после оплаты: деньги оставить авансом клиента или вернуть (возврат оформляет касса); null — денег по заявке не было.</summary>
    public CrmServiceCancelMoney? CancelMoney { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    /// <summary>Версия строки (xmin): два одновременных действия по заявке не перезапишут друг друга.</summary>
    public uint Version { get; set; }

    public List<CrmServiceVisit> Visits { get; set; } = [];
    public List<CrmServicePart> Parts { get; set; } = [];
}

/// <summary>
/// Выезд (или удалённая работа) инженера по заявке: проведённый — дата, часы, стоимость выезда, диагностики и работ для клиента, расходы
/// компании, что сделано; запланированный (в том числе повторный) — дата и инженер, проводится позже.
/// </summary>
public class CrmServiceVisit : Entity
{
    public Guid TicketId { get; set; }
    public CrmServiceTicket? Ticket { get; set; }

    public CrmServiceVisitStatus Status { get; set; } = CrmServiceVisitStatus.Done;

    public DateOnly Date { get; set; }

    public Guid? EngineerId { get; set; }
    public User? Engineer { get; set; }

    public decimal Hours { get; set; }

    /// <summary>Стоимость работ для клиента, сум.</summary>
    public decimal LaborAmount { get; set; }

    /// <summary>Расходы на выезд (дорога, проживание, командировочные), сум.</summary>
    public decimal Expenses { get; set; }

    /// <summary>Стоимость выезда для клиента, сум (гарантия — 0).</summary>
    public decimal VisitFee { get; set; }

    /// <summary>Стоимость диагностики для клиента, сум (гарантия — 0).</summary>
    public decimal DiagnosticsFee { get; set; }

    public string? Summary { get; set; }
}

/// <summary>
/// Запчасть по заявке. Новая строка — карточка склада (артикул, без дублей): нужно, себестоимость и её источник, цена и сумма для клиента
/// (гарантия — 0); через строку заявки снабжения (RequestItemId) идут резерв и закупка; выдано и возвращено. Строки до полного цикла —
/// позиция 1С или название, только для просмотра.
/// </summary>
public class CrmServicePart : Entity
{
    public Guid TicketId { get; set; }
    public CrmServiceTicket? Ticket { get; set; }

    /// <summary>Номенклатура 1С (строки до полного цикла); null — карточка склада или только название.</summary>
    public string? ItemSourceId { get; set; }

    /// <summary>Карточка склада (артикул уникален — дублей номенклатуры нет).</summary>
    public Guid? ItemId { get; set; }
    public OneBase.Domain.Procurement.ProcurementItem? Item { get; set; }

    /// <summary>Артикул на момент добавления.</summary>
    public string? Article { get; set; }

    public required string Name { get; set; }
    public decimal Quantity { get; set; }

    /// <summary>Цена за единицу, сум.</summary>
    public decimal? Price { get; set; }

    /// <summary>Сумма, сум.</summary>
    public decimal Amount { get; set; }

    /// <summary>Себестоимость единицы, сум, и откуда она.</summary>
    public decimal? UnitCost { get; set; }

    public CrmServiceCostSource? CostSource { get; set; }

    /// <summary>Строка заявки снабжения: резерв со склада и закупка недостающего. null — ещё не отправлена.</summary>
    public Guid? RequestItemId { get; set; }

    /// <summary>Выдано по заявке (списано со склада) и возвращено на склад.</summary>
    public decimal IssuedQty { get; set; }

    public decimal ReturnedQty { get; set; }

    /// <summary>Строка больше не нужна: резерв снят, невыданное не закупается.</summary>
    public DateTimeOffset? CancelledAt { get; set; }
}

/// <summary>
/// Оплата по сервисной заявке — путь денег от клиента до журнала оплат CRM. Наличные: инженер записывает «получил» (статус «у инженера» — для
/// заявки уже оплачено), бухгалтер принимает их в кассу с номером ПКО или чека — тогда создаётся оплата клиента (crm.Receipts, ReceiptId).
/// Безнал: бухгалтер отмечает поступление по счёту — оплата клиента создаётся сразу. Возврат денег — строка с отрицательной суммой и ссылкой на
/// исходную оплату (RefundOfId), в журнале оплат — отрицательная оплата. Деньги учитываются только в журнале оплат: эта запись — их путь и
/// связь с заявкой. Не удаляется: ошибочная — отменяется с причиной (вместе с оплатой клиента). ClientKey — повтор формы не записывает второй раз.
/// </summary>
public class CrmServicePayment : Entity
{
    public Guid TicketId { get; set; }
    public CrmServiceTicket? Ticket { get; set; }

    public Guid ClientId { get; set; }

    /// <summary>КП, по которому платят (действующее на момент оплаты).</summary>
    public Guid? QuoteId { get; set; }

    public CrmServicePaymentMethod Method { get; set; }

    public CrmServicePaymentStatus Status { get; set; }

    /// <summary>Сумма, сум: оплата — больше нуля, возврат — меньше нуля.</summary>
    public decimal Amount { get; set; }

    /// <summary>Дата оплаты клиентом (возврата — клиенту).</summary>
    public DateOnly Date { get; set; }

    /// <summary>Номер счёта на оплату (безнал).</summary>
    public string? InvoiceNumber { get; set; }

    /// <summary>Номер платёжного поручения, приходного (расходного) кассового ордера или чека.</summary>
    public string? DocumentNumber { get; set; }

    public string? Note { get; set; }

    /// <summary>Кто принял деньги у клиента: инженер (наличные) или бухгалтер.</summary>
    public Guid? ReceivedById { get; set; }
    public User? ReceivedBy { get; set; }

    /// <summary>Кто и когда провёл через кассу или банк.</summary>
    public Guid? PostedById { get; set; }
    public User? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }

    /// <summary>Оплата клиента в журнале оплат CRM — создаётся один раз, при проведении.</summary>
    public Guid? ReceiptId { get; set; }

    /// <summary>Возврат денег по этой оплате (у строки возврата).</summary>
    public Guid? RefundOfId { get; set; }

    public Guid? ClientKey { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledById { get; set; }
    public string? CancelReason { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    /// <summary>Версия строки (xmin): проведение и отмена одной оплаты одновременно не пройдут обе.</summary>
    public uint Version { get; set; }
}

/// <summary>Вид записи истории заявки. Хранится строкой.</summary>
public enum CrmServiceEventKind
{
    Created,
    Updated,
    Status,
    Visit,
    Diagnosis,
    Parts,
    Supply,
    Invoice,
    Ordered,
    Received,
    Issued,
    Returned,
    Quote,
    Payment,
    Repaired,
    Closed,
    Cancelled,
    Reopened,
}

/// <summary>
/// Запись истории заявки: что произошло (смена статуса, выезд, диагностика, запчасти, закупка, поступление, выдача, возврат, КП, оплата,
/// закрытие), кто и когда, статус до и после, ссылка на документ (RefType + RefId). Только добавляется.
/// </summary>
public class CrmServiceEvent : Entity
{
    public Guid TicketId { get; set; }

    public CrmServiceEventKind Kind { get; set; }

    public Guid? ActorId { get; set; }
    public User? Actor { get; set; }

    public CrmServiceStatus? FromStatus { get; set; }
    public CrmServiceStatus? ToStatus { get; set; }

    public required string Text { get; set; }

    /// <summary>Документ: stock (складской документ), request (заявка снабжения), order (заказ поставщику), sale (продажа), quote, payment (оплата по заявке).</summary>
    public string? RefType { get; set; }

    public Guid? RefId { get; set; }
}
