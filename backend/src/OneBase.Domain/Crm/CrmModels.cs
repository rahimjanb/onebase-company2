using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

/// <summary>Статус клиента: потенциальный (ещё не покупал), действующий, спящий (давно не покупал), потерян. Хранится строкой.</summary>
public enum CrmClientStatus
{
    Lead,
    Active,
    Sleeping,
    Lost,
}

/// <summary>
/// Справочники CRM — ведутся в «CRM → Настройки», не в коде: направления бизнеса, сегменты клиентов, источники, производители оборудования,
/// причины проигрыша, регионы. Хранится строкой.
/// </summary>
public enum CrmDictionaryKind
{
    Direction,
    Segment,
    Source,
    Manufacturer,
    LossReason,
    Region,
}

/// <summary>Значение справочника CRM. Отключённое не предлагается в формах, но остаётся у записей, где уже выбрано.</summary>
public class CrmDictionaryItem : Entity
{
    public CrmDictionaryKind Kind { get; set; }
    public required string Name { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Клиент: компания (или предприниматель) — покупатель оборудования, расходников, запчастей, сервиса. Менеджер — ответственный сотрудник
/// (ведёт карточку и сделки); направления — с чем клиент работает с нами; поставщик и размеры клипс — для продаж расходников.
/// </summary>
public class CrmClient : Entity
{
    public required string Name { get; set; }

    /// <summary>Юридическое название (как в договоре и 1С).</summary>
    public string? LegalName { get; set; }

    /// <summary>ИНН: только цифры.</summary>
    public string? Inn { get; set; }

    public CrmClientStatus Status { get; set; } = CrmClientStatus.Lead;

    public Guid? SegmentId { get; set; }
    public CrmDictionaryItem? Segment { get; set; }

    public Guid? RegionId { get; set; }
    public CrmDictionaryItem? Region { get; set; }

    public Guid? SourceId { get; set; }
    public CrmDictionaryItem? Source { get; set; }

    /// <summary>Ответственный менеджер; null — клиент без менеджера (ведёт любой сотрудник CRM).</summary>
    public Guid? ManagerId { get; set; }
    public User? Manager { get; set; }

    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? Website { get; set; }

    /// <summary>Чьи клипсы и петли клиент сейчас использует (наши или другого поставщика).</summary>
    public string? ClipSupplier { get; set; }

    /// <summary>Размеры клипс, которые берёт клиент (свободный текст: «15-8, 18-11»).</summary>
    public string? ClipSizes { get; set; }

    /// <summary>Отсрочка оплаты отгрузок, дней: срок оплаты = дата отгрузки + столько дней. null — обычная отсрочка (30 дней).</summary>
    public int? PaymentTermDays { get; set; }

    public string? Notes { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    /// <summary>В архиве (не показывается в списке по умолчанию); история и сделки сохраняются.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }

    public List<CrmClientDirection> Directions { get; set; } = [];
    public List<CrmContact> Contacts { get; set; } = [];
}

/// <summary>Направление бизнеса клиента (оборудование, расходники, запчасти, сервис…) — значения справочника Direction.</summary>
public class CrmClientDirection
{
    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }
    public Guid DirectionId { get; set; }
    public CrmDictionaryItem? Direction { get; set; }
}

/// <summary>Контактное лицо клиента.</summary>
public class CrmContact : Entity
{
    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }
    public required string Name { get; set; }
    public string? Position { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Notes { get; set; }

    /// <summary>Основной контакт клиента (один на клиента).</summary>
    public bool IsPrimary { get; set; }
}

/// <summary>
/// Оборудование у клиента (установленная база): производитель, модель, серийный номер, гарантия, последнее обслуживание. Связь со сделкой,
/// по которой продано, — если продано нами.
/// </summary>
public class CrmEquipment : Entity
{
    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    public Guid? ManufacturerId { get; set; }
    public CrmDictionaryItem? Manufacturer { get; set; }

    public required string Model { get; set; }
    public string? SerialNumber { get; set; }
    public int? Year { get; set; }
    public DateOnly? InstalledOn { get; set; }
    public DateOnly? WarrantyUntil { get; set; }
    public DateOnly? LastServiceOn { get; set; }

    /// <summary>Интервал планового ТО, месяцев (раздел «Сервис»); null — без планового ТО.</summary>
    public int? ServiceIntervalMonths { get; set; }

    public Guid? DealId { get; set; }
    public CrmDeal? Deal { get; set; }

    /// <summary>В работе у клиента; false — списано, продано дальше, не используется.</summary>
    public bool InUse { get; set; } = true;

    public string? Notes { get; set; }
}

/// <summary>
/// Этап сделки. Открытые: лид → квалификация → КП → переговоры. Договор подписан и дальше (предоплата, отгрузка, монтаж, завершена) —
/// выигранная сделка, идёт исполнение. Проиграна — с причиной. Хранится строкой.
/// </summary>
public enum CrmDealStage
{
    Lead,
    Qualification,
    Proposal,
    Negotiation,
    Contract,
    Prepayment,
    Shipment,
    Installation,
    Completed,
    Lost,
}

/// <summary>
/// Тип договора по сделке. «Через нас» — клиент покупает у нас, мы — у завода. «Прямой» — клиент заключает договор напрямую с заводом,
/// а завод платит нам комиссию продавца.
/// </summary>
public enum CrmDealScheme
{
    ThroughUs,
    Direct,
}

/// <summary>
/// Сделка: что продаём клиенту (направление, производитель), сумма в валюте договора, тип договора и комиссия продавца по прямому договору, вероятность, ключевые даты
/// (договор, предоплата, отгрузка, монтаж), номер договора в 1С, курс, месяц признания выручки. Проиграна — причина и комментарий.
/// </summary>
public class CrmDeal : Entity
{
    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    public required string Title { get; set; }

    public Guid? DirectionId { get; set; }
    public CrmDictionaryItem? Direction { get; set; }

    public Guid? ManufacturerId { get; set; }
    public CrmDictionaryItem? Manufacturer { get; set; }

    public CrmDealStage Stage { get; set; } = CrmDealStage.Lead;

    /// <summary>Вероятность выигрыша, %. По умолчанию — от этапа, менеджер может поправить.</summary>
    public int Probability { get; set; }

    public decimal Amount { get; set; }

    /// <summary>Валюта договора: EUR, USD, UZS.</summary>
    public required string Currency { get; set; }

    /// <summary>Тип договора: через нас или прямой договор клиента с заводом.</summary>
    public CrmDealScheme Scheme { get; set; } = CrmDealScheme.ThroughUs;

    /// <summary>Комиссия продавца, % от суммы — только по прямому договору: клиент покупает у завода, завод платит нам. Через нас — пусто.</summary>
    public decimal? CommissionPercent { get; set; }

    /// <summary>Курс валюты договора к суму (на дату договора или оплаты) — для пересчёта выручки.</summary>
    public decimal? ExchangeRate { get; set; }

    public Guid? ManagerId { get; set; }
    public User? Manager { get; set; }

    public DateOnly? ExpectedCloseDate { get; set; }
    public DateOnly? ContractDate { get; set; }

    /// <summary>Номер договора в 1С.</summary>
    public string? ContractNumber { get; set; }

    public DateOnly? PrepaymentDate { get; set; }
    public DateOnly? ShipmentDate { get; set; }
    public DateOnly? InstallationDate { get; set; }

    /// <summary>Месяц признания выручки (первое число месяца).</summary>
    public DateOnly? RevenueMonth { get; set; }

    public Guid? LossReasonId { get; set; }
    public CrmDictionaryItem? LossReason { get; set; }
    public string? LossComment { get; set; }

    public string? Notes { get; set; }

    /// <summary>Когда сделка перешла в «Завершена» или «Проиграна».</summary>
    public DateOnly? ClosedOn { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public List<CrmDealPayment> Payments { get; set; } = [];
}

/// <summary>Платёж по графику сделки (предоплата, рассрочка): срок, сумма в валюте сделки; оплачен — дата и сумма факта.</summary>
public class CrmDealPayment : Entity
{
    public Guid DealId { get; set; }
    public CrmDeal? Deal { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Amount { get; set; }
    public DateOnly? PaidOn { get; set; }
    public decimal? PaidAmount { get; set; }
    public string? Note { get; set; }
}

/// <summary>Вид записи истории: звонок, встреча, визит, письмо, сообщение, заметка. Хранится строкой.</summary>
public enum CrmActivityKind
{
    Call,
    Meeting,
    Visit,
    Email,
    Message,
    Note,
}

/// <summary>
/// Запись истории работы с клиентом (и, если указана, по сделке): что было и следующий шаг со сроком. Следующий шаг не выполнен и срок
/// прошёл — просрочен.
/// </summary>
public class CrmActivity : Entity
{
    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    public Guid? DealId { get; set; }
    public CrmDeal? Deal { get; set; }

    public CrmActivityKind Kind { get; set; } = CrmActivityKind.Call;
    public DateOnly Date { get; set; }
    public required string Summary { get; set; }

    public string? NextStep { get; set; }
    public DateOnly? NextStepDue { get; set; }
    public DateTimeOffset? NextStepDoneAt { get; set; }

    public Guid? AuthorId { get; set; }
    public User? Author { get; set; }
}

/// <summary>
/// Продажа по журналу — строка отгрузки клиенту: направление (клипсы и петли, запчасти, сырьё…), дата, позиция (артикул или название),
/// количество, цена и сумма в сумах, срок оплаты (отгрузка + отсрочка клиента), номер накладной или реализации 1С. Сколько по ней
/// оплачено, не хранится — считается из оплат клиента по порядку сроков (<c>CrmLedger</c>).
/// </summary>
public class CrmSale : Entity
{
    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    public Guid? DirectionId { get; set; }
    public CrmDictionaryItem? Direction { get; set; }

    /// <summary>Дата отгрузки.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Позиция: артикул или название («Клипса 15-8», «Петля 200 мм»).</summary>
    public required string Article { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>Единица: «шт», «кор», «кг»; null — штуки.</summary>
    public string? Unit { get; set; }

    /// <summary>Цена за единицу, сум.</summary>
    public decimal? Price { get; set; }

    /// <summary>Сумма отгрузки, сум.</summary>
    public decimal Amount { get; set; }

    /// <summary>Срок оплаты: дата отгрузки + отсрочка клиента (можно поправить).</summary>
    public DateOnly DueDate { get; set; }

    /// <summary>Номер накладной или реализации в 1С.</summary>
    public string? DocumentNumber { get; set; }

    /// <summary>Кто продал; null — менеджер клиента.</summary>
    public Guid? ManagerId { get; set; }
    public User? Manager { get; set; }

    public string? Notes { get; set; }

    /// <summary>Партия сырья, из которой продано (кг); null — обычная отгрузка.</summary>
    public Guid? LotId { get; set; }
    public CrmLot? Lot { get; set; }

    /// <summary>Продажа (документ), в которую входит строка; null — строка, записанная до документов продаж.</summary>
    public Guid? SaleDocumentId { get; set; }
    public CrmSaleDocument? SaleDocument { get; set; }

    /// <summary>Номер позиции в продаже (1, 2…); 0 — строка до документов продаж.</summary>
    public int LineNo { get; set; }

    /// <summary>Товар склада (карточка складского учёта), который списан этой строкой; null — позиция без склада (услуга, партия сырья).</summary>
    public Guid? ItemId { get; set; }
    public OneBase.Domain.Procurement.ProcurementItem? Item { get; set; }

    /// <summary>Строка запчасти сервисной заявки, проданная этой строкой (продажа по заявке).</summary>
    public Guid? ServicePartId { get; set; }

    /// <summary>Отменена вместе со своей продажей: в журнале, расчётах и сводках не участвует (фильтр модели).</summary>
    public DateTimeOffset? CancelledAt { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
}

/// <summary>
/// Способ оплаты клиента: банк, наличные, карта, взаимозачёт, возврат товара. Возврат уменьшает долг, но деньгами не считается. Хранится
/// строкой.
/// </summary>
public enum CrmReceiptMethod
{
    Bank,
    Cash,
    Card,
    Offset,
    Return,
}

/// <summary>
/// Оплата клиента по журналу продаж (поступление): дата, сумма в сумах, способ, номер платёжного документа. Направление указано — оплата
/// гасит сначала отгрузки этого направления; остаток и оплаты без направления — самые ранние по сроку отгрузки клиента.
/// </summary>
public class CrmReceipt : Entity
{
    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    public Guid? DirectionId { get; set; }
    public CrmDictionaryItem? Direction { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>Сумма, сум.</summary>
    public decimal Amount { get; set; }

    public CrmReceiptMethod Method { get; set; } = CrmReceiptMethod.Bank;

    /// <summary>Номер платёжного поручения, ордера или чека.</summary>
    public string? DocumentNumber { get; set; }

    public string? Notes { get; set; }

    /// <summary>Ключ повтора формы: повторное нажатие не записывает оплату второй раз.</summary>
    public Guid? ClientKey { get; set; }

    /// <summary>
    /// Возврат денег клиенту: сумма отрицательная, ссылка на исходную оплату (возврат по сервисной заявке оформляет касса). У обычной оплаты —
    /// null, сумма больше нуля.
    /// </summary>
    public Guid? RefundOfId { get; set; }

    /// <summary>Отменена (не удаляется): с причиной, кто и когда; в расчётах не участвует (фильтр модели).</summary>
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledById { get; set; }
    public User? CancelledBy { get; set; }
    public string? CancelReason { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
}

/// <summary>
/// Статус запроса на расходники: новый, цена (КП) отправлена, заказано у поставщика, выполнен (отгружено), отказ. Хранится строкой.
/// </summary>
public enum CrmRequestStatus
{
    New,
    Quoted,
    Ordered,
    Done,
    Declined,
}

/// <summary>
/// Запрос клиента на расходники (клипсы, петли, оболочку…): производитель, тип, что нужно (размер, количество), цена, к какому сроку,
/// статус от запроса до отгрузки или отказа, комментарий.
/// </summary>
public class CrmRequest : Entity
{
    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    /// <summary>Дата запроса.</summary>
    public DateOnly Date { get; set; }

    public Guid? ManufacturerId { get; set; }
    public CrmDictionaryItem? Manufacturer { get; set; }

    /// <summary>Тип: «Клипсы», «Петли», «Оболочка» — свободный текст.</summary>
    public string? Product { get; set; }

    /// <summary>Что нужно: размер, количество, условия.</summary>
    public required string Text { get; set; }

    public decimal? Quantity { get; set; }

    /// <summary>Предложенная цена за единицу в валюте Currency.</summary>
    public decimal? Price { get; set; }

    /// <summary>Валюта цены: UZS, EUR, USD.</summary>
    public string Currency { get; set; } = "UZS";

    /// <summary>К какому сроку клиенту нужно.</summary>
    public DateOnly? NeededBy { get; set; }

    public CrmRequestStatus Status { get; set; } = CrmRequestStatus.New;

    /// <summary>Когда выполнен или отклонён.</summary>
    public DateOnly? ClosedOn { get; set; }

    public Guid? ManagerId { get; set; }
    public User? Manager { get; set; }

    public string? Comment { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
}
