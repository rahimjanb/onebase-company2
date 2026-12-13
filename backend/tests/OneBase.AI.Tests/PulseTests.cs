using OneBase.AI.Analytik;
using OneBase.AI.Analytik.Pulse;
using OneBase.Application.Analytik.Query;
using OneBase.Application.Security;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// «Пульс компании» без базы: числа по-русски, новизна (второй день подряд — не те же новости), отбор и главное событие, права читателя,
/// проверка чисел в ответе модели, текст для Telegram, расписание.
/// </summary>
public sealed class PulseTests
{
    private static readonly DateOnly Day = new(2026, 12, 6);
    private static readonly DateTimeOffset At = new(2026, 12, 6, 3, 0, 0, TimeSpan.Zero);

    private static PulseCandidate C(string key, string level, string department = "sales", double strength = 0.5, decimal? value = null, string? title = null,
        PulseViz? viz = null, IReadOnlyList<PulseViz>? options = null, string? permission = Permissions.SalesRead, bool scoped = true)
    {
        var d = PulseDepartments.Of(department)!;
        var t = title ?? $"Событие {key}";
        var e = new PulseEvent(PulseComposer.IdOf(key), key, level, d.Code, d.Name, null, d.Icon, t, new PulseMetric("110 млн сум", "−41%", level),
            "За 7 дней по 5 декабря: 8,4 т против 14,2 т неделей раньше.", ["3 из 9 ТП не делали заказов 5+ дней"],
            new PulseAction("Связаться с ТП региона", "/sales/regions/x"), viz ?? new PulseViz("trend_bars", Points: [new("эта", 8400, "8,4 т")]), At, permission, scoped,
            value, TaskDepartment: d.TaskDepartment);
        var all = new List<PulseViz> { e.Viz! };
        all.AddRange(options ?? []);
        return new PulseCandidate(e, strength, all, [t, e.Description, .. e.Reasons]);
    }

    private static PulseHistoryEntry H(string key, int daysAgo, string level, decimal? value = null, bool hero = false) =>
        new(key, Day.AddDays(-daysAgo), level, value, hero);

    // ---- числа ----

    [Fact]
    public void Numbers_are_written_the_russian_way()
    {
        Assert.Equal("8,77 млрд сум", PulseFormat.Money(8_770_000_000m));
        Assert.Equal("186 млн сум", PulseFormat.Money(186_000_000m));
        Assert.Equal("2,72 млн", PulseFormat.Money(2_720_000m, unit: false));
        Assert.Equal("950 тыс. сум", PulseFormat.Money(950_000m));
        Assert.Equal("41,2 т", PulseFormat.Kg(41_200m));
        Assert.Equal("186 т", PulseFormat.Kg(186_000m));
        Assert.Equal("860 кг", PulseFormat.Kg(860m));
        Assert.Equal("−41%", PulseFormat.Change(-41.2m));
        Assert.Equal("+4,5%", PulseFormat.Change(4.5m));
        Assert.Equal("+9 п.п.", PulseFormat.Points(9m));
        Assert.Equal("1 240", PulseFormat.Int(1240));
        Assert.Equal("заказа", PulseFormat.Plural(3, "заказ", "заказа", "заказов"));
        Assert.Equal("заказов", PulseFormat.Plural(12, "заказ", "заказа", "заказов"));
        Assert.Equal("заказ", PulseFormat.Plural(21, "заказ", "заказа", "заказов"));
    }

    // ---- новизна ----

    [Fact]
    public void Novelty_drops_what_was_already_said_and_keeps_what_changed()
    {
        var e = C("sales.region.down:a", PulseLevels.Warning, value: -20).Event;
        Assert.Equal(new PulseNovelty(1.0, true, 1), PulseComposer.NoveltyOf(e, [], Day));

        // Вчера то же самое — не новость, второй день подряд.
        Assert.Equal(new PulseNovelty(0.3, false, 2), PulseComposer.NoveltyOf(e, [H(e.Key, 1, PulseLevels.Warning, -21)], Day));

        // Стало хуже — снова новость.
        var worse = PulseComposer.NoveltyOf(e with { Level = PulseLevels.Critical }, [H(e.Key, 1, PulseLevels.Warning, -21)], Day);
        Assert.True(worse.Fresh);
        Assert.Equal(0.95, worse.Factor);

        // Цифра сдвинулась на 10%+ — новость.
        Assert.Equal(new PulseNovelty(0.7, true, 3), PulseComposer.NoveltyOf(e with { Value = -35 },
            [H(e.Key, 1, PulseLevels.Warning, -21), H(e.Key, 2, PulseLevels.Warning, -20)], Day));

        // Вернулось после паузы.
        Assert.Equal(new PulseNovelty(0.8, true, 1), PulseComposer.NoveltyOf(e, [H(e.Key, 4, PulseLevels.Warning, -20)], Day));
    }

