using OneBase.Application.Sales.Metrics;

namespace OneBase.Sales.Tests;

public class SalesMathTests
{
    private static readonly DateOnly Sep1 = new(2026, 9, 1);

    private static SaleLine Sale(long? agent, long market, decimal revenue, decimal kg = 1, int day = 1, long? order = 1, long? branch = 1, long? category = 1) =>
        new(new DateOnly(2026, 9, day), agent, market, branch, category, 100, kg, revenue, order);

    [Fact]
    public void Forecast_scales_fact_by_worked_days()
    {
        Assert.Equal(1000m, SalesMath.Forecast(900, 27, 30));
        Assert.Null(SalesMath.Forecast(900, 0, 30));
    }

    [Fact]
    public void Pace_shows_where_the_plan_should_be_today_the_current_pace_and_what_is_needed_per_day()
    {
        // Как на макете: 52 991 кг из 437 410 за 7 дней из 30 — должно быть 23%, темп 7 570 кг в день, нужно 16 714 кг в день.
        var pace = SalesMath.Pace(52_991, 437_410, 7, 30, closed: false);
        Assert.Equal(7m / 30, pace.Expected);
        Assert.Equal(7_570m, Math.Round(pace.PaceKg!.Value));
        Assert.Equal(16_714m, Math.Round(pace.RequiredKg!.Value));
        Assert.Equal(SalesMath.Forecast(52_991, 7, 30), pace.PaceKg * 30); // темп × дни месяца — прогноз сервера

        Assert.Null(SalesMath.Pace(450_000, 437_410, 20, 30, closed: false).RequiredKg); // план уже выполнен
        Assert.Null(SalesMath.Pace(52_991, null, 7, 30, closed: false).RequiredKg); // плана нет — темп есть
        Assert.Equal(7_570m, Math.Round(SalesMath.Pace(52_991, null, 7, 30, closed: false).PaceKg!.Value));
        var closed = SalesMath.Pace(300_000, 437_410, 30, 30, closed: true);
        Assert.Equal((1m, 10_000m, (decimal?)null), (closed.Expected!.Value, closed.PaceKg!.Value, closed.RequiredKg));
        var first = SalesMath.Pace(0, 437_410, 0, 30, closed: false); // 1-е число: полных дней нет
        Assert.Equal((0m, (decimal?)null), (first.Expected!.Value, first.PaceKg));
    }

    [Theory]
    [InlineData(2026, 9, 27, 27)] // 1–27 сентября
    [InlineData(2026, 10, 5, 30)] // данные уже за октябрь — сентябрь отработан целиком
    [InlineData(2026, 8, 31, 0)] // данных за сентябрь ещё нет
    public void WorkedDays_counts_from_first_day_to_last_data(int year, int month, int day, int expected) =>
        Assert.Equal(expected, SalesMath.WorkedDays(Sep1, new DateOnly(year, month, day)));

    [Fact]
    public void Akb_counts_each_outlet_once_across_agents()
    {
        var lines = new[]
        {
            Sale(agent: 1, market: 10, revenue: 100),
            Sale(agent: 2, market: 10, revenue: 50, order: 2),
            Sale(agent: 2, market: 11, revenue: 70, order: 3),
        };

        Assert.Equal(2, SalesMath.Akb(lines));
    }

    [Fact]
    public void Akb_counts_outlets_with_positive_net_weight()
    {
        var lines = new[]
        {
            Sale(agent: 1, market: 10, revenue: 100, kg: 5),
            Sale(agent: 1, market: 10, revenue: -100, kg: -5, order: null), // вернули всю покупку
            Sale(agent: 1, market: 11, revenue: 30, kg: 3, order: 2),
            Sale(agent: 1, market: 11, revenue: -10, kg: -1, order: null), // частичный возврат
            Sale(agent: 1, market: 12, revenue: -50, kg: -2, order: null), // возврат без заказа в месяце
        };

        Assert.Equal(1, SalesMath.Akb(lines)); // только ТТ 11: у ТТ 10 чистый вес 0, у ТТ 12 — минус (как в «Полевом контроле»)
        Assert.Equal(2, SalesMath.OrderCount(lines)); // возврат не заказ
    }

