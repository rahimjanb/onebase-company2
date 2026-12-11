namespace OneBase.Application.Sales.Metrics;

// Результаты расчёта — отдаются API как есть. Доли — от 0 до 1; null — «нет данных» (в UI «—»).

/// <summary>
/// Период отчёта. DataThrough — отчётный день (последний день с данными, может быть сегодняшним — тогда он неполный); Closed — месяц закрыт:
/// данные за все дни и месяц кончился (Today — сегодня по местному времени; null — по данным), прогноза нет, чип «данные по» не нужен.
/// Plan — вид плана, по которому посчитан ответ (rop / factory); AvailablePlans — какие планы регионов заведены на этот месяц (подмножество
/// rop, factory): переключатель плана не предлагает остальные, а без выбранного вида план подразделений — из Linko (KpiTiles.PlanSource).
/// </summary>
public sealed record PeriodInfo(
    int Year,
    int Month,
    DateOnly DataThrough,
    int WorkedDays,
    int DaysInMonth,
    DateOnly PreviousCutoff,
    string Plan,
    IReadOnlyList<string> AvailablePlans,
    DateOnly? Today = null,
    decimal? ElapsedDays = null)
{
    public bool Closed => WorkedDays >= DaysInMonth && (Today is not { } today || new DateOnly(Year, Month, 1).AddMonths(1) <= today);
}

/// <summary>
/// Показатель против цели. Forecast — прогноз на конец идущего месяца у накопительных показателей (АКБ на агента, выручка на ТТ): тогда
/// Ratio и Level — по прогнозу, а не по значению на сегодня (1-го числа «3% от цели» — не отставание, а начало месяца).
/// </summary>
public sealed record TargetValue(decimal? Value, decimal Target, decimal? Ratio, TargetLevel? Level, decimal? Forecast = null)
{
    public static TargetValue Of(decimal? value, decimal target) =>
        new(value, target, value is null ? null : SalesMath.Ratio(value.Value, target), SalesMath.TargetLevelOf(value, target));

    /// <summary>Накопительный показатель: в идущем месяце с целью сравнивается прогноз (прогноза нет — нет и сравнения), в закрытом — значение.</summary>
    public static TargetValue Projected(decimal? value, decimal? forecast, decimal target, bool running) =>
        running
            ? new(value, target, forecast is { } f ? SalesMath.Ratio(f, target) : null, SalesMath.TargetLevelOf(forecast, target), forecast)
            : Of(value, target);
}

/// <summary>
/// Откуда план подразделений (регион, РМ, республика): rop — план РОП, factory — план «Завод» (планы регионов × категорий из
/// sales."RegionPlans", переключатель plan=rop|factory); linko — планов регионов выбранного вида на месяц нет, план — сумма планов ТП
/// из Linko (staff_balance). План ТП (карточка агента, команда региона) — всегда из Linko.
/// </summary>
public static class PlanSources
{
    public const string Rop = "rop";
    public const string Factory = "factory";
    public const string Linko = "linko";
}

/// <summary>
/// Плитки KPI. Прогнозы — null на закрытом месяце. Визиты, визиты без заказа и конверсия — по ТП подразделения (команда с вакансиями):
/// конверсия = заказы ТП, принятые в месяце ÷ их выполненные визиты (как «Полевой контроль», 03.12.2026), без заказа = визиты − заказы без минуса
/// (ноль — по каждому региону). Выручка на ТТ и АКБ на агента в идущем
/// месяце сравниваются с целью по прогнозу на конец месяца (TargetValue.Projected). VisitsOutsideTeam — выполненные
/// визиты остальных (операторы, супервайзеры, пользователи вне справочника): в конверсию не входят, но и не теряются.
/// ActiveAgents — ТП месяца без вакансий (продажи, визиты или план) — знаменатель «АКБ на агента». PlanSource — откуда план (PlanSources):
/// у плана РОП и «Завод» выполнение = весь факт подразделения (регион без своего плана добавляет факт, но не план) ÷ сумма планов регионов,
/// у планов ТП из Linko — факт ТП с планом ÷ их план. ExecutionLevel — цвет выполнения (SalesMath.ExecutionLevelOf).
/// </summary>
public sealed record KpiTiles(
    decimal FactKg,
    decimal? PlanKg,
    decimal? Execution,
    decimal? ForecastKg,
    decimal? ForecastExecution,
    decimal Revenue,
    int Akb,
    TargetValue Conversion,
    TargetValue RevenuePerOutlet,
    TargetValue AkbPerAgent,
    int VisitsWithoutOrder,
    int VisitsDone,
    int ActiveAgents,
    RevenuePlanTile? RevenuePlan = null,
    decimal? PlanFactKg = null,
    decimal? PlanForecastKg = null,
    int PlanAgents = 0,
    int VisitsOutsideTeam = 0,
    string PlanSource = PlanSources.Linko,
    TargetLevel? ExecutionLevel = null,
    AltPlanTile? AltPlan = null,
    PlanPace? Pace = null,
    AkbPlanTile? AkbPlan = null,
    SumInWeightNote? SumInWeight = null);

