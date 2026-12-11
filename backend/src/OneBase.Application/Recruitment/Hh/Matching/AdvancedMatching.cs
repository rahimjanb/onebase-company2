using System.Globalization;
using System.Text.Json;

namespace OneBase.Application.Recruitment.Hh;

/// <summary>Совместимость одного места работы: товары, каналы, модель (null — неизвестно), итог и вес места работы (длительность × давность).</summary>
public sealed record JobCompatibility(int Index, decimal? Products, decimal? Channels, decimal? Model, decimal? Total, decimal Weight);

/// <summary>
/// Итог IndustryCompatibilityEngine: 0–100 (null — оценить нельзя: у вакансии или у кандидата нет сведений об отрасли), по измерениям, уровень
/// (very_high / high / medium / low), сколько времени на адаптацию, профильные месяцы (совместимость от 70 %), по местам работы; KnockOut —
/// нерелевантная отрасль и неподходящая модель продаж одновременно (для вакансий продаж — отказ в платном открытии контактов).
/// </summary>
public sealed record IndustryCompatibility(int? Score, decimal? Products, decimal? Channels, decimal? Model, string Level, string Adaptation, int RelevantMonths,
    IReadOnlyList<JobCompatibility> Jobs, bool KnockOut);

/// <summary>Текст с шаблоном для перевода: Template — с подстановками «{n}», Params — значения, Text — готовый русский текст.</summary>
public sealed record MatchReason(string Template, IReadOnlyDictionary<string, string> Params, string Text)
{
    public static MatchReason Of(string template, params (string Key, string Value)[] values)
    {
        var p = values.ToDictionary(v => v.Key, v => v.Value);
        var text = p.Aggregate(template, (t, kv) => t.Replace("{" + kv.Key + "}", kv.Value, StringComparison.Ordinal));
        return new MatchReason(template, p, text);
    }
}

/// <summary>
/// Критерий Match Score: вес (после адаптации под роль), состояние — scored (оценён), unknown (данных нет — учитывается как половина веса и
/// снижает достоверность), na (неприменим — вес перераспределён); Ratio — доля (0–1), Points — баллы; Source — ai, rules или hh; Strength —
/// насколько оценка подтверждена (0–1); доказательства и пояснение.
/// </summary>
public sealed record CriterionScore(string Code, string Label, int Weight, string State, decimal? Ratio, decimal Points, string Source, decimal Strength,
    IReadOnlyList<MatchingEvidence> Evidence, string? Note);

/// <summary>Пороги групп и допуска (настраиваются у вакансии): A от Highly, B от Recommended, C от Review, ниже — D; MinConfidence — достоверность для допуска.</summary>
public sealed record MatchThresholds(int Highly = 80, int Recommended = 65, int Review = 50, int MinConfidence = 50)
{
    public static readonly MatchThresholds Default = new();

    public string? Invalid() =>
        Highly is < 1 or > 100 || Recommended is < 1 or > 100 || Review is < 0 or > 100 || MinConfidence is < 0 or > 100
            ? "Пороги — от 0 до 100."
            : Highly > Recommended && Recommended > Review ? null : "Пороги групп должны убывать: A > B > C.";
}

/// <summary>Всё, что нужно для оценки соответствия: профили, резюме, вакансия, AI-разбор (если был), пороги, открыты ли контакты, решение HR о допуске.</summary>
public sealed record MatchInput(VacancyCompetencyProfile Vacancy, CandidateIndustryProfile Candidate, HhResumeData Resume, HhVacancyBrief Brief,
    HhMatchDetails? Ai, MatchThresholds Thresholds, bool ContactsOpened, string? HrDecision, string? HrNote, DateTimeOffset Now);

/// <summary>
/// MatchScoreBreakdown — итог оценки: Match Score, группа (A–D), достоверность, оценки по направлениям (Industry, Skills, Experience, Duties,
/// Management, Sales Channel), критерии с доказательствами, совместимость отраслей, профиль кандидата, «Почему AI рекомендует», сильные стороны,
/// недостающие компетенции, причины низкого соответствия; допуск к платному открытию контактов (ContactUnlockEligibility) с причиной.
/// </summary>
public sealed record MatchScoreBreakdown(
    int Score,
    string Group,
    int Confidence,
    int? IndustryMatch,
    int? SkillsMatch,
    int? ExperienceMatch,
    int? DutiesMatch,
    int? ManagementMatch,
    int? ChannelMatch,
    IReadOnlyList<CriterionScore> Criteria,
    IndustryCompatibility Industry,
    CandidateIndustryProfile Candidate,
    IReadOnlyList<MatchReason> Why,
    IReadOnlyList<MatchReason> Strengths,
    IReadOnlyList<MatchReason> Gaps,
    IReadOnlyList<MatchReason> LowReasons,
    string Eligibility,
    MatchReason EligibilityReason,
    string Basis,
    int EngineVersion,
    MatchThresholds Thresholds);

/// <summary>Допуск к платному открытию контактов (ContactUnlockEligibility).</summary>
public static class ContactUnlockEligibility
{
    public const string Eligible = "eligible";
    public const string NeedsReview = "needs_review";
    public const string NotEligible = "not_eligible";
    public const string InsufficientData = "insufficient_data";
    public const string AlreadyUnlocked = "already_unlocked";

