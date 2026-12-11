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
/// Этап 6 «HeadHunter AI Search» — данные экрана: панель и фильтры списка, карточка (открытие — в историю, «просмотрен»), решения HR,
/// комментарий, скрыть / вернуть, полное резюме кнопкой (по разрешению и суточному числу), «в базу OneBase и к вакансии» без сообщений
/// кандидату, права «просмотр» / «управление».
/// </summary>
[Collection(HhTestCollection.Name)]
public class RecruitmentHhProspectsTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private sealed record Ctx(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, HhSearchStore Store, HhProspects Prospects, FakeHh Fake, Guid A, Guid B,
        Guid S1, Guid S2) : IDisposable
    {
        public void Dispose() => Scope.Dispose();
    }

    private async Task<Ctx> StartAsync()
    {
        await fixture.ResetAsync();
        typeof(HhQuotaGuard).GetMethod("ClearPauses", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        typeof(HhService).GetMethod("ClearAreas", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        foreach (var task in new Func<Task>[]
                 {
                     () => db.HhProspects.ExecuteDeleteAsync(), () => db.HhSearchRuns.ExecuteDeleteAsync(), () => db.HhSearchSettings.ExecuteDeleteAsync(),
                     () => db.HhVacancySearches.ExecuteDeleteAsync(), () => db.HhConnections.ExecuteDeleteAsync(), () => db.HhApiCalls.ExecuteDeleteAsync(),
                     () => db.RecruitmentJobs.ExecuteDeleteAsync(), () => db.Candidates.ExecuteDeleteAsync(), () => db.Vacancies.ExecuteDeleteAsync(),
                 })
        {
            await task();
        }

        if (!await db.Departments.AnyAsync(d => d.Code == "it"))
        {
            db.Departments.Add(new OneBase.Domain.Identity.Department { Code = "it", Name = "ИТ" });
            await db.SaveChangesAsync();
        }

        var fake = new FakeHh();
        var type = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!;
        var api = (IHhApi)Activator.CreateInstance(type, new HttpClient(fake))!;
        var guard = new HhQuotaGuard(db, fixture.Clock, NullLogger<HhQuotaGuard>.Instance);
        var hh = new HhService(db, api, guard, sp.GetRequiredService<IDataProtectionProvider>(), sp.GetRequiredService<RecruitmentService>(),
            sp.GetRequiredService<RecruitmentExceptions>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock, NullLogger<HhService>.Instance);
        var hr = new RecruitmentContext(fixture.AdminId, true, true, []);
        await hh.SaveSettingsAsync(hr, new HhSettingsInput("client-1", "secret-1", "https://onebase.example.com/hr/recruitment/hh/callback", "dev@example.com", true), default);
        var url = await hh.StartConnectAsync(hr, default);
        await hh.CompleteConnectAsync(hr, "code-1", Uri.UnescapeDataString(url.Split("state=")[1].Split('&')[0]), default);

        var it = (await db.Departments.FirstAsync(d => d.Code == "it")).Id;
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        async Task<Guid> Vacancy(string title)
        {
            var v = await recruitment.CreateVacancyAsync(hr, new VacancyInput(title, it, "Поддержка серверов", "Windows Server", "5/2", 8_000_000, 12_000_000, "Ташкент", "full", 1, null), default);
            await recruitment.SetVacancyStatusAsync(hr, v.Id, VacancyStatus.Open, default);
            return v.Id;
        }

        var a = await Vacancy("Системный администратор");
        var b = await Vacancy("Инженер техподдержки");
        var store = sp.GetRequiredService<HhSearchStore>();
        var s1 = await store.UpsertFoundAsync(HhMatchRulesTests.Found("s1"), a, null, 1, default);
        var s2 = await store.UpsertFoundAsync(HhMatchRulesTests.Found("s2") with { Area = "Самарканд", ExperienceMonths = 14, SalaryAmount = 5_000_000 }, a, null, 2, default);

        // Оценки — по правилам сервера (без модели): AI-разбор s1 — 94 %, s2 — 40 %; итог Match Score — около 93 % и 50 %.
        async Task Score(Guid matchId, decimal points)
        {
            var match = await db.HhMatches.FirstAsync(m => m.Id == matchId);
            var resume = await db.HhProspectResumes.AsNoTracking().FirstAsync(r => r.Id == match.ResumeRowId);
            var data = HhSearchRules.FromDataJson(resume.DataJson)!;
            var (text, hidden) = HhMatchRules.ResumeText(data);
            var draft = new HhMatchDraft(HhSearchRules.Criteria.Select(c => new HhCriterionDraft(c.Code, "требование", "кандидат", "met", points * c.DefaultWeight, ["Компьютерные сети"], null,
                "комментарий")).ToList(), [], [1], [], "Кратко о кандидате", ["стаж"], [], [], [], [], ["Linux"], "Передать HR", 0.7m, "fake", 1, 1);
            var weights = HhSearchRules.DefaultWeights;
            await store.RecordScoreAsync(match, HhMatchRules.Score(draft, weights, text, hidden, data, HhMatchRules.Brief(await db.Vacancies.FirstAsync(v => v.Id == a), "ИТ"),
                DateTimeOffset.UtcNow), "Кратко о кандидате", "fake", HhSearchRules.AnalysisHash(resume.DataHash, weights), weights, default);
        }

        await Score(s1.MatchId, 0.94m);
        await Score(s2.MatchId, 0.40m);
        db.ChangeTracker.Clear();
        var prospects = new HhProspects(db, store, hh, sp.GetRequiredService<HhMatchAnalysis>(), RecruitmentHhContactsTests.Evaluator(db, store, sp), recruitment, guard,
            sp.GetRequiredService<IAuditLogger>(), fixture.Clock);
        return new Ctx(scope, db, hr, store, prospects, fake, a, b, s1.ProspectId, s2.ProspectId);
    }

    [PostgresFact]
    public async Task List_shows_kpis_filters_and_sorting()
    {
        using var c = await StartAsync();

        var page = await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(), default);
        Assert.Equal((2, 2, 1, 1, 0, 0, 0), (page.Kpis.Total, page.Kpis.New, page.Kpis.High, page.Kpis.Awaiting, page.Kpis.Viewed, page.Kpis.ContactsOpened, page.Kpis.InBase));
        Assert.Equal(new[] { c.S1, c.S2 }, page.Items.Select(i => i.Id)); // по проценту соответствия
        var top = page.Items[0];
        Assert.Equal((93, "very_high", "Системный администратор", 2), (top.Match!.Score, top.Match.Category, top.Match.VacancyTitle, page.Vacancies.Count));
        Assert.Null(top.Name); // контакты не открыты — ФИО нет
        Assert.True(page.Status.Connected);

        Assert.Equal(new[] { c.S1 }, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(MinScore: 60), default)).Items.Select(i => i.Id));
        Assert.Equal(new[] { c.S2 }, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(City: "самар"), default)).Items.Select(i => i.Id));
        Assert.Equal(new[] { c.S1 }, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(MinExperienceMonths: 36), default)).Items.Select(i => i.Id));
        Assert.Equal(new[] { c.S2, c.S1 }, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(Sort: "salary_asc"), default)).Items.Select(i => i.Id));
        Assert.Equal(new[] { c.S1 }, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(Status: "high"), default)).Items.Select(i => i.Id));
        Assert.Empty((await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(VacancyId: c.B), default)).Items);
    }

    [PostgresFact]
    public async Task Card_records_who_opened_it_and_hr_decisions_with_history()
    {
        using var c = await StartAsync();

        var view = await c.Prospects.ViewAsync(c.Hr, c.S1, default);
        await c.Prospects.ViewAsync(c.Hr, c.S1, default); // повторное открытие в тот же день — одна запись
        Assert.Equal("Viewed", (await c.Prospects.ViewAsync(c.Hr, c.S1, default)).Status);
        Assert.Equal(1, await c.Db.HhProspectEvents.CountAsync(e => e.ProspectId == c.S1 && e.Kind == "viewed"));
        var match = Assert.Single(view.Matches);
        Assert.Equal((93, 100, "short", 5), (match.Score, match.Completeness, match.Basis, match.Details!.Criteria.Count));
        Assert.NotNull(match.Breakdown); // разбор Match Score: критерии, профиль кандидата, «почему», допуск
        Assert.Equal(ContactUnlockEligibility.Eligible, match.Eligibility);
        Assert.Single(match.History);
        Assert.Equal(("Системный администратор", false), (view.Resumes[0].Data.Title, view.Resumes[0].Full));
        Assert.Equal(50, view.FullLeftToday);

        await c.Prospects.ReviewAsync(c.Hr, c.S1, new HhReviewInput(match.Id, "shortlisted", "Позвать на техническое"), default);
        await c.Prospects.CommentAsync(c.Hr, c.S1, new HhCommentInput("Хороший опыт с AD"), default);
        var after = await c.Prospects.ViewAsync(c.Hr, c.S1, default);
        Assert.Equal(("Shortlisted", "Позвать на техническое"), (after.Matches[0].Review, after.Matches[0].ReviewNote));
        Assert.Contains(after.Events, e => e.Kind == "comment" && e.Text == "Хороший опыт с AD" && e.Actor == "Администратор");
        Assert.Equal(new[] { c.S1 }, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(Status: "shortlisted"), default)).Items.Select(i => i.Id));
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Prospects.ReviewAsync(c.Hr, c.S1, new HhReviewInput(match.Id, "maybe", null), default));

        // Скрыть — пропадает из списка по умолчанию, виден в «скрытых»; вернуть.
        await c.Prospects.DismissAsync(c.Hr, c.S2, true, default);
        Assert.DoesNotContain(c.S2, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(), default)).Items.Select(i => i.Id));
        Assert.Equal(new[] { c.S2 }, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(Status: "dismissed"), default)).Items.Select(i => i.Id));
        await c.Prospects.DismissAsync(c.Hr, c.S2, false, default);
        Assert.Equal(2, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(), default)).Total);

        // Только «просмотр» — смотреть можно, менять нельзя.
        var viewer = new RecruitmentContext(Guid.NewGuid(), true, false, []);
        Assert.Equal(2, (await c.Prospects.ListAsync(viewer, new HhProspectQuery(), default)).Total);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => c.Prospects.ReviewAsync(viewer, c.S1, new HhReviewInput(match.Id, "rejected", null), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => c.Prospects.AddToBaseAsync(viewer, c.S1, new HhAddToBaseInput(c.A), default));
    }

    [PostgresFact]
    public async Task Full_resume_by_button_and_adding_to_the_candidate_base_without_messages()
    {
        using var c = await StartAsync();
        var resume = await c.Db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s1");

        // Полное резюме кнопкой HR: по разрешению и суточному числу; без контактов; оценка — снова «ждёт».
        await c.Prospects.LoadFullAsync(c.Hr, c.S1, resume.Id, default);
        c.Db.ChangeTracker.Clear();
        Assert.True((await c.Db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.Id == resume.Id)).Full);
        Assert.Contains(c.Fake.Requests, r => r.Url.StartsWith("https://api.hh.ru/resumes/s1?", StringComparison.Ordinal) && !r.Url.Contains("with_contact"));
        var call = await c.Db.HhApiCalls.AsNoTracking().SingleAsync(x => x.Operation == HhOperations.ResumeViewFound);
        Assert.Equal(("manual", true), (call.Trigger, call.Allowed));
        await c.Store.SaveSettingsAsync(c.Hr, new HhSearchSettingsInput(FullResumesPerDay: 1), default);
        var s2 = await c.Db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s2");
        Assert.Contains("Суточное число", (await Assert.ThrowsAsync<FieldValidationException>(() => c.Prospects.LoadFullAsync(c.Hr, c.S2, s2.Id, default))).Message);

        // «В базу OneBase и к вакансии»: кандидат по резюме HH, отклик на вакансию, отметка «в воронке»; кандидату ничего не отправлено.
        var candidateId = await c.Prospects.AddToBaseAsync(c.Hr, c.S1, new HhAddToBaseInput(c.A), default);
        c.Db.ChangeTracker.Clear();
        var candidate = await c.Db.Candidates.AsNoTracking().Include(x => x.Sources).Include(x => x.Applications).SingleAsync(x => x.Id == candidateId);
        Assert.Contains(candidate.Sources, s => s.Source == "hh" && s.ExternalId == "s1");
        Assert.Equal(c.A, Assert.Single(candidate.Applications).VacancyId);
        var person = await c.Db.HhProspects.AsNoTracking().SingleAsync(p => p.Id == c.S1);
        Assert.Equal((candidateId, HhProspectStatus.InBase), (person.CandidateId!.Value, person.Status));
        var match = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.ProspectId == c.S1 && m.VacancyId == c.A);
        Assert.Equal((HhMatchReview.Added, candidate.Applications[0].Id), (match.Review, match.ApplicationId!.Value));
        Assert.Empty(await c.Db.TelegramOutgoingMessages.AsNoTracking().ToListAsync());
        Assert.Equal(1, (await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(), default)).Kpis.InBase);

        // Повторно — тот же кандидат (дубль по резюме HH), без второй карточки.
        Assert.Equal(candidateId, await c.Prospects.AddToBaseAsync(c.Hr, c.S1, new HhAddToBaseInput(null), default));
        Assert.Equal(1, await c.Db.Candidates.CountAsync());
    }
}