/// <summary>
/// В весовые показатели Linko у ТП охвата введена сумма (KpiMath.IsSumInWeight) — в план в кг они не вошли: сколько ТП, какие показатели
/// («Тотал» первым) и наибольшее значение — для пометки под планом, чтобы план исправили в Linko.
/// </summary>
public sealed record SumInWeightNote(int Agents, IReadOnlyList<string> Indicators, decimal MaxPlan);

/// <summary>
/// План АКБ из Linko — показатель АКБ (active_client_count) ТП без категории в названии. Plan — сумма планов АКБ ТП охвата, Fact — АКБ
/// (точки с чистой покупкой больше нуля) по продажам этих ТП в охвате, Execution = Fact ÷ Plan. Forecast — прогноз АКБ на конец идущего
/// месяца (так же, как у «АКБ на агента»: по росту АКБ в прошлом месяце), у закрытого — null. Agents — ТП с планом АКБ, AllAgents — ТП
/// охвата. Level — цвет: в идущем месяце по прогнозу, в закрытом — по выполнению. Пока план есть, «АКБ на агента» не сравнивается с целью.
/// </summary>
public sealed record AkbPlanTile(decimal Plan, int Fact, decimal? Execution, decimal? Forecast, decimal? ForecastExecution, int Agents, int AllAgents,
    TargetLevel? Level);

/// <summary>
/// Темп месяца (SalesMath.Pace): Expected — где должно быть выполнение к отчётному дню (доля плана), PaceKg — текущий темп, кг в день,
/// RequiredKg — сколько нужно в день до плана (null — плана нет, выполнен, месяц закрыт). Факт — тот же, что у выполнения (факт в плане),
/// без плана — весь факт. Level — цвет «Выполнения плана» на «Вторичке»: в идущем месяце — по прогнозу с учётом дня месяца
/// (ForecastLevelOf с долей месяца и погрешностью; в начале месяца — null), в закрытом — по выполнению (ExecutionLevelOf); без плана — null.
/// Expected в идущем месяце — по обычному ходу месяца (MonthCurve), а не по прошедшим дням. Band — погрешность прогноза (±доля), Stage —
/// этап месяца (MonthStages: начало 1–10, середина 11–20, конец с 21-го), Early — начало месяца, судить рано (MonthCurve.EarlyShare),
/// CurveMonths — по скольким закрытым месяцам построен ход месяца (0 — линейно: истории мало). У закрытого месяца — null, null, false.
/// </summary>
public sealed record PlanPace(decimal? Expected, decimal? PaceKg, decimal? RequiredKg, TargetLevel? Level = null, decimal? Band = null,
    string? Stage = null, bool Early = false, int CurveMonths = 0);

/// <summary>
/// Второй план регионов рядом с выбранным (РОП при «Заводе» и наоборот), как в «Полевом контроле»: «план РОП: 82,4% из 400 000 кг». План —
/// сумма планов регионов охвата этого вида, выполнение — весь факт охвата к нему (регион без своего плана добавляет факт, но не план).
/// </summary>
public sealed record AltPlanTile(string Source, decimal PlanKg, decimal? Execution);

/// <summary>
/// План по выручке: только агенты, у которых он есть в Linko (sales_sum).
/// Fact — наша выручка этих же агентов, поэтому выполнение не завышается продажами агентов без плана.
/// </summary>
public sealed record RevenuePlanTile(decimal Plan, decimal Fact, decimal? Execution, decimal? Forecast, decimal? ForecastExecution, int Agents,
    TargetLevel? ExecutionLevel = null);

public sealed record FlagCounts(int Critical, int Risk);

