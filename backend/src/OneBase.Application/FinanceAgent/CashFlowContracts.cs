namespace OneBase.Application.FinanceAgent;

// ДДС (/api/finance-agent/cash-flow): справочники, лента операций, загрузка выписок, правила, обязательства и сверка, отчёт.
// Перечисления — строками в нижнем регистре (operating, inflow, in, pending…).

// ---------- Справочники ----------

public sealed record CashFlowEntityOption(Guid Id, string Name, string Level);

public sealed record CashFlowItemOption(Guid Id, string Name, string Group, string? Sub, string Section, string Kind, Guid? LegalEntityId, bool Active);

public sealed record CashFlowAccountOption(Guid Id, Guid LegalEntityId, string Name, string Currency, string Kind, bool Active);

public sealed record CashFlowProjectOption(Guid Id, string Name);

public sealed record CashFlowSettingsView(int AutoThreshold, int ReviewThreshold);

/// <summary>Всё для форм раздела: доступные юрлица (с уровнем), статьи, счета, проекты, права и пороги.</summary>
public sealed record CashFlowOptions(
    IReadOnlyList<CashFlowEntityOption> LegalEntities,
    IReadOnlyList<CashFlowItemOption> Items,
    IReadOnlyList<CashFlowAccountOption> Accounts,
    IReadOnlyList<CashFlowProjectOption> Projects,
    bool CanPlan,
    bool CanApprove,
    bool CanManage,
    bool CanReadFinance,
    CashFlowSettingsView Settings);

public sealed record CashFlowItemView(
    Guid Id,
    string Name,
    string Group,
    string? Sub,
    string Section,
    string Kind,
    string? Hint,
    Guid? LegalEntityId,
    string? LegalEntityName,
    string? OneCItemId,
    bool Active,
    int SortOrder,
    int Operations,
    int Rules);

public sealed record CashFlowItemInput(
    string? Name,
    string? Section,
    string? Kind,
    string? Hint = null,
    Guid? LegalEntityId = null,
    string? OneCItemId = null,
    bool Active = true,
    int SortOrder = 0);

/// <summary>Загрузка справочника статей из файла: создано, уже были, расходятся с имеющимися (не изменены), сообщения по строкам.</summary>
public sealed record CashFlowItemsImportResult(int Created, int Existing, int Conflicts, IReadOnlyList<string> Messages);

public sealed record FinanceAccountView(
    Guid Id,
    Guid LegalEntityId,
    string LegalEntityName,
    string Name,
    string Kind,
    string Currency,
    string? Bank,
    string? Number,
    decimal? OpeningBalance,
    DateOnly? OpeningDate,
    bool Active,
    int SortOrder,
    decimal? Balance,
    int Operations);

public sealed record FinanceAccountInput(
    Guid LegalEntityId,
    string? Name,
    string? Kind,
    string? Currency,
    string? Bank = null,
    string? Number = null,
    decimal? OpeningBalance = null,
    DateOnly? OpeningDate = null,
    bool Active = true,
    int SortOrder = 0);

// ---------- Операции ----------

public sealed record CashFlowOperationView(
    Guid Id,
    Guid LegalEntityId,
    string LegalEntityName,
    Guid? AccountId,
    string? AccountName,
    DateOnly Date,
    string Direction,
    decimal Amount,
    string Currency,
    decimal? AmountUzs,
    string? RateSource,
    string? Counterparty,
    string? CounterpartyInn,
    Guid? ProjectId,
    string? ProjectName,
    string? Purpose,
    string? DocumentNumber,
    string? BankReference,
    Guid? ItemId,
    string? ItemName,
    string? ItemSection,
    string ClassifiedBy,
    Guid? SuggestedItemId,
    string? SuggestedItemName,
    int? Confidence,
    string? ClassificationNote,
    string Status,
    string Source,
    decimal MatchedAmount,
    string? CreatedByName,
    string? ConfirmedByName,
    DateTimeOffset? ConfirmedAt,
    DateTimeOffset CreatedAt,
    int Version,
    bool CanEdit,
    bool CanConfirm);

