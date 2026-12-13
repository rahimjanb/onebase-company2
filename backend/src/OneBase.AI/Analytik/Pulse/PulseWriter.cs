using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OneBase.AI.Gateway;
using OneBase.AI.Llm;
using OneBase.Domain.AI;

namespace OneBase.AI.Analytik.Pulse;

/// <summary>Тексты пульса: «день в двух словах», события, план; AiWritten — что-то из этого написала модель; AiNote — почему модель не участвовала.</summary>
public sealed record PulseDraft(string Summary, IReadOnlyList<PulseEvent> Events, IReadOnlyList<PulsePlanItem> Plan, bool AiWritten, string? AiNote);

/// <summary>
/// AI-шаг «Пульса»: модель получает уже отобранные события с фактами и вариантами инфографики и пишет короткие тексты, выбирает главное
/// событие, инфографику из подготовленных вариантов и план на день — строго JSON. Цифры модель не считает: каждое число в её тексте
/// сверяется с числами входных данных этого события (для «дня в двух словах» — всех событий); не сошлось — остаётся текст кода. Модель
/// выключена (Analytik:Pulse:AiEnabled = false), не настроена, заблокирована (Ai:Safety) или ответила не по формату — пульс собирается
/// кодом целиком, с пометкой. Один вызов в день (и при ручном пересборе).
/// </summary>
public sealed class PulseWriter(IAiGateway gateway, IConfiguration config, ILogger<PulseWriter> logger)
{
    public const string Purpose = "analytik.pulse";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public const string Prompt = """
        Ты — аналитик компании — дилера оборудования для пищевой промышленности в Узбекистане. Тебе дают события дня по отделам, уже найденные кодом по данным
        OneBase: уровень, цифры, факты, варианты инфографики. Твоя работа — написать короткие понятные тексты для руководителя и план на день.

        Правила:
        1. Используй ТОЛЬКО числа, которые есть во входных данных этого события (title, metric, description, reasons, facts, scope). Не считай новых
           чисел, не округляй по-другому, не меняй единицы. Для summary — только числа из событий.
        2. Не придумывай причин и внешних обстоятельств (конкуренты, погода, праздники), если их нет в фактах. reasons — только переформулировка
           фактов этого события; фактов нет — пустой список.
        3. title — до 40 символов: что случилось и главная цифра. description — одно предложение. reasons — 0–4 коротких пункта.
        4. viz — один тип из vizOptions этого события: доля → waffle, проценты → ring, ряд недель или дней → trend_bars, две суммы → compare_bars,
           люди → people, прогресс плана → segments, разбивка по отделам или людям → ranking, серия дней → streak, главное событие → compare_columns.
        5. hero — id одного самого важного события дня: проблема важнее успеха, новое важнее повторяющегося (fresh = false — уже было вчера).
        6. summary — «день в двух словах»: 1–3 предложения о главном по всем отделам.
        7. plan — 3–4 конкретных действия на сегодня, каждое с eventId своего события.
        8. Пиши по-русски, деловым языком, без эмодзи и восклицательных знаков. Не повторяй вчерашние формулировки (yesterday).
        Ответ — только JSON без пояснений:
        {"summary":"…","hero":"<id>","events":[{"id":"…","title":"…","description":"…","reasons":["…"],"viz":"<type>"}],"plan":[{"text":"…","eventId":"…"}]}
        """;

    public static bool Enabled(IConfiguration config) => !bool.TryParse(config["Analytik:Pulse:AiEnabled"], out var on) || on;

    public async Task<PulseDraft> WriteAsync(DateOnly dataDay, IReadOnlyList<PulseCandidate> picked, IReadOnlyList<string> yesterday, CancellationToken ct)
    {
        var events = picked.Select(c => c.Event).ToList();
        var fallback = new PulseDraft(PulseComposer.Summary(events), events, PulseComposer.Plan(events), false, null);
        if (events.Count == 0)
        {
            return fallback;
        }

        if (!Enabled(config))
        {
            return fallback with { AiNote = "AI для пульса выключен (Analytik:Pulse:AiEnabled) — тексты собраны по правилам." };
        }

        try
        {
            var readiness = await gateway.GetReadinessAsync(ct);
            if (!readiness.Ready)
            {
                return fallback with { AiNote = (readiness.Message ?? "AI не настроен.") + " Тексты собраны по правилам." };
            }

            var result = await gateway.CompleteAsync(
                [new LlmMessage(LlmRole.System, Prompt), new LlmMessage(LlmRole.User, Input(dataDay, picked, yesterday))],
                [],
                new AiCallOptions
                {
                    JsonOutput = true, MaxOutputTokens = 4000, ReasoningEffort = AiReasoning.Low, CacheConversation = false,
                    Context = new AiCallContext(null, null, null, Purpose),
                },
                ct);
            return Apply(result.Text, picked, fallback, dataDay);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogInformation("Пульс: модель недоступна ({Error})", ex.Message);
            return fallback with { AiNote = "Модель не ответила — тексты собраны по правилам." };
        }
    }

