using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Application.Telegram;
using OneBase.Application.Telegram.Outbox;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// «Управление → Сводка»: утренняя сводка руководителю по разделам, которые ему доступны, — CRM (сделки, шаги, долги, платежи по сделкам),
/// ВЭД и партии, сервис, товары, финансы (деньги, календарь на 4 недели, кредиты), вопросы. Та же сводка — на странице и текстом в Telegram:
/// включивший её получает сообщение раз в день (рабочие дни, после 09:00 по Ташкенту) в личный чат с аккаунтом OneBase, к которому привязал
/// свой Telegram. Считается теми же методами, что страницы разделов.
/// </summary>
public sealed partial class CrmService
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private static string N(decimal value) => value.ToString("N0", Ru);

    private static string Money(IEnumerable<CrmMoney> items) =>
        items.Where(m => m.Amount != 0).Select(m => $"{N(m.Amount)} {m.Currency}").ToList() is { Count: > 0 } list ? string.Join(" · ", list) : "0";

    public async Task<ManagementSummary> ManagementSummaryAsync(Guid userId, IReadOnlySet<string> permissions, CancellationToken ct)
    {
        var sections = new List<SummarySection>();
        async Task Add(string key, string title, string href, Func<Task<IReadOnlyList<SummaryItem>?>> build)
        {
            IReadOnlyList<SummaryItem>? items;
            try
            {
                items = await build();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                items = [new SummaryItem("Раздел не посчитан — откройте его", "ошибка", href, true)];
            }

            if (items is { Count: > 0 })
            {
                sections.Add(new SummarySection(key, title, href, items));
            }
        }

        // Сверху — «Требует внимания»: тот же список, что на главной «Обзор».
        await Add("attention", "Требует внимания", "/", async () => (await HomeAttentionAsync(userId, permissions, ct)).Items.Select(AttentionItem).ToList());

        if (permissions.Contains(Permissions.CrmUse))
        {
            var ctx = Context(userId, permissions);
            await Add("crm", "CRM", "/crm", async () => await CrmSummaryAsync(ctx, ct));
            await Add("trade", "ВЭД и партии сырья", "/crm/shipments", async () => await TradeSummaryAsync(ctx, ct));
        }

        if (permissions.Contains(Permissions.ServiceUse))
        {
            await Add("service", "Сервис", "/service", async () => await ServiceSummaryAsync(ServiceContextOf(userId, permissions), ct));
        }

        if (permissions.Contains(Permissions.GoodsRead))
        {
            await Add("goods", "Товары", "/goods", async () => await GoodsSummaryAsync(ct));
        }

        if (permissions.Contains(Permissions.FinanceRead))
        {
            await Add("finance", "Финансы", "/finance/calendar", async () => await FinanceSummaryAsync(ct));
        }

        if (permissions.Contains(Permissions.IssuesUse))
        {
            await Add("issues", "Вопросы", "/manage", async () => await IssuesSummaryAsync(IssueContextOf(userId, permissions), ct));
        }

        return new ManagementSummary(Today, sections, await DigestStateAsync(userId, ct));
    }

    private async Task<IReadOnlyList<SummaryItem>> CrmSummaryAsync(CrmContext ctx, CancellationToken ct)
    {
        var today = Today;
        var month = new DateOnly(today.Year, today.Month, 1);
        var rates = await RatesAsync(ct);
        var deals = (await db.CrmDeals.AsNoTracking()
                .Select(d => new { d.Stage, d.Amount, d.Currency, d.ExchangeRate, d.Probability, d.ExpectedCloseDate }).ToListAsync(ct))
            .Where(d => CrmStages.IsOpen(d.Stage)).ToList();
        var weighted = deals.Select(d => Uzs(d.Amount * d.Probability / 100m, d.Currency, rates, d.Currency == "UZS" ? null : d.ExchangeRate)).ToList();
        var steps = await db.CrmActivities.AsNoTracking()
            .CountAsync(a => a.NextStep != null && a.NextStepDoneAt == null && a.NextStepDue < today && (ctx.Manages || a.AuthorId == ctx.UserId), ct);
        var open = (await LedgerAsync(null, ct)).Open().ToList();
        var payments = await db.CrmDealPayments.AsNoTracking().Where(p => p.PaidOn == null && p.DueDate <= today.AddDays(7) && p.Deal!.Stage != CrmDealStage.Lost)
            .Select(p => p.DueDate).ToListAsync(ct);
        var missing = deals.Where((d, i) => weighted[i] is null).Select(d => d.Currency).Distinct().Order().ToList();
        return
        [
            new("Открытые сделки", N(deals.Count), "/crm/deals", false),
            new("Воронка с учётом вероятности, сум", missing.Count == 0 ? N(weighted.Sum(w => w!.Value)) : $"нет курса {string.Join(", ", missing)}", "/crm", missing.Count > 0),
            new("Ожидаем закрыть в этом месяце", N(deals.Count(d => d.ExpectedCloseDate >= month && d.ExpectedCloseDate < month.AddMonths(1))), "/crm/deals", false),
            new("Дата закрытия прошла", N(deals.Count(d => d.ExpectedCloseDate < today)), "/crm/deals", deals.Any(d => d.ExpectedCloseDate < today)),
            new(ctx.Manages ? "Просроченные шаги" : "Мои просроченные шаги", N(steps), "/crm/activities", steps > 0),
            new("Долг клиентов, сум", N(open.Sum(x => x.Remaining)), "/crm/debts", false),
            new("Из него просрочено, сум", N(open.Where(x => x.Sale.DueDate < today).Sum(x => x.Remaining)), "/crm/debts", open.Any(x => x.Sale.DueDate < today)),
            new("Платежи по сделкам просрочены", N(payments.Count(d => d < today)), "/crm", payments.Any(d => d < today)),
            new("Платежи по сделкам на неделю", N(payments.Count(d => d >= today)), "/crm", false),
        ];
    }

    private async Task<IReadOnlyList<SummaryItem>?> TradeSummaryAsync(CrmContext ctx, CancellationToken ct)
    {
        var ships = (await SearchShipmentsAsync(ctx, new ShipmentSearch(PageSize: 5), ct)).Totals;
        var lots = (await SearchLotsAsync(ctx, new LotSearch(PageSize: 5), ct)).Totals;
        if (ships.Ordered + ships.Transit + ships.Customs + ships.Cleared == 0 && lots.Open == 0 && lots.Debt == 0)
        {
            return null;
        }

        return
        [
            new("Поставки: заказано у завода", N(ships.Ordered), "/crm/shipments", false),
            new("Поставки в пути", N(ships.Transit), "/crm/shipments", false),
            new("Поставки на таможне", N(ships.Customs + ships.Cleared), "/crm/shipments", false),
            new("Поставки опаздывают", N(ships.Late), "/crm/shipments?late=true", ships.Late > 0),
            new("Сырьё в пути, кг", N(lots.InTransitKg), "/crm/lots", false),
            new("Сырьё на складе, кг", N(lots.StockKg), "/crm/lots", false),
            new("Долг покупателей сырья, сум", N(lots.Debt), "/crm/lots", false),
            new("Из него просрочено, сум", N(lots.Overdue), "/crm/lots", lots.Overdue > 0),
        ];
    }

    private async Task<IReadOnlyList<SummaryItem>> ServiceSummaryAsync(ServiceContext ctx, CancellationToken ct)
    {
        var t = (await SearchTicketsAsync(ctx, new ServiceSearch(PageSize: 5), ct)).Totals;
        var plan = await ServicePlanAsync(new ServicePlanSearch(), ct);
        return
        [
            new("Открытые заявки", N(t.Open), "/service", false),
            new("Срочные заявки", N(t.Urgent), "/service", false),
            new("Заявки просрочены", N(t.Overdue), "/service", t.Overdue > 0),
            new("Заявки без инженера", N(t.Unassigned), "/service", t.Unassigned > 0),
            new("Плановое ТО просрочено", N(plan.Overdue), "/service/plan", plan.Overdue > 0),
            new("Плановое ТО в ближайшие 30 дней", N(plan.Soon), "/service/plan", false),
        ];
    }

    private async Task<IReadOnlyList<SummaryItem>?> GoodsSummaryAsync(CancellationToken ct)
    {
        var page = await SearchGoodsAsync(new GoodsSearch(PageSize: 5), ct);
        if (!page.HasData)
        {
            return [new SummaryItem("Остатков 1С пока нет", "—", "/goods", false)];
        }

        var t = page.Totals;
        return
        [
            new("Пора заказать", N(t.ToOrder), "/goods/plan", t.ToOrder > 0),
            new("Скоро заказывать", N(t.Soon), "/goods", false),
            new("Ниже минимума", N(t.BelowMin), "/goods", t.BelowMin > 0),
            new("Залежалось, сум", N(t.StaleValue), "/goods", false),
        ];
    }

    private async Task<IReadOnlyList<SummaryItem>> FinanceSummaryAsync(CancellationToken ct)
    {
        const int weeks = 4;
        var cal = await CalendarAsync(null, weeks, ct);
        var loans = await LoansAsync(ct);
        var gap = cal.Closing.Select((value, i) => (value, i)).FirstOrDefault(x => x.value < 0);
        var overdueLoans = loans.Items.Sum(l => l.Overdue);
        var items = new List<SummaryItem>
        {
            new("Деньги на счетах (1С), сум", N(cal.Opening), "/finance/calendar", false),
            new("Поступления за 4 недели, сум", N(cal.In.Sum()), "/finance/calendar", false),
            new("Выплаты за 4 недели, сум", N(cal.Out.Sum()), "/finance/calendar", false),
            cal.Closing.Any(c => c < 0)
                ? new("Кассовый разрыв с недели", cal.WeekStarts[gap.i].ToString("dd.MM", Ru), "/finance/calendar", true)
                : new("Остаток через 4 недели, сум", N(cal.Closing.LastOrDefault()), "/finance/calendar", false),
            new("Просроченные плановые выплаты, сум", N(cal.OverdueOut), "/finance/calendar/payments", cal.OverdueOut > 0),
            new("Платежи по кредитам на 30 дней", Money(loans.Next30Days), "/finance/loans", false),
            new("Просроченные платежи по кредитам", N(overdueLoans), "/finance/loans", overdueLoans > 0),
        };
        if (cal.MissingRates.Count > 0)
        {
            items.Add(new SummaryItem("Нет курса плана", string.Join(", ", cal.MissingRates), "/finance/calendar", true));
        }

        return items;
    }

    private async Task<IReadOnlyList<SummaryItem>> IssuesSummaryAsync(IssueContext ctx, CancellationToken ct)
    {
        var t = (await SearchIssuesAsync(ctx, new IssueSearch(PageSize: 5), ct)).Totals;
        return
        [
            new("Открытые вопросы", N(t.Open), "/manage", false),
            new("Срочные", N(t.Urgent), "/manage?urgency=urgent", false),
            new("Просрочены", N(t.Overdue), "/manage?overdue=true", t.Overdue > 0),
            new("Мои вопросы", N(t.Mine), "/manage?mine=true", false),
            new("Решено в этом месяце", N(t.DecidedThisMonth), "/manage?status=decided", false),
        ];
    }

    // ---------- Сводка в Telegram ----------

    /// <summary>Личный чат пользователя с аккаунтом OneBase: Telegram привязан кодом (VerifiedAt), запись включена.</summary>
    private async Task<(Guid AccountId, long PeerId)?> DigestChatAsync(Guid userId, CancellationToken ct)
    {
        var chat = await db.TelegramUserPermissions.AsNoTracking()
            .Where(p => p.UserId == userId && p.VerifiedAt != null && p.Enabled && p.TelegramUserId != null)
            .OrderByDescending(p => p.VerifiedAt).Select(p => new { p.AccountId, p.TelegramUserId }).FirstOrDefaultAsync(ct);
        return chat is null ? null : (chat.AccountId, chat.TelegramUserId!.Value);
    }

    private async Task<DigestState> DigestStateAsync(Guid userId, CancellationToken ct)
    {
        var sub = await db.ManageDigestSubscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, ct);
        var linked = await DigestChatAsync(userId, ct) is not null;
        return new DigestState(sub?.Enabled ?? false, linked, sub?.LastSentOn, sub?.LastSentAt, sub?.LastError);
    }

    public async Task<DigestState> SetDigestAsync(Guid userId, bool enabled, CancellationToken ct)
    {
        var sub = await db.ManageDigestSubscriptions.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (sub is null)
        {
            sub = new ManageDigestSubscription { UserId = userId };
            db.ManageDigestSubscriptions.Add(sub);
        }
        else
        {
            sub.UpdatedAt = clock.GetUtcNow();
        }

        sub.Enabled = enabled;
        await db.SaveChangesAsync(ct);
        return await DigestStateAsync(userId, ct);
    }

    /// <summary>Текст сводки для Telegram: разделы и строки, плохое помечено ⚠️; не длиннее одного сообщения.</summary>
    public static string DigestText(ManagementSummary summary)
    {
        var text = new StringBuilder($"OneBase — сводка на {summary.Date.ToString("dd.MM.yyyy", Ru)}");
        foreach (var section in summary.Sections)
        {
            text.Append("\n\n").Append(section.Title);
            foreach (var item in section.Items)
            {
                text.Append("\n• ").Append(item.Label).Append(": ").Append(item.Value).Append(item.Bad ? " ⚠️" : "");
            }
        }

        if (summary.Sections.Count == 0)
        {
            text.Append("\n\nНет разделов для сводки: доступ к ним даёт администратор.");
        }

        var result = text.ToString();
        return result.Length <= TelegramRules.MaxMessageLength ? result : result[..(TelegramRules.MaxMessageLength - 1)] + "…";
    }

    /// <summary>Отправить сводку сейчас (кнопка на странице): в очередь Telegram, без отметки «ушла сегодня».</summary>
    public async Task SendDigestNowAsync(Guid userId, IReadOnlySet<string> permissions, CancellationToken ct)
    {
        var chat = await DigestChatAsync(userId, ct)
                   ?? throw new FieldValidationException("Telegram не привязан: меню пользователя → «Привязать Telegram», код — аккаунту OneBase в личные сообщения.");
        var text = DigestText(await ManagementSummaryAsync(userId, permissions, ct));
        await new TelegramOutbox(db, clock).EnqueueAsync(new OutboxRequest(chat.AccountId, chat.PeerId, null, TelegramDepartments.Sales, "digest", text,
            $"digest:{userId:N}:{clock.GetUtcNow().ToUnixTimeMilliseconds()}", "user", userId, RelatedType: "manage.digest", RelatedId: userId), ct);
    }

    /// <summary>
    /// Утренние сводки (проход напоминаний после 09:00, пн–сб): каждому включившему — одна в день. Отметка «ушла сегодня» ставится условным
    /// обновлением до постановки в очередь, ключ очереди — пользователь и дата: повторный проход и второй экземпляр службы не дублируют.
    /// Нет Telegram или прав — причина в подписке, сводка не ставится.
    /// </summary>
    public async Task<(int Queued, int Failed)> RunDigestsAsync(DateOnly today, CancellationToken ct)
    {
        if (today.DayOfWeek == DayOfWeek.Sunday)
        {
            return (0, 0);
        }

        var due = await db.ManageDigestSubscriptions.AsNoTracking().Where(s => s.Enabled && (s.LastSentOn == null || s.LastSentOn < today))
            .Select(s => new { s.Id, s.UserId }).ToListAsync(ct);
        var (queued, failed) = (0, 0);
        foreach (var sub in due)
        {
            var taken = await db.ManageDigestSubscriptions.Where(s => s.Id == sub.Id && s.Enabled && (s.LastSentOn == null || s.LastSentOn < today))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastSentOn, today), ct);
            if (taken == 0)
            {
                continue;
            }

            string? error = null;
            var permissions = await db.EffectivePermissionsAsync(sub.UserId, ct);
            var chat = await DigestChatAsync(sub.UserId, ct);
            if (permissions is null || permissions.Count == 0)
            {
                error = "Пользователь отключён — сводка не отправляется.";
            }
            else if (chat is null)
            {
                error = "Telegram не привязан — сводка не отправлена.";
            }
            else
            {
                try
                {
                    var text = DigestText(await ManagementSummaryAsync(sub.UserId, permissions, ct));
                    await new TelegramOutbox(db, clock).EnqueueAsync(new OutboxRequest(chat.Value.AccountId, chat.Value.PeerId, null, TelegramDepartments.Sales, "digest",
                        text, $"digest:{sub.UserId:N}:{today:yyyy-MM-dd}", "system", null, RelatedType: "manage.digest", RelatedId: sub.UserId), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Отметка «ушла сегодня» уже стоит: причина — в подписке, чтобы сбой не прошёл молча (повтор — завтра или кнопкой «Отправить сейчас»).
                    db.ChangeTracker.Clear();
                    error = "Сводка не поставлена в очередь Telegram — откройте «Управление → Сводка» и отправьте вручную.";
                }
            }

            var row = db.ManageDigestSubscriptions.Where(s => s.Id == sub.Id);
            if (error is null)
            {
                var now = clock.GetUtcNow();
                await row.ExecuteUpdateAsync(u => u.SetProperty(s => s.LastError, (string?)null).SetProperty(s => s.LastSentAt, now), ct);
                queued++;
            }
            else
            {
                await row.ExecuteUpdateAsync(u => u.SetProperty(s => s.LastError, error), ct);
                failed++;
            }
        }

        return (queued, failed);
    }

    /// <summary>Проход «Управления» в службе напоминаний: просроченные вопросы и утренние сводки.</summary>
    public async Task<ManagementReminderResult> RemindManagementAsync(DateOnly today, CancellationToken ct)
    {
        var issues = await RemindIssuesAsync(today, ct);
        var (queued, failed) = await RunDigestsAsync(today, ct);
        return new ManagementReminderResult(queued, failed, issues);
    }
}