/// <summary>Строка/карточка подразделения: республика, направление (РМ) или регион. Уровни цвета выполнения и прогноза — с сервера.</summary>
public sealed record UnitRow(
    string Id,
    string Name,
    string? Subtitle,
    decimal? PlanKg,
    decimal FactKg,
    decimal? Execution,
    decimal? ForecastKg,
    decimal? ForecastExecution,
    decimal Revenue,
    int Akb,
    decimal? Strike,
    int VisitsWithoutOrder,
    int Agents,
    int RegionCount,
    IReadOnlyList<string> RegionNames,
    FlagCounts Flags,
    decimal? PlanFactKg = null,
    string Kind = UnitKinds.Region,
    TargetLevel? ExecutionLevel = null,
    TargetLevel? ForecastExecutionLevel = null,
    bool IsChannel = false, // направление-канал (Sales:ChannelRegions — «Базар», «КА»): не РМ, в блоке «Региональные менеджеры» не показывается
    AkbPlanTile? AkbPlan = null, // план АКБ из Linko — сумма планов АКБ ТП (KpiTiles.AkbPlan)
    decimal? InTransitKg = null) // «У курьера, кг»: заказы «отдан» идущего месяца в области (в факт не вошли); у закрытого месяца — null
{
    /// <summary>
    /// В строке есть что показать: план, продажи, точки, ТП или визиты. Строки из одних нулей (регион-канал в идущем месяце — его продажи
    /// считаются по закрытому месяцу; филиал без продаж и ТП) в списках регионов не показываются.
    /// </summary>
    public bool HasData => PlanKg is > 0 || FactKg != 0 || Revenue != 0 || Akb > 0 || Agents > 0 || VisitsWithoutOrder > 0;
}

/// <summary>План региона на месяц и факт, с которым его сравнивают «Продажи» (PlanScope), и откуда план.</summary>
public sealed record RegionPlanFact(Guid RegionId, decimal? PlanKg, decimal PlanFactKg, string PlanSource);

public static class UnitKinds
{
    public const string Republic = "republic";
    public const string Direction = "direction";
    public const string Region = "region";
}

public sealed record UnassignedFact(decimal Kg, decimal? Share);

/// <summary>
/// Строка календаря визитов (DOC-rules §9.1): ТП, регион или итог. Заказы — принятые в выбранные дни (те же, что дали факт); «с визита
/// по маршруту» / «вне маршрута» — в день ввода заказа в этот магазин был выполненный визит по плану / без плана (любого ТП),
/// OrdersNoVisit — заказы без такого визита. NotVisited = max(0, план − по маршруту) и PlanShare = по маршруту ÷ план — по итогам самой
/// строки (у региона и республики — по их суммам, а не сумме недоборов ТП); PlanShareLevel — цвет (SalesMath.ExecutionLevelOf).
/// VisitsOutsideTeam — выполненные визиты не ТП подразделения (операторы, супервайзеры): в строки не входят, но и не теряются.
/// </summary>
public sealed record VisitCalendarRow(
    string Id,
    string Name,
    string? Subtitle,
    int Plan,
    int DoneInPlan,
    int DoneOffPlan,
    int DoneAll,
    int OrdersInPlan,
    decimal OrdersInPlanSum,
    int OrdersOffPlan,
    decimal OrdersOffPlanSum,
    int OrdersTotal,
    decimal OrdersTotalSum,
    int NotVisited,
    decimal? PlanShare,
    IReadOnlyList<VisitCalendarRow> Children,
    int OrdersNoVisit = 0,
    int VisitsOutsideTeam = 0,
    TargetLevel? PlanShareLevel = null);

public sealed record SameDaysRow(
    string Id,
    string Name,
    string? Subtitle,
    decimal KgBefore,
    decimal KgNow,
    decimal? KgDelta,
    decimal SumBefore,
    decimal SumNow,
    decimal? SumDelta,
    int AkbNow,
    decimal? AkbDelta);

/// <summary>Молчащая точка «Ещё не купили»: что брала в прошлом месяце. Agent и Items — только в раскрытии (SilentStoresView).</summary>
public sealed record SilentMarket(
    long MarketId,
    string Name,
    decimal PrevKg,
    decimal PrevRevenue,
    int Sku,
    string? Agent = null,
    IReadOnlyList<BoughtItem>? Items = null);

/// <summary>«Что брал»: товар молчащей точки в прошлом месяце — кг и сумма; название — в SilentStoresView.Products.</summary>
public sealed record BoughtItem(long ProductId, decimal Kg, decimal Revenue);

/// <summary>
/// «Ещё не купили» — магазины региона (раскрытие строки региона или ТП): Base и Silent — как в строке региона (или ТП), Markets — молчащие
/// точки с ТП (кто продал точке больше всех в прошлом месяце) и «что брал» (первые товары по кг; всего товаров — Sku); Products — названия
/// товаров из «что брал» (одно на товар, а не в каждой точке). Truncated — показаны только крупнейшие точки (SalesAnalytics.SilentStoresTop).
/// </summary>
public sealed record SilentStoresView(
    string RegionId,
    string Region,
    long? AgentId,
    int Base,
    int Silent,
    IReadOnlyList<SilentMarket> Markets,
    IReadOnlyDictionary<long, string> Products,
    bool Truncated);

