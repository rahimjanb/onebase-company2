using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Recruitment;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>Правила синхронизации вакансий с HH (ТЗ 04.12): смена статуса по состоянию на HH, описание текстом, зарплата, занятость.</summary>
public class HhVacancyRulesTests
{
    [Fact]
    public void Hh_state_changes_move_hh_vacancies_and_only_mark_onebase_ones()
    {
        // Вакансия из HH: закрыли на HH — «Закрыта» и в архив; закрыли для откликов — пауза; снова открыли — активна; снова опубликовали — из архива.
        var archived = HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Open, false, VacancyHhStates.Active, VacancyHhStates.Archived)!;
        Assert.Equal((VacancyStatus.Closed, true, false), (archived.Status!.Value, archived.Archive, archived.Unarchive));
        Assert.Contains("история сохранены", archived.Message);
        var hidden = HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Paused, false, VacancyHhStates.Closed, VacancyHhStates.Hidden)!;
        Assert.Equal((VacancyStatus.Closed, true), (hidden.Status!.Value, hidden.Archive));
        Assert.Equal(VacancyStatus.Paused, HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Open, false, VacancyHhStates.Active, VacancyHhStates.Closed)!.Status);
        Assert.Equal(VacancyStatus.Open, HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Paused, false, VacancyHhStates.Closed, VacancyHhStates.Active)!.Status);
        var restored = HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Closed, true, VacancyHhStates.Archived, VacancyHhStates.Active)!;
        Assert.Equal((VacancyStatus.Open, true), (restored.Status!.Value, restored.Unarchive));

        // Одинаковое состояние и «не найдена» — ничего; уже закрыта и в архиве — только отметка; ручная пауза HR при опубликованной на HH — не трогаем.
        Assert.Null(HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Paused, false, VacancyHhStates.Active, VacancyHhStates.Active));
        Assert.Null(HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Open, false, VacancyHhStates.Active, VacancyHhStates.Missing));
        var stateOnly = HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Closed, true, VacancyHhStates.Archived, VacancyHhStates.Hidden)!;
        Assert.Equal((null, false, false), (stateOnly.Status, stateOnly.Archive, stateOnly.Unarchive));
        Assert.Null(HhVacancyRules.Decide(VacancySource.HeadHunter, VacancyStatus.Closed, false, VacancyHhStates.Active, VacancyHhStates.Closed)!.Status);

        // Вакансия OneBase, связанная с HH: статус не меняется, HR получает сообщение, если на HH закрыли открытую.
        var own = HhVacancyRules.Decide(VacancySource.OneBase, VacancyStatus.Open, false, VacancyHhStates.Active, VacancyHhStates.Archived)!;
        Assert.Equal((null, false, true), (own.Status, own.Archive, own.Notify));
        Assert.False(HhVacancyRules.Decide(VacancySource.OneBase, VacancyStatus.Closed, false, VacancyHhStates.Active, VacancyHhStates.Archived)!.Notify);
    }

    [Fact]
    public void Hh_fields_become_plain_text_soums_and_employment()
    {
        Assert.Equal("Развозка товара по Ташкенту.\n• Права категории C\n• Опыт от 2 лет\n\nГрафик 5/2 & обед",
            HhVacancyRules.TextFromHtml("<p>Развозка товара по <strong>Ташкенту</strong>.</p><ul><li>Права категории C</li><li>Опыт от 2 лет</li></ul><p>График 5/2 &amp;&nbsp;обед</p>"));
        Assert.Equal((6_000_000m, 8_000_000m), HhVacancyRules.SalaryUzs(6_000_000, 8_000_000, "UZS"));
        Assert.Equal((null, null), HhVacancyRules.SalaryUzs(800, 1200, "USD"));
        Assert.Equal("Зарплата на HH: 800–1 200 USD", HhVacancyRules.SalaryNote(800, 1200, "USD"));
        Assert.Equal("Зарплата на HH: от 1 000 USD", HhVacancyRules.SalaryNote(1000, null, "USD"));
        Assert.Null(HhVacancyRules.SalaryNote(6_000_000, null, "UZS"));
        Assert.Equal("full", HhVacancyRules.Employment("FULL", "ON_SITE"));
        Assert.Equal("remote", HhVacancyRules.Employment("FULL", "REMOTE"));
        Assert.Equal("temporary", HhVacancyRules.Employment("project", null));
        Assert.Null(HhVacancyRules.Employment(null, null));
        Assert.NotEqual(HhVacancyRules.Hash("Бухгалтер", "Ташкент", 1, 2, "UZS"), HhVacancyRules.Hash("Бухгалтер", "Ташкент", 1, 3, "UZS"));
    }

    [Fact]
    public void Same_title_and_city_find_a_manual_vacancy_only_when_unambiguous()
    {
        // Регистр, «ё», знаки и пробелы не важны; другой город — другая вакансия.
        Assert.Equal(HhVacancyRules.MatchKey("Торговый  представитель (ТП)", "ташкент"), HhVacancyRules.MatchKey("торговый представитель ТП", "Ташкент"));
        Assert.Equal(HhVacancyRules.MatchKey("Грузчик-ёлка", null), HhVacancyRules.MatchKey("грузчик елка", " "));
        Assert.NotEqual(HhVacancyRules.MatchKey("Водитель", "Ташкент"), HhVacancyRules.MatchKey("Водитель", "Самарканд"));

        // Опубликованная на HH — только черновик, открытая или пауза (не архив); архивная на HH — только закрытая.
        Assert.True(HhVacancyRules.CanLink(VacancyHhStates.Active, VacancyStatus.Draft, false));
        Assert.True(HhVacancyRules.CanLink(VacancyHhStates.Closed, VacancyStatus.Paused, false));
        Assert.False(HhVacancyRules.CanLink(VacancyHhStates.Active, VacancyStatus.Closed, false));
        Assert.False(HhVacancyRules.CanLink(VacancyHhStates.Active, VacancyStatus.Open, true));
        Assert.True(HhVacancyRules.CanLink(VacancyHhStates.Archived, VacancyStatus.Closed, true));
        Assert.False(HhVacancyRules.CanLink(VacancyHhStates.Archived, VacancyStatus.Open, false));

        // Похожих нет — завести; одна и одна — связать; иначе — пропустить.
        Assert.Equal(HhMatchDecision.Import, HhVacancyRules.Match(3, 0));
        Assert.Equal(HhMatchDecision.Link, HhVacancyRules.Match(1, 1));
        Assert.Equal(HhMatchDecision.Skip, HhVacancyRules.Match(2, 1));
        Assert.Equal(HhMatchDecision.Skip, HhVacancyRules.Match(1, 2));
    }
}

