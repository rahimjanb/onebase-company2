using OneBase.Application.Field;

namespace OneBase.Sales.Tests;

/// <summary>Общие правила рабочих дней и темпа плана (FieldKpi).</summary>
public class FieldKpiTests
{
    [Fact]
    public void Working_days_exclude_sundays()
    {
        Assert.Equal(26, FieldKpi.WorkingDays(2026, 9)); // сентябрь 2026: 30 дней, 4 воскресенья
        Assert.Equal(3, FieldKpi.ElapsedWorkingDays(new DateOnly(2026, 9, 3)));
    }

    [Fact]
    public void Pace_and_forecast()
    {
        var date = new DateOnly(2026, 9, 15); // 13 рабочих дней из 26 — половина
        Assert.Equal(0.5m, FieldKpi.ExpectedShare(date));
        Assert.Equal(20m, FieldKpi.BehindPace(300, 1000, date)); // 30% при ожидаемых 50%
        Assert.Equal(600m, FieldKpi.Forecast(300, date));
        Assert.Null(FieldKpi.BehindPace(300, null, date));
    }

    [Fact]
    public void Day_status_reflects_route_progress()
    {
        Assert.Equal(FieldKpi.AgentDayStatus.OnVisit, FieldKpi.DayStatus(true, 10, 2, 0, 1, 2, false, 11));
        Assert.Equal(FieldKpi.AgentDayStatus.Problem, FieldKpi.DayStatus(false, 9, 2, 4, 1, 2, false, 11)); // пропущено больше трети
        Assert.Equal(FieldKpi.AgentDayStatus.Finished, FieldKpi.DayStatus(false, 5, 4, 1, 3, 4, false, 17));
        Assert.Equal(FieldKpi.AgentDayStatus.NotStarted, FieldKpi.DayStatus(false, 5, 0, 0, 0, 0, false, 9));
        Assert.Equal(FieldKpi.AgentDayStatus.Problem, FieldKpi.DayStatus(false, 5, 0, 0, 0, 0, false, 15)); // к обеду ни визитов, ни заказов
        Assert.Equal(FieldKpi.AgentDayStatus.OnRoute, FieldKpi.DayStatus(false, 5, 2, 0, 2, 2, false, 12));
    }

    [Fact]
    public void Idle_sunday_is_not_a_problem()
    {
        Assert.Equal(FieldKpi.AgentDayStatus.NotStarted, FieldKpi.DayStatus(false, 0, 0, 0, 0, 0, true, 23, restDay: true));
        Assert.Equal(FieldKpi.AgentDayStatus.NotStarted, FieldKpi.DayStatus(false, 5, 0, 0, 0, 0, false, 16, restDay: true));
        Assert.Equal(FieldKpi.AgentDayStatus.Problem, FieldKpi.DayStatus(false, 5, 0, 0, 0, 0, true, 23)); // будний прошедший день без работы
    }
}
