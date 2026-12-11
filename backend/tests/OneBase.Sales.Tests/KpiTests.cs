using OneBase.Application.Sales.Metrics;

namespace OneBase.Sales.Tests;

/// <summary>Формулы раздела «KPI» на данных октября 2026 (свод «Полевого контроля» и показатели Linko).</summary>
public class KpiTests
{
    /// <summary>Метка колонки по названию показателя Linko — все 74 названия октября дают метку «Полевого контроля».</summary>
    [Fact]
    public void Indicator_names_become_column_labels()
    {
        string[][] names =
        [
        ["Октябрь Тотал Хоразм", "Тотал"],
        ["Октябрь Могуль Хоразм", "Могуль"],
        ["Октябрь Twizos Хоразм", "Twizos"],
        ["Октябрь АКБ Хоразм", "АКБ"],
        ["Октябрь «Twizos» gazaklari Термез", "Twizos"],
        ["Октябрь Бамбук Термез 600", "Бамбук"],
        ["Октябрь Кекс 1 кг Термез 500", "Кекс 1 кг"],
        ["Октябрь Кекс 2.5 кг Термез 600", "Кекс 2.5 кг"],
        ["Октябрь Печенье Термез 800", "Печенье"],
        ["Октябрь Помадка 1 кг  Термез 500", "Помадка 1 кг"],
        ["Октябрь Помадка 230 гр Термез 500", "Помадка 230 гр"],
        ["Октябрь Помадка 420 Гр Термез 500", "Помадка 420 Гр"],
        ["Октябрь Трубочка Термез 700", "Трубочка"],
        ["Октябрь Фрулли Термез 700", "Фрулли"],
        ["Октябрь Шоколад Термез (700)", "Шоколад"],
        ["Октябрь Тотал Вес 6 млн", "Тотал"],
        ["Октябрь Могуль Вес 6 млн", "Могуль"],
        ["Октябрь Twizos Вес 6 млн", "Twizos"],
        ["Октябрь АКБ Вес 6 млн", "АКБ"],
        ["Октябрь Могуль Денов", "Могуль"],
        ["Октябрь Twizos Денов", "Twizos"],
        ["Октябрь АКБ Денов", "АКБ"],
        ["Октябрь Бамбук + Шоколад Денов", "Бамбук + Шоколад"],
        ["Октябрь Кекс Денов", "Кекс"],
        ["Октябрь Трубочка + Печенья Денов", "Трубочка + Печенье"],
        ["Октябрь Тотал Навои", "Тотал"],
        ["Октябрь Могуль Навои", "Могуль"],
        ["Октябрь Twizos Навои", "Twizos"],
        ["Октябрь АКБ Навои", "АКБ"],
        ["Октябрь Тотал Сумма Сырдаре", "Тотал"],
        ["Октябрь Тотал вес Сырдаре", "Тотал"],
        ["Октябрь Могуль Сырдаре", "Могуль"],
        ["Октябрь Twizos Сырдаре", "Twizos"],
        ["Октябрь АКБ Вес Сырдаре", "АКБ"],
        ["Октябрь Тотал Вес 9 млн Супер", "Тотал"],
        ["Октябрь Могуль Вес 9 млн Супер", "Могуль"],
        ["Октябрь Twizos Вес 9 млн Супер", "Twizos"],
        ["Октябрь АКБ Вес 9 млн Супер", "АКБ"],
        ["Октябрь Тотал Наманган", "Тотал"],
        ["Октябрь Могуль Наманган", "Могуль"],
        ["Октябрь Twizos Наманган", "Twizos"],
        ["Октябрь АКБ Наманган", "АКБ"],
        ["Октябрь Тотал Ташкент", "Тотал"],
        ["Октябрь Могуль Ташкент", "Могуль"],
        ["Октябрь Twizos Ташкент", "Twizos"],
        ["Октябрь АКБ Ташкент", "АКБ"],
        ["Октябрь Тотал Вес 7 млн", "Тотал"],
        ["Октябрь Могуль Вес 7 млн", "Могуль"],
        ["Октябрь Twizos Вес 7 млн", "Twizos"],
        ["Октябрь АКБ Вес 7 млн", "АКБ"],
        ["Октябрь Тотал Вес 8 млн Супер", "Тотал"],
        ["Октябрь Могуль Вес 8 млн Супер", "Могуль"],
        ["Октябрь Twizos Вес 8 млн Супер", "Twizos"],
        ["Октябрь АКБ Вес 8 млн Супер", "АКБ"],
        ["Октябрь Тотал Вес 9,5 млн Супер", "Тотал"],
        ["Октябрь Могуль Вес 9,5 млн Супер", "Могуль"],
        ["Октябрь Twizos Вес 9,5 млн Супер", "Twizos"],
        ["Октябрь АКБ Вес 9,5 млн Супер", "АКБ"],
        ["Октябрь Тотал Вес Фаргона Супер", "Тотал"],
        ["Октябрь Могуль Вес Фаргона Супер", "Могуль"],
        ["Октябрь Twizos Вес Фаргона Супер", "Twizos"],
        ["Октябрь АКБ Вес Фаргона Супер", "АКБ"],
        ["Октябрь Тотал Вес 10 млн Супер", "Тотал"],
        ["Октябрь Могуль Вес 10 млн Супер", "Могуль"],
        ["Октябрь Twizos Вес 10 млн Супер", "Twizos"],
        ["Октябрь АКБ Вес 10 млн Супер", "АКБ"],
        ["Октябрь Тотал Наманган Супер", "Тотал"],
        ["Октябрь Могуль Наманган Супер", "Могуль"],
        ["Октябрь Twizos Наманган Супер", "Twizos"],
        ["Октябрь АКБ Вес Наманган Супер", "АКБ"],
        ["Октябрь Тотал Ташкент Супер", "Тотал"],
        ["Октябрь Могуль Ташкент Супер", "Могуль"],
        ["Октябрь Twizos Ташкент Супер", "Twizos"],
        ["Октябрь АКБ Вес Ташкент Супер", "АКБ"],
        ];
        Assert.All(names, x => Assert.Equal(x[1], KpiMath.Label(x[0])));
        Assert.Equal("Тотал", KpiMath.Label("Октябрь Тотал 0"));
        Assert.Equal("Новая группа", KpiMath.Label("Ноябрь Новая группа Наманган Супер"));
    }