    /// <summary>Вход модели: день, вчерашние заголовки и события с фактами и вариантами инфографики.</summary>
    public static string Input(DateOnly dataDay, IReadOnlyList<PulseCandidate> picked, IReadOnlyList<string> yesterday) =>
        JsonSerializer.Serialize(new
        {
            Day = PulseFormat.WeekdayDay(dataDay) + " " + dataDay.Year.ToString(CultureInfo.InvariantCulture),
            Yesterday = yesterday.Take(14),
            Events = picked.Select(c => new
            {
                c.Event.Id, c.Event.Level, Department = c.Event.DepartmentName, c.Event.Scope, c.Event.Title,
                Metric = new { c.Event.Metric.Value, c.Event.Metric.Delta }, c.Event.Description, c.Event.Reasons, c.Facts,
                Action = c.Event.Action?.Label, VizOptions = c.VizOptions.Select(v => v.Type).Distinct(), c.Event.Fresh, c.Event.Streak, Hero = c.Event.IsHero,
            }),
        }, Json);

    private sealed record Answer(string? Summary, string? Hero, List<AnswerEvent>? Events, List<AnswerPlan>? Plan);

    private sealed record AnswerEvent(string? Id, string? Title, string? Description, List<string>? Reasons, string? Viz);

    private sealed record AnswerPlan(string? Text, string? EventId);

    /// <summary>
    /// Принять ответ модели поле за полем: текст берётся, только если в нём нет чисел, которых нет во входных данных события; инфографика — только
    /// из подготовленных вариантов; главное событие — только проблема (если проблемы есть). Ничего не прошло — тексты кода и пометка.
    /// </summary>
    public static PulseDraft Apply(string? text, IReadOnlyList<PulseCandidate> picked, PulseDraft fallback, DateOnly dataDay)
    {
        Answer? answer;
        try
        {
            answer = string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<Answer>(Extract(text), Json);
        }
        catch (JsonException)
        {
            answer = null;
        }

        if (answer is null)
        {
            return fallback with { AiNote = "Модель ответила не по формату — тексты собраны по правилам." };
        }

        // Дни пишутся словами («5 декабря»): из даты разрешены только число и год, номер месяца — нет.
        var dateNumbers = Numbers($"{dataDay.Day} {dataDay.Year}");
        var byId = picked.ToDictionary(c => c.Event.Id, StringComparer.Ordinal);
        var allowed = picked.ToDictionary(c => c.Event.Id, c => Allowed(c, dateNumbers), StringComparer.Ordinal);
        var accepted = 0;
        var events = new List<PulseCandidate>();
        foreach (var c in picked)
        {
            var e = c.Event;
            var a = answer.Events?.FirstOrDefault(x => x.Id == e.Id);
            if (a is not null)
            {
                var ok = allowed[e.Id];
                if (Fits(a.Title, 60, ok))
                {
                    e = e with { Title = a.Title!.Trim() };
                    accepted++;
                }

                if (Fits(a.Description, 300, ok))
                {
                    e = e with { Description = a.Description!.Trim() };
                    accepted++;
                }

                if (a.Reasons is { Count: <= 4 } reasons && reasons.All(r => Fits(r, 160, ok)))
                {
                    e = e with { Reasons = reasons.Select(r => r.Trim()).ToList() };
                    accepted++;
                }

                if (!e.IsHero && a.Viz is { } viz && c.VizOptions.FirstOrDefault(v => v.Type == viz) is { } chosen)
                {
                    e = e with { Viz = chosen };
                }
            }

            events.Add(c with { Event = e });
        }

        // Главное событие — выбор модели, если это проблема (или проблем нет вовсе).
        var anyProblem = events.Any(c => c.Event.Level is PulseLevels.Critical or PulseLevels.Warning);
        if (answer.Hero is { } heroId && byId.TryGetValue(heroId, out var hero) && !hero.Event.IsHero
            && (!anyProblem || hero.Event.Level is PulseLevels.Critical or PulseLevels.Warning))
        {
            events = events.Select(c =>
            {
                if (c.Event.Id == heroId)
                {
                    var columns = c.VizOptions.FirstOrDefault(v => v.Type == "compare_columns");
                    return c with { Event = c.Event with { IsHero = true, Viz = columns ?? c.Event.Viz } };
                }

                if (c.Event.IsHero)
                {
                    var original = byId[c.Event.Id].VizOptions.FirstOrDefault();
                    return c with { Event = c.Event with { IsHero = false, Viz = original ?? c.Event.Viz } };
                }

                return c;
            }).ToList();
        }

        var all = allowed.Values.SelectMany(x => x).ToHashSet(StringComparer.Ordinal);
        var summaryOk = Fits(answer.Summary, 450, all);
        var plan = (answer.Plan ?? [])
            .Where(p => p.EventId is { } id && allowed.TryGetValue(id, out var ok) && Fits(p.Text, 160, ok))
            .Take(4).Select(p => new PulsePlanItem(p.Text!.Trim(), p.EventId)).ToList();
        accepted += (summaryOk ? 1 : 0) + plan.Count;
        if (accepted == 0)
        {
            return fallback with { AiNote = "Ответ модели не прошёл проверку цифр — тексты собраны по правилам." };
        }

        var final = PulseComposer.Order(events.Select(c => c.Event));
        return new PulseDraft(summaryOk ? answer.Summary!.Trim() : PulseComposer.Summary(final), final, plan.Count > 0 ? plan : PulseComposer.Plan(final),
            true, null);
    }