/// <summary>
/// ТЗ 04.12 «Единый список вакансий и синхронизация с HeadHunter» — на подставном HH (настоящий HH в тестах запрещён): импорт без дублей,
/// поля OneBase не перезаписываются, статусы по HH, архив с сохранением кандидатов, закрытие на HH из OneBase только с подтверждением HH,
/// ошибки API и журнал синхронизации.
/// </summary>
[Collection(HhTestCollection.Name)]
public class RecruitmentHhVacancySyncTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private sealed record Ctx(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, HhService Hh, FakeHh Fake, RecruitmentService Recruitment, Guid Hr0, Guid Sales);

    private async Task<Ctx> StartAsync()
    {
        await fixture.ResetAsync();
        typeof(HhQuotaGuard).GetMethod("ClearPauses", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        typeof(HhService).GetField("SyncRetryDelays", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, new[] { TimeSpan.Zero, TimeSpan.Zero });
        var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        foreach (var clear in new Func<Task>[]
                 {
                     () => db.VacancyHhEvents.ExecuteDeleteAsync(), () => db.HhNegotiations.ExecuteDeleteAsync(), () => db.HhConnections.ExecuteDeleteAsync(),
                     () => db.HhApiCalls.ExecuteDeleteAsync(), () => db.RecruitmentExceptions.ExecuteDeleteAsync(), () => db.RecruitmentJobs.ExecuteDeleteAsync(),
                     () => db.HhProspects.ExecuteDeleteAsync(), () => db.Candidates.ExecuteDeleteAsync(), () => db.Vacancies.ExecuteDeleteAsync(),
                 })
        {
            await clear();
        }

        foreach (var (code, name) in new[] { ("hr", "HR"), ("sales", "Продажи") })
        {
            if (!await db.Departments.AnyAsync(d => d.Code == code))
            {
                db.Departments.Add(new OneBase.Domain.Identity.Department { Code = code, Name = name });
            }
        }

        await db.SaveChangesAsync();
        var fake = new FakeHh();
        var type = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!;
        var hh = new HhService(db, (IHhApi)Activator.CreateInstance(type, new HttpClient(fake))!, new HhQuotaGuard(db, fixture.Clock, NullLogger<HhQuotaGuard>.Instance),
            sp.GetRequiredService<IDataProtectionProvider>(), sp.GetRequiredService<RecruitmentService>(), sp.GetRequiredService<RecruitmentExceptions>(),
            sp.GetRequiredService<IAuditLogger>(), fixture.Clock, NullLogger<HhService>.Instance);
        var hr = new RecruitmentContext(fixture.AdminId, true, true, []);
        await hh.SaveSettingsAsync(hr, new HhSettingsInput("client-1", "secret-1", "https://onebase.example.com/hr/recruitment/hh/callback", "dev@example.com", true), default);
        var url = await hh.StartConnectAsync(hr, default);
        await hh.CompleteConnectAsync(hr, "code-1", Uri.UnescapeDataString(url.Split("state=")[1].Split('&')[0]), default);
        return new Ctx(scope, db, hr, hh, fake, sp.GetRequiredService<RecruitmentService>(), (await db.Departments.FirstAsync(d => d.Code == "hr")).Id,
            (await db.Departments.FirstAsync(d => d.Code == "sales")).Id);
    }

    private static async Task<Guid> OneBaseVacancyAsync(Ctx c, string title, bool open = true)
    {
        var v = await c.Recruitment.CreateVacancyAsync(c.Hr, new VacancyInput(title, c.Sales, "Описание", "Требования", null, 5_000_000, 7_000_000, "Ташкент", "full", 1, null), default);
        if (open)
        {
            await c.Recruitment.SetVacancyStatusAsync(c.Hr, v.Id, VacancyStatus.Open, default);
        }

        return v.Id;
    }

    private static Task<Vacancy> HhVacancyAsync(Ctx c, string hhId) =>
        c.Db.Vacancies.AsNoTracking().SingleAsync(v => v.HhEmployerId == "777" && v.HhVacancyId == hhId);

    [PostgresFact]
    public async Task Import_creates_hh_vacancies_once_keeps_onebase_fields_and_takes_changes_from_hh()
    {
        var c = await StartAsync();
        using var _ = c.Scope;
        var own = await OneBaseVacancyAsync(c, "Кладовщик");
        c.Fake.HhVacancies["9001"].From = 6_000_000;
        c.Fake.HhVacancies["9001"].To = 8_000_000;
        c.Fake.HhVacancies["9002"] = new FakeHhVacancy("Бухгалтер", "Ташкент") { From = 800, To = 1200, Currency = "USD", State = "closed" };

        // 1–2. Вакансия OneBase и импорт из HH — в одном списке, источник у каждой.
        var first = await c.Hh.SyncAsync(fixture.AdminId, default);
        Assert.Equal((2, 0), (first.Imported, first.Errors));
        c.Db.ChangeTracker.Clear();
        var rows = await c.Recruitment.VacanciesAsync(c.Hr, null, null, default);
        Assert.Equal(3, rows.Count);
        Assert.Equal("OneBase", rows.Single(r => r.Id == own).Source);
        Assert.Equal(2, rows.Count(r => r.Source == "HeadHunter"));

        var driver = await HhVacancyAsync(c, "9001");
        Assert.Equal((VacancySource.HeadHunter, VacancyStatus.Open, VacancyHhStates.Active, c.Hr0), (driver.Source, driver.Status, driver.HhState, driver.DepartmentId));
        Assert.Equal(("Водитель-экспедитор", "Ташкент", 6_000_000m, 8_000_000m, "full"), (driver.Title, driver.City, driver.SalaryFrom!.Value, driver.SalaryTo!.Value, driver.EmploymentType));
        Assert.Equal("Развозка товара по Ташкенту.\n• Права категории C\n• Опыт от 2 лет", driver.Description);
        Assert.Equal("Ключевые навыки: Категория C, Знание города", driver.Requirements);
        Assert.NotNull(driver.HhSyncedAt);
        var accountant = await HhVacancyAsync(c, "9002");
        Assert.Equal((VacancyStatus.Paused, (decimal?)null, "Зарплата на HH: 800–1 200 USD"), (accountant.Status, accountant.SalaryFrom, accountant.Conditions));

        // Импорт не заказывает платные AI-вопросы; в журнале — две строки «импортирована».
        Assert.False(await c.Db.RecruitmentJobs.AnyAsync(j => j.Queue == AiQuestionsService.Queue && (j.RelatedId == driver.Id || j.RelatedId == accountant.Id)));
        Assert.Equal(2, await c.Db.VacancyHhEvents.CountAsync(e => e.Kind == VacancyHhEventKinds.Imported));

        // 3. Повторная синхронизация — без дублей.
        var again = await c.Hh.SyncAsync(null, default);
        Assert.Equal((0, 0), (again.Imported, again.Errors));
        Assert.Equal(3, await c.Db.Vacancies.CountAsync());

        // Поля OneBase (отдел) не перезаписываются; поля HH обновляются, когда изменились на HH.
        await c.Recruitment.UpdateVacancyAsync(c.Hr, driver.Id, new VacancyInput(driver.Title, c.Sales, driver.Description, driver.Requirements, null, driver.SalaryFrom,
            driver.SalaryTo, driver.City, driver.EmploymentType, 2, null), default);
        c.Fake.HhVacancies["9001"].Name = "Водитель категории C";
        c.Fake.HhVacancies["9001"].To = 9_000_000;
        c.Db.ChangeTracker.Clear();
        var changed = await c.Hh.SyncAsync(null, default);
        Assert.Equal(1, changed.Updated);
        driver = await HhVacancyAsync(c, "9001");
        Assert.Equal(("Водитель категории C", 9_000_000m, c.Sales, 2), (driver.Title, driver.SalaryTo!.Value, driver.DepartmentId, driver.Headcount));
        Assert.Contains("название, зарплата", (await c.Db.VacancyHhEvents.AsNoTracking().SingleAsync(e => e.Kind == VacancyHhEventKinds.Updated)).Message);

        // Дубль на уровне базы невозможен: та же пара «работодатель + ID вакансии HH».
        c.Db.Vacancies.Add(new Vacancy { Title = "Дубль", DepartmentId = c.Sales, HhEmployerId = "777", HhVacancyId = "9001", Source = VacancySource.HeadHunter });
        await Assert.ThrowsAsync<DbUpdateException>(() => c.Db.SaveChangesAsync());
        c.Db.ChangeTracker.Clear();

        // Источник не меняется: связь вакансии из HH не перепривязать.
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Hh.LinkAsync(c.Hr, driver.Id, null, default));

        // Импорт выключен — новые вакансии HH не заводятся.
        await c.Hh.SaveImportAsync(c.Hr, new HhImportInput(false, null), default);
        c.Fake.HhVacancies["9005"] = new FakeHhVacancy("Менеджер", "Самарканд");
        Assert.Equal(0, (await c.Hh.SyncAsync(null, default)).Imported);
        Assert.False(await c.Db.Vacancies.AnyAsync(v => v.HhVacancyId == "9005"));
    }

    [PostgresFact]
    public async Task Hh_status_changes_pause_close_archive_and_restore_vacancies_and_keep_candidates()
    {
        var c = await StartAsync();
        using var _ = c.Scope;
        await c.Hh.SyncAsync(null, default);
        var driver = await HhVacancyAsync(c, "9001");
        var candidate = await c.Recruitment.IntakeAsync(new CandidateIntake("Иван Петров", "Ташкент", null, null, [], "hh", "r77", null, driver.Id, "hh"), null, default);
        var openBefore = (await c.Recruitment.NavAsync(c.Hr, default)).OpenVacancies;

        // Закрыли для откликов — пауза; снова открыли — активна.
        c.Fake.HhVacancies["9001"].State = "closed";
        c.Db.ChangeTracker.Clear();
        Assert.Equal(1, (await c.Hh.SyncAsync(null, default)).StatusChanged);
        Assert.Equal(VacancyStatus.Paused, (await HhVacancyAsync(c, "9001")).Status);
        c.Fake.HhVacancies["9001"].State = "active";
        c.Db.ChangeTracker.Clear();
        await c.Hh.SyncAsync(null, default);
        Assert.Equal(VacancyStatus.Open, (await HhVacancyAsync(c, "9001")).Status);

        // 4–5. Закрыли на HH (архив) — в OneBase «Закрыта» и в архиве, из активных ушла.
        c.Fake.HhVacancies["9001"].State = "archived";
        c.Db.ChangeTracker.Clear();
        await c.Hh.SyncAsync(null, default);
        driver = await HhVacancyAsync(c, "9001");
        Assert.Equal((VacancyStatus.Closed, VacancyHhStates.Archived), (driver.Status, driver.HhState));
        Assert.NotNull(driver.ArchivedAt);
        Assert.Equal(openBefore - 1, (await c.Recruitment.NavAsync(c.Hr, default)).OpenVacancies);
        Assert.NotNull((await c.Recruitment.VacanciesAsync(c.Hr, null, null, default)).Single(r => r.Id == driver.Id).ArchivedAt);

        // 6. Кандидат и отклик сохранены, отклик не отклонён, срок хранения не запущен.
        var application = await c.Db.CandidateApplications.AsNoTracking().SingleAsync(a => a.CandidateId == candidate.CandidateId);
        Assert.Equal((driver.Id, ApplicationStage.New), (application.VacancyId, application.Stage));
        Assert.Null((await c.Db.Candidates.AsNoTracking().SingleAsync(x => x.Id == candidate.CandidateId)).RetentionFrom);
        // У импортированной вакансии — и отклики с HH (загружаются той же синхронизацией): все на месте, ни один не отклонён.
        var view = await c.Recruitment.VacancyAsync(c.Hr, driver.Id, default);
        Assert.Contains(view.Applications, a => a.CandidateId == candidate.CandidateId);
        Assert.Equal(3, view.Applications.Count);
        Assert.DoesNotContain(view.Applications, a => a.Stage == nameof(ApplicationStage.Rejected));

        // Удалили на HH — уже закрыта и в архиве: только отметка; снова опубликовали — из архива, активна.
        c.Fake.HhVacancies["9001"].State = "hidden";
        c.Db.ChangeTracker.Clear();
        Assert.Equal(0, (await c.Hh.SyncAsync(null, default)).StatusChanged);
        Assert.Equal(VacancyHhStates.Hidden, (await HhVacancyAsync(c, "9001")).HhState);
        c.Fake.HhVacancies["9001"].State = "active";
        c.Db.ChangeTracker.Clear();
        await c.Hh.SyncAsync(null, default);
        driver = await HhVacancyAsync(c, "9001");
        Assert.Equal((VacancyStatus.Open, (DateTimeOffset?)null), (driver.Status, driver.ArchivedAt));
        Assert.Equal(1, await c.Db.VacancyHhEvents.CountAsync(e => e.VacancyId == driver.Id && e.Kind == VacancyHhEventKinds.Restored));

        // Вакансия OneBase, связанная с HH: закрыли на HH — статус OneBase не меняется, HR получает исключение (один раз).
        var own = await OneBaseVacancyAsync(c, "Экспедитор");
        c.Fake.HhVacancies["9003"] = new FakeHhVacancy("Экспедитор", "Ташкент");
        await c.Hh.LinkAsync(c.Hr, own, "9003", default);
        c.Db.ChangeTracker.Clear();
        await c.Hh.SyncAsync(null, default);
        c.Fake.HhVacancies["9003"].State = "archived";
        c.Db.ChangeTracker.Clear();
        await c.Hh.SyncAsync(null, default);
        await c.Hh.SyncAsync(null, default);
        var ownRow = await c.Db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == own);
        Assert.Equal((VacancySource.OneBase, VacancyStatus.Open, VacancyHhStates.Archived, (DateTimeOffset?)null), (ownRow.Source, ownRow.Status, ownRow.HhState, ownRow.ArchivedAt));
        Assert.Equal(1, await c.Db.RecruitmentExceptions.CountAsync(e => e.Kind == "hh" && e.VacancyId == own));

        // Связанная вакансия, которой на HH нет совсем: «не найдена», статус не меняется, ошибка в журнале — один раз.
        var lost = await OneBaseVacancyAsync(c, "Грузчик");
        c.Fake.HhVacancies["9004"] = new FakeHhVacancy("Грузчик", "Ташкент") { State = "gone" };
        await c.Hh.LinkAsync(c.Hr, lost, "9004", default);
        c.Db.ChangeTracker.Clear();
        var withLost = await c.Hh.SyncAsync(null, default);
        await c.Hh.SyncAsync(null, default);
        var lostRow = await c.Db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == lost);
        Assert.Equal((VacancyStatus.Open, VacancyHhStates.Missing), (lostRow.Status, lostRow.HhState));
        Assert.Contains("не нашёл", lostRow.HhSyncError);
        Assert.True(withLost.Errors > 0);
        Assert.Equal(1, await c.Db.VacancyHhEvents.CountAsync(e => e.VacancyId == lost && e.Error));
    }

    [PostgresFact]
    public async Task Closing_on_hh_counts_only_when_hh_confirms_and_api_errors_go_to_the_sync_log()
    {
        var c = await StartAsync();
        using var _ = c.Scope;
        await c.Hh.SyncAsync(null, default);
        var driver = await HhVacancyAsync(c, "9001");
        await c.Recruitment.SetVacancyStatusAsync(c.Hr, driver.Id, VacancyStatus.Closed, default);

        // HH отказал — успешной синхронизация не считается: ошибка в ответе, журнале и у вакансии; на HH — по-прежнему опубликована.
        c.Fake.Archive = "forbidden";
        var refused = await c.Hh.CloseOnHhAsync(c.Hr, driver.Id, default);
        Assert.False(refused.Confirmed);
        Assert.Contains("не подтвердил", refused.Message);
        c.Db.ChangeTracker.Clear();
        driver = await HhVacancyAsync(c, "9001");
        Assert.Equal((VacancyHhStates.Active, (DateTimeOffset?)null), (driver.HhState, driver.ArchivedAt));
        Assert.Contains("не подтверждено", driver.HhSyncError);
        Assert.True(await c.Db.VacancyHhEvents.AnyAsync(e => e.VacancyId == driver.Id && e.Kind == VacancyHhEventKinds.CloseFailed && e.Error));

        // HH подтвердил (204) — в архиве HH и OneBase; повтор ничего не отправляет.
        c.Fake.Archive = "ok";
        var confirmed = await c.Hh.CloseOnHhAsync(c.Hr, driver.Id, default);
        Assert.True(confirmed.Confirmed);
        c.Db.ChangeTracker.Clear();
        driver = await HhVacancyAsync(c, "9001");
        Assert.Equal((VacancyHhStates.Archived, (string?)null), (driver.HhState, driver.HhSyncError));
        Assert.NotNull(driver.ArchivedAt);
        var puts = c.Fake.Requests.Count(r => r.Method == HttpMethod.Put && r.Url.Contains("/vacancies/archived/9001", StringComparison.Ordinal));
        Assert.True((await c.Hh.CloseOnHhAsync(c.Hr, driver.Id, default)).Confirmed);
        Assert.Equal(puts, c.Fake.Requests.Count(r => r.Method == HttpMethod.Put && r.Url.Contains("/vacancies/archived/9001", StringComparison.Ordinal)));
        Assert.True(await c.Db.HhApiCalls.AnyAsync(x => x.Operation == HhOperations.VacancyArchive && x.Trigger == "manual" && x.Cost == HhOperations.Free));

        // 7. Ошибки API: временный сбой списка — повтор и успех; долгий сбой — ошибка в журнале, остальная синхронизация (отклики) идёт.
        c.Fake.VacancyListFailures = 1;
        Assert.Equal(0, (await c.Hh.SyncAsync(null, default)).Errors);
        c.Fake.VacancyListFailures = 10;
        c.Db.ChangeTracker.Clear();
        var failed = await c.Hh.SyncAsync(null, default);
        Assert.True(failed.Errors > 0);
        Assert.False((await c.Db.HhConnections.AsNoTracking().SingleAsync()).LastSyncOk);
        var log = await c.Hh.SyncLogAsync(c.Hr, null, 50, default);
        Assert.Contains(log, e => e.VacancyId is null && e.Error && e.Message.StartsWith("Список вакансий HH не получен", StringComparison.Ordinal));
        Assert.Contains(log, e => e.VacancyCode == $"V{driver.Number}" && e.Kind == VacancyHhEventKinds.ClosedOnHh);

        // Все запросы к HH для вакансий — бесплатные методы через Quota Guard; закрытие на HH — только кнопкой (manual).
        var calls = await c.Db.HhApiCalls.AsNoTracking().Where(x => x.Operation.StartsWith("vacanc")).ToListAsync();
        Assert.NotEmpty(calls);
        Assert.All(calls, x => Assert.Equal(HhOperations.Free, x.Cost));
        Assert.All(calls.Where(x => x.Operation == HhOperations.VacancyArchive), x => Assert.Equal("manual", x.Trigger));
    }

    private static void HoldVacancyLock(bool hold)
    {
        var gate = (SemaphoreSlim)typeof(HhService).GetField("VacancyLock", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        if (hold)
        {
            Assert.True(gate.Wait(TimeSpan.FromSeconds(5)));
        }
        else
        {
            gate.Release();
        }
    }

    [PostgresFact]
    public async Task Refresh_from_hh_imports_all_managers_and_archive_without_duplicates()
    {
        var c = await StartAsync();
        using var _ = c.Scope;
        var f = c.Fake;
        f.Managers.Add(("m2", "Второй менеджер", true));
        f.Managers.Add(("m3", "Чужой менеджер", false));
        f.HhVacancies["9101"] = new FakeHhVacancy("Кладовщик", "Самарканд") { Manager = "m2" };
        f.HhVacancies["9102"] = new FakeHhVacancy("Бухгалтер", "Ташкент") { Manager = "m2", State = "archived", From = 9_000_000, To = 11_000_000 };
        f.HhVacancies["9103"] = new FakeHhVacancy("Охранник", "Ташкент") { State = "archived" };
        f.HhVacancies["9104"] = new FakeHhVacancy("Секретарь", "Ташкент") { Manager = "m3" };
        f.HhVacancies["9105"] = new FakeHhVacancy("Уборщица", "Ташкент") { State = "hidden" };
        f.HhVacancies["9106"] = new FakeHhVacancy("Торговый  представитель", "ташкент");
        f.HhVacancies["9107"] = new FakeHhVacancy("Грузчик", "Ташкент");
        f.HhVacancies["9108"] = new FakeHhVacancy("Грузчик", "Ташкент");
        f.HhVacancies["9109"] = new FakeHhVacancy("Мерчендайзер", "Ташкент");

        // В OneBase заранее: ТП (открыта) — та же, что 9106; «Грузчик» — один на два таких на HH; «Мерчендайзер» закрыт давно — не та же, что новая.
        var agent = await OneBaseVacancyAsync(c, "Торговый представитель");
        var loader = await OneBaseVacancyAsync(c, "Грузчик");
        var merch = await OneBaseVacancyAsync(c, "Мерчендайзер");
        await c.Recruitment.SetVacancyStatusAsync(c.Hr, merch, VacancyStatus.Closed, default);
        // Автоимпорт выключен — кнопка всё равно импортирует: это явная команда HR.
        await c.Hh.SaveImportAsync(c.Hr, new HhImportInput(false, null), default);
        var before = await c.Db.Vacancies.CountAsync();

        c.Db.ChangeTracker.Clear();
        var first = await c.Hh.ImportAllAsync(c.Hr, default);
        Assert.Equal((8, 5, 2, 1, 0, 2, 0, 2), (first.Found, first.Imported, first.ImportedArchived, first.Linked, first.Existing, first.Skipped, first.Errors, first.Managers));
        Assert.Equal(["Грузчик, Ташкент", "Грузчик, Ташкент"], first.SkippedTitles);
        Assert.Equal(before + 5, await c.Db.Vacancies.CountAsync());

        // Вакансии другого менеджера (с доступом) — тоже; без доступа и удалённые — нет.
        var keeper = await HhVacancyAsync(c, "9101");
        Assert.Equal((VacancySource.HeadHunter, VacancyStatus.Open, c.Hr0), (keeper.Source, keeper.Status, keeper.DepartmentId));
        Assert.NotNull(keeper.Description);
        Assert.False(await c.Db.Vacancies.AnyAsync(v => v.HhVacancyId == "9104" || v.HhVacancyId == "9105"));

        // Архивная на HH — закрыта и в архиве OneBase, по полям списка (карточку HH не запрашивали).
        var accountant = await HhVacancyAsync(c, "9102");
        Assert.Equal((VacancyStatus.Closed, VacancyHhStates.Archived, 9_000_000m), (accountant.Status, accountant.HhState, accountant.SalaryFrom!.Value));
        Assert.NotNull(accountant.ArchivedAt);
        Assert.NotNull(accountant.ClosedAt);
        Assert.Null(accountant.Description);
        Assert.DoesNotContain(f.Requests, r => r.Url.Contains("/vacancies/9102?", StringComparison.Ordinal) || r.Url.Contains("/vacancies/9103?", StringComparison.Ordinal));

        // ТП заведена вручную — связана, второй не появилось; закрытый давно «Мерчендайзер» новую публикацию не «съел».
        var agentRow = await c.Db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == agent);
        Assert.Equal(("9106", VacancySource.OneBase, VacancyStatus.Open, VacancyHhStates.Active), (agentRow.HhVacancyId, agentRow.Source, agentRow.Status, agentRow.HhState));
        Assert.Equal(1, await c.Db.Vacancies.CountAsync(v => v.Title.StartsWith("Торговый")));
        Assert.Null((await c.Db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == merch)).HhVacancyId);
        Assert.Equal(VacancySource.HeadHunter, (await HhVacancyAsync(c, "9109")).Source);
        // Два «Грузчика» на HH и один в OneBase — неясно, какой с каким: не импортированы, в журнале — по разу.
        Assert.False(await c.Db.Vacancies.AnyAsync(v => v.HhVacancyId == "9107" || v.HhVacancyId == "9108"));
        Assert.Equal(1, await c.Db.VacancyHhEvents.CountAsync(e => e.Kind == VacancyHhEventKinds.Linked));
        Assert.Equal(2, await c.Db.VacancyHhEvents.CountAsync(e => e.Kind == VacancyHhEventKinds.Skipped));

        // Запросы: опубликованные — all_accessible; архив — по каждому доступному менеджеру; всё бесплатно и вручную.
        Assert.Contains(f.Requests, r => r.Url.Contains("/vacancies/active?", StringComparison.Ordinal) && r.Url.Contains("all_accessible=true", StringComparison.Ordinal));
        Assert.Contains(f.Requests, r => r.Url.Contains("/vacancies/archived?", StringComparison.Ordinal) && r.Url.Contains("manager_id=m2", StringComparison.Ordinal));
        Assert.DoesNotContain(f.Requests, r => r.Url.Contains("manager_id=m3", StringComparison.Ordinal));
        var calls = await c.Db.HhApiCalls.AsNoTracking().Where(x => x.Operation.StartsWith("vacanc") || x.Operation == HhOperations.Managers).ToListAsync();
        Assert.Contains(calls, x => x.Operation == HhOperations.Managers);
        Assert.All(calls, x => Assert.Equal((HhOperations.Free, "manual"), (x.Cost, x.Trigger)));

        // Нажали ещё раз — ни одного дубля; пропущенные — снова в итоге, но в журнале не повторяются.
        c.Db.ChangeTracker.Clear();
        var again = await c.Hh.ImportAllAsync(c.Hr, default);
        Assert.Equal((8, 0, 0, 6, 2, 0), (again.Found, again.Imported, again.Linked, again.Existing, again.Skipped, again.Errors));
        Assert.Equal(before + 5, await c.Db.Vacancies.CountAsync());
        Assert.Equal(2, await c.Db.VacancyHhEvents.CountAsync(e => e.Kind == VacancyHhEventKinds.Skipped));

        // HR связал «Грузчика» сам — второй импортируется следующим нажатием.
        await c.Hh.LinkAsync(c.Hr, loader, "9107", default);
        c.Db.ChangeTracker.Clear();
        var third = await c.Hh.ImportAllAsync(c.Hr, default);
        Assert.Equal((1, 0), (third.Imported, third.Skipped));
        Assert.Equal(VacancySource.HeadHunter, (await HhVacancyAsync(c, "9108")).Source);

        // Архивную снова опубликовали на HH — вернулась из архива, описание подтянулось из карточки HH.
        f.HhVacancies["9103"].State = "active";
        c.Db.ChangeTracker.Clear();
        var republished = await c.Hh.ImportAllAsync(c.Hr, default);
        Assert.Equal((0, 1, 1), (republished.Imported, republished.Updated, republished.StatusChanged));
        var guard = await HhVacancyAsync(c, "9103");
        Assert.Equal((VacancyStatus.Open, (DateTimeOffset?)null), (guard.Status, guard.ArchivedAt));
        Assert.NotNull(guard.Description);
    }

    [PostgresFact]
    public async Task Refresh_from_hh_without_managers_list_busy_or_disconnected()
    {
        var c = await StartAsync();
        using var _ = c.Scope;
        c.Fake.Managers.Add(("m2", "Второй менеджер", true));
        c.Fake.HhVacancies["9102"] = new FakeHhVacancy("Бухгалтер", "Ташкент") { Manager = "m2", State = "archived" };
        c.Fake.HhVacancies["9103"] = new FakeHhVacancy("Охранник", "Ташкент") { State = "archived" };

        // Список менеджеров не дали — архив только подключённого менеджера, без ошибки.
        c.Fake.ManagersForbidden = true;
        var result = await c.Hh.ImportAllAsync(c.Hr, default);
        Assert.Equal((2, 1, 1, 0), (result.Imported, result.ImportedArchived, result.Managers, result.Errors));
        Assert.True(await c.Db.Vacancies.AnyAsync(v => v.HhVacancyId == "9103"));
        Assert.False(await c.Db.Vacancies.AnyAsync(v => v.HhVacancyId == "9102"));

        // Обновление уже идёт (сверка по расписанию) — вторая не запускается, понятный ответ.
        HoldVacancyLock(true);
        try
        {
            var busy = await Assert.ThrowsAsync<FieldConflictException>(() => c.Hh.ImportAllAsync(c.Hr, default));
            Assert.Contains("уже обновляются", busy.Message);
        }
        finally
        {
            HoldVacancyLock(false);
        }

        // Без права «Подбор: управление» — нельзя; HH отключили — понятная ошибка, а не пустой результат.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => c.Hh.ImportAllAsync(c.Hr with { CanManage = false }, default));
        await c.Hh.DisconnectAsync(c.Hr, default);
        c.Db.ChangeTracker.Clear();
        var off = await Assert.ThrowsAsync<FieldValidationException>(() => c.Hh.ImportAllAsync(c.Hr, default));
        Assert.Contains("не подключён", off.Message);
    }
}
