using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OneBase.Domain.Recruitment;

namespace OneBase.Application.Recruitment;

/// <summary>
/// Правила AI-вопросов вакансии без модели: категории (A–F по ТЗ; G — уточняющие, рождаются в интервью), сколько вопросов и какие категории по
/// умолчанию, уровень и сложность, отпечаток вакансии (повторная генерация по тем же данным не нужна), очистка набора от модели (неизвестные
/// категории, выключенные категории, лишние вопросы сверх настройки, повторы — в том числе одинаковые по смыслу разными словами), рекомендация
/// итогового отчёта.
/// </summary>
public static partial class AiQuestionRules
{
    public const string General = "general";
    public const string Professional = "professional";
    public const string Situational = "situational";
    public const string Technical = "technical";
    public const string Behavioral = "behavioral";
    public const string Management = "management";
    public const string Clarifying = "clarifying";

    public static readonly string[] Categories = [General, Professional, Situational, Technical, Behavioral, Management];

    public static string CategoryLabel(string category) => category switch
    {
        General => "Общие",
        Professional => "Профессиональные",
        Situational => "Практические ситуации",
        Technical => "Технические",
        Behavioral => "Поведенческие",
        Management => "Управленческие",
        Clarifying => "Уточняющие",
        _ => category,
    };

