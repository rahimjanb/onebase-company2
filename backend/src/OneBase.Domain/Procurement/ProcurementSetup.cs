using OneBase.Domain.Common;

namespace OneBase.Domain.Procurement;

/// <summary>Чьи условия оплаты: платежи поставщику или платежи клиента.</summary>
public enum ProcurementTermParty
{
    Supplier,
    Client,
}

/// <summary>Как считать дни в сроках платежей: календарные или рабочие (пн–пт без нерабочих дней workflow.Holidays).</summary>
public enum ProcurementDayKind
{
    Calendar,
    Business,
}

/// <summary>
/// От чего отсчитывается платёж: дата заказа поставщику, согласование закупки, отгрузка поставщиком, приёмка на склад, отгрузка (выдача)
/// клиенту, дата счёта поставщика; Manual — дату ставят вручную при создании графика.
/// </summary>
public enum ProcurementPaymentBase
{
    OrderDate,
    Approval,
    SupplierShipment,
    Receipt,
    ClientShipment,
    InvoiceDate,
    Manual,
}

/// <summary>
/// Тип закупки (Настройки → Закупки → Типы): «Оборудование», «Запчасти», «Клипсы» и свои. Данные, а не код: название, описание, активность,
/// архив, процесс (workflow.Definitions), обязательные поля заявки, условия оплаты поставщику и клиенту (и клиенту в гарантийном случае),
/// правила склада и приёмки. BaseKind — вид заявки прежней модели (Regular, Equipment, Components, Parts): с ним работают фильтры, отчёты и
/// проверка категорий сырья.
/// </summary>
public class ProcurementType
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Код — уникален (латиница, цифры, «_» и «-»): по нему тип находят правила и импорт.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }
    public string? Description { get; set; }
    public ProcurementRequestKind BaseKind { get; set; } = ProcurementRequestKind.Regular;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? ArchivedAt { get; set; }
    public int SortOrder { get; set; }

    /// <summary>Процесс этого типа (схема этапов): заявка закрепляет его опубликованную версию при создании.</summary>
    public Guid DefinitionId { get; set; }

    /// <summary>Обязательные поля заявки этого типа (JSON-список кодов каталога ProcurementTypeFields).</summary>
    public string RequiredFields { get; set; } = "[]";

    /// <summary>Условия оплаты поставщику по умолчанию; null — индивидуальные (вводятся в заявке).</summary>
    public Guid? SupplierTermId { get; set; }

    /// <summary>Условия оплаты клиента по умолчанию; null — без условий для клиента (закупка не для клиента).</summary>
    public Guid? ClientTermId { get; set; }

    /// <summary>Условия клиента в гарантийном случае (обычно без предоплаты); null — как ClientTermId.</summary>
    public Guid? WarrantyClientTermId { get; set; }

    /// <summary>Заявки этого типа бывают гарантийными (признак «Гарантийный случай» в заявке).</summary>
    public bool WarrantyAllowed { get; set; }

    /// <summary>Правила склада и приёмки: JSON ProcurementStockRules.</summary>
    public string StockRules { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Шаблон условий оплаты: сторона (поставщик, клиент), валюта (null — валюта сделки или счёта), дни календарные или рабочие, части графика.
/// Individual — «индивидуальные условия»: части вводятся в каждой заявке (оборудование). Удалить шаблон, который использует тип, клиент или
/// поставщик, нельзя — его отключают.
/// </summary>
public class ProcurementPaymentTerm
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public ProcurementTermParty Party { get; set; }
    public string? Currency { get; set; }
    public ProcurementDayKind DayKind { get; set; }
    public bool Individual { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public uint Version { get; set; }

    public List<ProcurementPaymentTermPart> Parts { get; set; } = [];
}

/// <summary>Часть графика: процент суммы или фиксированная сумма, от какого события и через сколько дней (отрицательное — до события).</summary>
public class ProcurementPaymentTermPart
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TermId { get; set; }
    public int SortOrder { get; set; }
    public decimal? Percent { get; set; }
    public decimal? Amount { get; set; }
    public ProcurementPaymentBase Base { get; set; }
    public int OffsetDays { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// Правило согласования: при каких заявках (тип, отдел, поставщик, сумма от/до — пустое условие подходит всем) какие уровни согласования
/// (JSON-список уровней: согласующие — сотрудник, роль, руководитель отдела автора, право или слот «Директор» — и «любой из» / «все»).
/// Подходящие правила складываются: уровни по порядку, одинаковые согласующие — один раз. Директор не зашит в код: по умолчанию одно правило
/// «Все закупки — директор» со слотом «Директор» из настроек снабжения.
/// </summary>
public class ProcurementApprovalRule
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
    public int Priority { get; set; }
    public Guid? TypeId { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid? SupplierId { get; set; }
    public decimal? MinAmount { get; set; }
    public decimal? MaxAmount { get; set; }

    /// <summary>JSON-список ProcurementApprovalLevel.</summary>
    public string Levels { get; set; } = "[]";

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedById { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Правила клиента для закупок (Настройки → Закупки → Клиенты): требовать предоплату и сколько процентов, можно ли без предоплаты, гарантийные
/// случаи без предоплаты, минимальная сумма заказа, предел долга, свои условия оплаты. Overrides — эти правила главнее правил типа закупки
/// (только если явно отмечено). Отсрочка платежа клиента — как и раньше, в карточке клиента CRM (PaymentTermDays).
/// </summary>
public class ProcurementClientTerms
{
    public Guid ClientId { get; set; }
    public bool? RequirePrepayment { get; set; }
    public decimal? PrepaymentPercent { get; set; }
    public bool AllowWithoutPrepayment { get; set; }
    public bool WarrantyWithoutPrepayment { get; set; } = true;
    public decimal? MinOrderAmount { get; set; }
    public decimal? DebtLimit { get; set; }
    public bool Overrides { get; set; }
    public Guid? PaymentTermId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Вид документа закупки (заявка, КП, счёт, договор, заказ поставщику, invoice, платёжное поручение, акт приёмки, претензия, выдача клиенту и
/// свои): форматы файлов через запятую (pdf, docx, xlsx, jpg …). Обязательность документа — в настройках этапа процесса.
/// </summary>
public class ProcurementDocumentType : Entity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string Formats { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }

    /// <summary>Вид из начального набора: код не меняется (на него ссылаются начальные процессы).</summary>
    public bool System { get; set; }
}