public sealed record NewMarket(long MarketId, string Name, decimal Kg, decimal Revenue);

/// <summary>
/// «Ещё не купили»: база — ТТ прошлого месяца, молчат — те, что в этом ещё не купили. NoData — в регионе в этом месяце нет ни одной
/// покупки (почти всегда дыра в данных, а не разом замолчавшая база): доли нет. У строки итога NoData — нет данных хотя бы у одной строки.
/// </summary>
public sealed record NotBoughtRow(
    string Id,
    string Name,
    string? Subtitle,
    int Base,
    int Silent,
    decimal? Share,
    decimal SilentPrevRevenue,
    int New,
    IReadOnlyList<SilentMarket> SilentMarkets,
    bool NoData = false);

/// <summary>Уровень 0: старт раздела.</summary>
public sealed record OverviewView(PeriodInfo Period, KpiTiles Kpi, int ActiveAgents, FlagCounts Flags, int Vacancies, UnitRow Republic, ExcludedSummary? Excluded = null);

/// <summary>
/// Уровни 1 и 2: республика и направление (РМ). VisitCalendarTotal — итог календаря визитов по строкам регионов (с сервера);
/// Calendar — календарь месяца по регионам (те же меры, что у календаря по ТП региона: metric и category в запросе).
/// </summary>
public sealed record GroupView(
    PeriodInfo Period,
    string Name,
    string? Subtitle,
    KpiTiles Kpi,
    UnassignedFact Unassigned,
    IReadOnlyList<UnitRow> Cards,
    IReadOnlyList<UnitRow> Regions,
    IReadOnlyList<VisitCalendarRow> VisitCalendar,
    IReadOnlyList<SameDaysRow> SameDays,
    IReadOnlyList<NotBoughtRow> NotBought,
    IReadOnlyList<CategoryCard> CategoryCards,
    AkbByMonth AkbMonths,
    DataQualityView Quality,
    ExcludedSummary? Excluded,
    IReadOnlyList<CategoryPlanFact> CategoryPlans,
    NextMonthPlan? NextMonth,
    NotBoughtRow NotBoughtTotal,
    CategoryPlanFact? CategoryPlanTotal,
    VisitCalendarRow? VisitCalendarTotal = null,
    MonthCalendar? Calendar = null,
    CategoryRest? CategoryRest = null);

/// <summary>
/// Плитка «Прочее / Сети» рядом с карточками категорий: факт охвата, которого нет в карточках, — регионы-каналы и товары вне категорий
/// отчёта (Parts — из чего складывается, кг). Карточки + эта плитка = итог охвата, как в «Полевом контроле».
/// </summary>
public sealed record CategoryRest(decimal FactKg, decimal Revenue, IReadOnlyList<CategoryRestPart> Parts);

public sealed record CategoryRestPart(string Name, decimal Kg);

/// <summary>Тип товара Linko вне категорий отчёта (импорт, бонус, оборудование): не пропадает, а показывается отдельно.</summary>
public sealed record UncategorizedType(string Id, string Name, decimal Kg, decimal Revenue, int Orders);

/// <summary>
/// Качество данных: заказы без даты приёмки (неполная синхронизация), возвраты с нулевой шапкой (учтены по строкам),
/// возвраты без строк (не учтены), типы товаров вне категорий отчёта; AcceptedInFuture — заказы, принятые в этом месяце после отчётного
/// дня (сегодня или с приёмкой в будущем, в том числе позже загрузки заказов Linko): в отчёт войдут на следующий день после приёмки. У закрытого
/// месяца их нет — 0. InTransit, InTransitKg — заказы «отдан» (у курьера) идущего месяца: в факт не входят, войдут после доставки.
/// </summary>
public sealed record DataQualityView(
    int DeliveredWithoutAcceptance,
    int ZeroHeaderReturns,
    decimal ZeroHeaderReturnsKg,
    int ReturnsWithoutLines,
    decimal ReturnsWithoutLinesHeaderKg,
    IReadOnlyList<UncategorizedType> Uncategorized,
    int AcceptedInFuture = 0,
    IReadOnlyList<CurrencyTotal>? OtherCurrency = null,
    int InTransit = 0,
    decimal InTransitKg = 0)
{
    /// <summary>
    /// Только проверки охвата: счётчики выгрузки (заказы без приёмки, возвраты без строк и с нулевой шапкой, принятые позже, другие валюты)
    /// считаются по всей республике — РМ, СВР и ТП их не получают (п. 10 ТЗ: ни одной цифры по чужим регионам). Типы вне категорий — по охвату.
    /// </summary>
    public DataQualityView ScopeOnly() => this with
    {
        DeliveredWithoutAcceptance = 0,
        ZeroHeaderReturns = 0,
        ZeroHeaderReturnsKg = 0,
        ReturnsWithoutLines = 0,
        ReturnsWithoutLinesHeaderKg = 0,
        AcceptedInFuture = 0,
        OtherCurrency = null,
        InTransit = 0,
        InTransitKg = 0,
    };
}

