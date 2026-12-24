using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// ВЭД и партии: поставки оборудования по сделкам (даты завода, прибытия, растаможки, доставки; затраты; полная себестоимость и маржа сделки)
/// и партии сырья (фуры, логистика, остаток в кг, себестоимость кг; продажа — отгрузка в журнал продаж, долги покупателей — по журналу).
/// Смотреть — crm.use; менять поставку — менеджер сделки или руководитель продаж; партию — её ответственный или руководитель продаж.
/// Закупочные суммы поставки — инвойс завода, затраты, себестоимость и маржа — только с правом «CRM: себестоимость, маржа и закупка» (seesCost: его
/// передаёт API; внутренние вызовы без него видят всё): без права их нет в ответе, затраты не меняются, а правка поставки не трогает инвойс.
/// </summary>
public sealed partial class CrmService
{
    /// <summary>Этапы поставки по порядку.</summary>
    public static readonly string[] ShipmentStages = ["ordered", "transit", "customs", "cleared", "delivered", "cancelled"];

    /// <summary>Этап поставки — по последней фактической дате.</summary>
    public static string ShipmentStage(bool cancelled, DateOnly? shipped, DateOnly? arrived, DateOnly? cleared, DateOnly? delivered) =>
        cancelled ? "cancelled"
        : delivered is not null ? "delivered"
        : cleared is not null ? "cleared"
        : arrived is not null ? "customs"
        : shipped is not null ? "transit"
        : "ordered";

    /// <summary>Следующая плановая дата этапа: заказано — отгрузка с завода, в пути — прибытие, на таможне и растаможено — доставка клиенту.</summary>
    public static DateOnly? ShipmentNextDate(string stage, DateOnly? shipPlanned, DateOnly? arrivalPlanned, DateOnly? deliveryPlanned) => stage switch
    {
        "ordered" => shipPlanned,
        "transit" => arrivalPlanned,
        "customs" or "cleared" => deliveryPlanned,
        _ => null,
    };

    // ---------- Поставки ----------

    private sealed class ShipmentData
    {
        public required CrmShipment S { get; init; }
        public required List<CrmShipmentCost> Costs { get; init; }
        public required string DealTitle { get; init; }
        public required string DealCurrency { get; init; }
        public decimal DealAmount { get; init; }
        public decimal? DealRate { get; init; }
        public Guid ClientId { get; init; }
        public required string ClientName { get; init; }
        public Guid? ManufacturerId { get; init; }
        public string? ManufacturerName { get; init; }
        public Guid? ManagerId { get; init; }
        public string? ManagerName { get; init; }
    }

    private IQueryable<ShipmentData> ShipmentQuery() =>
        db.CrmShipments.AsNoTracking().Select(s => new ShipmentData
        {
            S = s, Costs = s.Costs.ToList(), DealTitle = s.Deal!.Title, DealCurrency = s.Deal.Currency, DealAmount = s.Deal.Amount, DealRate = s.Deal.ExchangeRate, ClientId = s.Deal.ClientId,
            ClientName = s.Deal.Client!.Name, ManufacturerId = s.Deal.ManufacturerId, ManufacturerName = s.Deal.Manufacturer!.Name, ManagerId = s.Deal.ManagerId,
            ManagerName = s.Deal.Manager!.FullName,
        });

    private static decimal? Uzs(decimal amount, string currency, IReadOnlyDictionary<string, decimal> rates, decimal? own = null) =>
        currency == "UZS" ? amount : own is { } r ? Math.Round(amount * r, 2) : rates.TryGetValue(currency, out var rate) ? Math.Round(amount * rate, 2) : null;

