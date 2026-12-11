namespace OneBase.Application.Recruitment.Kanban;

/// <summary>
/// Фильтры доски (работают вместе): поиск (ФИО, телефон, email, вакансия, ID HeadHunter), вакансия, источник, ответственный, даты поступления,
/// оценка AI от, только с непрочитанными, причина отказа, отдел вакансии, быстрое представление.
/// </summary>
public sealed record KanbanQuery(
    string? Search = null,
    Guid? VacancyId = null,
    string? Source = null,
    Guid? AssignedTo = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? MinScore = null,
    bool Unread = false,
    string? Reason = null,
    Guid? DepartmentId = null,
    string? View = null);

public sealed record KanbanInterviewBadge(DateTimeOffset? StartsAt, string Status, string Confirmation, string? Format);

/// <summary>Ждём ответа кандидата: с какого момента, кто написал последним (ai, user — HR из OneBase, phone — HR с телефона), когда напомнить.</summary>
public sealed record KanbanWaitingBadge(DateTimeOffset Since, string Author, DateTimeOffset FollowUpAt);

public sealed record KanbanCard(
    Guid ApplicationId,
    Guid CandidateId,
    string Name,
    Guid VacancyId,
    string Vacancy,
    string Source,
    string Stage,
    string Column,
    int? Score,
    DateTimeOffset AppliedAt,
    DateTimeOffset StageChangedAt,
    DateTimeOffset LastActivityAt,
    Guid? AssignedToId,
    string? AssignedTo,
    int Unread,
    int Messages,
    bool AiActive,
    bool AutoMovesOff,
    KanbanInterviewBadge? Interview,
    KanbanWaitingBadge? Waiting,
    string? OfferStatus,
    DateOnly? InternshipEnd,
    string? Reason,
    string? ReasonSource,
    bool NeedsHr,
    IReadOnlyList<string> Moves);

public sealed record KanbanColumnView(string Key, string Title, int Total, IReadOnlyList<KanbanCard> Cards);

public sealed record KanbanOption(string Key, string Label);

public sealed record KanbanBoardView(
    IReadOnlyList<KanbanColumnView> Columns,
    int Unsorted,
    bool CanManage,
    bool CanOffer,
    bool Automation,
    bool InternshipAfterOffer,
    IReadOnlyList<RecruitmentOption> Vacancies,
    IReadOnlyList<RecruitmentOption> Recruiters,
    IReadOnlyList<RecruitmentOption> Departments,
    IReadOnlyList<KanbanOption> Sources,
    IReadOnlyList<RejectReasonOption> Reasons);

/// <summary>Перенос карточки: колонка, этап, который видел сотрудник (другой — кто-то успел раньше: 409), причина отказа и комментарий.</summary>
public sealed record KanbanMoveInput(string Column, string? ExpectedStage, string? Reason, string? Comment);

public sealed record KanbanAssignInput(Guid? UserId);

public sealed record KanbanVacancyInput(Guid VacancyId);

public sealed record KanbanToggleInput(bool Off);

/// <summary>Управление диалогом с доски: manual — сотрудник берёт диалог (AI молчит, сам к AI не вернётся), ai — вернуть AI-рекрутеру.</summary>
public sealed record KanbanAiInput(string Mode);

public sealed record KanbanReopenInput(string Column, string? Comment);

public sealed record KanbanCommentInput(string Text);

public sealed record KanbanOfferInput(string Position, decimal? Salary, string? Currency, string? Conditions, DateOnly? ExpiresOn, bool SendMessage, string? Message);

/// <summary>Ответ на оффер: Accepted, Declined, Negotiation. Принят — стажировка (даты, руководитель) или сразу «Закрыто» по настройке.</summary>
public sealed record KanbanOfferResponseInput(string Status, string? Note, DateOnly? StartOn, DateOnly? EndOn, Guid? SupervisorId);

public sealed record KanbanInternshipInput(DateOnly StartOn, DateOnly? EndOn, Guid? SupervisorId, string? Comment);

public sealed record KanbanInternshipResultInput(bool Passed, int? Score, string? Result, string? SupervisorComment);

public sealed record KanbanSettingsInput(bool Automation, bool InternshipAfterOffer);

public sealed record KanbanContact(string Kind, string Value, bool Verified);

public sealed record KanbanOtherApplication(Guid ApplicationId, string Vacancy, string Stage, string Column);

