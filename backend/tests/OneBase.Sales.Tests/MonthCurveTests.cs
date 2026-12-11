using OneBase.Application.Sales.Metrics;

namespace OneBase.Sales.Tests;

/// <summary>Обычный ход месяца (MonthCurve): кривая по истории, доля к дню, погрешность и цвет прогноза по этапу месяца.</summary>
public class MonthCurveTests
{
    /// <summary>
    /// Синтетическая история как у вторички: воскресенье — полдня, последняя треть месяца — в полтора раза больше первых двух.
    /// </summary>
    private static IEnumerable<(DateOnly Day, decimal Kg)> History(int months)
    {
        for (var m = 0; m < months; m++)
        {
            var start = new DateOnly(2026, 1, 1).AddMonths(m);
            var n = DateTime.DaysInMonth(start.Year, start.Month);
            for (var d = 1; d <= n; d++)
            {
                var day = new DateOnly(start.Year, start.Month, d);
                var kg = 100m * (day.DayOfWeek == DayOfWeek.Sunday ? 0.5m : 1m) * (d > n * 2 / 3 ? 1.5m : 1m);
                yield return (day, kg);
            }
        }
    }

    [Fact]
    public void Without_enough_history_there_is_no_curve_and_linear_share_is_days_over_month()
    {
        Assert.Null(MonthCurve.Fit(History(MonthCurve.MinMonths - 1)));
        Assert.Equal(10m / 31, MonthCurve.Linear.Share(2026, 12, 10));
        Assert.Equal(10.5m / 31, MonthCurve.Linear.Share(2026, 12, 10.5m));
        Assert.Equal(0m, MonthCurve.Linear.Share(2026, 12, 0));
        Assert.Equal(1m, MonthCurve.Linear.Share(2026, 12, 31));
    }

    [Fact]
    public void Curve_learns_slow_start_and_half_sundays_so_the_expected_share_is_below_linear_early_in_the_month()
    {
        var curve = MonthCurve.Fit(History(12))!;
        Assert.Equal(12, curve.Months);
        Assert.InRange(curve.WeekdayFactors[6] / curve.WeekdayFactors[0], 0.45m, 0.55m); // воскресенье — полдня
        Assert.True(curve.PartFactors[9] > curve.PartFactors[0]); // конец месяца сильнее начала

        // Декабрь 2026: к 10-му числу по обычному ходу продано меньше, чем 10/31 — прогноз выше линейного, а «должно быть» ниже.
        var share = curve.Share(2026, 12, 10);
        Assert.InRange(share, 0.25m, 10m / 31 - 0.02m);
        Assert.True(curve.Share(2026, 12, 20) < 20m / 31);
        Assert.Equal(1m, curve.Share(2026, 12, 31));
    }

    [Fact]
    public void Part_of_today_counts_as_its_share_of_an_average_day_but_not_more_than_the_day_itself()
    {
        var curve = MonthCurve.Fit(History(12))!;
        // 6 декабря 2026 — воскресенье: полный день «весит» вдвое меньше среднего, поэтому полдня среднего — уже весь сегодняшний день.
        Assert.Equal(curve.Share(2026, 12, 6), curve.Share(2026, 12, 5.9m));
        Assert.True(curve.Share(2026, 12, 5.2m) > curve.Share(2026, 12, 5));
    }

    [Fact]
    public void Forecast_error_narrows_as_the_month_goes()
    {
        Assert.Null(MonthCurve.Band(0));
        Assert.Equal(0m, MonthCurve.Band(1));
        Assert.InRange(MonthCurve.Band(0.12m)!.Value, 0.25m, 0.29m); // ≈ 5-й день
        Assert.InRange(MonthCurve.Band(0.44m)!.Value, 0.10m, 0.12m); // ≈ 15-й день
        Assert.InRange(MonthCurve.Band(0.79m)!.Value, 0.04m, 0.06m); // ≈ 25-й день
        Assert.Equal(0.6m, MonthCurve.Band(0.01m));
    }

    [Fact]
    public void Forecast_colour_waits_at_the_start_and_turns_red_only_when_even_the_optimistic_forecast_misses_90_percent()
    {
        // Начало месяца — рано судить, даже при 40% прогноза.
        Assert.Null(SalesMath.ForecastLevelOf(0.4m, 0.08m, MonthCurve.Band(0.08m)));

        // 5-й день (±27%): 75% прогноза — ещё оранжевый, 65% — уже красный, 100% — зелёный.
        var early = MonthCurve.Band(0.12m);
        Assert.Equal(TargetLevel.Warning, SalesMath.ForecastLevelOf(0.75m, 0.12m, early));
        Assert.Equal(TargetLevel.Bad, SalesMath.ForecastLevelOf(0.65m, 0.12m, early));
        Assert.Equal(TargetLevel.Good, SalesMath.ForecastLevelOf(1m, 0.12m, early));

        // 25-й день (±5%): порог красного подходит к 90% (0,9 ÷ 1,05 ≈ 85,6%) — 84% красный, 87% оранжевый.
        var late = MonthCurve.Band(0.79m);
        Assert.Equal(TargetLevel.Bad, SalesMath.ForecastLevelOf(0.84m, 0.79m, late));
        Assert.Equal(TargetLevel.Warning, SalesMath.ForecastLevelOf(0.87m, 0.79m, late));
    }

    [Theory]
    [InlineData(1, MonthStages.Start)]
    [InlineData(10, MonthStages.Start)]
    [InlineData(11, MonthStages.Middle)]
    [InlineData(20, MonthStages.Middle)]
    [InlineData(21, MonthStages.End)]
    [InlineData(31, MonthStages.End)]
    public void Stage_follows_the_day_of_month(int day, string stage) => Assert.Equal(stage, MonthCurve.StageOf(day));
}
