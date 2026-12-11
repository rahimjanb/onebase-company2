using System.Text.Json.Serialization;

namespace OneBase.AI.Analytik.Pulse;

/// <summary>Уровень события «Пульса»: критично, внимание, хорошо, инфо. Порядок показа везде один — critical → warning → good → info.</summary>
public static class PulseLevels
{
    public const string Critical = "critical";
    public const string Warning = "warning";
    public const string Good = "good";
    public const string Info = "info";

    public static readonly IReadOnlyList<string> All = [Critical, Warning, Good, Info];

    public static int Rank(string level) => level switch
    {
        Critical => 4,
        Warning => 3,
        Good => 2,
        _ => 1,
    };

    public static string Label(string level) => level switch
    {
        Critical => "Критично",
        Warning => "Внимание",
        Good => "Хорошо",
        _ => "Инфо",
    };
}

/// <summary>Отдел события: код (для фильтра и задач), название, иконка lucide, отдел раздела «Задачи» для «+ Задача».</summary>
public sealed record PulseDepartment(string Code, string Name, string Icon, string? TaskDepartment);

public static class PulseDepartments
{
    public static readonly PulseDepartment Sales = new("sales", "Продажи", "chart-line", "sales");
    public static readonly PulseDepartment Production = new("production", "Производство", "factory", "production");
    public static readonly PulseDepartment Warehouse = new("warehouse", "Склад и снабжение", "warehouse", "procurement");
    public static readonly PulseDepartment Hr = new("hr", "HR", "users", "hr");
    public static readonly PulseDepartment Finance = new("finance", "Финансы", "wallet", "finance");
    public static readonly PulseDepartment Tasks = new("tasks", "Задачи", "circle-check", null);

    /// <summary>Порядок чипов отделов на странице.</summary>
    public static readonly IReadOnlyList<PulseDepartment> All = [Sales, Production, Warehouse, Hr, Finance, Tasks];

    public static PulseDepartment? Of(string code) => All.FirstOrDefault(d => d.Code == code);
}

/// <summary>Главная цифра события: значение («110 млн сум»), изменение («−41%») и его тон (уровень).</summary>
public sealed record PulseMetric(string Value, string? Delta = null, string? DeltaTone = null);

/// <summary>Кнопка-действие: подпись и страница OneBase.</summary>
public sealed record PulseAction(string Label, string Href);

/// <summary>Точка ряда или строка рейтинга: подпись, значение (для высоты/ширины) и готовый текст числа.</summary>
public sealed record PulseVizPoint(string Label, decimal Value, string? Text = null);

/// <summary>Значение «было / стало»: число для размера, текст числа, подпись.</summary>
public sealed record PulseVizValue(decimal Value, string Text, string? Label = null);

/// <summary>Ряд кружков «3 из 9»: подпись, всего, отмечено, иконка lucide, тон (уровень).</summary>
public sealed record PulseVizDots(string Label, int Total, int Marked, string Icon, string Tone);

/// <summary>
/// Инфографика события вместо фото — рисуется на экране из этих чисел. Type: trend_bars, compare_bars, compare_columns, waffle, ring, streak,
/// people, segments, ranking. Заполнены только поля своего типа; числа — только из данных отделов (их считает код, модель лишь выбирает
/// вариант из подготовленных).
/// </summary>
public sealed record PulseViz(
    string Type,
    IReadOnlyList<PulseVizPoint>? Points = null,
    string? Unit = null,
    PulseVizValue? Prev = null,
    PulseVizValue? Curr = null,
    string? Delta = null,
    IReadOnlyList<PulseVizDots>? Dots = null,
    string? Note = null,
    int? Total = null,
    int? Marked = null,
    string? Caption = null,
    string? Badge = null,
    decimal? Percent = null,
    decimal? PrevPercent = null,
    IReadOnlyList<string>? Days = null,
    int? Count = null,
    int? Done = null,
    int? Near = null,
    int? SegmentSize = null,
    string? Headline = null,
    IReadOnlyList<string>? Legend = null,
    IReadOnlyList<PulseVizPoint>? Items = null,
    string? Footer = null)
{
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal)
    {
        "trend_bars", "compare_bars", "compare_columns", "waffle", "ring", "streak", "people", "segments", "ranking",
    };
}

