namespace OneBase.Application.Crm;

// Главная «Обзор» (api/home/*): каждый блок страницы — свой запрос, считается теми же методами, что страницы разделов. Суммы — в сумах, если не
// сказано иначе; суммы сделок — по валютам (не смешиваются).

// ---------- «Требует внимания» ----------

/// <summary>
/// Пункт «Требует внимания»: Key — что случилось (finance.gap, finance.loans, crm.debts, crm.steps, crm.close, trade.late, service.overdue,
/// service.unassigned, service.plan, goods.belowMin, goods.toOrder, issues.overdue); Level — critical (просрочка, разрыв, ниже минимума, без
/// инженера) или warning («скоро»: пора заказать, прошла дата закрытия); сколько (Count) и на какую сумму в сумах (Amount, если есть); ссылка в
/// раздел с уже применённым отбором. Подробности для подписи: People — клиентов или менеджеров, Name — кредитор, Days — дней просрочки,
/// From–To — неделя разрыва.
/// </summary>
public sealed record HomeAlert(
    string Key,
    string Level,
    int Count,
    decimal? Amount,
    string Href,
    int? People = null,
    string? Name = null,
    int? Days = null,
    DateOnly? From = null,
    DateOnly? To = null);

/// <summary>Пункты «Требует внимания» по разделам, открытым пользователю: сначала критичные, затем «скоро»; Sources — сколько разделов проверено.</summary>
public sealed record HomeAttention(DateTimeOffset CheckedAt, int Sources, IReadOnlyList<HomeAlert> Items, IReadOnlyList<string> Failed);

// ---------- Показатели CRM ----------

/// <summary>Долг клиентов (журнал продаж): всего, просрочено, клиентов с долгом и с просрочкой; долг на конец прошлого месяца и изменение, %.</summary>
public sealed record HomeDebt(decimal Total, decimal Overdue, int Clients, int OverdueClients, decimal Previous, decimal? Change);

/// <summary>Воронка: открытые сделки, сумма и сумма с учётом вероятности — по валютам.</summary>
public sealed record HomeFunnel(int Deals, IReadOnlyList<CrmMoney> Amount, IReadOnlyList<CrmMoney> Weighted);

/// <summary>
/// Закрытие в месяце: открытые сделки, которые ожидаем закрыть в этом месяце, и их сумма; выиграно в месяце (месяц выручки, иначе месяц договора —
/// как в обзоре CRM) — число и сумма; выиграно в прошлом месяце (для сравнения).
/// </summary>
public sealed record HomeClosing(DateOnly Month, int Expected, IReadOnlyList<CrmMoney> ExpectedAmount, int Won, IReadOnlyList<CrmMoney> WonAmount, int PreviousWon);

/// <summary>Продажи расходников за месяц (журнал продаж без партий сырья): сумма, заказов (документов продаж), средний чек; прошлый месяц и изменение, %.</summary>
public sealed record HomeConsumables(DateOnly Month, decimal Amount, int Orders, decimal? Average, decimal Previous, decimal? Change);

public sealed record HomeCrm(HomeDebt Debt, HomeFunnel Funnel, HomeClosing Closing, HomeConsumables Consumables);

// ---------- Деньги ----------

/// <summary>Неделя платёжного календаря: поступления, выплаты и остаток на конец недели, сум.</summary>
public sealed record HomeWeek(DateOnly Start, DateOnly End, decimal In, decimal Out, decimal Closing);

/// <summary>
/// Платёж на 30 дней: дата (у просроченных — самый ранний срок), клиент или кредитор, сумма в валюте платежа и в сумах (нет курса — null),
/// просрочен ли и на сколько дней, сколько платежей в строке (просроченные одного плательщика — одной строкой).
/// </summary>
public sealed record HomeDue(DateOnly Date, string? Name, decimal Amount, string Currency, decimal? AmountUzs, bool Overdue, int Days, int Count);

/// <summary>
/// Деньги (Финансы · 1С): подключены ли (есть остаток денег из 1С), остаток сейчас и когда 1С обновлялась; четыре недели вперёд; минимум остатка
/// на горизонте и неделя минимума. Платежи клиентов на 30 дней (только с правом CRM, иначе null): ожидаем в срок, уже просрочено, строки.
/// Платежи по кредитам на 30 дней: к оплате, строки. Валюты без курса — MissingRates (их суммы в сумах не посчитаны).
/// </summary>
public sealed record HomeMoney(
    bool Connected,
    decimal Opening,
    DateTimeOffset? SyncedAt,
    IReadOnlyList<HomeWeek> Weeks,
    decimal Minimum,
    int MinimumWeek,
    decimal? ClientsExpected,
    decimal? ClientsOverdue,
    IReadOnlyList<HomeDue>? Clients,
    decimal LoansDue,
    IReadOnlyList<HomeDue> Loans,
    IReadOnlyList<string> MissingRates);

// ---------- Операции ----------

/// <summary>Опаздывающая поставка: что везём, клиент, на сколько дней опаздывает.</summary>
public sealed record HomeLate(Guid Id, string Title, string? Client, int Days);

/// <summary>ВЭД и партии сырья: поставки по шагам (доставлено — за этот месяц), до трёх опаздывающих, итоги партий.</summary>
public sealed record HomeTrade(ShipmentTotals Shipments, IReadOnlyList<HomeLate> Late, LotTotals Lots);

/// <summary>Склад (остатки 1С): есть ли данные, месяц остатков, итоги (пора заказать, скоро, ниже минимума, залежалось).</summary>
public sealed record HomeGoods(bool HasData, DateOnly? BalancesMonth, GoodsTotals Totals);

/// <summary>Сервис: итоги заявок и планового ТО (просрочено, в ближайшие 30 дней).</summary>
public sealed record HomeService(ServiceTotals Tickets, int PlanOverdue, int PlanSoon);
