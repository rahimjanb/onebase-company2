using OneBase.Domain.Common;
using OneBase.Domain.Identity;
using OneBase.Domain.Procurement;

namespace OneBase.Domain.Crm;

/// <summary>
/// Статус КП: черновик (правится свободно), выставлено клиенту, принято, отказ, отменено (с причиной; удаления нет). Хранится строкой.
/// </summary>
public enum CrmQuoteStatus
{
    Draft,
    Sent,
    Accepted,
    Rejected,
    Cancelled,
}

/// <summary>
/// Откуда позиция КП: со склада («в наличии» — закупка ÷ (1 − маржа)), под заказ (закупка + доля сертификата и логистики, + пошлина, ÷ (1 − маржа)),
/// вручную (работа, услуга — цена вводится). Хранится строкой.
/// </summary>
public enum CrmQuoteLineSource
{
    Stock,
    Order,
    Manual,
}

/// <summary>Что за строка КП по сервисной заявке: выезд, диагностика, работы, запчасть. Хранится строкой.</summary>
public enum CrmQuoteServiceKind
{
    Visit,
    Diagnostics,
    Labor,
    Part,
}

/// <summary>
/// Коммерческое предложение клиенту: номер «ДД/ММ-N», дата, срок действия, покупатель (название, город, оборудование — как в шапке КП),
/// параметры цены (маржа, пошлина, округление, курсы на дату КП, сертификат и логистика на позиции под заказ), условия, строки и итоги в сумах.
/// Реквизиты поставщика — из настроек КП; при выставлении клиенту снимок реквизитов сохраняется в КП, чтобы выставленное КП не менялось.
/// </summary>
public class CrmQuote : Entity
{
    /// <summary>«15/12-2»: день/месяц-порядковый за день. Уникален в пределах даты.</summary>
    public required string Number { get; set; }

    public DateOnly Date { get; set; }
    public DateOnly ValidUntil { get; set; }

    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    /// <summary>Оборудование клиента, для которого КП (необязательно): первая единица из <see cref="Units"/>.</summary>
    public Guid? EquipmentId { get; set; }
    public CrmEquipment? Equipment { get; set; }

    /// <summary>Покупатель в шапке КП (по умолчанию — название клиента).</summary>
    public required string BuyerName { get; set; }

    /// <summary>Строка под покупателем: «г. Ташкент».</summary>
    public string? BuyerCity { get; set; }

    /// <summary>«Tipper Tie TT 1512 SWIPPER COMPACT, S/N 100.202» — после «Оборудование:».</summary>
    public string? EquipmentText { get; set; }

    public CrmQuoteStatus Status { get; set; } = CrmQuoteStatus.Draft;

    public decimal VatPercent { get; set; }

    /// <summary>Маржа КП, % от цены: цена = себестоимость ÷ (1 − маржа). У строки может быть своя.</summary>
    public decimal MarginPercent { get; set; }

    /// <summary>Пошлина на позиции под заказ, % от (закупка + доля сертификата и логистики).</summary>
    public decimal DutyPercent { get; set; }

    /// <summary>Шаг округления цены вверх, сум (1000 — до тысячи; 0 — без округления).</summary>
    public decimal RoundTo { get; set; }

    /// <summary>Курс EUR и USD к суму на дату КП.</summary>
    public decimal? EurRate { get; set; }
    public decimal? UsdRate { get; set; }

    /// <summary>Сертификат и логистика на все позиции под заказ — делятся пропорционально закупочной стоимости позиций.</summary>
    public decimal OrderOverhead { get; set; }
    public string OverheadCurrency { get; set; } = "EUR";

    public string? PaymentTerms { get; set; }
    public string? DeliveryTime { get; set; }
    public string? DeliveryTerms { get; set; }

    /// <summary>Гарантия: «12 месяцев» — печатается в «Условиях».</summary>
    public string? Warranty { get; set; }

    /// <summary>Примечание к КП для клиента — печатается в конце «Условий».</summary>
    public string? Remark { get; set; }

    /// <summary>Заметка для своих — в КП не печатается.</summary>
    public string? Notes { get; set; }

    /// <summary>
    /// Инвойсы (предложения) поставщиков, по которым считана закупка: «REX-Technologie № AN-1000101, 03.11.2026; …». Для своих — в КП
    /// не печатается; по нему ищется КП.
    /// </summary>
    public string? SupplierInvoice { get; set; }

    /// <summary>Итоги, сум: без НДС, НДС, с НДС; себестоимость позиций (с долей логистики и пошлиной).</summary>
    public decimal Subtotal { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }
    public decimal CostTotal { get; set; }

    /// <summary>Снимок реквизитов поставщика (JSON) на момент выставления; у черновика — null (берутся текущие настройки).</summary>
    public string? Supplier { get; set; }