    public static string Label(string? code) => code switch
    {
        Eligible => "можно рассматривать открытие контакта",
        NeedsReview => "нужна проверка HR",
        NotEligible => "низкое соответствие — не открывать",
        InsufficientData => "недостаточно данных для оценки",
        AlreadyUnlocked => "контакт уже открыт",
        _ => "ещё не оценено",
    };
}

/// <summary>
/// IndustryCompatibilityEngine — переносимость опыта между отраслями: по каждому месту работы сравниваются товары (45 %), каналы продаж (35 %) и
/// модель работы (20 %) — только известные измерения; у вакансий не из продаж — только товары. Итог — средневзвешенное по местам работы
/// (длительность × давность: последние 3 года — 1, до 6 лет — 0,6, старше — 0,3), но не ниже 90 % лучшего недавнего места работы от полугода:
/// свежий профильный опыт не «размывается» долгой работой в другой отрасли.
/// </summary>
public static class IndustryCompatibilityEngine
{
    public static IndustryCompatibility Evaluate(VacancyCompetencyProfile v, CandidateIndustryProfile c, DateTimeOffset now)
    {
        var sales = IndustryTaxonomy.IsSales(v.Role);
        // Конкретные товары вакансии важнее общих меток «FMCG» и «продукты питания»: общие — только если конкретики нет.
        var target = v.Products.Where(p => p is not ("fmcg" or "food")).ToList() is { Count: > 0 } specific ? specific : v.Products.ToList();
        var jobs = new List<JobCompatibility>();
        foreach (var j in c.Jobs)
        {
            decimal? products = target.Count > 0 && j.Products.Count > 0
                ? target.Max(a => j.Products.Max(b => IndustryTaxonomy.ProductSimilarity(a, b.Code))) : null;
            decimal? channels = sales && v.Channels.Count > 0 && j.Channels.Count > 0
                ? v.Channels.Max(a => j.Channels.Max(b => IndustryTaxonomy.ChannelSimilarity(a, b.Code))) : null;
            decimal? model = sales && v.Model is { } vm && j.Model is { } jm ? IndustryTaxonomy.ModelSimilarity(vm, jm) : null;
            var parts = new List<(decimal Value, decimal Weight)>();
            if (products is { } p)
            {
                parts.Add((p, 0.45m));
            }

            if (channels is { } ch)
            {
                parts.Add((ch, 0.35m));
            }

            if (model is { } m)
            {
                parts.Add((m, 0.20m));
            }

            decimal? total = parts.Count == 0 ? null : Math.Round(parts.Sum(x => x.Value * x.Weight) / parts.Sum(x => x.Weight), 4);
            var end = j.End is null ? 0 : Math.Max(0, ((now.Year * 12) + now.Month - 1) - (MonthOf(j.End) ?? 0));
            var recency = end <= 36 ? 1m : end <= 72 ? 0.6m : 0.3m;
            jobs.Add(new JobCompatibility(j.Index, products, channels, model, total, Math.Max(1, j.Months ?? 1) * recency));
        }

        var known = jobs.Where(j => j.Total is not null).ToList();
        if (known.Count == 0)
        {
            return new IndustryCompatibility(null, null, null, null, "unknown", "неизвестно", 0, jobs, false);
        }

        var average = known.Sum(j => j.Total!.Value * j.Weight) / known.Sum(j => j.Weight);
        var recent = known.Where(j => c.Jobs.First(x => x.Index == j.Index) is { Recent: true, Months: >= 6 }).Select(j => j.Total!.Value).DefaultIfEmpty(0).Max();
        var score = Math.Max(average, recent * 0.9m);
        decimal? Dim(Func<JobCompatibility, decimal?> pick)
        {
            var xs = jobs.Where(j => pick(j) is not null).ToList();
            return xs.Count == 0 ? null : Math.Round(xs.Sum(j => pick(j)!.Value * j.Weight) / xs.Sum(j => j.Weight), 4);
        }

        var productsDim = Dim(j => j.Products);
        var channelsDim = Dim(j => j.Channels);
        var modelDim = Dim(j => j.Model);
        var relevantMonths = known.Where(j => j.Total >= 0.7m).Sum(j => c.Jobs.First(x => x.Index == j.Index).Months ?? 0);
        // Отказ — только когда и отрасль далека, и модель продаж другая (подтверждено сведениями), и итог низкий.
        var knockOut = sales && productsDim is < 0.4m && (channelsDim is < 0.5m || modelDim is < 0.5m) && score < 0.45m;
        var level = score >= 0.85m ? "very_high" : score >= 0.7m ? "high" : score >= 0.5m ? "medium" : "low";
        var adaptation = score >= 0.85m ? "до 1 месяца" : score >= 0.7m ? "1–3 месяца" : score >= 0.5m ? "3–6 месяцев" : "больше 6 месяцев";
        return new IndustryCompatibility((int)Math.Round(score * 100), productsDim, channelsDim, modelDim, level, adaptation, relevantMonths, jobs, knockOut);
    }

    public static string LevelLabel(string level) => level switch
    {
        "very_high" => "очень высокая",
        "high" => "высокая",
        "medium" => "средняя",
        "low" => "низкая",
        _ => "не определена",
    };

    private static int? MonthOf(string? date) =>
        DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? (d.Year * 12) + d.Month - 1 : null;
}

