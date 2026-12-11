using OneBase.Domain.Recruitment;

namespace OneBase.Application.Recruitment.Kanban;

/// <summary>Колонка доски: ключ, название, этапы заявки в ней.</summary>
public sealed record KanbanColumn(string Key, string Title, IReadOnlyList<ApplicationStage> Stages);

/// <summary>Причина отказа: код (CandidateApplication.CloseReason) и подпись.</summary>
public sealed record RejectReasonOption(string Code, string Label);

/// <summary>
/// Правила доски подбора без базы: девять колонок, допустимые ручные переходы, что требует формы (причина отказа, собеседование, оффер,
/// стажировка), причины отказа и быстрые представления.
/// </summary>
public static class KanbanRules
{
    public const string Applications = "applications";
    public const string Candidates = "candidates";
    public const string Waiting = "waiting";
    public const string Interview = "interview";
    public const string Decision = "decision";
    public const string Offer = "offer";
    public const string Internship = "internship";
    public const string Rejected = "rejected";
    public const string Closed = "closed";

    /// <summary>
    /// Колонки в порядке воронки. «Ожидание отклика» этапов не имеет: туда сами попадают заявки «Заявки на вакансию» и «Кандидаты», у которых
    /// последнее сообщение в диалоге наше (AI или HR) и кандидат ещё не ответил; ответил — заявка снова в своей колонке.
    /// </summary>
    public static readonly IReadOnlyList<KanbanColumn> Columns =
    [
        new(Applications, "Заявки на вакансию", [ApplicationStage.New]),
        new(Candidates, "Кандидаты", [ApplicationStage.Screening]),
        new(Waiting, "Ожидание отклика", []),
        new(Interview, "Собеседование", [ApplicationStage.Interview]),
        new(Decision, "Ожидают решения", [ApplicationStage.Decision]),
        new(Offer, "Оффер", [ApplicationStage.Offer]),
        new(Internship, "На стажировке", [ApplicationStage.Internship]),
        new(Rejected, "Отказ", [ApplicationStage.Rejected, ApplicationStage.Withdrawn]),
        new(Closed, "Закрыто", [ApplicationStage.Hired]),
    ];

    public static KanbanColumn? Column(string? key) => Columns.FirstOrDefault(c => c.Key == key);

    /// <summary>Колонка этапа без учёта ожидания ответа.</summary>
    public static string ColumnOf(ApplicationStage stage) => Columns.First(c => c.Stages.Contains(stage)).Key;

    /// <summary>Колонка заявки: открытая заявка New/Screening, где ждём ответа кандидата, — «Ожидание отклика».</summary>
    public static string ColumnOf(ApplicationStage stage, bool waiting) =>
        waiting && stage is ApplicationStage.New or ApplicationStage.Screening ? Waiting : ColumnOf(stage);

    /// <summary>
    /// Куда HR может перенести заявку вручную. Вперёд — по воронке, назад — на шаг (с комментарием в истории), в «Отказ» — из любой открытой.
    /// Закрытую («Отказ», «Закрыто») можно только вернуть в работу: в «Заявки» или «Кандидаты».
    /// </summary>
    public static IReadOnlyList<ApplicationStage> Targets(ApplicationStage from) => from switch
    {
        ApplicationStage.New => [ApplicationStage.Screening, ApplicationStage.Interview, ApplicationStage.Rejected],
        ApplicationStage.Screening => [ApplicationStage.New, ApplicationStage.Interview, ApplicationStage.Rejected],
        ApplicationStage.Interview => [ApplicationStage.Screening, ApplicationStage.Decision, ApplicationStage.Rejected],
        ApplicationStage.Decision => [ApplicationStage.Interview, ApplicationStage.Offer, ApplicationStage.Rejected],
        ApplicationStage.Offer => [ApplicationStage.Decision, ApplicationStage.Internship, ApplicationStage.Hired, ApplicationStage.Rejected],
        ApplicationStage.Internship => [ApplicationStage.Hired, ApplicationStage.Rejected],
        _ => [ApplicationStage.New, ApplicationStage.Screening], // Hired, Rejected, Withdrawn — повторно открыть
    };

    /// <summary>Этап колонки, куда переносят карточку (у «Отказа» — Rejected; «Ожидание отклика» не принимает карточки).</summary>
    public static ApplicationStage? StageOf(string column) => column switch
    {
        Waiting => null,
        Rejected => ApplicationStage.Rejected,
        _ => Column(column)?.Stages.FirstOrDefault() is { } s ? s : null,
    };

    /// <summary>
    /// Что нужно для переноса: reason — причина отказа; interview — назначить собеседование (если его нет); offer — оффер (форма); internship —
    /// стажировка (форма); internship_result — итог стажировки (оценка, пройдена ли). null — переносится сразу.
    /// </summary>
    public static string? Requirement(ApplicationStage from, ApplicationStage to, bool hasInterview, bool offerAccepted) => to switch
    {
        ApplicationStage.Rejected => "reason",
        ApplicationStage.Interview when !hasInterview && from is ApplicationStage.New or ApplicationStage.Screening => "interview",
        ApplicationStage.Offer when from == ApplicationStage.Decision => "offer",
        ApplicationStage.Internship => "internship",
        ApplicationStage.Hired when from == ApplicationStage.Offer && !offerAccepted => "offer_accepted",
        ApplicationStage.Hired when from == ApplicationStage.Internship => "internship_result",
        _ => null,
    };

    public const string Other = "OTHER";

    /// <summary>Причины отказа (CloseReason). Решение AI сохраняется с объяснением в истории; кандидату причина не показывается.</summary>
    public static readonly IReadOnlyList<RejectReasonOption> RejectReasons =
    [
        new("REQUIREMENTS_MISMATCH", "Не соответствует требованиям вакансии"),
        new("LOW_EXPERIENCE", "Недостаточный опыт"),
        new("LOW_SKILLS", "Недостаточные профессиональные навыки"),
        new("INTERVIEW_FAILED", "Не подходит по результатам собеседования"),
        new("SALARY_MISMATCH", "Не устроили зарплатные ожидания"),
        new("CANDIDATE_WITHDREW", "Кандидат самостоятельно отказался"),
        new("OFFER_DECLINED", "Кандидат отклонил оффер"),
        new("NO_RESPONSE", "Кандидат не вышел на связь"),
        new("INTERNSHIP_FAILED", "Не прошёл стажировку"),
        new(Other, "Другая причина"),
    ];

    /// <summary>Подпись причины закрытия: отказ доски или намерение кандидата (CandidateIntents).</summary>
    public static string? ReasonLabel(string? code) =>
        code is null ? null : RejectReasons.FirstOrDefault(r => r.Code == code)?.Label ?? CandidateIntents.Label(code);

    /// <summary>Кандидат отказался сам (этап «Отозвал»), а не компания.</summary>
    public static bool ByCandidate(string? code) => code is "CANDIDATE_WITHDREW" or "OFFER_DECLINED";

    public static readonly string[] QuickViews = ["all", "mine", "new", "ai", "attention", "waiting", "today", "hired", "rejected"];

    /// <summary>Длина колонки за один запрос (дальше — «Показать ещё»).</summary>
    public const int PageSize = 30;

    public const int MaxPageSize = 100;
}
