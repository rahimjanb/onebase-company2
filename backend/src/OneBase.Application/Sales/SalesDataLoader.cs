using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using OneBase.Application.Abstractions;
using OneBase.Application.Sales.Metrics;
using OneBase.Application.Sales.SkuSales;
using OneBase.Domain.Sales;

namespace OneBase.Application.Sales;

/// <summary>Сбрасывает кэш расчётов после синхронизации и изменений в настройках продаж.</summary>
public sealed class SalesCacheSignal
{
    private CancellationTokenSource _cts = new();
    private CancellationTokenSource _history = new();
    private long _version;

    /// <summary>Запуск процесса: после перезапуска версии начинаются заново, и сохранённое в Redis под старой версией не совпадёт.</summary>
    private static readonly string Instance = Guid.NewGuid().ToString("N")[..8];

    public IChangeToken Token => new CancellationChangeToken(_cts.Token);

    /// <summary>Версия данных продаж: меняется при каждом сбросе кэша (правки данных, загрузки, синхронизации). Для ключей внешних кэшей.</summary>
    public string Version => $"{Instance}.{Interlocked.Read(ref _version)}";

    /// <summary>Кэш агрегатов по давним месяцам: сбрасывается только полной загрузкой или очисткой данных.</summary>
    public IChangeToken HistoryToken => new CancellationChangeToken(_history.Token);

    public void Invalidate() => Reset(ref _cts);

    /// <summary>Полная перезагрузка данных: сбрасывает и кэш давних месяцев.</summary>
    public void InvalidateHistory()
    {
        Reset(ref _history);
        Reset(ref _cts);
    }

    private void Reset(ref CancellationTokenSource source)
    {
        Interlocked.Increment(ref _version);
        var old = Interlocked.Exchange(ref source, new CancellationTokenSource());
        old.Cancel();
        old.Dispose();
    }
}

/// <summary>Агрегаты по прошлым месяцам, которые дешевле посчитать в БД, чем выгружать строки продаж.</summary>
public interface ISalesHistoryReader
{
    /// <summary>АКБ по месяцам периода: по республике и по филиалам, итог и по категориям (с объединением подтипов).</summary>
    Task<IReadOnlyList<MonthlyAkb>> AkbByMonthAsync(DateOnly from, DateOnly to, IReadOnlyDictionary<long, long> categoryGroups, CancellationToken ct);

    /// <summary>
    /// «Продажи по SKU» за дни [from; to] (любые месяцы, в том числе через год) — по правилам вторички (SecondarySales): заказы проданных
    /// статусов по дате реализации, возвраты по строкам (сумма — количество × цена) по дате создания, без исключённых и пропускаемых
    /// филиалов; выручка заказа в другой валюте — 0, вес учитывается. branchRegions — филиал Linko → регион (старые филиалы — в текущем
    /// регионе, как OldBranches.Merge); филиал вне словаря — регион null. Кг и выручка — по товару × региону × месяцу; АКБ SKU за весь
    /// отрезок — различные ТТ с положительной месячной строкой товара (кг или выручка больше нуля) хотя бы в одном месяце.
    /// </summary>
    Task<SkuSalesAggregate> SkuSalesAsync(DateOnly from, DateOnly to, IReadOnlyDictionary<long, Guid> branchRegions, CancellationToken ct);
}

public sealed record SalesMonth(int Year, int Month);


