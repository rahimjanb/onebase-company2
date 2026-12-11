namespace OneBase.Application.Sales.Metrics;

/// <summary>
/// Обычный ход месяца вторички: какая доля месячных продаж приходится на каждый день. Продажи идут неравномерно — в начале месяца
/// медленнее, к концу быстрее, в воскресенье вдвое меньше обычного дня (12 месяцев по ноябрь 2026: к 5-му числу продано в среднем 12%
/// месяца, а не 16%, к 10-му — 28%, а не 32%, к 20-му — 60%, а не 65%). Линейный прогноз (факт ÷ дни × дней в месяце) поэтому
/// систематически занижал: на 5-й день — в среднем на 23%, на 10-й — на 14%, на 20-й — на 9%, и с первых дней месяца было «Отстаём».
/// <para>
/// Вес дня = множитель дня недели × множитель десятой части месяца; оба — медианы по закрытым месяцам истории (медиана, а не среднее,
/// чтобы праздничные месяцы — январь, март с Навру́зом — не сдвигали обычный ход). Доля к дню = вес прошедших дней ÷ вес всего месяца.
/// Проверка на 10 месяцах (кривая — только по месяцам до проверяемого): средняя ошибка прогноза на 3-й день 14% (линейно — 33%),
/// на 10-й — 9% (15%), на 20-й — 5,5% (9%).
/// </para>
/// Истории меньше MinMonths закрытых месяцев — кривой нет (Fit — null), считается линейно (Linear: все дни равны).
/// </summary>
public sealed class MonthCurve
{
    /// <summary>Сколько закрытых месяцев истории нужно, чтобы кривой можно было верить.</summary>
    public const int MinMonths = 4;

    /// <summary>Пока продано меньше этой доли обычного месяца (≈ первые 3 дня) — начало месяца: прогноз слишком неточен, цвета нет.</summary>
    public const decimal EarlyShare = 0.10m;

    private const int Parts = 10;

    /// <summary>Множители дня недели: [0] — понедельник … [6] — воскресенье.</summary>
    private readonly decimal[] _weekday;

    /// <summary>Множители десятых частей месяца: [0] — первая десятая (1–3 число), [9] — последняя.</summary>
    private readonly decimal[] _part;

    private MonthCurve(decimal[] weekday, decimal[] part, int months)
    {
        _weekday = weekday;
        _part = part;
        Months = months;
    }

    /// <summary>Все дни равны — прежний линейный расчёт (доля = дни ÷ дней в месяце).</summary>
    public static MonthCurve Linear { get; } = new(Enumerable.Repeat(1m, 7).ToArray(), Enumerable.Repeat(1m, Parts).ToArray(), 0);

    /// <summary>По скольким закрытым месяцам построена кривая; 0 — линейная.</summary>
    public int Months { get; }

    public IReadOnlyList<decimal> WeekdayFactors => _weekday;

    public IReadOnlyList<decimal> PartFactors => _part;

    /// <summary>
    /// Кривая по дневным продажам (кг) закрытых месяцев. Месяц без продаж не в счёт; день без продаж — ноль (воскресенье, праздник).
    /// Меньше MinMonths месяцев — null.
    /// </summary>
    public static MonthCurve? Fit(IEnumerable<(DateOnly Day, decimal Kg)> daily)
    {
        var months = daily
            .GroupBy(x => (x.Day.Year, x.Day.Month))
            .Select(g => (g.Key.Year, g.Key.Month, Days: g.GroupBy(x => x.Day.Day).ToDictionary(d => d.Key, d => d.Sum(x => x.Kg))))
            .Where(m => m.Days.Values.Sum() > 0)
            .ToList();
        if (months.Count < MinMonths)
        {
            return null;
        }

        // День к среднему дню своего месяца: так месяцы разного объёма весят одинаково.
        var ratios = months.SelectMany(m =>
        {
            var n = DateTime.DaysInMonth(m.Year, m.Month);
            var average = m.Days.Values.Sum() / n;
            return Enumerable.Range(1, n).Select(d => (Date: new DateOnly(m.Year, m.Month, d), Ratio: m.Days.GetValueOrDefault(d) / average));
        }).ToList();

        var weekday = Enumerable.Range(0, 7)
            .Select(w => Math.Max(0.05m, Median(ratios.Where(r => WeekdayIndex(r.Date) == w).Select(r => r.Ratio))))
            .ToArray();
        var part = Enumerable.Range(0, Parts)
            .Select(p => Math.Max(0.05m, Median(ratios.Where(r => PartIndex(r.Date) == p).Select(r => r.Ratio / weekday[WeekdayIndex(r.Date)]))))
            .ToArray();
        return new MonthCurve(weekday, part, months.Count);
    }

