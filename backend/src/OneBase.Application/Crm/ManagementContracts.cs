namespace OneBase.Application.Crm;

// ---------- Вопросы руководства ----------

/// <summary>Кто работает с вопросами: пользователь и может ли вести любые вопросы (issues.manage).</summary>
public sealed record IssueContext(Guid UserId, bool Manages);

/// <summary>
/// Вопрос в списке: срочность (Urgent, Important, Later), состояние (Open, InProgress, Decided, Dropped), область, ответственный, срок и
/// просрочка, решение, автор, сколько заметок хода и последняя; CanEdit — автор, ответственный или руководитель (issues.manage).
/// </summary>
public sealed record IssueRow(
    Guid Id,
    int Number,
    string Title,
    string? Details,
    string Urgency,
    string Status,
    string? Area,
    CrmRef? Owner,
    DateOnly? DueDate,
    bool Overdue,
    int? OverdueDays,
    string? Decision,
    DateOnly? ClosedOn,
    CrmRef? Author,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    int Notes,
    string? LastNote,
    bool CanEdit);

/// <summary>Итоги по всем вопросам: открытых (не решённых и не снятых), срочных из них, просроченных, моих, решённых в этом месяце.</summary>
public sealed record IssueTotals(int Open, int Urgent, int Overdue, int Mine, int DecidedThisMonth);

public sealed record IssuePage(IReadOnlyList<IssueRow> Items, int Total, int Page, int PageSize, IssueTotals Totals);

/// <summary>
/// Отбор вопросов. Status: active (по умолчанию — открытые и в работе), open, inprogress, decided, dropped, closed (решённые и снятые), all.
/// Urgency: urgent, important, later. Mine — где я ответственный или автор.
/// </summary>
public sealed record IssueSearch(
    string? Search = null,
    string? Status = null,
    string? Urgency = null,
    string? Area = null,
    Guid? OwnerId = null,
    bool Mine = false,
    bool OverdueOnly = false,
    int Page = 1,
    int PageSize = 100);

public sealed record IssueNoteRow(Guid Id, string Text, CrmRef? Author, DateTimeOffset CreatedAt, bool CanDelete);

public sealed record IssueCard(IssueRow Issue, IReadOnlyList<IssueNoteRow> Notes);

/// <summary>Вопрос: что решить, подробности, срочность, область, ответственный, срок; при изменении — ещё состояние и решение.</summary>
public sealed record IssueInput(
    string? Title,
    string? Details,
    string? Urgency,
    string? Area,
    Guid? OwnerId,
    DateOnly? DueDate,
    string? Status = null,
    string? Decision = null);

public sealed record IssueNoteInput(string? Text);

/// <summary>Для форм: действующие пользователи (ответственные), области из уже введённых и стандартных, права, я.</summary>
public sealed record IssueOptions(IReadOnlyList<CrmRef> Users, IReadOnlyList<string> Areas, bool Manages, Guid UserId);

// ---------- KPI менеджеров продаж ----------

/// <summary>План менеджера на месяц (пусто — без плана).</summary>
public sealed record ManagerTargetRow(decimal? WonUzs, decimal? SalesUzs, decimal? ReceiptsUzs, int? Activities);

/// <summary>
/// KPI менеджера за месяц. Сделки: новые (заведены в месяце), выиграны (месяц выручки, иначе месяц договора — как в обзоре CRM) — число,
/// суммы по валютам и в сумах (курс сделки, иначе курс плана; нет курса — null), проиграны (закрыты в месяце), доля выигранных; открытые сейчас —
/// число и взвешенная по вероятности сумма в сумах. Журнал продаж: продажи месяца (кто продал, иначе менеджер клиента), поступления от его
/// клиентов, долг и просрочка сейчас. Контакты, записанные в месяце, и просроченные шаги сейчас. План и выполнение, %.
/// </summary>
public sealed record ManagerKpiRow(
    CrmRef? Manager,
    int NewDeals,
    int WonDeals,
    IReadOnlyList<CrmMoney> Won,
    decimal? WonUzs,
    int LostDeals,
    decimal? WinRate,
    int OpenDeals,
    decimal? PipelineUzs,
    decimal Sales,
    decimal Receipts,
    decimal Debt,
    decimal Overdue,
    int Activities,
    int OverdueSteps,
    ManagerTargetRow? Target,
    decimal? WonPercent,
    decimal? SalesPercent,
    decimal? ReceiptsPercent,
    decimal? ActivitiesPercent);

/// <summary>KPI за месяц: строки менеджеров (не руководителю — только своя), итог, валюты без курса, можно ли задавать план.</summary>
public sealed record ManagerKpi(DateOnly Month, IReadOnlyList<ManagerKpiRow> Rows, ManagerKpiRow Total, IReadOnlyList<string> MissingRates, bool CanEditTargets);

public sealed record ManagerTargetInput(Guid? UserId, DateOnly? Month, decimal? WonUzs, decimal? SalesUzs, decimal? ReceiptsUzs, int? Activities);

// ---------- Утренняя сводка ----------

/// <summary>Строка сводки: подпись (постоянная, переводится), значение (число или сумма), ссылка на страницу, плохо ли (красным).</summary>
public sealed record SummaryItem(string Label, string Value, string? Href, bool Bad);

/// <summary>Раздел сводки: ключ (crm, trade, service, goods, finance, issues), заголовок, страница, строки.</summary>
public sealed record SummarySection(string Key, string Title, string Href, IReadOnlyList<SummaryItem> Items);

/// <summary>
/// Подписка на сводку в Telegram: включена ли, привязан ли Telegram пользователя (личный чат аккаунта OneBase), когда ушла последняя и
/// почему не ушла.
/// </summary>
public sealed record DigestState(bool Enabled, bool TelegramLinked, DateOnly? LastSentOn, DateTimeOffset? LastSentAt, string? LastError);

/// <summary>Сводка на сегодня по разделам, которые доступны пользователю, и состояние подписки.</summary>
public sealed record ManagementSummary(DateOnly Date, IReadOnlyList<SummarySection> Sections, DigestState Digest);

public sealed record DigestInput(bool Enabled);

/// <summary>Итог прохода напоминаний: сводок поставлено в очередь Telegram, не ушло (с причиной), напоминаний о просроченных вопросах.</summary>
public sealed record ManagementReminderResult(int DigestsQueued, int DigestsFailed, int IssuesOverdue);