    [Fact]
    public void Conversion_is_visits_with_order_over_done_visits()
    {
        var visits = new[]
        {
            new VisitRecord(new DateOnly(2026, 9, 1), 1, 10, VisitStatus.Done, true),
            new VisitRecord(new DateOnly(2026, 9, 1), 1, 11, VisitStatus.Done, true),
            new VisitRecord(new DateOnly(2026, 9, 2), 1, 12, VisitStatus.Done, false),
            new VisitRecord(new DateOnly(2026, 9, 3), 1, 13, VisitStatus.Pending, true), // не выполнен — не считается
        };
        // Заказы по дню ввода — сшивка «визит с заказом»: из неё конверсия.
        var created = new[]
        {
            Sale(agent: 1, market: 10, revenue: 100, day: 1, order: 1),
            Sale(agent: 1, market: 12, revenue: 100, day: 2, order: 2),
            Sale(agent: 1, market: 11, revenue: 100, day: 5, order: 3), // заказ в другой день — визит 1.09 без заказа
        };
        // Заказы месяца по дате приёмки (факт, средний чек): два заказа и возврат — возврат заказом не считается.
        var accepted = new[]
        {
            Sale(agent: 1, market: 10, revenue: 100, day: 2, order: 1),
            Sale(agent: 1, market: 10, revenue: 50, day: 2, order: 1),
            Sale(agent: 1, market: 12, revenue: 100, day: 3, order: 2),
            Sale(agent: 1, market: 12, revenue: -20, kg: -1, day: 4, order: null),
        };

        var summary = VisitSummary.Of(visits, created, accepted);

        Assert.Equal(3, summary.Done);
        Assert.Equal(2, summary.WithOrder);
        Assert.Equal(2, summary.Orders);
        Assert.Equal(1, summary.WithoutOrder); // визиты − заказы (3 − 2)
        Assert.Equal(2m / 3m, summary.Conversion); // заказы ÷ визиты, как «Полевой контроль»
    }

    [Fact]
    public void Orders_beyond_visits_give_strike_over_100_percent_and_no_negative_visits_without_order()
    {
        var visits = new[] { new VisitRecord(new DateOnly(2026, 9, 1), 1, 10, VisitStatus.Done, true) };
        var lines = new[] { Sale(1, 10, 100, order: 1), Sale(1, 11, 100, order: 2) }; // второй заказ — в точке без визита

        var summary = VisitSummary.Of(visits, lines, lines);
        Assert.Equal(2, summary.Orders);
        Assert.Equal(1, summary.WithOrder); // справочно: визит с заказом один
        Assert.Equal(2m, summary.Conversion); // страйк «Полевого контроля»: 2 заказа ÷ 1 визит = 200%
        Assert.True(summary.OrdersOverVisits);
        Assert.Equal(0, summary.WithoutOrder); // не −1
    }

    [Fact]
    public void Same_days_cutoff_matches_day_number_and_clamps_to_short_month()
    {
        Assert.Equal(new DateOnly(2026, 8, 25), SalesMath.SameDaysCutoff(new DateOnly(2026, 8, 1), 25));
        Assert.Equal(new DateOnly(2026, 2, 28), SalesMath.SameDaysCutoff(new DateOnly(2026, 2, 1), 30));
    }

    [Fact]
    public void Tempo_compares_forecast_with_average_of_months_with_sales()
    {
        // Прогноз 700 / 15 × 30 = 1400; среднее по месяцам с продажами (1000, 2000) = 1500.
        var tempo = SalesMath.TempoToOwnAverage(700, 15, 30, [1000, 0, 2000]);
        Assert.Equal(1400m / 1500m, tempo);
        Assert.Null(SalesMath.TempoToOwnAverage(700, 15, 30, [0, 0]));
    }

    [Fact]
    public void Plan_total_prefers_row_without_category_otherwise_sums_categories()
    {
        var withTotal = new[] { new PlanRow(null, 1, 9, null, 1000), new PlanRow(null, 1, 9, 5, 300) };
        var byCategory = new[] { new PlanRow(null, 1, 9, 5, 300), new PlanRow(null, 1, 9, 6, 200) };

        Assert.Equal(1000m, SalesMath.PlanTotal(withTotal));
        Assert.Equal(500m, SalesMath.PlanTotal(byCategory));
        Assert.Null(SalesMath.PlanTotal([]));
    }

    [Theory]
    [InlineData(1.0, TargetLevel.Good)]
    [InlineData(0.95, TargetLevel.Good)] // как в «Полевом контроле»: от 95% цели — зелёный
    [InlineData(0.94, TargetLevel.Warning)]
    [InlineData(0.75, TargetLevel.Warning)]
    [InlineData(0.74, TargetLevel.Bad)]
    public void Target_level_thresholds(double share, TargetLevel expected) =>
        Assert.Equal(expected, SalesMath.TargetLevelOf((decimal)share * 100, 100));