    /// <summary>Вес дня: множитель дня недели × множитель его десятой части месяца.</summary>
    public decimal Weight(DateOnly day) => _weekday[WeekdayIndex(day)] * _part[PartIndex(day)];

    /// <summary>
    /// Доля обычного месяца, которая должна быть продана к отчётному дню. elapsedDays — прошедшие дни (SalesMath.ElapsedDays): целая часть —
    /// полные дни, дробная — сколько среднего полного дня уже продано сегодня; сегодняшний день засчитывается так же — долей среднего
    /// прошедшего дня, но не больше своего веса (воскресенье «весит» вдвое меньше). Месяц прошёл — 1.
    /// </summary>
    public decimal Share(int year, int month, decimal elapsedDays)
    {
        var n = DateTime.DaysInMonth(year, month);
        if (elapsedDays <= 0)
        {
            return 0;
        }

        if (elapsedDays >= n)
        {
            return 1;
        }

        var weights = Enumerable.Range(1, n).Select(d => Weight(new DateOnly(year, month, d))).ToArray();
        var total = weights.Sum();
        var full = (int)Math.Floor(elapsedDays);
        var part = elapsedDays - full;
        var done = weights.Take(full).Sum();
        if (part > 0)
        {
            var averageDay = full > 0 ? done / full : weights[full];
            done += Math.Min(part * averageDay, weights[full]);
        }

        return total <= 0 ? elapsedDays / n : Math.Clamp(done / total, 0m, 1m);
    }

    /// <summary>
    /// Погрешность прогноза (доля, ±) при доле прошедшего месяца share: 0,1 × √((1 − share) ÷ share) — на 5-й день ≈ ±25%, на 10-й ≈ ±16%,
    /// на 15-й ≈ ±11%, на 20-й ≈ ±8%, к 25-му ≈ ±5%; так разошлись прогноз и итог в 8 из 10 проверенных месяцев. Не больше ±60%.
    /// Месяц не начался — null, прошёл — 0.
    /// </summary>
    public static decimal? Band(decimal share) =>
        share <= 0 ? null : share >= 1 ? 0m : Math.Min(0.6m, 0.1m * (decimal)Math.Sqrt((double)((1 - share) / share)));

    /// <summary>Этап месяца по отчётному дню: start — 1–10 число, middle — 11–20, end — с 21-го.</summary>
    public static string StageOf(int day) => day <= 10 ? MonthStages.Start : day <= 20 ? MonthStages.Middle : MonthStages.End;

    private static int WeekdayIndex(DateOnly day) => ((int)day.DayOfWeek + 6) % 7;

    private static int PartIndex(DateOnly day) => (day.Day - 1) * Parts / DateTime.DaysInMonth(day.Year, day.Month);

    private static decimal Median(IEnumerable<decimal> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0)
        {
            return 1m;
        }

        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}

/// <summary>Этап идущего месяца (MonthCurve.StageOf).</summary>
public static class MonthStages
{
    public const string Start = "start";
    public const string Middle = "middle";
    public const string End = "end";
}
