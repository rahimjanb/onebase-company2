using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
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

/// <summary>Этап 5 «HeadHunter AI Search» — правила оценки на сервере (без базы).</summary>
public class HhMatchRulesTests
{
    private static readonly MethodInfo Parse = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!
        .GetMethod("Resume", BindingFlags.NonPublic | BindingFlags.Static)!;

    internal static HhResumeData Found(string id, bool full = false) =>
        (HhResumeData)Parse.Invoke(null, [JsonSerializer.SerializeToElement(FakeHh.FoundResume(id, full, false)), full])!;

    private static readonly HhVacancyBrief Vacancy = new("Системный администратор", "ИТ", "Поддержка серверов", "Windows Server, AD", "5/2", "Ташкент", 8_000_000,
        12_000_000, "full");

    private static HhCriterionDraft C(string code, string status, decimal points, params string[] quotes) => new(code, "требование", "у кандидата", status, points, quotes,
        null, "комментарий");

    private static HhMatchDraft Draft(params HhCriterionDraft[] criteria) => new(criteria,
        [new HhRequirementCheck("Windows Server", "confirmed", "Системный администратор", null), new HhRequirementCheck("Linux", "confirmed", "Linux 10 лет", null)],
        [1], [new HhSkillCheck("technical", "Windows Server", true)], "Кратко", ["сильная сторона"], [], ["Linux"], [], [], ["Резервное копирование"], "Передать HR",
        0.8m, "fake/model", 100, 50);