    /// <summary>По ТЗ: общих 3–5, профессиональных 5–10, ситуационных 3–5, поведенческих 2–3; технических и управленческих — если относятся.</summary>
    public static readonly IReadOnlyDictionary<string, int> DefaultCounts = new Dictionary<string, int>
    {
        [General] = 4, [Professional] = 7, [Situational] = 4, [Technical] = 3, [Behavioral] = 3, [Management] = 3,
    };

    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        [General] = (0, 8), [Professional] = (0, 15), [Situational] = (0, 8), [Technical] = (0, 10), [Behavioral] = (0, 5), [Management] = (0, 8),
    };

    /// <summary>on — всегда, off — никогда, auto — только если относится к должности (решает анализ вакансии).</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultModes = new Dictionary<string, string>
    {
        [General] = "on", [Professional] = "on", [Situational] = "on", [Technical] = "auto", [Behavioral] = "on", [Management] = "auto",
    };

    public static readonly string[] Modes = ["on", "off", "auto"];
    public static readonly string[] Levels = ["auto", "junior", "middle", "senior", "lead"];
    public static readonly string[] Difficulties = ["auto", "basic", "standard", "advanced"];
    public static readonly string[] QuestionDifficulties = ["basic", "standard", "advanced"];
    public const int MaxQuestions = 60;
    public const int MaxText = 600;
    public const int DefaultChatBudget = 8;

    public sealed record Settings(string Level, string Difficulty, IReadOnlyDictionary<string, int> Counts, IReadOnlyDictionary<string, string> Modes, int ChatBudget,
        bool AutoGenerate);

    public static readonly Settings Defaults = new("auto", "auto", DefaultCounts, DefaultModes, DefaultChatBudget, true);

    /// <summary>Настройки вакансии (строки нет — по умолчанию); непонятные значения — по умолчанию.</summary>
    public static Settings Of(VacancyQuestionSettings? row)
    {
        if (row is null)
        {
            return Defaults;
        }

        var counts = Read<int>(row.CountsJson);
        var modes = Read<string>(row.CategoriesJson);
        return new Settings(
            Levels.Contains(row.Level) ? row.Level : "auto",
            Difficulties.Contains(row.Difficulty) ? row.Difficulty : "auto",
            Categories.ToDictionary(c => c, c => counts.TryGetValue(c, out var n) ? Math.Clamp(n, Ranges[c].Min, Ranges[c].Max) : DefaultCounts[c]),
            Categories.ToDictionary(c => c, c => modes.TryGetValue(c, out var m) && Modes.Contains(m) ? m : DefaultModes[c]),
            Math.Clamp(row.ChatBudget, 1, 30),
            row.AutoGenerate);
    }

    private static Dictionary<string, T> Read<T>(string? json)
    {
        try
        {
            return json is null ? [] : JsonSerializer.Deserialize<Dictionary<string, T>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string Json<T>(IReadOnlyDictionary<string, T> map) => JsonSerializer.Serialize(map);

    /// <summary>Что влияет на набор: уровень, сложность, количества и категории (не бюджет переписки и не автогенерация).</summary>
    public static string SettingsJson(Settings s) =>
        JsonSerializer.Serialize(new { level = s.Level, difficulty = s.Difficulty, counts = s.Counts, categories = s.Modes });

    /// <summary>Отпечаток вакансии и настроек: тот же — набор актуален, повторно генерировать незачем; другой — набор «устарел».</summary>
    public static string SourceHash(Vacancy v, string? department, Settings s)
    {
        var text = string.Join('\u001f', v.Title, v.Description, v.Requirements, v.Conditions, v.City, v.EmploymentType,
            v.SalaryFrom?.ToString(CultureInfo.InvariantCulture), v.SalaryTo?.ToString(CultureInfo.InvariantCulture), department, SettingsJson(s));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>Есть ли в вакансии, из чего делать вопросы (кроме названия): описание или требования.</summary>
    public static bool HasSubstance(Vacancy v) => !string.IsNullOrWhiteSpace(v.Description) || !string.IsNullOrWhiteSpace(v.Requirements);

    // ---------- Набор: очистка ----------

    /// <summary>Вопрос черновика набора (от модели или HR).</summary>
    public sealed record Draft(string Category, string Competency, string Text, string Difficulty, string? Expected, string Origin, bool Approved);

    /// <summary>
    /// Набор для сохранения: сначала сохранённые вопросы HR (утверждённые — без изменений), затем вопросы модели — только известных и не выключенных
    /// категорий, не больше заданного количества в категории, без повторов (одинаковых и одинаковых по смыслу — с вопросами HR и между собой),
    /// с нормальной длиной; сложность и компетенция по умолчанию. notes — что отброшено (в журнал версии).
    /// </summary>
    public static List<Draft> Clean(IEnumerable<Draft> generated, IReadOnlyList<Draft> keep, Settings s, out List<string> notes)
    {
        notes = [];
        var result = new List<Draft>();
        foreach (var k in keep)
        {
            if (!result.Any(r => Same(r.Text, k.Text)))
            {
                result.Add(k);
            }
        }

        var perCategory = Categories.ToDictionary(c => c, c => result.Count(r => r.Category == c));
        var duplicates = 0;
        var overflow = 0;
        var off = 0;
        foreach (var raw in generated)
        {
            var category = raw.Category.Trim().ToLowerInvariant();
            var text = Squash(raw.Text);
            if (!Categories.Contains(category) || text.Length < 10)
            {
                continue;
            }

            if (s.Modes[category] == "off")
            {
                off++;
                continue;
            }

            if (result.Any(r => Same(r.Text, text)))
            {
                duplicates++;
                continue;
            }

            if (perCategory[category] >= s.Counts[category] || result.Count >= MaxQuestions)
            {
                overflow++;
                continue;
            }

            perCategory[category]++;
            result.Add(raw with
            {
                Category = category,
                Text = Cut(text, MaxText),
                Competency = Cut(string.IsNullOrWhiteSpace(raw.Competency) ? CategoryLabel(category) : Squash(raw.Competency), 200),
                Difficulty = QuestionDifficulties.Contains(raw.Difficulty?.Trim().ToLowerInvariant()) ? raw.Difficulty!.Trim().ToLowerInvariant() : "standard",
                Expected = raw.Expected is { } e && !string.IsNullOrWhiteSpace(e) ? Cut(Squash(e), 1000) : null,
            });
        }

        if (duplicates > 0)
        {
            notes.Add($"повторов отброшено: {duplicates}");
        }

        if (overflow > 0)
        {
            notes.Add($"сверх настройки отброшено: {overflow}");
        }

        if (off > 0)
        {
            notes.Add($"из выключенных категорий отброшено: {off}");
        }

        return result;
    }

    /// <summary>
    /// Одинаковые вопросы: одинаковый текст без знаков и регистра или одинаковые по смыслу разными словами — у слов от 4 букв совпадают основы
    /// (первые 5 букв) на 70% и больше (коэффициент Жаккара).
    /// </summary>
    public static bool Same(string a, string b)
    {
        var na = Plain(a);
        var nb = Plain(b);
        if (na == nb)
        {
            return true;
        }

        var sa = Stems(na);
        var sb = Stems(nb);
        if (sa.Count == 0 || sb.Count == 0)
        {
            return false;
        }

        var common = sa.Intersect(sb).Count();
        return (double)common / sa.Union(sb).Count() >= 0.7;
    }

    private static string Plain(string text) => Letters().Replace(text.ToLowerInvariant().Replace('ё', 'е'), " ").Trim();

    private static HashSet<string> Stems(string plain) =>
        plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 4 && !StopWords.Contains(w)).Select(w => w.Length > 5 ? w[..5] : w).ToHashSet();

    private static readonly HashSet<string> StopWords =
        ["какой", "какие", "какая", "каким", "какую", "каких", "расскажите", "опишите", "будете", "будет", "вашем", "ваших", "вашей", "ваша", "ваше", "ваши", "если", "когда",
         "этого", "этом", "этой", "который", "которые", "работы", "работе", "работа", "есть", "было", "были", "можете", "делать", "сделаете"];

    private static string Squash(string text) => Spaces().Replace(text.Trim(), " ");

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex Letters();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    // ---------- Итоговый отчёт ----------

    public const string PassToHr = "pass_to_hr";
    public const string AdditionalCheck = "additional_check";
    public const string InsufficientInfo = "insufficient_info";

    public static string RecommendationLabel(string code) => code switch
    {
        PassToHr => "Рекомендуется передать HR",
        AdditionalCheck => "Требуется дополнительная проверка",
        InsufficientInfo => "Недостаточно информации",
        _ => code,
    };

    /// <summary>
    /// Рекомендация AI — совет HR, не решение о найме: оценённых ответов меньше трёх — недостаточно информации; средняя от 7 и нет провала (≤ 3) в
    /// профессиональных, технических и практических вопросах — передать HR; иначе — дополнительная проверка.
    /// </summary>
    public static string Recommendation(int answered, decimal? average, bool coreFailure) =>
        answered < 3 || average is null ? InsufficientInfo : average >= 7 && !coreFailure ? PassToHr : AdditionalCheck;

    public static readonly string[] CoreCategories = [Professional, Technical, Situational];

    /// <summary>Шкала оценки ответа (ТЗ): 0–3 недостаточно, 4–5 слабо, 6–7 удовлетворительно, 8–9 хорошо, 10 отлично.</summary>
    public static string ScoreLabel(int score) => score switch
    {
        <= 3 => "недостаточный ответ",
        <= 5 => "слабое понимание",
        <= 7 => "удовлетворительное понимание",
        <= 9 => "хороший ответ",
        _ => "отличный ответ",
    };
}
