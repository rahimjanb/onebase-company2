namespace OneBase.Application.Crm;

// «Финансы: план» — ответы и формы api/finance/plan/*. Суммы 1С — в сумах (валюта учёта); плановые суммы — в своей валюте, в календаре
// пересчитываются в сумы по курсам плана.

/// <summary>Кто работает с планом: CanEdit — finance.plan (бюджет, календарь, кредиты, наличные, направления групп, курсы).</summary>
public sealed record PlanContext(Guid UserId, bool CanEdit);

/// <summary>Данные форм плана: направления (справочник CRM), валюты, курсы, статьи наличных расходов, можно ли менять.</summary>
public sealed record PlanOptions(IReadOnlyList<CrmRef> Directions, IReadOnlyList<string> Currencies, IReadOnlyList<PlanRateRow> Rates,
    IReadOnlyList<string> CashCategories, bool CanEdit);

// ---------- P&L по направлениям ----------

/// <summary>
/// Направление за период: выручка (реализации 1С минус возвраты, в сумах учёта), себестоимость (списание товаров и материалов в 91xx по
/// номенклатуре), валовая прибыль и маржа, доля выручки, наличные расходы направления; по месяцам — выручка и валовая прибыль.
/// </summary>
public sealed record DirectionPnlRow(CrmRef? Direction, decimal Revenue, decimal Cost, decimal Gross, decimal? MarginPercent, decimal? Share, decimal CashExpenses,
    IReadOnlyList<decimal> MonthRevenue, IReadOnlyList<decimal> MonthGross);

/// <summary>
/// P&L по направлениям: строки (последняя — «без направления»), итог, для сверки — чистая выручка и себестоимость по 1С целиком (разница —
/// то, что без номенклатуры: услуги, ручные проводки), расходы периода (94xx), чистая прибыль 1С, наличные расходы, групп 1С без направления.
/// </summary>
public sealed record DirectionPnl(DateOnly From, DateOnly To, IReadOnlyList<DateOnly> Months, IReadOnlyList<DirectionPnlRow> Rows, DirectionPnlRow Total,
    decimal BookRevenue, decimal BookCost, decimal PeriodExpenses, decimal NetProfit, decimal CashExpenses, int UnmappedGroups);

/// <summary>Группа номенклатуры 1С: товаров в ней (с подгруппами), направление (своё) и направление от родительской группы.</summary>
public sealed record PlanGroupRow(string GroupId, string Name, string? Path, int Items, CrmRef? Direction, CrmRef? Inherited);

public sealed record PlanGroupInput(string? GroupId, Guid? DirectionId);

// ---------- Курсы ----------

public sealed record PlanRateRow(string Currency, decimal? Rate, DateTimeOffset? UpdatedAt);

public sealed record PlanRateInput(string? Currency, decimal? Rate);

// ---------- Платёжный календарь ----------

/// <summary>
/// Строка календаря: источник (deal — график сделки, sale — долг по журналу продаж, planned — плановый платёж, loan — кредит), ссылка (сделка,
/// клиент, кредит), дата (просроченное — в первой неделе, Overdue), поступление или выплата, статья, что и с кем, сумма в своей валюте и в сумах
/// (нет курса — null).
/// </summary>
public sealed record CalendarItem(string Source, Guid? Id, Guid? RefId, DateOnly Date, bool Overdue, string Flow, string Category, string Title, string? Counterparty,
    decimal Amount, string Currency, decimal? AmountUzs);

/// <summary>Статья календаря по неделям, сум.</summary>
public sealed record CalendarRow(string Flow, string Category, IReadOnlyList<decimal> Weeks, decimal Total);

/// <summary>
/// Платёжный календарь на Weeks недель с понедельника недели From: остаток денег по 1С на сегодня (счета 50–57), статьи поступлений и выплат
/// по неделям, итоги и остаток на конец недели, строки; валюты без курса плана — MissingRates (их суммы не в итогах).
/// </summary>
public sealed record PaymentCalendar(DateOnly From, int Weeks, decimal Opening, DateOnly? OpeningAsOf, IReadOnlyList<DateOnly> WeekStarts,
    IReadOnlyList<CalendarRow> Rows, IReadOnlyList<decimal> In, IReadOnlyList<decimal> Out, IReadOnlyList<decimal> Closing, IReadOnlyList<CalendarItem> Items,
    IReadOnlyList<string> MissingRates, decimal OverdueIn, decimal OverdueOut);

// ---------- Плановые платежи ----------

/// <summary>
/// Плановый платёж; MatchedAmount — сколько закрыто оплатами ДДС (сверка в «AI-финансисте»), остаток — Amount − MatchedAmount; Shipment —
/// поставка ВЭД, к оплатам поставщику которой привязан платёж.
/// </summary>
public sealed record PlannedRow(Guid Id, DateOnly Date, string Flow, string Category, decimal Amount, string Currency, string? Counterparty, string? DocumentNumber,
    string? Note, DateOnly? PaidOn, bool Overdue, Guid? SeriesId, Guid? PurchaseOrderId = null, string? CostKind = null, bool InCost = false, decimal MatchedAmount = 0,
    CrmRef? Shipment = null);