    private ShipmentRow ShipmentRowOf(CrmContext ctx, ShipmentData d, IReadOnlyDictionary<string, decimal> rates, bool seesCost = true)
    {
        var s = d.S;
        var today = Today;
        var stage = ShipmentStage(s.Cancelled, s.ShippedOn, s.ArrivedOn, s.ClearedOn, s.DeliveredOn);
        var next = ShipmentNextDate(stage, s.ShipPlanned, s.ArrivalPlanned, s.DeliveryPlanned);
        var late = next is { } n && n < today;
        var costs = d.Costs.GroupBy(c => c.Currency).OrderBy(g => g.Key).Select(g => new CrmMoney(g.Key, g.Sum(c => c.Amount))).ToList();
        var uzs = d.Costs.Select(c => Uzs(c.Amount, c.Currency, rates)).ToList();
        var transitEnd = s.ArrivedOn ?? (stage == "transit" ? today : (DateOnly?)null);
        int? transit = s.ShippedOn is { } shipped && transitEnd is { } end ? end.DayNumber - shipped.DayNumber : null;
        return new ShipmentRow(s.Id, new CrmRef(s.DealId, d.DealTitle), new CrmRef(d.ClientId, d.ClientName), Ref(d.ManufacturerId, d.ManufacturerName), Ref(d.ManagerId, d.ManagerName),
            s.Title, stage, late, late ? today.DayNumber - next!.Value.DayNumber : null, next, s.InvoiceNumber, seesCost ? s.InvoiceAmount : null, s.InvoiceCurrency,
            s.Incoterms, s.Carrier, s.TrackingNumber, s.CustomsDeclaration, s.OrderedOn, s.ShipPlanned, s.ShippedOn, s.ArrivalPlanned, s.ArrivedOn, s.ClearedOn,
            s.DeliveryPlanned, s.DeliveredOn, s.Cancelled, seesCost ? costs : [], seesCost && uzs.All(x => x is not null) ? uzs.Sum() : null, transit, s.Notes,
            CanEdit(ctx, d.ManagerId));
    }

    public async Task<ShipmentPage> SearchShipmentsAsync(CrmContext ctx, ShipmentSearch search, CancellationToken ct, bool seesCost = true)
    {
        var q = ShipmentQuery();
        if (search.DealId is { } deal)
        {
            q = q.Where(x => x.S.DealId == deal);
        }

        if (search.Mine)
        {
            q = q.Where(x => x.ManagerId == ctx.UserId);
        }

        if (!string.IsNullOrWhiteSpace(search.Search))
        {
            var text = search.Search.Trim().ToLower();
            q = q.Where(x => x.S.Title.ToLower().Contains(text) || x.DealTitle.ToLower().Contains(text) || x.ClientName.ToLower().Contains(text)
                             || (x.S.InvoiceNumber != null && x.S.InvoiceNumber.ToLower().Contains(text)) || (x.S.TrackingNumber != null && x.S.TrackingNumber.ToLower().Contains(text))
                             || (x.S.CustomsDeclaration != null && x.S.CustomsDeclaration.ToLower().Contains(text))
                             || (x.ManufacturerName != null && x.ManufacturerName.ToLower().Contains(text)));
        }

        var rates = await RatesAsync(ct);
        var all = (await q.ToListAsync(ct)).Select(d => ShipmentRowOf(ctx, d, rates, seesCost)).ToList();
        var month = new DateOnly(Today.Year, Today.Month, 1);
        var totals = new ShipmentTotals(all.Count(r => r.Stage == "ordered"), all.Count(r => r.Stage == "transit"), all.Count(r => r.Stage == "customs"),
            all.Count(r => r.Stage == "cleared"), all.Count(r => r.Late), all.Count(r => r.DeliveredOn >= month));
        var stage = search.Stage?.Trim().ToLowerInvariant();
        IEnumerable<ShipmentRow> rows = stage switch
        {
            null or "" or "active" => all.Where(r => r.Stage is not ("delivered" or "cancelled")),
            "all" => all,
            _ when ShipmentStages.Contains(stage) => all.Where(r => r.Stage == stage),
            _ => throw new FieldValidationException("Этап поставки: active, all, ordered, transit, customs, cleared, delivered или cancelled."),
        };
        if (search.LateOnly)
        {
            rows = rows.Where(r => r.Late);
        }

        var list = rows.OrderByDescending(r => r.Late).ThenBy(r => Array.IndexOf(ShipmentStages, r.Stage)).ThenBy(r => r.NextDate ?? DateOnly.MaxValue)
            .ThenByDescending(r => r.DeliveredOn).ThenBy(r => r.Deal.Name).ToList();
        var pageSize = Math.Clamp(search.PageSize, 5, 200);
        var page = Math.Max(search.Page, 1);
        return new ShipmentPage(list.Skip((page - 1) * pageSize).Take(pageSize).ToList(), list.Count, page, pageSize, totals, seesCost);
    }