/// <summary>
/// AdvancedCandidateMatchingService (правила, без базы): Match Score из семи критериев с весами под роль, группа A–D, достоверность, допуск к
/// платному открытию контактов и объяснение. Неприменимый критерий (управление у торгового агента) не считается нулём — его вес
/// перераспределяется; неизвестный (нет сведений) — половина веса и меньше достоверность. AI-разбор (если был) даёт навыки, опыт, обязанности,
/// условия; отрасль, каналы, управление и результаты — движок по профилю кандидата (выводы AI в нём — только с найденными цитатами).
/// </summary>
public static class AdvancedMatching
{
    /// <summary>Версия правил: изменилась — оценки пересчитываются (без AI).</summary>
    public const int EngineVersion = 1;

    public static readonly IReadOnlyList<(string Code, string Label)> Criteria =
    [
        ("skills", "Профессиональные навыки"),
        ("experience", "Релевантный опыт"),
        ("industry", "Отраслевая совместимость"),
        ("duties", "Соответствие обязанностям"),
        ("results", "Практические результаты"),
        ("management", "Управленческий опыт"),
        ("conditions", "Соответствие условиям вакансии"),
    ];

    public static string GroupLabel(string? group) => group switch
    {
        "A" => "Highly Recommended",
        "B" => "Recommended",
        "C" => "Needs Review",
        "D" => "Low Match",
        _ => "не оценено",
    };

    /// <summary>
    /// Веса под роль (в сумме 100; управление — только если оно нужно вакансии, иначе 0 и перераспределяется). База — 20/20/20/15/10/10/5;
    /// супервайзеру — больше управления, агенту — практики продаж и каналов, ИТ и бухгалтерии — навыков.
    /// </summary>
    public static IReadOnlyDictionary<string, int> RoleWeights(string role, bool management)
    {
        int[] w = role switch
        {
            IndustryTaxonomy.SalesSupervisor => [15, 15, 20, 15, 10, 20, 5],
            IndustryTaxonomy.SalesHead => [15, 15, 15, 10, 15, 25, 5],
            IndustryTaxonomy.SalesAgent or IndustryTaxonomy.Merchandiser => [15, 20, 25, 20, 10, 0, 10],
            IndustryTaxonomy.SalesManager => [20, 20, 20, 15, 15, 0, 10],
            IndustryTaxonomy.Accountant => [30, 25, 10, 20, 5, 0, 10],
            IndustryTaxonomy.SysAdmin => [35, 25, 5, 20, 5, 0, 10],
            IndustryTaxonomy.Hr => [25, 25, 15, 20, 10, 0, 5],
            IndustryTaxonomy.Marketer => [25, 20, 20, 15, 15, 0, 5],
            _ => [20, 20, 20, 15, 10, 10, 5],
        };
        var weights = Criteria.Select((c, i) => (c.Code, Weight: w[i])).ToDictionary(x => x.Code, x => x.Weight);
        if (management && weights["management"] == 0)
        {
            // Управление нужно, а у роли его обычно нет: 10 из навыков и опыта поровну.
            (weights["management"], weights["skills"], weights["experience"]) = (10, weights["skills"] - 5, weights["experience"] - 5);
        }
        else if (!management && weights["management"] > 0)
        {
            weights["management"] = 0;
        }

        return weights;
    }

    // ---------- Оценка ----------

    public static MatchScoreBreakdown Evaluate(MatchInput input)
    {
        var v = input.Vacancy;
        var c = input.Candidate;
        var industry = IndustryCompatibilityEngine.Evaluate(v, c, input.Now);
        var criteria = new List<CriterionScore>
        {
            Skills(input),
            Experience(input),
            Industry(input, industry),
            Duties(input),
            Results(input),
            Management(input),
            Conditions(input),
        };
        var applicable = criteria.Where(x => x.State != "na").ToList();
        var total = applicable.Sum(x => x.Weight);
        var score = total == 0 ? 0 : (int)Math.Round(applicable.Sum(x => x.Weight * (x.Ratio ?? 0.5m)) * 100 / total, MidpointRounding.AwayFromZero);
        var confidence = total == 0 ? 0 : (int)Math.Round(applicable.Sum(x => x.Weight * x.Strength) * 100 / total, MidpointRounding.AwayFromZero);
        criteria = criteria.Select(x => x with { Points = x.State == "na" || total == 0 ? 0 : Math.Round(x.Weight * (x.Ratio ?? 0.5m) * 100 / total, 1) }).ToList();
        var t = input.Thresholds;
        // Нерелевантная отрасль и модель продаж (отказ движка) — всегда D: «низкая совместимость, платные контакты не предлагаются».
        var group = industry.KnockOut ? "D" : score >= t.Highly ? "A" : score >= t.Recommended ? "B" : score >= t.Review ? "C" : "D";
        int? Pct(string code) => criteria.First(x => x.Code == code) is { State: "scored", Ratio: { } r } ? (int)Math.Round(r * 100) : null;

        var strengths = Strengths(input, criteria, industry);
        var gaps = Gaps(input, criteria, industry);
        var low = LowReasons(input, criteria, industry, score);
        var (eligibility, reason) = Eligibility(input, criteria, industry, score, confidence);
        var why = Why(input, industry, score, eligibility);
        return new MatchScoreBreakdown(score, group, confidence, industry.Score, Pct("skills"), Pct("experience"), Pct("duties"), Pct("management"),
            industry.Channels is { } ch ? (int)Math.Round(ch * 100) : null, criteria, industry, c, why, strengths, gaps, low, eligibility, reason,
            input.Ai is null ? "rules" : "ai", EngineVersion, t);
    }