/// <summary>Плановый платёж; RepeatUntil — повторять ежемесячно до этой даты (только при создании, до 36 платежей).</summary>
public sealed record PlannedInput(DateOnly? Date, string? Flow, string? Category, decimal? Amount, string? Currency, string? Counterparty, string? DocumentNumber,
    string? Note, DateOnly? PaidOn, DateOnly? RepeatUntil);

/// <summary>Отбор плановых платежей: период, поступления или выплаты, open — не оплаченные, paid — оплаченные.</summary>
public sealed record PlannedSearch(DateOnly? From = null, DateOnly? To = null, string? Flow = null, string? Status = null, int Page = 1, int PageSize = 50);

/// <summary>Страница плановых платежей с итогами (не оплачено) по валютам.</summary>
public sealed record PlannedPage(IReadOnlyList<PlannedRow> Items, int Total, int Page, int PageSize, IReadOnlyList<CrmMoney> OpenIn, IReadOnlyList<CrmMoney> OpenOut);

// ---------- Кредиты и займы ----------

/// <summary>
/// Кредит: вид, кредитор, договор, валюта, сумма, ставка, срок; погашено основного долга, остаток, проценты уплачено и осталось по графику,
/// ближайший платёж, просрочено платежей.
/// </summary>
public sealed record LoanRow(Guid Id, string Kind, string Lender, string? ContractNumber, string Currency, decimal Principal, decimal RatePercent, DateOnly StartDate,
    DateOnly EndDate, decimal PaidPrincipal, decimal Remaining, decimal InterestPaid, decimal InterestLeft, DateOnly? NextDate, decimal? NextAmount, int Overdue,
    string? Notes);

public sealed record LoanPaymentRow(Guid Id, DateOnly DueDate, decimal Principal, decimal Interest, decimal Total, DateOnly? PaidOn, bool Overdue);

public sealed record LoanCard(LoanRow Loan, IReadOnlyList<LoanPaymentRow> Payments, bool CanEdit);

/// <summary>Кредиты: строки, остаток долга по валютам (кроме выданных займов), платежи в ближайшие 30 дней по валютам.</summary>
public sealed record LoanList(IReadOnlyList<LoanRow> Items, IReadOnlyList<CrmMoney> Remaining, IReadOnlyList<CrmMoney> Next30Days);

/// <summary>
/// Кредит: вид, кредитор, договор, валюта, сумма, годовая ставка, даты выдачи и погашения, примечание; Schedule — построить график:
/// annuity (равные платежи), equal (равный основной долг), bullet (долг в конце, проценты ежемесячно), none (график вручную). При изменении
/// график строится заново, только если по нему ещё нет оплат.
/// </summary>
public sealed record LoanInput(string? Kind, string? Lender, string? ContractNumber, string? Currency, decimal? Principal, decimal? RatePercent, DateOnly? StartDate,
    DateOnly? EndDate, string? Notes, string? Schedule);

public sealed record LoanPaymentInput(DateOnly? DueDate, decimal? Principal, decimal? Interest, DateOnly? PaidOn);

// ---------- Бюджет ----------

/// <summary>
/// Статья бюджета: код и название (строки отчёта о финансовых результатах и наличные расходы), вид, вводится ли план (итоги считаются), план
/// и факт по месяцам (факт — 1С и журнал наличных; будущие месяцы — null), итоги за год и с начала года по последний месяц с фактом.
/// </summary>
public sealed record BudgetLineView(string Code, string Title, string Kind, bool Editable, IReadOnlyList<decimal?> Plan, IReadOnlyList<decimal?> Fact, decimal PlanTotal,
    decimal FactTotal, decimal PlanToDate, decimal FactToDate);

public sealed record BudgetView(int Year, int MonthsWithFact, IReadOnlyList<BudgetLineView> Lines, bool HasPlan, bool CanEdit);

/// <summary>План статьи на 12 месяцев года (null — не задан).</summary>
public sealed record BudgetInput(int Year, string? Article, IReadOnlyList<decimal?>? Months);

// ---------- Наличные расходы ----------

public sealed record CashExpenseRow(Guid Id, DateOnly Date, decimal Amount, string Category, CrmRef? Direction, string? PaidBy, string? Note, CrmRef? CreatedBy);

public sealed record CashCategoryTotal(string Category, decimal Amount, int Count);

/// <summary>Страница наличных расходов: строки, сумма по отбору, по статьям.</summary>
public sealed record CashExpensePage(IReadOnlyList<CashExpenseRow> Items, int Total, int Page, int PageSize, decimal Amount, IReadOnlyList<CashCategoryTotal> ByCategory);

public sealed record CashExpenseInput(DateOnly? Date, decimal? Amount, string? Category, Guid? DirectionId, string? PaidBy, string? Note);
