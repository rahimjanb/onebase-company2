using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OneBase.Application.Field;

namespace OneBase.Application.Recruitment.Hh;

/// <summary>Критерий соответствия вакансии: код, название, вес по умолчанию (в сумме 100).</summary>
public sealed record HhCriterion(string Code, string Label, int DefaultWeight);

/// <summary>Допустимые границы числовой настройки поиска.</summary>
public sealed record HhRange(int Min, int Max);

/// <summary>Настройки поиска HH (ввод HR). Null — не менять.</summary>
public sealed record HhSearchSettingsInput(
    bool? Enabled = null,
    int? IntervalMinutes = null,
    int? MinScore = null,
    int? ResultsPerVacancy = null,
    int? SearchRequestsPerDay = null,
    int? AutoFullResumesPerDay = null,
    int? FullResumesPerDay = null,
    int? ContactsPerDay = null,
    int? AiPerVacancyRun = null,
    int? AiPerDay = null,
    bool? NotifyNew = null,
    int? NotifyMinScore = null,
    int? RetentionDays = null,
    IReadOnlyList<string>? CompanyProducts = null,
    IReadOnlyList<string>? CompanyChannels = null,
    string? CompanyModel = null,
    int? MaxResumeAgeDays = null,
    IReadOnlyList<string>? JobSearchStatuses = null);

/// <summary>Поиск HH по вакансии (ввод HR): участвует, приоритетная, веса критериев, свой порог, свой запрос поиска (null — не менять).</summary>
public sealed record HhVacancySearchInput(bool? Enabled = null, bool? Priority = null, IReadOnlyDictionary<string, int>? Weights = null, int? MinScore = null,
    bool ClearMinScore = false, HhResumeQuery? Query = null, bool ResetQuery = false, MatchThresholds? Thresholds = null, bool ResetThresholds = false,
    VacancyProfileInput? Profile = null, bool ResetProfile = false);

/// <summary>Пункт справочника для экрана.</summary>
public sealed record HhTaxonomyItemView(string Code, string Label, string Group);

/// <summary>Справочники отраслевого анализа для экрана (выбор в профиле вакансии и компании).</summary>
public sealed record HhTaxonomyView(IReadOnlyList<HhTaxonomyItemView> Roles, IReadOnlyList<HhTaxonomyItemView> Products, IReadOnlyList<HhTaxonomyItemView> Channels,
    IReadOnlyList<HhTaxonomyItemView> Models, IReadOnlyList<HhTaxonomyItemView> Duties, IReadOnlyList<HhTaxonomyItemView> Skills)
{
    public static HhTaxonomyView Instance { get; } = new(V(IndustryTaxonomy.Roles), V(IndustryTaxonomy.Products), V(IndustryTaxonomy.Channels),
        V(IndustryTaxonomy.Models), V(IndustryTaxonomy.Duties), V(IndustryTaxonomy.Skills));

    private static List<HhTaxonomyItemView> V(IReadOnlyList<TaxonomyItem> items) => items.Select(i => new HhTaxonomyItemView(i.Code, i.Label, i.Group)).ToList();
}

/// <summary>
/// Правила «HeadHunter AI Search», не зависящие от базы: пять критериев соответствия и веса (по умолчанию 30/25/20/15/10, у вакансии — свои,
/// в сумме 100), категории процента (90 / 75 / 60), ключ человека, отпечаток резюме (изменилось ли — пересчитать оценку), проверка запроса
/// поиска и настроек.
/// </summary>
public static class HhSearchRules
{
    public static readonly IReadOnlyList<HhCriterion> Criteria =
    [
        new("skills", "Профессиональные навыки", 30),
        new("experience", "Опыт работы", 25),
        new("duties", "Соответствие обязанностям", 20),
        new("practice", "Практические знания", 15),
        new("extra", "Дополнительные требования", 10),
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyDictionary<string, int> DefaultWeights { get; } = Criteria.ToDictionary(c => c.Code, c => c.DefaultWeight);

    /// <summary>Веса вакансии из JSON; пусто или испорчено — по умолчанию.</summary>
    public static IReadOnlyDictionary<string, int> Weights(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return DefaultWeights;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, int>>(json, Json);
            return parsed is not null && ValidWeights(parsed) is null ? Criteria.ToDictionary(c => c.Code, c => parsed[c.Code]) : DefaultWeights;
        }
        catch (JsonException)
        {
            return DefaultWeights;
        }
    }

    /// <summary>Ошибка в весах (для HR) или null: все пять критериев, каждый 0–100, в сумме 100.</summary>
    public static string? ValidWeights(IReadOnlyDictionary<string, int> weights)
    {
        if (Criteria.Any(c => !weights.ContainsKey(c.Code)) || weights.Keys.Any(k => Criteria.All(c => c.Code != k)))
        {
            return "Укажите веса всех пяти критериев: навыки, опыт, обязанности, практические знания, дополнительные требования.";
        }

        if (weights.Values.Any(v => v is < 0 or > 100))
        {
            return "Вес критерия — от 0 до 100.";
        }

        return weights.Values.Sum() == 100 ? null : $"Сумма весов должна быть 100 (сейчас {weights.Values.Sum()}).";
    }

