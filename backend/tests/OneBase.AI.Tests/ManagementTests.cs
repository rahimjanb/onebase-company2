using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.AI.Agents;
using OneBase.AI.Knowledge;
using OneBase.AI.Orchestration;
using OneBase.AI.Tools;
using OneBase.AI.Tools.Data;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.Telegram;
using OneBase.Domain.Work;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>AI-инструменты разделов компании без базы: источники, права, только чтение, описания и проверка аргументов до чтения данных.</summary>
public class ManagementToolsTests
{
    private static DataTool[] Tools() =>
    [
        new GetCrmPipelineTool(null!, null!, null!), new GetCrmDebtsTool(null!, null!), new GetManagerKpiTool(null!, null!), new GetTradeTool(null!, null!),
        new GetServiceTicketsTool(null!, null!), new GetGoodsStockTool(null!, null!), new GetPaymentCalendarTool(null!, null!), new GetIssuesTool(null!, null!),
        new GetManagementSummaryTool(null!, null!),
    ];

    [Fact]
    public void Tools_read_their_sources_with_page_permissions()
    {
        Assert.Equal(
            [
                ("get_crm_pipeline", KnowledgeSources.CrmSales, Permissions.CrmUse),
                ("get_crm_debts", KnowledgeSources.CrmSales, Permissions.CrmUse),
                ("get_manager_kpi", KnowledgeSources.CrmSales, Permissions.CrmUse),
                ("get_trade", KnowledgeSources.CrmSales, Permissions.CrmUse),
                ("get_service_tickets", KnowledgeSources.ServiceDesk, Permissions.ServiceUse),
                ("get_goods_stock", KnowledgeSources.CrmGoods, Permissions.GoodsRead),
                ("get_payment_calendar", KnowledgeSources.CompanyPlan, Permissions.FinanceRead),
                ("get_issues", KnowledgeSources.ManageIssues, Permissions.IssuesUse),
                ("get_management_summary", KnowledgeSources.ManageIssues, Permissions.IssuesUse),
            ],
            Tools().Select(t => (t.Name, t.Source!, t.RequiredPermission!)));
        foreach (var tool in Tools())
        {
            Assert.False(tool.IsCritical); // только чтение
            Assert.Equal(KnowledgeSources.Find(tool.Source!)!.RequiredPermission, tool.RequiredPermission);
            Assert.Matches("[а-яА-Я]", tool.Description);
            Assert.All(tool.InputSchema.GetProperty("properties").EnumerateObject(), p => Assert.Matches("[а-яА-Я]", p.Value.GetProperty("description").GetString()!));
        }

        // Новые источники не попадают в кэш ответов консультанта (sales., field., finance., supply.): данные CRM меняются каждый день.
        Assert.All(Tools(), t => Assert.DoesNotMatch("^(sales|field|finance|supply)\\.", t.Source!));
    }

    [Theory]
    [InlineData("get_crm_pipeline", """{"limit":101}""", "limit — от 1 до 100")]
    [InlineData("get_crm_debts", """{"limit":0}""", "limit — от 1 до 100")]
    [InlineData("get_manager_kpi", """{"month":"ноябрь"}""", "month — месяц в виде YYYY-MM")]
    [InlineData("get_trade", """{"part":"trucks"}""", "part — all, shipments или lots")]
    [InlineData("get_service_tickets", """{"limit":500}""", "limit — от 1 до 100")]
    [InlineData("get_goods_stock", """{"limit":-1}""", "limit — от 1 до 100")]
    [InlineData("get_payment_calendar", """{"weeks":27}""", "weeks — от 1 до 26")]
    [InlineData("get_issues", """{"limit":1000}""", "limit — от 1 до 100")]
    public async Task Wrong_arguments_are_explained_before_reading_data(string name, string json, string expected)
    {
        var tool = Tools().Single(t => t.Name == name);
        var result = await tool.ExecuteAsync(new ToolContext("sales", Guid.NewGuid(), 0), JsonDocument.Parse(json).RootElement);
        Assert.False(result.Success);
        Assert.Contains(expected, result.Content);
    }