    private static CriterionScore Criterion(string code, IReadOnlyDictionary<string, int> weights, string state, decimal? ratio, string source, decimal strength,
        IReadOnlyList<MatchingEvidence> evidence, string? note)
    {
        var w = weights.GetValueOrDefault(code);
        var label = Criteria.First(x => x.Code == code).Label;
        return w == 0 && state != "na"
            ? new CriterionScore(code, label, 0, "na", null, 0, source, 0, evidence, "Не требуется для этой должности.")
            : new CriterionScore(code, label, w, state, ratio is null ? null : Math.Clamp(Math.Round(ratio.Value, 4), 0, 1), 0, source,
                state == "scored" ? strength : 0, evidence, note);
    }

    private static CriterionScore Unknown(string code, MatchInput i, string note) => Criterion(code, i.Vacancy.Weights, "unknown", null, "rules", 0, [], note);

    /// <summary>Сила подтверждения: полное резюме или цитата AI — 1; структурные данные краткого резюме (должности, даты, город) — 0,7.</summary>
    private static decimal Strength(MatchInput i, IReadOnlyList<MatchingEvidence> evidence) =>
        evidence.Any(e => e.Verified && e.Source is "ai" or "description" or "skills" or "about") ? 1m : i.Resume.Full ? 0.9m : 0.7m;

    /// <summary>Доля AI-критериев (баллы с учётом правил сервера: без цитаты — не выше половины) и их цитаты; все «не указано» — null.</summary>
    private static (decimal? Ratio, List<MatchingEvidence> Evidence) FromAi(HhMatchDetails? ai, params string[] codes)
    {
        var items = ai?.Criteria.Where(x => codes.Contains(x.Code) && x.Weight > 0).ToList() ?? [];
        if (items.Count == 0 || items.All(x => x.Status == "not_stated"))
        {
            return (null, []);
        }

        var ratio = items.Sum(x => x.Points) / items.Sum(x => x.Weight);
        var evidence = items.SelectMany(x => x.Quotes.Where(q => q.Verified).Select(q => new MatchingEvidence("ai", q.Text))).Take(4).ToList();
        return (ratio, evidence);
    }

    private static CriterionScore Skills(MatchInput i)
    {
        var (aiRatio, aiEvidence) = FromAi(i.Ai, "skills", "practice");
        if (aiRatio is { } ar)
        {
            return Criterion("skills", i.Vacancy.Weights, "scored", ar, "ai", aiEvidence.Count > 0 ? 1m : 0.6m, aiEvidence, "Оценка AI по навыкам и практическим знаниям.");
        }

        var must = i.Vacancy.MustSkills;
        if (must.Count == 0 || i.Candidate.Unknown.Contains("skills"))
        {
            return Unknown("skills", i, must.Count == 0 ? "В вакансии нет навыков из справочника — оценит AI или HR." : "В резюме нет навыков и обязанностей.");
        }

        var found = must.Where(i.Candidate.Skills.Contains).ToList();
        var evidence = i.Candidate.SkillEvidence.Where(e => found.Any(f => IndustryTaxonomy.Find(IndustryTaxonomy.Skills, e.Text).Any(h => h.Item.Code == f))).Take(4).ToList();
        var missing = must.Except(found).Select(IndustryTaxonomy.Label).ToList();
        return Criterion("skills", i.Vacancy.Weights, "scored", (decimal)found.Count / must.Count, "rules", Strength(i, evidence), evidence,
            missing.Count == 0 ? "Все навыки из требований найдены в резюме." : "Не найдены: " + string.Join(", ", missing) + ".");
    }

    /// <summary>Релевантный опыт: месяцы мест работы × близость роли к роли вакансии против требуемого опыта; AI-оценка — если была.</summary>
    private static CriterionScore Experience(MatchInput i)
    {
        var v = i.Vacancy;
        var jobs = i.Candidate.Jobs.Where(j => j.Months is > 0).ToList();
        var evidence = jobs.Take(4).Select(j => new MatchingEvidence("position", $"{j.Position} — {Duration(j.Months!.Value)}")).ToList();
        // Опыт в далёкой роли (близость ниже 0,3) в профильный не засчитывается: 5 лет «менеджером» не равны полугоду торговым агентом.
        var relevant = jobs.Sum(j => Relevance(v, j) is var r && r >= 0.3m ? j.Months!.Value * r : 0);
        var need = Math.Max(1, v.RequiredMonths);
        var (aiRatio, aiEvidence) = FromAi(i.Ai, "experience");
        if (aiRatio is { } ar)
        {
            var ratio = (ar + Math.Min(1m, relevant / need)) / 2;
            return Criterion("experience", v.Weights, "scored", jobs.Count > 0 ? ratio : ar, "ai", 1m, aiEvidence.Concat(evidence).Take(5).ToList(),
                $"Профильный опыт — около {Duration((int)relevant)} при требуемых {Duration(need)}.");
        }

        if (jobs.Count == 0)
        {
            return i.Resume.ExperienceMonths == 0
                ? Criterion("experience", v.Weights, "scored", 0, "hh", 0.7m, [new MatchingEvidence("hh", "В резюме нет опыта работы.")], "Опыта работы нет.")
                : Unknown("experience", i, "Мест работы в резюме нет.");
        }

        return Criterion("experience", v.Weights, "scored", Math.Min(1m, relevant / need), "rules", Strength(i, []), evidence,
            $"Профильный опыт — около {Duration((int)relevant)} при требуемых {Duration(need)}.");
    }

