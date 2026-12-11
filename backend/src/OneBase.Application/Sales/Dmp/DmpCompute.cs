namespace OneBase.Application.Sales.Dmp;

/// <summary>Приход стеллажей на склад региона: перемещение с завода, принятое дилером (дата — приёмка).</summary>
public sealed record DmpReceipt(string Region, DateOnly Date, decimal Qty);

/// <summary>Остаток стеллажей на складе: Region — регион склада; Factory — склад завода (в остаток дилеров не входит).</summary>
public sealed record DmpBalance(string Region, bool Factory, decimal Qty);

/// <summary>Вид строки стеллажа в документе магазина.</summary>
public enum DmpMove
{
    /// <summary>Заказ доставлен — стеллаж установлен.</summary>
    Installed,

    /// <summary>Заказ отдан — стеллаж выдан, доставка не подтверждена.</summary>
    Issued,

    /// <summary>Возврат стеллажа от магазина.</summary>
    Returned,
}

/// <summary>Строка стеллажа в заказе или возврате магазина. Date — дата реализации (у возврата — дата документа).</summary>
public sealed record DmpShelfLine(long DocumentId, DmpMove Move, DateOnly Date, long MarketId, long? AgentId, string Region, decimal Qty);

/// <summary>
/// Продажа магазина без стеллажей: строки заказа (Kg &gt; 0) или возврата (Kg &lt; 0) одного документа за день. FocusKg — вес категории, под
/// которую стоит стеллаж.
/// </summary>
public sealed record DmpSale(long MarketId, long DocumentId, bool Return, DateOnly Date, decimal Kg, decimal FocusKg, decimal Sum = 0, decimal FocusSum = 0);

/// <summary>Заказы магазина за окно: число заказов, вес и вес категории стеллажа, сумма и сумма категории (возвраты вычтены).</summary>
public sealed record DmpOrders(int Orders, decimal Kg, decimal FocusKg, decimal Sum = 0, decimal FocusSum = 0)
{
    public static readonly DmpOrders Empty = new(0, 0, 0);
}

/// <summary>
/// Период ДМП (как «Полевой контроль» с 03.12.2026): месяц Key «ГГГГ-ММ» — с 5-го числа по 4-е следующего, самый первый — с начала (From = null).
/// </summary>
public sealed record DmpPeriod(string Key, int Year, int Month, DateOnly? From, DateOnly To);

/// <summary>Визит Linko в магазин со стеллажом: день, в плане ли, сделан ли.</summary>
public sealed record DmpVisit(long MarketId, DateOnly Day, bool InPlan, bool Done);

/// <summary>Заказ магазина по дню создания (не отменён): документ и есть ли в нём категория стеллажа.</summary>
public sealed record DmpDayOrder(long MarketId, long DocumentId, DateOnly Day, bool Focus);

/// <summary>Неделя месяца даты данных (1–7, 8–14, 15–21, 22–конец): State — before (до установки), done (прошла или идёт), future; заказы без наполнения.</summary>
public sealed record DmpWeek(DateOnly From, DateOnly To, string State, DmpOrders Orders);

/// <summary>
/// «ДМП на маршруте» за день: регион и ТП (кто ставил стеллаж), магазинов со стеллажом — в плане визитов, зашли по плану, вне плана, всего,
/// с заказом (создан в этот день, кроме заказа со стеллажом), из них с категорией стеллажа (Twizos), заказ с визита (зашли и был заказ).
/// </summary>
public sealed record DmpRouteRow(DateOnly Day, string Region, string Agent, int Plan, int OnPlan, int OffPlan, int Visited, int Orders, int Focus, int OrdersOnVisit);

/// <summary>Вес магазина за месяц: весь и категории стеллажа (возвраты вычтены).</summary>
public sealed record DmpMonthKg(int Year, int Month, decimal Kg, decimal FocusKg);

/// <summary>
/// Регион (склад дилера): получено с завода (и даты прихода), остаток на складе, установлено в магазины (за вычетом возвратов), выдано без
/// подтверждения, магазинов с установленным стеллажом.
/// </summary>
/// В периоде: Received и Installed — за период, ReceivedTotal — получено на его конец (база «% установлено»), Left — у идущего периода остаток Linko,
/// у закрытого — получено − установлено на его конец. Mismatch («не сходится», только за всё время) — получено − на складе − установлено − выдано.
public sealed record DmpRegionRow(
    string Region,
    decimal Received,
    IReadOnlyList<DateOnly> ReceivedDates,
    decimal Left,
    decimal Installed,
    decimal Issued,
    int Shops,
    decimal ReceivedTotal = 0,
    decimal? Mismatch = null);