/// <summary>Итоги отбора (подтверждённые, в сумах), сколько без статьи, с предложением и ждут подтверждения.</summary>
public sealed record CashFlowOperationTotals(decimal InUzs, decimal OutUzs, int Unclassified, int Suggested, int Pending, int MissingRate);

public sealed record CashFlowOperationPage(IReadOnlyList<CashFlowOperationView> Items, int Total, CashFlowOperationTotals Totals);

public sealed record CashFlowOperationSearch(
    Guid? LegalEntityId = null,
    Guid? AccountId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Direction = null,
    Guid? ItemId = null,
    string? Status = null,
    string? Filter = null,
    string? Search = null,
    Guid? ImportId = null,
    int Skip = 0,
    int Take = 50);

public sealed record CashFlowOperationInput(
    Guid LegalEntityId,
    Guid? AccountId,
    DateOnly? Date,
    string? Direction,
    decimal? Amount,
    string? Currency = null,
    decimal? AmountUzs = null,
    string? Counterparty = null,
    string? CounterpartyInn = null,
    Guid? ProjectId = null,
    string? Purpose = null,
    string? DocumentNumber = null,
    string? BankReference = null,
    Guid? ItemId = null,
    bool Confirm = false,
    int? Version = null);

/// <summary>Разнести операцию: статья, проект; remember — запомнить правило (контрагент и, если заданы, слова назначения).</summary>
public sealed record CashFlowClassifyRequest(Guid ItemId, Guid? ProjectId, int Version, bool Remember = false, string? RememberWords = null);

public sealed record CashFlowVersionInput(int Version);

public sealed record CashFlowChangeView(DateTimeOffset At, string? UserName, string Action, string? Field, string? Before, string? After);

public sealed record CashFlowDuplicateView(Guid Id, DateOnly Date, string Direction, decimal Amount, string Currency, string? Counterparty, string? Purpose, string Status, string Source);

public sealed record CashFlowOperationCard(
    CashFlowOperationView Operation,
    IReadOnlyList<CashFlowChangeView> History,
    IReadOnlyList<PaymentMatchView> Matches,
    IReadOnlyList<CashFlowDuplicateView> PossibleDuplicates,
    IReadOnlyList<ObligationCandidateView> Obligations);

// ---------- Загрузка выписки ----------

/// <summary>Загрузка: юрлицо, лист (пусто — первый с шапкой операций), создать ненайденные счета, загрузить и похожие на имеющиеся,
/// confirm — сразу подтвердить (только с правом подтверждения; иначе строки ждут подтверждения).</summary>
public sealed record CashFlowImportOptions(Guid LegalEntityId, string? Sheet = null, bool CreateAccounts = false, bool IncludePossibleDuplicates = false, bool Confirm = false);

public sealed record CashFlowImportColumnView(int Index, string Header, string Column);

/// <summary>Строка предпросмотра: new — будет загружена; loaded — уже загружена; duplicate — похожа на имеющуюся (не загружается без
/// разрешения); error — не загружается (причина в Message); warning — загружается с замечанием.</summary>
public sealed record CashFlowImportRowView(
    int Row,
    DateOnly? Date,
    string? Direction,
    decimal? Amount,
    string? Currency,
    decimal? AmountUzs,
    string? Counterparty,
    string? Account,
    string? Item,
    string? Purpose,
    string Status,
    string? Message);

public sealed record CashFlowImportPreview(
    string FileName,
    string Sheet,
    IReadOnlyList<string> Sheets,
    int HeaderRow,
    IReadOnlyList<CashFlowImportColumnView> Columns,
    int Total,
    int New,
    int Loaded,
    int PossibleDuplicates,
    int Errors,
    int WithItem,
    int WithoutItem,
    decimal InUzs,
    decimal OutUzs,
    DateOnly? From,
    DateOnly? To,
    IReadOnlyList<string> NewAccounts,
    IReadOnlyList<string> UnknownProjects,
    int MissingRates,
    bool FileLoadedBefore,
    IReadOnlyList<CashFlowImportRowView> Rows);