    [Fact]
    public void Columns_go_canonical_first_then_ordinal()
    {
        Assert.Equal(["Twizos", "Бамбук", "Кекс 1 кг", "Кекс 2.5 кг", "Печенье", "Помадка 1 кг", "Помадка 230 гр", "Помадка 420 Гр", "Трубочка", "Фрулли", "Шоколад"],
            KpiMath.Order(["Шоколад", "Фрулли", "Twizos", "Трубочка", "Кекс 2.5 кг", "Кекс 1 кг", "Помадка 420 Гр", "Помадка 230 гр", "Помадка 1 кг", "Печенье", "Бамбук"]));
        Assert.Equal(["Тотал", "Могуль", "Twizos", "АКБ", "Бамбук + Шоколад", "Кекс", "Трубочка + Печенье"],
            KpiMath.Order(["Кекс", "АКБ", "Трубочка + Печенье", "Twizos", "Бамбук + Шоколад", "Могуль", "Тотал"]));
        Assert.True(KpiMath.IsSupervisorIndicator("Октябрь Могуль Вес 9,5 млн Супер"));
        Assert.Equal(["кг", "сум", "шт", "АКБ"], new[] { "product_sales_weight", "sales_sum", "product_sales_amount", "active_client_count" }.Select(KpiMath.UnitOf));
    }

    /// <summary>Выполнение до тысячных к чётному (как Linko): 121/400 → 0,302, 42/160 → 0,262, 89/80 → 1,112.</summary>
    [Fact]
    public void Execution_rounds_half_to_even()
    {
        Assert.Equal(0.302m, KpiMath.Pct(121, 400));
        Assert.Equal(0.262m, KpiMath.Pct(42, 160));
        Assert.Equal(1.112m, KpiMath.Pct(89, 80));
        Assert.Equal(0m, KpiMath.Pct(5, 0));
    }