    [Theory]
    [InlineData(1.0, TargetLevel.Good)]
    [InlineData(0.9, TargetLevel.Good)] // execLevel «Полевого контроля»: от 90% — зелёный
    [InlineData(0.89, TargetLevel.Warning)]
    [InlineData(0.6, TargetLevel.Warning)]
    [InlineData(0.59, TargetLevel.Bad)]
    public void Execution_level_thresholds(double execution, TargetLevel expected) =>
        Assert.Equal(expected, SalesMath.ExecutionLevelOf((decimal)execution));

    [Fact]
    public void Execution_level_is_absent_without_a_value() => Assert.Null(SalesMath.ExecutionLevelOf(null));

    [Fact]
    public void Problem_score_weighs_critical_risk_and_strike_of_evaluated_agents()
    {
        Assert.Equal(10.4m, SalesMath.ProblemScore(critical: 0, risk: 2, conversion: 0.2m, visits: 20, minVisits: 20)); // 8 + 0,8 × 3
        Assert.Equal(20m, SalesMath.ProblemScore(2, 0, 1.5m, 20, 20)); // страйк больше 100% — слагаемое 0
        Assert.Equal(14m, SalesMath.ProblemScore(1, 1, 0m, 19, 20)); // меньше 20 визитов — без слагаемого страйка
        Assert.Equal(4m, SalesMath.ProblemScore(0, 1, null, 20, 20));
    }

    [Fact]
    public void Average_takes_months_with_data()
    {
        Assert.Equal(20m, SalesMath.Average([10m, null, 30m]));
        Assert.Null(SalesMath.Average([null, null]));
    }

    [Fact]
    public void Median_handles_even_and_empty_sets()
    {
        Assert.Equal(2.5m, SalesMath.Median([4, 1, 2, 3]));
        Assert.Equal(2m, SalesMath.Median([3, 1, 2]));
        Assert.Null(SalesMath.Median([]));
    }

    [Fact]
    public void Report_categories_follow_configured_type_mapping_and_keep_unknown_types_separate()
    {
        var linkoTypes = new Dictionary<long, string>
        {
            [8] = "Помадка", [20] = "Помадка 0,420 кг", [21] = "Помадка 0,5 кг", [22] = "Снек", [15] = "Импорт Шоколад", [16] = "бонус",
        };
        var cats = OneBase.Application.Sales.SalesCategories.Build(
            new Dictionary<string, string> { ["Придзел"] = "22", ["Помадка"] = "8,20,21" }, linkoTypes);

        Assert.Equal(cats.GroupOf(8), cats.GroupOf(20)); // пять фасовок — одна категория
        Assert.Equal(cats.GroupOf(8), cats.GroupOf(21));
        Assert.Equal("Помадка", cats.NameOf(cats.GroupOf(21)));
        Assert.Equal("Придзел", cats.NameOf(cats.GroupOf(22))); // «Снек» в отчёте — «Придзел»
        Assert.True(OneBase.Application.Sales.SalesCategories.IsConfigured(cats.GroupOf(22)));

        // Импорт и бонус не входят в категории отчёта, но и не пропадают: у них своя строка с именем из Linko.
        Assert.False(OneBase.Application.Sales.SalesCategories.IsConfigured(cats.GroupOf(15)));
        Assert.Equal("Импорт Шоколад", cats.NameOf(cats.GroupOf(15)));
        Assert.Equal("Тип 99", cats.NameOf(cats.GroupOf(99))); // тип, которого нет даже в справочнике
        Assert.Null(cats.GroupOf(null));
    }