    public Guid? ManagerId { get; set; }
    public User? Manager { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledById { get; set; }
    public User? CancelledBy { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>КП, скопированное из другого (новая редакция).</summary>
    public Guid? CopiedFromId { get; set; }

    /// <summary>КП по сервисной заявке (собирается из заявки; у заявки одно действующее КП, новая редакция отменяет прежнее).</summary>
    public Guid? ServiceTicketId { get; set; }

    /// <summary>
    /// Сделка, в ходе которой выставлено КП (того же клиента): КП и его события видны в карточке и истории сделки. Привязка и отвязка — в
    /// журнале КП; удалили сделку — связь снимается.
    /// </summary>
    public Guid? DealId { get; set; }
    public CrmDeal? Deal { get; set; }

    /// <summary>Предоплата до выдачи запчастей, % от итога КП (0 — выдача без предоплаты, долг — в дебиторке).</summary>
    public decimal PrepaymentPercent { get; set; } = 100m;

    /// <summary>Счёт на оплату, выставленный по КП (безнал): номер и дата.</summary>
    public string? InvoiceNumber { get; set; }

    public DateOnly? InvoicedOn { get; set; }

    public List<CrmQuoteLine> Lines { get; set; } = [];

    /// <summary>Единицы оборудования клиента, для которых КП (по порядку выбора); строку можно привязать к одной из них.</summary>
    public List<CrmQuoteUnit> Units { get; set; } = [];
}

/// <summary>Единица оборудования клиента в КП: КП — для неё (запчасти, работы); порядок — как выбрали.</summary>
public class CrmQuoteUnit
{
    public Guid QuoteId { get; set; }
    public CrmQuote? Quote { get; set; }

    public Guid EquipmentId { get; set; }
    public CrmEquipment? Equipment { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>
/// Строка КП: позиция склада (если выбрана) или артикул и название; количество, единица; закупка за единицу и её валюта; своя маржа
/// (null — маржа КП) и цена вручную (если задана — режим «цена вручную», маржа считается от цены); рассчитанные себестоимость единицы
/// (закупка по курсу, под заказ — с пошлиной и долей логистики), цена и сумма в сумах.
/// </summary>
public class CrmQuoteLine : Entity
{
    public Guid QuoteId { get; set; }
    public CrmQuote? Quote { get; set; }

    public int LineNo { get; set; }

    public CrmQuoteLineSource Source { get; set; }

    public Guid? ItemId { get; set; }
    public ProcurementItem? Item { get; set; }

    public string? Article { get; set; }
    public required string Name { get; set; }
    public decimal Quantity { get; set; }
    public required string Unit { get; set; }

    /// <summary>Закупка за единицу в CostCurrency (UZS, EUR, USD).</summary>
    public decimal? UnitCost { get; set; }
    public string CostCurrency { get; set; } = "UZS";

    /// <summary>Своя маржа строки, %; null — маржа КП.</summary>
    public decimal? MarginPercent { get; set; }

    /// <summary>Цена за единицу вручную, сум; null — по расчёту.</summary>
    public decimal? PriceOverride { get; set; }

    /// <summary>Себестоимость единицы в сумах: закупка по курсу + доля сертификата и логистики + пошлина (под заказ).</summary>
    public decimal? LandedCost { get; set; }

    /// <summary>Цена за единицу без НДС, сум.</summary>
    public decimal Price { get; set; }

    /// <summary>Сумма строки без НДС, сум.</summary>
    public decimal Amount { get; set; }

    /// <summary>КП по сервисной заявке: выезд, диагностика, работы или запчасть, и откуда строка — выезд или строка запчасти заявки.</summary>
    public CrmQuoteServiceKind? ServiceKind { get; set; }
    public Guid? ServicePartId { get; set; }
    public Guid? ServiceVisitId { get; set; }

    /// <summary>Откуда закупка строки-запчасти КП по сервисной заявке: склад (себестоимость), инвойс поставщика, вручную.</summary>
    public CrmServiceCostSource? CostSource { get; set; }

    /// <summary>Для какой единицы оборудования клиента позиция (одна из единиц КП); null — без привязки.</summary>
    public Guid? EquipmentId { get; set; }
    public CrmEquipment? Equipment { get; set; }
}

/// <summary>
/// Настройки КП (одна строка, Id = 1; «CRM → Настройки», руководитель продаж): реквизиты поставщика для шапки, подвала и подписи, логотип,
/// цвет, значения по умолчанию для нового КП — НДС, маржа, пошлина, округление, условия оплаты и поставки, срок действия.
/// </summary>
public class CrmQuoteSettings
{
    public const decimal DefaultVat = 12m;
    public const decimal DefaultMargin = 40m;
    public const decimal DefaultDuty = 10m;
    public const decimal DefaultRoundTo = 1000m;
    public const string DefaultAccent = "#2c7c58";

    public int Id { get; set; } = 1;

    /// <summary>Поставщик: «ООО «…»».</summary>
    public string? SupplierName { get; set; }
    public string? Inn { get; set; }
    public string? LegalAddress { get; set; }
    public string? BankAccount { get; set; }
    public string? BankName { get; set; }
    public string? Mfo { get; set; }
    public string? OfficeAddress { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }

    /// <summary>Подпись: «Иванов И. И.» и должность «Директор».</summary>
    public string? SignerName { get; set; }
    public string? SignerTitle { get; set; }

    /// <summary>Логотип: data:image/png;base64,… (до 400 КБ).</summary>
    public string? Logo { get; set; }

    /// <summary>Цвет заголовков, шапки таблицы и итога: #RRGGBB.</summary>
    public string AccentColor { get; set; } = DefaultAccent;

    public decimal VatPercent { get; set; } = DefaultVat;
    public decimal MarginPercent { get; set; } = DefaultMargin;
    public decimal DutyPercent { get; set; } = DefaultDuty;
    public decimal RoundTo { get; set; } = DefaultRoundTo;

    public string? PaymentTerms { get; set; } = "100% предоплата";
    public string? DeliveryTime { get; set; } = "В течение 3 недель с момента оплаты";
    public string? DeliveryTerms { get; set; } = "Доставка до склада покупателя";
    /// <summary>Гарантия для нового КП (пусто — не подставляется).</summary>
    public string? Warranty { get; set; }

    /// <summary>Срок действия нового КП: до конца месяца даты КП (null) или столько дней.</summary>
    public int? ValidDays { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
}