/// <summary>
/// Магазин со стеллажом. Date — первая установка (без неё — первая выдача); Qty — установлено за вычетом возвратов, Issued — выдано без
/// подтверждения. Fill — заказ, которым привезли стеллаж (наполнение). Before и After — заказы магазина за Days дней до и после установки
/// (Days — дней от установки до даты данных, окна равные; заказ наполнения ни в одно не входит). LastOrder и IdleDays — последний заказ
/// и сколько дней назад.
/// </summary>
public sealed record DmpShopRow(
    long MarketId,
    string Market,
    string Region,
    long? AgentId,
    string? Agent,
    DateOnly Date,
    decimal Qty,
    decimal Issued,
    DmpOrders Fill,
    int Days,
    DmpOrders Before,
    DmpOrders After,
    DateOnly? LastOrder,
    int? IdleDays,
    IReadOnlyList<DmpMonthKg> Months,
    IReadOnlyList<DmpWeek>? Weeks = null,
    DmpOrders? Since = null,
    decimal? PerMonth = null,
    decimal? EveryDays = null);

/// <summary>
/// «ДМП»: стеллажи в магазинах — как вкладка «ДМП» «Полевого контроля». AsOf — дата данных; Products — товары-стеллажи; FocusCategory —
/// категория стеллажа; FactoryLeft — остаток на складе завода; Months — месяцы помесячного веса магазинов (последний — месяц AsOf).
/// </summary>
/// Periods — периоды для выбора, Period — выбранный (null — всё время); Route — «ДМП на маршруте» по дням [RouteFrom; RouteTo], VisitsThrough —
/// последний день визитов в копии.
public sealed record DmpView(
    DateOnly AsOf,
    IReadOnlyList<string> Products,
    string? FocusCategory,
    decimal Received,
    decimal Left,
    decimal FactoryLeft,
    decimal Installed,
    decimal Issued,
    int Shops,
    IReadOnlyList<DmpRegionRow> Regions,
    IReadOnlyList<DmpShopRow> ShopRows,
    IReadOnlyList<DmpMonthKg> Months,
    IReadOnlyList<DmpPeriod>? Periods = null,
    string? Period = null,
    decimal ReceivedTotal = 0,
    decimal? Mismatch = null,
    IReadOnlyList<DmpRouteRow>? Route = null,
    DateOnly? RouteFrom = null,
    DateOnly? RouteTo = null,
    DateOnly? VisitsThrough = null);

/// <summary>
/// Расчёт «ДМП» из строк копии Linko (DmpService их загружает). Путь стеллажа: завод → склад дилера (перемещение) → магазин (заказ со
/// строкой стеллажа: «доставлен» — установлен, «отдан» — выдан, не подтверждён; возврат стеллажа вычитается). По магазину — как он
/// заказывает: наполнение (заказ со стеллажом), заказы до и после установки за равное число дней, вес по месяцам.
/// </summary>
public static class DmpCompute
{
    public const int MonthsShown = 4;

