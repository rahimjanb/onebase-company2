namespace OneBase.Application.Crm;

// ВЭД и партии — ответы и формы api/crm/shipments/* и api/crm/lots/*. Суммы в сумах пересчитаны по курсу (сделки, партии) или курсу плана
// («Финансы → Платёжный календарь»); нет курса — null и валюта в MissingRates.

// ---------- Поставки по сделкам ----------

/// <summary>
/// Поставка: сделка, клиент, производитель, менеджер; этап (ordered — заказано у завода, transit — в пути, customs — на таможне, cleared —
/// растаможено, delivered — доставлено клиенту, cancelled — отменено), опоздание (следующая плановая дата прошла), следующая плановая дата; инвойс,
/// условия, перевозчик, номера; даты — план и факт; затраты по валютам и в сумах; дней в пути.
/// </summary>
public sealed record ShipmentRow(
    Guid Id,
    CrmRef Deal,
    CrmRef Client,
    CrmRef? Manufacturer,
    CrmRef? Manager,
    string Title,
    string Stage,
    bool Late,
    int? LateDays,
    DateOnly? NextDate,
    string? InvoiceNumber,
    decimal? InvoiceAmount,
    string InvoiceCurrency,
    string? Incoterms,
    string? Carrier,
    string? TrackingNumber,
    string? CustomsDeclaration,
    DateOnly? OrderedOn,
    DateOnly? ShipPlanned,
    DateOnly? ShippedOn,
    DateOnly? ArrivalPlanned,
    DateOnly? ArrivedOn,
    DateOnly? ClearedOn,
    DateOnly? DeliveryPlanned,
    DateOnly? DeliveredOn,
    bool Cancelled,
    IReadOnlyList<CrmMoney> Costs,
    decimal? CostsUzs,
    int? TransitDays,
    string? Notes,
    bool CanEdit);

/// <summary>Поставки по этапам (без отменённых), опаздывают, доставлено в этом месяце.</summary>
public sealed record ShipmentTotals(int Ordered, int Transit, int Customs, int Cleared, int Late, int DeliveredThisMonth);

/// <summary>Страница поставок; SeesCost — есть право «CRM: себестоимость, маржа и закупка» (без него инвойса и затрат в строках нет).</summary>
public sealed record ShipmentPage(IReadOnlyList<ShipmentRow> Items, int Total, int Page, int PageSize, ShipmentTotals Totals, bool SeesCost = true);

/// <summary>Отбор поставок: текст, этап (active — не доставленные и не отменённые; all; или этап), опаздывают, сделка, мои сделки.</summary>
public sealed record ShipmentSearch(string? Search = null, string? Stage = null, bool LateOnly = false, Guid? DealId = null, bool Mine = false, int Page = 1, int PageSize = 50);

public sealed record ShipmentCostRow(Guid Id, string Kind, decimal Amount, string Currency, decimal? AmountUzs, DateOnly? Date, string? Note);

/// <summary>
/// Карточка поставки: строка, затраты, экономика в сумах — сумма сделки, инвойс завода, затраты, полная себестоимость (инвойс + затраты),
/// маржа (сделка − себестоимость); нет курса — null и валюта в MissingRates. Другие поставки этой сделки. SeesCost — у пользователя есть право
/// «CRM: себестоимость, маржа и закупка»; без него инвойса, затрат, себестоимости и маржи в ответе нет.
/// </summary>
public sealed record ShipmentCard(ShipmentRow Shipment, IReadOnlyList<ShipmentCostRow> Costs, CrmMoney DealAmount, decimal? DealUzs, decimal? InvoiceUzs, decimal? CostsUzs,
    decimal? LandedUzs, decimal? MarginUzs, IReadOnlyList<string> MissingRates, IReadOnlyList<CrmRef> OtherShipments, bool SeesCost = true);