    public static string WeightsJson(IReadOnlyDictionary<string, int> weights) => JsonSerializer.Serialize(Criteria.ToDictionary(c => c.Code, c => weights[c.Code]), Json);

    /// <summary>Категория процента соответствия: 90–100 — очень высокое, 75–89 — высокое, 60–74 — среднее, ниже 60 — низкое.</summary>
    public static string Category(int score) => score switch
    {
        >= 90 => "very_high",
        >= 75 => "high",
        >= 60 => "medium",
        _ => "low",
    };

    public static string CategoryLabel(string? category) => category switch
    {
        "very_high" => "очень высокое соответствие",
        "high" => "высокое соответствие",
        "medium" => "среднее соответствие",
        "low" => "низкое соответствие",
        _ => "не оценено",
    };

    /// <summary>Один человек — одна запись: «o:» + ID соискателя HH (owner.id), иначе «r:» + ID резюме.</summary>
    public static string PersonKey(HhResumeData r) => !string.IsNullOrWhiteSpace(r.OwnerId) ? $"o:{r.OwnerId.Trim()}" : $"r:{r.Id}";

    /// <summary>Резюме для хранения: без ФИО, контактов и сайтов (они — только зашифрованными после открытия) и без ссылки со списанием.</summary>
    public static HhResumeData Stored(HhResumeData r) => r with
    {
        FirstName = null,
        LastName = null,
        MiddleName = null,
        Contacts = [],
        Sites = [],
        ContactLinks = new HhContactLinks(null, null),
    };

    public static string DataJson(HhResumeData r) => JsonSerializer.Serialize(Stored(r) with { RawJson = string.Empty }, Json);

