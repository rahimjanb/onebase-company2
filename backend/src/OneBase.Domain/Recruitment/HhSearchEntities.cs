using OneBase.Domain.Common;

namespace OneBase.Domain.Recruitment;

// «HeadHunter AI Search» — поиск кандидатов по базе резюме hh.uz под вакансии OneBase. Найденный в базе HH человек — ещё не кандидат OneBase
// (он не откликался и согласия не давал): живёт в своих таблицах, пока HR не добавит его в общую базу (тогда — ссылка CandidateId). Единая
// база кандидатов (Candidates, CandidateSources, Applications) не дублируется: добавление идёт через обычный приём кандидата.

/// <summary>
/// Настройки поиска по базе резюме HH (одна строка, Id = 1). Суточные числа — разрешения OneBase на расход (Quota Guard считает по журналу
/// HhApiCalls за 24 часа): поиск, полное резюме найденного (автоматически и кнопкой HR), платные контакты; AI-анализы — за запуск и за сутки.
/// </summary>
public class HhSearchSettings
{
    public int Id { get; set; } = 1;

    /// <summary>Автоматический поиск по расписанию. По умолчанию выключен — включает HR после «Проверить доступ HH».</summary>
    public bool Enabled { get; set; }

    public int IntervalMinutes { get; set; } = 60;

    /// <summary>Порог соответствия: ниже — кандидат в списке по умолчанию не показывается и уведомлений не даёт.</summary>
    public int MinScore { get; set; } = 60;

    /// <summary>Сколько резюме из выдачи HH брать на вакансию за запуск.</summary>
    public int ResultsPerVacancy { get; set; } = 20;

    public int SearchRequestsPerDay { get; set; } = 200;

    /// <summary>Полных резюме найденных в сутки автоматически (расходует пакет запросов API HH). 0 — только кнопкой HR.</summary>
    public int AutoFullResumesPerDay { get; set; }

    /// <summary>Полных резюме найденных в сутки всего (кнопкой HR и автоматически).</summary>
    public int FullResumesPerDay { get; set; } = 50;

    /// <summary>Платных открытий контактов в сутки (каждое — с подтверждением HR).</summary>
    public int ContactsPerDay { get; set; } = 10;

    public int AiPerVacancyRun { get; set; } = 20;

    public int AiPerDay { get; set; } = 100;

    public bool NotifyNew { get; set; } = true;

    /// <summary>С какого процента соответствия — отдельное уведомление «кандидат 90%+».</summary>
    public int NotifyMinScore { get; set; } = 90;

    /// <summary>Сколько дней хранить найденных, но не добавленных в базу людей после последнего появления в выдаче.</summary>
    public int RetentionDays { get; set; } = 90;

    /// <summary>Свежесть резюме (07.12): ищем и открываем контакты только у резюме, обновлённых не раньше стольких дней назад.</summary>
    public int MaxResumeAgeDays { get; set; } = 60;

    /// <summary>Статусы поиска работы на HH, при которых ищем и открываем контакты (коды через запятую; «не ищет» — никогда).</summary>
    public string JobSearchStatuses { get; set; } = "active_search,looking_for_offers,has_job_offer";

    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }

    /// <summary>Последний результат «Проверить доступ HH» (доступ к поиску, остаток пакета, лимит менеджера) — для панели без запроса к HH.</summary>
    public string? AccessJson { get; set; }

    public DateTimeOffset? AccessCheckedAt { get; set; }

    /// <summary>
    /// Профиль компании (JSON CompanyProfile): что компания продаёт, по каким каналам и как. Подставляется в профиль вакансии продаж, если в её
    /// тексте товары и каналы не указаны (например, «Торговый агент» без описания у производителя сладостей).
    /// </summary>
    public string? CompanyProfileJson { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
}

/// <summary>Состояние поиска по вакансии: ещё не искали, идёт, готово, ошибка, пропущено (нет запроса, нет доступа, лимит).</summary>
public enum HhVacancySearchStatus
{
    Idle,
    Running,
    Done,
    Failed,
    Skipped,
}

