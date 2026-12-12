using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

// ВЭД и партии (схема crm): поставки оборудования по сделкам (завод → таможня → клиент) с затратами; партии сырья (птица) — фуры,
// логистика, остаток в кг; продажи партии — отгрузки журнала продаж (CrmSale.LotId), долги и оплаты покупателей считаются там же.

/// <summary>
/// Поставка по сделке: инвойс завода, условия и перевозчик, ГТД; даты — план и факт: отгрузка с завода, прибытие, растаможка, доставка
/// клиенту. Этап поставки — по последней фактической дате; отменённая — Cancelled.
/// </summary>
public class CrmShipment : Entity
{
    public Guid DealId { get; set; }
    public CrmDeal? Deal { get; set; }

    /// <summary>Что везём: «Линия куттер + шприц», «Запчасти по проформе 15».</summary>
    public required string Title { get; set; }

    public string? InvoiceNumber { get; set; }

    /// <summary>Сумма инвойса завода (закупка) в его валюте.</summary>
    public decimal? InvoiceAmount { get; set; }

    public string InvoiceCurrency { get; set; } = "EUR";

    /// <summary>Условия поставки: EXW, FCA, CPT, DAP…</summary>
    public string? Incoterms { get; set; }

    public string? Carrier { get; set; }

    /// <summary>Номер CMR, коносамента, AWB или трек-номер.</summary>
    public string? TrackingNumber { get; set; }

    /// <summary>Номер грузовой таможенной декларации.</summary>
    public string? CustomsDeclaration { get; set; }

    public DateOnly? OrderedOn { get; set; }
    public DateOnly? ShipPlanned { get; set; }
    public DateOnly? ShippedOn { get; set; }
    public DateOnly? ArrivalPlanned { get; set; }
    public DateOnly? ArrivedOn { get; set; }
    public DateOnly? ClearedOn { get; set; }
    public DateOnly? DeliveryPlanned { get; set; }
    public DateOnly? DeliveredOn { get; set; }

    public bool Cancelled { get; set; }
    public string? Notes { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public List<CrmShipmentCost> Costs { get; set; } = [];
}

/// <summary>Статья затрат поставки: фрахт, пошлина, НДС на импорт, брокер, сертификация, хранение, страховка, доставка по Узбекистану, прочее.</summary>
public enum CrmShipmentCostKind
{
    Freight,
    Duty,
    ImportVat,
    Broker,
    Certification,
    Storage,
    Insurance,
    LocalDelivery,
    Other,
}

/// <summary>Затрата поставки: статья, сумма в своей валюте, дата, примечание.</summary>
public class CrmShipmentCost : Entity
{
    public Guid ShipmentId { get; set; }
    public CrmShipment? Shipment { get; set; }
    public CrmShipmentCostKind Kind { get; set; } = CrmShipmentCostKind.Other;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "UZS";
    public DateOnly? Date { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// Партия сырья: номер (сквозной), продукт, поставщик, страна, договор, направление, ответственный; цена за кг в валюте договора и курс к суму;
/// по договору — кг. Фуры — фактический вес, отправка и прибытие, логистика. Продажи — отгрузки журнала продаж с этой партией. Закрыта — продана
/// или списана.
/// </summary>
public class CrmLot : Entity
{
    public int Number { get; set; }
    public required string Product { get; set; }
    public string? Supplier { get; set; }
    public string? Country { get; set; }
    public string? ContractNumber { get; set; }

    public Guid? DirectionId { get; set; }
    public CrmDictionaryItem? Direction { get; set; }

    public Guid? ManagerId { get; set; }
    public User? Manager { get; set; }

    public string Currency { get; set; } = "USD";
    public decimal PricePerKg { get; set; }

    /// <summary>Курс валюты договора к суму (сумов за единицу); пусто — курс плана («Финансы → Платёжный календарь»).</summary>
    public decimal? ExchangeRate { get; set; }

    /// <summary>Кг по договору; фактический вес — по фурам.</summary>
    public decimal ContractKg { get; set; }

    public DateOnly OrderedOn { get; set; }
    public bool Closed { get; set; }
    public string? Notes { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public List<CrmLotTruck> Trucks { get; set; } = [];
}

/// <summary>Фура партии: госномер, вес, отправка и прибытие; фрахт, таможня и прочие расходы — в сумах.</summary>
public class CrmLotTruck : Entity
{
    public Guid LotId { get; set; }
    public CrmLot? Lot { get; set; }
    public required string Plate { get; set; }
    public decimal Kg { get; set; }
    public DateOnly? DepartedOn { get; set; }
    public DateOnly? ArrivedOn { get; set; }
    public decimal Freight { get; set; }
    public decimal Customs { get; set; }
    public decimal OtherCosts { get; set; }
    public string? Note { get; set; }
}
