using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OneBase.Api.Auth;
using OneBase.Api.Controllers;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Application.Security;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Recruitment;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Этап 2 «HeadHunter AI Search» — слой API HH на подставном HH по спецификации: «Проверить доступ HH» (только бесплатные справочные методы),
/// поиск по базе — только по разрешению OneBase и в пределах суточного числа, ответ «нет услуги / лимит» приостанавливает только поиск (отклики
/// продолжают загружаться), 429 + Retry-After — пауза, полное резюме без защищённых признаков и без ссылок со списанием, контакты — только
/// кнопкой HR с подтверждением; скрытые контакты не открываются.
/// </summary>
[Collection(HhTestCollection.Name)]
public class RecruitmentHhSearchTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly string[] Protected = ["\"age\"", "\"birth_date\"", "\"gender\"", "\"photo\"", "\"citizenship\"", "\"contact\"", "with_contact"];

    private async Task<(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, HhService Hh, FakeHh Fake)> StartAsync()
    {
        await fixture.ResetAsync();
        typeof(HhQuotaGuard).GetMethod("ClearPauses", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        await db.HhNegotiations.ExecuteDeleteAsync();
        await db.HhConnections.ExecuteDeleteAsync();
        await db.HhApiCalls.ExecuteDeleteAsync();
        await db.RecruitmentExceptions.ExecuteDeleteAsync();
        await db.HhSearchSettings.ExecuteDeleteAsync();
        await db.Candidates.ExecuteDeleteAsync();
        await db.Vacancies.ExecuteDeleteAsync();
        if (!await db.Departments.AnyAsync(d => d.Code == "sales"))
        {
            db.Departments.Add(new OneBase.Domain.Identity.Department { Code = "sales", Name = "Продажи" });
            await db.SaveChangesAsync();
        }

        var fake = new FakeHh();
        var type = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!;
        var api = (IHhApi)Activator.CreateInstance(type, new HttpClient(fake))!;
        var hh = new HhService(db, api, new HhQuotaGuard(db, fixture.Clock, NullLogger<HhQuotaGuard>.Instance), sp.GetRequiredService<IDataProtectionProvider>(),
            sp.GetRequiredService<RecruitmentService>(), sp.GetRequiredService<RecruitmentExceptions>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock,
            NullLogger<HhService>.Instance);
        var hr = new RecruitmentContext(fixture.AdminId, true, true, []);
        await hh.SaveSettingsAsync(hr, new HhSettingsInput("client-1", "secret-1", "https://onebase.example.com/hr/recruitment/hh/callback", "dev@example.com", true), default);
        var url = await hh.StartConnectAsync(hr, default);
        await hh.CompleteConnectAsync(hr, "code-1", Uri.UnescapeDataString(url.Split("state=")[1].Split('&')[0]), default);
        return (scope, db, hr, hh, fake);
    }

    private static HhResumeQuery Query() =>
        new([new HhSearchText("системный администратор", "all", "title", "all_time"), new HhSearchText("Active Directory", "any", "skills,experience", "last_three_years")],
            ["2759"], "living_or_relocation", ["between3And6"], 6_000_000, 12_000_000, "UZS", "publication_time", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));

    /// <summary>
    /// «Настройки → Интеграции → HR → HH.uz»: состояние на плитке интеграции — подключено, ошибка (предохранитель или сбой загрузки), выключено,
    /// не настроено (после «Отключить» и без строки настроек — строку не создаёт); страницу открывают администратор интеграций и HR-управление.
    /// </summary>
    [PostgresFact]
    public async Task Integration_card_status_follows_connection_and_admin_of_integrations_can_configure()
    {
        var (scope, db, hr, hh, fake) = await StartAsync();
        using var _ = scope;
        var requests = fake.Requests.Count;
        Assert.Equal(("connected", (DateTimeOffset?)null), await hh.IntegrationStatusAsync(default));

        var row = await db.HhConnections.SingleAsync();
        (row.LastSyncAt, row.LastSyncOk) = (fixture.Clock.GetUtcNow(), true);
        await db.SaveChangesAsync();
        Assert.Equal(("connected", row.LastSyncAt), await hh.IntegrationStatusAsync(default));

        (row.GuardTrippedAt, row.GuardReason) = (fixture.Clock.GetUtcNow(), "billing");
        await db.SaveChangesAsync();
        Assert.Equal("error", (await hh.IntegrationStatusAsync(default)).Status);

        (row.GuardTrippedAt, row.GuardReason, row.Enabled) = (null, null, false);
        await db.SaveChangesAsync();
        Assert.Equal("disabled", (await hh.IntegrationStatusAsync(default)).Status);

        await hh.DisconnectAsync(hr, default);
        Assert.Equal(("not_configured", (DateTimeOffset?)null), await hh.IntegrationStatusAsync(default));
        await db.HhConnections.ExecuteDeleteAsync();
        Assert.Equal("not_configured", (await hh.IntegrationStatusAsync(default)).Status);
        Assert.False(await db.HhConnections.AnyAsync());
        Assert.Equal(requests, fake.Requests.Count); // состояние — только из базы, без запросов к HH

        static ClaimsPrincipal User(params string[] permissions) =>
            new(new ClaimsIdentity(permissions.Select(p => new Claim(OneBaseClaims.Permission, p)), "test"));
        Assert.True(HhIntegrationController.CanConfigure(User(Permissions.IntegrationsManage)));
        Assert.True(HhIntegrationController.CanConfigure(User(Permissions.HrRecruitmentManage)));
        Assert.False(HhIntegrationController.CanConfigure(User(Permissions.HrRecruitmentRead, Permissions.HrRecruitmentHhContacts)));
    }

    [PostgresFact]
    public async Task Access_check_uses_only_free_reference_methods()
    {
        var (scope, db, hr, hh, fake) = await StartAsync();
        using var _ = scope;

        var access = await hh.AccessAsync(hr, default);
        Assert.Equal((true, false, false, 9950), (access.CanSearch, access.CanViewFound, access.UnlimitedApi, access.PackageLeft));
        Assert.Equal("m1", access.ManagerId);
        Assert.Equal(4, access.Access.Count);
        Assert.Equal((97, 48, 2), (access.Limits!.Left, access.Limits.LeftApi, access.Limits.SpendApi));
        Assert.Empty(access.Errors);
        Assert.DoesNotContain(fake.Requests, r => r.Url.Contains("/resumes", StringComparison.Ordinal));
        var calls = await db.HhApiCalls.AsNoTracking().Where(c => c.Trigger == "manual").ToListAsync();
        Assert.All(calls, c => Assert.Equal((true, HhOperations.Free), (c.Allowed, c.Cost)));
        Assert.Contains(calls, c => c.Operation == HhOperations.MethodAccess);
        Assert.Contains(calls, c => c.Operation == HhOperations.PayableServices);
        Assert.Contains(calls, c => c.Operation == HhOperations.ManagerLimits);

        // Последний результат сохраняется для панели «HeadHunter AI Search» — без запроса к HH при каждом открытии.
        var cached = await db.HhSearchSettings.AsNoTracking().SingleAsync();
        Assert.NotNull(cached.AccessCheckedAt);
        using (var json = JsonDocument.Parse(cached.AccessJson!))
        {
            Assert.Equal(9950, json.RootElement.GetProperty("packageLeft").GetInt32());
        }

        // Без права «Подбор: управление» — нельзя.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => hh.AccessAsync(new RecruitmentContext(Guid.NewGuid(), true, false, []), default));
    }

    [PostgresFact]
    public async Task Resume_search_runs_only_by_permit_within_daily_cap_and_strips_protected_data()
    {
        var (scope, db, _, hh, fake) = await StartAsync();
        using var _ = scope;

        // Без разрешения поиска OneBase — в HH ничего не уходит, попытка — в журнале как заблокированная.
        await Assert.ThrowsAsync<HhBlockedException>(() => hh.SearchResumesAsync(Query(), 0, 20, null!, null, default));
        await Assert.ThrowsAsync<HhBlockedException>(() => hh.SearchResumesAsync(Query(), 0, 20, new HhSpendPermit(HhOperations.ResumeViewFound, 10), null, default));
        Assert.DoesNotContain(fake.Requests, r => r.Url.Contains("/resumes", StringComparison.Ordinal));

        // С разрешением (2 запроса в сутки): выдача — краткие резюме; возраст и пол в запрос не попадают и в данных не хранятся.
        var permit = new HhSpendPermit(HhOperations.ResumeSearch, 2);
        var page = await hh.SearchResumesAsync(Query(), 0, 20, permit, null, default);
        Assert.Equal((2, 2), (page.Found, page.Items.Count));
        var request = Uri.UnescapeDataString(fake.Requests.Single(r => r.Url.Contains("/resumes?", StringComparison.Ordinal)).Url);
        foreach (var part in new[]
                 {
                     "text=системный администратор&text.logic=all&text.field=title&text.period=all_time",
                     "text=Active Directory&text.logic=any&text.field=skills,experience&text.period=last_three_years",
                     "area=2759", "relocation=living_or_relocation", "experience=between3And6", "salary_from=6000000", "salary_to=12000000", "currency=UZS",
                     "order_by=publication_time", "date_from=2026-12-01T05:00:00+0500", "page=0", "per_page=20", "host=hh.uz",
                 })
        {
            Assert.Contains(part, request);
        }

        Assert.DoesNotContain("age_", request);
        Assert.DoesNotContain("gender", request);
        var s1 = page.Items[0];
        Assert.False(s1.Full);
        Assert.Equal(("Системный администратор", "Ташкент", 9_000_000, "UZS", 50), (s1.Title, s1.Area, s1.SalaryAmount, s1.SalaryCurrency, s1.ExperienceMonths));
        Assert.Equal(("ООО «Сеть»", "Системный администратор", null), (s1.Jobs[0].Company, s1.Jobs[0].Position, s1.Jobs[0].Description));
        Assert.Equal(("Высшее", "owner-s1", "https://hh.uz/resume/s1", "https://api.hh.ru/resumes/s1"), (s1.EducationLevel, s1.OwnerId, s1.SiteUrl, s1.ApiUrl));
        Assert.Null(s1.FirstName);
        Assert.Empty(s1.Contacts);
        Assert.Equal("https://api.hh.ru/resumes/s1?with_contact=hash-s1", s1.ContactLinks.GetWithContact);
        Assert.False(s1.ContactsHidden);
        Assert.True(page.Items[1].ContactsHidden);
        foreach (var item in page.Items)
        {
            Assert.All(Protected, key => Assert.DoesNotContain(key, item.RawJson));
            using var raw = JsonDocument.Parse(item.RawJson);
            Assert.Equal("Системный администратор", raw.RootElement.GetProperty("title").GetString());
        }

        // Глубже 2000 HH не отдаёт — запрос не уходит.
        var before = fake.Requests.Count;
        Assert.Empty((await hh.SearchResumesAsync(Query(), 20, 100, permit, null, default)).Items);
        Assert.Equal(before, fake.Requests.Count);

        // Суточное число: второй запрос можно, третий — нет (в HH не уходит).
        await hh.SearchResumesAsync(Query(), 0, 20, permit, null, default);
        var blocked = await Assert.ThrowsAsync<HhBlockedException>(() => hh.SearchResumesAsync(Query(), 0, 20, permit, null, default));
        Assert.Contains("Суточное число", blocked.Message);
        Assert.Equal(2, fake.Requests.Count(r => r.Url.Contains("/resumes?", StringComparison.Ordinal)));
        Assert.Equal(HhOperations.Access, (await db.HhApiCalls.AsNoTracking().FirstAsync(c => c.Operation == HhOperations.ResumeSearch && c.Allowed)).Cost);
    }

    [PostgresFact]
    public async Task No_service_or_daily_limit_pauses_only_search_and_responses_keep_syncing()
    {
        var (scope, db, hr, hh, fake) = await StartAsync();
        using var _ = scope;
        var permit = new HhSpendPermit(HhOperations.ResumeSearch, 50);

        // Нет услуги доступа к базе: HH отвечает 403 api_access_payment — ничего не списано; общий предохранитель НЕ срабатывает.
        fake.Search = "payment";
        var ex = await Assert.ThrowsAsync<HhApiException>(() => hh.SearchResumesAsync(Query(), 0, 20, permit, null, default));
        Assert.Equal("api_access_payment", ex.Type);
        Assert.Null((await db.HhConnections.AsNoTracking().SingleAsync()).GuardTrippedAt);

        // Автоматически поиск сутки не повторяется (в HH не уходит) ...
        var sent = fake.Requests.Count;
        var paused = await Assert.ThrowsAsync<HhBlockedException>(() => hh.SearchResumesAsync(Query(), 0, 20, permit, null, default));
        Assert.Contains("Автоматически повторим", paused.Message);
        Assert.Equal(sent, fake.Requests.Count);

        // ... а отклики (бесплатно) продолжают загружаться.
        var sales = (await db.Departments.FirstAsync(d => d.Code == "sales")).Id;
        var vacancy = await scope.ServiceProvider.GetRequiredService<RecruitmentService>().CreateVacancyAsync(hr, new VacancyInput("Водитель-экспедитор", sales,
            "Развозка товара", "Права категории C", "Пн–сб", 6_000_000, 8_000_000, "Ташкент", "full", 1, null), default);
        await scope.ServiceProvider.GetRequiredService<RecruitmentService>().SetVacancyStatusAsync(hr, vacancy.Id, OneBase.Domain.Recruitment.VacancyStatus.Open, default);
        await hh.LinkAsync(hr, vacancy.Id, "9001", default);
        var sync = await hh.SyncAsync(null, default);
        Assert.Equal((2, 0), (sync.Responses, sync.Errors));
        Assert.Contains(fake.Requests.Skip(sent), r => r.Url.StartsWith("https://api.hh.ru/negotiations/response", StringComparison.Ordinal));

        // Кнопкой HR — можно проверить снова (услугу купили): запрос уходит.
        fake.Search = "ok";
        Assert.Equal(2, (await hh.SearchResumesAsync(Query(), 0, 20, permit, fixture.AdminId, default)).Items.Count);

        // Дневной лимит поиска (429 daily_resume_search_limit_exceeded) — тоже только пауза поиска, без предохранителя.
        fake.Search = "limit";
        await Assert.ThrowsAsync<HhApiException>(() => hh.SearchResumesAsync(Query(), 0, 20, permit, null, default));
        await Assert.ThrowsAsync<HhBlockedException>(() => hh.SearchResumesAsync(Query(), 0, 20, permit, null, default));
        Assert.Null((await db.HhConnections.AsNoTracking().SingleAsync()).GuardTrippedAt);

        // Через сутки — снова пробует автоматически.
        fake.Search = "ok";
        fixture.Clock.Now = DateTimeOffset.UtcNow.AddHours(25);
        Assert.Equal(2, (await hh.SearchResumesAsync(Query(), 0, 20, permit, null, default)).Items.Count);
    }

    [PostgresFact]
    public async Task Too_many_requests_respects_retry_after()
    {
        var (scope, _, _, hh, fake) = await StartAsync();
        using var _ = scope;
        var permit = new HhSpendPermit(HhOperations.ResumeSearch, 50);

        fake.Search = "busy";
        var ex = await Assert.ThrowsAsync<HhApiException>(() => hh.SearchResumesAsync(Query(), 0, 20, permit, fixture.AdminId, default));
        Assert.Equal((429, TimeSpan.FromSeconds(120)), (ex.Status, ex.RetryAfter));
        fake.Search = "ok";
        var sent = fake.Requests.Count;
        var wait = await Assert.ThrowsAsync<HhBlockedException>(() => hh.SearchResumesAsync(Query(), 0, 20, permit, fixture.AdminId, default));
        Assert.Contains("подождать", wait.Message);
        Assert.Equal(sent, fake.Requests.Count);

        fixture.Clock.Now = DateTimeOffset.UtcNow.AddSeconds(121);
        Assert.Equal(2, (await hh.SearchResumesAsync(Query(), 0, 20, permit, fixture.AdminId, default)).Items.Count);
    }

    [PostgresFact]
    public async Task Full_resume_needs_its_own_permit_and_contacts_open_only_after_hr_confirmation()
    {
        var (scope, db, hr, hh, fake) = await StartAsync();
        using var _ = scope;
        var found = await hh.SearchResumesAsync(Query(), 0, 20, new HhSpendPermit(HhOperations.ResumeSearch, 5), null, default);
        var s1 = found.Items[0];

        // Полное резюме — только с разрешением на просмотр найденных; суточное число 0 (по умолчанию) — нельзя.
        await Assert.ThrowsAsync<HhBlockedException>(() => hh.FoundResumeAsync(s1.ApiUrl!, new HhSpendPermit(HhOperations.ResumeSearch, 5), null, default));
        await Assert.ThrowsAsync<HhBlockedException>(() => hh.FoundResumeAsync(s1.ApiUrl!, new HhSpendPermit(HhOperations.ResumeViewFound, 0), null, default));
        Assert.DoesNotContain(fake.Requests, r => r.Url.StartsWith("https://api.hh.ru/resumes/s1", StringComparison.Ordinal));

        var view = new HhSpendPermit(HhOperations.ResumeViewFound, 1);
        var full = await hh.FoundResumeAsync(s1.ApiUrl!, view, null, default);
        Assert.True(full.Full);
        Assert.Contains("Active Directory", full.Jobs[0].Description);
        Assert.Equal(new[] { "Active Directory", "Windows Server", "1С" }, full.Skills);
        Assert.Equal("Русский — C2 — В совершенстве", Assert.Single(full.Languages));
        Assert.Contains(full.Education, e => e.Kind == "additional" && e.Name == "MCSA Windows Server");
        Assert.Equal(("готов к переезду", "Самарканд"), (full.Relocation, Assert.Single(full.RelocationAreas)));
        Assert.Equal(("Полная занятость", "Полный день"), (Assert.Single(full.Employments), Assert.Single(full.Schedules)));
        Assert.Equal("https://api.hh.ru/resumes/s1/download/cv.pdf?type=pdf", full.PdfUrl);
        Assert.Empty(full.Contacts);
        Assert.All(Protected, key => Assert.DoesNotContain(key, full.RawJson));
        Assert.DoesNotContain(fake.Requests, r => r.Url.Contains("with_contact", StringComparison.Ordinal));

        // Суточное число просмотров (1) исчерпано — второй не уходит.
        await Assert.ThrowsAsync<HhBlockedException>(() => hh.FoundResumeAsync(s1.ApiUrl!, view, null, default));

        // Ссылку со списанием контакта как «просмотр» не использовать — клиент отклоняет до отправки.
        await Assert.ThrowsAsync<HhApiException>(() => hh.FoundResumeAsync(s1.ContactLinks.GetWithContact!, new HhSpendPermit(HhOperations.ResumeViewFound, 9), null, default));
        Assert.DoesNotContain(fake.Requests, r => r.Url.Contains("with_contact", StringComparison.Ordinal));

        // Контакты: без подтверждения HR — блок; соискатель скрыл телефоны и почту — не открываем (списание без данных).
        await Assert.ThrowsAsync<HhBlockedException>(() => hh.OpenContactsAsync(full, new HhSpendPermit(HhOperations.Contacts, 5), hr.UserId, default));
        await Assert.ThrowsAsync<FieldValidationException>(() => hh.OpenContactsAsync(found.Items[1], new HhSpendPermit(HhOperations.Contacts, 5, Guid.NewGuid()), hr.UserId, default));
        Assert.DoesNotContain(fake.Requests, r => r.Url.Contains("with_contact", StringComparison.Ordinal));

        // С подтверждением — один запрос по ссылке HH; ФИО и контакты — отдельными полями, в RawJson их нет.
        var opened = await hh.OpenContactsAsync(full, new HhSpendPermit(HhOperations.Contacts, 5, Guid.NewGuid()), hr.UserId, default);
        Assert.Equal(("Алексей", "Иванов"), (opened.FirstName, opened.LastName));
        Assert.Equal(new[] { "+998 90 111-22-33", "alexey@example.com" }, opened.Contacts.Select(c => c.Value));
        Assert.All(Protected, key => Assert.DoesNotContain(key, opened.RawJson));
        Assert.DoesNotContain("Алексей", opened.RawJson);
        Assert.Single(fake.Requests, r => r.Url.Contains("with_contact=hash-s1", StringComparison.Ordinal));
        var paid = await db.HhApiCalls.AsNoTracking().SingleAsync(c => c.Operation == HhOperations.Contacts && c.Allowed);
        Assert.Equal((HhOperations.Paid, "manual", fixture.AdminId), (paid.Cost, paid.Trigger, paid.ActorId));
    }
}