    public static DmpView Build(
        DateOnly asOf,
        IReadOnlyList<string> products,
        string? focusCategory,
        IReadOnlyList<DmpReceipt> receipts,
        IReadOnlyList<DmpBalance> balances,
        IReadOnlyList<DmpShelfLine> shelves,
        IReadOnlyList<DmpSale> sales,
        IReadOnlyDictionary<long, string> markets,
        IReadOnlyDictionary<long, string> agents,
        DmpPeriod? period = null,
        IReadOnlyList<DmpVisit>? visits = null,
        IReadOnlyList<DmpDayOrder>? dayOrders = null)
    {
        bool In(DateOnly d) => period is null || ((period.From is not { } from || d >= from) && d <= period.To);
        bool UpTo(DateOnly d) => period is null || d <= period.To;
        var current = period is null || period.To >= asOf;
        var weeks = WeeksOf(asOf);
        var fills = new Dictionary<long, long>();

        var months = Enumerable.Range(0, MonthsShown)
            .Select(i => new DateOnly(asOf.Year, asOf.Month, 1).AddMonths(i - MonthsShown + 1))
            .Select(m => new DmpMonthKg(m.Year, m.Month, 0, 0))
            .ToList();
        var salesOf = sales.Where(s => s.Date <= asOf).GroupBy(s => s.MarketId).ToDictionary(g => g.Key, g => g.ToList());

        var shops = new List<DmpShopRow>();
        foreach (var group in shelves.Where(s => s.Date <= asOf).GroupBy(s => s.MarketId))
        {
            var lines = group.OrderBy(s => s.Date).ThenBy(s => s.DocumentId).ToList();
            var installed = lines.Where(s => s.Move == DmpMove.Installed).ToList();
            var issued = lines.Where(s => s.Move == DmpMove.Issued).ToList();
            if (installed.Count == 0 && issued.Count == 0)
            {
                continue; // только возврат: стеллаж в периоде не ставили
            }

            var first = installed.Count > 0 ? installed[0] : issued[0];
            var qty = Math.Max(0, installed.Sum(s => s.Qty) - lines.Where(s => s.Move == DmpMove.Returned).Sum(s => s.Qty));
            var own = salesOf.GetValueOrDefault(group.Key) ?? [];
            var fillIds = installed.Concat(issued).Select(s => s.DocumentId).ToHashSet();
            var fillDoc = first.DocumentId;
            var days = Math.Max(0, asOf.DayNumber - first.Date.DayNumber);
            var rest = own.Where(s => !(fillIds.Contains(s.DocumentId) && !s.Return)).ToList();
            var orders = own.Where(s => !s.Return && s.Kg > 0).ToList();
            var last = orders.Count > 0 ? orders.Max(s => s.Date) : (DateOnly?)null;
            var after = Orders(rest.Where(s => s.Date > first.Date && s.Date <= first.Date.AddDays(days)));
            fills[group.Key] = fillDoc;

            shops.Add(new DmpShopRow(
                group.Key,
                markets.GetValueOrDefault(group.Key) ?? $"Магазин {group.Key}",
                first.Region,
                first.AgentId,
                first.AgentId is { } a ? agents.GetValueOrDefault(a) : null,
                first.Date,
                qty,
                issued.Sum(s => s.Qty),
                Orders(own.Where(s => s.DocumentId == fillDoc && !s.Return)),
                days,
                Orders(rest.Where(s => s.Date >= first.Date.AddDays(-days) && s.Date < first.Date)),
                after,
                last,
                last is { } l ? asOf.DayNumber - l.DayNumber : null,
                months.Select(m =>
                {
                    var inMonth = own.Where(s => s.Date.Year == m.Year && s.Date.Month == m.Month).ToList();
                    return m with { Kg = inMonth.Sum(s => s.Kg), FocusKg = inMonth.Sum(s => s.FocusKg) };
                }).ToList(),
                // Закуп по неделям месяца даты данных (как «Полевой контроль» с 16.11.2026: категория стеллажа — кг и сумы), без наполнения.
                weeks.Select(w => new DmpWeek(w.From, w.To, w.To < first.Date ? "before" : w.From > asOf ? "future" : "done",
                    w.To < first.Date || w.From > asOf ? DmpOrders.Empty : Orders(rest.Where(s => s.Date >= w.From && s.Date <= w.To && s.Date >= first.Date)))).ToList(),
                Orders(own.Where(s => s.Date >= first.Date)), // с начала — с заказа со стеллажом
                days > 0 ? Math.Round(after.Orders * 30m / days, 1) : null, // закупов в месяц после установки
                after.Orders > 0 ? Math.Round((decimal)days / after.Orders, 1) : null));
        }

        var dealerBalances = balances.Where(b => !b.Factory).ToList();
        var periodShops = period is null ? shops : shops.Where(s => In(s.Date)).ToList(); // магазин — в периоде своей установки, как у эталона
        var regionNames = receipts.Select(r => r.Region)
            .Concat(dealerBalances.Select(b => b.Region))
            .Concat(shops.Select(s => s.Region))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var regions = regionNames
            .Select(name =>
            {
                bool Same(string region) => string.Equals(region, name, StringComparison.OrdinalIgnoreCase);
                var own = periodShops.Where(s => Same(s.Region)).ToList();
                var receivedTotal = receipts.Where(r => Same(r.Region) && UpTo(r.Date)).Sum(r => r.Qty);
                var installedTotal = shops.Where(s => Same(s.Region) && UpTo(s.Date)).Sum(s => s.Qty);
                var left = current ? dealerBalances.Where(b => Same(b.Region)).Sum(b => b.Qty) : Math.Max(0, receivedTotal - installedTotal);
                var received = receipts.Where(r => Same(r.Region) && In(r.Date)).Sum(r => r.Qty);
                var installed = own.Sum(s => s.Qty);
                var issued = own.Sum(s => s.Issued);
                return new DmpRegionRow(
                    name,
                    received,
                    receipts.Where(r => Same(r.Region) && In(r.Date)).Select(r => r.Date).Distinct().Order().ToList(),
                    left,
                    installed,
                    issued,
                    own.Count(s => s.Qty > 0),
                    receivedTotal,
                    period is null ? received - left - installed - issued : null);
            })
            .Where(r => r.ReceivedTotal != 0 || r.Left != 0 || r.Installed != 0 || r.Issued != 0)
            .OrderByDescending(r => r.Installed).ThenByDescending(r => r.Received).ThenBy(r => r.Region, StringComparer.CurrentCulture)
            .ToList();

        var (route, routeFrom, routeTo) = Route(asOf, period, periodShops, visits ?? [], dayOrders ?? [], fills);
        return new DmpView(
            asOf,
            products,
            focusCategory,
            regions.Sum(r => r.Received),
            regions.Sum(r => r.Left),
            balances.Where(b => b.Factory).Sum(b => b.Qty),
            regions.Sum(r => r.Installed),
            regions.Sum(r => r.Issued),
            regions.Sum(r => r.Shops),
            regions,
            periodShops.OrderByDescending(s => s.Date).ThenBy(s => s.Region, StringComparer.CurrentCulture).ThenBy(s => s.Market, StringComparer.CurrentCulture).ToList(),
            months,
            Periods(receipts.Select(r => r.Date).Concat(shelves.Select(s => s.Date)).Where(d => d <= asOf).DefaultIfEmpty(asOf).Min(), asOf),
            period?.Key,
            regions.Sum(r => r.ReceivedTotal),
            period is null ? regions.Sum(r => r.Mismatch ?? 0) : null,
            route,
            routeFrom,
            routeTo,
            visits is { Count: > 0 } ? visits.Max(v => v.Day) : null);
    }