public sealed record CashFlowImportResult(Guid ImportId, int Created, int Skipped, int Failed, int Classified, int Suggested, int Confirmed, int AccountsCreated);

public sealed record CashFlowImportView(
    Guid Id,
    Guid LegalEntityId,
    string LegalEntityName,
    string FileName,
    int RowsTotal,
    int RowsCreated,
    int RowsSkipped,
    int RowsFailed,
    int Pending,
    bool HasFile,
    string? CreatedByName,
    DateTimeOffset CreatedAt);

// ---------- Правила ----------

public sealed record ClassificationRuleView(
    Guid Id,
    Guid? LegalEntityId,
    string? LegalEntityName,
    string? Direction,
    Guid? AccountId,
    string? AccountName,
    string? CounterpartyInn,
    string? Counterparty,
    string? PurposeWords,
    Guid ItemId,
    string ItemName,
    Guid? ProjectId,
    string? ProjectName,
    int Priority,
    bool Enabled,
    string? Note,
    int Applied,
    string Description,
    int Version,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    DateTimeOffset? UpdatedAt);

public sealed record ClassificationRuleInput(
    Guid ItemId,
    Guid? LegalEntityId = null,
    string? Direction = null,
    Guid? AccountId = null,
    string? CounterpartyInn = null,
    string? Counterparty = null,
    string? PurposeWords = null,
    Guid? ProjectId = null,
    int Priority = 0,
    bool Enabled = true,
    string? Note = null,
    int? Version = null);

public sealed record ClassificationRuleChangeView(DateTimeOffset At, string? UserName, string Action, string Snapshot);

/// <summary>Кандидат в правило по истории (подтверждённые людьми операции): контрагент → статья; несколько статей — Ambiguous.</summary>
public sealed record ClassificationRuleCandidateView(
    Guid LegalEntityId,
    string LegalEntityName,
    string Counterparty,
    string? CounterpartyInn,
    string Direction,
    Guid? ItemId,
    string? ItemName,
    int Operations,
    IReadOnlyList<string> Items,
    bool Ambiguous,
    bool RuleExists);

public sealed record CashFlowApplyResult(int Checked, int Classified, int Suggested);

// ---------- Обязательства и сверка ----------

public sealed record ObligationView(
    Guid Id,
    DateOnly Date,
    string Flow,
    string Category,
    decimal Amount,
    string Currency,
    decimal MatchedAmount,
    decimal Remaining,
    string Status,
    DateOnly? PaidOn,
    bool Overdue,
    string? Counterparty,
    string? CounterpartyInn,
    string? DocumentNumber,
    string? Note,
    Guid? LegalEntityId,
    string? LegalEntityName,
    Guid? ItemId,
    string? ItemName,
    bool FromPurchaseOrder,
    int Matches);

public sealed record ObligationPage(IReadOnlyList<ObligationView> Items, int Total, decimal RemainingInUzs, decimal RemainingOutUzs, IReadOnlyList<string> MissingRates);

public sealed record ObligationSearch(
    Guid? LegalEntityId = null,
    string? Status = null,
    string? Flow = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Search = null,
    int Skip = 0,
    int Take = 50);

/// <summary>Новое обязательство — плановый платёж календаря со статьёй ДДС и юрлицом; Category — статья календаря (пусто: поступление —
/// customer, выплата — other).</summary>
public sealed record ObligationInput(
    Guid? LegalEntityId,
    DateOnly? Date,
    string? Flow,
    decimal? Amount,
    string? Currency,
    Guid? ItemId,
    string? Counterparty = null,
    string? CounterpartyInn = null,
    string? DocumentNumber = null,
    string? Note = null,
    string? Category = null);

