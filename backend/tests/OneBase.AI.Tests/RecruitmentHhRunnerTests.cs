using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Application.Work;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Recruitment;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Этап 4 «HeadHunter AI Search» — поиск по расписанию на подставном HH: каждая открытая вакансия отдельно (запрос по названию и городу,
/// регион — из справочника HH), без дублей между вакансиями и запусками, следующий проход — только новые с прошлого (date_from), прогресс по
/// вакансиям и продолжение после перезапуска, один запуск за раз, «Остановить», нет доступа / нет услуги / «подождите» — понятная остановка
/// без расхода, временная ошибка — повтор, полные резюме автоматически — только в пределах суточного числа, уведомления HR.
/// </summary>
[Collection(HhTestCollection.Name)]
public class RecruitmentHhRunnerTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private sealed record Ctx(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, HhSearchStore Store, HhSearchRunner Runner, FakeHh Fake, Guid A, Guid B,
        Guid Hidden) : IDisposable
    {
        public void Dispose() => Scope.Dispose();
    }

    private async Task<Ctx> StartAsync()
    {
        await fixture.ResetAsync();
        typeof(HhQuotaGuard).GetMethod("ClearPauses", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        typeof(HhService).GetMethod("ClearAreas", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        typeof(HhSearchRunner).GetField("RetryDelays", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, new[] { TimeSpan.Zero, TimeSpan.Zero });
        var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        await db.HhProspects.ExecuteDeleteAsync();
        await db.HhSearchRuns.ExecuteDeleteAsync();
        await db.HhSearchSettings.ExecuteDeleteAsync();
        await db.HhVacancySearches.ExecuteDeleteAsync();
        await db.HhNegotiations.ExecuteDeleteAsync();
        await db.HhConnections.ExecuteDeleteAsync();
        await db.HhApiCalls.ExecuteDeleteAsync();
        await db.RecruitmentExceptions.ExecuteDeleteAsync();
        await db.UserNotifications.Where(n => n.Title.StartsWith("HH:")).ExecuteDeleteAsync();
        await db.Candidates.ExecuteDeleteAsync();
        await db.Vacancies.ExecuteDeleteAsync();
        if (!await db.Departments.AnyAsync(d => d.Code == "it"))
        {
            db.Departments.Add(new OneBase.Domain.Identity.Department { Code = "it", Name = "ИТ" });
            await db.SaveChangesAsync();
        }

        // Сотрудник HR с правом «Подбор: управление» — получатель уведомлений о найденных.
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
        var api = (IHhApi)Activator.CreateInstance(type, new HttpClient(fake))!;
        var hh = new HhService(db, api, new HhQuotaGuard(db, fixture.Clock, NullLogger<HhQuotaGuard>.Instance), sp.GetRequiredService<IDataProtectionProvider>(),
            sp.GetRequiredService<RecruitmentService>(), sp.GetRequiredService<RecruitmentExceptions>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock,
            NullLogger<HhService>.Instance);
        var hr = new RecruitmentContext(fixture.AdminId, true, true, []);
        await hh.SaveSettingsAsync(hr, new HhSettingsInput("client-1", "secret-1", "https://onebase.example.com/hr/recruitment/hh/callback", "dev@example.com", true), default);
        var url = await hh.StartConnectAsync(hr, default);
        await hh.CompleteConnectAsync(hr, "code-1", Uri.UnescapeDataString(url.Split("state=")[1].Split('&')[0]), default);

        var it = (await db.Departments.FirstAsync(d => d.Code == "it")).Id;
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        async Task<Guid> Vacancy(string title, string? city, bool open = true)
        {
            var v = await recruitment.CreateVacancyAsync(hr, new VacancyInput(title, it, "Поддержка", "Опыт от года", "5/2", 6_000_000, 9_000_000, city, "full", 1, null), default);
            if (open)
            {
                await recruitment.SetVacancyStatusAsync(hr, v.Id, VacancyStatus.Open, default);
            }

            return v.Id;
        }

        var a = await Vacancy("Системный администратор (офис)", "Ташкент");
        var b = await Vacancy("Инженер техподдержки", null);
        await Vacancy("Черновик: бухгалтер", "Ташкент", open: false);
        var hidden = await Vacancy("Водитель", "Ташкент");
        var store = sp.GetRequiredService<HhSearchStore>();
        await store.SaveVacancySearchAsync(hr, hidden, new HhVacancySearchInput(Enabled: false), default);
        await store.SaveSettingsAsync(hr, new HhSearchSettingsInput(Enabled: true), default);
        // Без AI-запроса (writers пусто): запрос — по названию и городу; AI-оценка — без разрешения на данные HH (флаг выключен) — «пропущено».
        var runner = new HhSearchRunner(db, hh, store, sp.GetRequiredService<HhMatchAnalysis>(), RecruitmentHhContactsTests.Evaluator(db, store, sp), [],
            sp.GetRequiredService<RecruitmentExceptions>(),
            sp.GetRequiredService<UserNotifier>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock, NullLogger<HhSearchRunner>.Instance);
        return new Ctx(scope, db, hr, store, runner, fake, a, b, hidden);
    }

    private static List<string> Searches(FakeHh fake, int skip = 0) =>
        fake.Requests.Skip(skip).Where(r => r.Url.Contains("/resumes?", StringComparison.Ordinal)).Select(r => Uri.UnescapeDataString(r.Url)).ToList();

    [Fact]
    public void Rules_query_uses_the_vacancy_title_and_area()
    {
        var q = HhSearchRules.RulesQuery("Водитель-экспедитор (категория C) #V12", "2759")!;
        Assert.Equal(("Водитель-экспедитор", "all", "title"), (q.Texts[0].Text, q.Texts[0].Logic, q.Texts[0].Field));
        Assert.Equal(("2759", "living_or_relocation"), (Assert.Single(q.Areas!), q.Relocation));
        Assert.Null(HhSearchRules.RulesQuery(" (—) ", null));
        Assert.Empty(HhSearchRules.RulesQuery("Кладовщик", null)!.Areas!);
    }

    [PostgresFact]
    public async Task Scheduled_run_searches_each_open_vacancy_separately_without_duplicates()
    {
        using var c = await StartAsync();

        Assert.True(await c.Runner.DueAsync(default));
        Assert.True(await c.Runner.TickAsync(default));
        var run = Assert.Single(await c.Runner.RunsAsync(10, default));
        Assert.Equal(("auto", nameof(HhSearchRunStatus.Done), 2, 2, 4, 2, 0, 0), (run.Trigger, run.Status, run.Vacancies, run.VacanciesDone, run.Found, run.New, run.Errors,
            run.FullResumes));
        Assert.Equal(new[] { c.A, c.B }.OrderBy(x => x), run.Details.Select(d => d.VacancyId).OrderBy(x => x));

        // По каждой вакансии — свой запрос: название без пояснения в скобках; регион — город вакансии из справочника HH или вся страна.
        var searches = Searches(c.Fake);
        Assert.Equal(2, searches.Count);
        Assert.Contains(searches, s => s.Contains("text=Системный администратор&text.logic=all&text.field=title") && s.Contains("area=2759"));
        Assert.Contains(searches, s => s.Contains("text=Инженер техподдержки") && s.Contains("area=97"));
        // Первый проход — только свежие (07.12): обновлённые за 60 дней и с допущенными статусами поиска работы; статус — в выдаче.
        var freshFrom = DateTimeOffset.UtcNow.AddDays(-60).ToOffset(TimeSpan.FromHours(5)).ToString("yyyy-MM-dd");
        Assert.All(searches, s => Assert.Contains($"date_from={freshFrom}T", s));
        Assert.All(searches, s => Assert.Contains("job_search_status=active_search&job_search_status=looking_for_offers&job_search_status=has_job_offer", s));
        Assert.All(searches, s => Assert.Contains("with_job_search_status=true", s));
        Assert.All(searches, s => Assert.DoesNotContain("not_looking_for_job", s));
        Assert.DoesNotContain(searches, s => s.Contains("Водитель") || s.Contains("бухгалтер")); // выключенная и неоткрытая — не ищутся

        // Один человек — одна карточка, на каждую вакансию — своё соответствие.
        Assert.Equal(2, await c.Db.HhProspects.CountAsync());
        Assert.Equal(4, await c.Db.HhMatches.CountAsync());
        var config = await c.Db.HhVacancySearches.AsNoTracking().SingleAsync(v => v.VacancyId == c.A);
        Assert.Equal((HhVacancySearchStatus.Done, "rules", 2, 2), (config.Status, config.QueryOrigin, config.LastFound, config.LastNew));
        Assert.NotNull(config.SearchedUntil);

        // HR уведомлён сводкой; по расписанию следующий запуск — через интервал.
        var hrUser = await c.Db.Users.Where(u => u.Login == "hh-hr").Select(u => u.Id).SingleAsync();
        var note = await c.Db.UserNotifications.AsNoTracking().SingleAsync(n => n.RecipientId == hrUser && n.Title.StartsWith("HH:"));
        // Новые люди — только по вакансии A (по B нашлись те же люди): уведомление ведёт прямо к ней.
        Assert.Equal(("HH: найдено новых кандидатов — 2", $"/hr/recruitment/hh-search?vacancy={c.A}"), (note.Title, note.Link));
        Assert.Contains("Системный администратор (офис) — 2", note.Body);
        Assert.False(await c.Runner.DueAsync(default));
        Assert.False(await c.Runner.TickAsync(default));

        // Следующий проход (кнопкой HR) — только новые и обновлённые с прошлого раза; те же люди — без новых карточек.
        var sent = c.Fake.Requests.Count;
        var manual = await c.Runner.StartAsync(c.Hr.UserId, null, default);
        await c.Runner.ExecuteAsync(manual.Id, default);
        var second = await c.Runner.RunAsync(manual.Id, default);
        Assert.Equal(("manual", 0, 4), (second.Trigger, second.New, second.Found));
        Assert.All(Searches(c.Fake, sent), s => Assert.Contains("date_from=", s));
        Assert.Equal(2, await c.Db.HhProspects.CountAsync());
        Assert.Equal(4, await c.Db.HhMatches.CountAsync());

        // HR правит запрос вакансии — поиск идёт по нему, а не по названию.
        await c.Store.SaveVacancySearchAsync(c.Hr, c.A, new HhVacancySearchInput(Query: new HhResumeQuery([new HhSearchText("Active Directory", "all", "skills")])), default);
        sent = c.Fake.Requests.Count;
        var byHr = await c.Runner.StartAsync(c.Hr.UserId, c.A, default);
        await c.Runner.ExecuteAsync(byHr.Id, default);
        Assert.Contains("text=Active Directory&text.logic=all&text.field=skills", Assert.Single(Searches(c.Fake, sent)));
    }

    [PostgresFact]
    public async Task Stale_resumes_and_people_not_looking_for_a_job_are_not_taken_from_the_search()
    {
        using var c = await StartAsync();
        // HH всё же вернул: s1 — «Не ищет работу», s2 — резюме обновлялось 5 месяцев назад. Оба не заводятся.
        c.Fake.ResumeJobStatus["s1"] = "not_looking_for_job";
        c.Fake.ResumeUpdatedAt["s2"] = DateTimeOffset.UtcNow.AddDays(-150).ToOffset(TimeSpan.FromHours(5)).ToString("yyyy-MM-dd'T'HH:mm:sszzz").Remove(22, 1);
        await c.Runner.TickAsync(default);
        Assert.Equal(0, await c.Db.HhProspects.CountAsync());

        // HR расширил срок до 180 дней — s2 подходит; «не ищет» — по-прежнему нет. Статус поиска работы сохранён у человека и резюме.
        await c.Store.SaveSettingsAsync(c.Hr, new HhSearchSettingsInput(MaxResumeAgeDays: 180), default);
        c.Db.ChangeTracker.Clear(); // настройки и запуск — разные запросы
        var run = await c.Runner.StartAsync(c.Hr.UserId, c.A, default);
        await c.Runner.ExecuteAsync(run.Id, default);
        var person = await c.Db.HhProspects.AsNoTracking().SingleAsync();
        Assert.Equal(("active_search", "active_search"), (person.JobSearchStatus, (await c.Db.HhProspectResumes.AsNoTracking().SingleAsync()).JobSearchStatus));
        Assert.Contains($"date_from={DateTimeOffset.UtcNow.AddDays(-180).ToOffset(TimeSpan.FromHours(5)):yyyy-MM-dd}T", Uri.UnescapeDataString(c.Fake.ResumeQueries[^1]));

        // Срок — от 7 до 180 дней; «не ищет работу» допустить нельзя, пустой список — тоже.
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Store.SaveSettingsAsync(c.Hr, new HhSearchSettingsInput(MaxResumeAgeDays: 365), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Store.SaveSettingsAsync(c.Hr,
            new HhSearchSettingsInput(JobSearchStatuses: ["active_search", "not_looking_for_job"]), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Store.SaveSettingsAsync(c.Hr, new HhSearchSettingsInput(JobSearchStatuses: []), default));
        var view = await c.Store.SettingsViewAsync(c.Hr, default);
        Assert.Equal(180, view.MaxResumeAgeDays);
        Assert.Equal(["active_search", "looking_for_offers", "has_job_offer"], view.JobSearchStatuses!);
    }

    [PostgresFact]
    public async Task One_run_at_a_time_stop_button_and_resume_after_restart()
    {
        using var c = await StartAsync();

        var run = await c.Runner.StartAsync(c.Hr.UserId, null, default);
        await Assert.ThrowsAsync<FieldConflictException>(() => c.Runner.StartAsync(null, null, default));
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Runner.StartAsync(c.Hr.UserId, Guid.NewGuid(), default));

        // «Остановить» до начала (фоновый поиск запуск ещё не взял) — закрыт сразу, ни одного запроса поиска.
        var stopped = await c.Runner.StopAsync(run.Id, c.Hr.UserId, default);
        Assert.Equal((nameof(HhSearchRunStatus.Stopped), "Остановлено HR до начала поиска."), (stopped.Status, stopped.Message));
        await c.Runner.ExecuteAsync(run.Id, default);
        Assert.Equal((nameof(HhSearchRunStatus.Stopped), 0), ((await c.Runner.RunAsync(run.Id, default)).Status, (await c.Runner.RunAsync(run.Id, default)).VacanciesDone));
        Assert.Empty(Searches(c.Fake));

        // Запуск уже идёт (есть признаки жизни) — «Остановить» ставит флаг: запуск останавливается перед следующей вакансией.
        var going = await c.Runner.StartAsync(c.Hr.UserId, null, default);
        await c.Db.HhSearchRuns.Where(r => r.Id == going.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.HeartbeatAt, DateTimeOffset.UtcNow));
        Assert.Equal((nameof(HhSearchRunStatus.Running), true), ((await c.Runner.StopAsync(going.Id, c.Hr.UserId, default)).Status,
            (await c.Runner.RunAsync(going.Id, default)).StopRequested));
        await c.Runner.ExecuteAsync(going.Id, default);
        var halted = await c.Runner.RunAsync(going.Id, default);
        Assert.Equal((nameof(HhSearchRunStatus.Stopped), 0), (halted.Status, halted.VacanciesDone));
        Assert.Contains("Остановлено HR", halted.Message);
        Assert.Empty(Searches(c.Fake));

        // Перезапуск сервера посреди запуска: вакансия A уже пройдена (прогресс сохранён) — продолжается только B.
        c.Db.HhSearchRuns.Add(new HhSearchRun
        {
            Status = HhSearchRunStatus.Running, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-20), HeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-15), VacanciesDone = 1,
            DetailsJson = $$"""[{"vacancyId":"{{c.A}}","code":"V1","title":"Системный администратор (офис)","status":"Done","found":2,"new":2,"updated":0,"full":0}]""",
        });
        await c.Db.SaveChangesAsync();
        Assert.True(await c.Runner.TickAsync(default));
        var resumed = (await c.Runner.RunsAsync(10, default)).First(r => r.Id != run.Id && r.Id != going.Id);
        Assert.Equal((nameof(HhSearchRunStatus.Done), 2, 2), (resumed.Status, resumed.VacanciesDone, resumed.Details.Count));
        Assert.Contains("text=Инженер техподдержки", Assert.Single(Searches(c.Fake)));
    }

    [PostgresFact]
    public async Task No_access_no_service_or_wait_request_stop_the_run_with_a_clear_reason()
    {
        using var c = await StartAsync();

        // Нет доступа к поиску по базе (услуга не куплена) — запуск пропущен, в HH поиск не уходит, HR — в центре исключений.
        c.Fake.SearchAccess = false;
        await c.Runner.TickAsync(default);
        var skipped = Assert.Single(await c.Runner.RunsAsync(10, default));
        Assert.Equal(nameof(HhSearchRunStatus.Skipped), skipped.Status);
        Assert.Contains("Нет доступа к поиску по базе резюме HH", skipped.Message);
        Assert.Empty(Searches(c.Fake));
        Assert.True(await c.Db.RecruitmentExceptions.AnyAsync(e => e.Kind == "hh" && e.DedupKey == "hh:search:access"));

        // Доступ есть, но HH ответил «нужна оплата» — запуск останавливается на первой вакансии; общий предохранитель (отклики) не срабатывает.
        c.Fake.SearchAccess = true;
        await c.Db.HhSearchSettings.ExecuteUpdateAsync(u => u.SetProperty(s => s.AccessJson, (string?)null));
        c.Db.ChangeTracker.Clear();
        c.Fake.Search = "payment";
        var paid = await c.Runner.StartAsync(c.Hr.UserId, null, default);
        await c.Runner.ExecuteAsync(paid.Id, default);
        var failed = await c.Runner.RunAsync(paid.Id, default);
        Assert.Equal((nameof(HhSearchRunStatus.Failed), 1), (failed.Status, failed.VacanciesDone));
        Assert.Contains("Остановлено", failed.Message);
        Assert.Single(Searches(c.Fake));
        Assert.Null((await c.Db.HhConnections.AsNoTracking().SingleAsync()).GuardTrippedAt);
        Assert.True(await c.Db.RecruitmentExceptions.AnyAsync(e => e.Kind == "hh" && e.DedupKey == "hh:search"));

        // HH попросил подождать (429 + Retry-After): вторая вакансия в HH не идёт — запуск остановлен с причиной.
        c.Fake.Search = "busy";
        var sent = c.Fake.Requests.Count;
        var busy = await c.Runner.StartAsync(c.Hr.UserId, null, default);
        await c.Runner.ExecuteAsync(busy.Id, default);
        var waited = await c.Runner.RunAsync(busy.Id, default);
        Assert.Equal(nameof(HhSearchRunStatus.Failed), waited.Status);
        Assert.Contains("подождать", waited.Message);
        Assert.Single(Searches(c.Fake, sent));
    }

    [PostgresFact]
    public async Task Temporary_errors_are_retried_and_auto_full_resumes_stay_within_the_daily_number()
    {
        using var c = await StartAsync();
        c.Fake.ViewFoundAccess = true;
        c.Fake.SearchFailures = 1; // HH один раз ответил 503
        await c.Store.SaveSettingsAsync(c.Hr, new HhSearchSettingsInput(AutoFullResumesPerDay: 1), default);

        var run = await c.Runner.StartAsync(c.Hr.UserId, c.A, default);
        await c.Runner.ExecuteAsync(run.Id, default);
        var done = await c.Runner.RunAsync(run.Id, default);
        Assert.Equal((nameof(HhSearchRunStatus.Done), 2, 1, 0), (done.Status, done.Found, done.FullResumes, done.Errors));
        Assert.Equal(2, Searches(c.Fake).Count); // 503 + повтор

        // Полное резюме — одно (суточное число «автоматически» = 1): s1 загружено, s2 — нет (в HH не уходило).
        Assert.True((await c.Db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s1")).Full);
        Assert.False((await c.Db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s2")).Full);
        Assert.DoesNotContain(c.Fake.Requests, r => r.Url.StartsWith("https://api.hh.ru/resumes/s2", StringComparison.Ordinal));
        Assert.DoesNotContain(c.Fake.Requests, r => r.Url.Contains("with_contact", StringComparison.Ordinal));
        var s1 = await c.Db.HhProspectResumes.AsNoTracking().Where(r => r.ResumeId == "s1").Select(r => r.Id).SingleAsync();
        var match = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.VacancyId == c.A && m.ResumeRowId == s1);
        Assert.Equal((HhAnalysisStatus.Skipped, HhMatchAnalysis.NoConsent), (match.AnalysisStatus, match.AnalysisNote)); // AI — только с разрешением
        Assert.Equal(0, done.Analyzed);
    }
}