/// <summary>Поставка: сделка (при изменении не меняется), что везём, инвойс, условия, перевозчик, номера, даты (план и факт), отменена, примечание.</summary>
public sealed record ShipmentInput(
    Guid? DealId,
    string? Title,
    string? InvoiceNumber,
    decimal? InvoiceAmount,
    string? InvoiceCurrency,
    string? Incoterms,
    string? Carrier,
    string? TrackingNumber,
    string? CustomsDeclaration,
    DateOnly? OrderedOn,
    DateOnly? ShipPlanned,
    DateOnly? ShippedOn,
    DateOnly? ArrivalPlanned,
    DateOnly? ArrivedOn,
    DateOnly? ClearedOn,
    DateOnly? DeliveryPlanned,
    DateOnly? DeliveredOn,
    bool Cancelled = false,
    string? Notes = null);

public sealed record ShipmentCostInput(string? Kind, decimal? Amount, string? Currency, DateOnly? Date, string? Note);

// ---------- Партии сырья ----------

/// <summary>
/// Партия: номер, продукт, поставщик, страна, договор, направление, ответственный; цена за кг, курс (свой или плана — RateFromPlan); кг по
/// договору, по фурам (всего, прибыло, в пути), продано, на складе (прибыло − продано), можно продать (вес фур или договора − продано);
/// закупка и логистика в сумах, себестоимость кг, выручка, валовая прибыль; долг покупателей и просрочка по продажам партии.
/// </summary>
public sealed record LotRow(
    Guid Id,
    int Number,
    string Product,
    string? Supplier,
    string? Country,
    string? ContractNumber,
    CrmRef? Direction,
    CrmRef? Manager,
    string Currency,
    decimal PricePerKg,
    decimal? Rate,
    bool RateFromPlan,
    decimal ContractKg,
    decimal TruckKg,
    decimal ArrivedKg,
    decimal InTransitKg,
    decimal SoldKg,
    decimal StockKg,
    decimal AvailableKg,
    decimal? PurchaseUzs,
    decimal Logistics,
    decimal? CostPerKg,
    decimal Revenue,
    decimal? Gross,
    decimal Debt,
    decimal Overdue,
    int Trucks,
    DateOnly OrderedOn,
    bool Closed,
    string? Notes,
    bool CanEdit);

/// <summary>Открытые партии: в пути и на складе, кг; продано в этом месяце, кг; долг и просрочка покупателей по партиям.</summary>
public sealed record LotTotals(int Open, decimal InTransitKg, decimal StockKg, decimal SoldKgThisMonth, decimal Debt, decimal Overdue);

public sealed record LotPage(IReadOnlyList<LotRow> Items, int Total, int Page, int PageSize, LotTotals Totals);

public sealed record LotSearch(string? Search = null, string? Status = null, Guid? DirectionId = null, int Page = 1, int PageSize = 50);

public sealed record LotTruckRow(Guid Id, string Plate, decimal Kg, DateOnly? DepartedOn, DateOnly? ArrivedOn, decimal Freight, decimal Customs, decimal OtherCosts, string? Note);

/// <summary>Продажа партии — отгрузка журнала продаж: покупатель, дата, кг, цена, сумма, срок оплаты, оплачено и долг по журналу, просрочка.</summary>
public sealed record LotSaleRow(Guid Id, CrmRef Client, DateOnly Date, decimal Kg, decimal? Price, decimal Amount, DateOnly DueDate, decimal Paid, decimal Debt, bool Overdue,
    string? DocumentNumber);

public sealed record LotCard(LotRow Lot, IReadOnlyList<LotTruckRow> Trucks, IReadOnlyList<LotSaleRow> Sales);

public sealed record LotInput(
    string? Product,
    string? Supplier,
    string? Country,
    string? ContractNumber,
    Guid? DirectionId,
    Guid? ManagerId,
    string? Currency,
    decimal? PricePerKg,
    decimal? ExchangeRate,
    decimal? ContractKg,
    DateOnly? OrderedOn,
    bool Closed = false,
    string? Notes = null);

public sealed record LotTruckInput(string? Plate, decimal? Kg, DateOnly? DepartedOn, DateOnly? ArrivedOn, decimal? Freight, decimal? Customs, decimal? OtherCosts, string? Note);

/// <summary>Продать из партии: покупатель, дата, кг, цена за кг (сум), срок оплаты (пусто — отсрочка клиента), номер накладной, примечание.</summary>
public sealed record LotSaleInput(Guid? ClientId, DateOnly? Date, decimal? Kg, decimal? PricePerKg, DateOnly? DueDate, string? DocumentNumber, string? Notes);