    [Fact]
    public void Two_days_in_a_row_do_not_show_the_same_news()
    {
        // Одни и те же данные два дня подряд: на второй день повторы уходят вниз или выпадают, наверху — новое.
        var monday = new[]
        {
            C("sales.region.down:a", PulseLevels.Warning, strength: 0.8, value: -25),
            C("sales.akb", PulseLevels.Good, strength: 0.4, value: 1200),
            C("sales.plan:2026-12:95", PulseLevels.Info, strength: 0.2, value: 97),
            C("warehouse.writeoffs", PulseLevels.Warning, "warehouse", 0.6, 12, permission: Permissions.ProcurementRead, scoped: false),
        };
        var first = PulseComposer.Select(monday, [], Day.AddDays(-1));
        var history = PulseComposer.History([Doc(Day.AddDays(-1), first.Select(c => c.Event).ToList())]);

        var tuesday = monday.Append(C("finance.payments.down", PulseLevels.Warning, "finance", 0.5, -25, permission: Permissions.FinanceRead)).ToArray();
        var second = PulseComposer.Select(tuesday, history, Day);

        Assert.Equal(4, first.Count);
        Assert.All(first, c => Assert.True(c.Event.Fresh));
        // Неизменная «инфо» и неизменное «хорошо» не повторяются, новое — главное.
        Assert.DoesNotContain(second, c => c.Key == "sales.plan:2026-12:95");
        Assert.DoesNotContain(second, c => c.Key == "sales.akb");
        var hero = Assert.Single(second, c => c.Event.IsHero);
        Assert.Equal("finance.payments.down", hero.Key);
        // Повторяющиеся проблемы остаются, но помечены вторым днём и идут после новых.
        var repeated = Assert.Single(second, c => c.Key == "sales.region.down:a");
        Assert.False(repeated.Event.Fresh);
        Assert.Equal(2, repeated.Event.Streak);
        Assert.True(second.ToList().FindIndex(c => c.Key == "finance.payments.down") < second.ToList().FindIndex(c => c.Key == "sales.region.down:a"));
    }

    private static PulseDoc Doc(DateOnly date, IReadOnlyList<PulseEvent> events) =>
        new(date, date.AddDays(-1), PulseFormat.Day(date), PulseFormat.Day(date.AddDays(-1)), At, "schedule", PulseComposer.Summary(events), false, null, events,
            PulseComposer.Plan(events), new Dictionary<string, decimal>(), []);

    // ---- отбор ----

    [Fact]
    public void Selection_caps_departments_covers_every_department_and_picks_a_problem_as_hero()
    {
        var candidates = new List<PulseCandidate>();
        for (var i = 0; i < 6; i++)
        {
            candidates.Add(C($"sales.region.down:{i}", PulseLevels.Warning, strength: 0.5 + i / 10.0, value: -20 - i));
        }

        candidates.Add(C("warehouse.receipts:2026-12-05", PulseLevels.Info, "warehouse", 0.1, permission: Permissions.ProcurementRead, scoped: false));
        var columns = new PulseViz("compare_columns", Prev: new(186, "186 млн"), Curr: new(110, "110 млн"), Delta: "−41%");
        candidates.Add(C("finance.payments.down", PulseLevels.Critical, "finance", 0.9, -69, options: [columns], permission: Permissions.FinanceRead));

        var picked = PulseComposer.Select(candidates, [], Day);

        Assert.Equal(PulseComposer.MaxPerDepartment, picked.Count(c => c.Event.Department == "sales"));
        // Слабое «инфо» склада ниже порога, но отдел без событий получает своё.
        Assert.Contains(picked, c => c.Key == "warehouse.receipts:2026-12-05");
        var hero = Assert.Single(picked, c => c.Event.IsHero);
        Assert.Equal("finance.payments.down", hero.Key);
        Assert.Equal("compare_columns", hero.Event.Viz!.Type);
        // Порядок: критичное первым, «инфо» последним.
        Assert.Equal(PulseLevels.Critical, picked[0].Event.Level);
        Assert.Equal(PulseLevels.Info, picked[^1].Event.Level);
    }

