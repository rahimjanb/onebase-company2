namespace OneBase.Application.Workflow;

/// <summary>
/// Сроки этапов и ожиданий по времени компании (Ташкент, UTC+5): календарные дни или рабочие (пн–пт без праздников из настроек), плюс часы.
/// </summary>
public static class WorkflowCalendar
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(5);

    public static bool IsWorkday(DateOnly day, IReadOnlySet<DateOnly> holidays) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.Contains(day);

    /// <summary>Дата + N дней: календарных или рабочих (рабочие — следующий рабочий день считается первым). N может быть отрицательным.</summary>
    public static DateOnly AddDays(DateOnly day, int days, bool business, IReadOnlySet<DateOnly> holidays)
    {
        if (!business || days == 0)
        {
            return day.AddDays(days);
        }

        var step = days > 0 ? 1 : -1;
        var left = Math.Abs(days);
        var d = day;
        while (left > 0)
        {
            d = d.AddDays(step);
            if (IsWorkday(d, holidays))
            {
                left--;
            }
        }

        return d;
    }

    /// <summary>Момент + дни (календарные или рабочие, время суток сохраняется) + часы; null — срок не задан.</summary>
    public static DateTimeOffset? Due(DateTimeOffset from, int? days, int? hours, bool business, IReadOnlySet<DateOnly> holidays)
    {
        if (days is not > 0 && hours is not > 0)
        {
            return null;
        }

        var local = from.ToOffset(Offset);
        var date = AddDays(DateOnly.FromDateTime(local.DateTime), days ?? 0, business, holidays);
        var at = new DateTimeOffset(date.ToDateTime(TimeOnly.FromDateTime(local.DateTime)), Offset);
        return at.AddHours(hours ?? 0).ToUniversalTime();
    }

    /// <summary>Начало дня по времени компании (для ожидания «до даты»).</summary>
    public static DateTimeOffset DayStart(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), Offset).ToUniversalTime();

    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(Offset).DateTime);
}
