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
using OneBase.Domain.Recruitment;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Recruitment;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// ContactUnlockEligibility на настоящей базе (подставной HH, без AI): низкое соответствие и недостаточные данные — без платного открытия;
/// «нужна проверка HR» — открыть можно только после ручной проверки с причиной; повторный поиск и пересчёт не плодят дублей и версий; причины —
/// в карточке кандидата.
/// </summary>
public class HhContactEligibilityTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly MethodInfo Parse = typeof(TelegramAccountService).Assembly.GetType("OneBase.Infrastructure.Recruitment.HhClient")!
        .GetMethod("Resume", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    /// <summary>Резюме из подставного HH (со ссылкой на контакты) с нужным опытом; full — с обязанностями.</summary>
    private static HhResumeData Resume(string id, bool full, params HhJob[] jobs) =>
        ((HhResumeData)Parse.Invoke(null, [JsonSerializer.SerializeToElement(FakeHh.FoundResume(id, false, false)), false])!) with
        {
            Full = full, Title = jobs[0].Position, Jobs = jobs, ExperienceMonths = jobs.Sum(j => CompetencyProfiles.Months(j.Start, j.End, Now) ?? 0),
            Skills = full ? ["Переговоры", "Excel"] : [], Area = "Ташкент",
        };

    private static HhJob Job(string position, string? description, string start) => new("ООО Компания", position, start, null, description, null, "Ташкент");

    private sealed record Ctx(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, RecruitmentContext Manager, HhSearchStore Store, HhMatchEvaluator Evaluator,
        HhContacts Contacts, HhProspects Prospects, FakeHh Fake, Guid Vacancy) : IDisposable
    {
        public void Dispose() => Scope.Dispose();
    }

    private async Task<Ctx> StartAsync()
    {
        await fixture.ResetAsync();
        typeof(HhQuotaGuard).GetMethod("ClearPauses", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        foreach (var task in new Func<Task>[]
                 {
                     () => db.HhProspects.ExecuteDeleteAsync(), () => db.HhContactOpenings.ExecuteDeleteAsync(), () => db.HhSearchSettings.ExecuteDeleteAsync(),
                     () => db.HhConnections.ExecuteDeleteAsync(), () => db.HhApiCalls.ExecuteDeleteAsync(), () => db.Candidates.ExecuteDeleteAsync(),
                     () => db.Vacancies.ExecuteDeleteAsync(),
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
        var guard = new HhQuotaGuard(db, fixture.Clock, NullLogger<HhQuotaGuard>.Instance);
        var hh = new HhService(db, (IHhApi)Activator.CreateInstance(type, new HttpClient(fake))!, guard, sp.GetRequiredService<IDataProtectionProvider>(),
            sp.GetRequiredService<RecruitmentService>(), sp.GetRequiredService<RecruitmentExceptions>(), sp.GetRequiredService<IAuditLogger>(), fixture.Clock,
            NullLogger<HhService>.Instance);
        var hr = new RecruitmentContext(fixture.AdminId, true, true, []);
        await hh.SaveSettingsAsync(hr, new HhSettingsInput("client-1", "secret-1", "https://onebase.example.com/hr/recruitment/hh/callback", "dev@example.com", true), default);
        var url = await hh.StartConnectAsync(hr, default);
        await hh.CompleteConnectAsync(hr, "code-1", Uri.UnescapeDataString(url.Split("state=")[1].Split('&')[0]), default);

        var it = (await db.Departments.FirstAsync(d => d.Code == "it")).Id;
        var recruitment = sp.GetRequiredService<RecruitmentService>();
        var vacancy = await recruitment.CreateVacancyAsync(hr, new VacancyInput("Супервайзер отдела продаж", it,
            "Управление командой торговых агентов, контроль выполнения плана продаж, развитие территории, контроль маршрутов, дебиторская задолженность. "
            + "Продажа конфет, шоколада и печенья в продуктовые магазины и мини-маркеты, работа с дистрибьюторами.",
            "Опыт работы супервайзером от 2 лет в FMCG обязательно", "5/2", 9_000_000, 14_000_000, "Ташкент", "full", 1, null), default);
        await recruitment.SetVacancyStatusAsync(hr, vacancy.Id, VacancyStatus.Open, default);
        var store = sp.GetRequiredService<HhSearchStore>();
        var evaluator = RecruitmentHhContactsTests.Evaluator(db, store, sp);
        var contacts = new HhContacts(db, store, evaluator, hh, guard, sp.GetRequiredService<IAuditLogger>(), fixture.Clock, NullLogger<HhContacts>.Instance);
        var prospects = new HhProspects(db, store, hh, sp.GetRequiredService<HhMatchAnalysis>(), evaluator, recruitment, guard, sp.GetRequiredService<IAuditLogger>(),
            fixture.Clock);
        return new Ctx(scope, db, hr, hr with { CanOpenHhContacts = true }, store, evaluator, contacts, prospects, fake, vacancy.Id);
    }

    private static int ContactRequests(FakeHh fake) => fake.Requests.Count(r => r.Url.Contains("with_contact=", StringComparison.Ordinal));

    private async Task<(Guid Prospect, HhMatch Match)> FindAsync(Ctx c, HhResumeData resume, int rank)
    {
        var r = await c.Store.UpsertFoundAsync(resume, c.Vacancy, null, rank, default);
        await c.Evaluator.EvaluateVacancyAsync(c.Vacancy, default);
        c.Db.ChangeTracker.Clear();
        return (r.ProspectId, await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.Id == r.MatchId));
    }

    [PostgresFact]
    public async Task Paid_contacts_only_for_eligible_and_hr_reviewed_candidates()
    {
        using var c = await StartAsync();

        // Краткое резюме без обязанностей — «недостаточно данных»: окно не даёт открыть, открытие отклоняется до запроса в HH.
        var (shortId, shortMatch) = await FindAsync(c, Resume("s11", false, Job("Менеджер", null, "2021-01-01")), 1);
        Assert.Equal(ContactUnlockEligibility.InsufficientData, shortMatch.Eligibility);
        var quote = await c.Contacts.QuoteAsync(c.Manager, shortId, c.Vacancy, default);
        Assert.False(quote.CanOpen);
        Assert.Contains("Недостаточно данных", quote.Blocked);
        Assert.Equal(ContactUnlockEligibility.InsufficientData, quote.Eligibility);
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Contacts.OpenAsync(c.Manager, shortId, c.Vacancy, default));
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Evaluator.DecideAsync(c.Hr, shortMatch.Id, new HhEligibilityInput("approve", "смотрел"), default));

        // Супервайзер промышленной химии (заводы, тендеры) — нерелевантная отрасль и модель продаж: «не открывать», HR допустить не может.
        var (chemId, chem) = await FindAsync(c, Resume("s12", true, Job("Руководитель группы продаж",
            "Продажа промышленной химии и химических реагентов предприятиям и заводам, тендеры, коммерческие предложения. В подчинении 5 менеджеров.", "2019-01-01")), 2);
        Assert.Equal(ContactUnlockEligibility.NotEligible, chem.Eligibility);
        Assert.False((await c.Contacts.QuoteAsync(c.Manager, chemId, c.Vacancy, default)).CanOpen);
        var refused = await Assert.ThrowsAsync<FieldValidationException>(() => c.Evaluator.DecideAsync(c.Hr, chem.Id, new HhEligibilityInput("approve", "хочу"), default));
        Assert.Contains("Низкое соответствие", refused.Message);

        // Агент FMCG без управления — «нужна проверка HR»; допуск — только с причиной, после него — окно разрешает, контакт открывается один раз.
        var (agentId, agent) = await FindAsync(c, Resume("s13", true, Job("Торговый агент",
            "Продажа кондитерских изделий в продуктовые магазины по маршруту, сбор заказов, выкладка, дебиторская задолженность. Выполнение плана 110%.",
            "2019-01-01")), 3);
        Assert.Equal(ContactUnlockEligibility.NeedsReview, agent.Eligibility);
        var blocked = await c.Contacts.QuoteAsync(c.Manager, agentId, c.Vacancy, default);
        Assert.False(blocked.CanOpen);
        Assert.Contains("Нужна проверка HR", blocked.Blocked);
        await Assert.ThrowsAsync<FieldValidationException>(() => c.Evaluator.DecideAsync(c.Hr, agent.Id, new HhEligibilityInput("approve", " "), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            c.Evaluator.DecideAsync(c.Hr with { CanManage = false }, agent.Id, new HhEligibilityInput("approve", "смотрел"), default));
        Assert.Equal(0, ContactRequests(c.Fake));

        var reviewed = await c.Evaluator.DecideAsync(c.Hr, agent.Id, new HhEligibilityInput("approve", "Созвонились через HH-чат: руководил стажёрами"), default);
        Assert.Equal(ContactUnlockEligibility.Eligible, reviewed.Eligibility);
        Assert.Contains("Допущен HR", reviewed.EligibilityReason);
        c.Db.ChangeTracker.Clear();
        Assert.True((await c.Contacts.QuoteAsync(c.Manager, agentId, c.Vacancy, default)).CanOpen);
        var opened = await c.Contacts.OpenAsync(c.Manager, agentId, c.Vacancy, default);
        Assert.Equal("Opened", opened.Status);
        Assert.Equal(1, ContactRequests(c.Fake));
        c.Db.ChangeTracker.Clear();
        Assert.Equal(ContactUnlockEligibility.AlreadyUnlocked, (await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.Id == agent.Id)).Eligibility);
        Assert.Equal("Opened", (await c.Contacts.OpenAsync(c.Manager, agentId, c.Vacancy, default)).Status); // повторно — без списания
        Assert.Equal(1, ContactRequests(c.Fake));
        Assert.Contains(await c.Db.HhProspectEvents.AsNoTracking().Where(e => e.ProspectId == agentId).Select(e => e.Kind).ToListAsync(), k => k == "eligibility_review");

        // Супервайзер FMCG — допущен сразу (открытие всё равно — только после подтверждения в окне).
        var (fmcgId, fmcg) = await FindAsync(c, Resume("s14", true, Job("Супервайзер",
            "Управлял командой из 8 торговых агентов, контроль выполнения плана продаж и маршрутов, работа с продуктовыми магазинами и дистрибьюторами, "
            + "дебиторская задолженность. Продажа кондитерских изделий и напитков. Выполнение плана 115%.", "2020-01-01")), 4);
        Assert.Equal((ContactUnlockEligibility.Eligible, "A"), (fmcg.Eligibility, fmcg.MatchGroup));
        Assert.True((await c.Contacts.QuoteAsync(c.Manager, fmcgId, c.Vacancy, default)).CanOpen);
    }

    [PostgresFact]
    public async Task Repeated_search_does_not_duplicate_and_card_shows_reasons()
    {
        using var c = await StartAsync();
        var resume = Resume("s15", true, Job("Супервайзер",
            "Команда из 6 торговых представителей. Продажа напитков в магазины и мини-маркеты, контроль маршрутов, выкладка, дебиторская задолженность.", "2020-05-01"));
        var (id, first) = await FindAsync(c, resume, 1);
        var versions = await c.Db.HhMatchScores.CountAsync(s => s.MatchId == first.Id);

        // Тот же человек в следующем поиске и повторные пересчёты — та же запись, то же соответствие, без новых версий.
        await FindAsync(c, resume, 1);
        await c.Evaluator.EvaluateVacancyAsync(c.Vacancy, default);
        await c.Evaluator.BackfillAsync(100, default);
        Assert.Equal(1, await c.Db.HhProspects.CountAsync());
        Assert.Equal(1, await c.Db.HhMatches.CountAsync());
        Assert.Equal(versions, await c.Db.HhMatchScores.CountAsync(s => s.MatchId == first.Id));

        // Пороги вакансии строже — группа и допуск меняются, в истории — новая версия с причиной.
        await c.Store.SaveVacancySearchAsync(c.Hr, c.Vacancy, new HhVacancySearchInput(Thresholds: new MatchThresholds(99, 98, 97, 50)), default);
        await c.Evaluator.EvaluateVacancyAsync(c.Vacancy, default);
        c.Db.ChangeTracker.Clear();
        var strict = await c.Db.HhMatches.AsNoTracking().SingleAsync(m => m.Id == first.Id);
        Assert.Equal(("D", ContactUnlockEligibility.NotEligible), (strict.MatchGroup, strict.Eligibility));
        Assert.Equal(versions + 1, await c.Db.HhMatchScores.CountAsync(s => s.MatchId == first.Id));

        // Карточка: разбор, «почему», недостающее, допуск с причиной, профиль вакансии, история с допуском.
        var card = await c.Prospects.ViewAsync(c.Hr, id, default);
        var m = Assert.Single(card.Matches);
        Assert.NotNull(m.Breakdown);
        Assert.NotEmpty(m.Breakdown!.Why);
        Assert.Contains(m.Breakdown.Why, w => w.Text.Contains("Каналы продаж"));
        Assert.Equal(7, m.Breakdown.Criteria.Count);
        Assert.NotNull(m.EligibilityReason);
        Assert.Equal(IndustryTaxonomy.SalesSupervisor, m.Profile!.Role);
        Assert.Contains(m.History, h => h.Eligibility == ContactUnlockEligibility.NotEligible);
        Assert.Contains(card.Events, e => e.Kind == "eligibility");

        // Фильтры списка: группа и допуск.
        Assert.Single((await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(Group: "D"), default)).Items);
        Assert.Empty((await c.Prospects.ListAsync(c.Hr, new HhProspectQuery(Eligibility: ContactUnlockEligibility.Eligible), default)).Items);
    }
}