/// <summary>
/// Событие «Пульса»: что случилось (title), какая цифра (metric), почему (reasons — только из данных), что сделать (action), инфографика.
/// Key — устойчивый ключ «что это за новость» (одна и та же проблема в разные дни — один ключ): по нему считается новизна. Fresh — новость
/// (впервые, вернулась после паузы, изменилась); Streak — какой день подряд событие в пульсе. RequiredPermission и SalesScoped — кому
/// событие показывать (как разделы отчётов «Аналитика»).
/// </summary>
public sealed record PulseEvent(
    string Id,
    string Key,
    string Level,
    string Department,
    string DepartmentName,
    string? Scope,
    string DepartmentIcon,
    string Title,
    PulseMetric Metric,
    string Description,
    IReadOnlyList<string> Reasons,
    PulseAction? Action,
    PulseViz? Viz,
    DateTimeOffset OccurredAt,
    string? RequiredPermission,
    bool SalesScoped,
    decimal? Value = null,
    bool IsHero = false,
    bool Fresh = true,
    int Streak = 1,
    bool Urgent = false,
    double Score = 0,
    string? TaskDepartment = null);

/// <summary>Пункт плана на день: текст и событие, из которого он (для «Создать N задач» и перехода к событию).</summary>
public sealed record PulsePlanItem(string Text, string? EventId);

/// <summary>
/// Пульс компании за день — хранится в analytik.Reports (Kind = pulse, PeriodFrom = PeriodTo = Date). Date — день пульса (утро формирования),
/// DataDay — последний полный день данных. Summary — «День в двух словах»; AiWritten — тексты написала модель (иначе — код по шаблону),
/// AiNote — почему модель не участвовала. Memory — значения без своей истории (просроченные задачи, стоимость склада): с ними сравнит
/// пульс следующего дня.
/// </summary>
public sealed record PulseDoc(
    DateOnly Date,
    DateOnly DataDay,
    string Label,
    string DataLabel,
    DateTimeOffset GeneratedAt,
    string Trigger,
    string Summary,
    bool AiWritten,
    string? AiNote,
    IReadOnlyList<PulseEvent> Events,
    IReadOnlyList<PulsePlanItem> Plan,
    IReadOnlyDictionary<string, decimal> Memory,
    IReadOnlyList<string> Notes);

public sealed record PulseCounts(int Critical, int Warning, int Good, int Info, int Total);

/// <summary>Пульс для читателя: только события по его правам; Summary и план — по ним же (если часть скрыта — пересобраны кодом).</summary>
public sealed record PulseView(
    Guid Id,
    DateOnly Date,
    DateOnly DataDay,
    string Label,
    string DataLabel,
    DateTimeOffset GeneratedAt,
    string Trigger,
    string Summary,
    bool AiWritten,
    bool SummaryByAi,
    string? AiNote,
    PulseCounts Counts,
    IReadOnlyList<PulseEvent> Events,
    IReadOnlyList<PulsePlanItem> Plan,
    DateOnly? Prev,
    DateOnly? Next,
    bool Partial,
    bool CanRebuild,
    bool CanSend,
    IReadOnlyList<string> Notes);

/// <summary>Сжатая лента для карусели сайдбара: до 5 событий (главное + самые важные), всего событий и есть ли критичные.</summary>
public sealed record PulseFeed(Guid Id, DateOnly Date, string Label, DateTimeOffset GeneratedAt, int Total, bool HasCritical, bool AiWritten,
    IReadOnlyList<PulseEvent> Events);

/// <summary>
/// Кандидат в события до отбора: само событие, сила отклонения (0 — обычно, 1 — сильно, до 1,5), варианты инфографики (модель может выбрать
/// другой из них, но не придумать свой) и факты — строки с цифрами, из которых модели можно писать текст.
/// </summary>
public sealed record PulseCandidate(PulseEvent Event, double Strength, IReadOnlyList<PulseViz> VizOptions, IReadOnlyList<string> Facts)
{
    [JsonIgnore]
    public string Key => Event.Key;
}

/// <summary>Событие прошлого пульса — для новизны: ключ, день пульса, уровень, значение, было ли главным.</summary>
public sealed record PulseHistoryEntry(string Key, DateOnly Date, string Level, decimal? Value, bool Hero);