    public async Task<ShipmentCard> GetShipmentAsync(CrmContext ctx, Guid id, CancellationToken ct, bool seesCost = true)
    {
        var data = await ShipmentQuery().FirstOrDefaultAsync(x => x.S.Id == id, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        var rates = await RatesAsync(ct);
        var row = ShipmentRowOf(ctx, data, rates, seesCost);
        var missing = new SortedSet<string>();
        decimal? ToUzs(decimal amount, string currency, decimal? own = null)
        {
            var value = Uzs(amount, currency, rates, own);
            if (value is null)
            {
                missing.Add(currency);
            }

            return value;
        }

        var costs = data.Costs.OrderBy(c => c.Date ?? DateOnly.MaxValue).ThenBy(c => c.CreatedAt)
            .Select(c => new ShipmentCostRow(c.Id, c.Kind.ToString(), c.Amount, c.Currency, ToUzs(c.Amount, c.Currency), c.Date, c.Note)).ToList();
        var dealUzs = ToUzs(data.DealAmount, data.DealCurrency, data.DealCurrency == "UZS" ? null : data.DealRate);
        var invoiceUzs = data.S.InvoiceAmount is { } invoice
            ? ToUzs(invoice, data.S.InvoiceCurrency, data.S.InvoiceCurrency == data.DealCurrency && data.DealCurrency != "UZS" ? data.DealRate : null)
            : null;
        var costsUzs = costs.All(c => c.AmountUzs is not null) ? costs.Sum(c => c.AmountUzs!.Value) : (decimal?)null;
        var landed = invoiceUzs is { } i && costsUzs is { } c ? i + c : (decimal?)null;
        var others = await db.CrmShipments.AsNoTracking().Where(s => s.DealId == data.S.DealId && s.Id != id).OrderBy(s => s.CreatedAt)
            .Select(s => new CrmRef(s.Id, s.Title)).ToListAsync(ct);
        if (!seesCost)
        {
            return new ShipmentCard(row, [], new CrmMoney(data.DealCurrency, data.DealAmount), dealUzs, null, null, null, null,
                data.DealCurrency == "UZS" || data.DealRate is not null || rates.ContainsKey(data.DealCurrency) ? [] : [data.DealCurrency], others, false);
        }

        return new ShipmentCard(row, costs, new CrmMoney(data.DealCurrency, data.DealAmount), dealUzs, invoiceUzs, costsUzs, landed,
            dealUzs is { } deal && landed is { } l ? deal - l : null, missing.ToList(), others);
    }

    public async Task<Guid> CreateShipmentAsync(CrmContext ctx, ShipmentInput input, CancellationToken ct, bool seesCost = true)
    {
        var dealId = input.DealId ?? throw new FieldValidationException("Выберите сделку.");
        var deal = await db.CrmDeals.AsNoTracking().FirstOrDefaultAsync(d => d.Id == dealId, ct) ?? throw new FieldValidationException("Сделка не найдена.");
        RequireEdit(ctx, deal.ManagerId, "Сделку");
        var shipment = new CrmShipment { DealId = dealId, Title = "", CreatedById = ctx.UserId, InvoiceCurrency = deal.Currency };
        ApplyShipment(shipment, input, true, seesCost);
        db.CrmShipments.Add(shipment);
        Audit(ctx, "crm.shipment.create", "crm.deal", dealId, new { Shipment = shipment.Id, shipment.Title });
        await db.SaveChangesAsync(ct);
        return shipment.Id;
    }

    public async Task UpdateShipmentAsync(CrmContext ctx, Guid id, ShipmentInput input, CancellationToken ct, bool seesCost = true)
    {
        var shipment = await db.CrmShipments.Include(s => s.Deal).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        RequireEdit(ctx, shipment.Deal!.ManagerId, "Сделку");
        ApplyShipment(shipment, input, false, seesCost);
        shipment.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.shipment.update", "crm.deal", shipment.DealId,
            new { Shipment = shipment.Id, Stage = ShipmentStage(shipment.Cancelled, shipment.ShippedOn, shipment.ArrivedOn, shipment.ClearedOn, shipment.DeliveredOn) });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteShipmentAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var shipment = await db.CrmShipments.Include(s => s.Deal).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        RequireEdit(ctx, shipment.Deal!.ManagerId, "Сделку");
        db.CrmShipments.Remove(shipment);
        Audit(ctx, "crm.shipment.delete", "crm.deal", shipment.DealId, new { Shipment = shipment.Id, shipment.Title });
        await db.SaveChangesAsync(ct);
    }