    /// <summary>Периоды ДМП с месяца первого прихода или установки по дату данных: месяц — с 5-го по 4-е следующего, первый — с начала.</summary>
    public static IReadOnlyList<DmpPeriod> Periods(DateOnly first, DateOnly asOf)
    {
        var list = new List<DmpPeriod>();
        for (var k = new DateOnly(first.Year, first.Month, 1); k.AddDays(4) <= asOf; k = k.AddMonths(1))
        {
            list.Add(new DmpPeriod($"{k:yyyy-MM}", k.Year, k.Month, list.Count == 0 ? null : k.AddDays(4), k.AddMonths(1).AddDays(3)));
        }

        return list;
    }

    /// <summary>Недели месяца даты данных: 1–7, 8–14, 15–21, 22–последний день.</summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> WeeksOf(DateOnly asOf)
    {
        var start = new DateOnly(asOf.Year, asOf.Month, 1);
        var end = start.AddMonths(1).AddDays(-1);
        return [(start, start.AddDays(6)), (start.AddDays(7), start.AddDays(13)), (start.AddDays(14), start.AddDays(20)), (start.AddDays(21), end)];
    }

    /// <summary>
    /// «ДМП на маршруте» (как «Полевой контроль» с 03.11.2026): магазины со стеллажом с дня установки по дням окна — за всё время это месяц даты
    /// данных, у периода — его дни (не позже даты данных). План — магазин в плане визитов; зашли — визит «сделан» по плану или вне плана;
    /// заказ — создан в этот день (кроме заказа со стеллажом); ТП — тот, кто ставил стеллаж.
    /// </summary>
    private static (List<DmpRouteRow> Rows, DateOnly From, DateOnly To) Route(
        DateOnly asOf, DmpPeriod? period, IReadOnlyList<DmpShopRow> shops, IReadOnlyList<DmpVisit> visits, IReadOnlyList<DmpDayOrder> orders,
        IReadOnlyDictionary<long, long> fills)
    {
        var from = period is null ? new DateOnly(asOf.Year, asOf.Month, 1) : period.From ?? (shops.Count > 0 ? shops.Min(s => s.Date) : asOf);
        var to = period is null || period.To > asOf ? asOf : period.To;
        var shopOf = shops.ToDictionary(s => s.MarketId);
        var visitsOf = visits.Where(v => v.Day >= from && v.Day <= to && shopOf.ContainsKey(v.MarketId)).ToLookup(v => (v.MarketId, v.Day));
        var ordersOf = orders.Where(o => o.Day >= from && o.Day <= to && shopOf.ContainsKey(o.MarketId) && fills.GetValueOrDefault(o.MarketId) != o.DocumentId)
            .ToLookup(o => (o.MarketId, o.Day));
        var keys = visitsOf.Select(g => g.Key).Concat(ordersOf.Select(g => g.Key)).Distinct();
        var rows = new Dictionary<(DateOnly Day, string Region, string Agent), int[]>();
        foreach (var (market, day) in keys)
        {
            var shop = shopOf[market];
            if (day < shop.Date)
            {
                continue; // до установки магазин ещё не «со стеллажом»
            }

            var v = visitsOf[(market, day)].ToList();
            var o = ordersOf[(market, day)].ToList();
            var plan = v.Any(x => x.InPlan);
            var onPlan = v.Any(x => x.InPlan && x.Done);
            var offPlan = !onPlan && v.Any(x => !x.InPlan && x.Done);
            var ordered = o.Count > 0;
            var key = (day, shop.Region, shop.Agent ?? "—");
            if (!rows.TryGetValue(key, out var a))
            {
                rows[key] = a = new int[7];
            }

            a[0] += plan ? 1 : 0;
            a[1] += onPlan ? 1 : 0;
            a[2] += offPlan ? 1 : 0;
            a[3] += onPlan || offPlan ? 1 : 0;
            a[4] += ordered ? 1 : 0;
            a[5] += o.Any(x => x.Focus) ? 1 : 0;
            a[6] += ordered && (onPlan || offPlan) ? 1 : 0;
        }

        return (rows.Select(r => new DmpRouteRow(r.Key.Day, r.Key.Region, r.Key.Agent, r.Value[0], r.Value[1], r.Value[2], r.Value[3], r.Value[4], r.Value[5], r.Value[6]))
            .OrderBy(r => r.Day).ThenBy(r => r.Region, StringComparer.CurrentCulture).ThenBy(r => r.Agent, StringComparer.CurrentCulture).ToList(), from, to);
    }