/// <summary>
/// Поиск HH по одной вакансии OneBase: участвует ли, приоритетная ли (отдельные уведомления), запрос поиска (HhResumeQuery в JSON — из описания
/// вакансии или правленый HR), веса пяти критериев соответствия, свой порог, состояние последнего прохода и дата, до которой выдача уже
/// просмотрена (date_from следующего прохода).
/// </summary>
public class HhVacancySearch
{
    public Guid VacancyId { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Priority { get; set; }
    public string? QueryJson { get; set; }

    /// <summary>Откуда запрос: ai — составлен по описанию вакансии, rules — по названию и требованиям без AI, hr — правлен HR.</summary>
    public string? QueryOrigin { get; set; }

    /// <summary>Хеш описания вакансии, по которому составлен запрос: изменилась вакансия — запрос составляется заново (если его не правил HR).</summary>
    public string? QuerySourceHash { get; set; }

    public DateTimeOffset? QueryBuiltAt { get; set; }

    /// <summary>Веса критериев (JSON: skills, experience, duties, practice, extra — в сумме 100); null — по умолчанию 30/25/20/15/10.</summary>
    public string? WeightsJson { get; set; }

    public int? MinScore { get; set; }

    /// <summary>Профиль компетенций вакансии (JSON VacancyCompetencyProfile): роль, отрасль, товары, каналы, обязанности, навыки, веса семи критериев.</summary>
    public string? ProfileJson { get; set; }

    /// <summary>Откуда профиль: rules — по тексту вакансии, ai — модель по тексту вакансии, hr — правлен HR (тогда не пересоставляется сам).</summary>
    public string? ProfileOrigin { get; set; }

    /// <summary>Хеш описания вакансии и профиля компании, по которым составлен профиль: изменились — составить заново (если не правил HR).</summary>
    public string? ProfileSourceHash { get; set; }

    public DateTimeOffset? ProfileBuiltAt { get; set; }

    /// <summary>Пороги групп A/B/C и достоверности для допуска к платным контактам (JSON MatchThresholds); null — 80/65/50, достоверность 50.</summary>
    public string? ThresholdsJson { get; set; }

    public HhVacancySearchStatus Status { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public DateTimeOffset? SearchedUntil { get; set; }
    public int LastFound { get; set; }
    public int LastNew { get; set; }
    public int LastUpdated { get; set; }
    public int LastAnalyzed { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedById { get; set; }
}

public enum HhSearchRunStatus
{
    Running,
    Done,
    Failed,
    Stopped,
    Skipped,
}

/// <summary>
/// Запуск поиска (по расписанию или кнопкой HR; по всем вакансиям или по одной): прогресс сохраняется по ходу — после перезапуска сервера
/// видно, где остановились; одновременно идёт не больше одного (уникальный индекс по статусу Running); StopRequested — кнопка «Остановить».
/// </summary>
public class HhSearchRun : Entity
{
    public string Trigger { get; set; } = "auto";
    public Guid? ActorId { get; set; }
    public Guid? VacancyId { get; set; }
    public HhSearchRunStatus Status { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset? HeartbeatAt { get; set; }
    public bool StopRequested { get; set; }
    public int Vacancies { get; set; }
    public int VacanciesDone { get; set; }
    public int Requests { get; set; }
    public int Found { get; set; }
    public int New { get; set; }
    public int Updated { get; set; }
    public int Analyzed { get; set; }
    public int FullResumes { get; set; }
    public int Errors { get; set; }
    public string? Message { get; set; }

    /// <summary>По вакансиям: код, найдено, новых, обновлено, ошибка (JSON).</summary>
    public string? DetailsJson { get; set; }
}

/// <summary>Найденный человек для HR: новый, просмотрен, добавлен в базу OneBase, скрыт HR.</summary>
public enum HhProspectStatus
{
    New,
    Viewed,
    InBase,
    Dismissed,
}

/// <summary>
/// Человек, найденный в базе резюме HH, — одна запись на человека (PersonKey: «o:» + owner.id соискателя HH или «r:» + ID резюме, если HH
/// владельца не отдал), сколько бы его резюме ни нашлось под разные вакансии. Сводка для списка — из последнего резюме. ФИО и контакты —
/// только после платного открытия, зашифрованы (Data Protection). CandidateId — он же в общей базе OneBase (добавлен HR или уже был там по
/// тому же резюме HH). DoNotContact — по его резюме действует запрет связи OneBase.
/// </summary>
public class HhProspect : Entity
{
    public required string PersonKey { get; set; }
    public string? OwnerId { get; set; }
    public Guid? CandidateId { get; set; }
    public HhProspectStatus Status { get; set; }
    public bool DoNotContact { get; set; }
    public string? Title { get; set; }
    public string? Area { get; set; }
    public int? SalaryAmount { get; set; }
    public string? SalaryCurrency { get; set; }
    public int? ExperienceMonths { get; set; }
    public string? EducationLevel { get; set; }
    public DateTimeOffset? HhUpdatedAt { get; set; }

    /// <summary>Статус поиска работы на HH из последнего полученного резюме (null — HH не сообщил).</summary>
    public string? JobSearchStatus { get; set; }

    public DateTimeOffset FirstFoundAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>Лучшее соответствие среди вакансий — для сортировки списка.</summary>
    public int? BestScore { get; set; }

    public bool ContactsHidden { get; set; }
    public string? ProtectedContacts { get; set; }
    public DateTimeOffset? ContactsOpenedAt { get; set; }
    public Guid? ContactsOpenedById { get; set; }
    public DateTimeOffset? FirstViewedAt { get; set; }
    public Guid? FirstViewedById { get; set; }
    public List<HhProspectResume> Resumes { get; set; } = [];
    public List<HhMatch> Matches { get; set; } = [];
}

/// <summary>
/// Резюме HH найденного человека (ResumeId — уникально): из выдачи поиска (Full = false) или полное (Full = true). DataJson — разобранное
/// резюме без ФИО и контактов; RawJson — ответ HH без защищённых признаков (раздел «Ответ API HH» в карточке); DataHash — изменилось ли резюме
/// (пересчитать соответствие). ContactUrl — ссылка HH со списанием контакта (используется только при подтверждённом открытии).
/// </summary>
public class HhProspectResume : Entity
{
    public Guid ProspectId { get; set; }
    public required string ResumeId { get; set; }
    public string? Title { get; set; }
    public string? Area { get; set; }
    public int? SalaryAmount { get; set; }
    public string? SalaryCurrency { get; set; }
    public int? ExperienceMonths { get; set; }
    public string? EducationLevel { get; set; }
    public DateTimeOffset? HhCreatedAt { get; set; }
    public DateTimeOffset? HhUpdatedAt { get; set; }

    /// <summary>Статус поиска работы на HH (job_search_status) — последний полученный с этим резюме; null — HH не сообщил.</summary>
    public string? JobSearchStatus { get; set; }

    public string? SiteUrl { get; set; }
    public string? ApiUrl { get; set; }
    public string? PdfUrl { get; set; }
    public string? ContactUrl { get; set; }
    public required string DataJson { get; set; }
    public required string RawJson { get; set; }
    public required string DataHash { get; set; }
    public bool Full { get; set; }
    public DateTimeOffset? FullFetchedAt { get; set; }
    public Guid? FullFetchedById { get; set; }
    public DateTimeOffset FirstFoundAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
}

/// <summary>AI-анализ соответствия: ждёт, готов, ошибка, пропущен (AI выключен, нет разрешения на данные HH, исчерпан лимит анализов).</summary>
public enum HhAnalysisStatus
{
    Pending,
    Done,
    Failed,
    Skipped,
}

/// <summary>Решение HR по соответствию: новое, отобрано для проверки, не подходит, передан в воронку подбора.</summary>
public enum HhMatchReview
{
    New,
    Shortlisted,
    Rejected,
    Added,
}

/// <summary>
/// Соответствие найденного человека вакансии (один человек — одна строка на вакансию; резюме — то, которое HH вернул по этой вакансии
/// последним). Текущая оценка — здесь (сортировка и фильтры), история — HhMatchScores. Score — 0–100 по весам вакансии; Completeness — доля
/// веса критериев, подтверждённых фактами из резюме; Unconfirmed — сколько критериев без подтверждения; Basis — по чему оценено: short (выдача
/// поиска, предварительно) или full (полное резюме). ApplicationId — HR передал в воронку подбора по этой вакансии.
/// </summary>
public class HhMatch : Entity
{
    public Guid ProspectId { get; set; }
    public Guid ResumeRowId { get; set; }
    public Guid VacancyId { get; set; }
    public Guid? FoundInRunId { get; set; }
    public int? SearchRank { get; set; }
    public DateTimeOffset FirstFoundAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public HhAnalysisStatus AnalysisStatus { get; set; }
    public string? AnalysisNote { get; set; }
    public int? Score { get; set; }
    public int? Completeness { get; set; }
    public int? Unconfirmed { get; set; }
    public string? Basis { get; set; }
    public string? Category { get; set; }
    public string? Summary { get; set; }
    public string? Recommendation { get; set; }
    public string? DetailsJson { get; set; }
    public int AnalysisVersion { get; set; }
    public DateTimeOffset? AnalyzedAt { get; set; }
    public string? Model { get; set; }

    /// <summary>Хеш резюме и весов, по которым посчитана оценка: изменились — нужен пересчёт.</summary>
    public string? AnalyzedHash { get; set; }

    public HhMatchReview Review { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public Guid? ReviewedById { get; set; }
    public string? ReviewNote { get; set; }

    /// <summary>Причина отказа HR (код: industry, skills, experience, management, salary, location, other) — для обратной связи по правилам оценки.</summary>
    public string? ReviewReason { get; set; }

    public Guid? ApplicationId { get; set; }

    // ---------- Отраслевой анализ (AdvancedCandidateMatchingService) ----------

    /// <summary>Группа: A — Highly Recommended, B — Recommended, C — Needs Review, D — Low Match (пороги вакансии).</summary>
    public string? MatchGroup { get; set; }

    /// <summary>Допуск к платному открытию контактов: eligible, needs_review, not_eligible, insufficient_data, already_unlocked.</summary>
    public string? Eligibility { get; set; }

    public string? EligibilityReason { get; set; }

    /// <summary>Отраслевая совместимость 0–100 (null — оценить нельзя).</summary>
    public int? IndustryScore { get; set; }

    /// <summary>Достоверность выводов 0–100: насколько оценка подтверждена сведениями резюме.</summary>
    public int? Confidence { get; set; }

    /// <summary>Разбор (JSON MatchScoreBreakdown): критерии с доказательствами, профиль кандидата, совместимость, «почему», пробелы, допуск.</summary>
    public string? BreakdownJson { get; set; }

    /// <summary>Отпечаток входных данных оценки (резюме, AI-разбор, профиль и пороги вакансии, контакты, решение HR, версия правил): изменился — пересчитать.</summary>
    public string? EvaluatedHash { get; set; }

    public int EngineVersion { get; set; }
    public DateTimeOffset? EvaluatedAt { get; set; }

    /// <summary>Ручная проверка HR кандидата из «нужна проверка»: approve — допустить к открытию контакта, reject — не подходит.</summary>
    public string? EligibilityDecision { get; set; }

    public Guid? EligibilityDecisionById { get; set; }
    public DateTimeOffset? EligibilityDecisionAt { get; set; }
    public string? EligibilityDecisionNote { get; set; }
}

/// <summary>Версия оценки соответствия (история: «предыдущие оценки»).</summary>
public class HhMatchScore : Entity
{
    public Guid MatchId { get; set; }
    public int Version { get; set; }
    public int Score { get; set; }
    public int Completeness { get; set; }
    public int Unconfirmed { get; set; }
    public required string Basis { get; set; }
    public string? Category { get; set; }
    public string? Summary { get; set; }
    public string? DetailsJson { get; set; }
    public string? WeightsJson { get; set; }
    public string? Model { get; set; }
    public string? ResumeHash { get; set; }

    /// <summary>Итог оценки этой версии: группа, допуск и причина, отраслевая совместимость, достоверность, разбор — история «почему допущен или нет».</summary>
    public string? MatchGroup { get; set; }

    public string? Eligibility { get; set; }
    public string? EligibilityReason { get; set; }
    public int? IndustryScore { get; set; }
    public int? Confidence { get; set; }
    public string? BreakdownJson { get; set; }
}

/// <summary>
/// Платное открытие контактов: Confirmed — HR подтвердил (запрос ещё не ушёл); Sending — запрос в HH отправлен; Opened — контакты получены;
/// Failed — HH отказал (ничего не списано, можно снова); Uncertain — ответа нет (обрыв, 5xx): списание возможно — вслепую не повторяем, HR
/// проверяет; Hidden — соискатель скрыл контакты, не открываем.
/// </summary>
public enum HhContactOpeningStatus
{
    Confirmed,
    Sending,
    Opened,
    Failed,
    Uncertain,
    Hidden,
}

/// <summary>
/// Журнал платных открытий контактов HH (кто, когда, по какой вакансии, итог). Защита от повторного списания — уникальный индекс: по одному
/// резюме HH не может быть второй записи Confirmed / Sending / Opened / Uncertain. С найденным человеком связан без каскада: журнал расходов
/// переживает удаление его данных (ProspectId обнуляется).
/// </summary>
public class HhContactOpening : Entity
{
    public Guid? ProspectId { get; set; }
    public required string ResumeId { get; set; }
    public Guid? VacancyId { get; set; }
    public Guid UserId { get; set; }
    public HhContactOpeningStatus Status { get; set; }
    public string? Reason { get; set; }
    public string? CostNote { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int? HttpStatus { get; set; }
    public string? Error { get; set; }
    public string? ExternalRef { get; set; }
}

/// <summary>
/// История найденного человека: found, seen, resume_added, resume_updated, analyzed, analysis_failed, viewed, full_loaded, contacts_opened,
/// contacts_failed, review, comment, added_to_base, dismissed.
/// </summary>
public class HhProspectEvent
{
    public long Id { get; set; }
    public Guid ProspectId { get; set; }
    public Guid? VacancyId { get; set; }
    public Guid? MatchId { get; set; }
    public required string Kind { get; set; }
    public Guid? ActorId { get; set; }
    public DateTimeOffset At { get; set; }
    public string? Text { get; set; }
    public string? DataJson { get; set; }
}
