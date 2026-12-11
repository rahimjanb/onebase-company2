using System.Security.Cryptography;
using System.Text;
using OneBase.Application.Analytik.Query;

namespace OneBase.AI.Analytik.Pulse;

/// <summary>Новизна события: множитель веса, новость ли это и какой день подряд событие в пульсе.</summary>
public sealed record PulseNovelty(double Factor, bool Fresh, int Streak);

/// <summary>
/// Отбор событий «Пульса» — без вызова модели, только по данным. Каждый кандидат получает вес: уровень × (0,5 + сила отклонения) × новизна.
/// Новизна — против пульсов прошлых 7 дней по ключу события: впервые — 1; уровень сменился — 0,95 (хуже или «хорошо») или 0,8 (легче);
/// значение сдвинулось на 10%+ — 0,7; вернулось после паузы в 3+ дня — 0,8; то же самое, что вчера, — 0,3 (критичное — 0,5). Так пульс
/// не повторяется изо дня в день: неизменное уходит вниз или выпадает, а наверх поднимается то, что изменилось. Критичное не прячется,
/// но и не становится главным второй день подряд, если не стало хуже. Каждый отдел, по которому есть данные, получает хотя бы одно событие.
/// </summary>
public static class PulseComposer
{
    public const int MaxEvents = 12;
    public const int MaxWithCoverage = 14;
    public const int MaxPerDepartment = 3;
    public const int CarouselSize = 5;
    public const double MinScore = 0.65;

    /// <summary>Сколько дней назад смотреть пульсы для новизны.</summary>
    public const int HistoryDays = 7;

    public static double Weight(string level) => level switch
    {
        PulseLevels.Critical => 4,
        PulseLevels.Warning => 3,
        PulseLevels.Good => 2.2,
        _ => 1,
    };

