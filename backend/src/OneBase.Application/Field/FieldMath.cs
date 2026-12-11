namespace OneBase.Application.Field;

/// <summary>Местное время компании (Узбекистан, UTC+5): «сегодня», рабочий день, дата снимка.</summary>
public static class FieldClock
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(5);

    public static DateTimeOffset Now => DateTimeOffset.UtcNow.ToOffset(Offset);
    public static DateOnly Today => DateOnly.FromDateTime(Now.DateTime);

    /// <summary>Местное время суток — для сроков задач со временем («сегодня до 15:00»).</summary>
    public static TimeOnly TimeOfDay => TimeOnly.FromDateTime(Now.DateTime);

    /// <summary>Начало местного дня в UTC — для сравнения с timestamptz (Npgsql пишет только UTC).</summary>
    public static DateTimeOffset DayStartUtc(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), Offset).ToUniversalTime();

    /// <summary>Местная дата момента.</summary>
    public static DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(Offset).DateTime);
}

/// <summary>KPI: рабочие дни, темп плана, прогноз, статус агента за день.</summary>
public static class FieldKpi
{
    /// <summary>Рабочие дни месяца: понедельник — суббота (полевые продажи работают шесть дней).</summary>
    public static int WorkingDays(int year, int month) =>
        Enumerable.Range(1, DateTime.DaysInMonth(year, month)).Count(d => new DateTime(year, month, d).DayOfWeek != DayOfWeek.Sunday);

    /// <summary>Сколько рабочих дней прошло к концу дня date (включительно).</summary>
    public static int ElapsedWorkingDays(DateOnly date) =>
        Enumerable.Range(1, date.Day).Count(d => new DateTime(date.Year, date.Month, d).DayOfWeek != DayOfWeek.Sunday);

    public static decimal? Share(decimal fact, decimal? plan) => plan is > 0 ? fact / plan.Value : null;

    /// <summary>План на день: месячный ÷ рабочие дни.</summary>
    public static decimal? DailyPlan(decimal? monthPlan, int year, int month) => monthPlan is > 0 ? monthPlan.Value / WorkingDays(year, month) : null;

    /// <summary>Ожидаемая доля плана к дате при ровном темпе.</summary>
    public static decimal ExpectedShare(DateOnly date) => (decimal)ElapsedWorkingDays(date) / WorkingDays(date.Year, date.Month);

    /// <summary>Прогноз на конец месяца по текущему темпу.</summary>
    public static decimal? Forecast(decimal factToDate, DateOnly date)
    {
        var elapsed = ElapsedWorkingDays(date);
        return elapsed == 0 ? null : factToDate / elapsed * WorkingDays(date.Year, date.Month);
    }

    /// <summary>Отставание от темпа в процентных пунктах (положительное — отстаёт).</summary>
    public static decimal? BehindPace(decimal factToDate, decimal? monthPlan, DateOnly date) =>
        Share(factToDate, monthPlan) is { } share ? (ExpectedShare(date) - share) * 100 : null;

    public enum AgentDayStatus
    {
        NotStarted,
        OnRoute,
        OnVisit,
        Finished,
        Problem,
    }

    /// <summary>
    /// Статус агента за день. «Проблема» — пропущено больше трети маршрута или к вечеру нет ни визитов, ни заказов.
    /// </summary>
    /// <param name="restDay">Нерабочий день (воскресенье): без визитов и заказов — «не начинал», а не проблема.</param>
    public static AgentDayStatus DayStatus(bool visitInProgress, int plannedPoints, int visitedPoints, int skippedPoints, int ordersToday, int visitsToday, bool isPast, int localHour,
        bool restDay = false)
    {
        if (visitInProgress)
        {
            return AgentDayStatus.OnVisit;
        }

        if (plannedPoints > 0 && skippedPoints * 3 > plannedPoints)
        {
            return AgentDayStatus.Problem;
        }

        if (plannedPoints > 0 && visitedPoints + skippedPoints >= plannedPoints)
        {
            return AgentDayStatus.Finished;
        }

        if (visitsToday == 0 && ordersToday == 0)
        {
            return !restDay && (isPast || localHour >= 14) ? AgentDayStatus.Problem : AgentDayStatus.NotStarted;
        }

        return isPast ? AgentDayStatus.Finished : AgentDayStatus.OnRoute;
    }
}