public sealed record ObligationDetailsInput(Guid? LegalEntityId, Guid? ItemId, string? CounterpartyInn);

public sealed record PaymentMatchView(
    Guid Id,
    Guid PlannedPaymentId,
    Guid OperationId,
    decimal Amount,
    string Currency,
    decimal OperationAmount,
    string OperationCurrency,
    DateOnly OperationDate,
    DateOnly ObligationDate,
    string? Counterparty,
    string? Purpose,
    string? DocumentNumber,
    string? CreatedByName,
    DateTimeOffset CreatedAt);

/// <summary>Связать оплату с обязательством. Amount — в валюте обязательства (пусто — сколько можно закрыть), OperationAmount — в валюте
/// операции (при разных валютах обязательно).</summary>
public sealed record PaymentMatchInput(Guid PlannedPaymentId, Guid OperationId, decimal? Amount = null, decimal? OperationAmount = null);

public sealed record MatchCandidateView(
    Guid OperationId,
    DateOnly Date,
    decimal Amount,
    string Currency,
    decimal Unmatched,
    string? Counterparty,
    string? Purpose,
    string? DocumentNumber,
    string LegalEntityName,
    int Score,
    string Reason);

public sealed record ObligationCandidateView(
    Guid PlannedPaymentId,
    DateOnly Date,
    decimal Remaining,
    string Currency,
    string? Counterparty,
    string? DocumentNumber,
    string? Note,
    int Score,
    string Reason);

public sealed record ObligationCard(ObligationView Obligation, IReadOnlyList<PaymentMatchView> Matches, IReadOnlyList<MatchCandidateView> Candidates);

// ---------- Отчёт ----------

/// <summary>Строка отчёта: статья (или служебная строка) и суммы в сумах по месяцам — факт, обязательства, прогноз (знак: поступление +,
/// платёж −).</summary>
public sealed record CashFlowReportRow(
    string Key,
    Guid? ItemId,
    string Title,
    string? Group,
    string? Sub,
    IReadOnlyList<decimal> Actual,
    IReadOnlyList<decimal> Committed,
    IReadOnlyList<decimal> Forecast,
    decimal TotalActual,
    decimal TotalPlanned,
    int Operations);

public sealed record CashFlowReportBlock(
    string Key,
    string Title,
    IReadOnlyList<CashFlowReportRow> Rows,
    IReadOnlyList<decimal> Actual,
    IReadOnlyList<decimal> Committed,
    IReadOnlyList<decimal> Forecast);

/// <summary>Раздел: operating, investing, financing, technical (в чистый поток не входит), unclassified (без статьи), calendar (обязательства
/// и прогноз календаря без статей).</summary>
public sealed record CashFlowReportSection(
    string Code,
    string Title,
    bool InNet,
    IReadOnlyList<CashFlowReportBlock> Blocks,
    IReadOnlyList<decimal> Actual,
    IReadOnlyList<decimal> Committed,
    IReadOnlyList<decimal> Forecast);

public sealed record CashFlowAccountBalance(Guid Id, string Name, string LegalEntityName, string Currency, decimal? Balance, DateOnly AsOf, bool MissingOpening);

public sealed record CashFlowReport(
    IReadOnlyList<string> Months,
    int CurrentMonth,
    Guid? LegalEntityId,
    IReadOnlyList<CashFlowReportSection> Sections,
    IReadOnlyList<decimal> NetActual,
    IReadOnlyList<decimal> NetCommitted,
    IReadOnlyList<decimal> NetForecast,
    IReadOnlyList<CashFlowAccountBalance> Accounts,
    IReadOnlyList<string> Warnings,
    bool IncludesCalendar);

// ---------- Действия ----------

/// <summary>Статус операции: confirmed, rejected, pending; версия — из карточки.</summary>
public sealed record CashFlowStatusInput(string? Status, int Version);

public sealed record CashFlowRuleEnabledInput(bool Enabled, int Version);
