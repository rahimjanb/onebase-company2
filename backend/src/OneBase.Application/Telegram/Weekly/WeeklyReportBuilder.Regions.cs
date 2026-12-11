using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Sales;
using OneBase.Application.Sales.Metrics;
using OneBase.Application.Telegram.Reports;
using OneBase.Domain.Telegram;

namespace OneBase.Application.Telegram.Weekly;

// Еженедельный отчёт: СВР регионов, ДМП, сводки регионов РОП и РМ, группы по РМ, первичка.
public sealed partial class WeeklyReportBuilder
{
    /// <summary>
    /// Категории страниц дилеров и целей РОП и РМ, как в образцах: подпись и категория отчёта («Настройки продаж»). Остальные категории — «Прочее».
    /// </summary>
    public static readonly IReadOnlyList<(string Label, string Category)> FocusCategories =
        [("Twizos", "Придзел"), ("Могул", "Помадка"), ("Кекс", "Кекс"), ("Бамбук", "Бамбук")];

    /// <summary>Строки факта региона: неделя, те же дни прошлой недели, прошлый месяц по тот же рабочий день, месяц, прошлый месяц целиком.</summary>
    private sealed record RegionLines(IReadOnlyList<SaleLine> Week, IReadOnlyList<SaleLine> PrevWeek, IReadOnlyList<SaleLine>? PrevSame, IReadOnlyList<SaleLine> Month,
        IReadOnlyList<SaleLine> PrevMonth);

    // ---------- СВР региона ----------

    /// <summary>
    /// СВР региона: «Настройки продаж» или Linko (ScopeRegion, карточка региона), иначе человек с показателями СВР в KPI этого региона (если сам не
    /// работает как ТП), иначе — СВР «без региона» в KPI, чей план «Тотал» (и АКБ, если таких несколько) совпадает с планом региона: в Linko у
    /// СВР нет филиала, а план СВР — сумма планов его ТП. Нет — null (в PDF «вакансия»). Person — его KPI (КПУ и премия СВР на страницах РОП и РМ).
    /// </summary>
    private static (string? Name, KpiPerson? Person) Supervisor(ScopeRegion r, RegionView view, KpiView kpi, IReadOnlySet<long> team, decimal? akbPlan,
        HashSet<long> used, Func<long, bool> worksAsRep)
    {
        var own = kpi.Regions.FirstOrDefault(k => k.Id == r.Id.ToString())?.People.FirstOrDefault(p => p.Role == "СВР" && !team.Contains(p.Id) && !worksAsRep(p.Id));
        if ((r.Supervisor ?? view.Supervisor) is { Length: > 0 } configured)
        {
            return (WeeklyNames.Clean(configured), own);
        }

        if (own is not null)
        {
            return (WeeklyNames.Clean(own.Name), own);
        }

        var inferred = InferSupervisor(view.Kpi.PlanKg, akbPlan, kpi, used);
        if (inferred is null)
        {
            return (null, null);
        }

        used.Add(inferred.Id);
        return (WeeklyNames.Clean(inferred.Name), inferred);
    }

    /// <summary>
    /// СВР «без региона» в KPI Linko, чей план «Тотал» в кг равен плану региона (±0,5%); несколько — уточнение по плану АКБ (±2%); ни одного — единственный
    /// с планом АКБ, равным плану АКБ региона (±1); иначе null.
    /// </summary>
    internal static KpiPerson? InferSupervisor(decimal? planKg, decimal? akbPlan, KpiView kpi, IReadOnlySet<long>? used = null)
    {
        if (planKg is not > 0 || planKg is not { } plan)
        {
            return null;
        }

        var matches = kpi.Regions.Where(k => k.Id == "none").SelectMany(k => k.People)
            .Where(p => p.Role == "СВР" && used?.Contains(p.Id) != true)
            .Where(p => PlanOf(p, "Тотал", KpiMath.Kg) is { } total && Math.Abs(total - plan) <= Math.Max(1m, plan * 0.005m))
            .DistinctBy(p => p.Id)
            .ToList();
        if (matches.Count > 1 && akbPlan is > 0 && akbPlan is { } akb)
        {
            matches = matches.Where(p => PlanOf(p, "АКБ", null) is { } a && Math.Abs(a - akb) <= Math.Max(2m, akb * 0.02m)).ToList();
        }

        // «Тотал» СВР в Linko бывает заведён не равным сумме планов ТП (Шахрисабз: 16 339 против 27 387), а план АКБ СВР — та же сумма планов АКБ ТП
        // (421 = 421): тогда — единственный СВР с точно таким планом АКБ.
        if (matches.Count == 0 && akbPlan is > 0 && akbPlan is { } akbOnly)
        {
            matches = kpi.Regions.Where(k => k.Id == "none").SelectMany(k => k.People)
                .Where(p => p.Role == "СВР" && used?.Contains(p.Id) != true && PlanOf(p, "АКБ", null) is { } a && Math.Abs(a - akbOnly) <= 1)
                .DistinctBy(p => p.Id)
                .ToList();
        }

        return matches.Count == 1 ? matches[0] : null;
    }