    /// <summary>JSON из ответа: модель иногда оборачивает его в ```json … ```.</summary>
    private static string Extract(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : text;
    }

    private static bool Fits(string? text, int max, IReadOnlySet<string> allowed) =>
        !string.IsNullOrWhiteSpace(text) && text.Trim().Length <= max && Numbers(text).All(allowed.Contains);

    /// <summary>Числа, которые можно писать в текстах события: из фактов, цифры события, подписей инфографики и даты дня.</summary>
    private static HashSet<string> Allowed(PulseCandidate c, IReadOnlySet<string> dateNumbers)
    {
        var texts = new List<string?> { c.Event.Title, c.Event.Description, c.Event.Metric.Value, c.Event.Metric.Delta, c.Event.Scope, c.Event.Action?.Label };
        texts.AddRange(c.Facts);
        texts.AddRange(c.Event.Reasons);
        foreach (var v in c.VizOptions.Append(c.Event.Viz).OfType<PulseViz>())
        {
            texts.AddRange([v.Prev?.Text, v.Prev?.Label, v.Curr?.Text, v.Curr?.Label, v.Delta, v.Note, v.Caption, v.Badge, v.Headline, v.Footer]);
            texts.AddRange((v.Points ?? []).SelectMany(p => new[] { p.Label, p.Text }));
            texts.AddRange((v.Items ?? []).SelectMany(p => new[] { p.Label, p.Text }));
            texts.AddRange((v.Dots ?? []).Select(d => $"{d.Label} {d.Marked} {d.Total}"));
            texts.AddRange(v.Legend ?? []);
            if (v.Total is { } total)
            {
                texts.Add(total.ToString(CultureInfo.InvariantCulture));
            }

            if (v.Marked is { } marked)
            {
                texts.Add(marked.ToString(CultureInfo.InvariantCulture));
            }

            if (v.Count is { } count)
            {
                texts.Add(count.ToString(CultureInfo.InvariantCulture));
            }
        }

        var set = new HashSet<string>(dateNumbers, StringComparer.Ordinal);
        foreach (var t in texts.OfType<string>())
        {
            set.UnionWith(Numbers(t));
        }

        return set;
    }

    private static readonly Regex NumberPattern = new(@"\d+(?:[   ]\d{3})*(?:[.,]\d+)?", RegexOptions.Compiled);

    /// <summary>Числа текста в общем виде: «1 240» → 1240, «8,77» → 8.77, «−41%» → 41 (знак и единицы не важны).</summary>
    public static IReadOnlySet<string> Numbers(string text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in NumberPattern.Matches(text))
        {
            var raw = m.Value.Replace(" ", "").Replace(" ", "").Replace(" ", "").Replace(',', '.');
            set.Add(decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
                ? d.ToString("0.############", CultureInfo.InvariantCulture)
                : raw);
        }

        return set;
    }
}