    private void ApplyShipment(CrmShipment s, ShipmentInput input, bool creating, bool seesCost)
    {
        var today = Today;
        DateOnly? Check(DateOnly? date, string what, bool actual)
        {
            if (date is not { } d)
            {
                return null;
            }

            if (actual && d > today)
            {
                throw new FieldValidationException($"{what} — фактическая дата, она не может быть в будущем.");
            }

            if (d.DayNumber < today.DayNumber - 3 * 366 || d.DayNumber > today.DayNumber + 2 * 366)
            {
                throw new FieldValidationException($"{what} — не раньше трёх лет назад и не дальше двух лет вперёд.");
            }

            return d;
        }

        void After(DateOnly? later, DateOnly? earlier, string message)
        {
            if (later is { } l && earlier is { } e && l < e)
            {
                throw new FieldValidationException(message);
            }
        }

        s.Title = Required(input.Title, 300, "Что везём");
        s.InvoiceNumber = Text(input.InvoiceNumber, 100, "Номер инвойса");
        // Без права на себестоимость сумму инвойса не видно в форме — её и не меняют (пустое поле не стирает сумму).
        if (seesCost)
        {
            if (input.InvoiceAmount is < 0 or >= MaxValue)
            {
                throw new FieldValidationException("Сумма инвойса указана неверно.");
            }

            s.InvoiceAmount = input.InvoiceAmount is { } amount ? Math.Round(amount, 2) : null;
            if (input.InvoiceCurrency is not null)
            {
                s.InvoiceCurrency = PlanCurrency(input.InvoiceCurrency);
            }
        }

        s.Incoterms = Text(input.Incoterms, 16, "Условия поставки")?.ToUpperInvariant();
        (s.Carrier, s.TrackingNumber, s.CustomsDeclaration) = (Text(input.Carrier, 200, "Перевозчик"), Text(input.TrackingNumber, 100, "Номер CMR или трек-номер"),
            Text(input.CustomsDeclaration, 100, "Номер ГТД"));
        var ordered = Check(input.OrderedOn, "Дата заказа", true);
        var (shipPlanned, arrivalPlanned, deliveryPlanned) = (Check(input.ShipPlanned, "Плановая отгрузка с завода", false),
            Check(input.ArrivalPlanned, "Плановое прибытие", false), Check(input.DeliveryPlanned, "Плановая доставка клиенту", false));
        var (shipped, arrived, cleared, delivered) = (Check(input.ShippedOn, "Отгрузка с завода", true), Check(input.ArrivedOn, "Прибытие", true),
            Check(input.ClearedOn, "Растаможка", true), Check(input.DeliveredOn, "Доставка клиенту", true));
        if (arrived is not null && shipped is null)
        {
            throw new FieldValidationException("Сначала укажите дату отгрузки с завода.");
        }

        if (cleared is not null && arrived is null)
        {
            throw new FieldValidationException("Сначала укажите дату прибытия.");
        }

        After(shipped, ordered, "Отгрузка с завода — не раньше заказа.");
        After(arrived, shipped, "Прибытие — не раньше отгрузки с завода.");
        After(cleared, arrived, "Растаможка — не раньше прибытия.");
        After(delivered, cleared ?? arrived ?? shipped ?? ordered, "Доставка клиенту — не раньше предыдущего этапа.");
        After(arrivalPlanned, shipPlanned, "Плановое прибытие — не раньше плановой отгрузки.");
        After(deliveryPlanned, arrivalPlanned ?? shipPlanned, "Плановая доставка — не раньше планового прибытия.");
        (s.OrderedOn, s.ShipPlanned, s.ShippedOn, s.ArrivalPlanned, s.ArrivedOn, s.ClearedOn, s.DeliveryPlanned, s.DeliveredOn) =
            (ordered ?? (creating ? today : null), shipPlanned, shipped, arrivalPlanned, arrived, cleared, deliveryPlanned, delivered);
        s.Cancelled = input.Cancelled;
        s.Notes = Text(input.Notes, 4000, "Примечание");
    }