    /// <summary>Близость роли места работы к роли вакансии; у вакансий без роли из справочника — по общим словам должности.</summary>
    private static decimal Relevance(VacancyCompetencyProfile v, CandidateJobProfile j)
    {
        if (v.Role != IndustryTaxonomy.Other)
        {
            return IndustryTaxonomy.RoleRelevance(v.Role, j.Role);
        }

        var a = Words(v.Title);
        var b = Words(j.Position);
        return a.Count == 0 || b.Count == 0 ? 0.2m : (decimal)a.Intersect(b).Count() / a.Count >= 0.5m ? 1m : a.Intersect(b).Any() ? 0.5m : 0.1m;

        static HashSet<string> Words(string? s) => IndustryTaxonomy.Normalize(s).Split([' ', ',', '-', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 3).Select(w => w.Length > 6 ? w[..6] : w).ToHashSet();
    }

    private static CriterionScore Industry(MatchInput i, IndustryCompatibility industry)
    {
        var v = i.Vacancy;
        if (v.Products.Count == 0 && v.Channels.Count == 0)
        {
            return Criterion("industry", v.Weights, "na", null, "rules", 0, [],
                "Отрасль вакансии не определена — укажите товары и каналы в профиле вакансии или профиле компании.");
        }

        if (industry.Score is not { } score)
        {
            return Unknown("industry", i, "Отрасль и каналы продаж кандидата не установлены — нет сведений в резюме.");
        }

        var all = i.Candidate.Jobs.SelectMany(j => j.Products.Concat(j.Channels).SelectMany(t => t.Evidence)).DistinctBy(e => e.Text).ToList();
        // Одна и та же фраза, найденная по товару и по каналу, — одной цитатой (короткая — начало длинной).
        var evidence = all.Where(e => !all.Any(o => o.Text.Length > e.Text.Length && o.Text.StartsWith(e.Text, StringComparison.Ordinal))).Take(5).ToList();
        return Criterion("industry", v.Weights, "scored", score / 100m, "rules", Strength(i, evidence), evidence,
            $"Совместимость {IndustryCompatibilityEngine.LevelLabel(industry.Level)}; адаптация — {industry.Adaptation}.");
    }

    private static CriterionScore Duties(MatchInput i)
    {
        var (aiRatio, aiEvidence) = FromAi(i.Ai, "duties");
        if (aiRatio is { } ar)
        {
            return Criterion("duties", i.Vacancy.Weights, "scored", ar, "ai", aiEvidence.Count > 0 ? 1m : 0.6m, aiEvidence, "Оценка AI по обязанностям.");
        }

        var need = i.Vacancy.Duties;
        if (need.Count == 0 || i.Candidate.Unknown.Contains("duties"))
        {
            return Unknown("duties", i, need.Count == 0 ? "Обязанности вакансии не распознаны." : "В резюме нет описания обязанностей — нужно полное резюме.");
        }

        var has = i.Candidate.Jobs.SelectMany(j => j.Duties).ToHashSet();
        var found = need.Where(has.Contains).ToList();
        var evidence = i.Candidate.Jobs.Where(j => j.HasDescription && j.Index <= i.Resume.Jobs.Count)
            .SelectMany(j => IndustryTaxonomy.Find(IndustryTaxonomy.Duties, i.Resume.Jobs[j.Index - 1].Description).Where(h => found.Contains(h.Item.Code)))
            .Select(h => new MatchingEvidence("description", h.Quote)).DistinctBy(e => e.Text).Take(5).ToList();
        var missing = need.Except(found).Select(IndustryTaxonomy.Label).Take(5).ToList();
        return Criterion("duties", i.Vacancy.Weights, "scored", (decimal)found.Count / need.Count, "rules", 0.9m, evidence,
            (found.Count > 0 ? "Совпадают: " + string.Join(", ", found.Select(IndustryTaxonomy.Label)) + ". " : string.Empty)
            + (missing.Count > 0 ? "Не найдены: " + string.Join(", ", missing) + "." : string.Empty));
    }

    private static CriterionScore Results(MatchInput i) =>
        i.Candidate.Results.Count > 0
            ? Criterion("results", i.Vacancy.Weights, "scored", 1m, i.Candidate.Results.Any(r => r.Source == "ai") ? "ai" : "rules", 1m, i.Candidate.Results,
                "Результаты подтверждены цифрами в резюме.")
            : Unknown("results", i, i.Resume.Full ? "Результатов с цифрами в резюме нет." : "Результаты — только в полном резюме.");

    private static CriterionScore Management(MatchInput i)
    {
        var v = i.Vacancy;
        if (!v.ManagementRequired)
        {
            return Criterion("management", v.Weights, "na", null, "rules", 0, [], "Не требуется для этой должности.");
        }

        var c = i.Candidate;
        var evidence = c.Jobs.SelectMany(j => j.Management).Take(4).ToList();
        if (c.ManagementMonths >= 12 || c.MaxTeamSize >= 3)
        {
            return Criterion("management", v.Weights, "scored", 1m, evidence.Any(e => e.Source == "ai") ? "ai" : "rules", Strength(i, evidence), evidence,
                c.MaxTeamSize is { } n ? $"Управление командой до {n} человек." : $"Руководящие должности — {Duration(c.ManagementMonths)}.");
        }

        if (c.ManagementMonths > 0 || evidence.Count > 0)
        {
            return Criterion("management", v.Weights, "scored", 0.7m, "rules", Strength(i, evidence), evidence, "Управленческий опыт небольшой или без цифр.");
        }

        if (c.Jobs.Count == 0)
        {
            return Unknown("management", i, "Мест работы в резюме нет.");
        }

        var positions = c.Jobs.Take(3).Select(j => new MatchingEvidence("position", j.Position ?? "—")).ToList();
        return Criterion("management", v.Weights, "scored", i.Resume.Full ? 0.15m : 0.25m, "rules", i.Resume.Full ? 0.9m : 0.7m, positions,
            "Подтверждённого опыта управления командой нет.");
    }

    private static CriterionScore Conditions(MatchInput i)
    {
        var parts = new List<decimal>();
        var evidence = new List<MatchingEvidence>();
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(i.Brief.City) && !string.IsNullOrWhiteSpace(i.Resume.Area))
        {
            var same = IndustryTaxonomy.Normalize(i.Resume.Area).Contains(IndustryTaxonomy.Normalize(i.Brief.City).Trim(), StringComparison.Ordinal);
            var relocation = i.Resume.RelocationAreas.Any(a => IndustryTaxonomy.Normalize(a).Contains(IndustryTaxonomy.Normalize(i.Brief.City), StringComparison.Ordinal))
                             || IndustryTaxonomy.Normalize(i.Resume.Relocation).Contains("готов", StringComparison.Ordinal)
                                && !IndustryTaxonomy.Normalize(i.Resume.Relocation).Contains("не готов", StringComparison.Ordinal);
            parts.Add(same ? 1m : relocation ? 0.8m : 0.3m);
            evidence.Add(new MatchingEvidence("hh", $"Город: {i.Resume.Area}"));
            notes.Add(same ? "Город совпадает." : relocation ? "Готов к переезду." : "Другой город.");
        }

        var salary = HhMatchRules.Salary(i.Resume, i.Brief);
        if (salary.Status != "unknown")
        {
            var over = salary.Status == "above" && salary.To is > 0 ? salary.Difference / salary.To : 0;
            parts.Add(salary.Status == "above" ? over <= 0.2m ? 0.6m : 0.3m : 1m);
            evidence.Add(new MatchingEvidence("hh", $"Ожидания: {salary.Candidate:N0} UZS"));
            notes.Add(salary.Status == "above" ? "Ожидания выше вилки." : "Ожидания в пределах вилки.");
        }

        var (aiRatio, aiEvidence) = FromAi(i.Ai, "extra");
        if (aiRatio is { } ar)
        {
            parts.Add(ar);
            evidence.AddRange(aiEvidence);
        }

        return parts.Count == 0
            ? Unknown("conditions", i, "Город и зарплатные ожидания не указаны.")
            : Criterion("conditions", i.Vacancy.Weights, "scored", parts.Average(), aiRatio is null ? "hh" : "ai", 0.8m, evidence, string.Join(" ", notes));
    }