public sealed record KanbanScoreView(int Overall, decimal? Confidence, string? Summary, DateTimeOffset At);

public sealed record KanbanInterviewView(Guid Id, DateTimeOffset? StartsAt, string Status, string Confirmation, string? Format, string? Location, string? Interviewer,
    IReadOnlyList<KanbanFeedbackView> Feedback);

public sealed record KanbanFeedbackView(string Author, string Result, int? Technical, int? Communication, int? Professional, string? Comments, string? Recommendation);

public sealed record KanbanOfferView(Guid Id, string Position, decimal? Salary, string Currency, string? Conditions, DateTimeOffset SentAt, DateOnly? ExpiresOn, string Status,
    string ApprovedBy, bool MessageSent, DateTimeOffset? RespondedAt, string? ResponseNote);

public sealed record KanbanInternshipView(Guid Id, DateOnly StartOn, DateOnly? EndOn, string? Supervisor, Guid? SupervisorId, string? Department, string Status, int? Score,
    string? Result, string? SupervisorComment, DateTimeOffset? CompletedAt);

/// <summary>Диалог кандидата для вкладки «Переписка»: id (переписка — через API диалогов HR), режим, кто держит.</summary>
public sealed record KanbanDialogView(Guid Id, string Mode, bool Held, string? HeldBy, DateTimeOffset? LastAt, int Unread);

public sealed record KanbanCardDetail(
    KanbanCard Card,
    string? City,
    IReadOnlyList<KanbanContact> Contacts,
    string? HhUrl,
    string? DesiredPosition,
    int? ExperienceMonths,
    string? LastJob,
    string? Education,
    string? SalaryExpectation,
    IReadOnlyList<string> Skills,
    string? ResumeSummary,
    Guid? ResumeId,
    string? Notes,
    KanbanScoreView? Score,
    string? RejectReasonText,
    IReadOnlyList<KanbanOtherApplication> Others,
    IReadOnlyList<KanbanDialogView> Dialogs,
    IReadOnlyList<KanbanInterviewView> Interviews,
    IReadOnlyList<KanbanOfferView> Offers,
    IReadOnlyList<KanbanInternshipView> Internships,
    bool CanManage,
    bool CanOffer,
    bool Consent);

public sealed record KanbanCommentView(Guid Id, Guid AuthorId, string Author, string Text, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, int Edits, bool Deleted,
    bool CanEdit);

/// <summary>Событие истории: когда, что (тип), текст, кто (имя или AI/система/кандидат), источник.</summary>
public sealed record KanbanHistoryItem(DateTimeOffset At, string Kind, string Text, string? Actor, string Source);

/// <summary>Неразобранное обращение: диалог HR без заявки на вакансию. Intent — подсказка по словам: job, vacancy, question, unknown.</summary>
public sealed record KanbanUnsortedItem(Guid ConversationId, Guid CandidateId, string Name, string? Username, string? LastText, DateTimeOffset? LastAt, int Messages,
    string Intent, Guid? SuggestedVacancyId, string? SuggestedVacancy, string Mode);

public sealed record KanbanUnsortedVacancyInput(Guid VacancyId);

public sealed record KanbanUnsortedLinkInput(Guid CandidateId);

/// <summary>Показатели: счётчики колонок, конверсии и сроки за период, источники, HR, AI.</summary>
public sealed record KanbanKpiView(
    IReadOnlyDictionary<string, int> Columns,
    int Total,
    int Received,
    int ReachedInterview,
    int ReachedOffer,
    int Hired,
    int Rejected,
    decimal? ToInterview,
    decimal? InterviewToOffer,
    decimal? OfferToHire,
    decimal? RejectShare,
    decimal? DaysToHire,
    decimal? DaysToCloseVacancy,
    IReadOnlyList<KanbanSourceKpi> Sources,
    IReadOnlyList<KanbanRecruiterKpi> Recruiters,
    KanbanAiKpi Ai);

public sealed record KanbanSourceKpi(string Source, int Received, int Interviews, int Hired);

public sealed record KanbanRecruiterKpi(Guid? UserId, string Name, int Applications, int Interviews, int Offers, int Hired);

/// <summary>AI-рекрутер за период: оценено заявок, подходящих (от порога), переведено AI по доске, приглашено AI, из них нанято.</summary>
public sealed record KanbanAiKpi(int Scored, int Suitable, int MovedByAi, int InvitedByAi, int HiredAfterAi);
