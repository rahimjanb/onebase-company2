using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Sales.Metrics;
using OneBase.Application.Sales.Stock;
using OneBase.Domain.Sales;

namespace OneBase.Application.Sales.Primary;

/// <summary>
/// График отгрузок постоянным дилерам — как во вкладке «Первичка» «Полевого контроля» (build_dealer_schedule.py, «Автозаказ» по графику):
/// дни машин — 4-недельный цикл Пн–Сб от Sales:ShipmentCycleAnchor (sales."DealerSchedules"); вес рейса = план первички месяца ÷ рейсов в
/// месяц (рейсов за 4 недели × 13 ÷ 12), до 50 кг, в пределах машины; плана нет — среднее за 6 месяцев (серым, в итоги не входит). Факт —
/// первичка по дням (перемещения завода дилеру и заказы прямых клиентов, нетто возвратов). Прошедший день рейса без факта — «рейс не
/// состоялся», если и в соседние дни (не дни рейса) отгрузки не было: машина, ушедшая на день раньше или позже, рейс закрывает. Состав рейса — способом автозаказа: ближайший рейс добивает нехватку
/// до запаса на 15 дней, остальной вес — по доле скорости продаж региона; рейсы окна Sales:ShipmentPlanDays по очереди (первые рейсы дилеров,
/// потом повторные) разбирают доступный остаток завода. «Производству» — что нужно на рейсы окна без учёта завода против доступного на заводе.
/// </summary>
public sealed class ShipmentScheduleService(IAppDbContext db, SalesOptions options, PrimaryService primary, StockService stock, TimeProvider clock)
{
    private static readonly StringComparer Russian = StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true);

    /// <summary>Дилер графика, связанный с первичкой и остатками.</summary>
    private sealed record Dealer(
        SalesDealerSchedule Row,
        IReadOnlyList<int> Slots,
        string Binding,
        string? PartyName,
        string? Region,
        StockRegion? Stock,
        IReadOnlyList<PrimaryShipment> Rows,
        IReadOnlyDictionary<DateOnly, decimal> FactByDay,
        DateOnly? Last);

    /// <summary>Всё, что нужно для расчёта: сегодня, дилеры, планы регионов (регион, год, месяц), остатки и первичка.</summary>
    private sealed record Context(
        DateOnly Today,
        DateOnly Anchor,
        PrimaryScheduleData Primary,
        IReadOnlyList<Dealer> Dealers,
        IReadOnlyDictionary<(string Region, int Year, int Month), decimal> Plans,
        StockBase? Stock,
        IReadOnlyDictionary<long, decimal> FactoryFree);

    /// <summary>Рейс в окне плана: состав без учёта завода (Need) и с ним (Loaded).</summary>
    private sealed record PlannedFill(
        ShipmentPlannedTrip Trip,
        Dealer Dealer,
        IReadOnlyList<ShipmentFillItem> Items,
        IReadOnlyDictionary<long, AutoOrderItem> Info,
        ShipmentFill? Need,
        ShipmentFill? Loaded,
        bool History);

    private sealed record Window(DateOnly From, DateOnly To, IReadOnlyList<PlannedFill> Trips);

    // ---------------------------------------------------------------- загрузка

    private async Task<Context> LoadAsync(CancellationToken ct)
    {
        var today = SecondarySales.Today(clock.GetUtcNow());
        var anchor = ShipmentScheduleMath.Monday(options.ShipmentCycleAnchor);
        var rows = await db.SalesDealerSchedules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
        var data = await primary.ScheduleDataAsync(ct);
        var stockBase = await stock.BaseAsync(ct);
        var regions = await db.SalesRegions.AsNoTracking().Select(r => new { r.Id, r.Name }).ToListAsync(ct);
        var regionNames = regions.ToDictionary(r => r.Id, r => r.Name.Trim());

        var years = new[] { today.Year - 1, today.Year, today.Year + 1 };
        var planRows = await db.SalesRegionPlans.AsNoTracking()
            .Where(p => p.Kind == PlanKind.Primary && years.Contains(p.Year))
            .Select(p => new { p.RegionId, p.Year, p.Month, p.CategoryId, p.PlanKg })
            .ToListAsync(ct);
        var plans = planRows
            .Where(p => regionNames.ContainsKey(p.RegionId))
            .GroupBy(p => (Region: regionNames[p.RegionId], p.Year, p.Month))
            .Select(g => (g.Key, Plan: SalesMath.PlanTotal(g.Select(p => new PlanRow(p.RegionId, null, p.Month, p.CategoryId, p.PlanKg)))))
            .Where(x => x.Plan is > 0)
            .GroupBy(x => x.Key, x => x.Plan!.Value)
            .ToDictionary(g => g.Key, g => g.Sum());

        var dealerRegions = regions
            .Where(r => !options.IsExcludedBranch(r.Name) && !options.IsIgnoredBranch(r.Name))
            .Select(r => r.Name.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dealers = rows
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name, Russian)
            .Select(r => Bind(r, data, dealerRegions, stockBase))
            .ToList();

        var factory = stockBase.Items
            .Where(i => i.Factory is not null)
            .ToDictionary(i => i.Product.Id, i => i.Factory!.FreeKg ?? i.Factory.Kg ?? 0);
        return new Context(today, anchor, data, dealers, plans, stockBase, factory);
    }

    /// <summary>Строка графика → контрагент первички: регион дилера, затем прямой клиент, затем склад вне справочника регионов.</summary>
    private static Dealer Bind(SalesDealerSchedule row, PrimaryScheduleData data, IReadOnlySet<string> dealerRegions, StockBase stockBase)
    {
        var key = row.Counterparty.Trim();
        var slots = ShipmentScheduleMath.CleanSlots(row.Slots);
        string binding;
        string? partyName = null;
        string? region = null;
        IReadOnlyList<PrimaryShipment> rows;
        if (dealerRegions.Contains(key))
        {
            region = dealerRegions.First(r => string.Equals(r, key, StringComparison.OrdinalIgnoreCase));
            var party = data.Parties.Values.FirstOrDefault(p => p.Group == PrimaryGroups.Dealer && string.Equals(p.Sub ?? p.Name, region, StringComparison.OrdinalIgnoreCase));
            binding = ShipmentBindings.Region;
            partyName = party?.Name ?? region;
            rows = party is null ? [] : data.Rows.Where(s => s.Counterparty == party.Id).ToList();
        }
        else if (data.Parties.Values.FirstOrDefault(p => p.Group == PrimaryGroups.Direct && string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)) is { } client)
        {
            binding = ShipmentBindings.Client;
            partyName = client.Name;
            rows = data.Rows.Where(s => s.Counterparty == client.Id).ToList();
        }
        else if (data.OtherRows.Any(s => string.Equals(s.Counterparty, key, StringComparison.OrdinalIgnoreCase)))
        {
            binding = ShipmentBindings.Stock;
            partyName = key;
            rows = data.OtherRows.Where(s => string.Equals(s.Counterparty, key, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        else
        {
            binding = ShipmentBindings.None;
            rows = [];
        }

        var stockRegion = region is null ? null : stockBase.Snapshot.Regions.FirstOrDefault(r => string.Equals(r.Name, region, StringComparison.OrdinalIgnoreCase));
        var byDay = rows.GroupBy(s => s.Date).ToDictionary(g => g.Key, g => g.Sum(s => s.Amounts.Kg));
        var last = rows.Where(s => !s.IsReturn && s.Amounts.Kg > 0).Select(s => (DateOnly?)s.Date).Max();
        return new Dealer(row, slots, binding, partyName, region, stockRegion, rows, byDay, last);
    }

    // ---------------------------------------------------------------- план и рейсы

    /// <summary>
    /// План месяца для рейсов, как «Полевой контроль» (сверено 05.12.2026): план первички региона дилера; нет — последний загруженный план этого
    /// года (декабрь без плана — план ноября, FromMonth = 11); нет и его — план того же месяца прошлого года (январь до загрузки плана); нет и
    /// его — среднее за 6 месяцев до текущего (месяцы с отгрузкой), Average — подставлено среднее.
    /// </summary>
    private static (decimal? Plan, bool Average, string Source, int? FromMonth) PlanOf(Context c, Dealer d, int year, int month)
    {
        if (d.Region is { } region)
        {
            if (c.Plans.TryGetValue((region, year, month), out var plan))
            {
                return (plan, false, ShipmentPlanSources.Plan, null);
            }

            for (var m = month - 1; m >= 1; m--)
            {
                if (c.Plans.TryGetValue((region, year, m), out var earlier))
                {
                    return (earlier, false, ShipmentPlanSources.LastPlan, m);
                }
            }

            if (c.Plans.TryGetValue((region, year - 1, month), out var last))
            {
                return (last, false, ShipmentPlanSources.LastYear, null);
            }
        }

        var start = new DateOnly(c.Today.Year, c.Today.Month, 1).AddMonths(-6);
        var end = new DateOnly(c.Today.Year, c.Today.Month, 1);
        var months = d.Rows.Where(s => s.Date >= start && s.Date < end)
            .GroupBy(s => (s.Date.Year, s.Date.Month))
            .Select(g => g.Sum(s => s.Amounts.Kg))
            .Where(kg => kg > 0)
            .ToList();
        return months.Count == 0 ? (null, false, ShipmentPlanSources.None, null) : (Math.Round(months.Average()), true, ShipmentPlanSources.Average, null);
    }

    private decimal TripKgOf(Context c, Dealer d, int year, int month) =>
        ShipmentScheduleMath.TripKg(PlanOf(c, d, year, month).Plan, d.Slots.Count, d.Row.TruckMinKg, d.Row.TruckMaxKg, options.ShipmentTripRoundKg);

    /// <summary>Рейсы дилера впереди (с сегодня, без дней, где уже есть факт): день и вес рейса месяца этого дня.</summary>
    private List<(DateOnly Date, decimal Kg)> PlannedTrips(Context c, Dealer d, DateOnly to)
    {
        var tripKg = new Dictionary<(int, int), decimal>();
        return ShipmentScheduleMath.TripDays(d.Slots, c.Today, to, c.Anchor)
            .Where(day => d.FactByDay.GetValueOrDefault(day) == 0)
            .Select(day =>
            {
                var key = (day.Year, day.Month);
                if (!tripKg.TryGetValue(key, out var kg))
                {
                    tripKg[key] = kg = TripKgOf(c, d, day.Year, day.Month);
                }

                return (day, kg);
            })
            .Where(t => t.kg > 0)
            .ToList();
    }

    /// <summary>
    /// Товары для набора рейса дилера: склад региона в остатках — автозаказ региона; нет — его отгрузки за прошлый и текущий месяц. Запас дилера
    /// для дозагрузки до 20 дней — доступный остаток плюс бронь дилера (подтверждённые перемещения к нему): едущее к дилеру уже его запас, как в
    /// нехватке до 15 дней (RecBoxes её уже вычла).
    /// </summary>
    private (IReadOnlyList<ShipmentFillItem> Items, IReadOnlyDictionary<long, AutoOrderItem> Info, bool History) ItemsOf(Context c, Dealer d)
    {
        if (c.Stock is { } b && d.Stock is { } region)
        {
            var order = StockService.ComposeAutoOrder(b, region.Id);
            var info = order.Items.Where(i => i.BoxKg is > 0).ToDictionary(i => i.ProductId);
            var items = info.Values
                .Select(i => new ShipmentFillItem(i.ProductId, i.BoxKg!.Value, i.RecBoxes * i.BoxKg!.Value, Math.Max(0, i.KgPerDay ?? 0),
                    (i.FreeKg ?? i.StockKg) + i.DealerReservedKg))
                .ToList();
            return (items, info, false);
        }

        var from = new DateOnly(c.Today.Year, c.Today.Month, 1).AddMonths(-1);
        var history = d.Rows
            .Where(s => !s.IsReturn && s.Date >= from && s.ProductId is not null && s.Amounts.Boxes is > 0 && s.Amounts.Kg > 0)
            .GroupBy(s => s.ProductId!.Value)
            .Select(g => (Id: g.Key, Kg: g.Sum(s => s.Amounts.Kg), Boxes: g.Sum(s => s.Amounts.Boxes ?? 0)))
            .Where(x => x.Boxes > 0 && x.Kg > 0)
            .Select(x => new ShipmentFillItem(x.Id, x.Kg / x.Boxes, 0, x.Kg, 0))
            .ToList();
        return (history, new Dictionary<long, AutoOrderItem>(), true);
    }

    /// <summary>Набор рейса: состав «по истории» — только по доле отгрузок (без нехватки и дозагрузки).</summary>
    private ShipmentFill? FillOf(Dealer d, IReadOnlyList<ShipmentFillItem> items, bool history, decimal kg, bool first, IReadOnlyDictionary<long, decimal>? cap) =>
        ShipmentScheduleMath.Fill(items, kg, first && !history, history ? null : d.Row.TruckMinKg, history ? null : d.Row.TruckMaxKg, cap, options.ShipmentTopUpDays);

    /// <summary>
    /// Окно плана: рейсы с сегодня на Sales:ShipmentPlanDays дней по очереди (первые рейсы дилеров, потом повторные) — состав без учёта завода
    /// (что нужно) и с ним (что отгрузим; остаток завода уменьшается рейс за рейсом).
    /// </summary>
    private Window PlanWindow(Context c)
    {
        var to = c.Today.AddDays(Math.Max(1, options.ShipmentPlanDays) - 1);
        var byId = c.Dealers.ToDictionary(d => d.Row.Id);
        var queue = ShipmentScheduleMath.Queue(c.Dealers.SelectMany(d => PlannedTrips(c, d, to).Select(t => (d.Row.Id, t.Date, t.Kg))));
        var factory = c.FactoryFree.ToDictionary(x => x.Key, x => x.Value);
        var items = new Dictionary<Guid, (IReadOnlyList<ShipmentFillItem> Items, IReadOnlyDictionary<long, AutoOrderItem> Info, bool History)>();
        var fills = new List<PlannedFill>();
        foreach (var trip in queue)
        {
            var d = byId[trip.DealerId];
            if (!items.TryGetValue(d.Row.Id, out var set))
            {
                items[d.Row.Id] = set = ItemsOf(c, d);
            }

            var need = FillOf(d, set.Items, set.History, trip.Kg, trip.First, null);
            var loaded = FillOf(d, set.Items, set.History, trip.Kg, trip.First, factory);
            if (loaded is not null)
            {
                for (var k = 0; k < set.Items.Count; k++)
                {
                    var id = set.Items[k].ProductId;
                    factory[id] = factory.GetValueOrDefault(id) - loaded.Boxes[k] * set.Items[k].BoxKg;
                }
            }

            fills.Add(new PlannedFill(trip, d, set.Items, set.Info, need, loaded, set.History));
        }

        return new Window(c.Today, to, fills);
    }

    // ---------------------------------------------------------------- страница

    /// <summary>График за месяц (по умолчанию — текущий): календарь, таблица дилеров, ближайшие дни и «Производству».</summary>
    public async Task<ShipmentScheduleView> GetAsync(int? year, int? month, CancellationToken ct = default)
    {
        var c = await LoadAsync(ct);
        var current = new DateOnly(c.Today.Year, c.Today.Month, 1);
        var months = new List<DateOnly> { current.AddMonths(-1), current, current.AddMonths(1) }
            .Where(m => m.AddMonths(1).AddDays(-1) >= c.Anchor || m >= current)
            .ToList();
        var selected = year is { } y && month is >= 1 and <= 12 && months.Contains(new DateOnly(y, month.Value, 1)) ? new DateOnly(y, month.Value, 1) : current;
        var first = selected;
        var last = selected.AddMonths(1).AddDays(-1);
        var isCurrent = selected == current;
        var isPast = selected < current;

        var rows = new List<ShipmentDealerRow>();
        foreach (var d in c.Dealers)
        {
            var (plan, average, source, fromMonth) = PlanOf(c, d, selected.Year, selected.Month);
            var tripKg = TripKgOf(c, d, selected.Year, selected.Month);
            var slotDays = ShipmentScheduleMath.TripDays(d.Slots, first, last, c.Anchor).ToHashSet();
            bool IsSlot(DateOnly x) => ShipmentScheduleMath.SlotOf(x, c.Anchor) is { } s && d.Slots.Contains(s);
            // Машина ушла на день раньше или позже (отгрузка в соседний день, который сам не день рейса) — рейс состоялся.
            bool Shifted(DateOnly x) => d.FactByDay.GetValueOrDefault(x) > 0 && !IsSlot(x);
            var cells = new List<ShipmentCell>();
            for (var day = first; day <= last; day = day.AddDays(1))
            {
                var fact = d.FactByDay.GetValueOrDefault(day);
                if (fact != 0)
                {
                    cells.Add(new ShipmentCell(day.Day, fact, ShipmentCellKinds.Fact));
                }
                else if (slotDays.Contains(day) && tripKg > 0)
                {
                    if (day >= c.Today)
                    {
                        cells.Add(new ShipmentCell(day.Day, tripKg, ShipmentCellKinds.Plan));
                    }
                    else if (day >= c.Anchor && !Shifted(day.AddDays(-1)) && !Shifted(day.AddDays(1)))
                    {
                        cells.Add(new ShipmentCell(day.Day, tripKg, ShipmentCellKinds.Missed));
                    }
                }
            }

            var factKg = d.Rows.Where(s => s.Date >= first && s.Date <= last).Sum(s => s.Amounts.Kg);
            var tripsLeft = cells.Count(x => x.Kind == ShipmentCellKinds.Plan);
            var scheduled = tripsLeft * tripKg;
            var rest = plan is { } p ? SalesMath.Remaining(p, factKg) : (decimal?)null;
            var raw = plan is { } pl && d.Slots.Count > 0 ? pl / ShipmentScheduleMath.TripsPerMonth(d.Slots.Count) : 0;
            var shortKg = d.Row.TruckMaxKg is > 0 && raw > d.Row.TruckMaxKg && rest is { } r ? Math.Max(0, r - tripsLeft * d.Row.TruckMaxKg.Value) : 0;
            var next = PlannedTrips(c, d, c.Today.AddDays(62)).Select(t => (DateOnly?)t.Date).FirstOrDefault();
            var since = d.Last is { } l ? c.Today.DayNumber - l.DayNumber : (int?)null;
            var maxTrip = cells.Where(x => x.Kind != ShipmentCellKinds.Missed).Select(x => x.Kg).DefaultIfEmpty(0).Max();
            rows.Add(new ShipmentDealerRow(
                d.Row.Id, d.Row.Name, d.Row.Counterparty, d.Binding, d.PartyName, d.Stock is not null, d.Slots, ShipmentScheduleMath.Weekdays(d.Slots),
                d.Row.TruckMinKg, d.Row.TruckMaxKg, d.Row.Car,
                plan, average, source, fromMonth, factKg,
                average ? null : SalesMath.Ratio(factKg, plan),
                rest, tripsLeft, tripKg, scheduled,
                average || isPast ? null : SalesMath.Ratio(factKg + scheduled, plan),
                shortKg, next, d.Last, since, since > options.ShipmentLateDays, maxTrip < options.ShipmentSmallTripKg,
                cells,
                cells.Where(x => x.Kind == ShipmentCellKinds.Fact).Sum(x => x.Kg),
                cells.Where(x => x.Kind == ShipmentCellKinds.Plan).Sum(x => x.Kg)));
        }

        rows = rows.OrderByDescending(r => r.PlanKg ?? 0).ThenBy(r => r.Name, Russian).ToList();
        var days = new List<ShipmentDayColumn>();
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            var dayCells = rows.Select(r => (r.Small, Cell: r.Cells.FirstOrDefault(x => x.Day == day.Day))).Where(x => x.Cell is not null).ToList();
            if (ShipmentScheduleMath.Weekday(day) == 6 && dayCells.Count == 0)
            {
                continue; // воскресенье без отгрузок
            }

            decimal Sum(bool large, string kind) => dayCells.Where(x => (!large || !x.Small) && x.Cell!.Kind == kind).Sum(x => x.Cell!.Kg);
            var fact = Sum(false, ShipmentCellKinds.Fact);
            var plan = Sum(false, ShipmentCellKinds.Plan);
            days.Add(new ShipmentDayColumn(day, day.Day, ShipmentScheduleMath.Weekday(day), day == c.Today, day < c.Today, fact, plan,
                Sum(true, ShipmentCellKinds.Fact), Sum(true, ShipmentCellKinds.Plan), fact + plan > options.ShipmentDayCapKg));
        }

        // План, остаток и проценты — только дилеры с планом (среднее вместо плана в них не входит); факт и рейсы — все дилеры графика.
        var counted = rows.Where(r => !r.PlanIsAverage && r.PlanKg is not null).ToList();
        var planTotal = counted.Sum(r => r.PlanKg!.Value);
        var factCounted = counted.Sum(r => r.FactKg);
        var schedCounted = counted.Sum(r => r.ScheduledKg);
        var small = rows.Where(r => r.Small).ToList();
        var totals = new ShipmentTotals(
            planTotal, rows.Sum(r => r.FactKg), SalesMath.Ratio(factCounted, planTotal), counted.Sum(r => r.RestKg ?? 0), rows.Sum(r => r.ScheduledKg),
            rows.Sum(r => r.TripsLeft), isPast ? null : SalesMath.Ratio(factCounted + schedCounted, planTotal), rows.Count(r => r.PlanIsAverage),
            rows.Sum(r => r.CalendarFactKg), rows.Sum(r => r.CalendarPlanKg),
            rows.Where(r => !r.Small).Sum(r => r.CalendarFactKg), rows.Where(r => !r.Small).Sum(r => r.CalendarPlanKg),
            small.Count, small.Sum(r => r.CalendarFactKg + r.CalendarPlanKg));

        var window = PlanWindow(c);
        var names = c.Dealers.ToDictionary(d => d.Row.Id, d => d.Row.Name);
        var upcoming = window.Trips
            .GroupBy(t => t.Trip.Date)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var trips = g.OrderByDescending(t => t.Trip.Kg).Select(t => new ShipmentUpcomingTrip(t.Trip.DealerId, names[t.Trip.DealerId], t.Trip.Kg, t.Trip.First)).ToList();
                var total = trips.Sum(t => t.Kg) + c.Dealers.Sum(d => g.Key == c.Today ? d.FactByDay.GetValueOrDefault(g.Key) : 0);
                return new ShipmentUpcomingDay(g.Key, ShipmentScheduleMath.Weekday(g.Key), trips, trips.Sum(t => t.Kg), total > options.ShipmentDayCapKg);
            })
            .ToList();

        var notes = new List<string>();
        var unbound = c.Dealers.Where(d => d.Binding == ShipmentBindings.None).Select(d => d.Row.Name).ToList();
        if (unbound.Count > 0)
        {
            notes.Add($"Не найдены в первичке (проверьте контрагента в настройке графика): {string.Join(", ", unbound)}.");
        }

        return new ShipmentScheduleView(
            c.Today, c.Primary.AsOf, c.Primary.SyncedAt, c.Anchor, options.ShipmentDayCapKg, Math.Max(1, options.ShipmentPlanDays), StockMath.OrderCoverDays,
            options.ShipmentTopUpDays, options.ShipmentSmallTripKg, options.ShipmentLateDays,
            selected.Year, selected.Month, isCurrent, months.Select(m => new ShipmentMonthOption(m.Year, m.Month)).ToList(),
            days, rows, totals, upcoming, Production(c, window), c.Dealers.Count > 0, notes);
    }

    /// <summary>«Производству»: по товарам — нужно на рейсы окна (без учёта завода), доступно на заводе, уходит в рейсы и произвести.</summary>
    private static ShipmentProduction Production(Context c, Window window)
    {
        var need = new Dictionary<long, decimal>();
        var loaded = new Dictionary<long, decimal>();
        var trips = new Dictionary<long, int>();
        var boxKg = new Dictionary<long, decimal>();
        foreach (var t in window.Trips)
        {
            for (var k = 0; k < t.Items.Count; k++)
            {
                var item = t.Items[k];
                var n = (t.Need?.Boxes[k] ?? 0) * item.BoxKg;
                var l = (t.Loaded?.Boxes[k] ?? 0) * item.BoxKg;
                if (n <= 0 && l <= 0)
                {
                    continue;
                }

                need[item.ProductId] = need.GetValueOrDefault(item.ProductId) + n;
                loaded[item.ProductId] = loaded.GetValueOrDefault(item.ProductId) + l;
                trips[item.ProductId] = trips.GetValueOrDefault(item.ProductId) + 1;
                boxKg.TryAdd(item.ProductId, item.BoxKg);
            }
        }

        var baseItems = c.Stock?.Items.ToDictionary(i => i.Product.Id) ?? new Dictionary<long, StockBaseItem>();
        var products = c.Stock?.Snapshot.Products ?? new Dictionary<long, StockProduct>();
        var items = need.Keys
            .Select(id =>
            {
                var info = baseItems.GetValueOrDefault(id);
                var product = info?.Product ?? products.GetValueOrDefault(id);
                var box = info?.Product.BoxKg is > 0 ? info.Product.BoxKg : boxKg.GetValueOrDefault(id) is > 0 and var b ? b : (decimal?)null;
                var factory = Math.Max(0, c.FactoryFree.GetValueOrDefault(id));
                var shortKg = Math.Max(0, need[id] - factory);
                return new ShipmentNeedItem(id, product?.Code, product?.Name ?? $"Товар {id}", info?.Category ?? "—", box, need[id], box is > 0 ? need[id] / box : null,
                    factory, loaded.GetValueOrDefault(id), shortKg, box is > 0 ? Math.Ceiling(shortKg / box.Value - 0.0001m) : null, trips.GetValueOrDefault(id));
            })
            .OrderByDescending(i => i.ShortKg)
            .ThenByDescending(i => i.NeedKg)
            .ToList();
        var categories = items
            .GroupBy(i => i.Category)
            .Select(g => new ShipmentNeedCategory(g.Key, g.Sum(i => i.NeedKg), g.Sum(i => i.FactoryKg), g.Sum(i => i.LoadedKg), g.Sum(i => i.ShortKg), g.Count()))
            .OrderByDescending(g => g.NeedKg)
            .ToList();
        var withoutStock = window.Trips.Where(t => t.History).Select(t => t.Dealer.Row.Name).Distinct().ToList();
        return new ShipmentProduction(window.From, window.To, window.Trips.Count, window.Trips.Sum(t => t.Trip.Kg), items.Sum(i => i.NeedKg), items.Sum(i => i.LoadedKg),
            items.Sum(i => i.ShortKg), items.Count(i => i.ShortKg > 0), categories, items, c.Stock?.Snapshot.SnapshotDate, withoutStock);
    }

    // ---------------------------------------------------------------- состав рейса

    /// <summary>
    /// Состав рейса дилера на день: прошедший день или день с фактом — факт первички; рейс впереди — рекомендация (в окне плана — с учётом остатка
    /// завода, дальше — без него); рейс не состоялся и отгрузок дилеру после него не было — рекомендация «если машина поедет сейчас» (вид missed,
    /// без учёта завода). null — дилера нет или в этот день рейса нет.
    /// </summary>
    public async Task<ShipmentTripView?> TripAsync(Guid dealerId, DateOnly date, CancellationToken ct = default)
    {
        var c = await LoadAsync(ct);
        if (c.Dealers.FirstOrDefault(d => d.Row.Id == dealerId) is not { } d)
        {
            return null;
        }

        var products = c.Stock?.Snapshot.Products ?? new Dictionary<long, StockProduct>();
        var categories = c.Stock?.Items.ToDictionary(i => i.Product.Id, i => i.Category) ?? new Dictionary<long, string>();
        var tripKg = TripKgOf(c, d, date.Year, date.Month);
        var regionId = d.Stock?.Id;
        var priceList = c.Stock?.Snapshot.PriceList;

        if (date < c.Today || d.FactByDay.GetValueOrDefault(date) != 0)
        {
            var info = c.Stock is { } b && d.Stock is { } region
                ? StockService.ComposeAutoOrder(b, region.Id).Items.ToDictionary(i => i.ProductId)
                : new Dictionary<long, AutoOrderItem>();
            var lines = d.Rows.Where(s => s.Date == date)
                .GroupBy(s => (s.ProductId, s.IsReturn))
                .Select(g =>
                {
                    var p = g.Key.ProductId is { } id ? products.GetValueOrDefault(id) : null;
                    var it = g.Key.ProductId is { } pid ? info.GetValueOrDefault(pid) : null;
                    var boxes = g.All(s => s.Amounts.Boxes is not null) ? g.Sum(s => s.Amounts.Boxes!.Value) : (decimal?)null;
                    return new ShipmentTripLine(g.Key.ProductId, p?.Code, p?.Name ?? (g.Key.ProductId is { } x ? $"Товар {x}" : "Без товара"),
                        g.Key.ProductId is { } cid ? categories.GetValueOrDefault(cid, "—") : "—",
                        boxes, it is not null && boxes is { } bx ? Math.Round(bx * it.UnitsPerBox, 3) : null, it?.Unit,
                        g.Sum(s => s.Amounts.Kg), g.Sum(s => s.Amounts.SumFactory), g.Key.IsReturn, false);
                })
                .OrderBy(l => l.IsReturn)
                .ThenByDescending(l => Math.Abs(l.Kg))
                .ToList();
            var slot = ShipmentScheduleMath.SlotOf(date, c.Anchor) is { } s0 && d.Slots.Contains(s0);
            if (lines.Count == 0 && slot && tripKg > 0 && (d.Last is null || d.Last < date))
            {
                // Рейс не состоялся, и после него дилеру ничего не отгружали: состав, если машина поедет сейчас, — как ближайший рейс (нехватка до
                // запаса, затем доля продаж), без учёта остатка завода. По нему — акт Excel.
                var (missedItems, missedInfo, missedHistory) = ItemsOf(c, d);
                var missedFill = FillOf(d, missedItems, missedHistory, tripKg, true, null);
                return Recommended(d, date, ShipmentCellKinds.Missed, tripKg, missedFill, missedItems, missedInfo, missedHistory, null, true, products, categories, regionId, priceList);
            }

            var sale = lines.Where(l => !l.IsReturn).ToList();
            var back = lines.Where(l => l.IsReturn).ToList();
            return new ShipmentTripView(d.Row.Id, d.Row.Name, d.Row.Counterparty, date, lines.Count > 0 ? ShipmentCellKinds.Fact : ShipmentCellKinds.Missed,
                slot ? tripKg : null, ShipmentFillModes.Fact, regionId, d.Region, false, null, 0, d.Row.TruckMinKg, d.Row.TruckMaxKg, StockMath.OrderCoverDays,
                options.ShipmentTopUpDays, lines, sale.Sum(l => l.Kg), sale.All(l => l.Boxes is not null) ? sale.Sum(l => l.Boxes ?? 0) : null,
                sale.Sum(l => l.Sum ?? 0), back.Sum(l => l.Kg), back.Sum(l => l.Sum ?? 0), [], priceList);
        }

        var window = PlanWindow(c);
        var planned = window.Trips.FirstOrDefault(t => t.Dealer.Row.Id == dealerId && t.Trip.Date == date);
        ShipmentFill? fill;
        IReadOnlyList<ShipmentFillItem> items;
        IReadOnlyDictionary<long, AutoOrderItem> infoById;
        bool history;
        var checkedFactory = planned is not null;
        bool first;
        if (planned is not null)
        {
            (fill, items, infoById, history) = (planned.Loaded, planned.Items, planned.Info, planned.History);
            first = planned.Trip.First;
        }
        else
        {
            var trips = PlannedTrips(c, d, date);
            if (trips.Count == 0 || trips[^1].Date != date)
            {
                return null; // в этот день рейса нет
            }

            (items, infoById, history) = ItemsOf(c, d);
            first = trips.Count == 1;
            fill = FillOf(d, items, history, trips[^1].Kg, first, null);
        }

        return Recommended(d, date, ShipmentCellKinds.Plan, planned?.Trip.Kg ?? tripKg, fill, items, infoById, history, checkedFactory ? window.To : null, first,
            products, categories, regionId, priceList);
    }

    /// <summary>
    /// Рекомендованный состав рейса (рейс впереди или несостоявшийся): строки по коробкам набора, чего не дал завод, итоги. windowEnd — рейс в
    /// окне плана (состав с учётом остатка завода); у состава «по истории» акта нет (RegionId null).
    /// </summary>
    private ShipmentTripView Recommended(Dealer d, DateOnly date, string kind, decimal planKg, ShipmentFill? fill, IReadOnlyList<ShipmentFillItem> items,
        IReadOnlyDictionary<long, AutoOrderItem> infoById, bool history, DateOnly? windowEnd, bool first, IReadOnlyDictionary<long, StockProduct> products,
        IReadOnlyDictionary<long, string> categories, string? regionId, string? priceList)
    {
        var planLines = new List<ShipmentTripLine>();
        if (fill is not null)
        {
            for (var k = 0; k < items.Count; k++)
            {
                var b = fill.Boxes[k];
                if (b <= 0)
                {
                    continue;
                }

                var it = infoById.GetValueOrDefault(items[k].ProductId);
                var p = products.GetValueOrDefault(items[k].ProductId);
                var qty = it is null ? (decimal?)null : Math.Round(b * it.UnitsPerBox, 3);
                planLines.Add(new ShipmentTripLine(items[k].ProductId, it?.Code ?? p?.Code, it?.Name ?? p?.Name ?? $"Товар {items[k].ProductId}",
                    it?.Category ?? categories.GetValueOrDefault(items[k].ProductId, "—"), b, qty, it?.Unit, b * items[k].BoxKg,
                    it?.Price is { } price && qty is { } q ? Math.Round(q * price, MidpointRounding.AwayFromZero) : null, false, fill.TopUp.Contains(items[k].ProductId)));
            }
        }

        planLines = planLines.OrderByDescending(l => l.Kg).ToList();
        var lack = (fill?.Lack ?? new Dictionary<long, decimal>())
            .Where(x => x.Value >= 1)
            .OrderByDescending(x => x.Value)
            .Select(x => new ShipmentLack(x.Key, products.GetValueOrDefault(x.Key)?.Code, products.GetValueOrDefault(x.Key)?.Name ?? $"Товар {x.Key}", x.Value))
            .ToList();
        return new ShipmentTripView(d.Row.Id, d.Row.Name, d.Row.Counterparty, date, kind, planKg,
            history ? ShipmentFillModes.History : fill?.Mode ?? ShipmentFillModes.Share, history ? null : regionId, d.Region, windowEnd is not null, windowEnd,
            fill?.NeedKg ?? 0, d.Row.TruckMinKg, d.Row.TruckMaxKg, StockMath.OrderCoverDays, options.ShipmentTopUpDays, planLines,
            planLines.Sum(l => l.Kg), planLines.Sum(l => l.Boxes ?? 0), planLines.Sum(l => l.Sum ?? 0), 0, null, lack, priceList,
            first);
    }

    // ---------------------------------------------------------------- автозаказ по графику

    /// <summary>
    /// Автозаказ региона с ближайшим рейсом по графику («по графику» в «Автозаказе»): вес и день — из графика, состав — тем же набором, что
    /// у рейса (в окне плана — с учётом остатка завода). Регион не в графике или рейсов нет — Trip null и причина.
    /// </summary>
    public async Task<AutoOrderView> AutoOrderAsync(string? regionId, CancellationToken ct = default)
    {
        var view = await stock.AutoOrderAsync(regionId, ct);
        var c = await LoadAsync(ct);
        var d = c.Dealers.FirstOrDefault(x => x.Stock is not null && string.Equals(x.Stock.Id, view.RegionId, StringComparison.OrdinalIgnoreCase));
        if (d is null)
        {
            return view with { TripMissing = AutoOrderTripMissing.NotInSchedule };
        }

        var trips = PlannedTrips(c, d, c.Today.AddDays(62));
        if (trips.Count == 0)
        {
            return view with { TripMissing = AutoOrderTripMissing.NoTrips };
        }

        var next = trips[0];
        var window = PlanWindow(c);
        var planned = window.Trips.FirstOrDefault(t => t.Dealer.Row.Id == d.Row.Id && t.Trip.Date == next.Date);
        var (items, _, history) = planned is null ? ItemsOf(c, d) : (planned.Items, planned.Info, planned.History);
        var fill = planned is not null ? planned.Loaded : FillOf(d, items, history, next.Kg, true, null);
        var boxes = new Dictionary<long, int>();
        if (fill is not null)
        {
            for (var k = 0; k < items.Count; k++)
            {
                if (fill.Boxes[k] > 0)
                {
                    boxes[items[k].ProductId] = fill.Boxes[k];
                }
            }
        }

        var free = view.Items.Sum(i => i.FreeKg ?? i.StockKg);
        var speed = view.Items.Sum(i => Math.Max(0, i.KgPerDay ?? 0));
        var kg = fill?.Kg ?? 0;
        var needKg = fill?.NeedKg ?? 0;
        var (plan, average, planSource, planFromMonth) = PlanOf(c, d, c.Today.Year, c.Today.Month);
        var monthStart = new DateOnly(c.Today.Year, c.Today.Month, 1);
        var monthFact = d.Rows.Where(s => s.Date >= monthStart).Sum(s => s.Amounts.Kg);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var mode = fill?.Mode ?? ShipmentFillModes.Share;
        var lackKg = fill?.Lack.Values.Sum() ?? 0;
        var shortKg = next.Kg - kg;
        decimal shortFactory = 0, shortEnough = 0;
        if (shortKg >= Math.Max(50, next.Kg * 0.02m))
        {
            shortFactory = Math.Min(lackKg, shortKg);
            var rest = shortKg - shortFactory;
            shortEnough = rest >= 1 && mode != ShipmentFillModes.Cut ? rest : 0;
        }
        else
        {
            shortKg = 0;
        }

        var coverAfter = speed > 0 ? (free + kg) / speed : (decimal?)null;
        var trip = new AutoOrderTrip(d.Row.Id, d.Row.Name, next.Date, next.Kg, needKg, kg,
            speed > 0 ? free / speed : null, coverAfter, speed > 0 ? (free + needKg) / speed : null,
            plan, average, monthFact, plan is { } p ? SalesMath.Remaining(p, monthFact) : null, trips.Count(t => t.Date <= monthEnd),
            mode, lackKg, d.Row.TruckMaxKg, planned is not null, boxes, shortKg, shortFactory, shortEnough,
            shortKg > 0 && mode == ShipmentFillModes.Cut && d.Row.TruckMaxKg is > 0, coverAfter > 30, planSource, planFromMonth);
        return view with { Trip = trip };
    }

    // ---------------------------------------------------------------- настройка графика

    /// <summary>Строки графика (и выключенные) с тем, как каждая найдена в первичке, и контрагенты для выбора.</summary>
    public async Task<ShipmentScheduleSetup> SetupAsync(CancellationToken ct = default)
    {
        var rows = await db.SalesDealerSchedules.AsNoTracking().ToListAsync(ct);
        var data = await primary.ScheduleDataAsync(ct);
        var stockBase = await stock.BaseAsync(ct);
        var regions = await db.SalesRegions.AsNoTracking().Select(r => new { r.Name, r.DealerName }).ToListAsync(ct);
        var dealerRegions = regions.Where(r => !options.IsExcludedBranch(r.Name) && !options.IsIgnoredBranch(r.Name)).ToList();
        var regionSet = dealerRegions.Select(r => r.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var setupRows = rows
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name, Russian)
            .Select(r =>
            {
                var d = Bind(r, data, regionSet, stockBase);
                return new ShipmentScheduleSetupRow(r.Id, r.Name, r.Counterparty, d.Slots, r.TruckMinKg, r.TruckMaxKg, r.Car, r.IsActive, d.Binding, d.PartyName);
            })
            .ToList();

        var year = SecondarySales.Today(clock.GetUtcNow()).Year;
        var options2 = dealerRegions
            .OrderBy(r => r.Name, Russian)
            .Select(r => new ShipmentCounterpartyOption(r.Name.Trim(), string.IsNullOrWhiteSpace(r.DealerName) ? r.Name.Trim() : r.DealerName.Trim(), ShipmentBindings.Region, r.Name.Trim()))
            .Concat(data.Parties.Values.Where(p => p.Group == PrimaryGroups.Direct).OrderBy(p => p.Name, Russian)
                .Select(p => new ShipmentCounterpartyOption(p.Name, p.Name, ShipmentBindings.Client, p.Sub)))
            .Concat(data.OtherRows.Where(s => s.Date.Year >= year - 1).Select(s => s.Counterparty).Distinct(StringComparer.OrdinalIgnoreCase).Order(Russian)
                .Select(n => new ShipmentCounterpartyOption(n, n, ShipmentBindings.Stock, null)))
            .ToList();
        return new ShipmentScheduleSetup(ShipmentScheduleMath.Monday(options.ShipmentCycleAnchor), options.ShipmentDayCapKg, setupRows, options2);
    }

    /// <summary>
    /// Сохранить график целиком: строки с Id обновляются, новые добавляются, отсутствующие удаляются. Ошибка проверки — ArgumentException
    /// (нет подписи или контрагента, контрагент повторяется, день цикла вне 0..23, мин. машины больше макс.).
    /// </summary>
    public async Task<ShipmentScheduleSetup> SaveAsync(ShipmentScheduleSave input, CancellationToken ct = default)
    {
        var rows = input.Rows ?? [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var name = r.Name?.Trim();
            var key = r.Counterparty?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 200)
            {
                throw new ArgumentException("У каждой строки графика нужна подпись дилера (до 200 символов).");
            }

            if (string.IsNullOrEmpty(key) || key.Length > 200)
            {
                throw new ArgumentException($"«{name}»: не выбран контрагент первички.");
            }

            if (!seen.Add(key))
            {
                throw new ArgumentException($"Контрагент «{key}» в графике дважды.");
            }

            if ((r.Slots ?? []).Any(s => s is < 0 or >= ShipmentScheduleMath.CycleDays))
            {
                throw new ArgumentException($"«{name}»: день цикла должен быть от 0 до {ShipmentScheduleMath.CycleDays - 1}.");
            }

            if (r.TruckMinKg is < 0 || r.TruckMaxKg is < 0 || (r.TruckMinKg is > 0 && r.TruckMaxKg is > 0 && r.TruckMinKg > r.TruckMaxKg))
            {
                throw new ArgumentException($"«{name}»: мин. машины больше макс. или вес отрицательный.");
            }

            if (r.Car is { Length: > 100 })
            {
                throw new ArgumentException($"«{name}»: название машины — до 100 символов.");
            }
        }

        var existing = await db.SalesDealerSchedules.ToListAsync(ct);
        var keep = rows.Where(r => r.Id is not null).Select(r => r.Id!.Value).ToHashSet();
        db.SalesDealerSchedules.RemoveRange(existing.Where(e => !keep.Contains(e.Id)));
        var now = clock.GetUtcNow();
        var order = 0;
        foreach (var r in rows)
        {
            var entity = r.Id is { } id ? existing.FirstOrDefault(e => e.Id == id) : null;
            if (entity is null)
            {
                entity = new SalesDealerSchedule { Name = r.Name!.Trim(), Counterparty = r.Counterparty!.Trim() };
                db.SalesDealerSchedules.Add(entity);
            }

            entity.Name = r.Name!.Trim();
            entity.Counterparty = r.Counterparty!.Trim();
            entity.Slots = ShipmentScheduleMath.CleanSlots(r.Slots);
            entity.TruckMinKg = r.TruckMinKg is > 0 ? r.TruckMinKg : null;
            entity.TruckMaxKg = r.TruckMaxKg is > 0 ? r.TruckMaxKg : null;
            entity.Car = string.IsNullOrWhiteSpace(r.Car) ? null : r.Car.Trim();
            entity.IsActive = r.IsActive;
            entity.SortOrder = order++;
            entity.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return await SetupAsync(ct);
    }
}
