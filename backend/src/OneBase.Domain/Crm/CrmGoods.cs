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