    // ---------- Допуск ----------

    private static (string Code, MatchReason Reason) Eligibility(MatchInput i, IReadOnlyList<CriterionScore> criteria, IndustryCompatibility industry, int score,
        int confidence)
    {
        var t = i.Thresholds;
        if (i.ContactsOpened)
        {
            return (ContactUnlockEligibility.AlreadyUnlocked, MatchReason.Of("Контакт уже открыт — повторно не списывается."));
        }

        if (i.HrDecision == "reject")
        {
            return (ContactUnlockEligibility.NotEligible, MatchReason.Of("HR отметил после проверки: не подходит. {note}", ("note", i.HrNote ?? string.Empty)));
        }

        if (industry.KnockOut)
        {
            return (ContactUnlockEligibility.NotEligible, MatchReason.Of(
                "Нерелевантная отрасль и модель продаж: опыт — {candidate}, вакансии нужен опыт — {vacancy}. Платное открытие не рекомендуется.",
                ("candidate", Describe(i.Candidate.Products, i.Candidate.Channels)), ("vacancy", Describe(i.Vacancy.Products, i.Vacancy.Channels))));
        }

        // Мало сведений — процент ненадёжен: «недостаточно данных», а не выдуманное «низкое соответствие» (явный отраслевой отказ — выше).
        if (confidence < t.MinConfidence)
        {
            var unknown = criteria.Where(x => x.State == "unknown").Select(x => x.Label.ToLowerInvariant()).ToList();
            return (ContactUnlockEligibility.InsufficientData, MatchReason.Of(
                "Недостаточно данных: достоверность {confidence}% (нужно от {min}%). Нет сведений: {unknown}. {hint}",
                ("confidence", confidence.ToString(CultureInfo.InvariantCulture)), ("min", t.MinConfidence.ToString(CultureInfo.InvariantCulture)),
                ("unknown", unknown.Count == 0 ? "—" : string.Join(", ", unknown)),
                ("hint", i.Resume.Full ? string.Empty : "Загрузите полное резюме — оценка обновится без открытия контактов.")));
        }

        if (score < t.Review)
        {
            return (ContactUnlockEligibility.NotEligible, MatchReason.Of("Низкое соответствие: {score}% (порог проверки — {review}%). Платное открытие не рекомендуется.",
                ("score", score.ToString(CultureInfo.InvariantCulture)), ("review", t.Review.ToString(CultureInfo.InvariantCulture))));
        }

        var review = new List<string>();
        var management = criteria.First(x => x.Code == "management");
        if (management is { State: "scored", Ratio: < 0.5m })
        {
            review.Add("нет подтверждённого опыта управления командой");
        }

        if (i.Ai?.Requirements.Any(r => r.Status == "mismatch") == true)
        {
            review.Add("резюме противоречит требованию вакансии: " + i.Ai.Requirements.First(r => r.Status == "mismatch").Requirement);
        }

        if (score < t.Recommended)
        {
            review.Add($"соответствие {score}% — ниже порога рекомендации {t.Recommended}%");
        }

        if (review.Count == 0)
        {
            return (ContactUnlockEligibility.Eligible, MatchReason.Of("Соответствует требованиям: {score}%, достоверность {confidence}%. Открытие — только после подтверждения HR.",
                ("score", score.ToString(CultureInfo.InvariantCulture)), ("confidence", confidence.ToString(CultureInfo.InvariantCulture))));
        }

        if (i.HrDecision == "approve")
        {
            return (ContactUnlockEligibility.Eligible, MatchReason.Of("Допущен HR после ручной проверки. {note}", ("note", i.HrNote ?? string.Empty)));
        }

        return (ContactUnlockEligibility.NeedsReview, MatchReason.Of("Нужна проверка HR: {reasons}.", ("reasons", string.Join("; ", review))));
    }

