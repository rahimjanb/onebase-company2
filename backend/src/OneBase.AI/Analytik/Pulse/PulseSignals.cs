using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.AI.Tools.Data;
using OneBase.Application.Abstractions;
using OneBase.Application.Analytik.Business;
using OneBase.Application.Analytik.Forecasting;
using OneBase.Application.Analytik.Query;
using OneBase.Application.Analytik.Risk;
using OneBase.Application.Analytik.Supply;
using OneBase.Application.Field;
using OneBase.Application.Hr;
using OneBase.Application.Sales;
using OneBase.Application.Sales.Metrics;
using OneBase.Application.Security;
using OneBase.Domain.Production;

namespace OneBase.AI.Analytik.Pulse;

/// <summary>Что собрано за утро: кандидаты в события, память для следующего дня и заметки о данных (чего не хватило).</summary>
public sealed record PulseSignalSet(IReadOnlyList<PulseCandidate> Candidates, IReadOnlyDictionary<string, decimal> Memory, IReadOnlyList<string> Notes);

/// <summary>
/// Сбор кандидатов в события «Пульса» по всем отделам — кодом, по тем же данным и правилам, что страницы OneBase. Каждый раз — свежие
/// окна: последний день продаж против того же дня недели за 8 недель, скользящие 7 дней против прошлых 7, сегодняшнее состояние против
/// вчерашнего пульса (память). Отдел без данных пропускается с заметкой; сбой одного отдела не ломает остальные. Только читает.
/// <list type="bullet">
/// <item>Продажи: выручка дня, регионы и категории за 7 дней (спад и рост), план месяца, АКБ, возвраты, лучший ТП дня.</item>
/// <item>Финансы: оплаты точек за 7 дней (по видам оплаты).</item>
/// <item>Производство: выпуск годного по утверждённым сменам, брак, просроченные задания.</item>
/// <item>Склад и снабжение: сырьё, которое закончится раньше поставки, стоимость склада.</item>
/// <item>HR: явка и опоздания (Verifix), новые отклики подбора.</item>
/// <item>Задачи: просроченные по отделам, закрытые за день.</item>
/// <item>Риски «Аналитика» — то, чего нет в правилах выше (просроченные поставки, сроки годности, рост цен, перерасход).</item>
/// </list>
/// </summary>
public sealed class PulseSignals(
    IAppDbContext db,
    SalesAnalytik sales,
    SalesDataLoader loader,
    OperationsAnalytik operations,
    HrService hr,
    SupplyPlanner supply,
    RiskEngine risks,
    TimeProvider clock,
    ILogger<PulseSignals> logger)
{
    private static readonly AnalytikPrincipal System = AnalytikPrincipal.SystemPrincipal;

    private static readonly string ProductionPermission = string.Join("|", OperationsAnalytik.ProductionPermissions);
    private static readonly string SupplyPermission = string.Join("|", SupplyPlanner.ViewPermissions);
    private const string RecruitmentPermission = Permissions.HrRecruitmentRead + "|" + Permissions.HrRecruitmentManage;

    /// <summary>Правила рисков, которые «Пульс» считает сам (своими событиями) — из рисков они не дублируются.</summary>
    private static readonly HashSet<string> OwnRules = new(StringComparer.Ordinal)
    {
        "sales.daily_anomaly", "finance.payments_anomaly", "supply.stockout", "production.defects", "production.overdue_orders", "hr.lateness_growth",
        "hr.absence_growth",
    };

    public async Task<PulseSignalSet> CollectAsync(DateOnly today, IReadOnlyDictionary<string, decimal> memory, CancellationToken ct)
    {
        var dataDay = today.AddDays(-1);
        var now = clock.GetUtcNow();
        var found = new List<PulseCandidate>();
        var nextMemory = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var notes = new List<string>();

        async Task Run(string name, Func<Task> body)
        {
            try
            {
                await body();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Пульс: {Part} не собран", name);
                notes.Add($"{name}: не удалось посчитать — события этого раздела пропущены.");
            }
        }

        await Run("Продажи", () => SalesAsync(dataDay, now, found, notes, ct));
        await Run("Финансы", () => FinanceAsync(dataDay, now, found, notes, ct));
        await Run("Производство", () => ProductionAsync(today, dataDay, now, memory, nextMemory, found, notes, ct));
        await Run("Склад и снабжение", () => SupplyAsync(today, now, memory, nextMemory, found, notes, ct));
        await Run("HR", () => HrAsync(dataDay, now, found, notes, ct));
        await Run("Подбор", () => RecruitmentAsync(dataDay, now, found, ct));
        await Run("Задачи", () => TasksAsync(today, dataDay, now, memory, nextMemory, found, ct));
        await Run("Риски", () => RisksAsync(now, found, ct));
        return new PulseSignalSet(found, nextMemory, notes);
    }

    // ---- общее ----

    private static PulseCandidate Candidate(PulseDepartment d, string key, string level, string? scope, string title, PulseMetric metric, string description,
        IReadOnlyList<string> reasons, PulseAction? action, PulseViz? viz, DateTimeOffset at, string? permission, bool salesScoped, decimal? value, double strength,
        IReadOnlyList<PulseViz>? alternatives = null)
    {
        var e = new PulseEvent(PulseComposer.IdOf(key), key, level, d.Code, d.Name, scope, d.Icon, PulseFormat.Cut(title, 60), metric, description, reasons,
            action, viz, at, permission, salesScoped, value, TaskDepartment: d.TaskDepartment);
        var options = new List<PulseViz>();
        if (viz is not null)
        {
            options.Add(viz);
        }

        options.AddRange((alternatives ?? []).Where(v => v.Type != viz?.Type));
        return new PulseCandidate(e, strength, options, [title, description, .. reasons]);
    }

    private static decimal Median(IEnumerable<decimal> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0)
        {
            return 0;
        }

        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>
    /// По какой день данные Linko полные: день полный, только если синхронизация прошла уже после его конца (последний успех — на следующий
    /// день или позже). Синхронизации не было — ограничения нет (null).
    /// </summary>
    private async Task<DateOnly?> CompleteThroughAsync(string entity, CancellationToken ct) =>
        await db.LinkoSyncStates.AsNoTracking().Where(s => s.Entity == entity).Select(s => s.LastSuccessAt).FirstOrDefaultAsync(ct) is { } at
            ? FieldClock.LocalDate(at).AddDays(-1)
            : null;

    private static double Strength(decimal? change, double extra = 0) => Math.Min(1.5, (double)Math.Abs(change ?? 0) / 40.0 + extra);

    private static string GenitiveMonth(int month) => PulseFormat.Ru.DateTimeFormat.MonthGenitiveNames[month - 1];

    private static PulseViz Compare(string type, decimal prev, string prevText, string prevLabel, decimal curr, string currText, string currLabel, string? delta,
        string? note = null) =>
        new(type, Prev: new PulseVizValue(prev, prevText, prevLabel), Curr: new PulseVizValue(curr, currText, currLabel), Delta: delta, Note: note);

    /// <summary>Месяцы продаж для расчёта периодов (кэш на один сбор пульса).</summary>
    private sealed class SalesMonths(SalesDataLoader loader, HashSet<(int Year, int Month)> available)
    {
        private readonly Dictionary<(int, int), SalesAnalytics?> _months = [];

        public async Task<SalesAnalytics?> AnalyticsAsync(int year, int month, CancellationToken ct)
        {
            if (!available.Contains((year, month)))
            {
                return null;
            }

            if (!_months.TryGetValue((year, month), out var analytics))
            {
                analytics = await loader.LoadAsync(year, month, ct);
                _months[(year, month)] = analytics;
            }

            return analytics;
        }

        private async Task<ISalesMonth?> MonthAsync(int year, int month, CancellationToken ct) =>
            await AnalyticsAsync(year, month, ct) is { } a ? new AnalyticsMonth(a) : null;

        public Task<PeriodSales> AggregateAsync(DateOnly from, DateOnly to, SalesScope scope, bool regions, bool agents, CancellationToken ct) =>
            SalesPeriodEngine.AggregateAsync(new DateRange(from, to), scope, MonthAsync, regions, agents, ct);
    }

    // ---- продажи ----

    private async Task SalesAsync(DateOnly dataDay, DateTimeOffset now, List<PulseCandidate> found, List<string> notes, CancellationToken ct)
    {
        var available = (await loader.MonthsAsync(ct)).Select(m => (m.Year, m.Month)).ToHashSet();
        if (available.Count == 0)
        {
            notes.Add("Продажи: данных Linko в OneBase нет.");
            return;
        }

        // Последний полный день: синхронизация Linko отстала — неполный день выглядел бы обвалом продаж.
        var through = dataDay;
        if (await CompleteThroughAsync("orders", ct) is { } complete && complete < dataDay)
        {
            through = complete;
            notes.Add($"Продажи: данные Linko обновлялись {PulseFormat.Day(complete.AddDays(1))} — события продаж посчитаны по {PulseFormat.Day(complete)}, " +
                      "последний полный день.");
        }

        var series = await sales.DailyAsync("revenue", through.AddDays(-63), through, System, ct);
        var last = series.LastOrDefault(p => p.Value > 0);
        if (last is null || last.Date < dataDay.AddDays(-4))
        {
            notes.Add(last is null
                ? "Продажи: за последние недели продаж в OneBase нет."
                : $"Продажи: последние данные — за {PulseFormat.Day(last.Date)}, события продаж не собраны.");
            return;
        }

        var day = last.Date;
        var months = new SalesMonths(loader, available);
        await SalesDayAsync(series, day, now, months, found, ct);

        var cur = await months.AggregateAsync(day.AddDays(-6), day, new SalesScope(), true, true, ct);
        var prev = await months.AggregateAsync(day.AddDays(-13), day.AddDays(-7), new SalesScope(), true, true, ct);
        await RegionsAsync(day, now, months, cur, prev, found, ct);
        WeekTotals(day, now, cur, prev, found);
        await CategoriesAsync(day, now, months, found, ct);
        await PlanAsync(now, found, ct);
        await BestAgentAsync(day, now, months, found, ct);
    }

    /// <summary>Выручка последнего дня продаж против того же дня недели за 8 недель; вклад регионов — против их обычного уровня.</summary>
    private static async Task SalesDayAsync(IReadOnlyList<SeriesPoint> series, DateOnly day, DateTimeOffset now, SalesMonths months, List<PulseCandidate> found,
        CancellationToken ct)
    {
        var point = series.First(p => p.Date == day);
        var baseline = series.Where(p => p.Date < day && p.Date.DayOfWeek == day.DayOfWeek && p.Value > 0).OrderByDescending(p => p.Date).Take(8).ToList();
        if (baseline.Count < 3)
        {
            return;
        }

        var expected = Median(baseline.Select(p => p.Value));
        var change = PulseFormat.ChangeOf(point.Value, expected) ?? 0;
        var z = AnomalyMath.Score(point, baseline, 3, "weekday")?.Z ?? 0;
        var record = point.Value > baseline.Max(p => p.Value);
        var level = change <= -35 || z <= -4 ? PulseLevels.Critical
            : change <= -15 ? PulseLevels.Warning
            : record || change >= 15 ? PulseLevels.Good
            : PulseLevels.Info;
        var dayText = PulseFormat.Day(day);
        var title = level switch
        {
            PulseLevels.Critical or PulseLevels.Warning => $"Выручка {dayText} ниже обычной на {PulseFormat.Percent(-change)}",
            PulseLevels.Good when record => $"Выручка {dayText} — максимум за {baseline.Count} недель",
            PulseLevels.Good => $"Выручка {dayText} выше обычной на {PulseFormat.Percent(change)}",
            _ => $"Выручка {dayText}: {PulseFormat.Money(point.Value)}",
        };

        // Вклад регионов: выручка дня против медианы того же дня недели за 4 прошлые недели.
        var today = await months.AggregateAsync(day, day, new SalesScope(), true, false, ct);
        var history = new List<IReadOnlyList<PeriodRow>>();
        for (var k = 1; k <= 4; k++)
        {
            history.Add((await months.AggregateAsync(day.AddDays(-7 * k), day.AddDays(-7 * k), new SalesScope(), true, false, ct)).Regions);
        }

        var drivers = today.Regions.Select(r =>
            {
                var usual = Median(history.Select(h => h.FirstOrDefault(x => x.Id == r.Id)?.Figures.Revenue ?? 0));
                return (r.Name, Value: r.Figures.Revenue, Usual: usual, Delta: r.Figures.Revenue - usual);
            })
            .Where(d => d.Usual > 0)
            .OrderBy(d => change < 0 ? d.Delta : -d.Delta)
            .Take(3)
            .Where(d => change < 0 ? d.Delta < 0 : d.Delta > 0)
            .Select(d => $"{d.Name}: {PulseFormat.Money(d.Value)} вместо обычных {PulseFormat.Money(d.Usual)} ({PulseFormat.Change(PulseFormat.ChangeOf(d.Value, d.Usual) ?? 0)})")
            .ToList();

        var points = baseline.OrderBy(p => p.Date).TakeLast(7).Append(point)
            .Select(p => new PulseVizPoint(PulseFormat.Short(p.Date), Math.Round(p.Value, 0), PulseFormat.Money(p.Value, false))).ToList();
        var usualLabel = $"обычная {PulseFormat.Weekday(day).ToLowerInvariant()}";
        found.Add(Candidate(PulseDepartments.Sales, $"sales.day:{day:yyyy-MM-dd}", level, null, title,
            new PulseMetric(PulseFormat.Money(point.Value), PulseFormat.Change(change), level),
            $"{PulseFormat.Capital(PulseFormat.WeekdayDay(day))}: {PulseFormat.Money(point.Value)} при обычных {PulseFormat.Money(expected)} для " +
            $"{PulseFormat.WeekdayGenitive(day)} (медиана {baseline.Count} недель).",
            drivers, new PulseAction("Открыть продажи", $"/sales/republic?year={day.Year}&month={day.Month}"),
            new PulseViz("trend_bars", Points: points, Unit: "сум"), now, Permissions.SalesRead, true, change, Strength(change, Math.Abs(z) / 10),
            [
                Compare("compare_columns", expected, PulseFormat.Money(expected, false), usualLabel, point.Value, PulseFormat.Money(point.Value, false), dayText,
                    PulseFormat.Change(change)),
                Compare("compare_bars", expected, PulseFormat.Money(expected), usualLabel, point.Value, PulseFormat.Money(point.Value), dayText, null),
            ]));
    }

    /// <summary>Регионы за 7 дней против прошлых 7 (от 20 заказов неделей раньше): два самых сильных спада и рост; у спада — ТП без заказов 5+ дней.</summary>
    private static async Task RegionsAsync(DateOnly day, DateTimeOffset now, SalesMonths months, PeriodSales cur, PeriodSales prev, List<PulseCandidate> found,
        CancellationToken ct)
    {
        var totalPrev = prev.Total.Kg;
        if (totalPrev <= 0)
        {
            return;
        }

        var recent = await months.AggregateAsync(day.AddDays(-4), day, new SalesScope(), false, true, ct);
        var recentOrders = recent.Agents.ToDictionary(a => a.Id, a => a.Figures.Orders);
        var prevRows = prev.Regions.ToDictionary(r => r.Id);
        var rows = cur.Regions
            .Select(r => (Row: r, Prev: prevRows.GetValueOrDefault(r.Id)))
            // Сравнимы регионы с заметным объёмом и хотя бы 20 заказами за прошлую неделю: у канала с 4 крупными заказами недельный «спад» — шум.
            .Where(x => x.Prev is { } p && p.Figures.Kg >= Math.Max(1000m, totalPrev * 0.01m) && p.Figures.Orders >= 20)
            .Select(x => (x.Row, Prev: x.Prev!, Change: PulseFormat.ChangeOf(x.Row.Figures.Kg, x.Prev!.Figures.Kg) ?? 0))
            .ToList();
        var picks = rows.Where(x => x.Change <= -15).OrderBy(x => x.Change).Take(2)
            .Concat(rows.Where(x => x.Change >= 15).OrderByDescending(x => x.Change).Take(1));
        foreach (var (row, before, change) in picks)
        {
            var down = change < 0;
            var level = !down ? PulseLevels.Good : change <= -30 ? PulseLevels.Critical : PulseLevels.Warning;
            var agents = cur.Agents.Concat(prev.Agents).Where(a => a.Region == row.Name && a.Figures.Orders > 0).Select(a => a.Id).Distinct().ToList();
            var silent = agents.Count(a => recentOrders.GetValueOrDefault(a) == 0);
            var reasons = new List<string>();
            if (down && silent > 0)
            {
                reasons.Add($"{silent} из {agents.Count} ТП не делали заказов 5+ дней");
            }

            if (row.Akb != before.Akb)
            {
                reasons.Add($"АКБ: {PulseFormat.Int(before.Akb)} → {PulseFormat.Int(row.Akb)} {PulseFormat.Plural(row.Akb, "точка", "точки", "точек")}");
            }

            if (row.Figures.Orders != before.Figures.Orders)
            {
                reasons.Add($"Заказов: {PulseFormat.Int(before.Figures.Orders)} → {PulseFormat.Int(row.Figures.Orders)}");
            }

            if (!down)
            {
                var best = cur.Agents.Where(a => a.Region == row.Name)
                    .Select(a => (a.Name, Delta: a.Figures.Kg - (prev.Agents.FirstOrDefault(p => p.Id == a.Id)?.Figures.Kg ?? 0)))
                    .OrderByDescending(a => a.Delta).FirstOrDefault();
                if (best.Name is not null && best.Delta > 0)
                {
                    reasons.Insert(0, $"Больше всех прибавил {best.Name}: +{PulseFormat.Kg(best.Delta)}");
                }
            }

            // Ряд региона: 8 скользящих недель по дням.
            var regionId = Guid.Parse(row.Id);
            var span = await months.AggregateAsync(day.AddDays(-55), day, new SalesScope(Region: regionId), false, false, ct);
            var weeks = Weeks(span.Days.ToDictionary(d => d.Date, d => d.Kg), day);
            var columns = new PulseViz("compare_columns", Prev: new PulseVizValue(before.Figures.Kg, PulseFormat.Kg(before.Figures.Kg), "прошлые 7 дней"),
                Curr: new PulseVizValue(row.Figures.Kg, PulseFormat.Kg(row.Figures.Kg), "последние 7 дней"), Delta: PulseFormat.Change(change),
                Dots: down && silent > 0 ? [new PulseVizDots("ТП без заказов 5+ дней", agents.Count, silent, "store", level)] : null);
            var trend = new PulseViz("trend_bars", Points: weeks, Unit: "кг");
            var region = PulseFormat.Cut(row.Name, 24);
            found.Add(Candidate(PulseDepartments.Sales, $"sales.region.{(down ? "down" : "up")}:{row.Id}", level, row.Name,
                down ? $"{region}: продажи упали на {PulseFormat.Percent(-change)}" : $"{region}: продажи выросли на {PulseFormat.Percent(change)}",
                new PulseMetric(PulseFormat.Kg(row.Figures.Kg), PulseFormat.Change(change), level),
                $"За 7 дней по {PulseFormat.Day(day)}: {PulseFormat.Kg(row.Figures.Kg)} против {PulseFormat.Kg(before.Figures.Kg)} неделей раньше, " +
                $"выручка {PulseFormat.Money(row.Figures.Revenue)}.",
                reasons, new PulseAction(down ? "Связаться с ТП региона" : "Открыть регион", $"/sales/regions/{row.Id}"),
                down ? columns : trend, now, Permissions.SalesRead, true, change, Strength(change, (double)(before.Figures.Kg / totalPrev) * 2),
                [down ? trend : columns,
                    Compare("compare_bars", before.Figures.Kg, PulseFormat.Kg(before.Figures.Kg), "прошлые 7 дней", row.Figures.Kg, PulseFormat.Kg(row.Figures.Kg),
                        "последние 7 дней", null)]));
        }
    }

    /// <summary>8 скользящих недель (по 7 дней, последняя кончается днём day): «−7 нед» … «эта».</summary>
    private static List<PulseVizPoint> Weeks(IReadOnlyDictionary<DateOnly, decimal> byDay, DateOnly day) =>
        Enumerable.Range(0, 8).Reverse().Select(k =>
        {
            var end = day.AddDays(-7 * k);
            var sum = Enumerable.Range(0, 7).Sum(i => byDay.GetValueOrDefault(end.AddDays(-i)));
            return new PulseVizPoint(k == 0 ? "эта" : $"−{k} нед", Math.Round(sum, 0), PulseFormat.Kg(sum));
        }).ToList();

    /// <summary>АКБ и возвраты за 7 дней против прошлых 7.</summary>
    private static void WeekTotals(DateOnly day, DateTimeOffset now, PeriodSales cur, PeriodSales prev, List<PulseCandidate> found)
    {
        if (prev.Akb > 0 && PulseFormat.ChangeOf(cur.Akb, prev.Akb) is { } akbChange && Math.Abs(akbChange) >= 10)
        {
            var level = akbChange < 0 ? PulseLevels.Warning : PulseLevels.Good;
            found.Add(Candidate(PulseDepartments.Sales, "sales.akb", level, null,
                akbChange < 0 ? $"АКБ упала на {PulseFormat.Percent(-akbChange)} за неделю" : $"АКБ выросла на {PulseFormat.Percent(akbChange)} за неделю",
                new PulseMetric($"{PulseFormat.Int(cur.Akb)} {PulseFormat.Plural(cur.Akb, "точка", "точки", "точек")}", PulseFormat.Change(akbChange), level),
                $"Точек с покупкой за 7 дней по {PulseFormat.Day(day)}: {PulseFormat.Int(cur.Akb)} против {PulseFormat.Int(prev.Akb)} неделей раньше.", [],
                new PulseAction("Открыть продажи", "/sales"),
                Compare("compare_bars", prev.Akb, $"{PulseFormat.Int(prev.Akb)} точек", "прошлые 7 дней", cur.Akb, $"{PulseFormat.Int(cur.Akb)} точек",
                    "последние 7 дней", null),
                now, Permissions.SalesRead, true, cur.Akb, Strength(akbChange)));
        }

        var returns = Math.Abs(cur.Total.ReturnsKg);
        var before = Math.Abs(prev.Total.ReturnsKg);
        if (returns >= 100 && returns >= before * 1.5m && returns >= cur.Total.Kg * 0.005m)
        {
            var change = PulseFormat.ChangeOf(returns, before);
            found.Add(Candidate(PulseDepartments.Sales, "sales.returns", PulseLevels.Warning, null,
                change is { } c ? $"Возвраты выросли на {PulseFormat.Percent(c)} за неделю" : "Возвраты за неделю выросли",
                new PulseMetric(PulseFormat.Kg(returns), change is { } c2 ? PulseFormat.Change(c2) : null, PulseLevels.Warning),
                $"Возвраты за 7 дней по {PulseFormat.Day(day)}: {PulseFormat.Kg(returns)} против {PulseFormat.Kg(before)} неделей раньше.", [],
                new PulseAction("Открыть продажи", "/sales"),
                Compare("compare_bars", before, PulseFormat.Kg(before), "прошлые 7 дней", returns, PulseFormat.Kg(returns), "последние 7 дней", null),
                now, Permissions.SalesRead, true, returns, Strength(change)));
        }
    }

    /// <summary>Категории отчёта за 7 дней против прошлых 7 (по дням, как «Итоги дня по категориям»): лучший рост или рекорд 8 недель и худший спад.</summary>
    private static async Task CategoriesAsync(DateOnly day, DateTimeOffset now, SalesMonths months, List<PulseCandidate> found, CancellationToken ct)
    {
        if (await months.AnalyticsAsync(day.Year, day.Month, ct) is not { } current)
        {
            return;
        }

        var scope = new AssortmentScope(null, null, null, false);
        var rows = new List<(long Group, string Name, List<PulseVizPoint> Weeks, decimal Cur, decimal Prev)>();
        foreach (var (group, name) in current.ReportCategoryGroups())
        {
            var byDay = new Dictionary<DateOnly, decimal>();
            for (var d = day.AddDays(-55); d <= day; d = d.AddDays(1))
            {
                if (await months.AnalyticsAsync(d.Year, d.Month, ct) is { } a && a.ReportCategoryGroup(name) is { } g)
                {
                    byDay[d] = a.CategoryDayOf(g, scope, d)?.Kg ?? 0;
                }
            }

            var weeks = Weeks(byDay, day);
            rows.Add((group, name, weeks, weeks[^1].Value, weeks[^2].Value));
        }

        var scored = rows.Where(r => r.Prev >= 500).Select(r => (r.Group, r.Name, r.Weeks, r.Cur, r.Prev, Change: PulseFormat.ChangeOf(r.Cur, r.Prev) ?? 0,
            Record: r.Weeks.Count(w => w.Value > 0) >= 5 && r.Cur > r.Weeks.SkipLast(1).Max(w => w.Value))).ToList();
        var up = scored.Where(r => r.Record || r.Change >= 15).OrderByDescending(r => r.Record).ThenByDescending(r => r.Change).FirstOrDefault();
        var down = scored.Where(r => r.Change <= -20).OrderBy(r => r.Change).FirstOrDefault();
        foreach (var r in new[] { up, down }.Where(r => r.Name is not null))
        {
            var grow = r.Change > 0 || r.Record;
            var level = grow ? PulseLevels.Good : PulseLevels.Warning;
            var title = r.Record ? $"«{r.Name}» — рекорд за 8 недель"
                : grow ? $"«{r.Name}»: рост на {PulseFormat.Percent(r.Change)} за неделю"
                : $"«{r.Name}»: спад на {PulseFormat.Percent(-r.Change)} за неделю";
            found.Add(Candidate(PulseDepartments.Sales, $"sales.category.{(grow ? "up" : "down")}:{r.Group}", level, r.Name, title,
                new PulseMetric(PulseFormat.Kg(r.Cur), PulseFormat.Change(r.Change), level),
                $"«{r.Name}» за 7 дней по {PulseFormat.Day(day)}: {PulseFormat.Kg(r.Cur)} против {PulseFormat.Kg(r.Prev)} неделей раньше" +
                (r.Record ? " — лучшая неделя из восьми." : "."),
                [], new PulseAction("Открыть ассортимент", "/sales/assortment"), new PulseViz("trend_bars", Points: r.Weeks, Unit: "кг"), now,
                Permissions.SalesRead, true, r.Change, Strength(r.Change, r.Record ? 0.4 : 0),
                [Compare("compare_columns", r.Prev, PulseFormat.Kg(r.Prev), "прошлые 7 дней", r.Cur, PulseFormat.Kg(r.Cur), "последние 7 дней",
                    PulseFormat.Change(r.Change))]));
        }
    }

    /// <summary>
    /// План месяца: выполнение и прогноз (как на странице «Продажи»), с 7-го числа. Ключ — со ступенькой прогноза по 5 п.п.: новость, когда прогноз
    /// сдвинулся.
    /// </summary>
    private async Task PlanAsync(DateTimeOffset now, List<PulseCandidate> found, CancellationToken ct)
    {
        var plan = await sales.PlanAsync(System, null, ct);
        // В первую неделю месяца прогноз «факт ÷ прошедшие дни» неустойчив (3 дня продаж — это ещё не темп месяца): события нет.
        if (plan is not { PlanKg: > 0, Execution: { } execution, ForecastExecution: { } forecast } || plan.DataThrough.Day < 7)
        {
            return;
        }

        var level = forecast >= 100 ? PulseLevels.Good : forecast < 95 ? PulseLevels.Warning : PulseLevels.Info;
        var month = GenitiveMonth(plan.Month);
        var elapsed = Math.Round((decimal)plan.DataThrough.Day / DateTime.DaysInMonth(plan.Year, plan.Month) * 100, 0);
        var regions = plan.Regions.Where(r => r.PlanKg is > 0 && r.ForecastExecution is not null).ToList();
        var reasons = (level == PulseLevels.Good ? regions.OrderByDescending(r => r.ForecastExecution) : regions.OrderBy(r => r.ForecastExecution)).Take(2)
            .Select(r => $"{r.Name}: прогноз {PulseFormat.Percent(r.ForecastExecution!.Value)}").ToList();
        var bucket = (int)Math.Floor(forecast / 5) * 5;
        found.Add(Candidate(PulseDepartments.Sales, $"sales.plan:{plan.Year}-{plan.Month:00}:{bucket}", level, null,
            level == PulseLevels.Good ? $"План {month}: идём на {PulseFormat.Percent(forecast)}" : $"План {month}: прогноз {PulseFormat.Percent(forecast)}",
            new PulseMetric(PulseFormat.Percent(execution), $"прогноз {PulseFormat.Percent(forecast)}", level),
            $"Факт {PulseFormat.Kg(plan.PlanFactKg ?? plan.FactKg)} из {PulseFormat.Kg(plan.PlanKg!.Value)} по {PulseFormat.Day(plan.DataThrough)}" +
            (plan.ForecastKg is { } f ? $"; при текущем темпе — {PulseFormat.Kg(f)} к концу месяца." : "."),
            reasons, new PulseAction("Открыть план", "/sales"),
            new PulseViz("ring", Percent: execution, PrevPercent: elapsed, Caption: "выполнено", Badge: $"прогноз {PulseFormat.Percent(forecast)}",
                Legend: ["прошло дней месяца", "выполнено плана"]),
            now, Permissions.SalesRead, true, forecast, Strength(forecast - 100)));
    }

    /// <summary>Лучший ТП последнего дня продаж по кг — топ-4 рейтингом.</summary>
    private static async Task BestAgentAsync(DateOnly day, DateTimeOffset now, SalesMonths months, List<PulseCandidate> found, CancellationToken ct)
    {
        var dayAgents = (await months.AggregateAsync(day, day, new SalesScope(), false, true, ct)).Agents.Where(a => a.Figures.Kg > 0)
            .OrderByDescending(a => a.Figures.Kg).ToList();
        if (dayAgents.Count < 3)
        {
            return;
        }

        var top = dayAgents[0];
        string Short(string name) => PulseFormat.Cut(name, 22);
        found.Add(Candidate(PulseDepartments.Sales, $"sales.agent.best:{day:yyyy-MM-dd}", PulseLevels.Info, top.Region,
            $"Лучший ТП дня — {Short(top.Name)}",
            new PulseMetric(PulseFormat.Kg(top.Figures.Kg)),
            $"{top.Name}" + (top.Region is { } r ? $" ({r})" : "") + $": {PulseFormat.Kg(top.Figures.Kg)}, {PulseFormat.Int(top.Figures.Orders)} " +
            $"{PulseFormat.Plural(top.Figures.Orders, "заказ", "заказа", "заказов")} за {PulseFormat.Day(day)}.",
            [], new PulseAction("Открыть ТП", $"/sales/agents/{top.Id}"),
            new PulseViz("ranking", Items: dayAgents.Take(4).Select(a => new PulseVizPoint(Short(a.Name), Math.Round(a.Figures.Kg, 0), PulseFormat.Kg(a.Figures.Kg)))
                .ToList(), Footer: $"ТП с заказами за день: {dayAgents.Count}"),
            now, Permissions.SalesRead, true, top.Figures.Kg, 0.35));
    }

    // ---- финансы ----

    /// <summary>Оплаты точек (Linko, принятые) за 7 дней против прошлых 7, по видам оплаты.</summary>
    private async Task FinanceAsync(DateOnly dataDay, DateTimeOffset now, List<PulseCandidate> found, List<string> notes, CancellationToken ct)
    {
        var payments = db.LinkoPayments.AsNoTracking().Where(x => !x.IsDelete && x.Status == "accepted" && x.CreatedDate != null);
        var through = await CompleteThroughAsync("payments", ct) is { } complete && complete < dataDay ? complete : dataDay;
        var last = await payments.Where(x => x.CreatedDate <= through).MaxAsync(x => x.CreatedDate, ct);
        if (last is not { } end || end < dataDay.AddDays(-4))
        {
            notes.Add(last is null ? "Финансы: оплат точек в OneBase нет." : $"Финансы: последние оплаты — за {PulseFormat.Day(last.Value)}.");
            return;
        }

        var from = end.AddDays(-55);
        var rows = await payments.Where(x => x.CreatedDate >= from && x.CreatedDate <= end)
            .GroupBy(x => new { Date = x.CreatedDate!.Value, x.PaymentType })
            .Select(g => new { g.Key.Date, Type = g.Key.PaymentType, Amount = g.Sum(x => x.Amount), Count = g.Count() })
            .ToListAsync(ct);
        var byDay = rows.GroupBy(r => r.Date).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        var weeks = Enumerable.Range(0, 8).Reverse().Select(k =>
        {
            var to = end.AddDays(-7 * k);
            var sum = Enumerable.Range(0, 7).Sum(i => byDay.GetValueOrDefault(to.AddDays(-i)));
            return new PulseVizPoint(k == 0 ? "эта" : $"−{k} нед", Math.Round(sum, 0), PulseFormat.Money(sum, false));
        }).ToList();
        var cur = weeks[^1].Value;
        var prev = weeks[^2].Value;
        if (prev <= 0)
        {
            return;
        }

        var curFrom = end.AddDays(-6);
        var prevFrom = end.AddDays(-13);
        var count = rows.Where(r => r.Date >= curFrom).Sum(r => r.Count);
        var change = PulseFormat.ChangeOf(cur, prev) ?? 0;
        var level = change <= -40 ? PulseLevels.Critical : change <= -20 ? PulseLevels.Warning : change >= 20 ? PulseLevels.Good : PulseLevels.Info;
        var types = rows.GroupBy(r => r.Type ?? "—").Select(g => (Type: g.Key, Cur: g.Where(r => r.Date >= curFrom).Sum(r => r.Amount),
                Prev: g.Where(r => r.Date >= prevFrom && r.Date < curFrom).Sum(r => r.Amount)))
            .Where(t => t.Cur > 0 || t.Prev > 0)
            .OrderByDescending(t => Math.Abs(t.Cur - t.Prev)).Take(2)
            .Select(t => $"{PulseFormat.Capital(t.Type)}: {PulseFormat.Money(t.Prev)} → {PulseFormat.Money(t.Cur)}").ToList();
        var key = level == PulseLevels.Info ? $"finance.payments:{end:yyyy-MM-dd}" : $"finance.payments.{(change < 0 ? "down" : "up")}";
        found.Add(Candidate(PulseDepartments.Finance, key, level, null,
            level == PulseLevels.Info ? $"Оплаты точек за неделю: {PulseFormat.Money(cur)}"
            : change < 0 ? $"Оплаты точек упали на {PulseFormat.Percent(-change)}" : $"Оплаты точек выросли на {PulseFormat.Percent(change)}",
            new PulseMetric(PulseFormat.Money(cur), PulseFormat.Change(change), level),
            $"За 7 дней по {PulseFormat.Day(end)}: {PulseFormat.Money(cur)} против {PulseFormat.Money(prev)} неделей раньше, {PulseFormat.Int(count)} " +
            $"{PulseFormat.Plural(count, "оплата", "оплаты", "оплат")}.",
            types, new PulseAction("Открыть финансы", "/analytik/finance"),
            Compare("compare_bars", prev, PulseFormat.Money(prev), "прошлые 7 дней", cur, PulseFormat.Money(cur), "последние 7 дней", null,
                $"{PulseFormat.Int(count)} {PulseFormat.Plural(count, "оплата", "оплаты", "оплат")} за 7 дней"),
            now, Permissions.FinanceRead, true, change, Strength(change),
            [new PulseViz("trend_bars", Points: weeks, Unit: "сум"),
                Compare("compare_columns", prev, PulseFormat.Money(prev, false), "прошлые 7 дней", cur, PulseFormat.Money(cur, false), "последние 7 дней",
                    PulseFormat.Change(change))]));
    }

    // ---- производство ----

    private async Task ProductionAsync(DateOnly today, DateOnly dataDay, DateTimeOffset now, IReadOnlyDictionary<string, decimal> memory,
        Dictionary<string, decimal> next, List<PulseCandidate> found, List<string> notes, CancellationToken ct)
    {
        var shifts = await db.ProductionShifts.AsNoTracking()
            .Where(s => s.ShiftDate >= dataDay.AddDays(-35) && s.ShiftDate <= dataDay && s.Status == ProductionShiftStatus.Approved)
            .Select(s => new { s.ShiftDate, s.Line, Good = s.GoodOutput ?? 0, Defects = s.Defects.Sum(d => (decimal?)d.QuantityKg) ?? 0 })
            .ToListAsync(ct);
        var days = shifts.GroupBy(s => s.ShiftDate)
            .Select(g => (Date: g.Key, Good: g.Sum(s => s.Good), Defects: g.Sum(s => s.Defects)))
            .Where(d => d.Good > 0).OrderBy(d => d.Date).ToList();
        if (days.Count == 0)
        {
            notes.Add("Производство: утверждённых смен за 5 недель нет.");
        }
        else if (days[^1].Date >= dataDay.AddDays(-3))
        {
            var day = days[^1];
            var before = days.SkipLast(1).TakeLast(7).ToList();
            var avg = before.Count > 0 ? before.Average(d => d.Good) : 0;
            var change = PulseFormat.ChangeOf(day.Good, avg);
            var record = days.Count >= 5 && day.Good > days.SkipLast(1).Max(d => d.Good);
            var level = change <= -30 ? PulseLevels.Warning : record || change >= 15 ? PulseLevels.Good : PulseLevels.Info;
            var streak = 0;
            for (var i = days.Count - 1; i >= 0 && avg > 0 && days[i].Good >= avg; i--)
            {
                streak++;
            }

            var lines = shifts.Where(s => s.ShiftDate == day.Date && s.Line is not null).GroupBy(s => s.Line!)
                .Select(g => (Line: g.Key, Good: g.Sum(s => s.Good))).OrderByDescending(l => l.Good).Take(2)
                .Select(l => $"Линия {l.Line}: {PulseFormat.Kg(l.Good)}").ToList();
            if (day.Defects > 0)
            {
                lines.Add($"Брак за день: {PulseFormat.Kg(day.Defects)} ({PulseFormat.Percent(Math.Round(day.Defects / (day.Good + day.Defects) * 100, 1))})");
            }

            var trend = new PulseViz("trend_bars", Points: days.TakeLast(8)
                .Select(d => new PulseVizPoint(PulseFormat.Short(d.Date), Math.Round(d.Good, 0), PulseFormat.Kg(d.Good))).ToList(), Unit: "кг");
            var streakViz = streak >= 3
                ? new PulseViz("streak", Prev: new PulseVizValue(avg, PulseFormat.Kg(avg), "в среднем"), Curr: new PulseVizValue(day.Good, PulseFormat.Kg(day.Good),
                        PulseFormat.Day(day.Date)),
                    Days: days.TakeLast(Math.Min(streak, 6)).Select(d => PulseFormat.Weekday(d.Date)).ToList(),
                    Caption: $"{streak} {PulseFormat.Plural(streak, "день", "дня", "дней")} подряд выше среднего")
                : null;
            var title = level switch
            {
                PulseLevels.Warning => $"Выпуск упал на {PulseFormat.Percent(-change!.Value)} к среднему",
                PulseLevels.Good when record => "Выпуск — лучший за месяц",
                PulseLevels.Good => $"Выпуск выше среднего на {PulseFormat.Percent(change!.Value)}",
                _ => $"Выпуск за {PulseFormat.Day(day.Date)}: {PulseFormat.Kg(day.Good)}",
            };
            found.Add(Candidate(PulseDepartments.Production, $"production.output:{day.Date:yyyy-MM-dd}", level, null, title,
                new PulseMetric(PulseFormat.Kg(day.Good), change is { } c ? PulseFormat.Change(c) : null, level),
                $"{PulseFormat.Capital(PulseFormat.WeekdayDay(day.Date))}: {PulseFormat.Kg(day.Good)} годного по утверждённым сменам" +
                (before.Count > 0 ? $"; в среднем за прошлые {before.Count} {PulseFormat.Plural(before.Count, "рабочий день", "рабочих дня", "рабочих дней")} — {PulseFormat.Kg(avg)}." : "."),
                lines, new PulseAction("Открыть смены", "/production/shifts"),
                level == PulseLevels.Good && streakViz is not null ? streakViz : trend, now, ProductionPermission, false, change, Strength(change, record ? 0.4 : 0),
                [trend, .. streakViz is null ? Array.Empty<PulseViz>() : [streakViz],
                    Compare("compare_columns", avg, PulseFormat.Kg(avg), "в среднем", day.Good, PulseFormat.Kg(day.Good), PulseFormat.Day(day.Date),
                        change is { } c3 ? PulseFormat.Change(c3) : null)]));

            Defects(days, now, found);
        }

        // Просроченные задания (выпущены или в работе, плановая дата прошла) — против вчерашнего пульса.
        var overdue = await db.ProductionOrders.AsNoTracking()
            .CountAsync(o => (o.Status == ProductionOrderStatus.Released || o.Status == ProductionOrderStatus.InProgress) && o.PlannedDate < today, ct);
        next["production.overdue"] = overdue;
        var was = memory.TryGetValue("production.overdue", out var w) ? (int?)(int)w : null;
        if (overdue > 0 && (was is null || overdue > was))
        {
            found.Add(Candidate(PulseDepartments.Production, "production.overdue", PulseLevels.Warning, null,
                $"Просрочено заданий на выпуск: {overdue}",
                new PulseMetric($"{overdue} {PulseFormat.Plural(overdue, "задание", "задания", "заданий")}", was is { } p ? $"+{overdue - p}" : null, PulseLevels.Warning),
                "Задания выпущены или в работе, а плановая дата уже прошла." + (was is { } p2 ? $" Вчера таких было {p2}." : ""), [],
                new PulseAction("Открыть задания", "/production/orders"),
                was is { } p3 ? Compare("compare_bars", p3, $"{p3}", "вчера", overdue, $"{overdue}", "сегодня", null) : null,
                now, ProductionPermission, false, overdue, 0.5));
        }
        else if (overdue == 0 && was is > 0)
        {
            found.Add(Candidate(PulseDepartments.Production, "production.overdue", PulseLevels.Good, null, "Просроченных заданий не осталось",
                new PulseMetric("0", $"−{was}", PulseLevels.Good), $"Вчера просроченных заданий на выпуск было {was}.", [],
                new PulseAction("Открыть задания", "/production/orders"), null, now, ProductionPermission, false, 0, 0.5));
        }
    }

    /// <summary>Брак за 7 рабочих дней против прошлых 7: рост на 0,5 п.п. и в 1,3 раза — внимание, такое же снижение — хорошо.</summary>
    private static void Defects(IReadOnlyList<(DateOnly Date, decimal Good, decimal Defects)> days, DateTimeOffset now, List<PulseCandidate> found)
    {
        var cur = days.TakeLast(7).ToList();
        var prev = days.SkipLast(7).TakeLast(7).ToList();
        decimal Total(List<(DateOnly Date, decimal Good, decimal Defects)> x) => x.Sum(d => d.Good + d.Defects);
        if (cur.Count < 3 || prev.Count < 3 || Total(cur) < 1000 || Total(prev) < 1000)
        {
            return;
        }

        var rate = Math.Round(cur.Sum(d => d.Defects) / Total(cur) * 100, 2);
        var before = Math.Round(prev.Sum(d => d.Defects) / Total(prev) * 100, 2);
        var delta = rate - before;
        var level = delta >= 0.5m && rate >= before * 1.3m ? PulseLevels.Warning : delta <= -0.5m && rate <= before * 0.7m ? PulseLevels.Good : null;
        if (level is null)
        {
            return;
        }

        found.Add(Candidate(PulseDepartments.Production, "production.defects", level, null,
            level == PulseLevels.Warning ? $"Брак вырос до {PulseFormat.Percent(rate)}" : $"Брак снизился до {PulseFormat.Percent(rate)}",
            new PulseMetric(PulseFormat.Percent(rate), PulseFormat.Points(delta), level),
            $"За {cur.Count} рабочих дней по {PulseFormat.Day(cur[^1].Date)}: {PulseFormat.Kg(cur.Sum(d => d.Defects))} брака на {PulseFormat.Kg(Total(cur))} " +
            $"выпуска; в прошлые {prev.Count} — {PulseFormat.Percent(before)}.",
            [], new PulseAction("Отчёт технолога", "/production/technologist"),
            new PulseViz("ring", Percent: rate, PrevPercent: before, Caption: "брак", Badge: PulseFormat.Points(delta),
                Legend: ["прошлые 7 дней", "последние 7 дней"]),
            now, ProductionPermission, false, rate, Math.Min(1.5, (double)Math.Abs(delta) / 2)));
    }

    // ---- склад и снабжение ----

    private async Task SupplyAsync(DateOnly today, DateTimeOffset now, IReadOnlyDictionary<string, decimal> memory, Dictionary<string, decimal> next,
        List<PulseCandidate> found, List<string> notes, CancellationToken ct)
    {
        var plan = await supply.PlanAsync(System, ct);
        if (plan.Items.Count == 0)
        {
            notes.Add("Склад и снабжение: активных позиций сырья нет.");
            return;
        }

        // Закончится раньше, чем успеет приехать новая поставка (дата дефицита — не позже сегодня + срок поставки).
        var shortage = plan.Items.Where(i => i.ShortageDate is { } d && d <= today.AddDays(i.LeadTimeDays) && i.AvgDailyConsumption > 0)
            .OrderBy(i => i.ShortageDate).ToList();
        next["supply.shortage"] = shortage.Count;
        if (shortage.Count > 0)
        {
            var critical = shortage.Any(i => i.Risk == "critical" || i.ShortageDate <= today.AddDays(3));
            var level = critical ? PulseLevels.Critical : PulseLevels.Warning;
            var minDays = shortage.Where(i => i.DaysOfCover is not null).Select(i => i.DaysOfCover!.Value).DefaultIfEmpty(0).Min();
            var cover = Math.Max(1, (int)Math.Ceiling(minDays));
            var n = shortage.Count;
            found.Add(Candidate(PulseDepartments.Warehouse, "supply.shortage", level, null,
                $"{n} {PulseFormat.Plural(n, "позиция", "позиции", "позиций")} сырья {(n % 10 == 1 && n % 100 != 11 ? "закончится" : "закончатся")} до поставки",
                new PulseMetric($"{n} поз.", $"< {cover} дн.", level),
                "Критичнее всего: " + string.Join(", ", shortage.Take(3).Select(i => i.Name)) + ".",
                shortage.Take(3).Select(i => $"{i.Name} — закончится {PulseFormat.Day(i.ShortageDate!.Value)}, поставка {i.LeadTimeDays} дн." +
                                             (i.LeadTimeAssumed ? " (срок по умолчанию)" : "")).ToList(),
                new PulseAction("Что закупить", "/analytik/procurement"),
                new PulseViz("waffle", Total: plan.Items.Count, Marked: n, Caption: $"из {plan.Items.Count} позиций", Badge: $"< {cover} дней запаса"),
                now, SupplyPermission, false, n, Math.Min(1.5, n / 10.0 + (critical ? 0.5 : 0))));
        }
        else if (memory.TryGetValue("supply.shortage", out var was) && was > 0)
        {
            found.Add(Candidate(PulseDepartments.Warehouse, "supply.shortage", PulseLevels.Good, null, "Сырья хватает до следующих поставок",
                new PulseMetric("0 поз.", $"−{PulseFormat.Int(was)}", PulseLevels.Good),
                $"Вчера до поставки не хватало {PulseFormat.Int(was)} {PulseFormat.Plural(was, "позиции", "позиций", "позиций")}, сегодня таких нет.", [],
                new PulseAction("Открыть склад", "/analytik/warehouse"), null, now, SupplyPermission, false, 0, 0.6));
        }

        next["supply.value"] = Math.Round(plan.StockValue, 0);
        if (plan.StockValue > 0 && memory.TryGetValue("supply.value", out var value) && value > 0
            && PulseFormat.ChangeOf(plan.StockValue, value) is { } change && Math.Abs(change) >= 15)
        {
            found.Add(Candidate(PulseDepartments.Warehouse, "supply.value", PulseLevels.Info, null,
                $"Склад сырья: {(change > 0 ? "+" : "−")}{PulseFormat.Percent(Math.Abs(change))} за день",
                new PulseMetric(PulseFormat.Money(plan.StockValue), PulseFormat.Change(change), PulseLevels.Info),
                $"Стоимость запаса сырья (по известным ценам): {PulseFormat.Money(plan.StockValue)}, вчера — {PulseFormat.Money(value)}.", [],
                new PulseAction("Открыть склад", "/analytik/warehouse"),
                Compare("compare_bars", value, PulseFormat.Money(value), "вчера", plan.StockValue, PulseFormat.Money(plan.StockValue), "сегодня", null),
                now, SupplyPermission, false, plan.StockValue, Strength(change)));
        }
    }

    // ---- HR ----

    /// <summary>Явка за день (на месте от «по графику», как обзор HR) против дня сравнения HR и опоздания недели против прошлой.</summary>
    private async Task HrAsync(DateOnly dataDay, DateTimeOffset now, List<PulseCandidate> found, List<string> notes, CancellationToken ct)
    {
        if (!await db.HrTimesheetDays.AsNoTracking().AnyAsync(d => d.Date >= dataDay.AddDays(-7), ct))
        {
            notes.Add("HR: табеля Verifix за последнюю неделю нет.");
            return;
        }

        var ctx = new HrContext(Guid.Empty, true, false, null, []);
        var ov = await hr.OverviewAsync(ctx, dataDay, ct);
        if (ov.Scheduled > 0 && ov.Present > 0)
        {
            var pct = Math.Round((decimal)ov.Present / ov.Scheduled * 100, 1);
            var prev = ov.Compare is { } cmp ? Math.Round((decimal)cmp.PresentPct, 1) : (decimal?)null;
            var delta = prev is { } p ? pct - p : (decimal?)null;
            var level = delta >= 5 ? PulseLevels.Good : delta <= -5 ? PulseLevels.Warning : PulseLevels.Info;
            var divisions = ov.Divisions.Where(d => d.Scheduled >= 5).Select(d => (d.Name, Pct: Math.Round((decimal)d.Present / d.Scheduled * 100, 0), d.Present, d.Scheduled));
            var reasons = (level == PulseLevels.Good ? divisions.OrderByDescending(d => d.Pct) : divisions.OrderBy(d => d.Pct)).Take(2)
                .Select(d => $"{d.Name}: {PulseFormat.Percent(d.Pct)} ({d.Present} из {d.Scheduled})").ToList();
            if (ov.Late > 0)
            {
                reasons.Add($"Опоздали: {ov.Late} {PulseFormat.Plural(ov.Late, "человек", "человека", "человек")}");
            }

            found.Add(Candidate(PulseDepartments.Hr, $"hr.attendance:{dataDay:yyyy-MM-dd}", level, null,
                level == PulseLevels.Good ? $"Явка выросла до {PulseFormat.Percent(pct)}"
                : level == PulseLevels.Warning ? $"Явка упала до {PulseFormat.Percent(pct)}"
                : $"Явка за {PulseFormat.Day(dataDay)}: {PulseFormat.Percent(pct)}",
                new PulseMetric(PulseFormat.Percent(pct), delta is { } d ? PulseFormat.Points(d) : null, level),
                $"{ov.Present} из {ov.Scheduled} по графику были на месте, опоздали {ov.Late}, отсутствовали {ov.Absent}.",
                reasons, new PulseAction("Открыть HR", "/hr"),
                new PulseViz("ring", Percent: pct, PrevPercent: prev, Caption: "явка", Badge: delta is { } d2 ? PulseFormat.Points(d2) : null,
                    Legend: [ov.Compare is { } c ? PulseFormat.Day(c.Date) : "раньше", PulseFormat.Day(dataDay)]),
                now, Permissions.HrRead, false, pct, Math.Min(1.5, (double)Math.Abs(delta ?? 0) / 10)));
        }

        if (ov.LateWeek >= 5 && ov.LateWeek >= Math.Max(1, ov.LateLastWeek) * 1.5m
            || ov.LateLastWeek >= 5 && ov.LateWeek <= ov.LateLastWeek * 0.5m)
        {
            var up = ov.LateWeek > ov.LateLastWeek;
            var change = PulseFormat.ChangeOf(ov.LateWeek, ov.LateLastWeek);
            var level = up ? PulseLevels.Warning : PulseLevels.Good;
            found.Add(Candidate(PulseDepartments.Hr, "hr.late", level, null,
                up ? (change is { } c ? $"Опоздания выросли на {PulseFormat.Percent(c)}" : "Опозданий стало больше")
                : $"Опоздания снизились на {PulseFormat.Percent(-change!.Value)}",
                new PulseMetric($"{ov.LateWeek} {PulseFormat.Plural(ov.LateWeek, "опоздание", "опоздания", "опозданий")}",
                    change is { } c2 ? PulseFormat.Change(c2) : null, level),
                $"С понедельника по {PulseFormat.Day(dataDay)}: {ov.LateWeek}, за те же дни прошлой недели — {ov.LateLastWeek}.", [],
                new PulseAction("Открыть HR", "/hr"),
                Compare("compare_bars", ov.LateLastWeek, $"{ov.LateLastWeek}", "прошлая неделя", ov.LateWeek, $"{ov.LateWeek}", "эта неделя", null),
                now, Permissions.HrRead, false, ov.LateWeek, Strength(change)));
        }
    }

    /// <summary>Новые отклики подбора за день против среднего за 2 недели.</summary>
    private async Task RecruitmentAsync(DateOnly dataDay, DateTimeOffset now, List<PulseCandidate> found, CancellationToken ct)
    {
        var from = FieldClock.DayStartUtc(dataDay.AddDays(-14));
        var to = FieldClock.DayStartUtc(dataDay.AddDays(1));
        var created = await db.CandidateApplications.AsNoTracking().Where(a => a.CreatedAt >= from && a.CreatedAt < to).Select(a => a.CreatedAt).ToListAsync(ct);
        var byDay = created.GroupBy(FieldClock.LocalDate).ToDictionary(g => g.Key, g => g.Count());
        var count = byDay.GetValueOrDefault(dataDay);
        if (count == 0)
        {
            return;
        }

        var avg = Math.Round((decimal)Enumerable.Range(1, 14).Sum(i => byDay.GetValueOrDefault(dataDay.AddDays(-i))) / 14, 1);
        var level = count >= 3 && count >= avg * 1.5m ? PulseLevels.Good : PulseLevels.Info;
        found.Add(Candidate(PulseDepartments.Hr, $"hr.recruitment:{dataDay:yyyy-MM-dd}", level, "Подбор",
            level == PulseLevels.Good ? $"Откликов больше обычного: {count}" : $"Новых откликов за день: {count}",
            new PulseMetric($"{count} чел.", avg > 0 ? $"в среднем {PulseFormat.Int(Math.Round(avg, 0))}" : null, level),
            $"За {PulseFormat.Day(dataDay)} — {count} {PulseFormat.Plural(count, "новый отклик", "новых отклика", "новых откликов")}; в среднем за 2 недели — " +
            $"{avg.ToString("0.#", PulseFormat.Ru)} в день.",
            [], new PulseAction("Открыть подбор", "/hr/recruitment"),
            new PulseViz("people", Count: count, Badge: $"в среднем {avg.ToString("0.#", PulseFormat.Ru)} в день"),
            now, RecruitmentPermission, false, count, avg > 0 ? Math.Min(1.5, (double)(count / avg - 1) / 2) : 0.3));
    }

    // ---- задачи ----

    private async Task TasksAsync(DateOnly today, DateOnly dataDay, DateTimeOffset now, IReadOnlyDictionary<string, decimal> memory,
        Dictionary<string, decimal> next, List<PulseCandidate> found, CancellationToken ct)
    {
        var work = await operations.WorkAsync(AnalytikPeriod.Of("yesterday", null, null, today), System, ct);
        if (work is null || work.Departments.Count == 0)
        {
            return;
        }

        var overdue = work.Departments.Sum(d => d.Overdue);
        next["work.overdue"] = overdue;
        var was = memory.TryGetValue("work.overdue", out var w) ? (int?)(int)w : null;
        var diff = was is { } p ? overdue - p : (int?)null;
        var level = diff >= 3 && overdue >= was!.Value * 1.2m ? PulseLevels.Warning
            : was is > 0 && overdue <= was.Value * 0.7m ? PulseLevels.Good
            : overdue > 0 ? PulseLevels.Info : null;
        if (level is not null)
        {
            var top = work.Departments.Where(d => d.Overdue > 0).OrderByDescending(d => d.Overdue).ToList();
            var items = top.Take(3).Select(d => new PulseVizPoint(d.Department, d.Overdue, $"{d.Overdue}")).ToList();
            if (top.Count > 3)
            {
                var rest = top.Skip(3).Sum(d => d.Overdue);
                items.Add(new PulseVizPoint("Другие отделы", rest, $"{rest}"));
            }

            var diffText = diff is { } x && x != 0 ? (x > 0 ? $"+{x}" : $"−{-x}") : null;
            found.Add(Candidate(PulseDepartments.Tasks, "work.overdue", level, null,
                level == PulseLevels.Good ? $"Просрочек стало меньше: {overdue}" : $"Просрочено задач: {overdue}" + (diffText is null ? "" : $" ({diffText} за день)"),
                new PulseMetric($"{overdue}", diffText, level),
                top.Count == 0 ? "Просроченных задач нет."
                : "Больше всего — " + string.Join(" и ", top.Take(2).Select(d => $"{d.Department} ({d.Overdue})")) + ".",
                [], new PulseAction("Открыть задачи", "/tasks"),
                items.Count > 0 ? new PulseViz("ranking", Items: items, Footer: $"всего {overdue} просроченных" + (diffText is null ? "" : $" · {diffText} за день")) : null,
                now, Permissions.AnalytikManage, false, overdue, Math.Min(1.5, Math.Abs(diff ?? 0) / 10.0 + 0.2)));
        }

        var done = work.Departments.Sum(d => d.DoneInPeriod);
        var week = await operations.WorkAsync(AnalytikPeriod.Of("custom", dataDay.AddDays(-7), dataDay.AddDays(-1), today), System, ct);
        var avg = week is null ? 0 : Math.Round((decimal)week.Departments.Sum(d => d.DoneInPeriod) / 7, 1);
        if (done >= 5 && done >= avg * 1.5m)
        {
            found.Add(Candidate(PulseDepartments.Tasks, $"work.done:{dataDay:yyyy-MM-dd}", PulseLevels.Good, null,
                $"Закрыто задач за день: {done}",
                new PulseMetric($"{done}", avg > 0 ? $"в среднем {avg.ToString("0.#", PulseFormat.Ru)}" : null, PulseLevels.Good),
                $"За {PulseFormat.Day(dataDay)} выполнено {done} {PulseFormat.Plural(done, "задача", "задачи", "задач")} — в среднем за неделю " +
                $"{avg.ToString("0.#", PulseFormat.Ru)} в день.",
                [], new PulseAction("Открыть задачи", "/tasks"),
                Compare("compare_bars", avg, avg.ToString("0.#", PulseFormat.Ru), "в среднем за день", done, $"{done}", PulseFormat.Day(dataDay), null),
                now, Permissions.AnalytikManage, false, done, avg > 0 ? Math.Min(1.5, (double)(done / avg - 1) / 2) : 0.3));
        }
    }

    // ---- риски ----

    private async Task RisksAsync(DateTimeOffset now, List<PulseCandidate> found, CancellationToken ct)
    {
        var list = await risks.ListAsync(System, null, false, 100, ct);
        // Находки о качестве данных — для администраторов (страница «Риски»), не новости компании.
        foreach (var insight in list.Where(i => i.Source == "analytik" && i.Kind != InsightKinds.Quality && i.Severity is Severities.Critical or Severities.Warning
                                                && !OwnRules.Contains(i.Rule)))
        {
            if (FromInsight(insight, urgent: false) is { } c)
            {
                found.Add(c);
            }
        }
    }

    /// <summary>Находка «Аналитика» как событие пульса (свои правила — без инфографики: на экране крупная цифра).</summary>
    public static PulseCandidate? FromInsight(InsightView i, bool urgent)
    {
        var (department, permission, scoped) = i.Module switch
        {
            "sales" => (PulseDepartments.Sales, Permissions.SalesRead, true),
            "finance" => (PulseDepartments.Finance, Permissions.FinanceRead, true),
            "production" => (PulseDepartments.Production, ProductionPermission, false),
            "procurement" => (PulseDepartments.Warehouse, SupplyPermission, false),
            "hr" => (PulseDepartments.Hr, Permissions.HrRead, false),
            _ => (null, null, false),
        };
        if (department is null)
        {
            return null;
        }

        var level = i.Severity == Severities.Critical ? PulseLevels.Critical : PulseLevels.Warning;
        var metric = i.Impact is { } impact
            ? i.ImpactUnit switch
            {
                "сум" => PulseFormat.Money(impact),
                "кг" => PulseFormat.Kg(impact),
                { } unit => $"{PulseFormat.Int(impact)} {unit}",
                _ => PulseFormat.Int(impact),
            }
            : PulseLevels.Label(level);
        var reasons = new List<string>();
        if (i.CauseConfirmed && i.Cause is { } cause)
        {
            reasons.Add(cause);
        }

        if (i.Consequences is { } consequences)
        {
            reasons.Add(consequences);
        }

        var description = i.Description.Split(". ", 2)[0].TrimEnd('.') + ".";
        var e = new PulseEvent(PulseComposer.IdOf($"risk:{i.Rule}:{i.Id}"), $"risk:{i.Rule}:{i.Id}", level, department.Code, department.Name, null,
            department.Icon, PulseFormat.Cut(i.Title, 60), new PulseMetric(metric, null, level), PulseFormat.Cut(description, 240), reasons,
            new PulseAction("Разобрать риск", i.Href ?? $"/analytik/risks?risk={i.Id}"), null, urgent ? i.DetectedAt : i.LastSeenAt, permission, scoped,
            i.Impact, Urgent: urgent, TaskDepartment: department.TaskDepartment);
        return new PulseCandidate(e, level == PulseLevels.Critical ? 0.8 : 0.5, [], [i.Title, i.Description, .. reasons]);
    }

    /// <summary>Новые критичные находки рисков (найдены после времени since) — для срочного добавления в сегодняшний пульс.</summary>
    public async Task<IReadOnlyList<PulseCandidate>> UrgentAsync(DateTimeOffset since, CancellationToken ct) =>
        (await risks.ListAsync(System, null, false, 100, ct))
        .Where(i => i.Source == "analytik" && i.Kind != InsightKinds.Quality && i.Severity == Severities.Critical && i.DetectedAt >= since && !OwnRules.Contains(i.Rule))
        .Select(i => FromInsight(i, urgent: true))
        .OfType<PulseCandidate>()
        .ToList();
}