    /// <summary>
    /// Порог и «Бонус 100%» — первый уровень с бонусом; премия — бонус × выполнение, не выше 100%, ниже порога 0. Рахмонов (Наманган, Могуль):
    /// 1 770 000 × 37 828 790 / 47 270 537 = 1 416 462,82 (как начислил Linko на 15.10).
    /// </summary>
    [Fact]
    public void Premium_follows_linko_levels()
    {
        var levels = KpiMath.ParseLevels("""[{"from":0,"to":80,"bonus":0,"type":"percent_from_bonus_amount_for_all"},{"from":80,"to":1000,"bonus":1770000,"type":"percent_from_bonus_amount_for_all"}]""");
        Assert.Equal((0.8m, 1_770_000m), KpiMath.BonusLevel(levels));
        Assert.Equal(1_416_462.82m, Math.Round(KpiMath.Premium(levels, 37_828_790m / 47_270_537m), 2));
        Assert.Equal(0m, KpiMath.Premium(levels, 0.7914m));
        Assert.Equal(1_770_000m, KpiMath.Premium(levels, 1.2404m));
        Assert.Equal(1_770_000m, KpiMath.Premium(levels, 12m)); // выше последнего уровня — последний

        // «Процент от бонуса» без «для всех» — процент внутри уровня (как начислил Linko: «Ноябрь Бамбук Термез 600», 70–100%, 600 000):
        // 105–251% → 180 000 = 600 000 × 30%; 85% → 90 000 = 600 000 × 15%.
        var inLevel = KpiMath.ParseLevels("""[{"from":0,"to":70,"bonus":0,"type":"percent_from_bonus_amount"},{"from":70,"to":100,"bonus":600000,"type":"percent_from_bonus_amount"}]""");
        Assert.Equal(180_000m, KpiMath.Premium(inLevel, 2.51m));
        Assert.Equal(180_000m, KpiMath.Premium(inLevel, 1.05m));
        Assert.Equal(90_000m, KpiMath.Premium(inLevel, 0.85m));
        Assert.Equal(0m, KpiMath.Premium(inLevel, 0.64m));

        var fixedBonus = KpiMath.ParseLevels("""[{"from":0,"to":60,"bonus":0,"type":"percent_from_sales"},{"from":60,"to":70,"bonus":350000,"type":"bonus"},{"from":70,"to":100,"bonus":500000,"type":"bonus"}]""");
        Assert.Equal((0.6m, 350_000m), KpiMath.BonusLevel(fixedBonus));
        Assert.Equal(350_000m, KpiMath.Premium(fixedBonus, 0.65m));
        Assert.Equal(500_000m, KpiMath.Premium(fixedBonus, 0.95m));
        Assert.Equal((null, 0m), KpiMath.BonusLevel(KpiMath.ParseLevels("[]")));
        Assert.Empty(KpiMath.ParseLevels("не json"));

        Assert.Equal("ok", KpiMath.Tone(1, 0.8m));
        Assert.Equal("warn", KpiMath.Tone(0.8m, 0.8m));
        Assert.Equal("bad", KpiMath.Tone(0.97m, null));
    }

    /// <summary>Доля месяца для прогноза: 20 из 31 дня — 0,645; от 0,98 месяц считается полным.</summary>
    [Fact]
    public void Forecast_share_of_the_month()
    {
        Assert.Equal(20m / 31, KpiMath.MonthShare(20, 31));
        Assert.Equal(1m, KpiMath.MonthShare(31, 31));
        Assert.Equal(1m, KpiMath.MonthShare(0, 31));
    }

    [Fact]
    public void Sum_typed_into_a_weight_indicator_is_not_a_kg_plan()
    {
        // Декабрь 2026: «Декабрь Тотал Вес 0 2026» у ТП Ташкента — 148 769 238 «кг» (сумма); настоящие планы за всю историю — до 61 т.
        Assert.True(KpiMath.IsSumInWeight("product_sales_weight", 148_769_238m));
        Assert.True(KpiMath.IsSumInWeight("product_sales_weight", 100_000m));
        Assert.False(KpiMath.IsSumInWeight("product_sales_weight", 60_838m));
        Assert.False(KpiMath.IsSumInWeight("sales_sum", 148_769_238m));
        Assert.False(KpiMath.IsSumInWeight("active_client_count", 1_000_000m));
    }
}