    public async Task<Guid> AddShipmentCostAsync(CrmContext ctx, Guid shipmentId, ShipmentCostInput input, CancellationToken ct, bool seesCost = true)
    {
        RequireShipmentCost(seesCost);
        var shipment = await db.CrmShipments.Include(s => s.Deal).FirstOrDefaultAsync(s => s.Id == shipmentId, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        RequireEdit(ctx, shipment.Deal!.ManagerId, "Сделку");
        var cost = new CrmShipmentCost { ShipmentId = shipmentId };
        ApplyShipmentCost(cost, input);
        db.CrmShipmentCosts.Add(cost);
        Audit(ctx, "crm.shipment.cost", "crm.deal", shipment.DealId, new { Shipment = shipmentId, Kind = cost.Kind.ToString(), cost.Amount, cost.Currency });
        await db.SaveChangesAsync(ct);
        return cost.Id;
    }

    public async Task UpdateShipmentCostAsync(CrmContext ctx, Guid id, ShipmentCostInput input, CancellationToken ct, bool seesCost = true)
    {
        RequireShipmentCost(seesCost);
        var cost = await db.CrmShipmentCosts.Include(c => c.Shipment!.Deal).FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new FieldNotFoundException("Затрата не найдена.");
        RequireEdit(ctx, cost.Shipment!.Deal!.ManagerId, "Сделку");
        ApplyShipmentCost(cost, input);
        cost.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.shipment.cost", "crm.deal", cost.Shipment.DealId, new { Shipment = cost.ShipmentId, Kind = cost.Kind.ToString(), cost.Amount, cost.Currency });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteShipmentCostAsync(CrmContext ctx, Guid id, CancellationToken ct, bool seesCost = true)
    {
        RequireShipmentCost(seesCost);
        var cost = await db.CrmShipmentCosts.Include(c => c.Shipment!.Deal).FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new FieldNotFoundException("Затрата не найдена.");
        RequireEdit(ctx, cost.Shipment!.Deal!.ManagerId, "Сделку");
        db.CrmShipmentCosts.Remove(cost);
        Audit(ctx, "crm.shipment.cost.delete", "crm.deal", cost.Shipment.DealId, new { Shipment = cost.ShipmentId, Kind = cost.Kind.ToString(), cost.Amount, cost.Currency });
        await db.SaveChangesAsync(ct);
    }

    private static void RequireShipmentCost(bool seesCost)
    {
        if (!seesCost)
        {
            throw new FieldForbiddenException("Затраты поставки видны и меняются только с правом «CRM: себестоимость, маржа и закупка».");
        }
    }

    private void ApplyShipmentCost(CrmShipmentCost cost, ShipmentCostInput input)
    {
        cost.Kind = Parse<CrmShipmentCostKind>(input.Kind, "Статья затрат") ?? CrmShipmentCostKind.Other;
        cost.Amount = PlanAmount(input.Amount, "Укажите сумму затраты.");
        cost.Currency = PlanCurrency(input.Currency ?? "UZS");
        if (input.Date is { } date && Math.Abs(date.DayNumber - Today.DayNumber) > 3 * 366)
        {
            throw new FieldValidationException("Дата затраты указана неверно.");
        }

        (cost.Date, cost.Note) = (input.Date, Text(input.Note, 500, "Примечание"));
    }

    // ---------- Партии сырья ----------

    private sealed class LotData
    {
        public required CrmLot L { get; init; }
        public required List<CrmLotTruck> Trucks { get; init; }
        public string? DirectionName { get; init; }
        public string? ManagerName { get; init; }
    }

    private sealed class LotSaleData
    {
        public Guid Id { get; init; }
        public Guid LotId { get; init; }
        public Guid ClientId { get; init; }
        public required string ClientName { get; init; }
        public DateOnly Date { get; init; }
        public decimal Quantity { get; init; }
        public decimal? Price { get; init; }
        public decimal Amount { get; init; }
        public DateOnly DueDate { get; init; }
        public string? DocumentNumber { get; init; }
    }

    private IQueryable<LotData> LotQuery() =>
        db.CrmLots.AsNoTracking().Select(l => new LotData { L = l, Trucks = l.Trucks.ToList(), DirectionName = l.Direction!.Name, ManagerName = l.Manager!.FullName });

    private async Task<(List<LotSaleData> Sales, Dictionary<Guid, decimal> Remaining)> LotSalesAsync(IReadOnlyCollection<Guid> lotIds, CancellationToken ct)
    {
        var sales = await db.CrmSales.AsNoTracking().Where(s => s.LotId != null && lotIds.Contains(s.LotId.Value))
            .Select(s => new LotSaleData
            {
                Id = s.Id, LotId = s.LotId!.Value, ClientId = s.ClientId, ClientName = s.Client!.Name, Date = s.Date, Quantity = s.Quantity, Price = s.Price, Amount = s.Amount,
                DueDate = s.DueDate, DocumentNumber = s.DocumentNumber,
            }).ToListAsync(ct);
        var ledger = await LedgerAsync(sales.Select(s => s.ClientId).Distinct().ToList(), ct);
        var ids = sales.Select(s => s.Id).ToHashSet();
        return (sales, ledger.Open().Where(x => ids.Contains(x.Sale.Id)).ToDictionary(x => x.Sale.Id, x => x.Remaining));
    }

    private LotRow LotRowOf(CrmContext ctx, LotData d, IReadOnlyList<LotSaleData> sales, IReadOnlyDictionary<Guid, decimal> remaining, IReadOnlyDictionary<string, decimal> rates)
    {
        var l = d.L;
        var today = Today;
        var truckKg = d.Trucks.Sum(t => t.Kg);
        var arrivedKg = d.Trucks.Where(t => t.ArrivedOn != null).Sum(t => t.Kg);
        var soldKg = sales.Sum(s => s.Quantity);
        var basisKg = truckKg > 0 ? truckKg : l.ContractKg;
        var planRate = l.Currency == "UZS" ? 1 : rates.TryGetValue(l.Currency, out var r) ? r : (decimal?)null;
        var rate = l.Currency == "UZS" ? 1 : l.ExchangeRate ?? planRate;
        var purchase = rate is { } x ? Math.Round(basisKg * l.PricePerKg * x, 2) : (decimal?)null;
        var logistics = d.Trucks.Sum(t => t.Freight + t.Customs + t.OtherCosts);
        var costPerKg = purchase is { } p && basisKg > 0 ? Math.Round((p + logistics) / basisKg, 2) : (decimal?)null;
        var revenue = sales.Sum(s => s.Amount);
        var debt = sales.Sum(s => remaining.GetValueOrDefault(s.Id));
        var overdue = sales.Where(s => s.DueDate < today).Sum(s => remaining.GetValueOrDefault(s.Id));
        // На складе — прибывшее минус проданное, не меньше нуля: продать можно и из фуры в пути (тогда склад пуст, а в пути — по фурам).
        return new LotRow(l.Id, l.Number, l.Product, l.Supplier, l.Country, l.ContractNumber, Ref(l.DirectionId, d.DirectionName), Ref(l.ManagerId, d.ManagerName), l.Currency,
            l.PricePerKg, rate, l.Currency != "UZS" && l.ExchangeRate is null && planRate is not null, l.ContractKg, truckKg, arrivedKg, truckKg - arrivedKg, soldKg,
            Math.Max(arrivedKg - soldKg, 0), basisKg - soldKg, purchase, logistics, costPerKg, revenue, costPerKg is { } c ? Math.Round(revenue - soldKg * c, 2) : null, debt, overdue,
            d.Trucks.Count, l.OrderedOn, l.Closed, l.Notes, CanEdit(ctx, l.ManagerId));
    }

    public async Task<LotPage> SearchLotsAsync(CrmContext ctx, LotSearch search, CancellationToken ct)
    {
        var q = LotQuery();
        if (search.DirectionId is { } direction)
        {
            q = q.Where(x => x.L.DirectionId == direction);
        }

        if (!string.IsNullOrWhiteSpace(search.Search))
        {
            var text = search.Search.Trim().TrimStart('№', '#').Trim().ToLower();
            var number = int.TryParse(text, out var n) ? n : -1;
            q = q.Where(x => x.L.Number == number || x.L.Product.ToLower().Contains(text) || (x.L.Supplier != null && x.L.Supplier.ToLower().Contains(text))
                             || (x.L.ContractNumber != null && x.L.ContractNumber.ToLower().Contains(text)));
        }

        var lots = await q.ToListAsync(ct);
        var (sales, remaining) = await LotSalesAsync(lots.Select(x => x.L.Id).ToList(), ct);
        var byLot = sales.ToLookup(s => s.LotId);
        var rates = await RatesAsync(ct);
        var rows = lots.Select(x => LotRowOf(ctx, x, byLot[x.L.Id].ToList(), remaining, rates)).ToList();
        var month = new DateOnly(Today.Year, Today.Month, 1);
        var open = rows.Where(r => !r.Closed).ToList();
        var totals = new LotTotals(open.Count, open.Sum(r => r.InTransitKg), open.Sum(r => r.StockKg), sales.Where(s => s.Date >= month).Sum(s => s.Quantity),
            rows.Sum(r => r.Debt), rows.Sum(r => r.Overdue));
        IEnumerable<LotRow> list = search.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "open" => open,
            "closed" => rows.Where(r => r.Closed),
            "all" => rows,
            _ => throw new FieldValidationException("Статус партии: open, closed или all."),
        };
        var ordered = list.OrderBy(r => r.Closed).ThenByDescending(r => r.OrderedOn).ThenByDescending(r => r.Number).ToList();
        var pageSize = Math.Clamp(search.PageSize, 5, 200);
        var page = Math.Max(search.Page, 1);
        return new LotPage(ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(), ordered.Count, page, pageSize, totals);
    }

    public async Task<LotCard> GetLotAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var data = await LotQuery().FirstOrDefaultAsync(x => x.L.Id == id, ct) ?? throw new FieldNotFoundException("Партия не найдена.");
        var (sales, remaining) = await LotSalesAsync([id], ct);
        var row = LotRowOf(ctx, data, sales, remaining, await RatesAsync(ct));
        var today = Today;
        var trucks = data.Trucks.OrderBy(t => t.DepartedOn ?? DateOnly.MaxValue).ThenBy(t => t.CreatedAt)
            .Select(t => new LotTruckRow(t.Id, t.Plate, t.Kg, t.DepartedOn, t.ArrivedOn, t.Freight, t.Customs, t.OtherCosts, t.Note)).ToList();
        var saleRows = sales.OrderByDescending(s => s.Date).Select(s =>
        {
            var left = remaining.GetValueOrDefault(s.Id);
            return new LotSaleRow(s.Id, new CrmRef(s.ClientId, s.ClientName), s.Date, s.Quantity, s.Price, s.Amount, s.DueDate, s.Amount - left, left, left > 0 && s.DueDate < today,
                s.DocumentNumber);
        }).ToList();
        return new LotCard(row, trucks, saleRows);
    }

