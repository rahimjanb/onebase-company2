using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Reports;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Finance.Integration.Contracts;

namespace OneBase.Application.Crm;

/// <summary>Правила главной «Обзор», которые не зависят от базы: порядок пунктов «Требует внимания» и изменение к прошлому месяцу.</summary>
public static class HomeRules
{
    public const string Critical = "critical";
    public const string Warning = "warning";

    /// <summary>
    /// Порядок пунктов: сначала критичные, затем «скоро»; внутри — по денежному весу (сумма по модулю; разрыв — отрицательный остаток), пункты без
    /// суммы — после пунктов с суммой, по числу. Пункты с нулём не показываются.
    /// </summary>
    public static IReadOnlyList<HomeAlert> Order(IEnumerable<HomeAlert> items) =>
        items.Where(i => i.Count > 0 || i.Amount is not null and not 0)
            .OrderBy(i => i.Level == Critical ? 0 : 1)
            .ThenBy(i => i.Amount is null ? 1 : 0)
            .ThenByDescending(i => Math.Abs(i.Amount ?? 0))
            .ThenByDescending(i => i.Count)
            .ThenBy(i => i.Key, StringComparer.Ordinal)
            .ToList();

    /// <summary>Изменение к прошлому периоду, % с одним знаком; прошлого значения нет (0) — null (сравнивать не с чем).</summary>
    public static decimal? Change(decimal current, decimal previous) =>
        previous == 0 ? null : Math.Round((current - previous) / Math.Abs(previous) * 100, 1, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Главная «Обзор»: «Требует внимания» по всем разделам, открытым пользователю, показатели CRM с изменением к прошлому месяцу, деньги на четыре
/// недели (Финансы · 1С), ВЭД и партии, склад, сервис. Считается теми же методами, что страницы разделов и утренняя сводка, — числа совпадают.
/// </summary>
public sealed partial class CrmService
{
    private const int HomeWeeks = 4;
    private const int HomeDueDays = 30;

    // ---------- «Требует внимания» ----------

    /// <summary>
    /// Пункты «Требует внимания» по разделам, к которым у пользователя есть доступ. Раздел, который не посчитался, не мешает остальным — он в Failed.
    /// Тот же список — в утренней сводке в Telegram.
    /// </summary>
    public async Task<HomeAttention> HomeAttentionAsync(Guid userId, IReadOnlySet<string> permissions, CancellationToken ct)
    {
        var items = new List<HomeAlert>();
        var failed = new List<string>();
        var sources = 0;
        async Task Check(string section, Func<Task<IEnumerable<HomeAlert>>> build)
        {
            sources++;
            try
            {
                items.AddRange(await build());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add(section);
            }
        }

        var today = Today;
        if (permissions.Contains(Permissions.FinanceRead))
        {
            await Check("finance", async () => await FinanceAlertsAsync(today, ct));
        }

        if (permissions.Contains(Permissions.CrmUse))
        {
            var ctx = Context(userId, permissions);
            await Check("crm", async () => await CrmAlertsAsync(ctx, today, ct));
            await Check("trade", async () =>
            {
                var late = (await SearchShipmentsAsync(ctx, new ShipmentSearch(LateOnly: true, PageSize: 1), ct)).Totals.Late;
                return [new HomeAlert("trade.late", HomeRules.Critical, late, null, "/crm/shipments?late=true")];
            });
        }

        if (permissions.Contains(Permissions.ServiceUse))
        {
            await Check("service", async () =>
            {
                var t = (await SearchTicketsAsync(ServiceContextOf(userId, permissions), new ServiceSearch(PageSize: 1), ct)).Totals;
                var plan = await ServicePlanAsync(new ServicePlanSearch(), ct);
                return
                [
                    new HomeAlert("service.overdue", HomeRules.Critical, t.Overdue, null, "/service?overdue=true"),
                    new HomeAlert("service.unassigned", HomeRules.Critical, t.Unassigned, null, "/service?engineer=none"),
                    new HomeAlert("service.plan", HomeRules.Critical, plan.Overdue, null, "/service/plan?state=overdue"),
                ];
            });
        }

        if (permissions.Contains(Permissions.GoodsRead))
        {
            await Check("goods", async () =>
            {
                var page = await SearchGoodsAsync(new GoodsSearch(PageSize: 1), ct);
                return page.HasData
                    ?
                    [
                        new HomeAlert("goods.belowMin", HomeRules.Critical, page.Totals.BelowMin, null, "/goods?status=belowmin"),
                        new HomeAlert("goods.toOrder", HomeRules.Warning, page.Totals.ToOrder, null, $"/goods?status={CrmGoodsMath.Order}"),
                    ]
                    : [];
            });
        }

        if (permissions.Contains(Permissions.IssuesUse))
        {
            await Check("issues", async () =>
            {
                var t = (await SearchIssuesAsync(IssueContextOf(userId, permissions), new IssueSearch(PageSize: 1), ct)).Totals;
                return [new HomeAlert("issues.overdue", HomeRules.Critical, t.Overdue, null, "/manage?overdue=true")];
            });
        }

        return new HomeAttention(clock.GetUtcNow(), sources, HomeRules.Order(items), failed);
    }

    /// <summary>Пункт «Требует внимания» строкой утренней сводки: подпись, число (и сумма), ссылка; критичное помечено.</summary>
    public static SummaryItem AttentionItem(HomeAlert alert)
    {
        var amount = alert.Amount is { } a ? $"{N(a)} сум" : null;
        string Count(string unit) => amount is null ? N(alert.Count) : $"{amount} · {N(alert.Count)} {unit}";
        var (label, value) = alert.Key switch
        {
            "crm.debts" => ("Просроченные платежи клиентов", Count("клиентов")),
            "crm.steps" => ("Просроченные шаги менеджеров", N(alert.Count)),
            "crm.close" => ("Сделки с прошедшей датой закрытия", N(alert.Count)),
            "trade.late" => ("Поставки ВЭД опаздывают", N(alert.Count)),
            "service.overdue" => ("Просроченные заявки сервиса", N(alert.Count)),
            "service.unassigned" => ("Заявки без инженера", N(alert.Count)),
            "service.plan" => ("Плановое ТО просрочено", N(alert.Count)),
            "goods.belowMin" => ("Товары ниже минимума", N(alert.Count)),
            "goods.toOrder" => ("Товары: пора заказать", N(alert.Count)),
            "finance.gap" => ($"Кассовый разрыв {alert.From?.ToString("dd.MM", Ru)}–{alert.To?.ToString("dd.MM", Ru)}", amount ?? "—"),
            "finance.loans" => ("Просроченные платежи по кредитам", Count("платежей")),
            "issues.overdue" => ("Просроченные вопросы руководства", N(alert.Count)),
            _ => (alert.Key, amount ?? N(alert.Count)),
        };
        return new SummaryItem(label, value, alert.Href, alert.Level == HomeRules.Critical);
    }

    private async Task<IEnumerable<HomeAlert>> FinanceAlertsAsync(DateOnly today, CancellationToken ct)
    {
        var cal = await CalendarAsync(null, HomeWeeks, ct);
        var items = new List<HomeAlert>();
        // Разрыв — только когда остаток денег известен из 1С: без него остаток считается от нуля, и «разрыв» был бы ложным.
        var gap = cal.Closing.Select((value, i) => (value, i)).FirstOrDefault(x => x.value < 0, (0, -1));
        if (cal.OpeningAsOf is not null && gap.i >= 0)
        {
            var start = cal.WeekStarts[gap.i];
            items.Add(new HomeAlert("finance.gap", HomeRules.Critical, 1, Math.Round(gap.value, 2), "/finance/calendar", From: start, To: start.AddDays(6)));
        }

        var loans = cal.Items.Where(i => i is { Source: "loan", Overdue: true, Flow: "Out" }).OrderBy(i => i.Date).ToList();
        if (loans.Count > 0)
        {
            var first = loans[0];
            items.Add(new HomeAlert("finance.loans", HomeRules.Critical, loans.Count, Math.Round(loans.Sum(i => i.AmountUzs ?? 0), 2), "/finance/loans",
                Name: first.Counterparty, Days: today.DayNumber - first.Date.DayNumber));
        }

        return items;
    }

    private async Task<IEnumerable<HomeAlert>> CrmAlertsAsync(CrmContext ctx, DateOnly today, CancellationToken ct)
    {
        var overdue = (await LedgerAsync(null, ct)).Open().Where(x => x.Sale.DueDate < today).ToList();
        var steps = await db.CrmActivities.AsNoTracking()
            .Where(a => a.NextStep != null && a.NextStepDoneAt == null && a.NextStepDue < today && (ctx.Manages || a.AuthorId == ctx.UserId))
            .Select(a => a.AuthorId).ToListAsync(ct);
        var closePassed = (await db.CrmDeals.AsNoTracking().Where(d => d.ExpectedCloseDate < today).Select(d => d.Stage).ToListAsync(ct)).Count(CrmStages.IsOpen);
        var clients = overdue.Select(x => x.Sale.ClientId).Distinct().Count();
        return
        [
            new HomeAlert("crm.debts", HomeRules.Critical, clients, Math.Round(overdue.Sum(x => x.Remaining), 2), "/crm/debts?overdue=true", People: clients),
            new HomeAlert("crm.steps", HomeRules.Critical, steps.Count, null, ctx.Manages ? "/crm/activities?view=overdue&all=true" : "/crm/activities?view=overdue",
                People: steps.Distinct().Count()),
            new HomeAlert("crm.close", HomeRules.Warning, closePassed, null, "/crm/deals?view=table&stage=open&sort=close"),
        ];
    }

    /// <summary>«Экспорт» главной: та же сводка, что утром уходит в Telegram («Требует внимания» и разделы по правам), — одним листом для Excel и PDF.</summary>
    public async Task<AiReportContent> HomeReportAsync(Guid userId, IReadOnlySet<string> permissions, CancellationToken ct)
    {
        var summary = await ManagementSummaryAsync(userId, permissions, ct);
        var uz = UiLanguage.IsUzbek;
        string L(string ru, string latin) => uz ? UiLanguage.Uzbek(latin) : ru;
        static JsonElement Json(string? value) => JsonSerializer.SerializeToElement(value);
        var sheet = new AiReportSheet(L("Сводка", "Xulosa"),
            [
                new AiReportColumn(L("Раздел", "Bo'lim"), ReportFormats.Text),
                new AiReportColumn(L("Показатель", "Ko'rsatkich"), ReportFormats.Text),
                new AiReportColumn(L("Значение", "Qiymat"), ReportFormats.Text),
                new AiReportColumn(L("Требует действий", "Choralar kerak"), ReportFormats.Text),
            ],
            summary.Sections.SelectMany(section => section.Items.Select(i => (IReadOnlyList<JsonElement>)
                [Json(section.Title), Json(i.Label), Json(i.Value), Json(i.Bad ? L("да", "ha") : null)])).ToList(),
            Note: L("Те же числа, что на главной «Обзор» и в утренней сводке; разделы — по правам пользователя.",
                "«Umumiy ko'rinish» bosh sahifasi va ertalabki xulosadagi raqamlar; bo'limlar — foydalanuvchi huquqlari bo'yicha."));
        return new AiReportContent(L($"Сводка по компании на {summary.Date.ToString("dd.MM.yyyy", Ru)}", $"Kompaniya xulosasi, {summary.Date:dd.MM.yyyy}"), [sheet],
            [L("Главная → Обзор", "Bosh sahifa → Umumiy ko'rinish")]);
    }

    // ---------- Показатели CRM ----------

    /// <summary>
    /// Показатели CRM для главной: долг клиентов и изменение к концу прошлого месяца, воронка, закрытие в этом месяце (и выиграно в прошлом), продажи
    /// расходников за месяц и изменение к прошлому месяцу.
    /// </summary>
    public async Task<HomeCrm> HomeCrmAsync(CancellationToken ct)
    {
        var today = Today;
        var month = new DateOnly(today.Year, today.Month, 1);
        var previousMonth = month.AddMonths(-1);

        // Долг сейчас и на конец прошлого месяца — тот же журнал продаж (отгрузки и оплаты), только по дату.
        var sales = await db.CrmSales.AsNoTracking().Select(x => new CrmLedgerSale(x.Id, x.ClientId, x.DirectionId, x.Date, x.DueDate, x.Amount)).ToListAsync(ct);
        var receipts = await db.CrmReceipts.AsNoTracking().Select(x => new CrmLedgerReceipt(x.ClientId, x.DirectionId, x.Date, x.Amount, x.CreatedAt)).ToListAsync(ct);
        var now = CrmLedger.Build(sales, receipts).Open().ToList();
        var asOf = month.AddDays(-1);
        var before = CrmLedger.Build(sales.Where(s => s.Date <= asOf), receipts.Where(r => r.Date <= asOf)).Open().Sum(x => x.Remaining);
        var overdue = now.Where(x => x.Sale.DueDate < today).ToList();
        var debtTotal = now.Sum(x => x.Remaining);
        var debt = new HomeDebt(Math.Round(debtTotal, 2), Math.Round(overdue.Sum(x => x.Remaining), 2), now.Select(x => x.Sale.ClientId).Distinct().Count(),
            overdue.Select(x => x.Sale.ClientId).Distinct().Count(), Math.Round(before, 2), HomeRules.Change(debtTotal, before));

        var deals = await db.CrmDeals.AsNoTracking()
            .Select(d => new { d.Stage, d.Amount, d.Currency, d.Probability, d.ExpectedCloseDate, d.ContractDate, d.RevenueMonth }).ToListAsync(ct);
        static List<CrmMoney> Sum<T>(IEnumerable<T> items, Func<T, string> currency, Func<T, decimal> amount) =>
            items.GroupBy(currency).Select(g => new CrmMoney(g.Key, Math.Round(g.Sum(amount), 2))).Where(m => m.Amount != 0)
                .OrderBy(m => Array.IndexOf(Currencies, m.Currency) is var i and >= 0 ? i : Currencies.Length).ThenBy(m => m.Currency, StringComparer.Ordinal).ToList();
        DateOnly? WonMonth(DateOnly? revenue, DateOnly? contract) => revenue ?? (contract is { } c ? new DateOnly(c.Year, c.Month, 1) : null);

        var open = deals.Where(d => CrmStages.IsOpen(d.Stage)).ToList();
        var funnel = new HomeFunnel(open.Count, Sum(open, d => d.Currency, d => d.Amount), Sum(open, d => d.Currency, d => d.Amount * d.Probability / 100m));
        var expected = open.Where(d => d.ExpectedCloseDate >= month && d.ExpectedCloseDate < month.AddMonths(1)).ToList();
        var won = deals.Where(d => CrmStages.IsWon(d.Stage)).Select(d => (Deal: d, Month: WonMonth(d.RevenueMonth, d.ContractDate))).ToList();
        var wonNow = won.Where(w => w.Month == month).Select(w => w.Deal).ToList();
        var closing = new HomeClosing(month, expected.Count, Sum(expected, d => d.Currency, d => d.Amount), wonNow.Count, Sum(wonNow, d => d.Currency, d => d.Amount),
            won.Count(w => w.Month == previousMonth));

        // Расходники — журнал продаж без продаж из партий сырья; заказ — документ продажи (строка без документа — отдельный заказ).
        var lines = await db.CrmSales.AsNoTracking().Where(s => s.LotId == null && s.Date >= previousMonth && s.Date < month.AddMonths(1))
            .Select(s => new { s.Id, s.Date, s.Amount, s.SaleDocumentId }).ToListAsync(ct);
        var current = lines.Where(s => s.Date >= month).ToList();
        var amount = current.Sum(s => s.Amount);
        var orders = current.Select(s => s.SaleDocumentId ?? s.Id).Distinct().Count();
        var previous = lines.Where(s => s.Date < month).Sum(s => s.Amount);
        var consumables = new HomeConsumables(month, Math.Round(amount, 2), orders, orders > 0 ? Math.Round(amount / orders, 2) : null, Math.Round(previous, 2),
            HomeRules.Change(amount, previous));

        return new HomeCrm(debt, funnel, closing, consumables);
    }

    // ---------- Деньги ----------

    /// <summary>
    /// Деньги на четыре недели вперёд из платёжного календаря «Финансов» (остаток 1С, поступления и выплаты по неделям), платежи клиентов (с правом
    /// CRM) и по кредитам на 30 дней: просроченные — первыми, одной строкой на плательщика.
    /// </summary>
    public async Task<HomeMoney> HomeMoneyAsync(bool clients, CancellationToken ct)
    {
        var today = Today;
        // Пять недель: в календарь попадают платежи на 30 дней вперёд, на графике — первые четыре.
        var cal = await CalendarAsync(null, HomeWeeks + 1, ct);
        var weeks = Enumerable.Range(0, HomeWeeks)
            .Select(i => new HomeWeek(cal.WeekStarts[i], cal.WeekStarts[i].AddDays(6), Math.Round(cal.In[i], 2), Math.Round(cal.Out[i], 2), Math.Round(cal.Closing[i], 2)))
            .ToList();
        var minimum = weeks.Select((w, i) => (w.Closing, i)).MinBy(x => x.Closing);
        var synced = await db.OneCSyncRuns.AsNoTracking().Where(r => r.Status == RunStatuses.Succeeded && r.Kind != RunKinds.Test)
            .MaxAsync(r => (DateTimeOffset?)r.FinishedAt, ct);
        var horizon = today.AddDays(HomeDueDays);

        List<HomeDue> Dues(IEnumerable<CalendarItem> items)
        {
            var list = items.Where(i => i.Date <= horizon).ToList();
            var late = list.Where(i => i.Overdue).GroupBy(i => (i.Counterparty, i.Currency))
                .Select(g =>
                {
                    var first = g.MinBy(i => i.Date)!;
                    var uzs = g.All(i => i.AmountUzs is not null) ? Math.Round(g.Sum(i => i.AmountUzs!.Value), 2) : (decimal?)null;
                    return new HomeDue(first.Date, g.Key.Counterparty, Math.Round(g.Sum(i => i.Amount), 2), g.Key.Currency, uzs, true, today.DayNumber - first.Date.DayNumber,
                        g.Count());
                })
                .OrderByDescending(d => d.AmountUzs ?? 0).ThenBy(d => d.Date);
            var soon = list.Where(i => !i.Overdue).OrderBy(i => i.Date).ThenByDescending(i => i.AmountUzs ?? 0)
                .Select(i => new HomeDue(i.Date, i.Counterparty, Math.Round(i.Amount, 2), i.Currency, i.AmountUzs, false, 0, 1));
            return late.Concat(soon).ToList();
        }

        var clientItems = cal.Items.Where(i => i.Flow == "In" && (i.Source is "deal" or "sale" || i.Category == "customer")).ToList();
        var clientDues = clients ? Dues(clientItems) : null;
        var loanItems = cal.Items.Where(i => i is { Source: "loan", Flow: "Out" }).ToList();
        var loanDues = Dues(loanItems);
        return new HomeMoney(
            cal.OpeningAsOf is not null,
            Math.Round(cal.Opening, 2),
            synced,
            weeks,
            minimum.Closing,
            minimum.i,
            clients ? Math.Round(clientItems.Where(i => !i.Overdue && i.Date <= horizon).Sum(i => i.AmountUzs ?? 0), 2) : null,
            clients ? Math.Round(clientItems.Where(i => i.Overdue).Sum(i => i.AmountUzs ?? 0), 2) : null,
            clientDues,
            Math.Round(loanItems.Where(i => i.Date <= horizon).Sum(i => i.AmountUzs ?? 0), 2),
            loanDues,
            cal.MissingRates);
    }

    // ---------- Операции ----------

    /// <summary>ВЭД и партии сырья: поставки по шагам, до трёх опаздывающих (сильнее опаздывающие — первыми), итоги партий.</summary>
    public async Task<HomeTrade> HomeTradeAsync(CrmContext ctx, CancellationToken ct)
    {
        var late = await SearchShipmentsAsync(ctx, new ShipmentSearch(LateOnly: true, PageSize: 50), ct);
        var lots = await SearchLotsAsync(ctx, new LotSearch(PageSize: 1), ct);
        var top = late.Items.Where(s => s.Late).OrderByDescending(s => s.LateDays ?? 0).Take(3)
            .Select(s => new HomeLate(s.Id, s.Title, s.Client.Name, s.LateDays ?? 0)).ToList();
        return new HomeTrade(late.Totals, top, lots.Totals);
    }

    public async Task<HomeGoods> HomeGoodsAsync(CancellationToken ct)
    {
        var page = await SearchGoodsAsync(new GoodsSearch(PageSize: 1), ct);
        return new HomeGoods(page.HasData, page.BalancesMonth, page.Totals);
    }

    public async Task<HomeService> HomeServiceAsync(ServiceContext ctx, CancellationToken ct)
    {
        var tickets = (await SearchTicketsAsync(ctx, new ServiceSearch(PageSize: 1), ct)).Totals;
        var plan = await ServicePlanAsync(new ServicePlanSearch(), ct);
        return new HomeService(tickets, plan.Overdue, plan.Soon);
    }
}