    private static decimal? PlanOf(KpiPerson p, string label, string? unit) =>
        p.Cells.Where(c => KpiMath.Label(c.Name) == label && (unit is null || c.Unit == unit)).Select(c => (decimal?)c.Plan).FirstOrDefault();

    /// <summary>«Тотал» человека в KPI: в кг, без него — в сумах (доля, null — показателя нет).</summary>
    private static decimal? TotalPct(KpiPerson? p) =>
        p?.Cells.Where(c => KpiMath.Label(c.Name) == "Тотал").OrderBy(c => c.Unit == KpiMath.Kg ? 0 : 1).Select(c => (decimal?)c.Pct).FirstOrDefault();

    /// <summary>% АКБ области — АКБ регионов, у которых есть план АКБ, к сумме планов (АКБ регионов без плана в выполнение не входит).</summary>
    private static decimal? AkbForPlan(IEnumerable<WeeklyRegionMetrics> regions, decimal? akbPlan) =>
        WeeklyReportMath.Ratio(regions.Where(x => x.Sales.AkbPlan is > 0).Sum(x => x.Sales.MonthAkb), akbPlan);

    // ---------- Регионы без ТП ----------

    /// <summary>
    /// Регионы с продажами, у которых нет ТП в команде (все ТП — вакансии, как Кибрай): в команды автоотчётов они не входят, а у РОП и РМ без них
    /// теряются продажи региона и итог области. РОП — все регионы «Продаж», РМ-пользователь — регионы профиля, РМ направления — регионы направления;
    /// без «Завода», «К К Мерч» и каналов, только с продажами или планом в месяце. Строка — без ТП (СВР — из настроек, иначе «вакансия»).
    /// </summary>
    private async Task<ResolvedScope> WithSalesOnlyRegionsAsync(ResolvedScope resolved, string role, ReportScope scope, SalesAnalytics current, CancellationToken ct)
    {
        if (role is not ("rop" or TelegramReportRoles.Rm) || resolved.Agent is not null)
        {
            return resolved;
        }

        IEnumerable<Guid> ids = role == "rop"
            ? current.RegionPlanFacts().Select(x => x.RegionId)
            : scope.UserId is { } user
                ? (await ReportScopes.RmUsersAsync(db, ct)).FirstOrDefault(u => u.Id == user)?.RegionIds ?? []
                : scope.DirectionId is { } direction
                    ? await db.SalesRegions.AsNoTracking().Where(r => r.DirectionId == direction).Select(r => r.Id).ToListAsync(ct)
                    : [];
        var have = resolved.Regions.Select(r => r.Id).ToHashSet();
        var channels = salesOptions.ChannelRegions.Select(c => c.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extra = new List<ScopeRegion>();
        foreach (var id in ids.Distinct().Where(id => !have.Contains(id) && current.HasRegion(id)))
        {
            var view = current.CachedRegion(id, null, null, "kg", null);
            if (salesOptions.IsExcludedBranch(view.Name) || salesOptions.IsIgnoredBranch(view.Name) || channels.Contains(view.Name.Trim())
                || (view.Kpi.FactKg <= 0 && view.Kpi.PlanKg is not > 0))
            {
                continue;
            }

            extra.Add(new ScopeRegion(id, view.Name, view.Supervisor, null, []));
        }

        if (extra.Count == 0)
        {
            return resolved;
        }

        var culture = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("ru-RU"), true);
        return resolved with { Regions = resolved.Regions.Concat(extra).OrderBy(r => r.Name, culture).ToList() };
    }