    [Fact]
    public async Task Without_a_user_the_tools_give_nothing()
    {
        var result = await new GetManagementSummaryTool(null!, null!).ExecuteAsync(new ToolContext("sales", null, 0), JsonDocument.Parse("{}").RootElement);
        Assert.False(result.Success);
        Assert.Contains("от имени пользователя", result.Content);
    }

    private static readonly AgentConfig[] Agents = AgentDefaults.Departments.OrderBy(d => d.SortOrder)
        .Select(d => new AgentConfig(d.Code, d.Name, d.Role, d.Description, d.Prompt, true, null, null, null, true, d.SortOrder, d.DepartmentCode, d.RequiredPermission, d.Sources))
        .ToArray();

    /// <summary>У пользователя открыт только источник снабжения: кладовщик без CRM, товаров, финансов и «Управления».</summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> OnlyProcurement =
        Agents.ToDictionary(a => a.Code, IReadOnlySet<string> (_) => new HashSet<string> { KnowledgeSources.Procurement });

    [Theory]
    [InlineData("Какие сделки закроем в этом месяце?", "CRM: сделки, долги клиентов, KPI менеджеров, ВЭД и партии сырья")]
    [InlineData("Что с растаможкой линии?", "CRM: сделки, долги клиентов, KPI менеджеров, ВЭД и партии сырья")]
    [InlineData("Какие сервисные заявки просрочены у инженеров?", "Сервис: заявки и плановое ТО")]
    [InlineData("Какие запчасти пора заказать?", "Товары: остатки и заказ")]
    [InlineData("Когда будет кассовый разрыв?", "Платёжный календарь и кредиты")]
    [InlineData("Что горит сегодня?", "Управление: вопросы руководства и сводка")]
    public void Company_questions_find_their_area(string question, string area)
    {
        var (_, denied) = RouteIntent.Resolve(question, Agents, null, OnlyProcurement);
        Assert.Contains(denied, d => d.Title == area); // без права — понятный отказ по области, а не «данных нет»
        Assert.NotEmpty(RouteIntent.Agents(question, Agents));
    }

    [Theory]
    [InlineData("Что у меня в календаре на завтра?")]
    [InlineData("Какие остатки на складе ниже минимума?")]
    [InlineData("Какое решение по заявке на закупку?")]
    [InlineData("Сводка по приёмке за вчера")]
    public void Everyday_words_do_not_close_questions_as_company_areas(string question)
    {
        var (_, denied) = RouteIntent.Resolve(question, Agents, null, OnlyProcurement);
        Assert.DoesNotContain(denied, d => d.Title is { } t && (t.StartsWith("CRM:") || t.StartsWith("Сервис:") || t.StartsWith("Товары:")
                                                                || t.StartsWith("Платёжный") || t.StartsWith("Управление:")));
    }

    [Fact]
    public void Digest_text_marks_problems_and_fits_one_telegram_message()
    {
        var summary = new ManagementSummary(new DateOnly(2026, 12, 10),
        [
            new SummarySection("crm", "CRM", "/crm", [new SummaryItem("Открытые сделки", "12", "/crm/deals", false), new SummaryItem("Просроченные шаги", "3", "/crm", true)]),
        ], new DigestState(true, true, null, null, null));
        Assert.Equal("OneBase — сводка на 10.12.2026\n\nCRM\n• Открытые сделки: 12\n• Просроченные шаги: 3 ⚠️", CrmService.DigestText(summary));

        var huge = summary with { Sections = [new SummarySection("x", "X", "/", Enumerable.Range(0, 400).Select(i => new SummaryItem($"Строка {i}", "1", null, false)).ToList())] };
        Assert.Equal(4096, CrmService.DigestText(huge).Length);
        Assert.Contains("доступ к ним даёт администратор", CrmService.DigestText(summary with { Sections = [] }));
    }
}