    /// <summary>
    /// ДМП только по регионам regions (названия; охват РМ, как сборка РМ «Полевого контроля»): строки регионов и магазинов — его, итоги «получено,
    /// на складах, установлено, выдано, магазинов» — суммы его регионов (как и у всей страны); остаток завода — общий, не регион.
    /// </summary>
    public static DmpView ForRegions(DmpView view, IReadOnlySet<string> regions)
    {
        var own = view.Regions.Where(r => regions.Contains(r.Region.Trim())).ToList();
        return view with
        {
            Received = own.Sum(r => r.Received),
            Left = own.Sum(r => r.Left),
            Installed = own.Sum(r => r.Installed),
            Issued = own.Sum(r => r.Issued),
            Shops = own.Sum(r => r.Shops),
            ReceivedTotal = own.Sum(r => r.ReceivedTotal),
            Mismatch = view.Mismatch is null ? null : own.Sum(r => r.Mismatch ?? 0),
            Regions = own,
            ShopRows = view.ShopRows.Where(s => regions.Contains(s.Region.Trim())).ToList(),
            Route = view.Route?.Where(r => regions.Contains(r.Region.Trim())).ToList(),
        };
    }

    /// <summary>Заказы окна: число документов-заказов с весом, вес и вес категории за вычетом возвратов того же окна.</summary>
    private static DmpOrders Orders(IEnumerable<DmpSale> sales)
    {
        var list = sales.ToList();
        return list.Count == 0
            ? DmpOrders.Empty
            : new DmpOrders(list.Where(s => !s.Return && s.Kg > 0).Select(s => s.DocumentId).Distinct().Count(), list.Sum(s => s.Kg), list.Sum(s => s.FocusKg),
                list.Sum(s => s.Sum), list.Sum(s => s.FocusSum));
    }
}