    // ---------- ДМП ----------

    /// <summary>
    /// ДМП области на день отчёта (DmpService.AsOfAsync): регионы — получено, установлено, осталось; магазины со стеллажом (у ТП — только поставленные
    /// им) со статусом; кандидаты — магазины без стеллажа с наибольшим закупом категории стеллажа за месяц, столько, сколько стеллажей на складе региона
    /// (не больше 10). Нет стеллажей в Linko — Available = false.
    /// </summary>
    private async Task<WeeklyDmpMetrics> DmpAsync(ResolvedScope resolved, IReadOnlyList<ReportPerson> agents, DateOnly day, SalesAnalytics current,
        IReadOnlyDictionary<Guid, RegionView> views, CancellationToken ct)
    {
        var view = await dmpService.AsOfAsync(day, ct);
        if (view is null || resolved.Regions.Count == 0)
        {
            return new WeeklyDmpMetrics(false);
        }

        var regionOf = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in resolved.Regions)
        {
            regionOf.TryAdd(r.Name.Trim(), r.Id);
            if (views.TryGetValue(r.Id, out var v))
            {
                regionOf.TryAdd(v.Name.Trim(), r.Id);
            }
        }

        var names = agents.ToDictionary(a => a.Id, a => a.Name);
        var only = resolved.Agent?.Id;
        var shops = view.ShopRows
            .Where(s => s.Qty > 0 && regionOf.ContainsKey(s.Region.Trim()) && (only is null || s.AgentId == only))
            .Select(s =>
            {
                var focus = s.Months.FirstOrDefault(m => m.Year == day.Year && m.Month == day.Month)?.FocusKg ?? 0;
                var status = WeeklyReportMath.DmpStatus(s.After.Orders, s.IdleDays);
                var agent = s.AgentId is { } a && names.TryGetValue(a, out var n) ? n : s.Agent is { } raw ? WeeklyNames.Clean(raw) : null;
                return new WeeklyDmpShop(s.MarketId, s.Market, regionOf[s.Region.Trim()], s.AgentId, agent, s.Date, Math.Round(focus, 1), s.After.Orders, s.IdleDays, status);
            })
            .OrderBy(s => s.Status switch { WeeklyDmpStatuses.NoOrder => 0, WeeklyDmpStatuses.Reorder => 1, _ => 2 })
            .ThenByDescending(s => s.IdleDays ?? int.MaxValue)
            .ToList();

        var rows = resolved.Regions.Select(r =>
        {
            var row = view.Regions.FirstOrDefault(x => regionOf.TryGetValue(x.Region.Trim(), out var id) && id == r.Id);
            var mine = shops.Where(s => s.RegionId == r.Id).ToList();
            return new WeeklyDmpRegion(r.Id, r.Name, row?.Received ?? 0, row?.Installed ?? 0, row?.Left ?? 0, mine.Count(s => s.OrdersAfter == 0),
                mine.Count(s => NeedsReorder(s.IdleDays)), mine.Sum(s => s.FocusKgMonth));
        }).ToList();

        // Кандидаты на стеллаж — по региону целиком (у ТП — его магазины из этого списка), чтобы СВ и ТП видели одних и тех же.
        var candidates = new List<WeeklyDmpCandidate>();
        var shelved = view.ShopRows.Select(s => s.MarketId).ToHashSet();
        var monthStart = new DateOnly(day.Year, day.Month, 1);
        foreach (var r in resolved.Regions)
        {
            var left = (int)Math.Floor(rows.First(x => x.RegionId == r.Id).Left);
            if (left <= 0 || view.FocusCategory is not { } focusCategory)
            {
                continue;
            }

            var lines = await LinesAsync(monthStart, day, [r.Id], null, ct);
            candidates.AddRange(lines
                .Where(l => l.MarketId is { } m && !shelved.Contains(m) && !SalesOptions.IsChannelBranch(l.BranchId))
                .GroupBy(l => l.MarketId!.Value)
                .Select(g => (Market: g.Key, Focus: g.Where(l => l.ProductId is { } p && current.ReportCategoryOf(p) == focusCategory).Sum(l => l.Kg), Kg: g.Sum(l => l.Kg),
                    Agent: g.Where(l => l.AgentId != null).GroupBy(l => l.AgentId!.Value).OrderByDescending(x => x.Sum(l => l.Kg)).Select(x => (long?)x.Key).FirstOrDefault()))
                .Where(x => x.Focus > 0)
                .OrderByDescending(x => x.Focus)
                .Take(Math.Min(left, 10))
                .Select(x => new WeeklyDmpCandidate(x.Market, $"#{x.Market}", r.Id, x.Agent, x.Agent is { } a && names.TryGetValue(a, out var n) ? n : null,
                    Math.Round(x.Focus, 1), Math.Round(x.Kg, 1))));
        }

