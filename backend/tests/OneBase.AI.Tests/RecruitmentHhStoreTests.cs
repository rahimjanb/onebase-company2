using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Recruitment;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Этап 3 «HeadHunter AI Search» — база данных: безопасные настройки по умолчанию и разрешения на расход по ним, веса и запрос поиска вакансии,
/// приём найденных резюме без дублей (человек, резюме, соответствие на вакансию), ссылка на общую базу и запрет связи, зашифрованные контакты,
/// защита от двойного списания и от параллельных запусков на уровне базы, удаление данных кандидата, срок хранения.
/// </summary>
[Collection(HhTestCollection.Name)]
public class RecruitmentHhStoreTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly MethodInfo Parse = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!
        .GetMethod("Resume", BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Резюме из подставного HH (формат спецификации), разобранное клиентом HH.</summary>
    private static HhResumeData Found(string id, bool full = false, bool contacts = false) =>
        (HhResumeData)Parse.Invoke(null, [JsonSerializer.SerializeToElement(FakeHh.FoundResume(id, full, false, contacts)), full])!;

    private async Task<(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, HhSearchStore Store, Guid A, Guid B)> StartAsync()
    {
        await fixture.ResetAsync();
        var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        await db.HhProspects.ExecuteDeleteAsync();
        await db.HhContactOpenings.ExecuteDeleteAsync();
        await db.HhSearchRuns.ExecuteDeleteAsync();
        await db.HhSearchSettings.ExecuteDeleteAsync();
        await db.ContactSuppressions.ExecuteDeleteAsync();
        await db.Candidates.ExecuteDeleteAsync();
        await db.Vacancies.ExecuteDeleteAsync();
        if (!await db.Departments.AnyAsync(d => d.Code == "it"))
        {
            db.Departments.Add(new OneBase.Domain.Identity.Department { Code = "it", Name = "ИТ" });
            await db.SaveChangesAsync();
        }

        var it = (await db.Departments.FirstAsync(d => d.Code == "it")).Id;
        var hr = new RecruitmentContext(fixture.AdminId, true, true, []);
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        var a = await recruitment.CreateVacancyAsync(hr, new VacancyInput("Системный администратор", it, "Поддержка серверов и пользователей", "Windows Server, AD",
            "5/2", 8_000_000, 12_000_000, "Ташкент", "full", 1, null), default);
        var b = await recruitment.CreateVacancyAsync(hr, new VacancyInput("Инженер техподдержки", it, "Поддержка пользователей", "Опыт от года", "5/2", 6_000_000,
            9_000_000, "Ташкент", "full", 1, null), default);
        return (scope, db, hr, sp.GetRequiredService<HhSearchStore>(), a.Id, b.Id);
    }

    [PostgresFact]
    public async Task Settings_have_safe_defaults_validation_and_permits()
    {
        var (scope, _, hr, store, _, _) = await StartAsync();
        using var _ = scope;

        var s = await store.SettingsAsync(default);
        Assert.False(s.Enabled); // автопоиск включает HR после «Проверить доступ HH»
        Assert.Equal((60, 60, 20, 200, 0, 50, 10, 20, 100, 90, 90),
            (s.IntervalMinutes, s.MinScore, s.ResultsPerVacancy, s.SearchRequestsPerDay, s.AutoFullResumesPerDay, s.FullResumesPerDay, s.ContactsPerDay,
                s.AiPerVacancyRun, s.AiPerDay, s.NotifyMinScore, s.RetentionDays));

        // Разрешения по настройкам: полное резюме автоматически — 0 (только кнопкой HR); контакты — только кнопкой и с подтверждением.
        var search = await store.PermitAsync(HhOperations.ResumeSearch, false, null, default);
        Assert.True(HhOperations.Check(HhOperations.ResumeSearch, false, search).Allowed);
        Assert.False(HhOperations.Check(HhOperations.ResumeViewFound, false, await store.PermitAsync(HhOperations.ResumeViewFound, false, null, default)).Allowed);
        Assert.True(HhOperations.Check(HhOperations.ResumeViewFound, true, await store.PermitAsync(HhOperations.ResumeViewFound, true, null, default)).Allowed);
        Assert.False(HhOperations.Check(HhOperations.Contacts, true, await store.PermitAsync(HhOperations.Contacts, true, null, default)).Allowed);
        Assert.True(HhOperations.Check(HhOperations.Contacts, true, await store.PermitAsync(HhOperations.Contacts, true, Guid.NewGuid(), default)).Allowed);

        await Assert.ThrowsAsync<FieldValidationException>(() => store.SaveSettingsAsync(hr, new HhSearchSettingsInput(IntervalMinutes: 5), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => store.SaveSettingsAsync(hr, new HhSearchSettingsInput(AutoFullResumesPerDay: 60, FullResumesPerDay: 50), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => store.SaveSettingsAsync(new RecruitmentContext(Guid.NewGuid(), true, false, []),
            new HhSearchSettingsInput(Enabled: true), default));
        var saved = await store.SaveSettingsAsync(hr, new HhSearchSettingsInput(Enabled: true, IntervalMinutes: 120, AutoFullResumesPerDay: 5), default);
        Assert.Equal((true, 120, 5, fixture.AdminId), (saved.Enabled, saved.IntervalMinutes, saved.AutoFullResumesPerDay, saved.UpdatedById));
        Assert.Equal(5, (await store.PermitAsync(HhOperations.ResumeViewFound, false, null, default)).DailyCap);
    }

    [PostgresFact]
    public async Task Vacancy_weights_and_search_query_are_validated()
    {
        var (scope, db, hr, store, a, _) = await StartAsync();
        using var _ = scope;

        var row = await store.VacancySearchAsync(a, default);
        Assert.True(row.Enabled);
        Assert.Equal(new Dictionary<string, int> { ["skills"] = 30, ["experience"] = 25, ["duties"] = 20, ["practice"] = 15, ["extra"] = 10 }, HhSearchRules.Weights(row.WeightsJson));

        var bad = new Dictionary<string, int> { ["skills"] = 30, ["experience"] = 25, ["duties"] = 20, ["practice"] = 15, ["extra"] = 0 };
        Assert.Contains("100", (await Assert.ThrowsAsync<FieldValidationException>(() => store.SaveVacancySearchAsync(hr, a, new HhVacancySearchInput(Weights: bad), default))).Message);
        await Assert.ThrowsAsync<FieldValidationException>(() => store.SaveVacancySearchAsync(hr, a,
            new HhVacancySearchInput(Weights: new Dictionary<string, int> { ["skills"] = 100 }), default));
        var weights = new Dictionary<string, int> { ["skills"] = 40, ["experience"] = 20, ["duties"] = 20, ["practice"] = 10, ["extra"] = 10 };
        await store.SaveVacancySearchAsync(hr, a, new HhVacancySearchInput(Priority: true, Weights: weights, MinScore: 70), default);

        var query = new HhResumeQuery([new HhSearchText("системный администратор", "all", "title"), new HhSearchText("   ")], ["2759"], "living_or_relocation",
            ["between3And6"], DateFrom: DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<FieldValidationException>(() => store.SaveVacancySearchAsync(hr, a,
            new HhVacancySearchInput(Query: query with { Texts = [new HhSearchText("x", "maybe")] }), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => store.SaveVacancySearchAsync(hr, a,
            new HhVacancySearchInput(Query: query with { Areas = ["Ташкент"] }), default));
        await store.SaveVacancySearchAsync(hr, a, new HhVacancySearchInput(Query: query), default);

        db.ChangeTracker.Clear();
        var saved = await db.HhVacancySearches.AsNoTracking().SingleAsync(v => v.VacancyId == a);
        Assert.Equal((true, 70, "hr"), (saved.Priority, saved.MinScore, saved.QueryOrigin));
        Assert.Equal(weights, HhSearchRules.Weights(saved.WeightsJson));
        var stored = HhSearchRules.Query(saved.QueryJson)!;
        Assert.Equal("системный администратор", Assert.Single(stored.Texts).Text); // пустое условие отброшено
        Assert.Null(stored.DateFrom); // дата «с» — дело прохода поиска, не запроса HR

        await store.SaveVacancySearchAsync(hr, a, new HhVacancySearchInput(ResetQuery: true, ClearMinScore: true), default);
        db.ChangeTracker.Clear();
        saved = await db.HhVacancySearches.AsNoTracking().SingleAsync(v => v.VacancyId == a);
        Assert.Equal((null, null, null), (saved.QueryJson, saved.QueryOrigin, saved.MinScore));
        await Assert.ThrowsAsync<FieldNotFoundException>(() => store.SaveVacancySearchAsync(hr, Guid.NewGuid(), new HhVacancySearchInput(Enabled: false), default));
    }

    [PostgresFact]
    public async Task Found_resumes_keep_one_person_one_resume_row_and_one_match_per_vacancy()
    {
        var (scope, db, _, store, a, b) = await StartAsync();
        using var _ = scope;
        var run = Guid.NewGuid();

        var first = await store.UpsertFoundAsync(Found("s1"), a, run, 1, default);
        Assert.Equal((true, true, false, false), (first.NewProspect, first.NewMatch, first.ResumeChanged, first.AnotherResume));

        // Тот же человек в следующем часовом поиске — та же карточка и то же соответствие.
        var again = await store.UpsertFoundAsync(Found("s1"), a, run, 3, default);
        Assert.Equal((first.ProspectId, first.MatchId, false, false, false), (again.ProspectId, again.MatchId, again.NewProspect, again.NewMatch, again.ResumeChanged));

        // Подходит и под вторую вакансию — та же карточка, второе соответствие.
        var other = await store.UpsertFoundAsync(Found("s1"), b, run, 2, default);
        Assert.Equal((first.ProspectId, true), (other.ProspectId, other.NewMatch));

        // По второй вакансии HH вернул другое резюме того же соискателя (тот же owner.id) — карточка та же, у неё второе резюме.
        var s3 = await store.UpsertFoundAsync(Found("s3") with { OwnerId = "owner-s1" }, b, run, 1, default);
        Assert.Equal((first.ProspectId, true, false), (s3.ProspectId, s3.AnotherResume, s3.NewMatch));
        Assert.Equal(s3.ResumeRowId, (await db.HhMatches.AsNoTracking().SingleAsync(m => m.Id == other.MatchId)).ResumeRowId);

        // Другой соискатель без owner.id — отдельная карточка по ID резюме.
        var stranger = await store.UpsertFoundAsync(Found("s2") with { OwnerId = null }, a, run, 2, default);
        Assert.True(stranger.NewProspect);

        Assert.Equal(2, await db.HhProspects.CountAsync());
        Assert.Equal(3, await db.HhProspectResumes.CountAsync());
        Assert.Equal(3, await db.HhMatches.CountAsync());
        var person = await db.HhProspects.AsNoTracking().SingleAsync(p => p.Id == first.ProspectId);
        Assert.Equal(("o:owner-s1", HhProspectStatus.New, "Системный администратор", "Ташкент", 50), (person.PersonKey, person.Status, person.Title, person.Area,
            person.ExperienceMonths));

        // Резюме без защищённых признаков и без контактов; ссылка со списанием — отдельным полем.
        var resume = await db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s1");
        foreach (var key in new[] { "\"age\"", "\"birth_date\"", "\"gender\"", "\"photo\"", "\"citizenship\"", "with_contact" })
        {
            Assert.DoesNotContain(key, resume.RawJson);
            Assert.DoesNotContain(key, resume.DataJson);
        }

        Assert.Equal("https://api.hh.ru/resumes/s1?with_contact=hash-s1", resume.ContactUrl);
        Assert.Equal("Системный администратор", HhSearchRules.FromDataJson(resume.DataJson)!.Title);

        // Оценка была готова — резюме обновилось на HH — оценка снова «ждёт».
        await db.HhMatches.Where(m => m.Id == first.MatchId).ExecuteUpdateAsync(u => u.SetProperty(m => m.AnalysisStatus, HhAnalysisStatus.Done)
            .SetProperty(m => m.AnalyzedHash, "old").SetProperty(m => m.Score, 80));
        db.ChangeTracker.Clear();
        var updated = await store.UpsertFoundAsync(Found("s1") with { Title = "Старший системный администратор", UpdatedAt = DateTimeOffset.UtcNow }, a, run, 1, default);
        Assert.True(updated.ResumeChanged);
        Assert.Equal(HhAnalysisStatus.Pending, (await db.HhMatches.AsNoTracking().SingleAsync(m => m.Id == first.MatchId)).AnalysisStatus);

        // Полное резюме не затирается кратким из следующей выдачи.
        await store.RecordFullAsync(first.ResumeRowId, Found("s1", full: true), fixture.AdminId, default);
        db.ChangeTracker.Clear();
        await store.UpsertFoundAsync(Found("s1"), a, run, 1, default);
        var full = await db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s1");
        Assert.True(full.Full);
        Assert.Contains("Active Directory", HhSearchRules.FromDataJson(full.DataJson)!.Jobs[0].Description);

        var events = await db.HhProspectEvents.AsNoTracking().Where(e => e.ProspectId == first.ProspectId).Select(e => e.Kind).ToListAsync();
        Assert.Equal(2, events.Count(k => k == "found"));
        Assert.Contains("resume_added", events);
        Assert.Contains("resume_updated", events);
        Assert.Contains("full_loaded", events);
    }

    [PostgresFact]
    public async Task Found_person_links_to_candidate_base_and_do_not_contact_list()
    {
        var (scope, db, hr, store, a, _) = await StartAsync();
        using var _ = scope;
        var recruitment = scope.ServiceProvider.GetRequiredService<RecruitmentService>();

        // Человек уже в общей базе OneBase по тому же резюме HH (например, откликался) — карточка ссылается на кандидата.
        var intake = await recruitment.IntakeAsync(new CandidateIntake("Иванов Алексей", "Ташкент", null, null, [], "hh", "s5", "https://hh.uz/resume/s5", null, "hh"),
            hr.UserId, default);
        var known = await store.UpsertFoundAsync(Found("s5"), a, null, 1, default);
        Assert.True(known.InBase);
        var person = await db.HhProspects.AsNoTracking().SingleAsync(p => p.Id == known.ProspectId);
        Assert.Equal((intake.CandidateId, HhProspectStatus.InBase), (person.CandidateId!.Value, person.Status));

        // По резюме действует запрет связи OneBase — пометка (связываться нельзя).
        db.ContactSuppressions.Add(new ContactSuppression
        {
            Kind = "source:hh", ValueHash = ContactKeys.Hash("source:hh", "s6"), Reason = "DO_NOT_CONTACT", Source = "candidate", CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        Assert.True((await store.UpsertFoundAsync(Found("s6"), a, null, 1, default)).DoNotContact);
        Assert.False((await store.UpsertFoundAsync(Found("s7"), a, null, 1, default)).DoNotContact);
    }

    [PostgresFact]
    public async Task Contacts_are_encrypted_double_charge_is_blocked_and_candidate_deletion_removes_the_person()
    {
        var (scope, db, hr, store, a, _) = await StartAsync();
        using var _ = scope;
        var recruitment = scope.ServiceProvider.GetRequiredService<RecruitmentService>();
        var intake = await recruitment.IntakeAsync(new CandidateIntake("Кандидат HH", null, null, null, [], "hh", "s1", null, null, "hh"), hr.UserId, default);
        var found = await store.UpsertFoundAsync(Found("s1"), a, null, 1, default);

        // Контакты — зашифрованы: в базе нет ни имени, ни телефона, ни почты; читаются только через хранилище.
        await store.StoreContactsAsync(found.ProspectId, Found("s1", full: true, contacts: true), hr.UserId, default);
        var raw = await db.HhProspects.AsNoTracking().Where(p => p.Id == found.ProspectId).Select(p => p.ProtectedContacts).SingleAsync();
        Assert.NotNull(raw);
        foreach (var plain in new[] { "Алексей", "Иванов", "111-22-33", "alexey@example.com" })
        {
            Assert.DoesNotContain(plain, raw);
        }

        var contacts = await store.ContactsAsync(found.ProspectId, default);
        Assert.Equal(("Иванов Алексей", 2), (contacts!.FullName, contacts.Contacts.Count));

        // Защита от повторного списания на уровне базы: по резюме не может быть двух действующих открытий.
        var opening = new HhContactOpening { ProspectId = found.ProspectId, ResumeId = "s1", VacancyId = a, UserId = hr.UserId, Status = HhContactOpeningStatus.Confirmed };
        db.HhContactOpenings.Add(opening);
        await db.SaveChangesAsync();
        db.HhContactOpenings.Add(new HhContactOpening { ProspectId = found.ProspectId, ResumeId = "s1", UserId = hr.UserId, Status = HhContactOpeningStatus.Confirmed });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        await db.HhContactOpenings.Where(o => o.Id == opening.Id).ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, HhContactOpeningStatus.Failed));
        db.HhContactOpenings.Add(new HhContactOpening { ProspectId = found.ProspectId, ResumeId = "s1", UserId = hr.UserId, Status = HhContactOpeningStatus.Opened });
        await db.SaveChangesAsync(); // после отказа HH (ничего не списано) — можно снова

        // Удаление данных кандидата удаляет и найденную в HH запись (резюме, соответствия, историю); журнал расходов остаётся без ссылки.
        await recruitment.DeleteCandidateDataAsync(intake.CandidateId, "manual", hr.UserId, default);
        Assert.False(await db.HhProspects.AnyAsync(p => p.Id == found.ProspectId));
        Assert.False(await db.HhProspectResumes.AnyAsync(r => r.ResumeId == "s1"));
        Assert.False(await db.HhMatches.AnyAsync(m => m.ProspectId == found.ProspectId));
        Assert.False(await db.HhProspectEvents.AnyAsync(e => e.ProspectId == found.ProspectId));
        Assert.Equal(2, await db.HhContactOpenings.CountAsync(o => o.ResumeId == "s1" && o.ProspectId == null));
    }

    [PostgresFact]
    public async Task Only_one_search_run_at_a_time_and_retention_keeps_people_in_base()
    {
        var (scope, db, hr, store, a, _) = await StartAsync();
        using var _ = scope;

        db.HhSearchRuns.Add(new HhSearchRun { Status = HhSearchRunStatus.Running, StartedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        db.HhSearchRuns.Add(new HhSearchRun { Status = HhSearchRunStatus.Running, StartedAt = DateTimeOffset.UtcNow, Trigger = "manual" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        await db.HhSearchRuns.ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, HhSearchRunStatus.Done));
        db.HhSearchRuns.Add(new HhSearchRun { Status = HhSearchRunStatus.Running, StartedAt = DateTimeOffset.UtcNow, Trigger = "manual" });
        await db.SaveChangesAsync();

        // Срок хранения 90 дней: давно не появлявшийся и не добавленный в базу — удаляется; добавленный в базу — остаётся.
        var recruitment = scope.ServiceProvider.GetRequiredService<RecruitmentService>();
        var old = await store.UpsertFoundAsync(Found("s1"), a, null, 1, default);
        await recruitment.IntakeAsync(new CandidateIntake("В базе", null, null, null, [], "hh", "s2", null, null, "hh"), hr.UserId, default);
        var inBase = await store.UpsertFoundAsync(Found("s2") with { OwnerId = "owner-s2" }, a, null, 1, default);
        var fresh = await store.UpsertFoundAsync(Found("s3") with { OwnerId = "owner-s3" }, a, null, 1, default);
        await db.HhProspects.Where(p => p.Id == old.ProspectId || p.Id == inBase.ProspectId)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.LastSeenAt, DateTimeOffset.UtcNow.AddDays(-120)));
        Assert.Equal(1, await store.PurgeAsync(default));
        Assert.False(await db.HhProspects.AnyAsync(p => p.Id == old.ProspectId));
        Assert.True(await db.HhProspects.AnyAsync(p => p.Id == inBase.ProspectId));
        Assert.True(await db.HhProspects.AnyAsync(p => p.Id == fresh.ProspectId));
    }
}
