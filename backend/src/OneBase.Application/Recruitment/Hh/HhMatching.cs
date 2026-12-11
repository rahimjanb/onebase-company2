using System.Globalization;
using System.Text;
using System.Text.Json;
using OneBase.Application.Recruitment.Screening;

namespace OneBase.Application.Recruitment.Hh;

// ---------- AI: запрос поиска по вакансии ----------

/// <summary>Вакансия для AI-запроса поиска и AI-оценки соответствия.</summary>
public sealed record HhVacancyBrief(string Title, string? Department, string? Description, string? Requirements, string? Conditions, string? City,
    decimal? SalaryFrom, decimal? SalaryTo, string? Employment);

/// <summary>AI-запрос поиска: названия должности (синонимы), ключевые навыки, опыт (значение справочника HH или null), почему так; профиль компетенций вакансии.</summary>
public sealed record HhQueryDraft(IReadOnlyList<string> Titles, IReadOnlyList<string> Skills, string? Experience, string? Reason, string Model,
    HhVacancyProfileDraft? Profile = null);

/// <summary>Составить запрос поиска по базе резюме по описанию вакансии (данные вакансии OneBase — данные HH в модель не уходят).</summary>
public interface IHhQueryWriter
{
    Task<HhQueryDraft> WriteAsync(HhVacancyBrief vacancy, CancellationToken ct);
}

// ---------- AI: оценка соответствия ----------

/// <summary>Запрос на оценку: вакансия, веса пяти критериев, текст резюме (без защищённых признаков), полное ли резюме, сколько мест работы ([J1]…).</summary>
public sealed record HhMatchRequest(HhVacancyBrief Vacancy, IReadOnlyDictionary<string, int> Weights, string ResumeText, bool Full, int Jobs);

/// <summary>Критерий от модели: требование вакансии, данные кандидата, статус (met / partial / not_met / not_stated), баллы в шкале веса, цитаты, чего нет, комментарий.</summary>
public sealed record HhCriterionDraft(string Code, string? Requirement, string? Candidate, string Status, decimal? Points, IReadOnlyList<string> Quotes, string? Missing,
    string? Comment);

/// <summary>Требование вакансии: confirmed — подтверждено опытом, listed — только перечислено, unconfirmed — нет сведений, mismatch — противоречит.</summary>
public sealed record HhRequirementCheck(string Requirement, string Status, string? Quote, string? Comment, bool Verified = false);

/// <summary>Навык кандидата: группа (professional, technical, tools, languages, other), подтверждён ли опытом (а не только перечислен).</summary>
public sealed record HhSkillCheck(string Group, string Name, bool Confirmed);

public sealed record HhMatchDraft(
    IReadOnlyList<HhCriterionDraft> Criteria,
    IReadOnlyList<HhRequirementCheck> Requirements,
    IReadOnlyList<int> RelevantJobs,
    IReadOnlyList<HhSkillCheck> Skills,
    string? Summary,
    IReadOnlyList<string> Strengths,
    IReadOnlyList<string> Weaknesses,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Unconfirmed,
    IReadOnlyList<string> Mismatches,
    IReadOnlyList<string> ToVerify,
    string? RecommendationText,
    decimal? Confidence,
    string Model,
    int InputTokens,
    int OutputTokens,
    IReadOnlyList<HhJobProfileDraft>? JobProfiles = null);

/// <summary>Оценить соответствие резюме HH вакансии (платный вызов; только с разрешением передавать резюме HH в AI).</summary>
public interface IHhMatchAnalyzer
{
    Task<HhMatchDraft> AnalyzeAsync(HhMatchRequest request, CancellationToken ct);
}

// ---------- Итог оценки (считает сервер) ----------

/// <summary>Критерий в итоге: вес, статус, баллы (сервер), Ratio — доля веса (для пересчёта при смене весов), подтверждён цитатой, урезан ли.</summary>
public sealed record HhCriterionResult(string Code, string Label, int Weight, string Status, decimal Points, decimal Ratio, bool Confirmed, bool Capped,
    string? Requirement, string? Candidate, IReadOnlyList<EvidenceQuote> Quotes, string? Missing, string? Comment);