/// <summary>
/// Исключённые из вторички филиалы («Завод» — экспорт и опт): факт отдельной строкой. VsPrevMonth — прогноз месяца к факту прошлого месяца:
/// как у карточек категорий, только у идущего месяца (у закрытого — null).
/// </summary>
public sealed record ExcludedSummary(decimal FactKg, decimal Revenue, int Orders, int Akb, decimal? ForecastKg, decimal PrevMonthKg, decimal? VsPrevMonth);

/// <summary>Ряд категории в «АКБ по месяцам»; Average — среднее за месяц по месяцам с данными (SalesMath.Average).</summary>
public sealed record AkbSeries(string Id, string Name, IReadOnlyList<int?> Values, decimal? Average = null);

/// <summary>Ряд категории другой меры «по месяцам» (кг или сум): те же месяцы и строки, что у АКБ.</summary>
public sealed record MonthSeries(string Id, string Name, IReadOnlyList<decimal?> Values, decimal? Average = null);

/// <summary>Мера «по месяцам» (кг или сум): итог, те же категории, что у АКБ, и среднее за месяц.</summary>
public sealed record MonthMetric(IReadOnlyList<decimal?> Total, IReadOnlyList<MonthSeries> Categories, decimal? Average = null);

/// <summary>
/// АКБ по месяцам года: итог и по категориям (те же, что в карточках, без скрытых — Sales:AkbChartHiddenCategories — и не больше семи
/// по объёму; остальные есть в карточках). null — данных за месяц нет. LastPartial — последний месяц ещё не закончился.
/// Average — среднее за месяц; Kg и Sum — те же строки и правила в кг и сумах (переключатель АКБ / кг / сум — на странице).
/// </summary>
public sealed record AkbByMonth(
    int Year,
    IReadOnlyList<int> Months,
    bool LastPartial,
    IReadOnlyList<int?> Total,
    IReadOnlyList<AkbSeries> Categories,
    decimal? Average = null,
    MonthMetric? Kg = null,
    MonthMetric? Sum = null);

/// <summary>Статус SKU в подразделении за месяц.</summary>
public static class SkuStatuses
{
    /// <summary>Продаётся в этом месяце: в подразделении есть ТТ с положительной строкой товара (ТТ артикула больше нуля).</summary>
    public const string Selling = "selling";

    /// <summary>Не продаётся, и в прошлом месяце тоже не продавался.</summary>
    public const string Silent = "silent";

    /// <summary>Пропал: в прошлом месяце продавался, в этом — нет.</summary>
    public const string Lost = "lost";

    /// <summary>Не возят: здесь ни в этом, ни в прошлом месяце, а по республике в этом месяце продаётся.</summary>
    public const string Elsewhere = "elsewhere";

    /// <summary>Порядок в таблицах: продаётся, пропал, не возят, молчит.</summary>
    public static int Rank(string status) => status switch
    {
        Selling => 0,
        Lost => 1,
        Elsewhere => 2,
        _ => 3,
    };
}

/// <summary>
/// Артикул категории. Akb — ТТ артикула: точки с положительной чистой строкой товара (кг или выручка больше нуля, SalesMath.SkuTt);
/// дистрибуция — их доля от АКБ подразделения. WeightShare — доля артикула в весе категории. Solo — «Только он»: моно-точки
/// (положительная строка ровно по одному SKU), которые держатся на этом артикуле; SoloShare — их доля от ТТ артикула. IsTop — товар
/// из списка ТОП (Sales:TopProducts).
/// </summary>
public sealed record SkuRow(
    long ProductId,
    string Name,
    string? Code,
    decimal FactKg,
    decimal Revenue,
    int Akb,
    decimal? Distribution,
    decimal PrevMonthKg,
    string Status,
    decimal? WeightShare = null,
    int Solo = 0,
    decimal? SoloShare = null,
    bool IsTop = false);