    public async Task<Guid> CreateLotAsync(CrmContext ctx, LotInput input, CancellationToken ct)
    {
        var lot = new CrmLot { Product = "", CreatedById = ctx.UserId };
        await ApplyLotAsync(ctx, lot, input, true, ct);
        db.CrmLots.Add(lot);
        Audit(ctx, "crm.lot.create", "crm.lot", lot.Id, new { lot.Product, lot.ContractKg, lot.PricePerKg, lot.Currency });
        await db.SaveChangesAsync(ct);
        return lot.Id;
    }

    public async Task UpdateLotAsync(CrmContext ctx, Guid id, LotInput input, CancellationToken ct)
    {
        var lot = await db.CrmLots.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new FieldNotFoundException("Партия не найдена.");
        RequireEdit(ctx, lot.ManagerId, "Партию");
        await ApplyLotAsync(ctx, lot, input, false, ct);
        lot.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.lot.update", "crm.lot", lot.Id, new { lot.Number, lot.Product, lot.ContractKg, lot.PricePerKg, lot.Closed });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteLotAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var lot = await db.CrmLots.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new FieldNotFoundException("Партия не найдена.");
        RequireEdit(ctx, lot.ManagerId, "Партию");
        if (await db.CrmSales.IgnoreQueryFilters().AnyAsync(s => s.LotId == id, ct))
        {
            throw new FieldConflictException("Из партии уже продавали (отгрузки остаются в истории, и отменённые) — закройте партию.");
        }

        db.CrmLots.Remove(lot);
        Audit(ctx, "crm.lot.delete", "crm.lot", lot.Id, new { lot.Number, lot.Product });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyLotAsync(CrmContext ctx, CrmLot lot, LotInput input, bool creating, CancellationToken ct)
    {
        lot.Product = Required(input.Product, 200, "Продукт");
        (lot.Supplier, lot.Country, lot.ContractNumber) = (Text(input.Supplier, 200, "Поставщик"), Text(input.Country, 100, "Страна"), Text(input.ContractNumber, 100, "Номер договора"));
        lot.DirectionId = await DictionaryAsync(input.DirectionId, CrmDictionaryKind.Direction, "Направление", creating ? null : lot.DirectionId, ct);
        lot.ManagerId = await ManagerAsync(ctx, input.ManagerId, creating ? null : lot.ManagerId, creating, ct);
        lot.Currency = PlanCurrency(input.Currency ?? lot.Currency);
        lot.PricePerKg = Positive(input.PricePerKg, "Укажите цену за кг.", "Цена за кг должна быть больше нуля.", 4);
        lot.ContractKg = Positive(input.ContractKg, "Укажите вес по договору, кг.", "Вес должен быть больше нуля.", 3);
        if (input.ExchangeRate is <= 0 or >= 1_000_000_000)
        {
            throw new FieldValidationException("Курс — число больше нуля (сумов за единицу валюты).");
        }

        lot.ExchangeRate = lot.Currency == "UZS" ? null : input.ExchangeRate is { } rate ? Math.Round(rate, 4) : null;
        var ordered = input.OrderedOn ?? (creating ? Today : lot.OrderedOn);
        CheckDate(ordered, creating ? null : lot.OrderedOn, "Дата договора");
        (lot.OrderedOn, lot.Closed, lot.Notes) = (ordered, input.Closed, Text(input.Notes, 4000, "Примечание"));
    }

    public async Task<Guid> AddLotTruckAsync(CrmContext ctx, Guid lotId, LotTruckInput input, CancellationToken ct)
    {
        var lot = await db.CrmLots.AsNoTracking().FirstOrDefaultAsync(l => l.Id == lotId, ct) ?? throw new FieldNotFoundException("Партия не найдена.");
        RequireEdit(ctx, lot.ManagerId, "Партию");
        var truck = new CrmLotTruck { LotId = lotId, Plate = "" };
        ApplyLotTruck(lot, truck, input);
        db.CrmLotTrucks.Add(truck);
        Audit(ctx, "crm.lot.truck", "crm.lot", lotId, new { truck.Plate, truck.Kg, truck.ArrivedOn });
        await db.SaveChangesAsync(ct);
        return truck.Id;
    }

    public async Task UpdateLotTruckAsync(CrmContext ctx, Guid id, LotTruckInput input, CancellationToken ct)
    {
        var truck = await db.CrmLotTrucks.Include(t => t.Lot).FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Фура не найдена.");
        RequireEdit(ctx, truck.Lot!.ManagerId, "Партию");
        ApplyLotTruck(truck.Lot, truck, input);
        truck.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.lot.truck", "crm.lot", truck.LotId, new { truck.Plate, truck.Kg, truck.ArrivedOn });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteLotTruckAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var truck = await db.CrmLotTrucks.Include(t => t.Lot).FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Фура не найдена.");
        RequireEdit(ctx, truck.Lot!.ManagerId, "Партию");
        db.CrmLotTrucks.Remove(truck);
        Audit(ctx, "crm.lot.truck.delete", "crm.lot", truck.LotId, new { truck.Plate, truck.Kg });
        await db.SaveChangesAsync(ct);
    }

