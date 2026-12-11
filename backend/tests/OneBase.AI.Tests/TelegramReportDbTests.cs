using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Field;
using OneBase.Application.Sales;
using OneBase.Application.Telegram;
using OneBase.Application.Telegram.Battle;
using OneBase.Application.Telegram.Incentive;
using OneBase.Application.Telegram.Reports;
using OneBase.Application.Telegram.Weekly;
using OneBase.Domain.Identity;
using OneBase.Domain.Incentive;
using OneBase.Domain.Sales;
using OneBase.Domain.Telegram;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Telegram.Reports;

namespace OneBase.AI.Tests;

/// <summary>
/// Автоотчёты на PostgreSQL и подставном Telegram (настоящих отправок нет): регионы, супервайзеры и ТП — из раздела «Продажи»; получатели
/// РМ / СВ / ТП с проверкой области, чатов и отчётов роли; запуск по расписанию уходит в каждый чат один раз (повторный круг и второй
/// получатель той же области дубля не дают); напоминание 17:00 ТП с заказами — «пропущено»; запуск, пропущенный после простоя, — «пропущен»;
/// тест — только в выбранный чат; «неизвестно, дошёл ли» не повторяется само; повтор неудачных; история с фильтрами.
/// </summary>
public partial class TelegramReportDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private sealed record Seeded(Guid AccountId, Guid AdminId, Guid RegionId, Guid GroupChatId, Guid PrivateChatId, Guid AgentChatId, Guid OtherChatId, DateOnly Today);

    private const long SupervisorId = 71;
    private const long GroupPeer = -100_500;
    private const long PrivatePeer = 9_001;
    private const long AgentPeer = 9_002;
    private const long OtherPeer = 9_003;
    private static readonly int[] EveryDay = [1, 2, 3, 4, 5, 6, 7];

    private static DateTimeOffset Local(DateOnly day, int hour, int minute = 0) => new(day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.FromHours(5));

    /// <summary>То же время по Ташкенту в UTC — так его отдают часы сервера и так оно хранится в базе.</summary>
    private static DateTimeOffset Utc(DateOnly day, int hour, int minute = 0) => Local(day, hour, minute).ToUniversalTime();

    private async Task<Seeded> SeedAsync()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await db.TelegramReportDeliveries.ExecuteDeleteAsync();
        await db.TelegramReportRuns.ExecuteDeleteAsync();
        await db.TelegramReportJobs.ExecuteDeleteAsync();
        await db.TelegramReportSubscriptions.ExecuteDeleteAsync();
        await db.TelegramReportSettings.ExecuteDeleteAsync();
        fixture.Telegram.Reset();
        var today = FieldClock.Today;
        fixture.Clock.Now = Utc(today, 8);

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var admin = new User { Login = $"rep-admin-{suffix}", FullName = "Администратор отчётов" };
        var shavkat = new User { Login = $"rep-sv-{suffix}", FullName = "Азиз Каримов (OneBase)" };
        db.Users.AddRange(admin, shavkat);

        // Хоразм (филиал 5): СВР — «Азиз Каримов» (в оргструктуре и в Linko), три ТП: у 61 и 62 сегодня заказы, у 63 — нет.
        var region = await db.SalesRegions.FirstAsync(r => r.LinkoBranchId == 5);
        region.SupervisorName = "Азиз Каримов";
        long[] agents = [61, 62, 63];
        await db.LinkoUsers.Where(u => u.Id == SupervisorId || agents.Contains(u.Id)).ExecuteDeleteAsync();
        db.LinkoUsers.AddRange(
            new LinkoUser { Id = SupervisorId, FirstName = "Азиз", SecondName = "Каримов", IsActive = true, JobName = "Супервайзер" },
            new LinkoUser { Id = 61, FirstName = "Бахтиёр", SecondName = "Юлдашев", IsActive = true, JobName = "Агент" },
            new LinkoUser { Id = 62, FirstName = "Дилшод", SecondName = "Рахимов", IsActive = true, JobName = "Агент" },
            new LinkoUser { Id = 63, FirstName = "Отабек", SecondName = "Назаров", IsActive = true, JobName = "Агент" });
        await db.SalesStaffPlans.Where(p => agents.Contains(p.LinkoUserId)).ExecuteDeleteAsync();
        var indicator = 1;
        foreach (var (agent, sum, kg) in new[] { (61L, 780_000_000m, 26_000m), (62L, 650_000_000m, 21_000m), (63L, 400_000_000m, 13_000m) })
        {
            db.SalesStaffPlans.AddRange(
                new SalesStaffPlan
                {
                    Year = today.Year, Month = today.Month, LinkoUserId = agent, IndicatorId = indicator++, IndicatorName = "Выручка", PlanType = StaffPlanTypes.SalesSum,
                    PlanAmount = sum, LoadedAt = DateTimeOffset.UtcNow,
                },
                new SalesStaffPlan
                {
                    Year = today.Year, Month = today.Month, LinkoUserId = agent, IndicatorId = indicator++, IndicatorName = "Кекс Хоразм", PlanType = StaffPlanTypes.SalesWeight,
                    PlanAmount = kg, LoadedAt = DateTimeOffset.UtcNow,
                });
        }

        // 800_000_099 и ТП 69 — из теста дневных планов: чтобы тесты не влияли друг на друга, сев начинает с чистого листа.
        long[] ids = Enumerable.Range(0, 12).Select(i => 800_000_001L + i).Append(800_000_099L).ToArray();
        await db.LinkoOrderLines.Where(l => ids.Contains(l.Id)).ExecuteDeleteAsync();
        await db.LinkoOrders.Where(o => ids.Contains(o.Id)).ExecuteDeleteAsync();
        await db.SalesStaffPlans.Where(p => p.LinkoUserId == 69).ExecuteDeleteAsync();
        await db.LinkoUsers.Where(u => u.Id == 69).ExecuteDeleteAsync();
        await db.TelegramReportDailyPlans.ExecuteDeleteAsync();
        var id = 800_000_001L;

        void Add(long agent, DateOnly day, int hour, decimal sum, decimal kg, long market, decimal? discount = null, string status = "delivered")
        {
            var at = day.ToDateTime(new TimeOnly(hour, 0));
            var accepted = status == "delivered"; // свежий заказ (not_delivered, cancelled) приёмки ещё не имеет
            db.LinkoOrders.Add(new LinkoOrder
            {
                Id = id, CreatedAt = at, CreatedDate = day, AcceptedAt = accepted ? at : null, AcceptedDate = accepted ? day : null, Status = status, MarketId = market,
                BranchId = 5, BranchName = "Хоразм", AgentId = agent, TotalPrice = sum, TotalWeight = kg,
            });
            db.LinkoOrderLines.Add(new LinkoOrderLine
            {
                Id = id, OrderId = id, ProductId = 100, Amount = kg, Price = sum / kg, TotalPrice = sum, TotalWeight = kg, TotalDiscount = discount,
            });
            id++;
        }

        // Вчера — команда региона в «Продажах»; 40 дней назад — последняя покупка точки 1102 (без закупа 30+ дней); сегодня — факт отчётов:
        // как в Linko днём, свежие заказы ещё не отгружены (not_delivered, без приёмки) — они и есть факт дня; отменённый — нет.
        foreach (var agent in agents)
        {
            Add(agent, today.AddDays(-1), 11, 1_000_000, 30, 1101);
        }

        Add(61, today.AddDays(-40), 11, 2_500_000, 80, 1102);
        Add(61, today, 9, 25_000_000, 400, 1101, discount: 1_250_000, status: "not_delivered");
        Add(62, today, 10, 15_000_000, 300, 1103, status: "not_delivered");
        Add(62, today, 11, 9_000_000, 100, 1103, status: "cancelled");

        await db.LinkoMarkets.Where(m => m.Id >= 1101 && m.Id <= 1104).ExecuteDeleteAsync();
        db.LinkoMarkets.AddRange(
            new LinkoMarket { Id = 1101, Name = "Магазин «Нур»", ResponsibleAgentId = 61, BranchId = 5, BranchName = "Хоразм" },
            new LinkoMarket { Id = 1102, Name = "Супермаркет «Бахор»", ResponsibleAgentId = 61, BranchId = 5, BranchName = "Хоразм" },
            new LinkoMarket { Id = 1103, Name = "Минимаркет «Сарбон»", ResponsibleAgentId = 62, BranchId = 5, BranchName = "Хоразм" },
            new LinkoMarket { Id = 1104, Name = "Тест магазин", ResponsibleAgentId = 61, BranchId = 5, BranchName = "Хоразм" });
        await db.LinkoVisits.Where(v => v.Id >= 700_001 && v.Id <= 700_010).ExecuteDeleteAsync();
        db.LinkoVisits.AddRange(
            new LinkoVisit { Id = 700_001, UserId = 61, MarketId = 1101, Day = today, Date = today.ToDateTime(new TimeOnly(9, 0)), IsInPlan = true, Status = "done" },
            new LinkoVisit { Id = 700_002, UserId = 61, MarketId = 1102, Day = today, Date = today.ToDateTime(new TimeOnly(0, 0)), IsInPlan = true, Status = "planned" },
            new LinkoVisit { Id = 700_003, UserId = 63, MarketId = 1101, Day = today, Date = today.ToDateTime(new TimeOnly(0, 0)), IsInPlan = true, Status = "planned" });

        foreach (var entity in new[] { "orders", "visits" })
        {
            var state = await db.LinkoSyncStates.FirstOrDefaultAsync(s => s.Entity == entity);
            if (state is null)
            {
                db.LinkoSyncStates.Add(state = new LinkoSyncState { Entity = entity });
            }

            state.LastSuccessAt = Utc(today, 7, 55);
        }

        var account = new TelegramAccount { Name = $"Отчёты {suffix}", Status = TelegramAccountStatus.Connected, CreatedById = admin.Id };
        db.TelegramAccounts.Add(account);
        var group = new TelegramChat { AccountId = account.Id, PeerId = GroupPeer, Type = TelegramChatType.Group, Title = "Хоразм — продажи" };
        var chat = new TelegramChat { AccountId = account.Id, PeerId = PrivatePeer, Type = TelegramChatType.Private, Title = "Азиз", AccessHash = 1 };
        var agentChat = new TelegramChat { AccountId = account.Id, PeerId = AgentPeer, Type = TelegramChatType.Private, Title = "Отабек", AccessHash = 2 };
        var other = new TelegramChat { AccountId = account.Id, PeerId = OtherPeer, Type = TelegramChatType.Private, Title = "Бахтиёр", AccessHash = 3 };
        var blocked = new TelegramChat
        {
            AccountId = account.Id, PeerId = 9_004, Type = TelegramChatType.Private, Title = "Заблокировал", CanSend = false, CannotSendReason = "Пользователь заблокировал аккаунт.",
        };
        db.TelegramChats.AddRange(group, chat, agentChat, other, blocked);
        // Личный чат Азиза — его Telegram подтверждён кодом привязки к пользователю OneBase.
        db.TelegramUserPermissions.Add(new TelegramUserPermission
        {
            AccountId = account.Id, TelegramUserId = PrivatePeer, Title = "Азиз", UserId = shavkat.Id, VerifiedAt = DateTimeOffset.UtcNow, CreatedById = admin.Id,
        });
        db.TelegramReportSettings.Add(new TelegramReportSettings { AccountId = account.Id });
        await db.SaveChangesAsync();
        fixture.Telegram.Sessions.Add(account.Id);
        scope.ServiceProvider.GetRequiredService<SalesCacheSignal>().InvalidateHistory();
        return new Seeded(account.Id, admin.Id, region.Id, group.Id, chat.Id, agentChat.Id, other.Id, today);
    }

    private static ReportRecipientInput Sv(Seeded s, IReadOnlyList<Guid> chats, params string[] reports) =>
        new(TelegramReportRoles.Sv, null, null, s.RegionId, SupervisorId, null, chats, reports, true);

    private static ReportRecipientInput Tp(long agent, Guid chat, params string[] reports) =>
        new(TelegramReportRoles.Tp, null, null, null, null, agent, [chat], reports, true);

    private TelegramReportRunner Runner(IServiceProvider sp, Action? onRefresh = null)
    {
        var runner = sp.GetRequiredService<TelegramReportRunner>();
        runner.Delay = (_, _) => Task.CompletedTask;
        runner.Refresh = (_, _) =>
        {
            onRefresh?.Invoke();
            return Task.CompletedTask;
        };
        return runner;
    }

    [PostgresFact]
    public async Task Recipients_come_from_sales_structure_and_a_run_sends_once_to_every_chat()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = sp.GetRequiredService<TelegramReportService>();
        var db = sp.GetRequiredService<OneBaseDbContext>();

        // Регионы, супервайзеры и ТП — реальные данные «Продаж»; без права на продажи — регионов нет.
        var overview = await service.OverviewAsync(canUseSales: true, default);
        var khorazm = Assert.Single(overview.Regions, r => r.Id == s.RegionId);
        Assert.Contains(khorazm.Supervisors, p => p.Id == SupervisorId && p.Name == "Азиз Каримов");
        Assert.Equal(["Бахтиёр Юлдашев", "Дилшод Рахимов", "Отабек Назаров"], khorazm.Agents.Select(a => a.Name).Order());
        Assert.Equal(ReportCatalog.Jobs.Count, overview.Jobs.Count);
        Assert.All(overview.Jobs, j => Assert.False(j.Enabled)); // по умолчанию ничего не отправляется
        Assert.Equal("Азиз Каримов (OneBase)", overview.Chats.Single(c => c.Id == s.PrivateChatId).LinkedUser);
        Assert.Empty((await service.OverviewAsync(canUseSales: false, default)).Regions);

        // Проверки на сервере: права на продажи, чаты, супервайзер региона, отчёты роли, заблокированный чат.
        var input = Sv(s, [s.GroupChatId, s.PrivateChatId], "daily.evening", "no-orders.evening", "no-orders.reminder");
        await Assert.ThrowsAsync<ReportForbiddenException>(() => service.SaveRecipientAsync(null, input, canUseSales: false, s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveRecipientAsync(null, input with { ChatIds = [] }, true, s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveRecipientAsync(null, input with { SupervisorId = 61 }, true, s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveRecipientAsync(null, input with { Reports = ["no-orders.reminder"] }, true, s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveRecipientAsync(null, Tp(999, s.AgentChatId, "daily.morning"), true, s.AdminId, default));
        var blockedChat = overview.Chats.Single(c => !c.CanSend).Id;
        var blockedError = await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveRecipientAsync(null, input with { ChatIds = [blockedChat] }, true, s.AdminId, default));
        Assert.Contains("заблокировал", blockedError.Message);

        var sv = await service.SaveRecipientAsync(null, input, true, s.AdminId, default);
        Assert.Equal(("sv", "Хоразм · СВ Азиз Каримов", 3, "linked"), (sv.Role, sv.Scope, sv.Agents, sv.TelegramStatus));
        Assert.Equal(["daily.evening", "no-orders.evening"], sv.Reports); // напоминание ТП у СВ отброшено
        Assert.Null(sv.Problem);
        // Второй получатель той же области в той же группе — группа получит отчёт один раз.
        await service.SaveRecipientAsync(null, Sv(s, [s.GroupChatId], "daily.evening"), true, s.AdminId, default);
        var tp63 = await service.SaveRecipientAsync(null, Tp(63, s.AgentChatId, "no-orders.reminder", "daily.evening"), true, s.AdminId, default);
        Assert.Equal(("tp", 1, "chat"), (tp63.Role, tp63.Agents, tp63.TelegramStatus));
        await service.SaveRecipientAsync(null, Tp(61, s.OtherChatId, "no-orders.reminder"), true, s.AdminId, default);

        // Включение в 17:00 «взводит» расписания с этого момента — сразу ничего не уходит.
        fixture.Clock.Now = Utc(s.Today, 16, 30);
        var evening = await service.SaveJobAsync("daily.evening", new ReportJobInput(true, "18:00", "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        Assert.Equal(Local(s.Today, 18), evening.NextRunAt);
        await service.SaveJobAsync("no-orders.reminder", new ReportJobInput(true, "17:00", "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveJobAsync("daily.morning", new ReportJobInput(true, "8:61", null, EveryDay, null), s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveJobAsync("daily.morning", new ReportJobInput(true, "08:30", null, [], null), s.AdminId, default));
        var refreshes = 0;
        var runner = Runner(sp, () => refreshes++);
        Assert.Equal(0, await runner.TickAsync(default));

        // 17:01 — напоминание: Отабеку (нет заказов) уходит, Бахтиёру (есть заказ) — «пропущено».
        fixture.Clock.Now = Utc(s.Today, 17, 1);
        Assert.Equal(1, await runner.TickAsync(default));
        Assert.Equal([AgentPeer], fixture.Telegram.Sent.Select(m => m.Peer.PeerId));
        var skipped = await db.TelegramReportDeliveries.AsNoTracking().SingleAsync(d => d.Report == "no-orders.reminder" && d.Status == "skipped");
        Assert.Contains("есть заказы", skipped.Error);
        Assert.Equal(1, refreshes); // данные Linko обновляются один раз перед запуском

        // 18:01 — итоги дня: СВ — в группу и личный чат (без дубля от второго получателя), ТП — в свой чат. Второй круг — ничего.
        fixture.Clock.Now = Utc(s.Today, 18, 1);
        Assert.Equal(3, await runner.TickAsync(default));
        Assert.Equal(0, await runner.TickAsync(default));
        var daily = fixture.Telegram.Sent.Where(m => m.Message.Text?.Contains("Дневной план") == true).ToList();
        Assert.Equal([GroupPeer, PrivatePeer, AgentPeer], daily.Select(m => m.Peer.PeerId).Order());
        foreach (var (_, _, message) in daily)
        {
            Assert.NotEmpty(message.Files);
            Assert.All(message.Files, f => Assert.True(f.Photo && f.ContentType == "image/png"));
        }

        Assert.Contains("Отабек Назаров", daily.Single(m => m.Peer.PeerId == AgentPeer).Message.Text);
        Assert.DoesNotContain("Бахтиёр", daily.Single(m => m.Peer.PeerId == AgentPeer).Message.Text); // ТП — только свои цифры
        var deliveries = await db.TelegramReportDeliveries.AsNoTracking().Where(d => d.Report == "daily.evening").ToListAsync();
        Assert.Equal(3, deliveries.Count);
        Assert.All(deliveries, d => Assert.Equal(("sent", "schedule"), (d.Status, d.Trigger)));
        Assert.True(await db.TelegramMaterials.AnyAsync(m => m.AccountId == s.AccountId && m.PeerId == GroupPeer && m.Kind == "report" && m.HasText));

        var runs = await db.TelegramReportRuns.AsNoTracking().ToDictionaryAsync(r => r.Job);
        Assert.Equal(("done", 3, 3, 0), (runs["daily.evening"].Status, runs["daily.evening"].Planned, runs["daily.evening"].Sent, runs["daily.evening"].Failed));
        Assert.Equal(("done", 2, 1, 1), (runs["no-orders.reminder"].Status, runs["no-orders.reminder"].Planned, runs["no-orders.reminder"].Sent, runs["no-orders.reminder"].Skipped));

        // Сервер «не работал» в 13:00 (полдень включён вчера): запуск старше догона не отправляется — «пропущен» в журнале запусков.
        await service.SaveJobAsync("daily.midday", new ReportJobInput(true, "13:00", "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        await db.TelegramReportJobs.Where(j => j.Code == "daily.midday").ExecuteUpdateAsync(u => u.SetProperty(j => j.ArmedAt, Utc(s.Today.AddDays(-1), 9)));
        Assert.Equal(0, await runner.TickAsync(default));
        var missed = await db.TelegramReportRuns.AsNoTracking().SingleAsync(r => r.Job == "daily.midday");
        Assert.Equal("skipped", missed.Status);
        Assert.Contains("не работал", missed.Error);

        // История: фильтры по статусу и отчёту; запуски — с итогами.
        var history = await service.HistoryAsync(new ReportHistoryQuery(s.Today, s.Today, "no-orders", null, "skipped"), default);
        var row = Assert.Single(history.Items);
        Assert.Equal(("no-orders.reminder", "tp", false), (row.Report, row.Role, row.CanRetry));
        Assert.Contains(history.Runs, r => r.Job == "daily.midday" && r.Status == "skipped");
        Assert.Equal(4, (await service.HistoryAsync(new ReportHistoryQuery(null, null, null, s.RegionId, "sent"), default)).Total);

        var overviewAfter = await service.OverviewAsync(true, default);
        Assert.Equal(4, overviewAfter.Metrics.Sent);
        Assert.Equal(1, overviewAfter.Metrics.Skipped);
        Assert.Equal("done", overviewAfter.Jobs.Single(j => j.Code == "daily.evening").LastRun!.Status);
    }

    [PostgresFact]
    public async Task Weekly_pdf_goes_as_documents_once_with_stored_files_stage_log_and_retries()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = sp.GetRequiredService<TelegramReportService>();
        var weekly = sp.GetRequiredService<WeeklyPdfService>();
        var db = sp.GetRequiredService<OneBaseDbContext>();
        await db.TelegramWeeklyPdfSettings.ExecuteDeleteAsync();

        // Плановый PDF — по субботу последней полной недели, команды — месяца этой субботы. В первые дни месяца это ещё прошлый месяц, а заказы
        // сева («вчера», «сегодня») — уже в новом: без заказа в отчётном месяце ТП нет в команде, и тест зависел от дня запуска. Заказ каждого
        // ТП в отчётную субботу (номера из диапазона, который сев чистит) держит команду из трёх ТП в любой день.
        var through = WeeklyReportMath.ScheduledThrough(s.Today);
        var orderId = 800_000_008L;
        foreach (var rep in new long[] { 61, 62, 63 })
        {
            db.LinkoOrders.Add(new LinkoOrder
            {
                Id = orderId, CreatedAt = through.ToDateTime(new TimeOnly(11, 0)), CreatedDate = through, AcceptedAt = through.ToDateTime(new TimeOnly(11, 0)),
                AcceptedDate = through, Status = "delivered", MarketId = 1101, BranchId = 5, BranchName = "Хоразм", AgentId = rep, TotalPrice = 1_000_000, TotalWeight = 30,
            });
            db.LinkoOrderLines.Add(new LinkoOrderLine { Id = orderId, OrderId = orderId, ProductId = 100, Amount = 30, Price = 1_000_000m / 30, TotalPrice = 1_000_000, TotalWeight = 30 });
            orderId++;
        }

        await db.SaveChangesAsync();
        sp.GetRequiredService<SalesCacheSignal>().InvalidateHistory();

        // Запуск в каталоге: понедельник 09:00, выключен (по умолчанию ничего не уходит).
        var overview = await service.OverviewAsync(true, default);
        var job = Assert.Single(overview.Jobs, j => j.Code == "weekly-pdf.monday");
        Assert.Equal(("weekly-pdf", "09:00", false), (job.Report, job.Time, job.Enabled));

        // Получатели: СВ — в группу, PDF на узбекском; ТП 63 — личный чат. Неверный язык — ошибка; картинками PDF-запуск не смотрят.
        await Assert.ThrowsAsync<ReportValidationException>(() =>
            service.SaveRecipientAsync(null, Sv(s, [s.GroupChatId], "weekly-pdf.monday") with { PdfLanguage = "en" }, true, s.AdminId, default));
        var sv = await service.SaveRecipientAsync(null, Sv(s, [s.GroupChatId], "weekly-pdf.monday") with { PdfLanguage = "UZ" }, true, s.AdminId, default);
        Assert.Equal("uz", sv.PdfLanguage);
        var tp = await service.SaveRecipientAsync(null, Tp(63, s.AgentChatId, "weekly-pdf.monday"), true, s.AdminId, default);
        await Assert.ThrowsAsync<ReportValidationException>(() =>
            service.PreviewAsync(new ReportPreviewInput("weekly-pdf.monday", "sv", null, s.RegionId, SupervisorId, null, null, s.Today, null, null), true, default));

        // Формулы «Отчётов PDF»: по умолчанию — образцы; неверные — ошибка; равные значению по умолчанию хранятся пустыми.
        var pdf = overview.WeeklyPdf;
        Assert.Equal((true, true, true, 1.1m, 1.2m, 25), (pdf.RequireCompleteData, pdf.SvTpCards, pdf.IncludeMoney, pdf.Formulas.GoalAkbFactor, pdf.Formulas.GoalPromoFactor,
            pdf.Formulas.GoalPromoMin));
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveWeeklyPdfAsync(new WeeklyPdfSettingsInput(true, true, pdf.Defaults with { GoalAkbFactor = 9 }), s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveWeeklyPdfAsync(new WeeklyPdfSettingsInput(true, true, pdf.Defaults with { SleepDays = 10 }), s.AdminId, default));
        var saved = await service.SaveWeeklyPdfAsync(new WeeklyPdfSettingsInput(false, true, pdf.Defaults with { GoalAkbFactor = 1.5m }), s.AdminId, default);
        Assert.Equal((false, 1.5m), (saved.RequireCompleteData, saved.Formulas.GoalAkbFactor));
        var stored = await db.TelegramWeeklyPdfSettings.AsNoTracking().SingleAsync();
        Assert.Equal((1.5m, (decimal?)null), (stored.GoalAkbFactor, stored.GoalPromoFactor));
        Assert.Equal(1.1m, sp.GetRequiredService<WeeklyReportOptions>().GoalAkbFactor); // appsettings не меняются

        // Недельный PDF по расписанию — по субботу последней полной недели: в первые дни месяца это прошлый месяц, а ТП 62 и 63 в команде
        // только по вчерашним и сегодняшним данным — визиты и в ту субботу, иначе тест падал со 2-го по 7-е число каждого месяца.
        var saturday = WeeklyReportMath.ScheduledThrough(s.Today);
        if (saturday.Month != s.Today.Month)
        {
            db.LinkoVisits.AddRange(
                new LinkoVisit { Id = 700_009, UserId = 62, MarketId = 1103, Day = saturday, Date = saturday.ToDateTime(new TimeOnly(10, 0)), IsInPlan = true, Status = "done" },
                new LinkoVisit { Id = 700_010, UserId = 63, MarketId = 1101, Day = saturday, Date = saturday.ToDateTime(new TimeOnly(11, 0)), IsInPlan = true, Status = "done" });
            await db.SaveChangesAsync();
        }

        // Включён в 08:00 на каждый день, 09:00 — время запуска. ТП: первая попытка — сбой связи (повтор позже), СВ — сразу.
        fixture.Clock.Now = Utc(s.Today, 8);
        Assert.True((await service.SaveJobAsync("weekly-pdf.monday", new ReportJobInput(true, "09:00", "Asia/Tashkent", EveryDay, null), s.AdminId, default)).Enabled);
        fixture.Telegram.Fail = (peer, attempt) => peer.PeerId == AgentPeer && attempt == 1 ? new TelegramException("Нет связи с Telegram: IOException", TelegramErrorKind.Transient) : null;
        var runner = Runner(sp);
        fixture.Clock.Now = Utc(s.Today, 9, 1);
        Assert.Equal(1, await runner.TickAsync(default));
        var pending = await db.TelegramReportDeliveries.AsNoTracking().SingleAsync(d => d.Report == "weekly-pdf.monday" && d.SubscriptionId == tp.Id);
        Assert.Equal(("pending", 1), (pending.Status, pending.Attempts));
        fixture.Clock.Now = Utc(s.Today, 9, 20);
        Assert.Equal(1, await runner.TickAsync(default));
        Assert.Equal(0, await runner.TickAsync(default)); // второй круг и повтор не дают дубля
        fixture.Telegram.Fail = null;

        // СВ: подпись, отчёт команды и карточки ТП — документами (не картинками), на узбекском. ТП: одна карточка с подписью — только он.
        var pdfs = fixture.Telegram.Sent.Where(m => m.Message.Files.Any(f => f.ContentType == "application/pdf")).ToList();
        Assert.Equal(2, pdfs.Count);
        var group = pdfs.Single(m => m.Peer.PeerId == GroupPeer).Message;
        Assert.Equal(2, group.Files.Count);
        Assert.All(group.Files, f => Assert.Equal(("%PDF", false), (System.Text.Encoding.ASCII.GetString(f.Content, 0, 4), f.Photo)));
        Assert.Contains("Hafta", group.Text);
        Assert.Contains(group.Files, f => f.FileName.StartsWith("weekly-cards-", StringComparison.Ordinal));
        var agent = pdfs.Single(m => m.Peer.PeerId == AgentPeer).Message;
        Assert.Equal("weekly-cards-Отабек-Назаров", Assert.Single(agent.Files).FileName[..27]);
        Assert.Contains("Отабек Назаров", agent.Text);
        Assert.DoesNotContain("Бахтиёр", agent.Text);
        Assert.DoesNotContain("Дилшод", agent.Text);

        // Журнал: отправлено, этап «sent», лог по шагам, файлы в хранилище — скачиваются; запуск — «выполнен».
        var rows = await db.TelegramReportDeliveries.AsNoTracking().Where(d => d.Report == "weekly-pdf.monday").ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, d => Assert.Equal(("sent", WeeklyPdfService.StageSent), (d.Status, d.Stage)));
        var svRow = rows.Single(d => d.SubscriptionId == sv.Id);
        Assert.Contains("Сбор данных", svRow.Log);
        Assert.Contains("карточки ТП", svRow.Log);
        Assert.Contains("Отправлено", svRow.Log);
        Assert.Equal(2, WeeklyPdfService.FilesOf(svRow).Count);
        Assert.Equal(svRow.Pages, WeeklyPdfService.FilesOf(svRow).Sum(f => f.Pages));
        var (cards, cardsName) = await weekly.DownloadAsync(svRow.Id, 1, default);
        Assert.Equal(("%PDF", true), (System.Text.Encoding.ASCII.GetString(cards, 0, 4), cardsName.StartsWith("weekly-cards-", StringComparison.Ordinal)));
        Assert.Equal(6, WeeklyPdfService.Pages(cards)); // три ТП региона × 2 страницы
        Assert.Contains(rows.Single(d => d.SubscriptionId == tp.Id).Log!.Split('\n'), l => l.Contains("Отправлено"));
        Assert.Equal("done", (await db.TelegramReportRuns.AsNoTracking().SingleAsync(r => r.Job == "weekly-pdf.monday")).Status);

        // История: файлы и лог видны; «сформировать заново» — новые файлы без отправки.
        var history = await service.HistoryAsync(new ReportHistoryQuery(null, null, "weekly-pdf", null, null), default);
        Assert.Equal(2, history.Items.Single(i => i.Id == svRow.Id).Files!.Count);
        var sentBefore = fixture.Telegram.Sent.Count;
        Assert.Equal(2, (await weekly.RebuildAsync(svRow.Id, default)).Count);
        Assert.Equal(sentBefore, fixture.Telegram.Sent.Count);
        Assert.Contains("Сформировать заново", (await db.TelegramReportDeliveries.AsNoTracking().SingleAsync(d => d.Id == svRow.Id)).Log);

        // «Только при полных данных»: заказов Linko нет — ручная отправка «пропущена» с причиной; тест в чат уходит с пометкой.
        await service.SaveWeeklyPdfAsync(new WeeklyPdfSettingsInput(true, true, pdf.Defaults), s.AdminId, default);
        await db.LinkoSyncStates.Where(x => x.Entity == "orders").ExecuteDeleteAsync();
        var manual = Assert.Single(await service.SendNowAsync(tp.Id, new ReportSendInput("weekly-pdf.monday", true), true, s.AdminId, default));
        Assert.Equal("skipped", manual.Status);
        Assert.Contains("неполные", manual.Error);
        var test = await service.WeeklyTestAsync(new WeeklyPdfTestInput("tp", null, null, 61, null, "ru", s.PrivateChatId), true, s.AdminId, default);
        Assert.Equal("sent", test.Status);
        var testMessage = fixture.Telegram.Sent[^1].Message;
        Assert.StartsWith("ТЕСТОВАЯ ОТПРАВКА", testMessage.Text);
        Assert.Contains("неполные", testMessage.Text);
        await db.TelegramWeeklyPdfSettings.ExecuteDeleteAsync();
    }

    [PostgresFact]
    public async Task Test_goes_only_to_the_selected_chat_and_uncertain_or_failed_sends_are_retried_explicitly()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = sp.GetRequiredService<TelegramReportService>();
        var db = sp.GetRequiredService<OneBaseDbContext>();
        fixture.Clock.Now = Utc(s.Today, 13, 5);

        var recipient = await service.SaveRecipientAsync(null, Sv(s, [s.GroupChatId, s.PrivateChatId], "daily.midday", "promo.midday"), true, s.AdminId, default);

        // Предпросмотр и тест — реальные данные, только с правом на продажи; тест — только в выбранный чат.
        var target = new ReportPreviewInput("daily.midday", null, null, null, null, null, recipient.Id, null, null, null);
        await Assert.ThrowsAsync<ReportForbiddenException>(() => service.PreviewAsync(target, false, default));
        var preview = await service.PreviewAsync(target, true, default);
        Assert.NotEmpty(preview.Pages);
        Assert.StartsWith("data:image/png;base64,", preview.Pages[0]);
        Assert.Equal("Хоразм · СВ Азиз Каримов", preview.Scope);
        // Акции — как на странице «Акции»: строка со скидкой без акции каталога — «Ручная скидка».
        var engine = sp.GetRequiredService<ReportEngine>();
        var promo = await engine.BuildAsync("promo.midday", new ReportScope("sv", RegionId: s.RegionId, SupervisorId: SupervisorId), s.Today, Local(s.Today, 13, 5), "ru", 30, default);
        Assert.Contains("Ручная скидка", promo.Plain());
        await Assert.ThrowsAsync<ReportValidationException>(() => service.PreviewAsync(target with { Job = "no-orders.reminder" }, true, default));

        var test = await service.TestAsync(new ReportTestInput(target, s.OtherChatId), true, s.AdminId, default);
        Assert.Equal("sent", test.Status);
        Assert.Equal([OtherPeer], fixture.Telegram.Sent.Select(m => m.Peer.PeerId));
        var testRow = await db.TelegramReportDeliveries.AsNoTracking().SingleAsync(d => d.Id == test.DeliveryId);
        Assert.Equal(("test", "daily.midday"), (testRow.Trigger, testRow.Report));

        // «Отправить сейчас» — во все чаты получателя; второй раз за день — только явно.
        var first = await service.SendNowAsync(recipient.Id, new ReportSendInput("daily.midday", false), true, s.AdminId, default);
        Assert.Equal(["sent", "sent"], first.Select(r => r.Status));
        await Assert.ThrowsAsync<ReportConflictException>(() => service.SendNowAsync(recipient.Id, new ReportSendInput("daily.midday", false), true, s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SendNowAsync(recipient.Id, new ReportSendInput("no-orders.reminder", false), true, s.AdminId, default));

        // Тайм-аут посреди отправки: «неизвестно, дошёл ли» — автоповтора нет; повтор — только после подтверждения.
        fixture.Telegram.Fail = (peer, _) => peer.PeerId == GroupPeer ? new TelegramException("Telegram не ответил за 180 с — попробуйте ещё раз.", TelegramErrorKind.Transient) : null;
        var uncertain = await service.SendNowAsync(recipient.Id, new ReportSendInput("promo.midday", false), true, s.AdminId, default);
        var unknown = Assert.Single(uncertain, r => r.Status == "unknown");
        Assert.Single(uncertain, r => r.Status == "sent");
        var runner = Runner(sp);
        fixture.Clock.Now = Utc(s.Today, 13, 30);
        Assert.Equal(0, await runner.SendPendingAsync(default));
        fixture.Telegram.Fail = null;
        await Assert.ThrowsAsync<ReportConflictException>(() => service.RetryAsync(unknown.DeliveryId, force: false, true, s.AdminId, default));
        Assert.Equal("sent", (await service.RetryAsync(unknown.DeliveryId, force: true, true, s.AdminId, default)).Status);
        await Assert.ThrowsAsync<ReportValidationException>(() => service.RetryAsync(unknown.DeliveryId, force: true, true, s.AdminId, default)); // уже доставлен

        // Получатель недоступен — «ошибка» с причиной; повтор после устранения.
        fixture.Telegram.Fail = (peer, _) => peer.PeerId == PrivatePeer ? new TelegramException("USER_IS_BLOCKED", TelegramErrorKind.Permanent) : null;
        var blocked = await service.SendNowAsync(recipient.Id, new ReportSendInput("promo.midday", true), true, s.AdminId, default);
        var failed = Assert.Single(blocked, r => r.Status == "failed");
        Assert.Contains("Получатель недоступен", failed.Error);
        fixture.Telegram.Fail = null;
        Assert.Equal("sent", (await service.RetryAsync(failed.DeliveryId, force: false, true, s.AdminId, default)).Status);

        // Временная ошибка сети — строка ждёт и уходит повтором очереди.
        var failOnce = true;
        fixture.Telegram.Fail = (_, _) =>
        {
            if (!failOnce)
            {
                return null;
            }

            failOnce = false;
            return new TelegramException("Нет связи с Telegram: IOException", TelegramErrorKind.Transient);
        };
        var again = await service.SendNowAsync(recipient.Id, new ReportSendInput("daily.midday", true), true, s.AdminId, default);
        var pending = Assert.Single(again, r => r.Status == "pending");
        fixture.Clock.Now = pending.NextAttemptAt!.Value.AddSeconds(1);
        Assert.Equal(1, await runner.SendPendingAsync(default));
        var retried = await db.TelegramReportDeliveries.AsNoTracking().SingleAsync(d => d.Id == pending.DeliveryId);
        Assert.Equal(("sent", 2), (retried.Status, retried.Attempts));

        var history = await service.HistoryAsync(new ReportHistoryQuery(null, null, "daily.midday", null, null), default);
        Assert.Contains(history.Items, i => i.Trigger == "test" && !i.CanRetry);
        Assert.Equal("Администратор отчётов", history.Items.First(i => i.Trigger == "manual").By);
        Assert.All(history.Items, i => Assert.Equal("daily.midday", i.Report));

        // Удалённый получатель: строки в очереди не уходят — «пропущено».
        fixture.Telegram.Fail = (_, _) => new TelegramException("Нет связи с Telegram: IOException", TelegramErrorKind.Transient);
        var queued = await service.SendNowAsync(recipient.Id, new ReportSendInput("promo.midday", true), true, s.AdminId, default);
        fixture.Telegram.Fail = null;
        await service.DeleteRecipientAsync(recipient.Id, s.AdminId, default);
        fixture.Clock.Now = queued.Max(q => q.NextAttemptAt!.Value).AddSeconds(1);
        Assert.Equal(0, await runner.SendPendingAsync(default));
        Assert.All(await db.TelegramReportDeliveries.AsNoTracking().Where(d => queued.Select(q => q.DeliveryId).Contains(d.Id)).ToListAsync(),
            d => Assert.Equal(("skipped", "Получатель удалён."), (d.Status, d.Error)));
        fixture.Clock.Now = null;
    }

    [PostgresFact]
    public async Task Two_morning_runs_at_the_same_time_go_out_to_every_role_and_fresh_orders_count_as_the_fact()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = sp.GetRequiredService<TelegramReportService>();
        var db = sp.GetRequiredService<OneBaseDbContext>();
        string[] reports = ["daily.morning", "no-purchase.morning", "daily.evening"];

        // Три роли: РМ (вся страна) — в личный чат, СВ — в группу и личный чат, ТП — в свой чат; у всех оба утренних отчёта и итог дня.
        await service.SaveRecipientAsync(null, new ReportRecipientInput(TelegramReportRoles.Rm, null, null, null, null, null, [s.OtherChatId], reports, true), true, s.AdminId, default);
        await service.SaveRecipientAsync(null, Sv(s, [s.GroupChatId, s.PrivateChatId], reports), true, s.AdminId, default);
        await service.SaveRecipientAsync(null, Tp(63, s.AgentChatId, reports), true, s.AdminId, default);

        // Включены в 8:00 — в 8:30 наступают два запуска сразу; оба уходят в каждый чат, друг другу не мешая.
        fixture.Clock.Now = Utc(s.Today, 8);
        await service.SaveJobAsync("daily.morning", new ReportJobInput(true, "08:30", "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        await service.SaveJobAsync("no-purchase.morning", new ReportJobInput(true, "08:30", "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        await service.SaveJobAsync("daily.evening", new ReportJobInput(true, "18:00", "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        var runner = Runner(sp);
        Assert.Equal(0, await runner.TickAsync(default));

        fixture.Clock.Now = Utc(s.Today, 8, 31);
        Assert.Equal(8, await runner.TickAsync(default)); // 4 чата × 2 отчёта
        Assert.Equal(0, await runner.TickAsync(default));
        var runs = await db.TelegramReportRuns.AsNoTracking().ToDictionaryAsync(r => r.Job);
        Assert.Equal(("done", 4, 4, 0, 0), (runs["daily.morning"].Status, runs["daily.morning"].Planned, runs["daily.morning"].Sent, runs["daily.morning"].Failed, runs["daily.morning"].Skipped));
        Assert.Equal(("done", 4, 4, 0, 0), (runs["no-purchase.morning"].Status, runs["no-purchase.morning"].Planned, runs["no-purchase.morning"].Sent,
            runs["no-purchase.morning"].Failed, runs["no-purchase.morning"].Skipped));
        Assert.Equal(2, fixture.Telegram.Sent.Count(m => m.Peer.PeerId == GroupPeer)); // в группу — и «Дневной план», и «Клиенты без закупа»
        Assert.All(fixture.Telegram.Sent, m => Assert.NotEmpty(m.Message.Files));
        Assert.Equal(4, fixture.Telegram.Sent.Count(m => m.Message.Text?.Contains("Дневной план") == true));
        Assert.Equal(4, fixture.Telegram.Sent.Count(m => m.Message.Text?.Contains("Клиенты без закупа") == true));
        Assert.Contains(fixture.Telegram.Sent, m => m.Peer.PeerId == OtherPeer && m.Message.Text?.Contains("Вся страна") == true);

        // Итог дня: заказы, ещё не отгруженные со склада (not_delivered), — это и есть взятое за день; отменённый не считается.
        fixture.Clock.Now = Utc(s.Today, 18, 2);
        Assert.Equal(4, await runner.TickAsync(default));
        var evening = fixture.Telegram.Sent.Single(m => m.Peer.PeerId == GroupPeer && m.Message.Text?.Contains("Итог дня") == true).Message.Text!;
        Assert.Contains("40 000 000", evening); // 25 + 15 млн, без отменённых 9 млн
        Assert.Contains("заказов 2,", evening);
        Assert.DoesNotContain("проверьте обновление заказов", evening);
        var deliveries = await db.TelegramReportDeliveries.AsNoTracking().Where(d => d.Trigger == "schedule").ToListAsync();
        Assert.Equal(12, deliveries.Count);
        Assert.All(deliveries, d => Assert.Equal("sent", d.Status));
        fixture.Clock.Now = null;
    }

    /// <summary>
    /// Дневной план ТП («ТП без заказов»): утренняя задача фиксирует его на бизнес-дату, повтор дубля не создаёт, отчёт 13:00 берёт
    /// сохранённое значение, новый факт после расчёта план не меняет; пересчёт администратора — с причиной и историей; праздник — «—»;
    /// план, появившийся в Linko позже, учитывается с пометкой.
    /// </summary>
    [PostgresFact]
    public async Task Daily_plan_is_fixed_in_the_morning_reused_later_not_duplicated_and_recalculated_with_history()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        var plans = sp.GetRequiredService<DailyPlanService>();
        var service = sp.GetRequiredService<TelegramReportService>();
        var engine = sp.GetRequiredService<ReportEngine>();
        await db.TelegramReportDailyPlans.ExecuteDeleteAsync();
        await db.SalesHolidays.ExecuteDeleteAsync();

        // Бизнес-дата — первый рабочий день месяца с сегодняшнего (воскресенье не подходит: план дня не считается).
        var monthStart = new DateOnly(s.Today.Year, s.Today.Month, 1);
        var day = s.Today;
        while (day.DayOfWeek == DayOfWeek.Sunday && day.Month == s.Today.Month)
        {
            day = day.AddDays(1);
        }

        fixture.Clock.Now = Utc(day, 8, 5);
        var holidays = new Dictionary<DateOnly, string>();

        // Утро: планы всем ТП оргструктуры; повтор ничего не добавляет и дубля не создаёт.
        Assert.True(await plans.PrepareAsync(day, default) >= 3);
        Assert.Equal(0, await plans.PrepareAsync(day, default));
        var first = await db.TelegramReportDailyPlans.AsNoTracking().SingleAsync(p => p.LinkoUserId == 61 && p.Date == day && p.SupersededAt == null);
        Assert.Equal(("morning", DailyPlanMath.Ok, 780_000_000m), (first.Trigger, first.Status, first.MonthPlanSum));
        Assert.Equal(DailyPlanMath.WorkDaysLeft(day, holidays), first.WorkDaysLeft);
        Assert.Equal(first.RemainingSum!.Value / first.WorkDaysLeft, first.DailyPlanSum);
        Assert.Equal(first.MonthPlanSum - first.FactBeforeSum, first.RemainingSum);

        // Факт по вчера вырос после утреннего расчёта — план дня остаётся прежним (и в отчёте 13:00 — он же).
        var late = day.AddDays(-1);
        db.LinkoOrders.Add(new LinkoOrder
        {
            Id = 800_000_099, CreatedAt = late.ToDateTime(new TimeOnly(15, 0)), CreatedDate = late, AcceptedAt = late.ToDateTime(new TimeOnly(16, 0)), AcceptedDate = late,
            Status = "delivered", MarketId = 1101, BranchId = 5, BranchName = "Хоразм", AgentId = 61, TotalPrice = 5_000_000, TotalWeight = 100,
        });
        db.LinkoOrderLines.Add(new LinkoOrderLine { Id = 800_000_099, OrderId = 800_000_099, ProductId = 100, Amount = 100, Price = 50_000, TotalPrice = 5_000_000, TotalWeight = 100 });
        await db.SaveChangesAsync();
        // Заказ пришёл очередной загрузкой Linko — отметка загрузки сейчас: в идущем месяце приёмка позже загрузки ещё не продажа (иначе в
        // воскресенье, когда бизнес-дата — понедельник, «вчерашние» 16:00 оказались бы позже утренней загрузки 07:55 сева).
        await db.LinkoSyncStates.Where(x => x.Entity == "orders").ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSuccessAt, Utc(day, 8, 5)));
        sp.GetRequiredService<SalesCacheSignal>().Invalidate();
        var again = await plans.EnsureAsync([61], day, DailyPlanService.Report, default);
        Assert.Equal(first.DailyPlanSum, again[61].DailyPlan);
        Assert.Equal(1, await db.TelegramReportDailyPlans.CountAsync(p => p.LinkoUserId == 61 && p.Date == day && p.SupersededAt == null));

        fixture.Clock.Now = Utc(day, 13, 4);
        var midday = await engine.BuildAsync("no-orders.midday", new ReportScope("sv", RegionId: s.RegionId, SupervisorId: SupervisorId), day, Local(day, 13, 4), "ru", 30, default);
        var row = midday.Tables[0].Rows.Single(r => r[1].Text == "Бахтиёр Юлдашев");
        Assert.Equal(ReportFormat.Number(first.DailyPlanSum), row[2].Text);
        // Факт к 13:00 — взятые заказы ТП за бизнес-дату до 13:00 (без отменённых); бизнес-дата может отличаться от дня сева, поэтому — из базы.
        var noon = day.ToDateTime(new TimeOnly(13, 0));
        var fact13 = await db.LinkoOrders.AsNoTracking().Where(o => o.AgentId == 61 && o.CreatedDate == day && o.Status != "cancelled" && o.CreatedAt < noon).SumAsync(o => o.TotalPrice);
        Assert.Equal(ReportFormat.Percent(fact13 / first.DailyPlanSum!.Value), row[5].Text);
        var total = midday.Tables[0].Total!;
        Assert.DoesNotContain("NaN", total[5].Text);

        // Пересчёт администратором: без причины — отказ; с причиной — прежняя строка в истории, новая с выросшим фактом и причиной.
        await Assert.ThrowsAsync<ReportValidationException>(() => service.RecalculateDailyPlansAsync(new DailyPlanRecalcInput(day, 61, " "), true, s.AdminId, default));
        var view = await service.RecalculateDailyPlansAsync(new DailyPlanRecalcInput(day, 61, "Догрузили вчерашние заказы"), true, s.AdminId, default);
        var current = view.Items.Single(p => p.AgentId == 61);
        Assert.Equal(("admin", "Догрузили вчерашние заказы", "Администратор отчётов"), (current.Trigger, current.Reason, current.By));
        Assert.Equal(first.FactBeforeSum + (late >= monthStart ? 5_000_000m : 0m), current.FactBeforeSum);
        Assert.Single(view.History, p => p.AgentId == 61 && p.SupersededAt != null && p.Trigger == "morning");
        Assert.Equal(1, await db.TelegramReportDailyPlans.CountAsync(p => p.LinkoUserId == 61 && p.Date == day && p.SupersededAt == null));

        // Праздник из справочника: воскресенье в него не добавить, повтор даты — конфликт; в праздник план дня — «—».
        await Assert.ThrowsAsync<ReportValidationException>(() => service.AddHolidayAsync(new HolidayInput(new DateOnly(2026, 10, 25), "Воскресенье"), s.AdminId, default));
        var holiday = await service.AddHolidayAsync(new HolidayInput(day, "Проверочный праздник"), s.AdminId, default);
        await Assert.ThrowsAsync<ReportConflictException>(() => service.AddHolidayAsync(new HolidayInput(day, "Ещё раз"), s.AdminId, default));
        Assert.Contains(await service.HolidaysAsync(day.Year, default), h => h.Id == holiday.Id);
        var offDay = await service.RecalculateDailyPlansAsync(new DailyPlanRecalcInput(day, null, "Праздник"), true, s.AdminId, default);
        Assert.False(offDay.WorkingDay);
        Assert.All(offDay.Items.Where(p => p.MonthPlanSum > 0), p => Assert.Equal(DailyPlanMath.DayOff, p.Status));
        var report = await engine.BuildAsync("no-orders.midday", new ReportScope("sv", RegionId: s.RegionId, SupervisorId: SupervisorId), day, Local(day, 13, 4), "ru", 30, default);
        Assert.All(report.Tables[0].Rows, r => Assert.Equal("—", r[2].Text));
        Assert.Contains(report.Notes, n => n.Contains("праздник"));
        await service.DeleteHolidayAsync(holiday.Id, s.AdminId, default);
        await service.RecalculateDailyPlansAsync(new DailyPlanRecalcInput(day, null, "Праздник снят"), true, s.AdminId, default);

        // ТП без плана месяца — «нет плана» (не ноль); план появился в Linko — новая строка с пометкой, прежняя в истории.
        await db.LinkoUsers.Where(u => u.Id == 69).ExecuteDeleteAsync();
        await db.SalesStaffPlans.Where(p => p.LinkoUserId == 69).ExecuteDeleteAsync();
        db.LinkoUsers.Add(new LinkoUser { Id = 69, FirstName = "Без", SecondName = "Плана", IsActive = true, JobName = "Агент" });
        await db.SaveChangesAsync();
        var noPlan = await plans.EnsureAsync([69], day, DailyPlanService.Report, default);
        Assert.Equal(DailyPlanMath.NoPlan, noPlan[69].Status);
        db.SalesStaffPlans.Add(new SalesStaffPlan
        {
            Year = day.Year, Month = day.Month, LinkoUserId = 69, IndicatorId = 9_069, IndicatorName = "Выручка", PlanType = StaffPlanTypes.SalesSum, PlanAmount = 100_000_000m,
            LoadedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        var appeared = await plans.EnsureAsync([69], day, DailyPlanService.Report, default);
        Assert.Equal((DailyPlanMath.Ok, 100_000_000m), (appeared[69].Status, appeared[69].MonthPlan));
        var rows69 = await db.TelegramReportDailyPlans.AsNoTracking().Where(p => p.LinkoUserId == 69 && p.Date == day).ToListAsync();
        Assert.Equal(["plan-appeared"], rows69.Where(p => p.SupersededAt == null).Select(p => p.Trigger));
        Assert.Single(rows69, p => p.SupersededAt != null && p.Status == DailyPlanMath.NoPlan);

        // Прошлый день: считается на лету, в базу не пишется.
        var past = day.AddDays(-7);
        await plans.EnsureAsync([61], past, DailyPlanService.Report, default);
        Assert.False(await db.TelegramReportDailyPlans.AnyAsync(p => p.Date == past));
        fixture.Clock.Now = null;
    }

    [PostgresFact]
    public async Task Rm_sees_regions_of_the_country_and_reports_render_for_every_role()
    {
        try
        {
            await RmSeesRegionsAsync();
        }
        finally
        {
            await CleanIncentiveAsync();
        }
    }

    private async Task RmSeesRegionsAsync()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<TelegramReportService>();
        // Накопительная акция идёт — её запуски тоже рисуются для каждой роли.
        var seeded = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await SeedIncentiveAsync(seeded, s.Today, enabled: true, IncentiveStaleData.Stamp);
        await WithNovemberPromosAsync(seeded, s.Today); // карточки руководителей (команда, зона, сводка) — только при акциях ноября
        fixture.Clock.Now = Utc(s.Today, 18, 5);
        var output = Environment.GetEnvironmentVariable("ONEBASE_REPORT_PNG"); // папка для просмотра картинок; в CI не задана

        foreach (var job in ReportCatalog.Jobs.Where(j => j.Report != ReportType.WeeklyPdf))
        {
            foreach (var (role, region, agent) in new[] { ("rm", (Guid?)null, (long?)null), ("sv", s.RegionId, null), ("tp", null, 61L) })
            {
                if (!job.Roles.Contains(role))
                {
                    continue;
                }

                var preview = await service.PreviewAsync(
                    new ReportPreviewInput(job.Code, role, null, region, role == "sv" ? SupervisorId : null, agent, null, s.Today, job.Time.ToString("HH:mm"), null), true, default);
                // С акциями ноября прежней сводки команды нет: РМ со «сводкой регионов» в дневных, недельной и месячной ничего не получает, СВ —
                // только копии карточек ТП в 08:30 и 18:00; запуск для них — «пропущено» с причиной.
                if (job.Report == ReportType.Incentive && !IncentiveSlot.IsManagers(job.Slot) && job.Slot != IncentiveSlot.Rating
                    && (role == "rm" || (role == "sv" && job.Slot is not (IncentiveSlot.Morning or IncentiveSlot.Evening))))
                {
                    Assert.False(preview.Applies);
                    Assert.Contains("прежняя сводка команды не отправляется", preview.SkipReason);
                    continue;
                }

                Assert.NotEmpty(preview.Pages);
                if (!string.IsNullOrEmpty(output))
                {
                    Directory.CreateDirectory(output);
                    for (var i = 0; i < preview.Pages.Count; i++)
                    {
                        await File.WriteAllBytesAsync(Path.Combine(output, $"{job.Code}-{role}-{i + 1}.png"), Convert.FromBase64String(preview.Pages[i].Split(',')[1]));
                    }
                }
            }
        }

        var rm = await service.PreviewAsync(new ReportPreviewInput("daily.evening", "rm", null, null, null, null, null, s.Today, null, null), true, default);
        Assert.Equal("Вся страна", rm.Scope);
        var engine = scope.ServiceProvider.GetRequiredService<ReportEngine>();
        var country = await engine.BuildAsync("daily.evening", new ReportScope("rm"), s.Today, Local(s.Today, 18, 5), "ru", 30, default);
        Assert.Contains("Хоразм", country.Plain());
        Assert.Contains("40 000 000", country.Plain()); // 25 + 15 млн сегодня

        // Без закупа 30+ дней: «Бахор» (40 дней), тестовая точка не считается.
        var silent = await engine.BuildAsync("no-purchase.morning", new ReportScope("tp", AgentId: 61), s.Today, Local(s.Today, 8, 30), "ru", 30, default);
        Assert.Contains("Супермаркет «Бахор»", silent.Plain());
        Assert.DoesNotContain("Тест магазин", silent.Plain());
        Assert.DoesNotContain("Магазин «Нур»", silent.Plain()); // покупал вчера
        fixture.Clock.Now = null;
    }

    // ---------- Накопительная акция (9) ----------

    /// <summary>
    /// Акция теста вокруг сегодняшнего дня (другие выключены) и Twizos в заказах ТП Хоразма: у 61 — 50 кг доставлено и 3,64 кг заказа сегодня в
    /// точке маршрута 1101, у 62 — 30 кг.
    /// </summary>
    private static async Task SeedIncentiveAsync(OneBaseDbContext db, DateOnly today, bool enabled, string stale)
    {
        await db.IncentivePrograms.ExecuteUpdateAsync(u => u.SetProperty(p => p.Enabled, false));
        if (!await db.LinkoProductTypes.AnyAsync(t => t.Id == 22))
        {
            db.LinkoProductTypes.Add(new LinkoProductType { Id = 22, Name = "Снек" });
        }

        if (!await db.LinkoProductTypes.AnyAsync(t => t.Id == 26))
        {
            db.LinkoProductTypes.Add(new LinkoProductType { Id = 26, Name = "Снек 140 г", ParentId = 22 });
        }

        if (!await db.LinkoProducts.AnyAsync(p => p.Id == 9_710_001))
        {
            db.LinkoProducts.Add(new LinkoProduct { Id = 9_710_001, Name = "Twizos Kabob 140 г", Code = "604", TypeId = 26 });
        }

        long[] ids = [800_200_001, 800_200_002, 800_200_003];
        await db.LinkoOrderLines.Where(l => ids.Contains(l.OrderId)).ExecuteDeleteAsync();
        await db.LinkoOrders.Where(o => ids.Contains(o.Id)).ExecuteDeleteAsync();
        LinkoOrder Order(long id, long agent, DateOnly created, DateOnly? accepted, string status, decimal kg) => new()
        {
            Id = id, AgentId = agent, MarketId = 1101, Status = status, CreatedDate = created, CreatedAt = created.ToDateTime(new TimeOnly(10, 0)), AcceptedDate = accepted,
            AcceptedAt = accepted?.ToDateTime(new TimeOnly(12, 0)), BranchId = 5, BranchName = "Хоразм", TotalWeight = kg,
            Lines = [new LinkoOrderLine { Id = id, ProductId = 9_710_001, Amount = 1, TotalWeight = kg }],
        };
        db.LinkoOrders.AddRange(
            Order(800_200_001, 61, today.AddDays(-4), today.AddDays(-3), "delivered", 50),
            Order(800_200_002, 62, today.AddDays(-4), today.AddDays(-3), "delivered", 30),
            Order(800_200_003, 61, today, null, "not_delivered", 3.64m));
        var s = IncentiveTests.Twizos();
        db.IncentivePrograms.Add(new IncentiveProgram
        {
            Code = $"test-{Guid.NewGuid():N}"[..20], Name = s.Name, Product = s.Product, ProductTypeIds = [22], StartDate = today.AddDays(-40), EndDate = today.AddDays(40),
            TiersJson = System.Text.Json.JsonSerializer.Serialize(s.Tiers, IncentiveSettings.Json), MonthsJson = "[]",
            StoreSetsJson = System.Text.Json.JsonSerializer.Serialize(s.StoreSets, IncentiveSettings.Json), Enabled = enabled, StaleData = stale,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Акции ноября у акции теста вокруг сегодняшнего дня: наборы без 200 г, Yamelly, TW-01 (порог розницы 6 кг), без YM-03.</summary>
    private static async Task WithNovemberPromosAsync(OneBaseDbContext db, DateOnly today)
    {
        var november = IncentivePromos.November2026;
        var promos = november with
        {
            Yamelly = november.Yamelly! with { Start = today.AddDays(-5), End = today.AddDays(20) },
            Best = november.Best! with { Start = today.AddDays(-5), End = today.AddDays(20) },
            Territory = null,
        };
        await db.IncentivePrograms.Where(p => p.Code.StartsWith("test-")).ExecuteUpdateAsync(u => u
            .SetProperty(p => p.PromosJson, promos.ToJson())
            .SetProperty(p => p.StoreSetsJson, System.Text.Json.JsonSerializer.Serialize(IncentivePromos.NovemberSets, IncentiveSettings.Json)));
    }

    /// <summary>Убрать данные акции теста: заказы с Twizos не должны попасть в факт других отчётов этой базы.</summary>
    private async Task CleanIncentiveAsync()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        long[] ids = [800_200_001, 800_200_002, 800_200_003];
        await db.LinkoOrderLines.Where(l => ids.Contains(l.OrderId)).ExecuteDeleteAsync();
        await db.LinkoOrders.Where(o => ids.Contains(o.Id)).ExecuteDeleteAsync();
        await db.IncentivePrograms.Where(p => p.Code.StartsWith("test-") || p.Code == "twizos-2027q1").ExecuteDeleteAsync(); // цели магазинов — каскадом
        await db.IncentivePrograms.ExecuteUpdateAsync(u => u.SetProperty(p => p.Enabled, false));
        await db.TelegramReportSubscriptions.ExecuteDeleteAsync();
        await db.TelegramReportJobs.ExecuteDeleteAsync();
        fixture.Clock.Now = null;
    }

    [PostgresFact]
    public async Task Incentive_cards_go_after_battle_to_agent_supervisor_and_channel_once()
    {
        try
        {
            await IncentiveCardsGoAfterBattleAsync();
        }
        finally
        {
            await CleanIncentiveAsync();
        }
    }

    private async Task IncentiveCardsGoAfterBattleAsync()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = sp.GetRequiredService<TelegramReportService>();
        var db = sp.GetRequiredService<OneBaseDbContext>();
        await SeedIncentiveAsync(db, s.Today, enabled: true, IncentiveStaleData.Stamp);

        // ТП — своя карточка (рейтинг ему не положен); СВ — сводка и копии в группу и рейтинг региона; канал — получатель «РМ · вся страна».
        var tp = await service.SaveRecipientAsync(null, Tp(61, s.OtherChatId, "battle.evening", "incentive.evening", "incentive.rating"), true, s.AdminId, default);
        Assert.Equal(["battle.evening", "incentive.evening"], tp.Reports);
        await service.SaveRecipientAsync(null, Sv(s, [s.GroupChatId], "incentive.evening", "incentive.rating"), true, s.AdminId, default);
        await service.SaveRecipientAsync(null, new ReportRecipientInput(TelegramReportRoles.Rm, "Канал Candy Gold | Agent", null, null, null, null, [s.PrivateChatId],
            ["incentive.rating"], true), true, s.AdminId, default);

        fixture.Clock.Now = Utc(s.Today, 16, 30);
        foreach (var (code, time) in new[] { ("battle.evening", "18:00"), ("incentive.evening", "18:00"), ("incentive.rating", "18:30") })
        {
            await service.SaveJobAsync(code, new ReportJobInput(true, time, "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        }

        var runner = Runner(sp);
        fixture.Clock.Now = Utc(s.Today, 18, 1);
        await runner.TickAsync(default);

        // 18:00: «Поле боя» и акция в одно время — строки «Поля боя» поставлены (и уходят) раньше.
        var rows = await db.TelegramReportDeliveries.AsNoTracking().Where(d => d.Period == s.Today && d.Trigger == "schedule").OrderBy(d => d.CreatedAt).ToListAsync();
        Assert.Equal(["battle.evening", "incentive.evening"], rows.Where(r => r.ChatId == s.OtherChatId).Select(r => r.Report));
        Assert.True(rows.Where(r => r.Report == "battle.evening").Max(r => r.CreatedAt) <= rows.Where(r => r.Report == "incentive.evening").Min(r => r.CreatedAt));

        var cards = fixture.Telegram.Sent.Where(m => m.Message.Text?.StartsWith("9. Накопительная акция") == true).ToList();
        var mine = Assert.Single(cards, m => m.Peer.PeerId == OtherPeer);
        var photo = Assert.Single(mine.Message.Files);
        Assert.True(photo.Photo && photo.ContentType == "image/png");
        Assert.Contains("Бахтиёр Юлдашев", mine.Message.Text);
        Assert.Contains("Накоплено 53,6 кг. До планшета", mine.Message.Text); // 50 доставлено + 3,64 заказа сегодня
        Assert.DoesNotContain("Дилшод", mine.Message.Text); // ТП — только свои цифры
        var group = Assert.Single(cards, m => m.Peer.PeerId == GroupPeer);
        Assert.Equal(2, group.Message.Files.Count); // сводка команды + копия карточки ТП 61 (подписан на акцию)
        Assert.Contains("3 ТП: накоплено 83,6 кг", group.Message.Text);
        var targets = await db.IncentiveRouteTargets.AsNoTracking().Where(t => t.AgentId == 61 && t.Date == s.Today).ToListAsync();
        Assert.Contains(targets, t => t.MarketId == 1101);

        // 18:30 — рейтинг: СВ — регион, канал — вся акция. Второй круг ничего не шлёт.
        fixture.Clock.Now = Utc(s.Today, 18, 31);
        await runner.TickAsync(default);
        var ratings = fixture.Telegram.Sent.Where(m => m.Message.Text?.Contains("Рейтинг акции Twizos") == true).ToList();
        Assert.Equal([GroupPeer, PrivatePeer], ratings.Select(m => m.Peer.PeerId).Order());
        Assert.Contains("1 — Бахтиёр Юлдашев, 53,6 кг", ratings[0].Message.Text);
        Assert.Equal(0, await runner.TickAsync(default));
        var runs = await db.TelegramReportRuns.AsNoTracking().ToDictionaryAsync(r => r.Job);
        Assert.Equal(("done", 2, 2), (runs["incentive.evening"].Status, runs["incentive.evening"].Planned, runs["incentive.evening"].Sent));
        Assert.Equal(("done", 2, 2), (runs["incentive.rating"].Status, runs["incentive.rating"].Planned, runs["incentive.rating"].Sent));
        fixture.Clock.Now = null;
    }

    [PostgresFact]
    public async Task November_promos_are_validated_saved_and_payouts_are_marked_by_week()
    {
        try
        {
            await PromosAndPayoutsAsync();
        }
        finally
        {
            await CleanIncentiveAsync();
        }
    }

    private async Task PromosAndPayoutsAsync()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        await SeedIncentiveAsync(db, s.Today, enabled: true, IncentiveStaleData.Stamp);
        await WithNovemberPromosAsync(db, s.Today);
        db.ChangeTracker.Clear(); // акция теста — после ExecuteUpdate, а не из трекера
        var settings = sp.GetRequiredService<IncentiveSettingsService>();
        var program = Assert.Single((await settings.OverviewAsync(default)).Programs, p => p.Code.StartsWith("test-"));
        Assert.Equal((7m, 10m, 500_000m), (program.Promos!.Yamelly!.DiscountPercent, program.Promos.Yamelly.CashbackPercent, program.Promos.Best!.Prize));
        // В базе тестов помадки (тип 8) нет — Yamelly теста на типе 22 из справочника; несуществующий тип — ошибка.
        await Assert.ThrowsAsync<ReportValidationException>(() => settings.SavePromosAsync(program.Code, program.Promos with
        {
            Yamelly = program.Promos.Yamelly with { ProductTypeIds = [987_654_321] },
        }, s.AdminId, default));
        // Товаров подарков Linko (297, 136, 333) в базе тестов тоже нет — без них.
        var promos = program.Promos with
        {
            Yamelly = program.Promos.Yamelly with { ProductTypeIds = [22] },
            Twizos = program.Promos.Twizos! with { Gifts = program.Promos.Twizos.GiftTiers.Select(g => g with { ProductIds = null }).ToList() },
        };
        Assert.Equal(["K35", "K140", "T", "C"], program.StoreSets.Select(x => x.Code!)); // наборы ноября — по сумме

        // Ошибки — понятной причиной, ничего не сохраняется.
        var bad = await Assert.ThrowsAsync<ReportValidationException>(() => settings.SavePromosAsync(program.Code, promos with
        {
            Yamelly = promos.Yamelly with { DiscountPercent = 150 },
            Twizos = promos.Twizos! with { Pairs = [new(600_000, ["X", "K140"])] },
        }, s.AdminId, default));
        Assert.Contains("Yamelly: скидка", bad.Message);
        Assert.Contains("Пары и старт", bad.Message);
        await Assert.ThrowsAsync<ReportValidationException>(() => settings.SavePromosAsync(program.Code, promos with
        {
            Best = promos.Best with { Start = program.Start.AddDays(-1) },
        }, s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => settings.SaveAsync(program.Code, Input(program) with
        {
            StoreSets = program.StoreSets.Select(x => x.Code == "K35" ? x with { Gift = "cup" } : x).ToList(),
        }, s.AdminId, default));

        // TW-01 только сегодня (заказы прошлых дней теста — не в счёт): порог розницы 1 кг и приз 600 000 — у ТП 61 сегодня 3,64 кг, он победитель дня.
        var saved = await settings.SavePromosAsync(program.Code, promos with
        {
            Best = promos.Best with { Start = s.Today, End = s.Today.AddDays(5), RetailMinKg = 1, Prize = 600_000 }, Budget = new(5_000_000, 1_000_000, 0),
        }, s.AdminId, default);
        Assert.Equal((1m, 600_000m, 5_000_000m), (saved.Promos!.Best!.RetailMinKg, saved.Promos.Best.Prize, saved.Promos.Budget!.Cashback));
        // Основная форма без кодов наборов (как прежде) не затирает наборы ноября и пороги опта.
        var plain = await settings.SaveAsync(program.Code, Input(saved) with
        {
            StoreSets = saved.StoreSets.Select(x => x with { Code = null, Sum = 0, Gift = null }).ToList(),
            Tiers = saved.Tiers.Select(x => x with { WholesaleKg = null }).ToList(),
        }, s.AdminId, default);
        Assert.Equal(["K35", "K140", "T", "C"], plain.StoreSets.Select(x => x.Code!));
        Assert.Equal(1m, plain.Promos!.Best!.RetailMinKg);

        // Список спящих — правило по умолчанию: брала Yamelly с 1 января, не брала с 1-го числа месяца перед началом Yamelly.
        var summary = await sp.GetRequiredService<IncentiveSleepingService>().SummaryAsync(program.Code, default);
        var start = saved.Promos.Yamelly!.Start;
        Assert.Equal((new DateOnly(start.Year, 1, 1), new DateOnly(start.Year, start.Month, 1).AddMonths(-1)), (summary.BoughtFrom!.Value, summary.NotSince!.Value));

        var payouts = sp.GetRequiredService<IncentivePayoutsService>();
        await Assert.ThrowsAsync<ReportForbiddenException>(() => payouts.PayoutsAsync(program.Code, s.Today, canUseSales: false, default));
        var view = await payouts.PayoutsAsync(program.Code, s.Today, canUseSales: true, default);
        if (s.Today.DayOfWeek == DayOfWeek.Sunday)
        {
            Assert.DoesNotContain(view.Rows, r => r.AgentId == 61); // в воскресенье TW-01 не разыгрывается
            return;
        }

        var mine = Assert.Single(view.Rows, r => r.AgentId == 61);
        Assert.Equal((1, 600_000m, 600_000m), (mine.BestWins, mine.BestAccrued, mine.BestToPay));
        var monday = BattleRules.Monday(s.Today);
        var week = Assert.Single(mine.Weeks, w => w.Monday == monday);
        Assert.Equal((1, 600_000m, 0m), (week.BestWins, week.BestToPay, week.BestPaid));

        // Бухгалтерия отметила приз за неделю — к выплате 0; сумма 0 — отметка снята.
        view = await payouts.SetPayoutAsync(program.Code, new IncentivePayoutInput(61, monday, IncentivePayoutKind.Best, 600_000, s.Today, "наличными"), s.AdminId, true, default);
        mine = Assert.Single(view.Rows, r => r.AgentId == 61);
        Assert.Equal((600_000m, 0m), (mine.BestPaid, mine.BestToPay));
        Assert.Equal("наличными", mine.Weeks.Single(w => w.Monday == monday).Note);
        await Assert.ThrowsAsync<ReportValidationException>(() =>
            payouts.SetPayoutAsync(program.Code, new IncentivePayoutInput(61, monday.AddDays(1), IncentivePayoutKind.Best, 1, null, null), s.AdminId, true, default)); // не понедельник
        view = await payouts.SetPayoutAsync(program.Code, new IncentivePayoutInput(61, monday, IncentivePayoutKind.Best, 0, null, null), s.AdminId, true, default);
        Assert.Equal(600_000m, Assert.Single(view.Rows, r => r.AgentId == 61).BestToPay);

    }

    private static IncentiveProgramInput Input(IncentiveProgramView p) => new(null, p.Name, p.Product, p.ProductTypeIds, p.Start, p.End, p.Tiers, p.Months, p.StoreSets,
        p.WholesaleAgentIds, p.SeparateWholesale, p.SvCopies, p.SvSummary, p.RmMode, p.StaleData, p.Enabled, p.MaxStores);

    [PostgresFact]
    public async Task November_runs_close_the_day_and_send_afternoon_team_zone_and_summary_once()
    {
        try
        {
            await NovemberRunsAsync();
        }
        finally
        {
            await CleanIncentiveAsync();
        }
    }

    private async Task NovemberRunsAsync()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = sp.GetRequiredService<TelegramReportService>();
        var db = sp.GetRequiredService<OneBaseDbContext>();
        await SeedIncentiveAsync(db, s.Today, enabled: true, IncentiveStaleData.Stamp);
        await WithNovemberPromosAsync(db, s.Today);

        // ТП — 16:00; СВР — итог команды в группу; «РМ · вся страна» (руководство) — зона и сводка в личку.
        await service.SaveRecipientAsync(null, Tp(61, s.OtherChatId, "incentive.afternoon"), true, s.AdminId, default);
        await service.SaveRecipientAsync(null, Sv(s, [s.GroupChatId], "incentive.team", "incentive.zone"), true, s.AdminId, default);
        var rm = await service.SaveRecipientAsync(null, new ReportRecipientInput(TelegramReportRoles.Rm, "Руководство", null, null, null, null, [s.PrivateChatId],
            ["incentive.zone", "incentive.summary", "incentive.team"], true), true, s.AdminId, default);
        Assert.Equal(["incentive.zone", "incentive.summary"], rm.Reports); // итог команды — только СВР
        foreach (var (code, time) in new[] { ("incentive.afternoon", "16:00"), ("incentive.zone", "19:00"), ("incentive.team", "19:30"), ("incentive.summary", "09:00") })
        {
            await service.SaveJobAsync(code, new ReportJobInput(true, time, "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        }

        var runner = Runner(sp);
        IReadOnlyList<string> Captions(long peer, string start) =>
            fixture.Telegram.Sent.Where(m => m.Peer.PeerId == peer && m.Message.Text?.Contains(start) == true).Select(m => m.Message.Text!).ToList();

        // 16:00 — промежуточный итог ТП: заказы до 16:00 (3,64 кг Twizos).
        fixture.Clock.Now = Utc(s.Today, 16, 1);
        await runner.TickAsync(default);
        Assert.Contains("16:00: сегодня 3,6 из", Assert.Single(Captions(OtherPeer, "9. Накопительная акция")));

        // 19:00 — день закрыт (итоги ТП и TW-01 в историю, один раз) и итог недели зоны ушёл руководству.
        fixture.Clock.Now = Utc(s.Today, 19, 1);
        await runner.TickAsync(default);
        var closed = await db.IncentiveDayResults.AsNoTracking().Where(r => r.Date == s.Today).ToListAsync();
        if (s.Today.DayOfWeek == DayOfWeek.Sunday)
        {
            Assert.Empty(closed); // в воскресенье день не закрывается
        }
        else
        {
            var row = Assert.Single(closed, r => r.AgentId == 61);
            Assert.Equal((3.64m, (int?)null, false), (row.TwizosKg, row.BestPlace, row.BestWinner)); // меньше порога TW-01 — без места
        }

        var zone = Assert.Single(Captions(PrivatePeer, "Итог недели зоны"));
        Assert.Contains("3,6 кг Twizos", zone);

        // 19:30 — итог дня команды СВР в группу; повторный круг ничего не шлёт и день второй раз не закрывает.
        fixture.Clock.Now = Utc(s.Today, 19, 31);
        await runner.TickAsync(default);
        var team = Assert.Single(fixture.Telegram.Sent, m => m.Peer.PeerId == GroupPeer && m.Message.Text?.Contains("Итог дня команды") == true);
        Assert.Contains("Итог дня команды: 3,6 кг Twizos", team.Message.Text);
        Assert.Single(team.Message.Files);
        Assert.Empty(Captions(GroupPeer, "Итог недели зоны")); // зона — только РМ
        var stamp = closed.Select(r => r.ClosedAt).DefaultIfEmpty().Max();
        Assert.Equal(0, await runner.TickAsync(default));
        Assert.Equal(stamp, (await db.IncentiveDayResults.AsNoTracking().Where(r => r.Date == s.Today).Select(r => r.ClosedAt).ToListAsync()).DefaultIfEmpty().Max());

        // Следующее утро 09:00 — сводка руководства за прошлую неделю.
        fixture.Clock.Now = Utc(s.Today.AddDays(1), 9, 1);
        await runner.TickAsync(default);
        Assert.Contains("Сводка акций за", Assert.Single(Captions(PrivatePeer, "Сводка акций")));
        var runs = await db.TelegramReportRuns.AsNoTracking().Where(r => r.Job.StartsWith("incentive.")).ToListAsync();
        Assert.All(runs.Where(r => r.Job != "incentive.summary" || r.Period == s.Today.AddDays(1)), r => Assert.Equal(r.Planned, r.Sent));
        fixture.Clock.Now = null;
    }

    [PostgresFact]
    public async Task Incentive_is_skipped_when_off_or_stale_by_settings_and_other_reports_still_go()
    {
        try
        {
            await IncentiveSkippedAsync();
        }
        finally
        {
            await CleanIncentiveAsync();
        }
    }

    private async Task IncentiveSkippedAsync()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = sp.GetRequiredService<TelegramReportService>();
        var db = sp.GetRequiredService<OneBaseDbContext>();
        await SeedIncentiveAsync(db, s.Today, enabled: false, IncentiveStaleData.Skip);
        fixture.Clock.Now = Utc(s.Today, 18, 5);
        var tp = await service.SaveRecipientAsync(null, Tp(61, s.OtherChatId, "daily.evening", "incentive.evening"), true, s.AdminId, default);

        // Акция выключена — карточка акции «пропущена» с причиной, дневной отчёт уходит как обычно.
        var off = Assert.Single(await service.SendNowAsync(tp.Id, new ReportSendInput("incentive.evening", true), true, s.AdminId, default));
        Assert.Equal("skipped", off.Status);
        Assert.Contains("акции в этот день нет", off.Error);
        Assert.Equal("sent", Assert.Single(await service.SendNowAsync(tp.Id, new ReportSendInput("daily.evening", true), true, s.AdminId, default)).Status);

        // Включена, но заказы Linko не обновлялись сегодня: «пропускать» — не уходит; «отметка» — уходит с последними данными.
        await db.IncentivePrograms.Where(p => p.Code.StartsWith("test-")).ExecuteUpdateAsync(u => u.SetProperty(p => p.Enabled, true));
        await db.LinkoSyncStates.Where(x => x.Entity == "orders").ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSuccessAt, Utc(s.Today.AddDays(-1), 17)));
        var skipped = Assert.Single(await service.SendNowAsync(tp.Id, new ReportSendInput("incentive.evening", true), true, s.AdminId, default));
        Assert.Equal("skipped", skipped.Status);
        Assert.Contains("не обновились", skipped.Error);
        await db.IncentivePrograms.Where(p => p.Code.StartsWith("test-")).ExecuteUpdateAsync(u => u.SetProperty(p => p.StaleData, IncentiveStaleData.Stamp));
        var stamped = Assert.Single(await service.SendNowAsync(tp.Id, new ReportSendInput("incentive.evening", true), true, s.AdminId, default));
        Assert.Equal("sent", stamped.Status);
        var delivery = await db.TelegramReportDeliveries.AsNoTracking().SingleAsync(d => d.Id == stamped.DeliveryId);
        Assert.Equal(Utc(s.Today.AddDays(-1), 17), delivery.DataAsOf);
        fixture.Clock.Now = null;
    }

    [PostgresFact]
    public async Task Incentive_settings_are_validated_saved_created_by_template_and_show_standings()
    {
        try
        {
            await IncentiveSettingsAsync();
        }
        finally
        {
            await CleanIncentiveAsync();
        }
    }

    private async Task IncentiveSettingsAsync()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var settings = sp.GetRequiredService<IncentiveSettingsService>();
        await SeedIncentiveAsync(sp.GetRequiredService<OneBaseDbContext>(), s.Today, enabled: true, IncentiveStaleData.Stamp);

        var overview = await settings.OverviewAsync(default);
        var twizos = Assert.Single(overview.Programs, p => p.Code == "twizos-2026q4");
        Assert.Equal(("off", false, 3), (twizos.State, twizos.Enabled, twizos.Tiers.Count));
        // Наборы ноября (миграция Incentive3): без 200 г, с кодом и подарком по сумме накладной.
        Assert.Equal([2.94m, 3.64m, 4.62m, 6.58m], twizos.StoreSets.Select(x => x.Kg));
        Assert.Equal([1600m, 2500m, 4100m], twizos.Tiers.Select(t => t.WholesaleKg!.Value));
        var test = Assert.Single(overview.Programs, p => p.Code.StartsWith("test-") && p.Enabled);
        Assert.Equal("running", test.State);
        Assert.True(test.WorkDaysLeft > 0);
        Assert.Contains(overview.ProductTypes, t => t.Id == 26 && t.ParentId == 22);
        Assert.Equal(["tablet", "tv", "phone", "gift"], overview.Images);

        IncentiveProgramInput Input(IncentiveProgramView v) => new(null, v.Name, v.Product, v.ProductTypeIds, v.Start, v.End, v.Tiers, v.Months, v.StoreSets,
            v.WholesaleAgentIds, v.SeparateWholesale, v.SvCopies, v.SvSummary, v.RmMode, v.StaleData, v.Enabled, v.MaxStores);
        var input = Input(twizos);
        Task Save(IncentiveProgramInput i) => settings.SaveAsync(twizos.Code, i, s.AdminId, default);
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { End = twizos.Start.AddDays(-1) }));
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { ProductTypeIds = [999_999] }));
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { Tiers = [] }));
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { Tiers = [.. twizos.Tiers, twizos.Tiers[0]] })); // два одинаковых порога
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { StoreSets = [.. twizos.StoreSets, twizos.StoreSets[0]] })); // два набора с одним кодом
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { StoreSets = twizos.StoreSets.Select(x => x with { Sum = 0 }).ToList() })); // без суммы
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { Months = [new(2026, 11, 0.7m), new(2026, 12, 0.6m)] })); // больше 100%
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { MaxStores = 0 }));
        await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { MaxStores = 31 }));
        Assert.Equal(12, twizos.MaxStores); // по умолчанию — как на образце ТЗ
        // Акция теста включена на сегодня ± 40 дней — включить вторую на те же даты нельзя (даты от теста, а не от календаря: Twizos закончится 31.12).
        var overlap = await Assert.ThrowsAsync<ReportValidationException>(() => Save(input with { Enabled = true, Start = test.Start, End = test.End, Months = [] }));
        Assert.Contains("уже включена", overlap.Message);

        var saved = await settings.SaveAsync(twizos.Code, input with
        {
            WholesaleAgentIds = [62, 62, 0], StaleData = IncentiveStaleData.Skip, RmMode = IncentiveRmMode.Cards, MaxStores = 15,
        }, s.AdminId, default);
        Assert.Equal(15, saved.MaxStores);
        // Форма без кодов наборов и порогов опта (старая вкладка) их не стирает.
        var kept = await settings.SaveAsync(twizos.Code, input with
        {
            StoreSets = twizos.StoreSets.Select(x => x with { Code = null, Sum = 0, Gift = null }).ToList(),
            Tiers = twizos.Tiers.Select(t => t with { WholesaleKg = null }).ToList(),
        }, s.AdminId, default);
        Assert.Equal(["K35", "K140", "T", "C"], kept.StoreSets.Select(x => x.Code!));
        Assert.Equal([1600m, 2500m, 4100m], kept.Tiers.Select(t => t.WholesaleKg!.Value));
        Assert.Equal([62L], saved.WholesaleAgentIds);
        Assert.Equal((IncentiveStaleData.Skip, IncentiveRmMode.Cards, false), (saved.StaleData, saved.RmMode, saved.Enabled));

        // Новая акция по образцу — свой код (приводится к нижнему регистру), создаётся выключенной.
        var copy = await settings.CreateAsync(input with { Code = "Twizos-2027Q1", Name = "Twizos весна", Enabled = true }, s.AdminId, default);
        Assert.Equal(("twizos-2027q1", "Twizos весна", false), (copy.Code, copy.Name, copy.Enabled));
        await Assert.ThrowsAsync<ReportValidationException>(() => settings.CreateAsync(input with { Code = "twizos-2027q1" }, s.AdminId, default));
        await Assert.ThrowsAsync<ReportValidationException>(() => settings.CreateAsync(input with { Code = "a b" }, s.AdminId, default));

        // Накоплено сейчас — по оргструктуре: 61 — 53,64 (50 + 3,64 сегодня), 62 — 30, у 63 накоплений нет — без места.
        var standings = await settings.StandingsAsync(test.Code, s.Today, canUseSales: true, default);
        Assert.Equal([61L, 62L, 63L], standings.Rows.Select(r => r.AgentId));
        Assert.Equal((1, 53.64m, 3.64m, "Планшет Samsung"), (standings.Rows[0].Place!.Value, standings.Rows[0].Total, standings.Rows[0].Today, standings.Rows[0].Next));
        Assert.Null(standings.Rows[2].Place);
        await Assert.ThrowsAsync<ReportForbiddenException>(() => settings.StandingsAsync(test.Code, s.Today, canUseSales: false, default));

        // В расписании итог месяца помечен «последний рабочий день месяца» (ТЗ v2: 30.11 вечером).
        var jobs = (await sp.GetRequiredService<TelegramReportService>().OverviewAsync(true, default)).Jobs;
        Assert.True(jobs.Single(j => j.Code == "incentive.month").MonthEnd); // ТЗ v2: итог месяца — 30.11 вечером
        Assert.False(jobs.Single(j => j.Code == "incentive.evening").MonthStart);
    }

    [PostgresFact]
    public async Task Recipient_language_is_used_for_scheduled_manual_and_preview_reports()
    {
        try
        {
            await RecipientLanguageAsync();
        }
        finally
        {
            await CleanIncentiveAsync();
        }
    }

    private async Task RecipientLanguageAsync()
    {
        var s = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var service = sp.GetRequiredService<TelegramReportService>();
        var db = sp.GetRequiredService<OneBaseDbContext>();

        // Общий язык — русский; у ТП 63 — узбекский, у СВ — не задан.
        await Assert.ThrowsAsync<ReportValidationException>(() => service.SaveRecipientAsync(null, Tp(63, s.AgentChatId, "daily.evening") with { Language = "fr" }, true, s.AdminId, default));
        var tp = await service.SaveRecipientAsync(null, Tp(63, s.AgentChatId, "daily.evening") with { Language = "uz" }, true, s.AdminId, default);
        Assert.Equal("uz", tp.Language);
        var sv = await service.SaveRecipientAsync(null, Sv(s, [s.GroupChatId], "daily.evening"), true, s.AdminId, default);
        Assert.Null(sv.Language);

        // По расписанию: ТП — по-узбекски, СВ — по-русски (общий язык).
        fixture.Clock.Now = Utc(s.Today, 16, 30);
        await service.SaveJobAsync("daily.evening", new ReportJobInput(true, "18:00", "Asia/Tashkent", EveryDay, null), s.AdminId, default);
        fixture.Clock.Now = Utc(s.Today, 18, 1);
        await Runner(sp).TickAsync(default);
        Assert.StartsWith("1. Kunlik reja", fixture.Telegram.Sent.Single(m => m.Peer.PeerId == AgentPeer).Message.Text);
        Assert.StartsWith("1. Дневной план", fixture.Telegram.Sent.Single(m => m.Peer.PeerId == GroupPeer).Message.Text);

        // «Отправить сейчас» и предпросмотр по получателю — тоже на его языке; выбранный в предпросмотре язык важнее.
        fixture.Telegram.Reset();
        fixture.Telegram.Sessions.Add(s.AccountId);
        Assert.Equal("sent", Assert.Single(await service.SendNowAsync(tp.Id, new ReportSendInput("daily.evening", true), true, s.AdminId, default)).Status);
        Assert.StartsWith("1. Kunlik reja", Assert.Single(fixture.Telegram.Sent).Message.Text);
        var preview = await service.PreviewAsync(new ReportPreviewInput("daily.evening", null, null, null, null, null, tp.Id, s.Today, null, null), true, default);
        Assert.StartsWith("1. Kunlik reja", preview.Caption);
        var ru = await service.PreviewAsync(new ReportPreviewInput("daily.evening", null, null, null, null, null, tp.Id, s.Today, null, "ru"), true, default);
        Assert.StartsWith("1. Дневной план", ru.Caption);
    }
}