/// <summary>Зарплата кандидата против вилки вакансии: within / below / above / unknown (нет данных или другая валюта); разница — в сумах.</summary>
public sealed record HhSalaryComparison(string Status, int? Candidate, string? Currency, decimal? From, decimal? To, decimal? Difference);

/// <summary>
/// Детали оценки (HhMatches.DetailsJson и история): критерии, требования, общий и профильный стаж, навыки, сильные и слабые стороны, чего не
/// хватает, неподтверждённое, несоответствия, что проверить на собеседовании, рекомендация (код — сервер, текст — модель), уверенность модели,
/// сколько строк с защищёнными признаками скрыто, полное ли резюме, зарплата.
/// </summary>
public sealed record HhMatchDetails(
    IReadOnlyList<HhCriterionResult> Criteria,
    IReadOnlyList<HhRequirementCheck> Requirements,
    int? TotalExperienceMonths,
    int? RelevantExperienceMonths,
    IReadOnlyList<HhSkillCheck> Skills,
    IReadOnlyList<string> Strengths,
    IReadOnlyList<string> Weaknesses,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Unconfirmed,
    IReadOnlyList<string> Mismatches,
    IReadOnlyList<string> ToVerify,
    string Recommendation,
    string? RecommendationText,
    decimal? Confidence,
    int HiddenProtected,
    bool Full,
    HhSalaryComparison Salary,
    IReadOnlyList<HhJobProfileDraft>? JobProfiles = null);

public sealed record HhScore(int Score, int Completeness, int Unconfirmed, string Category, HhMatchDetails Details);

/// <summary>
/// Правила оценки соответствия найденного резюме вакансии — на сервере, по тем же правилам, что AI-скрининг откликов
/// (<see cref="ScreeningRules"/>): «не указано в резюме» — половина веса (отсутствие сведений — не минус), сказано, но без подтверждённой
/// цитаты — не выше половины; полнота — доля веса, подтверждённая цитатами из резюме; рекомендация — по проценту и полноте (решение — за HR).
/// </summary>
public static class HhMatchRules
{
    public const string PassToHr = "pass_to_hr";
    public const string AdditionalCheck = "additional_check";
    public const string InsufficientInfo = "insufficient_info";
    public const string NotRecommended = "not_recommended";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string RecommendationLabel(string code) => code switch
    {
        PassToHr => "передать HR",
        AdditionalCheck => "нужна дополнительная проверка",
        InsufficientInfo => "недостаточно информации",
        _ => "низкое соответствие",
    };

    /// <summary>Полнота ниже 40 % — «недостаточно информации»; от 75 % при полноте от 50 % — «передать HR»; от 60 % — «нужна проверка»; иначе — низкое.</summary>
    public static string Recommendation(int score, int completeness) =>
        completeness < 40 ? InsufficientInfo : score >= 75 && completeness >= 50 ? PassToHr : score >= 60 ? AdditionalCheck : NotRecommended;

    // ---------- Текст резюме для модели ----------

    /// <summary>
    /// Резюме для модели: должность, город, зарплата, стаж, места работы ([J1]… — по ним модель отмечает профильный опыт) с обязанностями,
    /// образование, навыки, «о себе», языки, условия. ФИО и контактов нет (их не храним), защищённые признаки в свободном тексте скрыты.
    /// </summary>
    public static (string Text, int Hidden) ResumeText(HhResumeData r)
    {
        var sb = new StringBuilder();
        void Line(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                sb.AppendLine($"{label}: {value.Trim()}");
            }
        }