    [Fact]
    public void Yesterdays_hero_does_not_lead_again_unless_it_got_worse()
    {
        var a = C("sales.region.down:a", PulseLevels.Critical, strength: 1.0, value: -40);
        var b = C("sales.region.down:b", PulseLevels.Warning, strength: 0.3, value: -16);
        var history = new[] { H(a.Key, 1, PulseLevels.Critical, -40, hero: true), H(b.Key, 1, PulseLevels.Warning, -16) };

        var picked = PulseComposer.Select([a, b], history, Day);

        Assert.Equal(b.Key, Assert.Single(picked, c => c.Event.IsHero).Key);
    }

    // ---- права ----

    [Fact]
    public void Reader_sees_only_permitted_events_and_a_summary_rebuilt_from_them()
    {
        var events = PulseComposer.Select(
        [
            C("sales.region.down:a", PulseLevels.Critical, title: "Бекобод: продажи упали на 41%"),
            C("warehouse.writeoffs", PulseLevels.Warning, "warehouse", title: "Списания выросли на 60%", permission: Permissions.ProcurementRead, scoped: false),
        ], [], Day).Select(c => c.Event).ToList();
        var doc = Doc(Day, events) with { Summary = "Бекобод просел на 41%, списания выросли.", AiWritten = true };

        var warehouseOnly = new AnalytikPrincipal(Guid.NewGuid(), new HashSet<string> { Permissions.AnalytikUse, Permissions.ProcurementRead, Permissions.SalesRead },
            new SalesRowScope(SalesRowScope.RegionLevel, [], [Guid.NewGuid()], [], null, "Ташкент"));
        var view = PulseComposer.View(Guid.NewGuid(), doc, warehouseOnly, null, null, false, false);

        Assert.Equal("warehouse.writeoffs", Assert.Single(view.Events).Key);
        Assert.True(view.Partial);
        Assert.False(view.SummaryByAi);
        Assert.DoesNotContain("Бекобод", view.Summary);
        Assert.All(view.Plan, p => Assert.Equal(view.Events[0].Id, p.EventId));
        Assert.Equal(new PulseCounts(0, 1, 0, 0, 1), view.Counts);

        var director = new AnalytikPrincipal(Guid.NewGuid(), new HashSet<string> { Permissions.AnalytikUse, Permissions.ProcurementRead, Permissions.SalesRead },
            SalesRowScope.Organization);
        var full = PulseComposer.View(Guid.NewGuid(), doc, director, null, null, true, false);
        Assert.Equal(2, full.Events.Count);
        Assert.Equal(doc.Summary, full.Summary);
        Assert.True(full.SummaryByAi);
    }

    // ---- модель ----