/// <summary>
/// Карточка категории. SKU в категории (SkuTotal, M) — ассортимент: товары категории с продажами во вторичке с 1 января года месяца
/// по конец месяца (плюс проданные в прошлом месяце — для «пропало» в январе); SkuSold (N) — товары, у которых в подразделении есть
/// ТТ с положительной строкой. «Молчат» = M − N, из них «пропало» — продавались в прошлом месяце. АКБ категории — ТТ с чистым весом
/// категории больше нуля (DOC-rules §3).
/// </summary>
public sealed record CategoryCard(
    string Id,
    string Name,
    int SkuSold,
    int SkuTotal,
    decimal FactKg,
    decimal? WeightShare,
    decimal Revenue,
    int Akb,
    decimal? Distribution,
    decimal? ForecastKg,
    decimal? ForecastRevenue,
    decimal PrevMonthKg,
    decimal? VsPrevMonth,
    int Silent,
    int Lost,
    IReadOnlyList<SkuRow> Skus);

/// <summary>«План и факт по месяцам»: PlanSource — откуда план месяца (PlanSources), null — плана нет.</summary>
public sealed record MonthPlanFact(int Month, decimal? PlanKg, decimal? FactKg, string? PlanSource = null);

public sealed record CategoryShare(long? CategoryId, string Name, decimal Revenue, decimal? Share);

/// <summary>
/// Строка календаря месяца. У региона в календаре республики / РМ: Subtitle — супервайзер, Children — его ТП (как в «Команде ТП»)
/// и строка «прочие» (Id = MonthCalendarRow.OtherId: продажи без ТП или не ТП — офис, каналы), чтобы кг и деньги детей сходились со строкой региона.
/// </summary>
public sealed record MonthCalendarRow(string Id, string Name, IReadOnlyList<decimal?> Days, decimal Total, string? Subtitle = null,
    IReadOnlyList<MonthCalendarRow>? Children = null)
{
    public const string OtherId = "other";
}

public sealed record MonthCalendar(string Metric, long? CategoryId, IReadOnlyList<bool> Sundays, IReadOnlyList<MonthCalendarRow> Rows, IReadOnlyList<decimal?> TotalDays, decimal Total);

/// <summary>ТП в команде региона. Akb — ТТ, где у агента за месяц чистая покупка больше нуля (каналы не входят), как АКБ подразделения.</summary>
public sealed record TeamRow(
    long AgentId,
    string Name,
    decimal? PlanKg,
    decimal FactKg,
    decimal? Execution,
    decimal? ForecastKg,
    decimal? ForecastExecution,
    decimal Revenue,
    int Visits,
    int Orders,
    decimal? Strike,
    decimal? SumPerVisit,
    int Categories,
    bool IsVacancy,
    bool InDirectory,
    IReadOnlyList<AgentFlag> Flags,
    bool IsSalesRep = true,
    string? Job = null,
    TargetLevel? ExecutionLevel = null,
    TargetLevel? ForecastExecutionLevel = null,
    int Akb = 0,
    decimal? AkbPlan = null,
    decimal? AkbExecution = null);

/// <summary>Выполнение плана ТП за месяц (SalesAnalytics.AgentExecutions): план Linko и факт в кг, выполнение (null — плана нет), визиты, заказы, выручка.</summary>
public sealed record AgentExecutionRow(
    long AgentId,
    string Name,
    Guid? RegionId,
    string RegionName,
    string? Supervisor,
    Guid? DirectionId,
    string? DirectionName,
    string? Manager,
    bool IsVacancy,
    decimal? PlanKg,
    decimal FactKg,
    decimal? Execution,
    int Visits,
    int Orders,
    decimal Revenue);

public sealed record NotInDirectoryRow(long AgentId, string Name, decimal Kg, decimal Revenue);

/// <summary>Уровень 3: регион.</summary>
public sealed record RegionView(
    PeriodInfo Period,
    string Id,
    string Name,
    string? DirectionId,
    string? DirectionName,
    string? Supervisor,
    string? Dealer,
    KpiTiles Kpi,
    UnassignedFact Unassigned,
    IReadOnlyList<MonthPlanFact> Months,
    IReadOnlyList<CategoryShare> Categories,
    MonthCalendar Calendar,
    IReadOnlyList<VisitCalendarRow> VisitCalendar,
    IReadOnlyList<TeamRow> Team,
    IReadOnlyList<SameDaysRow> SameDays,
    IReadOnlyList<NotBoughtRow> NotBought,
    IReadOnlyList<NotInDirectoryRow> NotInDirectory,
    IReadOnlyList<CategoryCard> CategoryCards,
    AkbByMonth AkbMonths,
    DataQualityView Quality,
    IReadOnlyList<CategoryPlanFact> CategoryPlans,
    NextMonthPlan? NextMonth,
    NotBoughtRow NotBoughtTotal,
    CategoryPlanFact? CategoryPlanTotal,
    bool IsChannel = false, // регион-канал (Sales:ChannelRegions): СВР и дилера у него нет и в «Настройках продаж» их не задать
    VolumeTable? Volume = null,
    CategoryRest? CategoryRest = null);