        if (only is { } tp)
        {
            candidates = candidates.Where(c => c.AgentId == tp).ToList();
        }

        var ids = candidates.Select(c => c.MarketId).ToList();
        if (ids.Count > 0)
        {
            var marketNames = await db.LinkoMarkets.AsNoTracking().Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Name, ct);
            candidates = candidates.Select(c => c with { Market = marketNames.GetValueOrDefault(c.MarketId) ?? c.Market }).ToList();
        }

        return new WeeklyDmpMetrics(true, view.AsOf, view.Products.FirstOrDefault(), view.FocusCategory, rows.Sum(x => x.Received), rows.Sum(x => x.Installed),
            rows.Sum(x => x.Left), shops.Count(s => s.OrdersAfter == 0), shops.Count(s => NeedsReorder(s.IdleDays)), shops.Sum(s => s.FocusKgMonth), rows, shops, candidates);
    }

    private static bool NeedsReorder(int? idleDays) => WeeklyReportMath.DmpNeedsReorder(idleDays);

    /// <summary>Цели ДМП: каждому ТП — его кандидаты на стеллаж и дозаказ в его магазинах со стеллажом; команде — все стеллажи на складах и все дозаказы.</summary>
    private static WeeklyGoals WithDmp(WeeklyGoals goals, WeeklyDmpMetrics dmp)
    {
        if (!dmp.Available)
        {
            return goals;
        }

        var agents = goals.Agents.Select(a =>
        {
            var install = (dmp.Candidates ?? []).Where(c => c.AgentId == a.AgentId).ToList();
            var reorder = (dmp.Shops ?? []).Where(s => s.AgentId == a.AgentId && NeedsReorder(s.IdleDays)).ToList();
            return a with { DmpInstall = install.Count, DmpReorder = reorder.Count, DmpInstallList = install, DmpReorderList = reorder };
        }).ToList();
        return goals with { Agents = agents, DmpAvailable = true, DmpInstall = (int)Math.Floor(dmp.Left), DmpReorder = dmp.NeedReorder };
    }

    // ---------- Сводки регионов (РОП, РМ) ----------

    private async Task<IReadOnlyList<WeeklyRegionSummary>> SummariesAsync(ResolvedScope resolved, IReadOnlyList<WeeklyRegionMetrics> regionRows,
        IReadOnlyDictionary<Guid, RegionView> views, IReadOnlyDictionary<Guid, RegionLines> lines, IReadOnlyDictionary<Guid, KpiPerson?> supervisors,
        IReadOnlyList<WeeklyEmployeeMetrics> employees, WeeklyKpiMetrics kpi, PromoResult promoResult, WeeklyGoals goals, WeeklyDmpMetrics dmp,
        IReadOnlyDictionary<Guid, string> groups, WeeklyCalendar calendar, DateOnly day, SalesAnalytics current, CancellationToken ct)
    {
        var result = new List<WeeklyRegionSummary>();
        var redLine = (calendar.MonthTempo ?? 1) * 0.8m;
        foreach (var row in regionRows)
        {
            var region = resolved.Regions.First(r => r.Id == row.RegionId);
            var team = region.Agents.Select(a => a.Id).ToHashSet();
            var people = employees.Where(e => team.Contains(e.AgentId)).ToList();
            var own = lines[row.RegionId];
            var view = views[row.RegionId];

            var fact = own.Month.Where(l => l.ProductId is not null).Select(l => (l.Kg, Category: current.ReportCategoryOf(l.ProductId!.Value)))
                .Where(x => x.Category is not null).GroupBy(x => x.Category!).ToDictionary(g => g.Key, g => g.Sum(x => x.Kg));
            var categories = view.CategoryPlans.Where(c => c.CategoryId is not null)
                .GroupBy(c => c.Name).Select(g =>
                {
                    var plan = g.Any(c => c.PlanKg is not null) ? g.Sum(c => c.PlanKg ?? 0) : (decimal?)null;
                    var f = fact.GetValueOrDefault(g.Key);
                    return new WeeklyRegionCategory(g.Key, plan, f, WeeklyReportMath.Ratio(f, plan));
                }).ToList();

            var agentsOfRegion = region.Agents.Select(a => a with { Name = WeeklyNames.Clean(a.Name) }).ToList();
            var clients = await ClientsAsync(own.Month, own.PrevMonth, agentsOfRegion, day, ct);
            var clientBase = clients.Base + clients.New;

            var goalsOf = goals.Agents.Where(a => team.Contains(a.AgentId)).ToList();
            var sales = goalsOf.Where(a => a.SalesKg is not null).Select(a => a.SalesKg!.Value).ToList();
            var categoryGoals = categories.Where(c => c.PlanKg is > 0 && calendar.MonthWorkDays > 0)
                .ToDictionary(c => c.Name, c => Math.Round(c.PlanKg!.Value / calendar.MonthWorkDays * goals.WeekWorkDays, 0, MidpointRounding.AwayFromZero));
            var dmpRow = dmp.Regions?.FirstOrDefault(d => d.RegionId == row.RegionId);

            var sv = supervisors.GetValueOrDefault(row.RegionId);
            var premiums = people.Where(e => e.PremiumNow is not null).Select(e => e.PremiumNow!.Value).ToList();
            result.Add(new WeeklyRegionSummary(row.RegionId, row.Name, groups.GetValueOrDefault(row.RegionId), row.SupervisorName, TotalPct(sv),
                kpi.Money ? sv?.PremiumNow : null, region.Agents.Count, people.Count(e => e.Execution is { } x && x < redLine),
                kpi.Money && premiums.Count > 0 ? premiums.Sum() : null, categories,
                promoResult.Regions.GetValueOrDefault(row.RegionId) ?? new WeeklyRegionPromo(0, 0, 0, 0, 0, null, null, null, null, null),
                new WeeklyRegionClients(clients.Base, clients.Sleeping15To30, clients.Sleeping30Plus,
                    clientBase > 0 ? (decimal)(clients.Sleeping15To30 + clients.Sleeping30Plus) / clientBase : null, clients.New),
                new WeeklyRegionGoals(sales.Count == 0 ? null : sales.Sum(), categoryGoals, goalsOf.Sum(a => a.Akb), goalsOf.Sum(a => a.Promo),
                    goalsOf.Sum(a => a.Return15To30 + a.Return30Plus), dmpRow is null ? 0 : (int)Math.Floor(dmpRow.Left), dmpRow?.NeedReorder ?? 0)));
        }

        return result;
    }

    // ---------- Группы по РМ (РОП) ----------

    /// <summary>
    /// РМ региона: направление «Настроек продаж» (подпись — направление и РМ), без направлений — пользователь с ролью РМ и регионами в профиле.
    /// Регион без РМ — без группы. Нет ни одного — пусто (отчёт без групп).
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, string>> GroupMapAsync(SalesAnalytics current, CancellationToken ct)
    {
        var byDirection = current.CachedReportTeams().Where(t => t.DirectionId is not null && t.DirectionName is { Length: > 0 })
            .ToDictionary(t => t.Id, t => t.Manager is { Length: > 0 } m ? $"{t.DirectionName} · {WeeklyNames.Clean(m)}" : t.DirectionName!);
        if (byDirection.Count > 0)
        {
            return byDirection;
        }

        var map = new Dictionary<Guid, string>();
        foreach (var user in await ReportScopes.RmUsersAsync(db, ct))
        {
            foreach (var id in user.RegionIds)
            {
                map.TryAdd(id, WeeklyNames.Clean(user.Name));
            }
        }

        return map;
    }

    /// <summary>Итоги группы — те же правила, что у области: неделя и месяц по строкам регионов группы, план — «Мои регионы» «Продаж».</summary>
    private IReadOnlyList<WeeklyRegionGroup> Groups(IReadOnlyList<WeeklyRegionMetrics> regionRows, IReadOnlyDictionary<Guid, string> map,
        IReadOnlyDictionary<Guid, RegionLines> lines, IReadOnlyList<WeeklyRegionSummary> summaries, SalesAnalytics current, IReadOnlyDictionary<long, AgentMonthPlan> plans,
        IReadOnlyList<ScopeRegion> regions, IReadOnlySet<Guid> planned, DateOnly weekFrom, DateOnly weekEnd, WeeklyCalendar calendar,
        IReadOnlyDictionary<DateOnly, string> holidays, int month)
    {
        if (map.Count == 0)
        {
            return [];
        }

        return regionRows.GroupBy(r => map.GetValueOrDefault(r.RegionId) ?? "")
            .OrderBy(g => g.Key.Length == 0 ? 1 : 0).ThenBy(g => g.Key, StringComparer.CurrentCulture)
            .Select(g =>
            {
                var ids = g.Select(r => r.RegionId).ToList();
                var own = ids.Select(id => lines[id]).ToList();
                var group = current.CachedMyRegions(ids, null, null);
                var monthLines = own.SelectMany(l => l.Month).ToList();
                var unit = new MonthUnitData(group.Kpi.FactKg, group.Kpi.Revenue, group.Kpi.PlanKg, group.Kpi.PlanSource, group.Kpi.Akb, []).Through(monthLines, month)
                    with { PlanFactKg = ids.Where(planned.Contains).Sum(id => lines[id].Month.Sum(l => l.Kg)) };
                var team = regions.Where(r => ids.Contains(r.Id)).SelectMany(r => r.Agents).Select(a => a.Id).ToHashSet();
                var sales = Sales(own.SelectMany(l => l.Week).ToList(), own.SelectMany(l => l.PrevWeek).ToList(),
                    own.All(l => l.PrevSame is not null) ? own.SelectMany(l => l.PrevSame!).ToList() : null, unit,
                    plans.Values.Where(p => team.Contains(p.LinkoUserId)).Select(p => p.PlanAkb), weekFrom, weekEnd, calendar, holidays);
                sales = sales with { AkbExecution = AkbForPlan(regionRows.Where(x => ids.Contains(x.RegionId)), sales.AkbPlan) };
                var mine = summaries.Where(s => ids.Contains(s.RegionId)).ToList();
                var premiums = mine.Where(s => s.TpPremiums is not null).Select(s => s.TpPremiums!.Value).ToList();
                return new WeeklyRegionGroup(g.Key.Length == 0 ? "Без РМ" : g.Key, ids, sales, mine.Sum(s => s.Agents), mine.Sum(s => s.RedZone),
                    premiums.Count == 0 ? null : premiums.Sum());
            })
            .ToList();
    }

    // ---------- Первичка (РОП) ----------

    /// <summary>
    /// Первичка месяца по день отчёта — те же строки, что раздел «Первичка» (отгрузки дилерам и прямым клиентам, возвраты — минусом, без экспорта),
    /// план вида «Первичка» из раздела; к прошлому месяцу — за то же число рабочих дней. Отгрузок и плана нет — null.
    /// </summary>
    private async Task<WeeklyPrimary?> PrimaryAsync(DateOnly day, int workDaysDone, IReadOnlyDictionary<DateOnly, string> holidays, CancellationToken ct)
    {
        var (rows, _, _) = await primaryService.LedgerAsync(ct);
        var monthStart = new DateOnly(day.Year, day.Month, 1);
        var fact = rows.Where(r => r.Date >= monthStart && r.Date <= day).Sum(r => r.Amounts.Kg);
        var plan = (await primaryService.GetAsync(day.Year, day.Month, ct)).PlanMonthKg;
        if (fact == 0 && plan is null)
        {
            return null;
        }

        var prevStart = monthStart.AddMonths(-1);
        decimal? prev = SameWorkDay(prevStart, workDaysDone, holidays) is { } same
            ? rows.Where(r => r.Date >= prevStart && r.Date <= same).Sum(r => r.Amounts.Kg)
            : null;
        return new WeeklyPrimary(fact, plan is > 0 ? plan : null, WeeklyReportMath.Ratio(fact, plan), prev is > 0 ? WeeklyReportMath.Change(fact, prev) : null);
    }
}