    public static HhResumeData? FromDataJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HhResumeData>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Отпечаток содержания резюме (SHA-256): должность, город, зарплата, стаж, места работы и обязанности, образование, навыки, «о себе», языки,
    /// условия, дата обновления на HH, полнота. Ссылки и контакты не входят — меняются без изменения содержания.
    /// </summary>
    public static string Hash(HhResumeData r)
    {
        var content = new
        {
            r.Full, r.Title, r.Area, r.SalaryAmount, r.SalaryCurrency, r.ExperienceMonths, r.Jobs, r.EducationLevel, r.Education, r.Skills, r.About, r.Languages,
            r.Employments, r.Schedules, r.WorkFormats, r.Relocation, r.RelocationAreas, r.BusinessTrips, r.ProfessionalRoles, r.DriverLicenses, r.Certificates,
            r.UpdatedAt,
        };
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(content, Json))));
    }

    /// <summary>Отпечаток оценки: резюме + веса — изменилось одно из них, оценку нужно пересчитать.</summary>
    public static string AnalysisHash(string resumeHash, IReadOnlyDictionary<string, int> weights) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{resumeHash}|{WeightsJson(weights)}")));

    // ---------- Запрос поиска ----------

    private static readonly HashSet<string> Logics = ["all", "any", "phrase", "except"];
    private static readonly HashSet<string> Fields =
        ["everywhere", "title", "skills", "experience", "experience_company", "experience_position", "experience_description", "education"];
    private static readonly HashSet<string> Periods = ["all_time", "last_year", "last_three_years", "last_six_years"];
    private static readonly HashSet<string> ExperienceValues = ["noExperience", "between1And3", "between3And6", "moreThan6"];
    private static readonly HashSet<string> Relocations = ["living", "living_or_relocation", "living_but_relocation", "relocation"];
    private static readonly HashSet<string> Orders = ["relevance", "publication_time", "salary_desc", "salary_asc"];
    private static readonly HashSet<string> Currencies = ["UZS", "USD", "RUR", "EUR", "KZT"];

    /// <summary>
    /// Запрос поиска — только допустимые значения справочников HH: 1–5 текстовых условий до 200 символов, в поле — значения через запятую,
    /// регионы — числовые ID HH. Возвращает очищенный запрос или исключение с понятным текстом.
    /// </summary>
    public static HhResumeQuery ValidQuery(HhResumeQuery q)
    {
        var texts = q.Texts.Where(t => !string.IsNullOrWhiteSpace(t.Text)).Select(t => t with { Text = t.Text.Trim() }).ToList();
        if (texts.Count is 0 or > 5)
        {
            throw new FieldValidationException("В запросе поиска — от 1 до 5 условий по тексту.");
        }

        foreach (var t in texts)
        {
            if (t.Text.Length > 200)
            {
                throw new FieldValidationException("Условие поиска — не длиннее 200 символов.");
            }

            if (!Logics.Contains(t.Logic) || !Periods.Contains(t.Period) || t.Field.Split(',').Any(f => !Fields.Contains(f.Trim())))
            {
                throw new FieldValidationException("Условие поиска: недопустимое значение logic, field или period (справочник HH).");
            }
        }

        var areas = (q.Areas ?? []).Select(a => a.Trim()).Where(a => a.Length > 0).Distinct().ToList();
        if (areas.Count > 20 || areas.Any(a => !a.All(char.IsAsciiDigit)))
        {
            throw new FieldValidationException("Регионы поиска — числовые ID регионов HH (не больше 20).");
        }

        var experience = (q.Experience ?? []).Distinct().ToList();
        if (experience.Any(x => !ExperienceValues.Contains(x)))
        {
            throw new FieldValidationException("Опыт в запросе — noExperience, between1And3, between3And6 или moreThan6.");
        }

        if (q.Relocation is { } relocation && !Relocations.Contains(relocation))
        {
            throw new FieldValidationException("Переезд в запросе — living, living_or_relocation, living_but_relocation или relocation.");
        }

        if (!Orders.Contains(q.OrderBy))
        {
            throw new FieldValidationException("Сортировка выдачи — relevance, publication_time, salary_desc или salary_asc.");
        }

        if (q.SalaryFrom is < 0 || q.SalaryTo is < 0 || (q.SalaryFrom is { } from && q.SalaryTo is { } to && from > to))
        {
            throw new FieldValidationException("Зарплата в запросе: «от» не больше «до», без отрицательных значений.");
        }

        if (q.Currency is { } currency && !Currencies.Contains(currency))
        {
            throw new FieldValidationException("Валюта в запросе — UZS, USD, RUR, EUR или KZT.");
        }

        var roles = (q.ProfessionalRoles ?? []).Select(r => r.Trim()).Where(r => r.Length > 0).Distinct().ToList();
        if (roles.Count > 20 || roles.Any(r => !r.All(char.IsAsciiDigit)))
        {
            throw new FieldValidationException("Профессиональные роли — числовые ID справочника HH (не больше 20).");
        }

        if (q.HhVacancyId is { } hv && (hv.Length > 50 || !hv.All(char.IsAsciiDigit)))
        {
            throw new FieldValidationException("Вакансия HH для «похожих резюме» — числовой ID.");
        }

        return q with { Texts = texts, Areas = areas, Experience = experience, ProfessionalRoles = roles, DateFrom = null, JobSearchStatuses = null };
    }

    public static string QueryJson(HhResumeQuery q) => JsonSerializer.Serialize(q, Json);

    /// <summary>
    /// Запрос без AI — по названию вакансии: все слова названия в желаемой должности резюме (без пояснений в скобках и кода «#V12»); регион —
    /// город вакансии (или вся страна) с учётом готовых к переезду. AI-запрос по обязанностям и требованиям составляет этап AI-анализа.
    /// </summary>
    public static HhResumeQuery? RulesQuery(string title, string? areaId)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(title, @"\([^)]*\)|#V\d+|[«»""!?]", " ");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim(' ', '-', ',', '.', ';', ':');
        if (text.Length == 0)
        {
            return null;
        }

        return new HhResumeQuery([new HhSearchText(text.Length <= 200 ? text : text[..200], "all", "title", "all_time")],
            areaId is null ? [] : [areaId], areaId is null ? null : "living_or_relocation");
    }

    /// <summary>Отпечаток вакансии для запроса поиска: изменились название, описание, требования, условия, город или зарплата — запрос составить заново.</summary>
    public static string VacancyHash(OneBase.Domain.Recruitment.Vacancy v) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f", v.Title, v.Description, v.Requirements, v.Conditions, v.City,
            v.SalaryFrom?.ToString(System.Globalization.CultureInfo.InvariantCulture), v.SalaryTo?.ToString(System.Globalization.CultureInfo.InvariantCulture)))));

    public static HhResumeQuery? Query(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HhResumeQuery>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---------- Настройки ----------

    /// <summary>Допустимые границы настроек поиска: (минимум, максимум).</summary>
    public static readonly IReadOnlyDictionary<string, HhRange> Ranges = new Dictionary<string, HhRange>
    {
        ["intervalMinutes"] = new(15, 1440),
        ["minScore"] = new(0, 100),
        ["resultsPerVacancy"] = new(1, 100),
        ["searchRequestsPerDay"] = new(0, 2000),
        ["autoFullResumesPerDay"] = new(0, 500),
        ["fullResumesPerDay"] = new(0, 500),
        ["contactsPerDay"] = new(0, 100),
        ["aiPerVacancyRun"] = new(0, 100),
        ["aiPerDay"] = new(0, 1000),
        ["notifyMinScore"] = new(0, 100),
        ["retentionDays"] = new(7, 365),
        ["maxResumeAgeDays"] = new(7, 180),
    };

    public static int InRange(string name, int value, string label)
    {
        var (min, max) = Ranges[name];
        return value >= min && value <= max ? value : throw new FieldValidationException($"{label}: от {min} до {max}.");
    }
}