/// <summary>
/// Читает данные месяца из нашей копии Linko (не из Linko) и собирает SalesAnalytics. Результат кэшируется.
/// Что считается продажей, возвратом и заказом для визита — решает SecondarySales; здесь только выборка строк.
/// </summary>
public sealed class SalesDataLoader(IAppDbContext db, SalesOptions options, IMemoryCache cache, SalesCacheSignal signal, ISalesHistoryReader history,
    SalesBuilds builds)
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan HistoryCacheTtl = TimeSpan.FromHours(6);

    /// <summary>Заказ с датой реализации по настройке (по умолчанию — дата приёмки). Вес и сумма — только из строк, шапка заказа не берётся.</summary>
    private sealed class DatedOrder
    {
        public long Id { get; init; }
        public DateOnly? Date { get; init; }
        public string Status { get; init; } = "";
        public string? BranchName { get; init; }
        public long? BranchId { get; init; }
        public long? AgentId { get; init; }
        public long? MarketId { get; init; }
    }

    private IQueryable<DatedOrder> Dated() => options.DateField switch
    {
        SaleDateField.Accepted => db.LinkoOrders.Select(o => new DatedOrder
        {
            Id = o.Id, Date = o.AcceptedDate, Status = o.Status, BranchName = o.BranchName, BranchId = o.BranchId, AgentId = o.AgentId, MarketId = o.MarketId,
        }),
        SaleDateField.Delivery => db.LinkoOrders.Select(o => new DatedOrder
        {
            Id = o.Id, Date = o.DeliveryDate ?? o.CreatedDate, Status = o.Status, BranchName = o.BranchName, BranchId = o.BranchId, AgentId = o.AgentId, MarketId = o.MarketId,
        }),
        _ => db.LinkoOrders.Select(o => new DatedOrder
        {
            Id = o.Id, Date = o.CreatedDate, Status = o.Status, BranchName = o.BranchName, BranchId = o.BranchId, AgentId = o.AgentId, MarketId = o.MarketId,
        }),
    };

    /// <summary>Исключённые филиалы в нижнем регистре — для SQL (lower(branch) in …).</summary>
    private string[] ExcludedLower => options.ExcludedBranches.Select(b => b.Trim().ToLowerInvariant()).ToArray();

    /// <summary>Пропускаемые филиалы («К К Мерч») в нижнем регистре.</summary>
    private string[] IgnoredLower => options.IgnoredBranches.Select(b => b.Trim().ToLowerInvariant()).ToArray();

    /// <summary>Филиалы не вторички (исключённые и пропускаемые) в нижнем регистре.</summary>
    private string[] NotSecondaryLower => options.NotSecondaryBranchesLower();

    /// <summary>Месяцы, за которые есть продажи вторички (по дате реализации, до отчётного дня) — от новых к старым.</summary>
    public async Task<IReadOnlyList<SalesMonth>> MonthsAsync(CancellationToken ct = default) =>
        await Cached("sales:months", async () =>
        {
            var sold = options.SoldStatuses;
            var skipped = NotSecondaryLower;
            // Приёмка сегодня или «в будущем» (бывает у части заказов) не должна давать в выборе периода месяц, которого в отчёте ещё нет.
            var cutoff = ReportCutoff;
            var months = await Dated()
                .Where(o => sold.Contains(o.Status) && o.Date != null && o.Date <= cutoff && (o.BranchName == null || !skipped.Contains(o.BranchName.ToLower())))
                .Select(o => new { o.Date!.Value.Year, o.Date!.Value.Month })
                .Distinct()
                .ToListAsync(ct);

            return (IReadOnlyList<SalesMonth>)months.OrderByDescending(m => m.Year).ThenByDescending(m => m.Month)
                .Select(m => new SalesMonth(m.Year, m.Month))
                .ToList();
        });

    /// <summary>Отчёт месяца по плану по умолчанию — РОП: AI-инструменты, проактивные проверки, прогрев после синхронизации.</summary>
    public Task<SalesAnalytics> LoadAsync(int? year, int? month, CancellationToken ct = default) => LoadAsync(year, month, PlanKind.Rop, ct);

    /// <summary>
    /// Отчёт месяца; plan — план вторички: РОП или «Завод» (sales."RegionPlans"). На месяц без планов регионов этого вида
    /// план подразделений — сумма планов ТП из Linko. Вид плана — часть ключа кэша.
    /// </summary>
    public async Task<SalesAnalytics> LoadAsync(int? year, int? month, PlanKind plan, CancellationToken ct = default)
    {
        var lastData = await Cached("sales:last-data", () => LastDataDateAsync(ct));
        var y = year ?? lastData?.Year ?? DateTime.Today.Year;
        var m = month is >= 1 and <= 12 ? month.Value : lastData?.Month ?? DateTime.Today.Month;
        var kind = SalesPlans.Secondary(plan);

        var key = SalesPlans.CacheKey(y, m, kind);
        var version = signal.Version; // до проверки кэша: запрос после сброса не присоединится к сборке, начатой до него
        if (cache.TryGetValue(key, out SalesAnalytics? cached) && cached is not null)
        {
            builds.Hit();
            return cached;
        }

        // Тот же месяц уже собирает другой запрос (пользователь, прогрев) — ждём его сборку, а не считаем второй раз.
        return await builds.RunAsync($"{key}@{version}", async () =>
        {
            if (cache.TryGetValue(key, out SalesAnalytics? ready) && ready is not null)
            {
                return ready; // пока ждали место, этот месяц уже посчитал другой запрос
            }

            var timer = new SalesBuildTimer();
            var token = signal.Token; // до загрузки: если данные обновятся во время расчёта, результат сразу устареет
            // Отчётный день — заново, уже после токена: прочитанный до него мог устареть (синхронизация между чтением и токеном),
            // и отчёт со старым днём держался бы в кэше под новым токеном до конца срока.
            var through = await Cached("sales:last-data", () => LastDataDateAsync(ct));
            var data = await BuildAsync(y, m, kind, through, timer, ct);
            var analytics = new SalesAnalytics(data);
            timer.Lap("отчёт");
            if (!token.HasChanged) // сброс во время расчёта: запись с истёкшим токеном вытеснила бы свежий отчёт этого месяца
            {
                cache.Set(key, analytics, new MemoryCacheEntryOptions()
                    .SetAbsoluteExpiration(CacheTtl)
                    .AddExpirationToken(token));
            }

            builds.Record(key, timer);
            return analytics;
        }, ct);
    }

    /// <summary>Отчётный день (последний день с продажами вторички, не позже отчётного — сегодня) — для отчётов за несколько месяцев («Продажи по SKU»).</summary>
    public Task<DateOnly?> LastDataAsync(CancellationToken ct = default) => Cached("sales:last-data", () => LastDataDateAsync(ct));

    /// <summary>Небольшие справочные запросы (месяцы, дата последних данных) — до следующей синхронизации.</summary>
    private async Task<T> Cached<T>(string key, Func<Task<T>> load)
    {
        if (cache.TryGetValue(key, out T? value))
        {
            return value!;
        }

        var token = signal.Token;
        value = await load();
        if (!token.HasChanged)
        {
            cache.Set(key, value, new MemoryCacheEntryOptions().SetAbsoluteExpiration(CacheTtl).AddExpirationToken(token));
        }

        return value;
    }

    /// <summary>
    /// Отчётный день: последний день с продажами вторички (по дате реализации, без «Завода» и пропускаемых филиалов), но не позже
    /// сегодняшнего по местному времени (Sales:IncludeToday = false — вчерашнего). У части заказов Linko дата приёмки стоит в будущем —
    /// отчётный день из-за них не уезжает вперёд.
    /// </summary>
    private async Task<DateOnly?> LastDataDateAsync(CancellationToken ct)
    {
        var sold = options.SoldStatuses;
        var skipped = NotSecondaryLower;
        var cutoff = ReportCutoff;
        return await Dated()
            .Where(o => sold.Contains(o.Status) && o.Date <= cutoff && (o.BranchName == null || !skipped.Contains(o.BranchName.ToLower())))
            .MaxAsync(o => o.Date, ct);
    }

    /// <summary>Отчётный день: сегодня (Sales:IncludeToday) или вчера — см. SecondarySales.ReportCutoff.</summary>
    private DateOnly ReportCutoff => SecondarySales.ReportCutoff(DateTimeOffset.UtcNow, options.IncludeToday);

    /// <summary>
    /// Заказ вторички по филиалу: без филиала или не «Завод» и не «К К Мерч» (skippedLower — их названия в нижнем регистре, NotSecondaryLower).
    /// Для запросов к заказам напрямую; выборки по дате реализации (Dated) проверяют то же самое.
    /// </summary>
    public static Expression<Func<LinkoOrder, bool>> SecondaryBranch(string[] skippedLower) =>
        o => o.BranchName == null || !skippedLower.Contains(o.BranchName.ToLower());

    /// <summary>Момент последней успешной загрузки заказов Linko по местному времени (как accepted_time в копии); загрузок не было — null.</summary>
    private async Task<DateTime?> OrdersLoadedAtAsync(CancellationToken ct)
    {
        var at = await db.LinkoSyncStates.AsNoTracking().Where(s => s.Entity == "orders").Select(s => s.LastSuccessAt).FirstOrDefaultAsync(ct);
        return at is { } moment ? moment.ToOffset(SecondarySales.CompanyOffset).DateTime : null;
    }

    /// <summary>
    /// Проданные заказы вторички этого месяца, принятые после отчётного дня — сегодня или с датой приёмки в будущем (окно —
    /// SecondarySales.AcceptedAfterReport): в факт попадут на следующий день после приёмки. У закрытого месяца окна нет — 0.
    /// </summary>
    private async Task<int> AcceptedInFutureAsync(DateOnly monthStart, DateOnly dataThrough, CancellationToken ct)
    {
        if (options.DateField != SaleDateField.Accepted || SecondarySales.AcceptedAfterReport(monthStart, dataThrough) is not { } window)
        {
            return 0;
        }

        var sold = options.SoldStatuses;
        var (from, to) = window;
        return await db.LinkoOrders
            .Where(SecondaryBranch(NotSecondaryLower))
            .CountAsync(o => sold.Contains(o.Status) && o.AcceptedDate >= from && o.AcceptedDate <= to, ct);
    }

    private async Task<MonthData> BuildAsync(int year, int month, PlanKind kind, DateOnly? lastData, SalesBuildTimer timer, CancellationToken ct)
    {
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var previousStart = monthStart.AddMonths(-1);

        var dataThrough = SecondarySales.DataThrough(monthStart, lastData);
        var salesEnd = dataThrough < monthStart ? monthEnd : dataThrough;

        // Сырые строки: заказы, реализованные с начала прошлого месяца, и заказы, созданные в месяце (для визитов);
        // возвраты с начала прошлого месяца. Правила применяет SecondarySales.
        var rawOrders = await RawOrdersAsync(previousStart, salesEnd, monthStart, salesEnd, ct);
        timer.Lap("заказы");
        var (rawReturns, returnHeaders) = await RawReturnsAsync(previousStart, salesEnd, ct);
        var missingAcceptance = await DeliveredWithoutAcceptanceAsync(monthStart.AddDays(-45), salesEnd, ct);
        timer.Lap("возвраты");

        // Точки-каналы (базар, сети) — во вторичке только закрытого месяца; прошлый месяц — в том же режиме, что текущий: иначе
        // «к прошлому месяцу» сравнивал бы вторичку с каналами и без них (а «Экспорт и опт» — без них и с ними).
        var today = SecondarySales.Today(DateTimeOffset.UtcNow);
        var channels = SecondarySales.ChannelsOn(monthStart, dataThrough, options, today);
        // Идущий месяц: «отдан» (у курьера) — ещё не продажа; приёмка позже загрузки заказов Linko — плановая (accepted_time Linko ставит
        // заранее: в копии от 04.12 22:14 были заказы с приёмкой 05–07.12) — тоже ещё не продажа. Закрытый месяц — как раньше.
        var openMonth = today >= monthStart && today <= monthEnd;
        var ordersLoadedAt = openMonth ? await OrdersLoadedAtAsync(ct) : null;
        var current = SecondarySales.Build(rawOrders, rawReturns, returnHeaders, monthStart, dataThrough, options, missingAcceptance, channels,
            openMonth, ordersLoadedAt);
        current = current with
        {
            Quality = current.Quality with { AcceptedInFuture = current.Quality.AcceptedInFuture + await AcceptedInFutureAsync(monthStart, dataThrough, ct) },
        };
        var previous = SecondarySales.Build(rawOrders, rawReturns, returnHeaders, previousStart, monthStart.AddDays(-1), options, channels: channels);
        var historyFrom = new[] { new DateOnly(year, 1, 1), monthStart.AddMonths(-3) }.Min();
        timer.Lap("вторичка");

        var visits = await db.LinkoVisits.AsNoTracking()
            .Where(v => v.Day >= monthStart && v.Day <= monthEnd && v.UserId != null && v.MarketId != null)
            .Select(v => new { v.Day, v.UserId, v.MarketId, v.Status, v.IsInPlan })
            .ToListAsync(ct);

        // Планы ТП из Linko (API планов, staff_balance): план ТП — его план по весу; по ним карточка ТП и команда региона.
        // Планом региона и республики они становятся, только если на месяц нет планов регионов выбранного вида (см. SalesPlans).
        // Год месяца и следующий месяц: для карточки «План на следующий месяц».
        var next = new DateOnly(year, month, 1).AddMonths(1);
        var staff = await db.SalesStaffPlans.AsNoTracking()
            .Where(p => p.Year == year || (p.Year == next.Year && p.Month == next.Month))
            .ToListAsync(ct);
        var staffIds = staff.Select(s => s.LinkoUserId).Distinct().ToList();
        var monthIndicators = staff.Where(s => s.Year == year && s.Month == month).Select(s => s.IndicatorId).Distinct().ToList();
        var indicatorLevels = (await db.SalesStaffIndicators.AsNoTracking()
                .Where(i => monthIndicators.Contains(i.Id))
                .Select(i => new { i.Id, i.Levels })
                .ToListAsync(ct))
            .ToDictionary(i => i.Id, i => KpiMath.ParseLevels(i.Levels));
        var excludedStaff = (await db.LinkoUsers.AsNoTracking()
                .Where(u => staffIds.Contains(u.Id))
                .Select(u => new { u.Id, u.JobName })
                .ToListAsync(ct))
            .Where(u => u.JobName is { } job && options.StaffPlanExcludeJobs.Any(x => job.Contains(x, StringComparison.OrdinalIgnoreCase)))
            .Select(u => u.Id)
            .ToHashSet();
        // СВР бывают и с должностью «Агент»: командный план у них — показатель «… Супер» (как их узнаёт «KPI»). Его план — не план ТП:
        // в план подразделения и в планы ТП он не складывается, в «Планах» — командным, в тот месяц, где у человека такой показатель.
        var supervisorMonths = staff.Where(s => KpiMath.IsSupervisorIndicator(s.IndicatorName)).Select(s => (s.LinkoUserId, s.Year, s.Month)).ToHashSet();
        bool TeamPlan(SalesStaffPlan s) => excludedStaff.Contains(s.LinkoUserId) || supervisorMonths.Contains((s.LinkoUserId, s.Year, s.Month));
        var teamStaff = excludedStaff.Concat(supervisorMonths.Where(x => x.Year == year && x.Month == month).Select(x => x.LinkoUserId)).ToHashSet();
        // Сумма, введённая в весовой показатель (KpiMath.IsSumInWeight), в план в кг не входит — она отдельно, для пометки под планом.
        var weightRows = staff.Where(s => s.PlanType == StaffPlanTypes.SalesWeight && !TeamPlan(s)).ToList();
        var weight = weightRows.Where(s => !KpiMath.IsSumInWeight(s.PlanType, s.PlanAmount)).ToList();
        var sumInWeight = weightRows
            .Where(s => s.Year == year && s.Month == month && KpiMath.IsSumInWeight(s.PlanType, s.PlanAmount))
            .Select(s => new SumInWeightPlan(s.LinkoUserId, s.IndicatorName, s.PlanAmount))
            .ToList();
        // План ТП за месяц — «Тотал», если он есть (Twizos и Могуль — его части), иначе сумма показателей (KpiMath.PlanParts).
        var yearAgentPlans = weight
            .Where(s => s.Year == year)
            .GroupBy(s => (AgentId: (long?)s.LinkoUserId, s.Month))
            .Select(g => new PlanRow(null, g.Key.AgentId, g.Key.Month, null, KpiMath.PlanParts(g, s => s.IndicatorName).Sum(s => s.PlanAmount)))
            .ToList();
        var agentPlans = yearAgentPlans.Where(p => p.Month == month).ToList();
        var nextPlans = weight
            .Where(s => s.Year == next.Year && s.Month == next.Month)
            .GroupBy(s => s.LinkoUserId)
            .Select(g => new PlanRow(null, g.Key, next.Month, null, KpiMath.PlanParts(g, s => s.IndicatorName).Sum(s => s.PlanAmount)))
            .ToList();

        // Справочник ТП — пользователи Linko с должностью ТП (Sales:SalesRepJobs); вакансия — «вакан» в имени («вакант», «Вакан …»;
        // Sales:VacancyMarkers) или ID 0. У Sales Base своё слово — «вакант» (Sales:FieldVacancyMarkers).
        timer.Lap("визиты и планы ТП");
        var users = await db.LinkoUsers.AsNoTracking().ToListAsync(ct);

        // Доставщики и т.п.: их «визиты» — доставки, в работу ТП они не входят.
        var nonSales = users
            .Where(u => u.JobName is { } job && options.NonSalesJobs.Any(x => job.Contains(x, StringComparison.OrdinalIgnoreCase)))
            .Select(u => u.Id)
            .ToHashSet();
        var targets = await db.SalesTargets.AsNoTracking().ToDictionaryAsync(t => t.Key, t => t.Value, ct);

        decimal Target(string k) => targets.TryGetValue(k, out var v) ? v : SalesTargetKeys.Defaults[k];

        var typeTree = await LinkoTypeTree.LoadAsync(db, ct);
        var linkoTypes = typeTree.Names;
        var categoryMap = SalesCategories.Build(options.Categories, typeTree);

        // План ТП по категориям — по названию весового показателя Linko; текущий и следующий месяц. «Тотал» включает Могуль и Twizos:
        // его строка — остаток на остальные категории, а не ещё один план поверх частей (SalesPlans.LinkoCategoryPlans).
        var categoryPlans = weight
            .Where(s => s.PlanAmount > 0 && ((s.Year == year && s.Month == month) || (s.Year == next.Year && s.Month == next.Month)))
            .GroupBy(s => (s.LinkoUserId, s.Year, s.Month))
            .SelectMany(g => SalesPlans.LinkoCategoryPlans(g.Key.LinkoUserId, g.Key.Year, g.Key.Month, g.Select(s => ((string?)s.IndicatorName, s.PlanAmount)),
                name => options.PlanCategoriesOf(name).Select(categoryMap.GroupByName).OfType<long>().Distinct().ToList()))
            .ToList();
        // План АКБ ТП из Linko (active_client_count) за месяц: без категории — АКБ ТП, с категорией — АКБ категории; командные планы СВР — не планы ТП.
        var akbPlans = SalesPlans.LinkoAkbPlans(
            staff.Where(s => s.Year == year && s.Month == month && s.PlanType == StaffPlanTypes.ActiveClients && !TeamPlan(s))
                .Select(s => (s.LinkoUserId, (string?)s.IndicatorName, s.PlanAmount)),
            name => options.PlanCategoriesOf(name).Select(categoryMap.GroupByName).OfType<long>().Distinct().ToList());
        var yearStart = new DateOnly(year, 1, 1);
        var akbHistoryTo = previousStart.AddDays(-1); // прошлый и текущий месяц считаются из строк продаж
        timer.Lap("справочники");
        IReadOnlyList<MonthlyAkb> akbHistory = yearStart <= akbHistoryTo
            ? await AkbHistoryAsync(yearStart, akbHistoryTo, categoryMap.Mapping, ct)
            : [];
        timer.Lap("АКБ прошлых месяцев");

        // Регионы — филиалы вторички: исключённые («Завод») в структуре не показываются, у них отдельный блок;
        // пропускаемых («К К Мерч») во вторичке нет совсем — ни региона, ни визитов в их точках.
        // Старые филиалы («Жиззах (эски)») считаются в текущем регионе с тем же названием.
        var ignoredBranchIds = await BranchIdsAsync("sales:ignored-branches", IgnoredLower, ct);
        var structure = await StructureAsync(ct);

        // План вторички — РОП или «Завод» из sales."RegionPlans" (год месяца и следующий месяц); на месяц без них — планы ТП из Linko.
        // Читаются оба вида: план — выбранного, а по обоим — какие планы на месяц вообще заведены (переключатель плана).
        // План «Завод», заданный итогами страны (sales."FactoryPlans"), раскладывается по регионам по плану РОП (SalesPlans.WithFactory).
        var regionPlans = await RegionPlansAsync(year, next, structure.RegionOf, ct);
        var plans = SalesPlans.Select(year, month, kind, regionPlans, structure.RegionOf, agentPlans);

        var markets = await db.LinkoMarkets.AsNoTracking()
            .Select(x => new MarketInfo(x.Id, x.Name, x.ResponsibleAgentId, x.BranchId))
            .ToDictionaryAsync(x => x.Id, ct);
        var ignoredMarkets = markets.Values.Where(m => m.BranchId is { } b && ignoredBranchIds.Contains(b)).Select(m => m.Id).ToHashSet();
        timer.Lap("структура и точки");

        // Текущий месяц в истории — по отчётный день, как плитка факта.
        var monthlyHistory = await HistoryAsync(historyFrom, dataThrough, ct);
        // Обычный ход месяца — по дневным продажам 12 закрытых месяцев до выбранного: прогноз и «должно быть к дате» (MonthCurve).
        var curve = MonthCurve.Fit(await DailyHistoryAsync(monthStart.AddMonths(-12), monthStart.AddDays(-1), ct));
        timer.Lap("факт по месяцам");
        var kpiRegions = await db.SalesAgentProfiles.AsNoTracking().Where(p => p.RegionId != null)
            .ToDictionaryAsync(p => p.LinkoUserId, p => p.RegionId!.Value, ct);
        var products = await db.LinkoProducts.AsNoTracking()
            .Select(p => new ProductInfo(p.Id, p.Name, p.Code, p.TypeId))
            .ToDictionaryAsync(p => p.Id, ct);
        timer.Lap("товары");
        var activeSkus = await ActiveSkusAsync(AssortmentWindow(monthStart, salesEnd), ct);
        timer.Lap("ассортимент");
        var marketAssignments = (await db.LinkoMarketUsers.AsNoTracking().Where(x => !x.IsDelete)
                .Select(x => new { x.UserId, x.MarketId }).ToListAsync(ct))
            .Select(x => (x.UserId, x.MarketId)).ToList();
        timer.Lap("закрепления точек");

        return new MonthData
        {
            Year = year,
            Month = month,
            DataThrough = dataThrough,
            Today = today,
            Current = current.Lines,
            Previous = previous.Lines,
            VisitOrders = SecondarySales.VisitOrders(rawOrders, monthStart, salesEnd, options),
            ExcludedCurrent = current.Excluded,
            InTransit = current.InTransit ?? [],
            ExcludedPrevious = previous.Excluded,
            OtherCurrency = current.OtherCurrency ?? [],
            ExcludedOtherCurrency = current.ExcludedOtherCurrency ?? [],
            Quality = current.Quality,
            Visits = visits.Where(v => !nonSales.Contains(v.UserId!.Value) && !ignoredMarkets.Contains(v.MarketId!.Value))
                .Select(v => new VisitRecord(v.Day, v.UserId!.Value, v.MarketId!.Value, ParseStatus(v.Status), v.IsInPlan)).ToList(),
            History = monthlyHistory,
            Plans = plans.Plans,
            YearRegionPlans = plans.YearRegionPlans,
            NextRegionPlans = plans.NextRegionPlans,
            AltRegionPlans = plans.AltPlans ?? [],
            AltSource = plans.AltSource,
            SelectedPlan = SalesPlans.SourceOf(kind),
            AvailablePlans = SalesPlans.Available(year, month, regionPlans, structure.RegionOf),
            PlanSource = plans.Source,
            YearAgentPlans = yearAgentPlans,
            CategoryPlans = categoryPlans,
            AkbPlans = akbPlans,
            NextMonth = (next.Year, next.Month),
            NextPlans = nextPlans,
            Indicators = staff
                .Where(s => s.Year == year && s.Month == month)
                .Select(s => new StaffIndicator(s.LinkoUserId, s.IndicatorId, CleanIndicatorName(s.IndicatorName), s.PlanType, s.PlanAmount, s.FactAmount,
                    s.SalesAmount, s.ReturnAmount, s.Level, s.SalaryAmount, s.BonusAmount, s.IndicatorName))
                .ToList(),
            IndicatorLevels = indicatorLevels,
            IndicatorsLoadedAt = staff.Where(s => s.Year == year && s.Month == month).Select(s => (DateTimeOffset?)s.LoadedAt).Max(),
            SumInWeight = sumInWeight,
            Curve = curve,
            RevenuePlans = staff
                .Where(s => s.Year == year && s.Month == month && s.PlanType == StaffPlanTypes.SalesSum && !TeamPlan(s))
                .GroupBy(s => s.LinkoUserId)
                .Select(g => new PlanRow(null, g.Key, month, null, KpiMath.PlanParts(g, s => s.IndicatorName).Sum(s => s.PlanAmount)))
                .ToList(),
            TeamPlanStaff = teamStaff,
            KpiRegions = kpiRegions,
            Agents = users.ToDictionary(u => u.Id, u => new AgentInfo(
                u.Id,
                u.DisplayName,
                u.IsActive,
                null,
                options.IsVacancy(u.Id, $"{u.DisplayName} {u.Username}"),
                // Без должности — агент, которого API пользователей Linko не отдаёт, заведён по визитам («Кибрай 1»): ТП, как в «Полевом контроле».
                u.JobName is null || options.SalesRepJobs.Any(j => string.Equals(j.Trim(), u.JobName.Trim(), StringComparison.OrdinalIgnoreCase)),
                u.JobName)),
            Regions = structure.Regions,
            BranchAliases = structure.BranchAliases,
            Directions = structure.Directions,
            Markets = markets,
            Categories = linkoTypes,
            CategoryMap = categoryMap,
            AkbHistory = akbHistory,
            Products = products,
            ActiveSkus = activeSkus,
            Top = TopProductSet.Of(options),
            Retired = RetiredProductSet.Of(options),
            MarketAssignments = marketAssignments,
            Targets = new SalesTargets(
                Target(SalesTargetKeys.VisitConversion),
                Target(SalesTargetKeys.RevenuePerOutlet),
                Target(SalesTargetKeys.AkbPerAgent),
                Target(SalesTargetKeys.CategoriesPerOutlet)),
            Thresholds = options.Flags,
            SalesRepJobs = options.SalesRepJobs,
            AkbChartHiddenCategories = options.AkbChartHiddenCategories,
        };
    }

    /// <summary>
    /// Строки заказов-кандидатов: реализованные в [saleFrom; saleTo] (по дате реализации) или созданные в
    /// [createdFrom; createdTo] (для сшивки с визитами). Статусы, филиалы и точные даты проверяет SecondarySales.
    /// </summary>
    private async Task<List<RawOrderLine>> RawOrdersAsync(DateOnly saleFrom, DateOnly saleTo, DateOnly createdFrom, DateOnly createdTo, CancellationToken ct)
    {
        var sold = options.SoldStatuses;
        var byAccepted = options.DateField == SaleDateField.Accepted;
        var byDelivery = options.DateField == SaleDateField.Delivery;

        return await (
                from l in db.LinkoOrderLines
                join o in db.LinkoOrders on l.OrderId equals o.Id
                join p in db.LinkoProducts on l.ProductId equals (long?)p.Id into pj
                from p in pj.DefaultIfEmpty()
                where sold.Contains(o.Status)
                      && ((byAccepted && o.AcceptedDate >= saleFrom && o.AcceptedDate <= saleTo)
                          || (byDelivery && (o.DeliveryDate ?? o.CreatedDate) >= saleFrom && (o.DeliveryDate ?? o.CreatedDate) <= saleTo)
                          || (!byAccepted && !byDelivery && o.CreatedDate >= saleFrom && o.CreatedDate <= saleTo)
                          || (o.CreatedDate >= createdFrom && o.CreatedDate <= createdTo))
                select new RawOrderLine(o.Id, o.Status, o.CreatedDate, o.DeliveryDate, o.AcceptedDate, o.BranchId, o.BranchName,
                    o.AgentId, o.MarketId, l.ProductId, p.TypeId, l.TotalWeight, l.TotalPrice, o.Currency, o.AcceptedAt))
            .AsNoTracking()
            .ToListAsync(ct);
    }

    /// <summary>Строки возвратов (вес и сумма по строкам) и шапки для контроля качества.</summary>
    private async Task<(List<RawReturnLine> Lines, List<RawReturnHeader> Headers)> RawReturnsAsync(DateOnly start, DateOnly end, CancellationToken ct)
    {
        var returned = options.ReturnStatuses;

        var lines = await (
                from l in db.LinkoOrderReturnLines
                join r in db.LinkoOrderReturns on l.ReturnId equals r.Id
                join p in db.LinkoProducts on l.ProductId equals (long?)p.Id into pj
                from p in pj.DefaultIfEmpty()
                where returned.Contains(r.Status) && r.CreatedDate >= start && r.CreatedDate <= end
                select new RawReturnLine(r.Id, r.Status, r.CreatedDate, r.BranchId, r.BranchName, r.AgentId, r.MarketId,
                    l.ProductId, p.TypeId, l.TotalWeight, l.Price * l.Amount))
            .AsNoTracking()
            .ToListAsync(ct);

        var headers = await db.LinkoOrderReturns.AsNoTracking()
            .Where(r => returned.Contains(r.Status) && r.CreatedDate >= start && r.CreatedDate <= end)
            .Select(r => new RawReturnHeader(r.Id, r.Status, r.CreatedDate, r.BranchName, r.TotalWeight,
                r.Lines.Count, r.Lines.Sum(x => x.TotalWeight)))
            .ToListAsync(ct);

        return (lines, headers);
    }

    /// <summary>
    /// Проданные заказы вторички без даты приёмки, созданные в окне: признак неполной загрузки (копия старше поля accepted_time).
    /// Без «Завода» и «К К Мерч», как остальные выборки вторички. При дате реализации не по приёмке не считается.
    /// </summary>
    private async Task<int> DeliveredWithoutAcceptanceAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (options.DateField != SaleDateField.Accepted)
        {
            return 0;
        }

        var sold = options.SoldStatuses;
        return await db.LinkoOrders
            .Where(SecondaryBranch(NotSecondaryLower))
            .CountAsync(o => sold.Contains(o.Status) && o.AcceptedDate == null && o.CreatedDate >= from && o.CreatedDate <= to, ct);
    }

    /// <summary>Филиалы с этими названиями (в нижнем регистре) — по названию филиала в заказах.</summary>
    /// <summary>
    /// Планы регионов РОП и «Завод» за год и следующий месяц (next) вместе с планом «Завод», разложенным из итогов страны. Раскладке нужен
    /// план РОП прошлых месяцев (пока РОП месяца не заведён): поэтому РОП читается и за прошлый год — для января.
    /// </summary>
    private async Task<IReadOnlyList<RegionPlanRow>> RegionPlansAsync(int year, DateOnly next, Func<Guid, Guid?> regionOf, CancellationToken ct)
    {
        var rows = await db.SalesRegionPlans.AsNoTracking()
            .Where(p => (p.Kind == PlanKind.Rop || p.Kind == PlanKind.Factory)
                        && (p.Year == year || (p.Year == next.Year && p.Month == next.Month) || (p.Kind == PlanKind.Rop && p.Year == year - 1 && p.Month == 12)))
            .Select(p => new RegionPlanRow(p.RegionId, p.Kind, p.Year, p.Month, p.CategoryId, p.PlanKg))
            .ToListAsync(ct);
        var totals = await db.SalesFactoryPlans.AsNoTracking()
            .Where(p => p.Year == year || (p.Year == next.Year && p.Month == next.Month))
            .Select(p => new FactoryTotalRow(p.Year, p.Month, p.CategoryId, p.PlanKg))
            .ToListAsync(ct);
        var regionRows = SalesPlans.WithFactory(rows, totals, regionOf);

        // План каналов («Сети», «Урикзор»; sales."ChannelPlans") — после раскладки «Завода» (каналы её не меняют) и только за закрытые месяцы,
        // как факт канала (SecondarySales.ChannelsOn): в идущем месяце план без факта занизил бы выполнение. И только к месяцам, где есть
        // планы регионов того же вида: один план канала не переводит месяц с планов ТП Linko на планы регионов.
        var today = SecondarySales.Today(DateTimeOffset.UtcNow);
        var withRegions = regionRows.Select(p => (p.Kind, p.Year, p.Month)).ToHashSet();
        var channelRows = (await db.SalesChannelPlans.AsNoTracking()
                .Where(p => (p.Kind == PlanKind.Rop || p.Kind == PlanKind.Factory) && (p.Year == year || (p.Year == next.Year && p.Month == next.Month)))
                .Select(p => new RegionPlanRow(p.ChannelId, p.Kind, p.Year, p.Month, p.CategoryId, p.PlanKg))
                .ToListAsync(ct))
            .Where(p => withRegions.Contains((p.Kind, p.Year, p.Month)) && new DateOnly(p.Year, p.Month, 1).AddMonths(1).AddDays(-1) < today)
            .ToList();
        return channelRows.Count == 0 ? regionRows : [.. regionRows, .. channelRows];
    }

    /// <summary>Оргструктура — данные OneBase («Настройки продаж»): направления (РМ, каналы), у региона — направление, СВР и дилер; в Linko их нет.</summary>
    private async Task<SalesStructureData> StructureAsync(CancellationToken ct)
    {
        var excludedBranchIds = await BranchIdsAsync("sales:excluded-branches", ExcludedLower, ct);
        var ignoredBranchIds = await BranchIdsAsync("sales:ignored-branches", IgnoredLower, ct);
        return SalesStructure.Build(
            await db.SalesDirections.AsNoTracking().ToListAsync(ct),
            await db.SalesRegions.AsNoTracking().ToListAsync(ct),
            excludedBranchIds.Concat(ignoredBranchIds).ToHashSet(),
            options.OldBranchSuffix,
            options.ChannelRegions); // регионы-каналы (базар, сети): их строки — только в закрытом месяце (SecondarySales.ChannelsOn)
    }

    /// <summary>
    /// План «Завод» месяца для «Настроек продаж»: итоги страны, план РОП месяца и раскладка по регионам вторички (или признак, что план
    /// «Завод» на месяц заведён по регионам и итоги не используются).
    /// </summary>
    public async Task<FactoryPlanView> FactoryPlanAsync(int year, int month, CancellationToken ct = default)
    {
        var structure = await StructureAsync(ct);
        var rows = await db.SalesRegionPlans.AsNoTracking()
            .Where(p => (p.Kind == PlanKind.Rop || p.Kind == PlanKind.Factory) && (p.Year == year || (p.Year == year - 1 && p.Month == 12)))
            .Select(p => new RegionPlanRow(p.RegionId, p.Kind, p.Year, p.Month, p.CategoryId, p.PlanKg))
            .ToListAsync(ct);
        var totals = await db.SalesFactoryPlans.AsNoTracking()
            .Where(p => p.Year == year && p.Month == month)
            .Select(p => new FactoryTotalRow(p.Year, p.Month, p.CategoryId, p.PlanKg))
            .ToListAsync(ct);
        var cascade = SalesPlans.Cascade(year, month, totals, rows, structure.RegionOf);
        return FactoryPlanView.Of(cascade, totals, rows, structure);
    }

    private async Task<HashSet<long>> BranchIdsAsync(string key, string[] names, CancellationToken ct) =>
        await Cached(key, async () =>
        {
            var ids = await db.LinkoOrders
                .Where(o => o.BranchId != null && o.BranchName != null && names.Contains(o.BranchName.ToLower()))
                .Select(o => o.BranchId!.Value)
                .Distinct()
                .ToListAsync(ct);
            return ids.ToHashSet();
        });

    /// <summary>
    /// АКБ давних месяцев (from — первое число, to — последний день месяца) — тяжёлый агрегат по всем строкам. Эти месяцы почти
    /// не меняются, поэтому кэш живёт дольше и не сбрасывается обычной синхронизацией (только полной загрузкой, сверкой или
    /// изменением давнего месяца). Строки месяца не зависят от остальных месяцев периода — кэш помесячный: соседние месяцы и
    /// «Динамика продаж» берут уже посчитанные месяцы, а в БД считается только недостающий отрезок. Одновременно агрегат считает
    /// одна сборка: вторая ждёт и берёт месяцы из кэша.
    /// </summary>
    private async Task<IReadOnlyList<MonthlyAkb>> AkbHistoryAsync(DateOnly from, DateOnly to, IReadOnlyDictionary<long, long> groups, CancellationToken ct)
    {
        var merged = groups.Where(g => g.Key != g.Value).OrderBy(g => g.Key).ToDictionary();
        var rules = $"{options.DateField}:{string.Join(",", options.SoldStatuses)}:{string.Join(",", NotSecondaryLower)}:" +
                    $"{string.Join(",", merged.Select(g => $"{g.Key}>{g.Value}"))}";
        var months = new List<DateOnly>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
        {
            months.Add(m);
        }

        string Key(DateOnly month) => $"sales:akb:v5:{month:yyyy-MM}:{rules}";

        // Снимок: месяц, взятый из кэша, остаётся в ответе, даже если запись тем временем вытеснят.
        var found = new Dictionary<DateOnly, IReadOnlyList<MonthlyAkb>>();

        void Collect()
        {
            foreach (var m in months.Where(m => !found.ContainsKey(m)))
            {
                if (cache.TryGetValue(Key(m), out IReadOnlyList<MonthlyAkb>? rows) && rows is not null)
                {
                    found[m] = rows;
                }
            }
        }

        IReadOnlyList<MonthlyAkb> Result() => months.SelectMany(m => found[m]).ToList();

        Collect();
        if (found.Count == months.Count)
        {
            return Result();
        }

        await builds.HistoryGate.WaitAsync(ct);
        try
        {
            Collect(); // пока ждали, недостающие месяцы могла посчитать другая сборка
            var missing = months.Where(m => !found.ContainsKey(m)).ToList();
            if (missing.Count > 0)
            {
                var token = signal.HistoryToken; // до чтения: если давние месяцы сбросят во время расчёта, результат сразу устареет
                var first = missing[0];
                var last = missing[^1];
                var byMonth = (await history.AkbByMonthAsync(first, last.AddMonths(1).AddDays(-1), merged, ct)).ToLookup(r => new DateOnly(r.Year, r.Month, 1));
                var entry = new MemoryCacheEntryOptions().SetAbsoluteExpiration(HistoryCacheTtl).AddExpirationToken(token);
                foreach (var m in months.Where(m => m >= first && m <= last))
                {
                    found[m] = byMonth[m].ToList();
                    if (!token.HasChanged)
                    {
                        cache.Set(Key(m), found[m], entry);
                    }
                }
            }

            return Result();
        }
        finally
        {
            builds.HistoryGate.Release();
        }
    }

    /// <summary>
    /// Окно ассортимента («из M SKU»): с 1 января года выбранного месяца по его конец — salesEnd (у идущего месяца — отчётный день).
    /// Не полгода назад и не будущие месяцы: SKU, впервые проданный после выбранного месяца, в его знаменатель не входит.
    /// </summary>
    public static (DateOnly From, DateOnly To) AssortmentWindow(DateOnly monthStart, DateOnly salesEnd) => (new DateOnly(monthStart.Year, 1, 1), salesEnd);

    /// <summary>
    /// Ассортимент — знаменатель «продаётся N из M SKU»: SKU с продажами во вторичке за окно (проданные статусы, по дате реализации,
    /// без «Завода» и пропускаемых филиалов). Каталог Linko целиком сюда не входит; SKU, которые продавал только «Завод», — тоже.
    /// </summary>
    private async Task<HashSet<long>> ActiveSkusAsync((DateOnly From, DateOnly To) window, CancellationToken ct)
    {
        var (start, end) = window;
        var sold = options.SoldStatuses;
        var skipped = NotSecondaryLower;
        var ids = await (
                from l in db.LinkoOrderLines
                join o in Dated() on l.OrderId equals o.Id
                where sold.Contains(o.Status) && o.Date >= start && o.Date <= end && l.ProductId != null
                      && (o.BranchName == null || !skipped.Contains(o.BranchName.ToLower()))
                select l.ProductId!.Value)
            .Distinct()
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    /// <summary>
    /// Факт кг по месяцам в разрезе агента и филиала — по правилам факта месяца: строки проданных заказов по дате реализации
    /// (вес строк, а не шапки заказа) минус возвраты по строкам (по дате возврата), без исключённых и пропускаемых филиалов.
    /// </summary>
    /// <summary>
    /// Продажи вторички по дням, кг, — для обычного хода месяца (MonthCurve): дата, проданные статусы и филиалы вне вторички — как в
    /// помесячной истории (HistoryAsync). Возвраты не вычитаются: ход месяца — это когда продают, а возвраты малы и идут своим ходом.
    /// </summary>
    private async Task<List<(DateOnly Day, decimal Kg)>> DailyHistoryAsync(DateOnly start, DateOnly end, CancellationToken ct)
    {
        var sold = options.SoldStatuses;
        var skipped = NotSecondaryLower;
        var rows = await (
                from l in db.LinkoOrderLines
                join o in Dated() on l.OrderId equals o.Id
                where sold.Contains(o.Status) && o.Date >= start && o.Date <= end && (o.BranchName == null || !skipped.Contains(o.BranchName.ToLower()))
                group l by o.Date!.Value into g
                select new { Day = g.Key, Kg = g.Sum(x => x.TotalWeight) })
            .ToListAsync(ct);
        return rows.Select(r => (r.Day, r.Kg)).ToList();
    }

    private async Task<List<MonthlyFact>> HistoryAsync(DateOnly start, DateOnly end, CancellationToken ct)
    {
        var sold = options.SoldStatuses;
        var returned = options.ReturnStatuses;
        var skipped = NotSecondaryLower;

        var sales = await (
                from l in db.LinkoOrderLines
                join o in Dated() on l.OrderId equals o.Id
                where sold.Contains(o.Status) && o.Date >= start && o.Date <= end && (o.BranchName == null || !skipped.Contains(o.BranchName.ToLower()))
                group l by new { o.Date!.Value.Year, o.Date!.Value.Month, o.AgentId, o.BranchId } into g
                select new MonthlyFact(g.Key.Year, g.Key.Month, g.Key.AgentId, g.Key.BranchId, g.Sum(x => x.TotalWeight), g.Sum(x => x.TotalPrice)))
            .ToListAsync(ct);

        var returns = await (
                from l in db.LinkoOrderReturnLines
                join r in db.LinkoOrderReturns on l.ReturnId equals r.Id
                where returned.Contains(r.Status) && r.CreatedDate >= start && r.CreatedDate <= end
                      && (r.BranchName == null || !skipped.Contains(r.BranchName.ToLower()))
                group l by new { r.CreatedDate.Year, r.CreatedDate.Month, r.AgentId, r.BranchId } into g
                select new MonthlyFact(g.Key.Year, g.Key.Month, g.Key.AgentId, g.Key.BranchId, -g.Sum(x => x.TotalWeight), -g.Sum(x => x.Price * x.Amount)))
            .ToListAsync(ct);

        return sales.Concat(returns).Concat(await ChannelHistoryAsync(start, end, ct)).ToList();
    }

    /// <summary>
    /// Помесячный факт точек-каналов (Sales:ChannelRegions) из филиалов первички — только за закрытые месяцы (как SecondarySales.Build)
    /// не раньше первого месяца канала (Since), в виртуальном филиале своего региона-канала.
    /// </summary>
    private async Task<List<MonthlyFact>> ChannelHistoryAsync(DateOnly start, DateOnly end, CancellationToken ct)
    {
        var closedThrough = SecondarySales.ClosedThrough(DateTimeOffset.UtcNow);
        var to = end < closedThrough ? end : closedThrough;
        var markets = options.ChannelRegions.SelectMany(c => c.Markets).Distinct().ToArray();
        if (markets.Length == 0 || to < start)
        {
            return [];
        }

        var sold = options.SoldStatuses;
        var returned = options.ReturnStatuses;
        var branches = options.PrimaryOrderBranches.Select(b => b.Trim().ToLowerInvariant()).ToArray();

        var sales = await (
                from l in db.LinkoOrderLines
                join o in Dated() on l.OrderId equals o.Id
                where sold.Contains(o.Status) && o.Date >= start && o.Date <= to && o.MarketId != null && markets.Contains(o.MarketId.Value)
                      && o.BranchName != null && branches.Contains(o.BranchName.ToLower())
                group l by new { o.Date!.Value.Year, o.Date!.Value.Month, o.AgentId, o.MarketId } into g
                select new { g.Key.Year, g.Key.Month, g.Key.AgentId, g.Key.MarketId, Kg = g.Sum(x => x.TotalWeight) })
            .ToListAsync(ct);

        var returns = await (
                from l in db.LinkoOrderReturnLines
                join r in db.LinkoOrderReturns on l.ReturnId equals r.Id
                where returned.Contains(r.Status) && r.CreatedDate >= start && r.CreatedDate <= to && r.MarketId != null
                      && markets.Contains(r.MarketId.Value) && r.BranchName != null && branches.Contains(r.BranchName.ToLower())
                group l by new { r.CreatedDate.Year, r.CreatedDate.Month, r.AgentId, r.MarketId } into g
                select new { g.Key.Year, g.Key.Month, g.Key.AgentId, g.Key.MarketId, Kg = -g.Sum(x => x.TotalWeight) })
            .ToListAsync(ct);

        return sales.Concat(returns)
            .Select(x => (Row: x, Channel: options.ChannelOf(x.MarketId)!.Value))
            .Where(x => x.Channel.Since is not { } since || new DateOnly(x.Row.Year, x.Row.Month, 1) >= since) // канал с первого своего месяца
            .Select(x => new MonthlyFact(x.Row.Year, x.Row.Month, x.Row.AgentId, x.Channel.BranchId, x.Row.Kg))
            .ToList();
    }

    private static readonly System.Text.RegularExpressions.Regex MonthPrefix = new(
        "^(январь|февраль|март|апрель|май|июнь|июль|август|сентябрь|октябрь|ноябрь|декабрь)\\s+",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>«Сентябрь Кекс Коканд / Бекобод» → «Кекс Коканд / Бекобод»: месяц и так выбран в фильтре.</summary>
    internal static string CleanIndicatorName(string name) => MonthPrefix.Replace(name.Trim(), string.Empty);

    private static VisitStatus ParseStatus(string status) => status switch
    {
        "done" => VisitStatus.Done,
        "pending" => VisitStatus.Pending,
        _ => VisitStatus.Undone,
    };
}