    [Fact]
    public void Linko_subtypes_inherit_the_category_of_their_parent()
    {
        // 27.10.2026 Linko разложил товары по подтипам («Кекс 1,5 кг» под «Кекс», «Снек 140 г» под «Снек»): категории отчёта не пропадают.
        var names = new Dictionary<long, string>
        {
            [10] = "Кекс", [30] = "Кекс 1,5 кг", [38] = "Кекс 1 кг", [22] = "Снек", [26] = "Снек 140 г", [8] = "Помадка", [21] = "Помадка 0,5 кг",
            [16] = "бонус", [60] = "Кекс 1,5 кг · акция", [77] = "Без родителя",
        };
        var parents = new Dictionary<long, long?>
        {
            [10] = null, [30] = 10, [38] = 10, [22] = null, [26] = 22, [8] = null, [21] = 8, [16] = null, [60] = 30, [77] = null,
        };
        var configured = new Dictionary<string, string> { ["Кекс"] = "10", ["Придзел"] = "22", ["Помадка"] = "8,21", ["Отдельно"] = "38" };
        var cats = OneBase.Application.Sales.SalesCategories.Build(configured, new OneBase.Application.Sales.LinkoTypeTree(names, parents));

        Assert.Equal("Кекс", cats.NameOf(cats.GroupOf(30)));
        Assert.Equal("Кекс", cats.NameOf(cats.GroupOf(60))); // подтип подтипа
        Assert.Equal("Придзел", cats.NameOf(cats.GroupOf(26)));
        Assert.Equal("Помадка", cats.NameOf(cats.GroupOf(21)));
        Assert.Equal("Отдельно", cats.NameOf(cats.GroupOf(38))); // своя строка в настройке важнее родителя
        Assert.False(OneBase.Application.Sales.SalesCategories.IsConfigured(cats.GroupOf(16)));
        Assert.Equal("Без родителя", cats.NameOf(cats.GroupOf(77)));

        // Петля в справочнике не зацикливает построение.
        var loop = OneBase.Application.Sales.SalesCategories.Build(configured,
            new OneBase.Application.Sales.LinkoTypeTree(new Dictionary<long, string> { [1] = "A", [2] = "B" }, new Dictionary<long, long?> { [1] = 2, [2] = 1 }));
        Assert.False(OneBase.Application.Sales.SalesCategories.IsConfigured(loop.GroupOf(1)));

        Assert.Equal([22L, 26L], OneBase.Application.Sales.SalesCategories.WithDescendants([22L], parents).Order());
        Assert.Equal([10L, 30L, 38L, 60L], OneBase.Application.Sales.SalesCategories.WithDescendants([10L], parents).Order());
    }

    [Fact]
    public void Subtype_with_its_own_category_is_counted_separately_from_its_parent()
    {
        // 24.11.2026: Cripzel — тип «Снек кг» (53) внутри «Снек» (22) — своя категория: не «Придзел» и не Twizos в акциях и «Поле боя».
        var names = new Dictionary<long, string> { [22] = "Снек", [26] = "Снек шт", [53] = "Снек кг", [54] = "Снек кг · акция", [8] = "Помадка", [51] = "Помадка шт", [23] = "Оборудование", [55] = "Стеллаж" };
        var parents = new Dictionary<long, long?> { [22] = null, [26] = 22, [53] = 22, [54] = 53, [8] = null, [51] = 8, [23] = null, [55] = 23 };
        var cats = OneBase.Application.Sales.SalesCategories.Build(new Dictionary<string, string> { ["Придзел"] = "22", ["Помадка"] = "8", ["Cripzel"] = "53" },
            new OneBase.Application.Sales.LinkoTypeTree(names, parents));
        Assert.Equal("Cripzel", cats.NameOf(cats.GroupOf(53)));
        Assert.Equal("Cripzel", cats.NameOf(cats.GroupOf(54)));
        Assert.Equal("Придзел", cats.NameOf(cats.GroupOf(26)));

        // Без настройки — как раньше: все подтипы; с настройкой — Cripzel и его подтипы отдельно, явно выбранный — входит.
        Assert.Equal([22L, 26L, 53L, 54L], OneBase.Application.Sales.SalesCategories.WithDescendants([22L], parents).Order());
        Assert.Equal([22L, 26L], OneBase.Application.Sales.SalesCategories.WithDescendants([22L], parents, cats).Order());
        Assert.Equal([22L, 26L, 53L, 54L], OneBase.Application.Sales.SalesCategories.WithDescendants([22L, 53L], parents, cats).Order());
        Assert.Equal([53L, 54L], OneBase.Application.Sales.SalesCategories.WithDescendants([53L], parents, cats).Order());
        Assert.Equal([8L, 51L], OneBase.Application.Sales.SalesCategories.WithDescendants([8L], parents, cats).Order()); // подтип той же категории — входит
        Assert.Equal([23L, 55L], OneBase.Application.Sales.SalesCategories.WithDescendants([23L], parents, cats).Order()); // типы вне настройки — как раньше
        Assert.True(cats.SplitsFrom(53, 22));
        Assert.False(cats.SplitsFrom(26, 22));
        Assert.False(cats.SplitsFrom(55, 23));
    }
}