    // ---------- Объяснение ----------

    private static string Describe(IReadOnlyList<string> products, IReadOnlyList<string> channels)
    {
        var parts = new List<string>();
        if (products.Count > 0)
        {
            parts.Add(string.Join(", ", products.Take(3).Select(IndustryTaxonomy.Label).Select(l => l.ToLowerInvariant())));
        }

        if (channels.Count > 0)
        {
            parts.Add(string.Join(", ", channels.Take(2).Select(IndustryTaxonomy.Label).Select(l => l.ToLowerInvariant())));
        }

        return parts.Count == 0 ? "не установлен" : string.Join("; ", parts);
    }

    /// <summary>«Почему AI рекомендует» — по фактам профиля: роль и стаж, отрасль, каналы, управление, результаты, вывод о совместимости.</summary>
    private static List<MatchReason> Why(MatchInput i, IndustryCompatibility industry, int score, string eligibility)
    {
        var c = i.Candidate;
        var why = new List<MatchReason>();
        var roles = c.Jobs.Where(j => j.Role != IndustryTaxonomy.Other && j.Months is > 0).GroupBy(j => j.Role)
            .Select(g => (Role: g.Key, Months: g.Sum(j => j.Months!.Value))).OrderByDescending(x => x.Months).Take(2).ToList();
        foreach (var (role, months) in roles)
        {
            why.Add(MatchReason.Of("Опыт в роли «{role}» — {duration}.", ("role", IndustryTaxonomy.Label(role)), ("duration", Duration(months))));
        }

        if (c.Products.Count > 0)
        {
            why.Add(MatchReason.Of("Отрасль и товары: {products}.", ("products", string.Join(", ", c.Products.Take(4).Select(IndustryTaxonomy.Label)))));
        }

        if (c.Channels.Count > 0)
        {
            why.Add(MatchReason.Of("Каналы продаж: {channels}.", ("channels", string.Join(", ", c.Channels.Take(3).Select(IndustryTaxonomy.Label)))));
        }

        if (c.MaxTeamSize is { } team)
        {
            why.Add(MatchReason.Of("Опыт управления командой: до {n} человек.", ("n", team.ToString(CultureInfo.InvariantCulture))));
        }
        else if (i.Vacancy.ManagementRequired && c.ManagementMonths == 0 && c.Jobs.Count > 0)
        {
            why.Add(MatchReason.Of("Подтверждённого опыта управления командой не найдено."));
        }

        if (c.Results.FirstOrDefault() is { } result)
        {
            why.Add(MatchReason.Of("Результат: «{quote}».", ("quote", result.Text)));
        }

        if (industry.Score is not null)
        {
            why.Add(industry.Level switch
            {
                "very_high" or "high" => MatchReason.Of("Отраслевой опыт хорошо соответствует вакансии."),
                "medium" => MatchReason.Of("Отраслевой опыт частично соответствует вакансии: адаптация — {adaptation}.", ("adaptation", industry.Adaptation)),
                _ => MatchReason.Of("Отраслевой опыт далёк от вакансии: адаптация — {adaptation}.", ("adaptation", industry.Adaptation)),
            });
        }
        else if (i.Vacancy.Products.Count > 0 || i.Vacancy.Channels.Count > 0)
        {
            why.Add(MatchReason.Of("Отрасль и каналы продаж по резюме не установлены — выводов об отраслевом опыте нет."));
        }

        if (eligibility == ContactUnlockEligibility.NotEligible)
        {
            why.Add(MatchReason.Of("Низкая совместимость с вакансией «{title}». Платное открытие контакта не рекомендуется.", ("title", i.Vacancy.Title)));
        }

        return why;
    }

