using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

/// <summary>
/// Настройки товара для склада и закупок — то, чего нет в 1С: направление, поставщик, закупочная цена и валюта, срок поставки, минимальный
/// остаток, износная деталь. Сам товар, остатки, продажи и закупки — из 1С (номенклатура <c>onec.Items</c> по SourceEntityId): запись
/// заводится, только когда что-то задано.
/// </summary>
public class CrmGoodsItem : Entity
{
    /// <summary>Номенклатура 1С (SourceEntityId), одна запись на товар.</summary>
    public required string ItemSourceId { get; set; }

    public Guid? DirectionId { get; set; }
    public CrmDictionaryItem? Direction { get; set; }

    /// <summary>Поставщик (производитель) — из справочника производителей CRM; пусто — поставщик последней закупки в 1С.</summary>
    public Guid? SupplierId { get; set; }
    public CrmDictionaryItem? Supplier { get; set; }

    /// <summary>Закупочная цена за единицу у поставщика; пусто — цена последней закупки в 1С.</summary>
    public decimal? PurchasePrice { get; set; }

    /// <summary>Валюта закупочной цены: EUR, USD, UZS.</summary>
    public string Currency { get; set; } = "EUR";

    /// <summary>Срок поставки, дней (от заказа до прихода на склад); пусто — 60.</summary>
    public int? LeadTimeDays { get; set; }

    /// <summary>Минимальный остаток (страховой запас); пусто — без минимума.</summary>
    public decimal? MinQty { get; set; }

    /// <summary>Износная деталь (ножи, решётки, уплотнения…): у клиентов меняется регулярно — держать в запасе.</summary>
    public bool WearPart { get; set; }

    /// <summary>Сколько единиц в коробке (упаковке поставщика): план заказывает целыми коробками; пусто — поштучно.</summary>
    public decimal? PackQty { get; set; }

    /// <summary>Страховой запас в месяцах расхода (сверх срока поставки); пусто — один месяц, 0 — без страхового запаса.</summary>
    public decimal? SafetyMonths { get; set; }

    public string? Notes { get; set; }

    public Guid? UpdatedById { get; set; }
    public User? UpdatedBy { get; set; }
}

/// <summary>Пересчёт склада: черновик (вводятся фактические остатки) → проведён (остатки 1С на дату пересчёта сохранены). Хранится строкой.</summary>
public enum CrmStockCountStatus
{
    Draft,
    Done,
}

/// <summary>
/// Пересчёт склада: дата, склад 1С (пусто — все склады), фактические остатки по товарам. Пока черновик — остаток 1С на дату считается заново
/// при каждом показе; при проведении сохраняется, и расхождения с 1С остаются такими, какими были в тот день.
/// </summary>
public class CrmStockCount : Entity
{
    public DateOnly Date { get; set; }

    /// <summary>Склад 1С (SourceEntityId); пусто — все склады.</summary>
    public string? WarehouseSourceId { get; set; }

    public CrmStockCountStatus Status { get; set; } = CrmStockCountStatus.Draft;
    public string? Comment { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedById { get; set; }
    public User? CompletedBy { get; set; }

    /// <summary>
    /// Расхождения пересчёта учтены в 1С (списание или оприходование проведено) — отмечено вручную; пусто — недостача считается
    /// «не списанной в 1С», пока её не покроют списания 1С после даты пересчёта.
    /// </summary>
    public DateTimeOffset? RecordedAt { get; set; }
    public Guid? RecordedById { get; set; }
    public User? RecordedBy { get; set; }

    public ICollection<CrmStockCountLine> Lines { get; set; } = [];
}

/// <summary>Строка пересчёта: товар 1С, посчитано (пусто — ещё не посчитан), по 1С и себестоимость единицы — сохраняются при проведении.</summary>
public class CrmStockCountLine
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid CountId { get; set; }
    public CrmStockCount? Count { get; set; }

    public required string ItemSourceId { get; set; }

    /// <summary>Посчитано на складе; пусто — не посчитан.</summary>
    public decimal? Counted { get; set; }

    /// <summary>Остаток по 1С на дату пересчёта (сохраняется при проведении).</summary>
    public decimal? BookQty { get; set; }

    /// <summary>Себестоимость единицы по 1С на дату пересчёта (сохраняется при проведении).</summary>
    public decimal? UnitCost { get; set; }

    public string? Note { get; set; }
}

/// <summary>Заказ поставщику по товару: открыт → получен (вручную или по закупкам 1С после даты заказа) или отменён. Хранится строкой.</summary>
public enum CrmGoodsOrderStatus
{
    Open,
    Received,
    Cancelled,
}

/// <summary>
/// Отметка «Заказано» по товару 1С: сколько заказали у поставщика, когда и когда ждём. Открытый заказ уменьшает «сколько заказать» в плане
/// закупок и не даёт товару снова попасть в «Заказать сейчас», пока он едет. Закупки 1С после даты заказа гасят его сами (по порядку
/// заказов); без 1С приход отмечают вручную.
/// </summary>
public class CrmGoodsOrder : Entity
{
    /// <summary>Номенклатура 1С (SourceEntityId).</summary>
    public required string ItemSourceId { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>Дата заказа: закупки 1С с этой даты засчитываются в приход по заказу.</summary>
    public DateOnly OrderedOn { get; set; }

    /// <summary>Когда ждём на складе; пусто — не известно.</summary>
    public DateOnly? ExpectedOn { get; set; }

    /// <summary>Поставщик — как в плане закупок (название).</summary>
    public string? Supplier { get; set; }

    public string? Note { get; set; }

    public CrmGoodsOrderStatus Status { get; set; } = CrmGoodsOrderStatus.Open;

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedById { get; set; }
    public User? ClosedBy { get; set; }
}

/// <summary>
/// Продажа товара из файла (журнал продаж), пока 1С не подключена: дата, товар, количество (возврат — минус), выручка в сумах. Берётся для
/// расхода, только пока в 1С нет проведённых продаж; файл заменяет продажи за свой период целиком.
/// </summary>
public class CrmGoodsFileSale
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Номенклатура (SourceEntityId): товар 1С или из файла остатков.</summary>
    public required string ItemSourceId { get; set; }

    public DateOnly Date { get; set; }
    public decimal Quantity { get; set; }

    /// <summary>Выручка в сумах; пусто — в файле суммы нет.</summary>
    public decimal? Revenue { get; set; }

    public string? Number { get; set; }
    public string? Customer { get; set; }

    public DateTimeOffset LoadedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? LoadedById { get; set; }
}

/// <summary>Уведомление «пора заказать» по товару отправлено: одно на каждый раз, когда товар попал в «Заказать сейчас»; вышел — запись удаляется.</summary>
public class CrmGoodsAlert
{
    public required string ItemSourceId { get; set; }
    public DateTimeOffset NotifiedAt { get; set; } = DateTimeOffset.UtcNow;
}