    private void ApplyLotTruck(CrmLot lot, CrmLotTruck truck, LotTruckInput input)
    {
        truck.Plate = Required(input.Plate, 32, "Госномер фуры").ToUpperInvariant();
        truck.Kg = Positive(input.Kg, "Укажите вес, кг.", "Вес должен быть больше нуля.", 3);
        var (departed, arrived) = (input.DepartedOn, input.ArrivedOn);
        if (arrived is { } a && a > Today)
        {
            throw new FieldValidationException("Прибытие — фактическая дата, она не может быть в будущем.");
        }

        if (departed is { } d && (d < lot.OrderedOn.AddDays(-366) || d > Today.AddDays(366)))
        {
            throw new FieldValidationException("Дата отправки указана неверно.");
        }

        if (arrived is { } x && departed is { } y && x < y)
        {
            throw new FieldValidationException("Прибытие — не раньше отправки.");
        }

        decimal Cost(decimal? value, string what) => value is null ? 0 : value is >= 0 and < MaxValue ? Math.Round(value.Value, 2) : throw new FieldValidationException($"{what} указан неверно.");
        (truck.DepartedOn, truck.ArrivedOn) = (departed, arrived);
        (truck.Freight, truck.Customs, truck.OtherCosts) = (Cost(input.Freight, "Фрахт"), Cost(input.Customs, "Таможенный платёж"), Cost(input.OtherCosts, "Прочий расход"));
        truck.Note = Text(input.Note, 500, "Примечание");
    }