    [Fact]
    public void Server_scores_with_vacancy_weights_quotes_and_missing_information()
    {
        var resume = Found("s1");
        var (text, _) = HhMatchRules.ResumeText(resume);
        var draft = Draft(
            C("skills", "met", 28, "Компьютерные сети"), // цитата есть в резюме — 28 из 30
            C("experience", "met", 23, "Руководил отделом 10 лет"), // цитаты нет в резюме — не выше половины: 12,5
            C("duties", "not_stated", 0), // сведений нет — нейтральная половина: 10, не минус
            C("practice", "partial", 10, "ТУИТ"),
            C("extra", "not_met", 2, "Ташкент"));
        var score = HhMatchRules.Score(draft, HhSearchRules.DefaultWeights, text, 0, resume, Vacancy, new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(63, score.Score); // 28 + 12,5 + 10 + 10 + 2 = 62,5
        Assert.Equal(55, score.Completeness); // подтверждено цитатами: навыки 30 + практика 15 + доп. 10
        Assert.Equal(2, score.Unconfirmed); // опыт (цитата не найдена) и обязанности (не указано)
        Assert.Equal(("medium", HhMatchRules.AdditionalCheck), (score.Category, score.Details.Recommendation));
        var experience = score.Details.Criteria.Single(c => c.Code == "experience");
        Assert.Equal((12.5m, true, false), (experience.Points, experience.Capped, experience.Confirmed));
        Assert.False(experience.Quotes.Single().Verified);
        Assert.Equal(10m, score.Details.Criteria.Single(c => c.Code == "duties").Points);

        // «Подтверждено» без найденной цитаты — только «перечислено»; профильный стаж — по отмеченным местам работы (с 10.2022 по 12.2026 —
        // 51 мес.), но не больше общего стажа из HH (50).
        Assert.Equal(("confirmed", "listed"), (score.Details.Requirements[0].Status, score.Details.Requirements[1].Status));
        Assert.Equal((50, 50), (score.Details.TotalExperienceMonths, score.Details.RelevantExperienceMonths));
        Assert.Equal(51, HhMatchRules.RelevantMonths(resume.Jobs, [1], new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(("within", 9_000_000), (score.Details.Salary.Status, score.Details.Salary.Candidate));
        Assert.False(score.Details.Full);

        // Другие веса вакансии — пересчёт без модели: доля веса и подтверждённость сохраняются.
        var weights = new Dictionary<string, int> { ["skills"] = 40, ["experience"] = 20, ["duties"] = 20, ["practice"] = 10, ["extra"] = 10 };
        var re = HhMatchRules.Rescore(score.Details, weights);
        Assert.Equal(37.5m, re.Details.Criteria.Single(c => c.Code == "skills").Points); // 28/30 × 40 = 37,3 → 37,5
        Assert.Equal(10m, re.Details.Criteria.Single(c => c.Code == "experience").Points); // по-прежнему не выше половины
        Assert.Equal((66, 60), (re.Score, re.Completeness)); // 37,5 + 10 + 10 (не указано) + 6,5 + 2; подтверждено: навыки 40 + практика 10 + доп. 10
    }

    [Fact]
    public void Recommendation_and_salary_and_queries()
    {
        Assert.Equal(HhMatchRules.InsufficientInfo, HhMatchRules.Recommendation(95, 30));
        Assert.Equal(HhMatchRules.PassToHr, HhMatchRules.Recommendation(80, 60));
        Assert.Equal(HhMatchRules.AdditionalCheck, HhMatchRules.Recommendation(80, 45));
        Assert.Equal(HhMatchRules.NotRecommended, HhMatchRules.Recommendation(50, 80));

        var resume = Found("s1");
        Assert.Equal(("above", 1_000_000m), (HhMatchRules.Salary(resume with { SalaryAmount = 13_000_000 }, Vacancy).Status,
            HhMatchRules.Salary(resume with { SalaryAmount = 13_000_000 }, Vacancy).Difference!.Value));
        Assert.Equal("below", HhMatchRules.Salary(resume with { SalaryAmount = 5_000_000 }, Vacancy).Status);
        Assert.Equal("unknown", HhMatchRules.Salary(resume with { SalaryCurrency = "USD" }, Vacancy).Status); // другая валюта — без выводов
        Assert.Equal("unknown", HhMatchRules.Salary(resume with { SalaryAmount = null }, Vacancy).Status);

        var q = HhMatchRules.AiQuery(new HhQueryDraft(["системный администратор", "сисадмин", "Системный администратор"], ["Active Directory", "1С"], "between1And3", null, "m"),
            "2759")!;
        Assert.Equal(("\"системный администратор\" OR сисадмин", "title"), (q.Texts[0].Text, q.Texts[0].Field));
        Assert.Equal(("\"Active Directory\" OR 1С", "skills,experience"), (q.Texts[1].Text, q.Texts[1].Field));
        Assert.Equal(("between1And3", "2759"), (Assert.Single(q.Experience!), Assert.Single(q.Areas!)));
        Assert.Empty(HhMatchRules.AiQuery(new HhQueryDraft(["кладовщик"], [], "10 лет", null, "m"), null)!.Experience!); // не из справочника HH — без фильтра
        Assert.Null(HhMatchRules.AiQuery(new HhQueryDraft([], ["Excel"], null, null, "m"), null));
        HhSearchRules.ValidQuery(q); // запрос из ответа модели проходит проверку справочников
    }

    [Fact]
    public void Resume_text_for_the_model_hides_protected_characteristics()
    {
        var resume = Found("s1", full: true) with { About = "Мужчина, 29 лет. Дата рождения: 02.03.1997. Люблю порядок в сети" };
        var (text, hidden) = HhMatchRules.ResumeText(resume);
        Assert.True(hidden >= 1);
        Assert.DoesNotContain("29 лет", text);
        Assert.Contains("[J1] Системный администратор — ООО «Сеть»", text);
        Assert.Contains("Active Directory", text);
        Assert.DoesNotContain("Алексей", text);
    }
}

/// <summary>
/// Этап 5 «HeadHunter AI Search» на подставных HH и модели: AI-запрос по описанию вакансии (данные HH в модель не уходят), без разрешения на
/// данные HH — оценка «пропущено» без вызова AI, с разрешением — очередь в пределах чисел на запуск и в сутки, итог на сервере, история версий,
/// уведомление «кандидат 90%+» со ссылкой на карточку, пересчёт по новым весам без AI, оценка для другой вакансии, AI не настроен — понятная ошибка.
/// </summary>
[Collection(HhTestCollection.Name)]
public class RecruitmentHhMatchTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private sealed record Ctx(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, HhService Hh, HhSearchStore Store, HhMatchAnalysis Analysis,
        FakeHh Fake, Guid A, Guid B, Guid HrUser) : IDisposable
    {
        public void Dispose() => Scope.Dispose();
    }

    private const string QueryJson = """{"titles":["системный администратор","сисадмин"],"skills":["Active Directory"],"experience":null,"reason":"по обязанностям"}""";

    private const string HighScore = """
        {"criteria":[
          {"code":"skills","requirement":"Сети, Windows Server","candidate":"Компьютерные сети","status":"met","points":28,"quotes":["Компьютерные сети"],"missing":null,"comment":"профильное образование"},
          {"code":"experience","requirement":"от 2 лет","candidate":"4 года","status":"met","points":24,"quotes":["Системный администратор — ООО «Сеть»"],"comment":"стаж"},
          {"code":"duties","requirement":"поддержка","candidate":"сисадмин","status":"met","points":19,"quotes":["ООО «Сеть»"],"comment":"те же задачи"},
          {"code":"practice","requirement":"инструменты","candidate":"ТУИТ","status":"met","points":14,"quotes":["ТУИТ"],"comment":"практика"},
          {"code":"extra","requirement":"Ташкент","candidate":"Ташкент","status":"met","points":9,"quotes":["Ташкент"],"comment":"город"}],
         "requirements":[{"requirement":"Windows Server","status":"unconfirmed","quote":null,"comment":"в кратком резюме нет"}],
         "relevantJobs":[1],"skills":[{"group":"professional","name":"Компьютерные сети","confirmed":false}],
         "summary":"Системный администратор с 4 годами опыта.","strengths":["стаж"],"weaknesses":[],"missing":[],"unconfirmed":["Windows Server"],"mismatches":[],
         "toVerify":["Windows Server"],"recommendation":"Передать HR для технической проверки","confidence":0.7}
        """;

    private async Task<Ctx> StartAsync()
    {
        await fixture.ResetAsync();
        typeof(HhQuotaGuard).GetMethod("ClearPauses", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        typeof(HhService).GetMethod("ClearAreas", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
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
        await db.RecruitmentJobs.ExecuteDeleteAsync();
        await db.UserNotifications.Where(n => n.Title.StartsWith("HH:")).ExecuteDeleteAsync();
        await db.Candidates.ExecuteDeleteAsync();
        await db.Vacancies.ExecuteDeleteAsync();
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
        async Task<Guid> Vacancy(string title)
        {
            var v = await recruitment.CreateVacancyAsync(hr, new VacancyInput(title, it, "Поддержка серверов и пользователей", "Windows Server, Active Directory, от 2 лет",
                "5/2", 8_000_000, 12_000_000, "Ташкент", "full", 1, null), default);
            await recruitment.SetVacancyStatusAsync(hr, v.Id, VacancyStatus.Open, default);
            return v.Id;
        }

        var a = await Vacancy("Системный администратор");
        var b = await Vacancy("Инженер техподдержки");
        var hrUser = await db.Users.Where(u => u.Login == "hh-hr").Select(u => u.Id).SingleAsync();
        return new Ctx(scope, db, hr, hh, sp.GetRequiredService<HhSearchStore>(), sp.GetRequiredService<HhMatchAnalysis>(), fake, a, b, hrUser);
    }

    private HhSearchRunner Runner(Ctx c, bool aiQuery) => new(c.Db, c.Hh, c.Store, c.Analysis, RecruitmentHhContactsTests.Evaluator(c.Db, c.Store, c.Scope.ServiceProvider),
        aiQuery ? c.Scope.ServiceProvider.GetServices<IHhQueryWriter>() : [], c.Scope.ServiceProvider.GetRequiredService<RecruitmentExceptions>(),
        c.Scope.ServiceProvider.GetRequiredService<UserNotifier>(), c.Scope.ServiceProvider.GetRequiredService<IAuditLogger>(), fixture.Clock,
        NullLogger<HhSearchRunner>.Instance);

    private async Task RunAsync(Ctx c, bool aiQuery, Guid? vacancy = null)
    {
        var runner = Runner(c, aiQuery);
        var run = await runner.StartAsync(c.Hr.UserId, vacancy, default);
        await runner.ExecuteAsync(run.Id, default);
        c.Db.ChangeTracker.Clear();
    }

    private async Task DrainAsync(Ctx c)
    {
        await fixture.Services.GetRequiredService<RecruitmentJobRunner>().DrainAsync(default);
        c.Db.ChangeTracker.Clear();
    }

    private Task AllowAiAsync(Ctx c) =>
        c.Hh.SaveSettingsAsync(c.Hr, new HhSettingsInput("client-1", null, "https://onebase.example.com/hr/recruitment/hh/callback", "dev@example.com", true, AiOnHhData: true),
            default);

    [PostgresFact]
    public async Task Ai_query_uses_only_vacancy_data_and_without_consent_no_resume_goes_to_ai()
    {
        using var c = await StartAsync();
        fixture.Gateway.Script.Enqueue(_ => QueryJson);
        fixture.Gateway.Script.Enqueue(_ => QueryJson);

        await RunAsync(c, aiQuery: true);

        // AI-запрос: по одному вызову на вакансию, в модель ушло описание вакансии, а не резюме HH.
        Assert.Equal(2, fixture.Gateway.Calls.Count);
        Assert.All(fixture.Gateway.Calls, call =>
        {
            Assert.Equal("hr.hh.query", call.Options.Context!.Purpose);
            Assert.DoesNotContain("ООО «Сеть»", string.Concat(call.Messages.Select(m => m.Content)));
        });
        var config = await c.Db.HhVacancySearches.AsNoTracking().SingleAsync(v => v.VacancyId == c.A);
        Assert.Equal("ai", config.QueryOrigin);
        var search = c.Fake.Requests.Where(r => r.Url.Contains("/resumes?", StringComparison.Ordinal)).Select(r => Uri.UnescapeDataString(r.Url)).First();
        Assert.Contains("text=\"системный администратор\" OR сисадмин&text.logic=all&text.field=title", search);
        Assert.Contains("text=\"Active Directory\"&text.logic=all&text.field=skills,experience", search);
        Assert.Contains("area=2759", search);

        // Без разрешения передавать резюме HH в AI — оценки «пропущено» с причиной, AI не вызывался ни разу для резюме.
        Assert.All(await c.Db.HhMatches.AsNoTracking().ToListAsync(), m => Assert.Equal((HhAnalysisStatus.Skipped, HhMatchAnalysis.NoConsent), (m.AnalysisStatus, m.AnalysisNote)));
        Assert.Empty(await c.Db.RecruitmentJobs.Where(j => j.Queue == RecruitmentQueues.HhMatch).ToListAsync());
        var any = (await c.Db.HhMatches.AsNoTracking().FirstAsync()).Id;
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Analysis.QueueMatchAsync(any, c.Hr.UserId, default));

        // Тот же запрос при следующем поиске — без нового вызова AI (описание вакансии не менялось).
        await RunAsync(c, aiQuery: true, c.A);
        Assert.Equal(2, fixture.Gateway.Calls.Count);

        // Разрешение дали позже — ближайший поиск ставит в очередь и пропущенных раньше (в пределах чисел).
        await AllowAiAsync(c);
        await RunAsync(c, aiQuery: true, c.A);
        Assert.Equal(2, await c.Db.RecruitmentJobs.CountAsync(j => j.Queue == RecruitmentQueues.HhMatch));
        Assert.All(await c.Db.HhMatches.AsNoTracking().Where(m => m.VacancyId == c.A).ToListAsync(), m => Assert.Equal(HhAnalysisStatus.Pending, m.AnalysisStatus));
    }

    [PostgresFact]
    public async Task With_consent_matches_are_scored_on_the_server_with_history_notifications_and_weight_rescore()
    {
        using var c = await StartAsync();
        await AllowAiAsync(c);
        await c.Store.SaveSettingsAsync(c.Hr, new HhSearchSettingsInput(AiPerVacancyRun: 1, AiPerDay: 2), default);

        // Поиск по вакансии A: в очередь — одна оценка (число на запуск = 1), лучшая по месту в выдаче.
        await RunAsync(c, aiQuery: false, c.A);
        var run = await c.Db.HhSearchRuns.AsNoTracking().SingleAsync();
        Assert.Equal(1, run.Analyzed);
        Assert.Single(await c.Db.RecruitmentJobs.Where(j => j.Queue == RecruitmentQueues.HhMatch).ToListAsync());

        fixture.Gateway.Script.Enqueue(_ => HighScore);
        await DrainAsync(c);
        var s1 = await c.Db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s1");
        var match = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.ResumeRowId == s1.Id && m.VacancyId == c.A);
        // Итог — модель Match Score (AI-разбор + отраслевой анализ): 93 %; версия 1 — оценка правилами сразу после поиска, версия 2 — AI.
        Assert.Equal((HhAnalysisStatus.Done, 93, 100, 0, "short", "very_high", HhMatchRules.PassToHr, 2),
            (match.AnalysisStatus, match.Score, match.Completeness, match.Unconfirmed, match.Basis, match.Category, match.Recommendation, match.AnalysisVersion));
        var call = fixture.Gateway.Calls.Single(x => x.Options.Context!.Purpose == "hr.hh.match");
        var sent = string.Concat(call.Messages.Select(m => m.Content));
        Assert.Contains("[J1] Системный администратор — ООО «Сеть»", sent);
        Assert.Contains("full=\"false\"", sent);
        Assert.DoesNotContain("Мужской", sent); // пол из HH не берётся вовсе
        Assert.Equal(93, (await c.Db.HhProspects.AsNoTracking().SingleAsync(p => p.Id == match.ProspectId)).BestScore);
        Assert.Equal((ContactUnlockEligibility.Eligible, "A"), (match.Eligibility, match.MatchGroup));
        var details = HhMatchRules.Details(match.DetailsJson)!;
        Assert.Equal("Windows Server", details.ToVerify.Single());
        Assert.True(details.RelevantExperienceMonths > 40); // профильный стаж — по отмеченному месту работы [J1] (с 10.2022 по сегодня)
        var models = await c.Db.HhMatchScores.AsNoTracking().Where(s => s.MatchId == match.Id).OrderBy(s => s.Version).Select(s => s.Model).ToListAsync();
        Assert.Equal(2, models.Count); // правила сразу после поиска, затем AI-оценка (итог записан в неё же)
        Assert.Equal(HhMatchEvaluator.EngineModel, models[0]);
        Assert.NotEqual(HhMatchEvaluator.EngineModel, models[1]);

        // 90%+ — уведомление HR со ссылкой на карточку; одно на соответствие.
        var note = await c.Db.UserNotifications.AsNoTracking().SingleAsync(n => n.RecipientId == c.HrUser && n.Title.StartsWith("HH: кандидат"));
        Assert.Equal(("HH: кандидат 93% — Системный администратор", $"/hr/recruitment/hh-search/{match.ProspectId}?vacancy={c.A}"), (note.Title, note.Link));
        Assert.Contains("предварительно — по краткому резюме", note.Body);

        // Веса вакансии изменились — оценка пересчитана без вызова AI; в истории — вторая версия «по новым весам».
        var calls = fixture.Gateway.Calls.Count;
        await c.Store.SaveVacancySearchAsync(c.Hr, c.A, new HhVacancySearchInput(Weights: new Dictionary<string, int>
            { ["skills"] = 10, ["experience"] = 10, ["duties"] = 10, ["practice"] = 10, ["extra"] = 60 }), default);
        c.Db.ChangeTracker.Clear();
        Assert.Equal(calls, fixture.Gateway.Calls.Count);
        var rescored = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.Id == match.Id);
        Assert.Equal((3, HhSearchStore.WeightsModel), (rescored.AnalysisVersion, rescored.Model));
        Assert.NotEqual(93, rescored.Score);
        Assert.Contains(await c.Db.HhProspectEvents.AsNoTracking().Where(e => e.MatchId == match.Id).Select(e => e.Kind).ToListAsync(), k => k == "rescored");

        // Суточное число (2): одна оценка уже была, s2 — вторая (кнопкой), третьей — нет.
        var s2 = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.VacancyId == c.A && m.Id != match.Id);
        await c.Analysis.QueueMatchAsync(s2.Id, c.Hr.UserId, default);
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Analysis.QueueMatchAsync(match.Id, c.Hr.UserId, default));
    }

    [PostgresFact]
    public async Task Another_vacancy_is_scored_separately_and_missing_ai_gives_a_clear_error()
    {
        using var c = await StartAsync();
        await AllowAiAsync(c);
        await RunAsync(c, aiQuery: false, c.A);
        fixture.Gateway.Script.Enqueue(_ => HighScore);
        fixture.Gateway.Script.Enqueue(_ => HighScore);
        await DrainAsync(c);

        // Тот же человек относительно вакансии B — своё соответствие и своя оценка (вакансия B в вопросе к модели).
        var prospect = (await c.Db.HhProspectResumes.AsNoTracking().SingleAsync(r => r.ResumeId == "s1")).ProspectId;
        var matchB = await c.Analysis.AddVacancyAsync(prospect, c.B, c.Hr.UserId, default);
        fixture.Gateway.Script.Enqueue(_ => HighScore.Replace("\"points\":28", "\"points\":10"));
        await DrainAsync(c);
        var b = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.Id == matchB);
        // Итог Match Score по AI-разбору и правилам: опыт сисадмина для «инженера техподдержки» засчитывается не полностью.
        Assert.Equal((HhAnalysisStatus.Done, 63), (b.AnalysisStatus, b.Score));
        Assert.Contains("Инженер техподдержки", string.Concat(fixture.Gateway.Calls[^1].Messages.Select(m => m.Content)));
        Assert.Equal(2, await c.Db.HhMatches.CountAsync(m => m.ProspectId == prospect));

        // AI не настроен (нет ответа модели) — «AI-анализ не выполнен» с понятной причиной, без бесконечных повторов.
        var s2 = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.VacancyId == c.A && m.ProspectId != prospect);
        await c.Analysis.QueueMatchAsync(s2.Id, c.Hr.UserId, default);
        await DrainAsync(c);
        var failed = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.Id == s2.Id);
        Assert.Equal(HhAnalysisStatus.Failed, failed.AnalysisStatus);
        Assert.Contains("AI не настроен", failed.AnalysisNote);
    }
}