        Line("Желаемая должность", r.Title);
        Line("Город", r.Area);
        Line("Желаемая зарплата", r.SalaryAmount is { } s ? $"{s.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"))} {r.SalaryCurrency}" : null);
        Line("Общий стаж", r.ExperienceMonths is { } m ? $"{m / 12} г. {m % 12} мес." : null);
        if (r.Jobs.Count > 0)
        {
            sb.AppendLine("Опыт работы:");
            for (var i = 0; i < r.Jobs.Count; i++)
            {
                var j = r.Jobs[i];
                sb.AppendLine($"[J{i + 1}] {j.Position} — {j.Company} ({j.Start} – {j.End ?? "по настоящее время"}){(j.Industry is { } ind ? $", отрасль: {ind}" : string.Empty)}");
                if (!string.IsNullOrWhiteSpace(j.Description))
                {
                    sb.AppendLine($"  {j.Description.Trim()}");
                }
            }
        }

        Line("Уровень образования", r.EducationLevel);
        foreach (var e in r.Education)
        {
            var kind = e.Kind switch { "additional" => "Курсы", "attestation" => "Тесты, экзамены", "elementary" => "Среднее образование", _ => "Образование" };
            Line(kind, string.Join(", ", new[] { e.Name, e.Organization, e.Result, e.Year?.ToString(CultureInfo.InvariantCulture) }.Where(x => !string.IsNullOrWhiteSpace(x))));
        }

        Line("Навыки", r.Skills.Count > 0 ? string.Join(", ", r.Skills) : null);
        Line("О себе", r.About);
        Line("Языки", r.Languages.Count > 0 ? string.Join("; ", r.Languages) : null);
        Line("Сертификаты", r.Certificates.Count > 0 ? string.Join("; ", r.Certificates) : null);
        Line("Занятость", r.Employments.Count > 0 ? string.Join(", ", r.Employments) : null);
        Line("График", r.Schedules.Count > 0 ? string.Join(", ", r.Schedules) : null);
        Line("Формат работы", r.WorkFormats.Count > 0 ? string.Join(", ", r.WorkFormats) : null);
        Line("Переезд", r.Relocation is null ? null : r.RelocationAreas.Count > 0 ? $"{r.Relocation}: {string.Join(", ", r.RelocationAreas)}" : r.Relocation);
        Line("Командировки", r.BusinessTrips);
        Line("Профессиональные роли", r.ProfessionalRoles.Count > 0 ? string.Join(", ", r.ProfessionalRoles) : null);
        Line("Водительские права", r.DriverLicenses.Count > 0 ? string.Join(", ", r.DriverLicenses) : null);
        return ScreeningRules.HideProtected(sb.ToString().Trim());
    }

    // ---------- Итог ----------

    /// <summary>
    /// Итог по ответу модели: баллы и итог — сервер (веса вакансии; без цитаты — не выше половины; «не указано» — половина), цитаты сверяются с
    /// текстом резюме, полнота — доля веса с подтверждёнными цитатами, профильный стаж — по отмеченным моделью местам работы, рекомендация — по
    /// проценту и полноте, зарплата — сравнение с вилкой вакансии.
    /// </summary>
    public static HhScore Score(HhMatchDraft draft, IReadOnlyDictionary<string, int> weights, string resumeText, int hidden, HhResumeData resume, HhVacancyBrief vacancy,
        DateTimeOffset now)
    {
        var source = ScreeningRules.NormalizeSource(resumeText);
        var criteria = HhSearchRules.Criteria.Select(c =>
        {
            var d = draft.Criteria.FirstOrDefault(x => x.Code == c.Code);
            var weight = weights[c.Code];
            var status = d is not null && ScreeningRules.Statuses.Contains(d.Status) ? d.Status : "not_stated";
            var quotes = (d?.Quotes ?? []).Where(q => !string.IsNullOrWhiteSpace(q)).Take(3).Select(q => new EvidenceQuote(q.Trim(), ScreeningRules.Found(source, q))).ToList();
            var confirmed = status != "not_stated" && quotes.Any(q => q.Verified);
            var (points, capped) = ScreeningRules.Points(weight, status, d?.Points, confirmed);
            var ratio = weight == 0 ? 0 : Math.Round(Math.Clamp((d?.Points ?? 0) / weight, 0, 1), 4);
            return new HhCriterionResult(c.Code, c.Label, weight, status, points, status == "not_stated" ? 0.5m : ratio, confirmed, capped, Cut(d?.Requirement, 500),
                Cut(d?.Candidate, 500), quotes, Cut(d?.Missing, 500), Cut(d?.Comment, 1000));
        }).ToList();
        var requirements = draft.Requirements.Take(20)
            .Select(r => r with { Requirement = Cut(r.Requirement, 300)!, Quote = Cut(r.Quote, 300), Comment = Cut(r.Comment, 500), Verified = ScreeningRules.Found(source, r.Quote) })
            .Select(r => r.Status == "confirmed" && !r.Verified ? r with { Status = "listed" } : r) // «подтверждено» без найденной цитаты — только «перечислено»
            .ToList();
        // Профильный стаж — не больше общего (HH считает общий стаж по-своему; даты мест работы включительно дают лишний месяц).
        var relevant = RelevantMonths(resume.Jobs, draft.RelevantJobs, now) is { } months && resume.ExperienceMonths is { } total ? Math.Min(months, total)
            : RelevantMonths(resume.Jobs, draft.RelevantJobs, now);
        var details = new HhMatchDetails(criteria, requirements, resume.ExperienceMonths, relevant, draft.Skills.Take(60).ToList(),
            List(draft.Strengths), List(draft.Weaknesses), List(draft.Missing), List(draft.Unconfirmed), List(draft.Mismatches), List(draft.ToVerify), string.Empty,
            Cut(draft.RecommendationText, 1000), draft.Confidence is { } conf ? Math.Clamp(conf, 0, 1) : null, hidden, resume.Full, Salary(resume, vacancy),
            draft.JobProfiles?.Take(20).ToList());
        return Total(details);
    }

    /// <summary>Итог из критериев: процент, полнота, неподтверждённые, категория, рекомендация.</summary>
    private static HhScore Total(HhMatchDetails details)
    {
        var score = ScreeningRules.Overall(details.Criteria.Select(c => c.Points));
        var completeness = (int)Math.Round(ScreeningRules.Coverage(details.Criteria.Select(c => (c.Weight, c.Confirmed))) * 100);
        var unconfirmed = details.Criteria.Count(c => !c.Confirmed);
        return new HhScore(score, completeness, unconfirmed, HhSearchRules.Category(score), details with { Recommendation = Recommendation(score, completeness) });
    }

    /// <summary>
    /// Пересчёт при смене весов вакансии — без нового вызова модели: доля веса каждого критерия (Ratio) и подтверждённость сохраняются, баллы —
    /// по новым весам с теми же правилами.
    /// </summary>
    public static HhScore Rescore(HhMatchDetails details, IReadOnlyDictionary<string, int> weights)
    {
        var criteria = details.Criteria.Select(c =>
        {
            var weight = weights.GetValueOrDefault(c.Code, c.Weight);
            var (points, capped) = ScreeningRules.Points(weight, c.Status, c.Ratio * weight, c.Confirmed);
            return c with { Weight = weight, Points = points, Capped = capped };
        }).ToList();
        return Total(details with { Criteria = criteria });
    }

    /// <summary>Профильный стаж: сумма периодов мест работы, которые модель отметила как относящиеся к вакансии (пересечения не считаются дважды).</summary>
    public static int? RelevantMonths(IReadOnlyList<HhJob> jobs, IReadOnlyList<int> relevant, DateTimeOffset now)
    {
        var periods = relevant.Distinct().Where(i => i >= 1 && i <= jobs.Count).Select(i => jobs[i - 1])
            .Select(j => (Start: Month(j.Start), End: Month(j.End) ?? (now.Year * 12) + now.Month - 1))
            .Where(p => p.Start is not null && p.End >= p.Start).Select(p => (Start: p.Start!.Value, p.End)).OrderBy(p => p.Start).ToList();
        if (relevant.Count == 0 || periods.Count == 0)
        {
            return relevant.Count == 0 ? 0 : null;
        }

        int total = 0, curStart = periods[0].Start, curEnd = periods[0].End;
        foreach (var (start, end) in periods.Skip(1))
        {
            if (start <= curEnd + 1)
            {
                curEnd = Math.Max(curEnd, end);
                continue;
            }

            total += curEnd - curStart + 1;
            (curStart, curEnd) = (start, end);
        }

        return total + (curEnd - curStart + 1);
    }

    private static int? Month(string? date) =>
        DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? (d.Year * 12) + d.Month - 1 : null;

    /// <summary>Зарплата кандидата против вилки вакансии (вилка — в сумах): только при той же валюте; нет данных — unknown, выводов нет.</summary>
    public static HhSalaryComparison Salary(HhResumeData r, HhVacancyBrief v)
    {
        if (r.SalaryAmount is not { } amount || (v.SalaryFrom is null && v.SalaryTo is null))
        {
            return new HhSalaryComparison("unknown", r.SalaryAmount, r.SalaryCurrency, v.SalaryFrom, v.SalaryTo, null);
        }

        if (!string.Equals(r.SalaryCurrency, "UZS", StringComparison.OrdinalIgnoreCase))
        {
            return new HhSalaryComparison("unknown", amount, r.SalaryCurrency, v.SalaryFrom, v.SalaryTo, null);
        }

        return v.SalaryTo is { } to && amount > to ? new HhSalaryComparison("above", amount, "UZS", v.SalaryFrom, to, amount - to)
            : v.SalaryFrom is { } from && amount < from ? new HhSalaryComparison("below", amount, "UZS", from, v.SalaryTo, amount - from)
            : new HhSalaryComparison("within", amount, "UZS", v.SalaryFrom, v.SalaryTo, 0);
    }

    // ---------- AI-запрос поиска ----------

    private static readonly HashSet<string> Experience = ["noExperience", "between1And3", "between3And6", "moreThan6"];

    /// <summary>
    /// Запрос поиска из ответа модели: названия должности (через OR, в желаемой должности), ключевые навыки (любой из, в навыках и опыте), опыт —
    /// только значение справочника HH, регион — город вакансии. Пустые названия — null (тогда — запрос без AI).
    /// </summary>
    public static HhResumeQuery? AiQuery(HhQueryDraft draft, string? areaId)
    {
        static string Term(string s)
        {
            var t = s.Replace("\"", string.Empty).Trim();
            return t.Contains(' ') ? $"\"{t}\"" : t;
        }

        var titles = draft.Titles.Select(t => t.Trim()).Where(t => t.Length is > 1 and <= 60).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        if (titles.Count == 0)
        {
            return null;
        }

        var texts = new List<HhSearchText> { new(Cut(string.Join(" OR ", titles.Select(Term)), 200)!, "all", "title", "all_time") };
        var skills = draft.Skills.Select(s => s.Trim()).Where(s => s.Length is > 1 and <= 40).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        if (skills.Count > 0)
        {
            texts.Add(new HhSearchText(Cut(string.Join(" OR ", skills.Select(Term)), 200)!, "all", "skills,experience", "all_time"));
        }

        return new HhResumeQuery(texts, areaId is null ? [] : [areaId], areaId is null ? null : "living_or_relocation",
            draft.Experience is { } e && Experience.Contains(e) ? [e] : []);
    }

    public static string DetailsJson(HhMatchDetails d) => JsonSerializer.Serialize(d, Json);

    public static HhMatchDetails? Details(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HhMatchDetails>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static HhVacancyBrief Brief(OneBase.Domain.Recruitment.Vacancy v, string? department) =>
        new(v.Title, department, v.Description, v.Requirements, v.Conditions, v.City, v.SalaryFrom, v.SalaryTo, v.EmploymentType);

    private static List<string> List(IReadOnlyList<string> items) => items.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => Cut(s.Trim(), 300)!).Take(10).ToList();

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