    private static List<MatchReason> Strengths(MatchInput i, IReadOnlyList<CriterionScore> criteria, IndustryCompatibility industry)
    {
        var list = criteria.Where(x => x is { State: "scored", Ratio: >= 0.8m } && x.Weight > 0)
            .Select(x => MatchReason.Of("{criterion}: сильное соответствие.", ("criterion", x.Label))).ToList();
        if (industry.RelevantMonths >= 12)
        {
            list.Add(MatchReason.Of("Профильный отраслевой опыт — {duration}.", ("duration", Duration(industry.RelevantMonths))));
        }

        return list;
    }

    private static List<MatchReason> Gaps(MatchInput i, IReadOnlyList<CriterionScore> criteria, IndustryCompatibility industry)
    {
        var list = new List<MatchReason>();
        foreach (var x in criteria.Where(x => x.Weight > 0))
        {
            if (x is { State: "scored", Ratio: < 0.5m })
            {
                list.Add(MatchReason.Of("{criterion}: {note}", ("criterion", x.Label), ("note", x.Note ?? "слабое соответствие.")));
            }
            else if (x.State == "unknown")
            {
                list.Add(MatchReason.Of("Нет данных — {criterion}: {note}", ("criterion", x.Label.ToLowerInvariant()), ("note", x.Note ?? string.Empty)));
            }
        }

        var c = i.Candidate;
        var missingChannels = i.Vacancy.Channels.Where(v => c.Channels.All(x => IndustryTaxonomy.ChannelSimilarity(v, x) < 0.7m)).ToList();
        if (c.Channels.Count > 0 && missingChannels.Count > 0)
        {
            list.Add(MatchReason.Of("Не подтверждён опыт с каналами: {channels}.", ("channels", string.Join(", ", missingChannels.Select(IndustryTaxonomy.Label)))));
        }

        return list;
    }

    private static List<MatchReason> LowReasons(MatchInput i, IReadOnlyList<CriterionScore> criteria, IndustryCompatibility industry, int score)
    {
        if (score >= i.Thresholds.Review && !industry.KnockOut)
        {
            return [];
        }

        var list = new List<MatchReason>();
        var c = i.Candidate;
        if (industry.Score is < 50)
        {
            list.Add(MatchReason.Of("Опыт кандидата — {candidate}, а вакансии нужен опыт — {vacancy}.", ("candidate", Describe(c.Products, c.Channels)),
                ("vacancy", Describe(i.Vacancy.Products, i.Vacancy.Channels))));
        }

        var notFound = new List<string>();
        if (i.Vacancy.Channels.Contains("retail_outlets") && !c.Channels.Contains("retail_outlets"))
        {
            notFound.Add("работы с розничными торговыми точками");
        }

        if (i.Vacancy.Products.Any(p => IndustryTaxonomy.Product(p)?.Group == IndustryTaxonomy.Food)
            && !c.Products.Any(p => IndustryTaxonomy.Product(p)?.Group == IndustryTaxonomy.Food))
        {
            notFound.Add("продаж FMCG и продуктов питания");
        }

        if (i.Vacancy.ManagementRequired && c.ManagementMonths == 0 && c.MaxTeamSize is null)
        {
            notFound.Add("управления командой");
        }

        if (notFound.Count > 0)
        {
            list.Add(MatchReason.Of("Не обнаружен подтверждённый опыт: {items}.", ("items", string.Join(", ", notFound))));
        }

        // Слабые критерии — уже в «недостающих компетенциях»; здесь — только отраслевые причины и итог.
        if (list.Count == 0)
        {
            list.Add(MatchReason.Of("Низкое соответствие: {score}% (порог проверки — {review}%).", ("score", score.ToString(CultureInfo.InvariantCulture)),
                ("review", i.Thresholds.Review.ToString(CultureInfo.InvariantCulture))));
        }

        return list;
    }

    public static string Duration(int months)
    {
        months = Math.Max(0, months);
        var y = months / 12;
        var m = months % 12;
        return y == 0 ? $"{m} мес." : m == 0 ? $"{y} г." : $"{y} г. {m} мес.";
    }

    // ---------- JSON ----------

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Json(MatchScoreBreakdown b) => JsonSerializer.Serialize(b, Options);

    public static MatchScoreBreakdown? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<MatchScoreBreakdown>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string ThresholdsJson(MatchThresholds t) => JsonSerializer.Serialize(t, Options);

    public static MatchThresholds Thresholds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return MatchThresholds.Default;
        }

        try
        {
            var t = JsonSerializer.Deserialize<MatchThresholds>(json, Options);
            return t is not null && t.Invalid() is null ? t : MatchThresholds.Default;
        }
        catch (JsonException)
        {
            return MatchThresholds.Default;
        }
    }
}
