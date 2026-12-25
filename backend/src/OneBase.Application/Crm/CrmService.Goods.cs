using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Finance;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Finance.Integration.Contracts;

namespace OneBase.Application.Crm;

/// <summary>
/// Товары: остатки по 1С (оборотно-сальдовая ведомость по счетам товаров 29xx и материалов 10xx, на любую дату — с проводками после или до
/// месяца ведомости), продажи и закупки по документам 1С, настройки OneBase (поставщик, закупочная цена, срок поставки, минимум) и из них —
/// на сколько хватит, когда заказать, что залежалось, план закупок.
/// </summary>
public sealed partial class CrmService
{
    /// <summary>Счета запасов в 1С (НСБУ): товары 29xx и материалы 10xx.</summary>
    public static readonly string[] StockAccounts = [.. FinanceChart.Goods, .. FinanceChart.Materials];

    public static GoodsContext GoodsContextOf(Guid userId, IReadOnlySet<string> permissions) =>
        new(userId, permissions.Contains(Permissions.GoodsManage), permissions.Contains(Permissions.GoodsManage) || permissions.Contains(Permissions.GoodsCount),
            permissions.Contains(Permissions.CrmCost) || permissions.Contains(Permissions.GoodsManage));

    private static void RequireGoods(GoodsContext ctx)
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Это может сотрудник с правом вести товары (снабжение, руководитель продаж).");
        }
    }

    private static void RequireCount(GoodsContext ctx)
    {
        if (!ctx.Counts && !ctx.Manages)
        {
            throw new FieldForbiddenException("Пересчёт склада ведёт кладовщик или сотрудник с правом вести товары.");
        }
    }

    private static bool IsStock(string? account) => FinanceChart.Is(account, StockAccounts);

    private sealed record StockQty(decimal Qty, decimal Value);

    /// <summary>
    /// Остатки товаров по 1С на дату — по товару и складу. По каждой организации берётся её ведомость за последний месяц не позже даты: дата
    /// позже месяца — к его концу прибавляются проводки до даты; дата внутри месяца — из конца месяца вычитаются проводки после даты.
    /// У организации нет ведомости — сумма её проводок. only — один товар. Month — самый поздний месяц ведомости. Остатков из 1С нет совсем —
    /// остатки из файла (последний файл на дату не позже даты, GoodsStockFile).
    /// </summary>
    private async Task<(Dictionary<(string Item, string? Warehouse), StockQty> Stock, DateOnly? Month)> StockAtAsync(DateOnly date, string? warehouse, string? only,
        CancellationToken ct)
    {
        if (!await GoodsStockFile.From1CAsync(db, ct))
        {
            return await FileStockAtAsync(date, warehouse, only, ct);
        }

        var limit = new DateOnly(date.Year, date.Month, 1);
        var months = await db.OneCBalances.AsNoTracking().Where(b => b.SourceSystem == OneCEntityTypes.SourceSystem && !b.IsDeleted && b.Period <= limit)
            .GroupBy(b => b.SourceOrganizationId)
            .Select(g => new { Organization = g.Key, Month = g.Max(b => b.Period) }).ToListAsync(ct);
        var stock = new Dictionary<(string, string?), StockQty>();

        void Add(string item, string? wh, decimal qty, decimal value)
        {
            var was = stock.GetValueOrDefault((item, wh)) ?? new StockQty(0, 0);
            stock[(item, wh)] = new StockQty(was.Qty + qty, was.Value + value);
        }

        foreach (var (organization, month) in months.Select(x => (x.Organization, x.Month)))
        {
            var rows = await db.OneCBalances.AsNoTracking()
                .Where(b => b.SourceSystem == OneCEntityTypes.SourceSystem && !b.IsDeleted && b.SourceOrganizationId == organization && b.Period == month && b.ItemId != null
                            && (b.Account.StartsWith("29") || b.Account.StartsWith("10")) && (warehouse == null || b.WarehouseId == warehouse) && (only == null || b.ItemId == only))
                .GroupBy(b => new { b.ItemId, b.WarehouseId })
                .Select(g => new
                {
                    g.Key.ItemId, g.Key.WarehouseId,
                    Qty = g.Sum(x => (x.ClosingQuantityDebit ?? 0) - (x.ClosingQuantityCredit ?? 0)),
                    Value = g.Sum(x => x.ClosingDebit - x.ClosingCredit),
                })
                .ToListAsync(ct);
            foreach (var r in rows)
            {
                Add(r.ItemId!, r.WarehouseId, r.Qty, r.Value);
            }

            var (from, to, sign) = month < limit ? (month.AddMonths(1), date, 1) : (date.AddDays(1), month.AddMonths(1).AddDays(-1), -1);
            await MovesAsync(organization, null, from, to, sign);
        }

        // Организации без ведомости — все их проводки до даты.
        await MovesAsync(null, months.Select(x => x.Organization).ToList(), DateOnly.MinValue, date, 1);
        return (stock, months.Count == 0 ? null : months.Max(x => x.Month));

        async Task MovesAsync(string? organization, List<string>? except, DateOnly from, DateOnly to, int sign)
        {
            if (from > to)
            {
                return;
            }

            var moves = await db.OneCEntries.AsNoTracking()
                .Where(e => !e.IsDeleted && e.Active && e.PeriodDate >= from && e.PeriodDate <= to
                            && (organization == null || e.SourceOrganizationId == organization) && (except == null || !except.Contains(e.SourceOrganizationId))
                            && ((e.DebitItemId != null && (e.DebitAccount.StartsWith("29") || e.DebitAccount.StartsWith("10"))
                                 && (warehouse == null || e.DebitWarehouseId == warehouse) && (only == null || e.DebitItemId == only))
                                || (e.CreditItemId != null && (e.CreditAccount.StartsWith("29") || e.CreditAccount.StartsWith("10"))
                                    && (warehouse == null || e.CreditWarehouseId == warehouse) && (only == null || e.CreditItemId == only))))
                .Select(e => new
                {
                    e.DebitAccount, e.DebitItemId, e.DebitWarehouseId, e.DebitQuantity, e.CreditAccount, e.CreditItemId, e.CreditWarehouseId, e.CreditQuantity,
                    e.Amount,
                })
                .ToListAsync(ct);
            foreach (var e in moves)
            {
                if (e.DebitItemId is { } di && IsStock(e.DebitAccount) && (warehouse == null || e.DebitWarehouseId == warehouse) && (only == null || di == only))
                {
                    Add(di, e.DebitWarehouseId, sign * (e.DebitQuantity ?? 0), sign * e.Amount);
                }

                if (e.CreditItemId is { } ci && IsStock(e.CreditAccount) && (warehouse == null || e.CreditWarehouseId == warehouse) && (only == null || ci == only))
                {
                    Add(ci, e.CreditWarehouseId, -sign * (e.CreditQuantity ?? 0), -sign * e.Amount);
                }
            }
        }
    }

    /// <summary>
    /// Остатки из файла на дату: последний загруженный файл с датой остатков не позже даты (один на месяц) — как есть, движений после него нет.
    /// Month — месяц этого файла.
    /// </summary>
    private async Task<(Dictionary<(string Item, string? Warehouse), StockQty> Stock, DateOnly? Month)> FileStockAtAsync(DateOnly date, string? warehouse, string? only,
        CancellationToken ct)
    {
        var end = OneCFormat.DayStart(date.AddDays(1));
        var file = db.OneCBalances.AsNoTracking().Where(b => b.SourceSystem == GoodsStockFile.Source && !b.IsDeleted && b.SourceUpdatedAt < end);
        var at = await file.MaxAsync(b => b.SourceUpdatedAt, ct);
        if (at is null)
        {
            return ([], null);
        }

        var rows = await file.Where(b => b.SourceUpdatedAt == at && b.ItemId != null && (warehouse == null || b.WarehouseId == warehouse) && (only == null || b.ItemId == only))
            .GroupBy(b => new { b.ItemId, b.WarehouseId, b.Period })
            .Select(g => new
            {
                g.Key.ItemId, g.Key.WarehouseId, g.Key.Period,
                Qty = g.Sum(x => (x.ClosingQuantityDebit ?? 0) - (x.ClosingQuantityCredit ?? 0)),
                Value = g.Sum(x => x.ClosingDebit - x.ClosingCredit),
            })
            .ToListAsync(ct);
        var stock = new Dictionary<(string, string?), StockQty>();
        foreach (var r in rows)
        {
            var was = stock.GetValueOrDefault((r.ItemId!, r.WarehouseId)) ?? new StockQty(0, 0);
            stock[(r.ItemId!, r.WarehouseId)] = new StockQty(was.Qty + r.Qty, was.Value + r.Value);
        }

        return (stock, OneCFormat.MonthStart(OneCFormat.LocalDate(at.Value)));
    }

    /// <summary>Остатки «Товаров» сейчас из файла: дата последнего файла, когда загружен, позиций с остатком; остатки из 1С — null.</summary>
    private async Task<GoodsFileStock?> FileStockAsync(CancellationToken ct)
    {
        if (await GoodsStockFile.From1CAsync(db, ct))
        {
            return null;
        }

        var file = db.OneCBalances.AsNoTracking().Where(b => b.SourceSystem == GoodsStockFile.Source && !b.IsDeleted);
        var at = await file.MaxAsync(b => b.SourceUpdatedAt, ct);
        if (at is null)
        {
            return null;
        }

        var snapshot = file.Where(b => b.SourceUpdatedAt == at);
        var loaded = await snapshot.MaxAsync(b => b.UpdatedAt, ct);
        var positions = await snapshot.Select(b => b.ItemId).Distinct().CountAsync(ct);
        return new GoodsFileStock(OneCFormat.LocalDate(at.Value), loaded, positions);
    }

    /// <summary>Есть ли в 1С проведённые продажи или закупки: нет — расход и «залежалось» не определить (остатки только из файла).</summary>
    private Task<bool> MovementKnownAsync(CancellationToken ct) =>
        db.OneCDocuments.AnyAsync(d => !d.IsDeleted && d.Posted && (d.Type == OneCDocumentTypes.Sale || d.Type == OneCDocumentTypes.SaleReturn
                                                                    || d.Type == OneCDocumentTypes.Purchase || d.Type == OneCDocumentTypes.PurchaseReturn), ct);

    /// <summary>Номенклатура «Товаров»: остатки из 1С — только товары 1С (товары из прежних файлов не показываются), иначе ещё и из файла.</summary>
    private async Task<IQueryable<OneBase.Domain.OneC.OneCItem>> CatalogAsync(CancellationToken ct)
    {
        var items = db.OneCItems.AsNoTracking();
        return await GoodsStockFile.From1CAsync(db, ct) ? items.Where(i => i.SourceSystem == OneCEntityTypes.SourceSystem) : items;
    }

    private static Dictionary<string, StockQty> ByItem(Dictionary<(string Item, string? Warehouse), StockQty> stock) =>
        stock.GroupBy(x => x.Key.Item).ToDictionary(g => g.Key, g => new StockQty(g.Sum(x => x.Value.Qty), g.Sum(x => x.Value.Value)));

    /// <summary>Строки проведённых реализаций и возвратов 1С (количество со знаком: возврат — минус; выручка в сумах — доля строки в документе).</summary>
    private IQueryable<SaleLine> SaleLines(DateOnly from, DateOnly to, string? warehouse, string? only) =>
        db.OneCDocuments.AsNoTracking()
            .Where(d => !d.IsDeleted && d.Posted && (d.Type == OneCDocumentTypes.Sale || d.Type == OneCDocumentTypes.SaleReturn) && d.DocumentDate >= from && d.DocumentDate <= to)
            .SelectMany(d => d.Lines, (d, l) => new { d, l })
            .Where(x => x.l.ItemSourceId != null && (only == null || x.l.ItemSourceId == only)
                        && (warehouse == null || x.l.WarehouseSourceId == warehouse || (x.l.WarehouseSourceId == null && x.d.WarehouseSourceId == warehouse)))
            .Select(x => new SaleLine
            {
                Item = x.l.ItemSourceId!,
                Date = x.d.DocumentDate,
                Quantity = x.d.Type == OneCDocumentTypes.SaleReturn ? -x.l.Quantity : x.l.Quantity,
                Revenue = (x.d.Type == OneCDocumentTypes.SaleReturn ? -1 : 1) * (x.d.Amount != 0 ? x.l.Amount / x.d.Amount * x.d.AmountAccounting : x.l.Amount),
                Priced = true,
            });

    // Классы со свойствами, а не позиционные записи: EF достраивает запрос (GroupBy, Where) поверх такой проекции.
    private sealed class SaleLine
    {
        public required string Item { get; init; }
        public DateOnly Date { get; init; }
        public decimal Quantity { get; init; }
        public decimal Revenue { get; init; }

        /// <summary>Выручка строки известна (в продажах из файла её может не быть) — строка участвует в средней цене продажи.</summary>
        public bool Priced { get; init; }
    }

    private sealed class PurchaseLine
    {
        public required string Item { get; init; }
        public DateOnly Date { get; init; }
        public required string Number { get; init; }
        public string? CounterpartyId { get; init; }
        public decimal Quantity { get; init; }
        public decimal? Price { get; init; }
        public required string Currency { get; init; }
        public bool Return { get; init; }
    }

    private IQueryable<PurchaseLine> PurchaseLines(DateOnly from, string? only) =>
        db.OneCDocuments.AsNoTracking()
            .Where(d => !d.IsDeleted && d.Posted && (d.Type == OneCDocumentTypes.Purchase || d.Type == OneCDocumentTypes.PurchaseReturn) && d.DocumentDate >= from)
            .SelectMany(d => d.Lines, (d, l) => new { d, l })
            .Where(x => x.l.ItemSourceId != null && (only == null || x.l.ItemSourceId == only))
            .Select(x => new PurchaseLine
            {
                Item = x.l.ItemSourceId!, Date = x.d.DocumentDate, Number = x.d.Number, CounterpartyId = x.d.CounterpartySourceId, Quantity = x.l.Quantity,
                Price = x.l.Price, Currency = x.d.Currency, Return = x.d.Type == OneCDocumentTypes.PurchaseReturn,
            });

    private sealed record GoodsData(List<GoodsRow> Rows, DateOnly? Month, bool HasData, bool MovementKnown, GoodsFileSales? FileSales = null);

    /// <summary>
    /// Все товары с остатком, продажами за период, настройками или открытым заказом — строки списка; only — один товар (даже без движения).
    /// Расход — продажи 1С, а пока их в 1С нет — продажи из файла (период короче выбранного — делится на месяцы, которые файл покрывает).
    /// Остаток для «Хватит на» и плана — без недостачи последнего пересчёта, ещё не списанной в 1С; «Заказать до» — с учётом заказанного.
    /// seesMargin — посчитать цену продажи и маржу.
    /// </summary>
    private async Task<GoodsData> GoodsRowsAsync(int months, string? warehouse, string? only, CancellationToken ct, bool seesMargin = false)
    {
        var today = Today;
        var (stock, month) = await StockAtAsync(today, warehouse, only, ct);
        var byItem = ByItem(stock);
        var fileSales = await FileSalesAsync(ct);
        var fromFile = fileSales is not null;
        var sold = await SalesQuery(fromFile, today.AddMonths(-months).AddDays(1), today, warehouse, only).GroupBy(x => x.Item)
            .Select(g => new SoldAgg { Item = g.Key, Qty = g.Sum(x => x.Quantity), Revenue = g.Sum(x => x.Revenue), Priced = g.Sum(x => x.Priced ? x.Quantity : 0) })
            .ToDictionaryAsync(x => x.Item, ct);
        var lastSale = await SalesQuery(fromFile, today.AddYears(-5), today, warehouse, only).Where(x => x.Quantity > 0).GroupBy(x => x.Item)
            .Select(g => new { g.Key, Last = g.Max(x => x.Date) }).ToDictionaryAsync(x => x.Key, x => x.Last, ct);
        var purchaseList = await PurchaseLines(today.AddYears(-3), only).Where(x => !x.Return).ToListAsync(ct);
        var purchases = purchaseList.GroupBy(x => x.Item).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Date).First());
        var settings = await db.CrmGoodsItems.AsNoTracking().Where(x => only == null || x.ItemSourceId == only)
            .Select(x => new
            {
                x.ItemSourceId, x.MinQty, x.LeadTimeDays, x.PurchasePrice, x.Currency, x.WearPart, x.PackQty, x.SafetyMonths,
                Direction = x.Direction == null ? null : new CrmRef(x.Direction.Id, x.Direction.Name),
                Supplier = x.Supplier == null ? null : x.Supplier.Name,
            })
            .ToDictionaryAsync(x => x.ItemSourceId, ct);
        var orders = (await OutstandingOrdersAsync(only, purchaseList, ct)).Where(o => o.Outstanding > 0).GroupBy(o => o.Item)
            .ToDictionary(g => g.Key, g => (Qty: g.Sum(o => o.Outstanding), By: g.Min(o => o.ExpectedOn)));
        var counts = await CountShortagesAsync(warehouse, only, ct);

        var ids = byItem.Where(x => x.Value.Qty != 0 || x.Value.Value != 0).Select(x => x.Key)
            .Concat(sold.Where(x => x.Value.Qty != 0).Select(x => x.Key)).Concat(settings.Keys).Concat(orders.Keys).ToHashSet();
        if (only is not null)
        {
            ids.Add(only);
        }

        var idList = ids.ToList();
        var movement1C = await MovementKnownAsync(ct);
        var movementKnown = movement1C || fromFile;
        // «Залежалось» по продажам из файла — только если файл покрывает весь срок (иначе «не продавалось» значит лишь «не было в файле»).
        var staleKnown = movement1C || (fileSales is { } fs && fs.From <= today.AddDays(-CrmGoodsMath.StaleDays));
        var effectiveMonths = SalesMonths(fileSales, today, months);
        var items = await (await CatalogAsync(ct)).Where(i => idList.Contains(i.SourceEntityId) && !i.IsGroup)
            .Select(i => new { i.SourceEntityId, i.Name, i.Code, i.Article, i.Unit, i.ParentSourceId, i.IsDeleted }).ToListAsync(ct);
        var parents = items.Select(i => i.ParentSourceId).Where(p => p != null).Distinct().ToList();
        var groups = await db.OneCItems.AsNoTracking().Where(i => parents.Contains(i.SourceEntityId)).Select(i => new { i.SourceEntityId, i.Name })
            .ToDictionaryAsync(i => i.SourceEntityId, i => i.Name, ct);
        var counterparties = purchases.Values.Select(p => p.CounterpartyId).Where(c => c != null).Distinct().ToList();
        var suppliers = await db.OneCCounterparties.AsNoTracking().Where(c => counterparties.Contains(c.SourceEntityId)).Select(c => new { c.SourceEntityId, c.Name })
            .ToDictionaryAsync(c => c.SourceEntityId, c => c.Name, ct);
        var rates = seesMargin ? await RatesAsync(ct) : null;

        var rows = new List<GoodsRow>();
        foreach (var item in items.GroupBy(i => i.SourceEntityId).Select(g => g.OrderBy(i => i.IsDeleted).First()))
        {
            var id = item.SourceEntityId;
            var have = byItem.GetValueOrDefault(id) ?? new StockQty(0, 0);
            var set = settings.GetValueOrDefault(id);
            var buy = purchases.GetValueOrDefault(id);
            var sale = sold.GetValueOrDefault(id);
            var unitCost = have.Qty > 0 && have.Value > 0 ? have.Value / have.Qty : (decimal?)null;
            var shortages = counts.GetValueOrDefault(id) ?? [];
            var unrecorded = Math.Min(shortages.Sum(c => CrmGoodsMath.Unrecorded(c.Shortage, c.WrittenOff, have.Qty, c.Recorded)), Math.Max(have.Qty, 0));
            var unrecordedValue = Math.Round(unrecorded * (unitCost ?? shortages.Select(c => c.UnitCost).FirstOrDefault(c => c != null) ?? 0), 2);
            var actual = have.Qty - unrecorded;
            var (onOrder, onOrderBy) = orders.TryGetValue(id, out var o) ? o : (0m, null);
            var perMonth = CrmGoodsMath.PerMonth(sale?.Qty ?? 0, effectiveMonths);
            var lead = set?.LeadTimeDays ?? CrmGoodsMath.DefaultLeadDays;
            var safetyMonths = set?.SafetyMonths ?? CrmGoodsMath.DefaultSafetyMonths;
            var safety = CrmGoodsMath.Safety(set?.MinQty, perMonth, safetyMonths);
            var runOut = CrmGoodsMath.RunOut(today, actual + onOrder, safety, perMonth);
            var orderBy = CrmGoodsMath.OrderBy(runOut, lead);
            var last = lastSale.TryGetValue(id, out var ls) ? ls : (DateOnly?)null;
            var priceFrom1C = set?.PurchasePrice is null && buy?.Price is not null;
            var price = set?.PurchasePrice ?? buy?.Price;
            var currency = set?.PurchasePrice is not null ? set.Currency : buy?.Currency;
            var excess = CrmGoodsMath.Excess(actual, perMonth);

            decimal? salePrice = null, cost = null, margin = null, marginSum = null;
            if (seesMargin)
            {
                salePrice = sale is { Priced: > 0, Revenue: > 0 } ? Math.Round(sale.Revenue / sale.Priced, 2) : null;
                cost = unitCost is { } u ? Math.Round(u, 2) : price is { } pr && currency is not null && rates is not null ? Uzs(pr, currency, rates) is { } uzs ? Math.Round(uzs, 2) : null : null;
                margin = CrmGoodsMath.Margin(salePrice, cost);
                marginSum = salePrice is not null && cost is { } c ? Math.Round(sale!.Revenue - c * sale.Priced, 0) : null;
            }

            rows.Add(new GoodsRow(id, item.Name, item.Code, item.Article, item.Unit, item.ParentSourceId is { } p ? groups.GetValueOrDefault(p) : null,
                set?.Direction, set?.Supplier ?? (buy?.CounterpartyId is { } cp ? suppliers.GetValueOrDefault(cp) : null),
                have.Qty, Math.Round(have.Value, 2), unitCost is { } uc ? Math.Round(uc, 2) : null,
                sale?.Qty ?? 0, perMonth, CrmGoodsMath.Cover(actual, perMonth), set?.MinQty, lead, set?.LeadTimeDays is not null, runOut, orderBy,
                last, buy?.Date, price, currency, priceFrom1C, set?.WearPart ?? false,
                CrmGoodsMath.Status(today, actual, set?.MinQty, perMonth, orderBy, last, buy?.Date, staleKnown, onOrder), set is not null,
                onOrder, onOrderBy, unrecorded, unrecordedValue, set?.PackQty, safetyMonths, set?.SafetyMonths is not null, safety, excess,
                Math.Round(excess * (unitCost ?? 0), 2), CrmGoodsMath.Overstock(actual, perMonth), salePrice, cost, margin, marginSum));
        }

        var hasData = month is not null || await db.OneCItems.AnyAsync(ct);
        return new GoodsData(rows, month, hasData, movementKnown, fileSales);
    }

    private sealed class SoldAgg
    {
        public required string Item { get; init; }
        public decimal Qty { get; init; }
        public decimal Revenue { get; init; }
        public decimal Priced { get; init; }
    }

    private static int Months(int months) => months is >= 1 and <= 24 ? months : throw new FieldValidationException("Период расхода — от 1 до 24 месяцев.");

    private static IEnumerable<GoodsRow> Filter(IEnumerable<GoodsRow> rows, string? search, Guid? direction, bool wearOnly)
    {
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            rows = rows.Where(r => r.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || (r.Code?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
                                   || (r.Article?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false) || (r.Group?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        if (direction is { } d)
        {
            rows = rows.Where(r => r.Direction?.Id == d);
        }

        return wearOnly ? rows.Where(r => r.WearPart) : rows;
    }

    private static int StatusOrder(string status) => Array.IndexOf(CrmGoodsMath.Statuses, status);

    /// <summary>Группа «Склада по категориям» для товаров без группы 1С.</summary>
    public const string NoGroup = "Без группы";

    private static readonly string[] ExtraStatuses = ["all", "belowmin", "unrecorded", "overstock", "onorder"];

    /// <summary>Ниже минимума — по фактическому остатку (без недостачи, не списанной в 1С).</summary>
    private static bool BelowMin(GoodsRow r) => r.MinQty is > 0 && r.Qty - r.Unrecorded <= r.MinQty;

    /// <summary>
    /// «Склад по категориям»: группы 1С с остатком — позиций, себестоимость, доля во всём остатке отбора, не списано в 1С; по себестоимости
    /// по убыванию.
    /// </summary>
    private static List<GoodsCategory> Categories(IReadOnlyCollection<GoodsRow> rows)
    {
        var stocked = rows.Where(r => r.Qty > 0 || r.Value > 0).ToList();
        var total = stocked.Sum(r => Math.Max(r.Value, 0));
        return stocked.GroupBy(r => r.Group ?? NoGroup)
            .Select(g => new GoodsCategory(g.Key, g.Count(), g.Sum(r => r.Value), total > 0 ? Math.Round(Math.Max(g.Sum(r => r.Value), 0) / total * 100, 1) : 0,
                g.Sum(r => r.UnrecordedValue)))
            .OrderByDescending(c => c.Value).ThenBy(c => c.Name).ToList();
    }

    /// <summary>seesMargin — в строках цена продажи и маржа (себестоимость CRM или goods.manage); all — все строки одной страницей (выгрузка в Excel).</summary>
    public async Task<GoodsPage> SearchGoodsAsync(GoodsSearch s, CancellationToken ct, bool seesMargin = false, bool all = false)
    {
        var months = Months(s.Months);
        var status = s.Status?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(status) && !ExtraStatuses.Contains(status) && !CrmGoodsMath.Statuses.Contains(status))
        {
            throw new FieldValidationException($"Состояние: неизвестное значение «{s.Status!.Trim()}».");
        }

        var data = await GoodsRowsAsync(months, NullIfEmpty(s.WarehouseId), null, ct, seesMargin);
        var filtered = Filter(data.Rows, s.Search, s.DirectionId, s.WearOnly).ToList();
        var categories = Categories(filtered);
        var rows = NullIfEmpty(s.Group) is { } group ? filtered.Where(r => (r.Group ?? NoGroup) == group).ToList() : filtered;
        var totals = new GoodsTotals(rows.Count, rows.Sum(r => r.Value), rows.Count(r => r.Status == CrmGoodsMath.Order), rows.Count(r => r.Status == CrmGoodsMath.Soon),
            rows.Count(r => r.Status == CrmGoodsMath.Stale), rows.Where(r => r.Status == CrmGoodsMath.Stale).Sum(r => r.Value), rows.Count(BelowMin),
            rows.Count(r => r.Status == CrmGoodsMath.Ok), rows.Count(r => r.Status == CrmGoodsMath.None),
            rows.Count(r => r.Unrecorded > 0), rows.Sum(r => r.UnrecordedValue), rows.Count(r => r.Overstock), rows.Sum(r => r.ExcessValue), rows.Count(r => r.OnOrder > 0));
        rows = status switch
        {
            null or "" or "all" => rows,
            "belowmin" => rows.Where(BelowMin).ToList(),
            "unrecorded" => rows.Where(r => r.Unrecorded > 0).ToList(),
            "overstock" => rows.Where(r => r.Overstock).ToList(),
            "onorder" => rows.Where(r => r.OnOrder > 0).ToList(),
            _ => rows.Where(r => r.Status == status).ToList(),
        };

        IOrderedEnumerable<GoodsRow> sorted = (s.Sort?.Trim().ToLowerInvariant(), s.Desc) switch
        {
            ("qty", var d) => d ? rows.OrderByDescending(r => r.Qty) : rows.OrderBy(r => r.Qty),
            ("value", var d) => d ? rows.OrderByDescending(r => r.Value) : rows.OrderBy(r => r.Value),
            ("sold", var d) => d ? rows.OrderByDescending(r => r.Sold) : rows.OrderBy(r => r.Sold),
            ("cover", var d) => d ? rows.OrderByDescending(r => r.CoverMonths ?? decimal.MaxValue) : rows.OrderBy(r => r.CoverMonths ?? decimal.MaxValue),
            ("orderby", var d) => d ? rows.OrderByDescending(r => r.OrderBy ?? DateOnly.MinValue) : rows.OrderBy(r => r.OrderBy ?? DateOnly.MaxValue),
            ("lastsale", var d) => d ? rows.OrderByDescending(r => r.LastSale ?? DateOnly.MinValue) : rows.OrderBy(r => r.LastSale ?? DateOnly.MinValue),
            ("status", var d) => d ? rows.OrderByDescending(r => StatusOrder(r.Status)) : rows.OrderBy(r => StatusOrder(r.Status)).ThenBy(r => r.OrderBy ?? DateOnly.MaxValue),
            ("urgency", _) => rows.OrderBy(r => UrgencyOrder(r.Status)).ThenBy(r => r.OrderBy ?? DateOnly.MaxValue),
            ("margin", var d) when seesMargin => d ? rows.OrderByDescending(r => r.Margin ?? decimal.MinValue) : rows.OrderBy(r => r.Margin ?? decimal.MaxValue),
            ("excess", var d) => d ? rows.OrderByDescending(r => r.ExcessValue) : rows.OrderBy(r => r.ExcessValue),
            ("unrecorded", var d) => d ? rows.OrderByDescending(r => r.UnrecordedValue) : rows.OrderBy(r => r.UnrecordedValue),
            (_, true) => rows.OrderByDescending(r => r.Name),
            _ => rows.OrderBy(r => r.Name),
        };
        var pageSize = all ? Math.Max(rows.Count, 1) : Math.Clamp(s.PageSize, 5, 500);
        var page = all ? 1 : Math.Max(s.Page, 1);
        var items = sorted.ThenBy(r => r.Name).ThenBy(r => r.ItemId).Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return new GoodsPage(items, rows.Count, page, pageSize, totals, Today, data.Month, data.HasData, months, CrmGoodsMath.StaleDays, CrmGoodsMath.DefaultLeadDays,
            await OneCSyncedAtAsync(ct), await FileStockAsync(ct), data.MovementKnown, await GoodsStockFile.From1CAsync(db, ct), categories, seesMargin,
            CrmGoodsMath.DefaultSafetyMonths, CrmGoodsMath.OverstockMonths, data.FileSales, await SalesFrom1CAsync(ct));
    }

    /// <summary>
    /// Срочность (сортировка «по срочности»): пора заказывать, скоро, в норме, залежалось, без движения; внутри — по дате «заказать до», раньше —
    /// выше. Залежавшиеся — в конце, даже если расход за период есть.
    /// </summary>
    private static int UrgencyOrder(string status) => status switch
    {
        CrmGoodsMath.Order => 0,
        CrmGoodsMath.Soon => 1,
        CrmGoodsMath.Ok => 2,
        CrmGoodsMath.Stale => 3,
        _ => 4,
    };

    /// <summary>Когда закончилась последняя успешная загрузка из 1С (не проверка связи); загрузок не было — null.</summary>
    private Task<DateTimeOffset?> OneCSyncedAtAsync(CancellationToken ct) =>
        db.OneCSyncRuns.AsNoTracking().Where(r => r.Status == RunStatuses.Succeeded && r.Kind != RunKinds.Test).MaxAsync(r => (DateTimeOffset?)r.FinishedAt, ct);

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public async Task<GoodsOptions> GoodsOptionsAsync(CancellationToken ct)
    {
        var warehouses = await db.OneCReferences.AsNoTracking().Where(r => !r.IsDeleted && !r.IsGroup && r.SourceEntityType == OneCEntityTypes.Warehouse)
            .OrderBy(r => r.Name).Select(r => new GoodsRefItem(r.SourceEntityId, r.Name)).ToListAsync(ct);
        var dictionary = await db.CrmDictionary.AsNoTracking().Where(x => x.IsActive && (x.Kind == CrmDictionaryKind.Direction || x.Kind == CrmDictionaryKind.Manufacturer))
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name).Select(x => new { x.Kind, Ref = new CrmRef(x.Id, x.Name) }).ToListAsync(ct);
        return new GoodsOptions(warehouses, dictionary.Where(x => x.Kind == CrmDictionaryKind.Direction).Select(x => x.Ref).ToList(),
            dictionary.Where(x => x.Kind == CrmDictionaryKind.Manufacturer).Select(x => x.Ref).ToList(), Currencies);
    }

    /// <summary>Номенклатура 1С для выбора (пересчёт): по названию, коду, артикулу; без групп.</summary>
    public async Task<List<GoodsItemOption>> GoodsItemOptionsAsync(string? query, int take, CancellationToken ct)
    {
        var text = (query ?? "").Trim().ToLower();
        return await (await CatalogAsync(ct))
            .Where(i => !i.IsDeleted && !i.IsGroup && (text == "" || i.Name.ToLower().Contains(text) || (i.Code != null && i.Code.ToLower() == text)
                                                       || (i.Article != null && i.Article.ToLower().Contains(text))))
            .OrderBy(i => i.Name).Take(Math.Clamp(take, 1, 50))
            .Select(i => new GoodsItemOption(i.SourceEntityId, i.Name, i.Code, i.Article, i.Unit)).ToListAsync(ct);
    }

    public async Task<GoodsItemCard> GetGoodsItemAsync(GoodsContext ctx, string itemId, int months, CancellationToken ct)
    {
        var data = await GoodsRowsAsync(Months(months), null, itemId, ct, ctx.SeesMargin);
        var row = data.Rows.FirstOrDefault() ?? throw new FieldNotFoundException("Товар 1С не найден.");
        var today = Today;
        var start = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
        var sales = await SalesQuery(data.FileSales is not null, start, today, null, itemId).ToListAsync(ct);
        var purchases = await PurchaseLines(start.AddYears(-2), itemId).ToListAsync(ct);
        var monthsList = Enumerable.Range(0, 12).Select(i => start.AddMonths(i)).Select(m =>
        {
            var end = m.AddMonths(1);
            return new GoodsMonth(m, sales.Where(x => x.Date >= m && x.Date < end).Sum(x => x.Quantity), Math.Round(sales.Where(x => x.Date >= m && x.Date < end).Sum(x => x.Revenue), 2),
                purchases.Where(x => x.Date >= m && x.Date < end).Sum(x => x.Return ? -x.Quantity : x.Quantity));
        }).ToList();

        var (stock, _) = await StockAtAsync(today, null, itemId, ct);
        var warehouseIds = stock.Keys.Select(k => k.Warehouse).Where(w => w != null).Distinct().ToList();
        var names = await db.OneCReferences.AsNoTracking().Where(r => warehouseIds.Contains(r.SourceEntityId)).Select(r => new { r.SourceEntityId, r.Name })
            .ToDictionaryAsync(r => r.SourceEntityId, r => r.Name, ct);
        var warehouses = stock.Where(x => x.Value.Qty != 0 || x.Value.Value != 0)
            .Select(x => new GoodsWarehouseQty(x.Key.Warehouse, x.Key.Warehouse is { } w ? names.GetValueOrDefault(w) ?? w : "Без склада", x.Value.Qty, Math.Round(x.Value.Value, 2)))
            .OrderByDescending(x => x.Qty).ToList();

        var recent = purchases.Where(x => !x.Return).OrderByDescending(x => x.Date).Take(10).ToList();
        var counterparties = recent.Select(x => x.CounterpartyId).Where(c => c != null).Distinct().ToList();
        var suppliers = await db.OneCCounterparties.AsNoTracking().Where(c => counterparties.Contains(c.SourceEntityId)).Select(c => new { c.SourceEntityId, c.Name })
            .ToDictionaryAsync(c => c.SourceEntityId, c => c.Name, ct);
        var list = recent.Select(x => new GoodsPurchase(x.Date, x.Number, x.CounterpartyId is { } c ? suppliers.GetValueOrDefault(c) : null, x.Quantity, x.Price, x.Currency)).ToList();

        var settings = await db.CrmGoodsItems.AsNoTracking().Where(x => x.ItemSourceId == itemId)
            .Select(x => new GoodsSettings(x.DirectionId, x.SupplierId, x.PurchasePrice, x.Currency, x.LeadTimeDays, x.MinQty, x.WearPart, x.Notes, x.UpdatedAt ?? x.CreatedAt,
                x.UpdatedBy == null ? null : new CrmRef(x.UpdatedBy.Id, x.UpdatedBy.FullName), x.PackQty, x.SafetyMonths))
            .FirstOrDefaultAsync(ct);
        var lastCount = (await CountShortagesAsync(null, itemId, ct)).GetValueOrDefault(itemId)?.OrderByDescending(c => c.Date).FirstOrDefault() is { } c
            ? new GoodsLastCount(c.CountId, c.Date, c.Counted, c.Book, c.Shortage, c.WrittenOff, c.Recorded)
            : null;
        return new GoodsItemCard(row, monthsList, warehouses, list, settings, ctx.Manages, await GoodsOrdersAsync(itemId, ct), await StoreItemsAsync(row.Article, ct),
            lastCount, ctx.SeesMargin);
    }

    /// <summary>Настройки товара: всё пусто — запись удаляется (товар снова только из 1С).</summary>
    public async Task SaveGoodsSettingsAsync(GoodsContext ctx, string itemId, GoodsSettingsInput input, CancellationToken ct)
    {
        RequireGoods(ctx);
        if (!await db.OneCItems.AnyAsync(i => i.SourceEntityId == itemId && !i.IsGroup, ct))
        {
            throw new FieldNotFoundException("Товар 1С не найден.");
        }

        var item = await db.CrmGoodsItems.FirstOrDefaultAsync(x => x.ItemSourceId == itemId, ct);
        var values = await GoodsValuesAsync(input, item, ct);
        var empty = values.DirectionId is null && values.SupplierId is null && values.PurchasePrice is null && values.LeadTimeDays is null && values.MinQty is null
                    && !values.WearPart && values.Notes is null && values.PackQty is null && values.SafetyMonths is null;
        var crm = new CrmContext(ctx.UserId, ctx.Manages);
        if (item is null)
        {
            if (empty)
            {
                return;
            }

            item = new CrmGoodsItem { ItemSourceId = itemId };
            db.CrmGoodsItems.Add(item);
        }
        else if (empty)
        {
            db.CrmGoodsItems.Remove(item);
            Audit(crm, "goods.item.settings", "goods.item", item.Id, new { Item = itemId, Cleared = true });
            await db.SaveChangesAsync(ct);
            return;
        }

        Apply(item, values);
        item.UpdatedAt = clock.GetUtcNow();
        item.UpdatedById = ctx.UserId;
        Audit(crm, "goods.item.settings", "goods.item", item.Id,
            new { Item = itemId, values.MinQty, values.LeadTimeDays, values.PurchasePrice, values.Currency, values.WearPart, values.PackQty, values.SafetyMonths });
        await db.SaveChangesAsync(ct);
    }

    private sealed record GoodsValues(Guid? DirectionId, Guid? SupplierId, decimal? PurchasePrice, string Currency, int? LeadTimeDays, decimal? MinQty, bool WearPart, string? Notes,
        decimal? PackQty = null, decimal? SafetyMonths = null);

    private async Task<GoodsValues> GoodsValuesAsync(GoodsSettingsInput input, CrmGoodsItem? item, CancellationToken ct)
    {
        if (input.PurchasePrice is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Закупочная цена указана неверно.");
        }

        if (input.LeadTimeDays is < 0 or > 730)
        {
            throw new FieldValidationException("Срок поставки — от 0 до 730 дней.");
        }

        if (input.MinQty is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Минимальный остаток указан неверно.");
        }

        if (input.PackQty is <= 0 or >= 1_000_000)
        {
            throw new FieldValidationException("В коробке — число больше нуля.");
        }

        if (input.SafetyMonths is < 0 or > 24)
        {
            throw new FieldValidationException("Страховой запас — от 0 до 24 месяцев.");
        }

        var currency = input.Currency?.Trim().ToUpperInvariant() ?? item?.Currency ?? "EUR";
        if (!Currencies.Contains(currency))
        {
            throw new FieldValidationException($"Валюта — одна из: {string.Join(", ", Currencies)}.");
        }

        var direction = await DictionaryAsync(input.DirectionId, CrmDictionaryKind.Direction, "Направление", item?.DirectionId, ct);
        var supplier = await DictionaryAsync(input.SupplierId, CrmDictionaryKind.Manufacturer, "Поставщик", item?.SupplierId, ct);
        return new GoodsValues(direction, supplier, input.PurchasePrice is { } p ? Math.Round(p, 2) : null, currency, input.LeadTimeDays,
            input.MinQty is { } m ? Math.Round(m, 3) : null, input.WearPart, Text(input.Notes, 2000, "Примечание"),
            input.PackQty is { } pack ? Math.Round(pack, 3) : null, input.SafetyMonths is { } safety ? Math.Round(safety, 2) : null);
    }

    private static void Apply(CrmGoodsItem item, GoodsValues v) =>
        (item.DirectionId, item.SupplierId, item.PurchasePrice, item.Currency, item.LeadTimeDays, item.MinQty, item.WearPart, item.Notes, item.PackQty, item.SafetyMonths) =
        (v.DirectionId, v.SupplierId, v.PurchasePrice, v.Currency, v.LeadTimeDays, v.MinQty, v.WearPart, v.Notes, v.PackQty, v.SafetyMonths);

    // ---------- План закупок ----------

    /// <summary>
    /// План закупок на horizon месяцев: по каждому товару с расходом или минимумом — сколько заказать (расход × (горизонт + срок поставки) +
    /// страховой запас − фактический остаток − уже заказанное, до целых коробок), по поставщикам; цена — закупочная из настроек или последней
    /// закупки 1С.
    /// </summary>
    public async Task<GoodsPlan> PlanAsync(GoodsPlanSearch s, CancellationToken ct)
    {
        if (s.Horizon is < 1 or > 24)
        {
            throw new FieldValidationException("Горизонт плана — от 1 до 24 месяцев.");
        }

        var data = await GoodsRowsAsync(Months(s.Months), null, null, ct);
        var all = Filter(data.Rows, s.Search, s.DirectionId, s.WearOnly).ToList();
        var rows = all
            .Select(r =>
            {
                var need = CrmGoodsMath.Need(r.Qty - r.Unrecorded, r.MinQty, r.PerMonth, r.LeadTimeDays, s.Horizon, r.SafetyMonths, r.OnOrder, r.PackQty);
                return (Row: r, Plan: new GoodsPlanRow(r.ItemId, r.Name, r.Code, r.Article, r.Unit, r.Qty, r.MinQty, r.PerMonth, r.LeadTimeDays, need, r.PurchasePrice,
                    r.Currency, r.PurchasePrice is { } p ? Math.Round(p * need, 2) : null, r.OrderBy, r.WearPart, r.Status, r.OnOrder, r.PackQty,
                    CrmGoodsMath.Boxes(need, r.PackQty), r.SafetyQty, r.Supplier, r.Unrecorded));
            })
            .Where(x => x.Plan.Need > 0)
            .ToList();

        const string NoSupplier = "Поставщик не указан";
        string SupplierOf(GoodsRow r) => r.Supplier ?? NoSupplier;
        var suppliers = rows.Select(x => SupplierOf(x.Row)).Distinct().OrderBy(x => x == NoSupplier).ThenBy(x => x).ToList();
        if (NullIfEmpty(s.Supplier) is { } only)
        {
            rows = rows.Where(x => SupplierOf(x.Row) == only).ToList();
        }

        // Порядок поставщиков — по сумме заказа в сумах (по курсам плана; валюта без курса в порядок не входит), без поставщика — последним.
        var rates = await RatesAsync(ct);
        var groups = rows.GroupBy(x => SupplierOf(x.Row))
            .Select(g => new GoodsPlanGroup(g.Key,
                g.Select(x => x.Plan).OrderBy(p => StatusOrder(p.Status)).ThenBy(p => p.OrderBy ?? DateOnly.MaxValue).ThenBy(p => p.Name).ToList(),
                Money(g.Select(x => x.Plan))))
            .OrderBy(g => g.Supplier == NoSupplier).ThenByDescending(g => g.Totals.Sum(m => Uzs(m.Amount, m.Currency, rates) ?? 0)).ThenBy(g => g.Supplier)
            .ToList();
        return new GoodsPlan(Today, s.Horizon, s.Months, groups, Money(rows.Select(x => x.Plan)), rows.Count, rows.Count(x => x.Plan.Amount is null), suppliers,
            data.HasData, await OneCSyncedAtAsync(ct), await FileStockAsync(ct), data.MovementKnown, CrmGoodsMath.DefaultSafetyMonths, all.Count(r => r.OnOrder > 0),
            data.FileSales);
    }

    private static List<CrmMoney> Money(IEnumerable<GoodsPlanRow> rows) =>
        rows.Where(r => r.Amount is not null && r.Currency is not null).GroupBy(r => r.Currency!).OrderBy(g => Array.IndexOf(Currencies, g.Key))
            .Select(g => new CrmMoney(g.Key, g.Sum(r => r.Amount!.Value))).ToList();
}