/// <summary>
/// Строка «Из чего складывается объём»: категория (CategoryId — группа категорий; null — «Без категории» или план на несколько категорий),
/// доля в кг региона, план и факт в кг, выполнение, прогноз на конец месяца по темпу и прогноз к плану; план АКБ категории (показатели
/// Linko «АКБ Twizos», «АКБ план Помадка»), АКБ категории и охват АКБ = АКБ категории ÷ АКБ региона. Нет плана — null.
/// </summary>
public sealed record VolumeRow(
    long? CategoryId,
    string Name,
    decimal? Share,
    decimal? PlanKg,
    decimal FactKg,
    decimal? Execution,
    decimal? ForecastKg,
    decimal? ForecastExecution,
    decimal? AkbPlan,
    int Akb,
    decimal? AkbCoverage,
    TargetLevel? ExecutionLevel,
    TargetLevel? ForecastLevel);

/// <summary>
/// «Из чего складывается объём» региона по категориям (как вкладка региона в «Полевом контроле»): Rows — категории с продажами или планом,
/// по доле; PlanGroups — планы Linko не на одну категорию (остаток «Тотала» после Могуля и Twizos, «Помадка + Шоколад»): факт — все продажи
/// этих категорий в регионе; Total — регион целиком: весь факт, план региона, АКБ региона и сумма планов АКБ его ТП. PlanSource — откуда план
/// (PlanSources).
/// </summary>
public sealed record VolumeTable(IReadOnlyList<VolumeRow> Rows, IReadOnlyList<VolumeRow> PlanGroups, VolumeRow Total, string PlanSource);

public sealed record MedianValue(decimal? Value, decimal? RegionMedian);

/// <summary>
/// План и факт по категории. План РОП / «Завод» — сумма планов «регион × категория» по регионам подразделения, FactKg — весь факт
/// подразделения по категории. План из Linko — показатель ТП (бывает на пару категорий: «Могуль + Шоколад»), FactKg — факт ТП с этим
/// планом, ScopeFactKg — весь факт подразделения по этим категориям. Строка без плана — категория продаётся, а плана на неё нет.
/// RemainingKg — сколько осталось до плана (не меньше нуля); ForecastKg — прогноз факта, ForecastExecution — прогноз к плану (только
/// у идущего месяца); ForecastLevel — его цвет: от 100% — зелёный, от 90% — оранжевый, ниже — красный; ExecutionLevel — цвет выполнения.
/// </summary>
public sealed record CategoryPlanFact(
    long? CategoryId,
    string Name,
    decimal? PlanKg,
    decimal FactKg,
    decimal Revenue,
    decimal? Execution,
    decimal? ScopeFactKg = null,
    decimal? RemainingKg = null,
    decimal? ForecastKg = null,
    decimal? ForecastExecution = null,
    TargetLevel? ForecastLevel = null,
    TargetLevel? ExecutionLevel = null);

/// <summary>Строка плана на следующий месяц: регион (на верхних уровнях) или категория (в регионе); Change — к плану текущего месяца.</summary>
public sealed record NextMonthPlanRow(string Id, string Name, decimal PlanKg, decimal? CurrentPlanKg, decimal? Change = null);

/// <summary>
/// План на следующий месяц: планы регионов выбранного вида (Source — rop / factory), если они на него уже есть, иначе — планы ТП
/// из Linko (linko; Agents — сколько ТП с планом). Change — к плану текущего месяца того же источника.
/// </summary>
public sealed record NextMonthPlan(
    int Year,
    int Month,
    decimal PlanKg,
    decimal? CurrentPlanKg,
    int Agents,
    IReadOnlyList<NextMonthPlanRow> Rows,
    decimal? Change = null,
    string Source = PlanSources.Linko);

/// <summary>План и факт по KPI-показателю Linko (кг по группе товаров, АКБ и т.п.); ExecutionLevel — цвет выполнения.</summary>
public sealed record IndicatorPlan(long IndicatorId, string Name, string PlanType, decimal Plan, decimal Fact, decimal? Execution,
    TargetLevel? ExecutionLevel = null);