/// <summary>
/// «Управление» на базе: вопросы руководства (права, уведомления, решение, напоминание о сроке), KPI менеджеров и план, сводка по правам,
/// утренняя сводка в Telegram (без привязки — причина, с привязкой — одна в день, воскресенье — нет), AI-инструменты от имени пользователя.
/// </summary>
public class ManagementDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10); // четверг

    private static T Get<T>(IServiceProvider sp) where T : notnull => sp.GetRequiredService<T>();

    private async Task<User> UserAsync(string s, string name, params string[] permissions)
    {
        using var scope = fixture.Services.CreateScope();
        var db = Get<OneBaseDbContext>(scope.ServiceProvider);
        var user = new User { Login = $"mg-{Guid.NewGuid():N}"[..20], FullName = $"{name} {s}" };
        if (permissions.Length > 0)
        {
            var role = new Role { Name = $"Роль {name} {s} {Guid.NewGuid():N}"[..40] };
            foreach (var code in permissions)
            {
                role.Permissions.Add(new RolePermission { Code = code });
            }

            user.Roles.Add(new UserRole { Role = role });
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private void At(DateOnly day) => fixture.Clock.Now = new DateTimeOffset(day.ToDateTime(new TimeOnly(5, 0)), TimeSpan.Zero);

    private static IssueContext Ctx(User user, bool manages = false) => new(user.Id, manages);

    private async Task<List<UserNotification>> NotificationsAsync(Guid issueId)
    {
        using var scope = fixture.Services.CreateScope();
        var link = $"/manage/issues/{issueId}";
        return await Get<OneBaseDbContext>(scope.ServiceProvider).UserNotifications.AsNoTracking().Where(n => n.Link == link).OrderBy(n => n.CreatedAt).ToListAsync();
    }

    [PostgresFact]
    public async Task Issues_are_led_by_author_owner_and_management_with_a_recorded_decision()
    {
        At(Today);
        var s = Guid.NewGuid().ToString("N")[..6];
        var (author, owner, stranger, head) = (await UserAsync(s, "Автор"), await UserAsync(s, "Ответственный"), await UserAsync(s, "Сотрудник"),
            await UserAsync(s, "Директор"));
        using var scope = fixture.Services.CreateScope();
        var crm = Get<CrmService>(scope.ServiceProvider);
        IssueInput Input(string? title = null, string? urgency = "urgent", Guid? ownerId = null, DateOnly? due = null, string? status = null, string? decision = null) =>
            new(title ?? $"Купить второй куттер {s}", "Старый на ремонте раз в месяц", urgency, "Сервис", ownerId ?? owner.Id, due ?? Today.AddDays(-2), status, decision);

        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateIssueAsync(Ctx(author), Input(title: " "), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateIssueAsync(Ctx(author), Input(urgency: "asap"), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateIssueAsync(Ctx(author), Input(ownerId: Guid.NewGuid()), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateIssueAsync(Ctx(author), Input(due: Today.AddYears(3)), default));

        // Новый вопрос всегда открыт, даже если прислали «решён»; ответственному — уведомление «Вам поручен вопрос».
        var id = await crm.CreateIssueAsync(Ctx(author), Input(status: "Decided"), default);
        var assigned = Assert.Single(await NotificationsAsync(id));
        Assert.Equal((owner.Id, UserNotificationKind.TaskAssigned, $"Вам поручен вопрос: Купить второй куттер {s}", "Срок — 08.12.2026."),
            (assigned.RecipientId, assigned.Kind, assigned.Title, assigned.Body));

        var row = Assert.Single((await crm.SearchIssuesAsync(Ctx(head, true), new IssueSearch($"куттер {s}"), default)).Items);
        Assert.Equal(("Open", "Urgent", "Сервис", true, (int?)2, true), (row.Status, row.Urgency, row.Area, row.Overdue, row.OverdueDays, row.CanEdit));
        Assert.Single((await crm.SearchIssuesAsync(Ctx(head, true), new IssueSearch($"№{row.Number}"), default)).Items);
        // Итоги — по всей базе (в ней вопросы других тестов): «мои» проверяем у новых сотрудников.
        Assert.Equal(1, (await crm.SearchIssuesAsync(Ctx(owner), new IssueSearch(), default)).Totals.Mine);
        Assert.Equal(0, (await crm.SearchIssuesAsync(Ctx(stranger), new IssueSearch(), default)).Totals.Mine);
        Assert.False((await crm.GetIssueAsync(Ctx(stranger), id, default)).Issue.CanEdit);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SearchIssuesAsync(Ctx(head, true), new IssueSearch(Status: "later"), default));

        // Чужой не меняет; ответственный берёт в работу; «решён» — только с решением, дата закрытия — сегодня.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.UpdateIssueAsync(Ctx(stranger), id, Input(status: "InProgress"), default));
        await crm.UpdateIssueAsync(Ctx(owner), id, Input(status: "InProgress"), default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.UpdateIssueAsync(Ctx(owner), id, Input(status: "Decided"), default));
        await crm.UpdateIssueAsync(Ctx(owner), id, Input(status: "Decided", decision: "Берём куттер 200 л в лизинг, договор до 20.12"), default);
        var card = await crm.GetIssueAsync(Ctx(head, true), id, default);
        Assert.Equal(("Decided", (DateOnly?)Today, false), (card.Issue.Status, card.Issue.ClosedOn, card.Issue.Overdue));
        Assert.Empty((await crm.SearchIssuesAsync(Ctx(head, true), new IssueSearch($"куттер {s}"), default)).Items); // по умолчанию — активные
        Assert.Single((await crm.SearchIssuesAsync(Ctx(head, true), new IssueSearch("лизинг", "closed"), default)).Items);
        Assert.True((await crm.SearchIssuesAsync(Ctx(owner), new IssueSearch(), default)).Totals.DecidedThisMonth >= 1);
        Assert.Equal(0, (await crm.SearchIssuesAsync(Ctx(owner), new IssueSearch(), default)).Totals.Mine); // решённый — уже не «мой» в работе

        // Вернули в работу — дата закрытия снимается.
        await crm.UpdateIssueAsync(Ctx(head, true), id, Input(status: "Open", decision: "Лизинг не одобрили"), default);
        Assert.Null((await crm.GetIssueAsync(Ctx(head, true), id, default)).Issue.ClosedOn);

        // Заметки хода: пишет любой с доступом, уведомляются автор и ответственный (не сам пишущий); удаляет автор заметки или руководство.
        var note = await crm.AddIssueNoteAsync(Ctx(stranger), id, new IssueNoteInput("Нашёл поставщика в Турции, КП к пятнице"), default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.AddIssueNoteAsync(Ctx(stranger), id, new IssueNoteInput(""), default));
        var comments = (await NotificationsAsync(id)).Where(n => n.Kind == UserNotificationKind.TaskComment).ToList();
        Assert.Equal([author.Id, owner.Id], comments.Select(n => n.RecipientId).Order());
        Assert.All(comments, n => Assert.StartsWith("Вопрос № ", n.Title));
        card = await crm.GetIssueAsync(Ctx(owner), id, default);
        Assert.Equal((1, "Нашёл поставщика в Турции, КП к пятнице", false), (card.Issue.Notes, card.Issue.LastNote, card.Notes.Single().CanDelete));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DeleteIssueNoteAsync(Ctx(owner), note, default));
        await crm.DeleteIssueNoteAsync(Ctx(stranger), note, default);

        // Удаляет автор вопроса или руководство, не ответственный.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DeleteIssueAsync(Ctx(owner), id, default));
        await crm.DeleteIssueAsync(Ctx(author), id, default);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.GetIssueAsync(Ctx(author), id, default));
    }

    [PostgresFact]
    public async Task An_overdue_issue_is_reminded_once_per_due_date()
    {
        At(Today);
        var s = Guid.NewGuid().ToString("N")[..6];
        var (author, owner) = (await UserAsync(s, "Автор"), await UserAsync(s, "Ответственный"));
        Guid id;
        using (var scope = fixture.Services.CreateScope())
        {
            id = await Get<CrmService>(scope.ServiceProvider).CreateIssueAsync(Ctx(author),
                new IssueInput($"Нанять второго инженера {s}", null, "important", "Персонал", owner.Id, Today.AddDays(-1)), default);
        }

        async Task Remind()
        {
            using var scope = fixture.Services.CreateScope();
            await Get<CrmService>(scope.ServiceProvider).RemindIssuesAsync(Today, default);
        }

        await Remind();
        await Remind(); // повторный проход не дублирует
        var overdue = (await NotificationsAsync(id)).Where(n => n.Kind == UserNotificationKind.TaskOverdue).ToList();
        var first = Assert.Single(overdue);
        Assert.Equal((owner.Id, true, "Срок был 09.12.2026. Отметьте решение или перенесите срок."),
            (first.RecipientId, first.Title.StartsWith("Просрочен вопрос № ") && first.Title.EndsWith($"Нанять второго инженера {s}"), first.Body));

        // Перенесли срок, и он снова прошёл — новое напоминание.
        using (var scope = fixture.Services.CreateScope())
        {
            await Get<CrmService>(scope.ServiceProvider).UpdateIssueAsync(Ctx(owner), id,
                new IssueInput($"Нанять второго инженера {s}", null, "important", "Персонал", owner.Id, Today.AddDays(-3), "InProgress"), default);
        }

        await Remind();
        Assert.Equal(2, (await NotificationsAsync(id)).Count(n => n.Kind == UserNotificationKind.TaskOverdue));
    }

    [PostgresFact]
    public async Task Manager_kpi_counts_the_month_and_the_plan()
    {
        At(Today);
        var s = Guid.NewGuid().ToString("N")[..6];
        var (manager, head) = (await UserAsync(s, "Менеджер"), await UserAsync(s, "Руководитель продаж"));
        var now = fixture.Clock.GetUtcNow();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = Get<OneBaseDbContext>(scope.ServiceProvider);
            var client = new CrmClient { Name = $"Мясокомбинат {s}", ManagerId = manager.Id };
            db.CrmClients.Add(client);
            CrmDeal Deal(string title, CrmDealStage stage, decimal amount, string currency, int probability = 100) =>
                new() { Client = client, Title = $"{title} {s}", Stage = stage, Amount = amount, Currency = currency, Probability = probability, ManagerId = manager.Id, CreatedAt = now };
            var won = Deal("Шприц", CrmDealStage.Contract, 10_000, "USD");
            (won.ExchangeRate, won.ContractDate) = (12_500, Today.AddDays(-7));
            var wonInNovember = Deal("Клипсатор", CrmDealStage.Completed, 5_000, "USD");
            (wonInNovember.ExchangeRate, wonInNovember.ContractDate, wonInNovember.RevenueMonth) = (12_500, Today, new DateOnly(2026, 11, 1));
            var lost = Deal("Куттер", CrmDealStage.Lost, 20_000, "EUR", 0);
            lost.ClosedOn = Today.AddDays(-5);
            var open = Deal("Массажёр", CrmDealStage.Negotiation, 50_000_000, "UZS", 60);
            db.CrmDeals.AddRange(won, wonInNovember, lost, open);
            db.CrmSales.Add(new CrmSale { Client = client, Date = Today.AddDays(-8), Article = "Оболочка", Quantity = 1, Amount = 40_000_000, DueDate = Today.AddDays(-5) });
            db.CrmReceipts.Add(new CrmReceipt { Client = client, Date = Today.AddDays(-2), Amount = 15_000_000 });
            db.CrmActivities.Add(new CrmActivity { Client = client, Date = Today.AddDays(-1), Summary = "Звонок по шприцу", AuthorId = manager.Id });
            db.CrmActivities.Add(new CrmActivity { Client = client, Date = new DateOnly(2026, 11, 25), Summary = "Встреча", AuthorId = manager.Id, NextStep = "Отправить КП",
                NextStepDue = Today.AddDays(-9) });
            await db.SaveChangesAsync();
        }

        using var sc = fixture.Services.CreateScope();
        var crm = Get<CrmService>(sc.ServiceProvider);
        var (asManager, asHead) = (new CrmContext(manager.Id, false), new CrmContext(head.Id, true));

        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.SetManagerTargetAsync(asManager, new ManagerTargetInput(manager.Id, Today, 1, null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetManagerTargetAsync(asHead, new ManagerTargetInput(null, Today, 1, null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetManagerTargetAsync(asHead, new ManagerTargetInput(manager.Id, Today.AddYears(3), 1, null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetManagerTargetAsync(asHead, new ManagerTargetInput(manager.Id, Today, -1, null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SetManagerTargetAsync(asHead, new ManagerTargetInput(manager.Id, Today, null, null, null, 200_000), default));
        await crm.SetManagerTargetAsync(asHead, new ManagerTargetInput(manager.Id, Today, 250_000_000, 80_000_000, null, 4), default);

        // Менеджер видит только себя: выиграна одна сделка (ноябрьская — в ноябре), проиграна одна, в воронке 60 % от 50 млн; продажа 40 млн,
        // оплачено 15 — долг 25 млн, весь просрочен; контакт в декабре один, просроченный шаг один.
        var kpi = await crm.ManagerKpiAsync(asManager, null, default);
        Assert.False(kpi.CanEditTargets);
        var row = Assert.Single(kpi.Rows);
        Assert.Equal(manager.Id, row.Manager!.Id);
        Assert.Equal((4, 1, 1, 50m, 1, 30_000_000m), (row.NewDeals, row.WonDeals, row.LostDeals, row.WinRate!.Value, row.OpenDeals, row.PipelineUzs!.Value));
        Assert.Equal([new CrmMoney("USD", 10_000)], row.Won);
        Assert.Equal(125_000_000m, row.WonUzs);
        Assert.Equal((40_000_000m, 15_000_000m, 25_000_000m, 25_000_000m, 1, 1), (row.Sales, row.Receipts, row.Debt, row.Overdue, row.Activities, row.OverdueSteps));
        Assert.Equal((50m, 50m, (decimal?)null, 25m), (row.WonPercent!.Value, row.SalesPercent!.Value, row.ReceiptsPercent, row.ActivitiesPercent!.Value));

        var november = await crm.ManagerKpiAsync(asManager, new DateOnly(2026, 11, 15), default);
        Assert.Equal((new DateOnly(2026, 11, 1), 1, 125_000_000m / 2), (november.Month, november.Rows.Single().WonDeals, november.Rows.Single().WonUzs!.Value));

        // Руководитель видит всех и итог; план снимается пустыми показателями.
        var all = await crm.ManagerKpiAsync(asHead, Today, default);
        Assert.True(all.CanEditTargets);
        Assert.Contains(all.Rows, r => r.Manager?.Id == manager.Id);
        Assert.True(all.Total.WonDeals >= 1);
        await crm.SetManagerTargetAsync(asHead, new ManagerTargetInput(manager.Id, Today, null, null, null, null), default);
        Assert.Null((await crm.ManagerKpiAsync(asManager, Today, default)).Rows.Single().Target);
    }

    [PostgresFact]
    public async Task Summary_shows_only_permitted_sections_and_every_section_is_counted()
    {
        At(Today);
        var s = Guid.NewGuid().ToString("N")[..6];
        var director = await UserAsync(s, "Директор", Permissions.CrmUse, Permissions.CrmManage, Permissions.ServiceUse, Permissions.ServiceManage,
            Permissions.GoodsRead, Permissions.FinanceRead, Permissions.IssuesUse, Permissions.IssuesManage);
        var clerk = await UserAsync(s, "Сотрудник", Permissions.IssuesUse);
        using var scope = fixture.Services.CreateScope();
        var crm = Get<CrmService>(scope.ServiceProvider);
        var granted = await Get<OneBaseDbContext>(scope.ServiceProvider).EffectivePermissionsAsync(director.Id, default);

        // Раздел «ВЭД и партии» — только когда есть поставки в работе или партии: заводим партию сырья.
        await crm.CreateLotAsync(new CrmContext(director.Id, true),
            new LotInput($"МДМ куриный {s}", "Poultry Export", "Беларусь", null, null, null, "USD", 1.2m, 12_000, 20_000, Today.AddDays(-10)), default);
        var full = await crm.ManagementSummaryAsync(director.Id, granted!, default);
        // Сверху — «Требует внимания» (тот же список, что на главной), когда в нём что-то есть; дальше — разделы по правам.
        Assert.Equal(["crm", "trade", "service", "goods", "finance", "issues"], full.Sections.Select(x => x.Key).SkipWhile(k => k == "attention"));
        Assert.DoesNotContain("attention", full.Sections.Skip(1).Select(x => x.Key));
        Assert.All(full.Sections.SelectMany(x => x.Items), i => Assert.NotEqual("ошибка", i.Value)); // каждый раздел посчитан на настоящей базе
        Assert.Equal(Today, full.Date);

        var small = await crm.ManagementSummaryAsync(clerk.Id, new HashSet<string> { Permissions.IssuesUse }, default);
        Assert.Equal(["issues"], small.Sections.Select(x => x.Key));
        Assert.Equal((false, false), (small.Digest.Enabled, small.Digest.TelegramLinked));
    }

    [PostgresFact]
    public async Task Morning_digest_goes_once_a_day_to_a_linked_telegram_and_explains_why_not()
    {
        At(Today);
        var s = Guid.NewGuid().ToString("N")[..6];
        var boss = await UserAsync(s, "Директор", Permissions.IssuesUse);
        var gone = await UserAsync(s, "Уволен", Permissions.IssuesUse);
        var peer = 7_000_000_000 + Random.Shared.Next(1_000_000);

        async Task<T> Crm<T>(Func<CrmService, Task<T>> act)
        {
            using var scope = fixture.Services.CreateScope();
            return await act(Get<CrmService>(scope.ServiceProvider));
        }

        async Task<ManageDigestSubscription> Sub(User user)
        {
            using var scope = fixture.Services.CreateScope();
            return await Get<OneBaseDbContext>(scope.ServiceProvider).ManageDigestSubscriptions.AsNoTracking().SingleAsync(x => x.UserId == user.Id);
        }

        async Task<List<TelegramOutgoingMessage>> Sent()
        {
            using var scope = fixture.Services.CreateScope();
            return await Get<OneBaseDbContext>(scope.ServiceProvider).TelegramOutgoingMessages.AsNoTracking().Where(m => m.PeerId == peer).ToListAsync();
        }

        var state = await Crm(c => c.SetDigestAsync(boss.Id, true, default));
        Assert.Equal((true, false), (state.Enabled, state.TelegramLinked));
        await Crm(c => c.SetDigestAsync(gone.Id, true, default));
        using (var scope = fixture.Services.CreateScope())
        {
            var db = Get<OneBaseDbContext>(scope.ServiceProvider);
            (await db.Users.SingleAsync(u => u.Id == gone.Id)).IsActive = false;
            await db.SaveChangesAsync();
        }

        // Telegram не привязан: «Отправить сейчас» объясняет, как привязать; утренний проход записывает причину и больше в этот день не пытается.
        var error = await Assert.ThrowsAsync<FieldValidationException>(() => Crm(async c =>
        {
            await c.SendDigestNowAsync(boss.Id, new HashSet<string> { Permissions.IssuesUse }, default);
            return true;
        }));
        Assert.Contains("Привязать Telegram", error.Message);
        await Crm(c => c.RunDigestsAsync(Today, default));
        Assert.Equal(("Telegram не привязан — сводка не отправлена.", (DateOnly?)Today, (DateTimeOffset?)null), ((await Sub(boss)).LastError, (await Sub(boss)).LastSentOn,
            (await Sub(boss)).LastSentAt));
        Assert.Equal("Пользователь отключён — сводка не отправляется.", (await Sub(gone)).LastError);

        // Привязали Telegram: на следующий день сводка уходит один раз, текст — с датой и разделом «Вопросы»; ошибка снимается.
        using (var scope = fixture.Services.CreateScope())
        {
            var db = Get<OneBaseDbContext>(scope.ServiceProvider);
            var account = new TelegramAccount { Name = $"OneBase {s}", Status = TelegramAccountStatus.Connected, CreatedById = boss.Id };
            db.TelegramAccounts.Add(account);
            db.TelegramUserPermissions.Add(new TelegramUserPermission
            {
                Account = account, UserId = boss.Id, TelegramUserId = peer, VerifiedAt = fixture.Clock.Now, Enabled = true, CreatedById = boss.Id,
            });
            await db.SaveChangesAsync();
        }

        var friday = Today.AddDays(1);
        At(friday);
        await Crm(c => c.RunDigestsAsync(friday, default));
        await Crm(c => c.RunDigestsAsync(friday, default));
        var message = Assert.Single(await Sent());
        Assert.Equal(($"digest:{boss.Id:N}:2026-12-11", "system", "digest"), (message.IdempotencyKey, message.Author, message.Kind));
        Assert.StartsWith("OneBase — сводка на 11.12.2026\n\nВопросы\n• Открытые вопросы: ", message.Text);
        var sub = await Sub(boss);
        Assert.Equal(((string?)null, (DateOnly?)friday, true), (sub.LastError, sub.LastSentOn, sub.LastSentAt is not null));
        Assert.True((await Crm(c => c.ManagementSummaryAsync(boss.Id, new HashSet<string> { Permissions.IssuesUse }, default))).Digest.TelegramLinked);

        // Воскресенье — без сводки; «Отправить сейчас» — отдельным сообщением от пользователя.
        var sunday = new DateOnly(2026, 12, 13);
        At(sunday);
        Assert.Equal((0, 0), await Crm(c => c.RunDigestsAsync(sunday, default)));
        await Crm(async c =>
        {
            await c.SendDigestNowAsync(boss.Id, new HashSet<string> { Permissions.IssuesUse }, default);
            return true;
        });
        Assert.Equal(["system", "user"], (await Sent()).Select(m => m.Author).Order());

        // Выключил — больше не уходит.
        await Crm(c => c.SetDigestAsync(boss.Id, false, default));
        var monday = sunday.AddDays(1);
        At(monday);
        await Crm(c => c.RunDigestsAsync(monday, default));
        Assert.Equal(2, (await Sent()).Count);
    }

    [PostgresFact]
    public async Task Ai_tools_answer_with_the_users_rights()
    {
        At(Today);
        var s = Guid.NewGuid().ToString("N")[..6];
        var head = await UserAsync(s, "Директор", Permissions.CrmUse, Permissions.CrmManage, Permissions.ServiceUse, Permissions.GoodsRead, Permissions.FinanceRead,
            Permissions.IssuesUse, Permissions.IssuesManage);
        var nobody = await UserAsync(s, "Без прав");
        using (var scope = fixture.Services.CreateScope())
        {
            await Get<CrmService>(scope.ServiceProvider).CreateIssueAsync(new IssueContext(head.Id, true),
                new IssueInput($"Сменить банк для валютных платежей {s}", null, "urgent", "Финансы", head.Id, Today.AddDays(5)), default);
        }

        async Task<JsonElement> Run(User user, string name, object args, bool success = true)
        {
            using var scope = fixture.Services.CreateScope();
            var tool = scope.ServiceProvider.GetServices<ITool>().OfType<DataTool>().Single(t => t.Name == name);
            var result = await tool.ExecuteAsync(new ToolContext("sales", user.Id, 0), JsonSerializer.SerializeToElement(args));
            Assert.True(result.Success == success, $"{name}: {result.Content}");
            return success ? JsonDocument.Parse(result.Content).RootElement.Clone() : JsonSerializer.SerializeToElement(result.Content);
        }

        var issues = await Run(head, "get_issues", new { search = s });
        var issue = issues.GetProperty("issues").EnumerateArray().Single();
        Assert.Equal(("Urgent", "Финансы", $"Директор {s}"), (issue.GetProperty("urgency").GetString(), issue.GetProperty("area").GetString(), issue.GetProperty("owner").GetString()));

        var summary = await Run(head, "get_management_summary", new { });
        Assert.Equal(["CRM", "Сервис", "Товары", "Финансы", "Вопросы"], // «ВЭД и партии» — только когда есть поставки или партии
            summary.GetProperty("sections").EnumerateArray().Select(x => x.GetProperty("title").GetString()).Where(t => t is not ("ВЭД и партии сырья" or "Требует внимания")));

        foreach (var (name, args) in new (string, object)[]
                 {
                     ("get_crm_pipeline", new { }), ("get_crm_debts", new { overdue_only = true }), ("get_manager_kpi", new { month = "2026-11" }),
                     ("get_trade", new { late_only = true }), ("get_service_tickets", new { status = "open" }), ("get_goods_stock", new { status = "order" }),
                     ("get_payment_calendar", new { weeks = 4 }),
                 })
        {
            var data = await Run(head, name, args);
            Assert.Equal(name, data.GetProperty("_meta").GetProperty("tool").GetString());
        }

        Assert.Equal("2026-11-01", (await Run(head, "get_manager_kpi", new { month = "2026-11" })).GetProperty("month").GetString());
        Assert.Contains("Пользователь отключён или не найден", (await Run(nobody, "get_issues", new { }, success: false)).GetString());
        Assert.Contains("Состояние: active", (await Run(head, "get_issues", new { status = "later" }, success: false)).GetString());
    }
}