    [Fact]
    public void Model_texts_are_taken_only_when_every_number_comes_from_the_data()
    {
        var a = C("sales.region.down:a", PulseLevels.Critical, title: "Бекобод: продажи упали на 41%");
        var trend = a.Event.Viz!;
        var bars = new PulseViz("compare_bars", Prev: new(14200, "14,2 т", "прошлые 7 дней"), Curr: new(8400, "8,4 т", "последние 7 дней"));
        a = a with { VizOptions = [trend, bars] };
        var b = C("warehouse.writeoffs", PulseLevels.Warning, "warehouse", title: "Списания выросли на 60%", permission: Permissions.ProcurementRead, scoped: false);
        var picked = PulseComposer.Select([a, b], [], Day);
        var events = picked.Select(c => c.Event).ToList();
        var fallback = new PulseDraft(PulseComposer.Summary(events), events, PulseComposer.Plan(events), false, null);
        var ida = PulseComposer.IdOf(a.Key);
        var idb = PulseComposer.IdOf(b.Key);
        var answer = $$"""
            ```json
            {"summary":"Бекобод просел на 41% (8,4 т против 14,2 т).","hero":"{{ida}}",
             "events":[
               {"id":"{{ida}}","title":"Бекобод: −41% за неделю","description":"Продажи 8,4 т вместо 14,2 т неделей раньше.","reasons":["3 из 9 ТП молчат 5+ дней"],"viz":"compare_bars"},
               {"id":"{{idb}}","title":"Списаний на 75% больше","description":"У конкурента скидка 12%.","reasons":[],"viz":"waffle"}],
             "plan":[{"text":"Позвонить 3 ТП Бекобода","eventId":"{{ida}}"},{"text":"Разобрать 15 списаний","eventId":"{{idb}}"}]}
            ```
            """;

        var draft = PulseWriter.Apply(answer, picked, fallback, new DateOnly(2026, 12, 5));

        Assert.True(draft.AiWritten);
        Assert.Equal("Бекобод просел на 41% (8,4 т против 14,2 т).", draft.Summary);
        var ea = draft.Events.Single(e => e.Id == ida);
        var eb = draft.Events.Single(e => e.Id == idb);
        Assert.Equal("Бекобод: −41% за неделю", ea.Title);
        Assert.Equal(["3 из 9 ТП молчат 5+ дней"], ea.Reasons);
        // Выдуманные 75% и 12% — текст кода остаётся; инфографики, которой нет среди вариантов, нет.
        Assert.Equal("Списания выросли на 60%", eb.Title);
        Assert.Equal(b.Event.Description, eb.Description);
        Assert.Equal("trend_bars", eb.Viz!.Type);
        // «15 списаний» — числа нет в данных: пункт плана отброшен.
        Assert.Equal("Позвонить 3 ТП Бекобода", Assert.Single(draft.Plan).Text);
    }

    [Fact]
    public void Model_answer_out_of_format_falls_back_to_code_texts()
    {
        var picked = PulseComposer.Select([C("sales.akb", PulseLevels.Good)], [], Day);
        var events = picked.Select(c => c.Event).ToList();
        var fallback = new PulseDraft(PulseComposer.Summary(events), events, PulseComposer.Plan(events), false, null);

        var draft = PulseWriter.Apply("Извините, не могу.", picked, fallback, Day);

        Assert.False(draft.AiWritten);
        Assert.Equal(fallback.Summary, draft.Summary);
        Assert.NotNull(draft.AiNote);
    }

    [Fact]
    public void Numbers_in_text_are_compared_regardless_of_spaces_commas_and_signs()
    {
        Assert.Equal(new HashSet<string> { "1240", "8.77", "41", "5" }, PulseWriter.Numbers("1 240 точек, 8,77 млрд, −41% за 5 дней").ToHashSet());
    }

    // ---- Telegram и расписание ----

    [Fact]
    public void Telegram_text_has_summary_events_and_plan_within_the_message_limit()
    {
        var events = Enumerable.Range(0, 40).Select(i => C($"k{i}", PulseLevels.Warning, title: $"Регион {i}: продажи упали на 20%").Event).ToList();
        var doc = Doc(Day, events);
        var view = PulseComposer.View(Guid.NewGuid(), doc, AnalytikPrincipal.SystemPrincipal, null, null, true, true);

        var text = PulseService.TelegramText(view);

        Assert.StartsWith("Пульс компании — 6 декабря (данные за 5 декабря)", text);
        Assert.Contains(doc.Summary, text);
        Assert.Contains("и ещё", text);
        Assert.True(text.Length <= 4096);
    }

    [Fact]
    public void Pulse_is_due_every_morning_right_after_the_daily_report()
    {
        var tuesday = new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero); // 08:00 Ташкент
        var names = AnalytikWorker.Due(tuesday, "07:30").Select(j => $"{j.Name}:{j.PeriodKey}").ToList();
        Assert.Equal(names.IndexOf("daily:2026-12-08") + 1, names.IndexOf("pulse:2026-12-08"));
        Assert.DoesNotContain(AnalytikWorker.Due(new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.Zero), "07:30"), j => j.Name == "pulse");
    }
}