    /// <summary>Короткий устойчивый id события по ключу (для ссылки /analytik/pulse?event=…).</summary>
    public static string IdOf(string key) => "e" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..10].ToLowerInvariant();

    public static PulseNovelty NoveltyOf(PulseEvent e, IReadOnlyList<PulseHistoryEntry> history, DateOnly date)
    {
        var past = history.Where(h => h.Key == e.Key && h.Date < date).OrderByDescending(h => h.Date).ToList();
        if (past.Count == 0)
        {
            return new PulseNovelty(1.0, true, 1);
        }

        var days = past.Select(p => p.Date).ToHashSet();
        var streak = 1;
        for (var d = date.AddDays(-1); days.Contains(d); d = d.AddDays(-1))
        {
            streak++;
        }

        var last = past[0];
        if (last.Level != e.Level)
        {
            var worse = PulseLevels.Rank(e.Level) > PulseLevels.Rank(last.Level) && e.Level is PulseLevels.Critical or PulseLevels.Warning;
            return new PulseNovelty(worse || e.Level == PulseLevels.Good ? 0.95 : 0.8, true, streak);
        }

        if (e.Value is { } value && last.Value is { } before && Math.Abs(value - before) >= Math.Max(Math.Abs(before) * 0.10m, 0.0001m))
        {
            return new PulseNovelty(0.7, true, streak);
        }

        if (date.DayNumber - last.Date.DayNumber >= 3)
        {
            return new PulseNovelty(0.8, true, streak);
        }

        return new PulseNovelty(e.Level == PulseLevels.Critical ? 0.5 : 0.3, false, streak);
    }

    /// <summary>
    /// Отбор и порядок: веса с новизной, не больше 3 событий отдела и 12 всего (некритичные — только с весом от 0,65), затем по одному
    /// событию каждого отдела без событий (до 14), главное событие дня. Ключи-дубли — остаётся самый важный.
    /// </summary>
    public static IReadOnlyList<PulseCandidate> Select(IReadOnlyList<PulseCandidate> candidates, IReadOnlyList<PulseHistoryEntry> history, DateOnly date)
    {
        var scored = candidates
            .GroupBy(c => c.Key, StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(c => PulseLevels.Rank(c.Event.Level)).ThenByDescending(c => c.Strength).First())
            .Select(c =>
            {
                var n = NoveltyOf(c.Event, history, date);
                var score = Weight(c.Event.Level) * (0.5 + Math.Clamp(c.Strength, 0, 1.5)) * n.Factor;
                return c with { Event = c.Event with { Score = Math.Round(score, 3), Fresh = n.Fresh, Streak = n.Streak, IsHero = false } };
            })
            .OrderByDescending(c => c.Event.Score)
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .ToList();

        var picked = new List<PulseCandidate>();
        int Count(string department) => picked.Count(p => p.Event.Department == department);
        foreach (var c in scored)
        {
            if (picked.Count >= MaxEvents)
            {
                break;
            }

            if (Count(c.Event.Department) >= MaxPerDepartment || (c.Event.Level != PulseLevels.Critical && c.Event.Score < MinScore))
            {
                continue;
            }

            picked.Add(c);
        }

        foreach (var department in PulseDepartments.All)
        {
            if (picked.Count >= MaxWithCoverage)
            {
                break;
            }

            if (Count(department.Code) == 0 && scored.FirstOrDefault(c => c.Event.Department == department.Code) is { } best)
            {
                picked.Add(best);
            }
        }

        var heroKey = HeroOf(picked, history, date);
        return picked
            .Select(c => c.Key == heroKey ? AsHero(c) : c)
            .OrderBy(c => c.Event, EventOrder.Instance)
            .ToList();
    }

    /// <summary>
    /// Главное событие дня: самое весомое новое критичное или «внимание»; если новых нет — самое весомое из них, но не вчерашнее главное;
    /// если проблем нет — самое весомое «хорошо»; иначе первое.
    /// </summary>
    private static string? HeroOf(IReadOnlyList<PulseCandidate> picked, IReadOnlyList<PulseHistoryEntry> history, DateOnly date)
    {
        var yesterdayHero = history.Where(h => h.Hero && h.Date == date.AddDays(-1)).Select(h => h.Key).ToHashSet(StringComparer.Ordinal);
        var ordered = picked.OrderByDescending(c => c.Event.Score).ToList();
        bool Problem(PulseCandidate c) => c.Event.Level is PulseLevels.Critical or PulseLevels.Warning;
        return (ordered.FirstOrDefault(c => Problem(c) && c.Event.Fresh)
                ?? ordered.FirstOrDefault(c => Problem(c) && !yesterdayHero.Contains(c.Key))
                ?? ordered.FirstOrDefault(c => c.Event.Level == PulseLevels.Good && c.Event.Fresh)
                ?? ordered.FirstOrDefault(c => !yesterdayHero.Contains(c.Key))
                ?? ordered.FirstOrDefault())?.Key;
    }

    /// <summary>Главное событие рисуется крупно: если среди вариантов есть «было — стало» столбцами (compare_columns) — берётся он.</summary>
    private static PulseCandidate AsHero(PulseCandidate c)
    {
        var columns = c.Event.Viz?.Type == "compare_columns" ? c.Event.Viz : c.VizOptions.FirstOrDefault(v => v.Type == "compare_columns");
        return c with { Event = c.Event with { IsHero = true, Viz = columns ?? c.Event.Viz } };
    }

    /// <summary>Порядок показа: critical → warning → good → info; внутри уровня — срочные, новые, затем по весу.</summary>
    public static IReadOnlyList<PulseEvent> Order(IEnumerable<PulseEvent> events) => events.OrderBy(e => e, EventOrder.Instance).ToList();

    private sealed class EventOrder : IComparer<PulseEvent>
    {
        public static readonly EventOrder Instance = new();

        public int Compare(PulseEvent? a, PulseEvent? b)
        {
            if (a is null || b is null)
            {
                return a is null ? (b is null ? 0 : 1) : -1;
            }

            var c = PulseLevels.Rank(b.Level).CompareTo(PulseLevels.Rank(a.Level));
            if (c != 0)
            {
                return c;
            }

            c = b.Urgent.CompareTo(a.Urgent);
            if (c != 0)
            {
                return c;
            }

            c = b.Fresh.CompareTo(a.Fresh);
            if (c != 0)
            {
                return c;
            }

            c = b.Score.CompareTo(a.Score);
            return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
        }
    }

    /// <summary>Карусель сайдбара: срочные (новые сверху), главное, дальше по порядку показа — до 5 событий.</summary>
    public static IReadOnlyList<PulseEvent> Carousel(IReadOnlyList<PulseEvent> events)
    {
        var urgent = events.Where(e => e.Urgent).OrderByDescending(e => e.OccurredAt);
        var hero = events.Where(e => e.IsHero && !e.Urgent);
        return urgent.Concat(hero).Concat(Order(events.Where(e => !e.Urgent && !e.IsHero))).Take(CarouselSize).ToList();
    }

    /// <summary>«День в двух словах» кодом: заголовки трёх главных событий (сначала проблемы и успехи, потом инфо).</summary>
    public static string Summary(IReadOnlyList<PulseEvent> events)
    {
        if (events.Count == 0)
        {
            return "Заметных изменений по вашим разделам нет.";
        }

        var ordered = Order(events);
        var top = ordered.Where(e => e.Level != PulseLevels.Info).Take(3).ToList();
        if (top.Count == 0)
        {
            top = ordered.Take(2).ToList();
        }

        return string.Join(". ", top.Select(e => e.Title.TrimEnd('.'))) + ".";
    }

    /// <summary>План на день кодом: действия самых важных проблем (до 4) — «Связаться с ТП региона: Бекобод: продажи упали на 41%».</summary>
    public static IReadOnlyList<PulsePlanItem> Plan(IReadOnlyList<PulseEvent> events) =>
        Order(events).Where(e => e.Level is PulseLevels.Critical or PulseLevels.Warning && e.Action is not null).Take(4)
            .Select(e => new PulsePlanItem($"{e.Action!.Label} — {e.Title}", e.Id)).ToList();

    public static PulseCounts Counts(IReadOnlyList<PulseEvent> events) => new(
        events.Count(e => e.Level == PulseLevels.Critical), events.Count(e => e.Level == PulseLevels.Warning),
        events.Count(e => e.Level == PulseLevels.Good), events.Count(e => e.Level == PulseLevels.Info), events.Count);

    /// <summary>Видит ли читатель событие: право события и — для цифр всей компании по продажам и финансам — доступ ко всей организации.</summary>
    public static bool Visible(PulseEvent e, AnalytikPrincipal p) =>
        (e.RequiredPermission is null || p.HasAny(e.RequiredPermission.Split('|', StringSplitOptions.RemoveEmptyEntries)))
        && !(e.SalesScoped && p.Sales.Restricted);

    /// <summary>
    /// Пульс для читателя: только видимые ему события. Если часть скрыта — «день в двух словах» и план собираются кодом по видимым
    /// (текст модели мог упоминать скрытые цифры).
    /// </summary>
    public static PulseView View(Guid id, PulseDoc doc, AnalytikPrincipal p, DateOnly? prev, DateOnly? next, bool canRebuild, bool canSend)
    {
        var visible = doc.Events.Where(e => Visible(e, p)).ToList();
        var partial = visible.Count < doc.Events.Count;
        var ids = visible.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var summary = partial ? Summary(visible) : doc.Summary;
        var plan = partial ? Plan(visible) : doc.Plan.Where(i => i.EventId is null || ids.Contains(i.EventId)).ToList();
        return new PulseView(id, doc.Date, doc.DataDay, doc.Label, doc.DataLabel, doc.GeneratedAt, doc.Trigger, summary, doc.AiWritten,
            doc.AiWritten && !partial, doc.AiNote, Counts(visible), Order(visible), plan, prev, next, partial, canRebuild, canSend, doc.Notes);
    }

    public static PulseFeed Feed(Guid id, PulseDoc doc, AnalytikPrincipal p)
    {
        var visible = doc.Events.Where(e => Visible(e, p)).ToList();
        return new PulseFeed(id, doc.Date, doc.Label, doc.GeneratedAt, visible.Count, visible.Any(e => e.Level == PulseLevels.Critical), doc.AiWritten,
            Carousel(visible));
    }

    /// <summary>История для новизны из прошлых пульсов (каждый день — последний собранный пульс дня).</summary>
    public static IReadOnlyList<PulseHistoryEntry> History(IEnumerable<PulseDoc> docs) =>
        docs.GroupBy(d => d.Date).Select(g => g.OrderByDescending(d => d.GeneratedAt).First())
            .SelectMany(d => d.Events.Select(e => new PulseHistoryEntry(e.Key, d.Date, e.Level, e.Value, e.IsHero)))
            .ToList();
}