    /// <summary>Продать из партии: отгрузка в журнал продаж (кг, цена за кг, срок оплаты — отсрочка клиента), не больше непроданного веса.</summary>
    public async Task<Guid> SellLotAsync(CrmContext ctx, Guid lotId, LotSaleInput input, CancellationToken ct)
    {
        var lot = await db.CrmLots.AsNoTracking().Include(l => l.Trucks).FirstOrDefaultAsync(l => l.Id == lotId, ct) ?? throw new FieldNotFoundException("Партия не найдена.");
        if (lot.Closed)
        {
            throw new FieldConflictException("Партия закрыта — продажи из неё не добавляются.");
        }

        var kg = Positive(input.Kg, "Укажите вес, кг.", "Вес должен быть больше нуля.", 3);
        var basis = lot.Trucks.Count > 0 ? lot.Trucks.Sum(t => t.Kg) : lot.ContractKg;
        var sold = await db.CrmSales.Where(s => s.LotId == lotId).SumAsync(s => (decimal?)s.Quantity, ct) ?? 0;
        if (kg > basis - sold)
        {
            throw new FieldValidationException($"В партии осталось {basis - sold:0.###} кг — продать {kg:0.###} кг нельзя.");
        }

        var sale = new CrmSale { Article = "", CreatedById = ctx.UserId, LotId = lotId };
        await ApplySaleAsync(ctx, sale, new CrmSaleInput(input.ClientId, lot.DirectionId, input.Date, $"{lot.Product[..Math.Min(lot.Product.Length, 170)]} (партия № {lot.Number})", kg, "кг", input.PricePerKg, null,
            input.DueDate, input.DocumentNumber, null, input.Notes), true, ct);
        db.CrmSales.Add(sale);
        Audit(ctx, "crm.sale.create", "crm.client", sale.ClientId, new { Sale = sale.Id, Lot = lot.Number, sale.Date, sale.Quantity, sale.Amount });
        await db.SaveChangesAsync(ct);
        return sale.Id;
    }
}
