using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OneBase.Application.Abstractions;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Application.Recruitment.Jobs;
using OneBase.Application.Work;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Recruitment;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Этап 8 «HeadHunter AI Search» — сквозной сценарий на подставных HH и модели (настоящий HH и платные вызовы AI в тестах запрещены):
/// вход HH → проверка доступа → поиск по расписанию (AI-запрос по вакансии) → без дублей → AI-оценка в очереди (с разрешением на данные HH) →
/// уведомление «90 %+» → список и карточка → платные контакты (отдельное право, подтверждение) → в базу OneBase и к вакансии. Ни одного
/// списания контакта без подтверждения, ни одного сообщения кандидату.
/// </summary>
[Collection(HhTestCollection.Name)]
public class RecruitmentHhEndToEndTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private const string Query = """{"titles":["системный администратор","сисадмин"],"skills":["Active Directory"],"experience":null,"reason":"по обязанностям"}""";

    private static string Analysis(int skills) => $$"""
        {"criteria":[
          {"code":"skills","requirement":"Сети","candidate":"Компьютерные сети","status":"met","points":{{skills}},"quotes":["Компьютерные сети"],"comment":"образование"},
          {"code":"experience","requirement":"от 2 лет","candidate":"4 года","status":"met","points":24,"quotes":["Системный администратор — ООО «Сеть»"],"comment":"стаж"},
          {"code":"duties","requirement":"поддержка","candidate":"сисадмин","status":"met","points":19,"quotes":["ООО «Сеть»"],"comment":"те же задачи"},
          {"code":"practice","requirement":"инструменты","candidate":"ТУИТ","status":"met","points":14,"quotes":["ТУИТ"],"comment":"практика"},
          {"code":"extra","requirement":"Ташкент","candidate":"Ташкент","status":"met","points":9,"quotes":["Ташкент"],"comment":"город"}],
         "requirements":[],"relevantJobs":[1],"skills":[],"summary":"Системный администратор с 4 годами опыта.","strengths":["стаж"],"weaknesses":[],"missing":[],
         "unconfirmed":[],"mismatches":[],"toVerify":["Linux"],"recommendation":"Передать HR","confidence":0.7}
        """;

    [PostgresFact]
    public async Task Hourly_search_ai_score_card_paid_contacts_and_candidate_base_work_together()
    {
        await fixture.ResetAsync();
        typeof(HhQuotaGuard).GetMethod("ClearPauses", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        typeof(HhService).GetMethod("ClearAreas", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        foreach (var clear in new Func<Task>[]
                 {
                     () => db.HhProspects.ExecuteDeleteAsync(), () => db.HhContactOpenings.ExecuteDeleteAsync(), () => db.HhSearchRuns.ExecuteDeleteAsync(),
                     () => db.HhSearchSettings.ExecuteDeleteAsync(), () => db.HhVacancySearches.ExecuteDeleteAsync(), () => db.HhNegotiations.ExecuteDeleteAsync(),
                     () => db.HhConnections.ExecuteDeleteAsync(), () => db.HhApiCalls.ExecuteDeleteAsync(), () => db.RecruitmentJobs.ExecuteDeleteAsync(),
                     () => db.Candidates.ExecuteDeleteAsync(), () => db.Vacancies.ExecuteDeleteAsync(),
                 })
        {
            await clear();
        }

        fixture.Gateway.Script.Clear();
        fixture.Gateway.Calls.Clear();
        if (!await db.Departments.AnyAsync(d => d.Code == "it"))
        {
            db.Departments.Add(new OneBase.Domain.Identity.Department { Code = "it", Name = "ИТ" });
            await db.SaveChangesAsync();
        }

        if (!await db.Users.AnyAsync(u => u.Login == "hh-hr"))
        {
            var role = new OneBase.Domain.Identity.Role { Name = "HR поиска HH" };
            role.Permissions.Add(new OneBase.Domain.Identity.RolePermission { Code = OneBase.Application.Security.Permissions.HrRecruitmentManage });
            var user = new OneBase.Domain.Identity.User { Login = "hh-hr", FullName = "HR" };
            user.Roles.Add(new OneBase.Domain.Identity.UserRole { Role = role });
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var fake = new FakeHh();
        var type = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!;
        var guard = new HhQuotaGuard(db, fixture.Clock, NullLogger<HhQuotaGuard>.Instance);
        var hh = new HhService(db, (IHhApi)Activator.CreateInstance(type, new HttpClient(fake))!, guard, sp.GetRequiredService<IDataProtectionProvider>(),
            sp.GetRequiredService<RecruitmentService>(), sp.GetRequiredService<RecruitmentExceptions>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock,
            NullLogger<HhService>.Instance);
        var hr = new RecruitmentContext(fixture.AdminId, true, true, []);
        var manager = hr with { CanOpenHhContacts = true };

        // 1. Вход HH (OAuth: state, код → токены, /me) и «Проверить доступ HH».
        await hh.SaveSettingsAsync(hr, new HhSettingsInput("client-1", "secret-1", "https://onebase.example.com/hr/recruitment/hh/callback", "dev@example.com", true,
            AiOnHhData: true), default);
        var url = await hh.StartConnectAsync(hr, default);
        await hh.CompleteConnectAsync(hr, "code-1", Uri.UnescapeDataString(url.Split("state=")[1].Split('&')[0]), default);
        Assert.True((await hh.AccessAsync(hr, default)).CanSearch);

        // 2. Открытая вакансия и автопоиск.
        var it = (await db.Departments.FirstAsync(d => d.Code == "it")).Id;
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        var vacancy = await recruitment.CreateVacancyAsync(hr, new VacancyInput("Системный администратор", it, "Поддержка серверов и 1С", "Windows Server, Active Directory",
            "5/2", 8_000_000, 12_000_000, "Ташкент", "full", 1, null), default);
        await recruitment.SetVacancyStatusAsync(hr, vacancy.Id, VacancyStatus.Open, default);
        var store = sp.GetRequiredService<HhSearchStore>();
        await store.SaveSettingsAsync(hr, new HhSearchSettingsInput(Enabled: true), default);
        var runner = new HhSearchRunner(db, hh, store, sp.GetRequiredService<HhMatchAnalysis>(), RecruitmentHhContactsTests.Evaluator(db, store, sp),
            sp.GetServices<IHhQueryWriter>(), sp.GetRequiredService<RecruitmentExceptions>(),
            sp.GetRequiredService<UserNotifier>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock, NullLogger<HhSearchRunner>.Instance);

        // 3. Час пришёл: AI-запрос по вакансии, поиск, приём, AI-оценки — в очередь.
        fixture.Gateway.Script.Enqueue(_ => Query);
        Assert.True(await runner.TickAsync(default));
        var run = Assert.Single(await runner.RunsAsync(5, default));
        Assert.Equal((nameof(HhSearchRunStatus.Done), 2, 2, 2), (run.Status, run.Found, run.New, run.Analyzed));
        Assert.Contains(fake.Requests, r => Uri.UnescapeDataString(r.Url).Contains("text=\"системный администратор\" OR сисадмин"));

        // 4. Очередь: AI-оценка, итог Match Score (s1 — 93 %, s2 — 78 %), уведомление HR о 90 %+.
        fixture.Gateway.Script.Enqueue(_ => Analysis(28));
        fixture.Gateway.Script.Enqueue(_ => Analysis(10));
        await fixture.Services.GetRequiredService<RecruitmentJobRunner>().DrainAsync(default);
        db.ChangeTracker.Clear();
        var scores = await db.HhMatches.AsNoTracking().OrderByDescending(m => m.Score).Select(m => m.Score).ToListAsync();
        Assert.Equal(new int?[] { 93, 78 }, scores);
        Assert.True(await db.UserNotifications.AnyAsync(n => n.Title.StartsWith("HH: кандидат 93%")));

        // 5. Список и карточка: лучший — первым; открытие карточки — в историю; ФИО скрыто до контактов.
        var prospects = new HhProspects(db, store, hh, sp.GetRequiredService<HhMatchAnalysis>(), RecruitmentHhContactsTests.Evaluator(db, store, sp), recruitment, guard,
            sp.GetRequiredService<IAuditLogger>(), fixture.Clock);
        var page = await prospects.ListAsync(hr, new HhProspectQuery(), default);
        Assert.Equal((2, 1), (page.Kpis.Total, page.Kpis.High));
        var best = page.Items[0];
        Assert.Equal((93, (string?)null, ContactUnlockEligibility.Eligible), (best.Match!.Score, best.Name, best.Match.Eligibility));
        var card = await prospects.ViewAsync(manager, best.Id, default);
        Assert.True(card.CanOpenContacts);
        Assert.Null(card.Contacts);

        // 6. Платные контакты: без права — нельзя; с правом — окно подтверждения, один запрос, контакты в карточке и списке.
        Assert.False((await prospects.ViewAsync(hr, best.Id, default)).CanOpenContacts);
        var contacts = new HhContacts(db, store, RecruitmentHhContactsTests.Evaluator(db, store, sp), hh, guard, sp.GetRequiredService<IAuditLogger>(), fixture.Clock,
            NullLogger<HhContacts>.Instance);
        Assert.Equal(0, fake.Requests.Count(r => r.Url.Contains("with_contact", StringComparison.Ordinal))); // поиск и AI контакты не открывают
        var quote = await contacts.QuoteAsync(manager, best.Id, vacancy.Id, default);
        Assert.Equal((true, "передать HR"), (quote.CanOpen, quote.Recommendation));
        var opened = await contacts.OpenAsync(manager, best.Id, vacancy.Id, default);
        Assert.Equal("Opened", opened.Status);
        Assert.Equal(1, fake.Requests.Count(r => r.Url.Contains("with_contact", StringComparison.Ordinal)));
        db.ChangeTracker.Clear();
        Assert.Equal("Иванов Алексей", (await prospects.ListAsync(hr, new HhProspectQuery(), default)).Items.Single(i => i.Id == best.Id).Name);

        // 7. В базу OneBase и к вакансии: кандидат с телефоном и почтой из HH, отклик на вакансию; кандидату ничего не отправлено.
        var candidateId = await prospects.AddToBaseAsync(hr, best.Id, new HhAddToBaseInput(vacancy.Id), default);
        db.ChangeTracker.Clear();
        var candidate = await db.Candidates.AsNoTracking().Include(c => c.Contacts).Include(c => c.Applications).SingleAsync(c => c.Id == candidateId);
        Assert.Equal("Иванов Алексей", candidate.FullName);
        Assert.Equal(2, candidate.Contacts.Count);
        Assert.Equal(vacancy.Id, Assert.Single(candidate.Applications).VacancyId);
        Assert.Empty(await db.TelegramOutgoingMessages.AsNoTracking().ToListAsync());

        // Журнал запросов HH: каждая платная операция — кнопкой HR; автоматически — только бесплатные и поиск по разрешению.
        var calls = await db.HhApiCalls.AsNoTracking().Where(c => c.Allowed).ToListAsync();
        Assert.All(calls.Where(c => c.Cost == HhOperations.Paid), c => Assert.Equal("manual", c.Trigger));
        Assert.DoesNotContain(calls, c => c.Trigger == "auto" && c.Cost is HhOperations.Paid or HhOperations.Limit);
    }
}