/// <summary>
/// Уровень 4: карточка агента. Orders — заказы агента, принятые в месяце (конверсия = Orders ÷ Visits);
/// VisitsWithOrder — для справки: визиты, в день которых агент ввёл заказ в этой ТТ. RevenuePerOutlet и KgPerOutlet — выручка и кг
/// на точку с покупкой (÷ Akb); ExecutionLevel и RevenueExecutionLevel — цвета выполнения планов ТП.
/// </summary>
public sealed record AgentView(
    PeriodInfo Period,
    long AgentId,
    string Name,
    string? RegionId,
    string? RegionName,
    string? DirectionId,
    string? DirectionName,
    bool IsVacancy,
    decimal? PlanKg,
    decimal? Execution,
    decimal FactKg,
    decimal Revenue,
    decimal? RevenuePlan,
    decimal? RevenueExecution,
    int Visits,
    int VisitsWithOrder,
    MedianValue Conversion,
    MedianValue SumPerVisit,
    MedianValue AvgCheck,
    int Categories,
    int? PlanCategories,
    decimal CategoryTarget,
    decimal? Tempo,
    IReadOnlyList<AgentFlag> Flags,
    IReadOnlyList<CategoryPlanFact> CategoryPlan,
    IReadOnlyList<IndicatorPlan> Indicators,
    SameDaysRow SameDays,
    int SilentBase,
    decimal SilentPrevRevenue,
    IReadOnlyList<SilentMarket> Silent,
    IReadOnlyList<NewMarket> NewMarkets,
    AgentAssortment? Assortment = null,
    int Akb = 0,
    AkbByMonth? AkbMonths = null,
    int Orders = 0,
    decimal? RevenuePerOutlet = null,
    decimal? KgPerOutlet = null,
    TargetLevel? ExecutionLevel = null,
    TargetLevel? RevenueExecutionLevel = null,
    AkbPlanTile? AkbPlan = null);

/// <summary>
/// «Проблемный агент». Score — тяжесть (SalesMath.ProblemScore: 10 за критичное, 4 за риск, плюс (1 − страйк) × 3 у оцениваемых),
/// список отсортирован по ней; Rank — место в этом списке.
/// </summary>
public sealed record ProblemAgent(
    long AgentId,
    string Name,
    string? RegionId,
    string? RegionName,
    string? DirectionName,
    int? Rank,
    decimal? Conversion,
    int Visits,
    decimal Revenue,
    bool IsVacancy,
    IReadOnlyList<AgentFlag> Flags,
    decimal Score = 0);

/// <summary>Факт месяца для «Проблемных агентов»: весь, без агента (в заказах Linko нет агента) и остальной — по нему рейтинг.</summary>
public sealed record ProblemsFact(decimal FactKg, decimal UnassignedKg, decimal? UnassignedShare, decimal AssignedKg);

/// <summary>
/// «Проблемные агенты»: Found — ТП с замечаниями в списке (без вакансий и «мало данных»); Directions — РМ для фильтра;
/// Fact — факт месяца республики (сколько не привязано к агентам).
/// </summary>
public sealed record ProblemsView(
    PeriodInfo Period,
    int Vacancies,
    IReadOnlyList<ProblemAgent> Agents,
    int Found = 0,
    IReadOnlyList<UnitRef>? Directions = null,
    ProblemsFact? Fact = null);

/// <summary>Планы сотрудника из Linko за месяц: итоги по типам и все показатели. Факт — по расчёту Linko. WeightExecutionLevel — цвет выполнения.</summary>
public sealed record PlanPersonRow(
    long AgentId,
    string Name,
    string? Job,
    string? RegionId,
    string? RegionName,
    bool IsTeamPlan,
    decimal? WeightPlan,
    decimal WeightFact,
    decimal? WeightExecution,
    decimal? RevenuePlan,
    decimal RevenueFact,
    decimal? AkbPlan,
    decimal AkbFact,
    IReadOnlyList<IndicatorPlan> Indicators,
    TargetLevel? WeightExecutionLevel = null);

public sealed record PlanRegionRow(string Id, string Name, int Agents, decimal? WeightPlan, decimal WeightFact, decimal? WeightExecution, decimal? RevenuePlan, decimal RevenueFact,
    TargetLevel? WeightExecutionLevel = null);

/// <summary>Вкладка «Планы»: всё, что загружено из Linko за месяц.</summary>
public sealed record PlansView(
    PeriodInfo Period,
    decimal? WeightPlan,
    decimal WeightFact,
    decimal? WeightExecution,
    decimal? RevenuePlan,
    decimal RevenueFact,
    int AgentsWithPlan,
    int Indicators,
    IReadOnlyList<PlanRegionRow> Regions,
    IReadOnlyList<PlanPersonRow> Agents,
    IReadOnlyList<PlanPersonRow> TeamPlans,
    TargetLevel? WeightExecutionLevel = null);
