using OneBase.Application.Recruitment.Hh;
using OneBase.Application.Recruitment.Screening;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Отраслевой анализ и Match Score «HeadHunter AI Search» (правила, без базы и AI): сценарии ТЗ — супервайзер FMCG, напитки, промышленная химия,
/// агент по продуктам, агент по химии, продавец автомобилей, неполное резюме, агент без управления на супервайзера, бухгалтер и сисадмин.
/// </summary>
public class HhAdvancedMatchingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    private static readonly HhVacancyBrief Supervisor = new("Супервайзер отдела продаж", "Отдел продаж",
        "Управление командой торговых агентов, контроль выполнения плана продаж, развитие территории, контроль маршрутов, работа с дебиторской задолженностью. "
        + "Продажа конфет, шоколада, печенья и кексов в продуктовые магазины и мини-маркеты, работа с дистрибьюторами.",
        "Опыт работы супервайзером от 2 лет в FMCG обязательно", "5/2", "Ташкент", 9_000_000, 14_000_000, "full");

    private static readonly HhVacancyBrief Agent = new("Торговый агент", "Отдел продаж",
        "Посещение торговых точек по маршруту, сбор заказов, выкладка товара, работа с дебиторской задолженностью. Продажа конфет, кексов и печенья в продуктовые магазины.",
        null, null, "Ташкент", 5_000_000, 8_000_000, "full");

    private static readonly HhVacancyBrief Accountant = new("Бухгалтер", "Бухгалтерия", "Ведение учёта, первичная документация, налоговая отчётность.",
        "Опыт от 2 лет. Знание 1С, налоговый учёт, отчётность.", null, "Ташкент", 8_000_000, 12_000_000, "full");

    internal static HhResumeData Resume(bool full, params HhJob[] jobs) => new(
        "r1", full, jobs.FirstOrDefault()?.Position, "Ташкент", 10_000_000, "UZS",
        jobs.Sum(j => CompetencyProfiles.Months(j.Start, j.End, Now) ?? 0), jobs, null, [], full ? ["1С", "Excel", "Переговоры"] : [], null, [], [], [], [], null, [], null, [], [], [],
        null, Now, null, null, "o1", true, null, [], null, null, null, [], [], new HhContactLinks(null, null), null, string.Empty);

    private static HhJob Job(string position, string? description, string start, string? end = null, string? industry = null, string company = "ООО Компания") =>
        new(company, position, start, end, description, industry, "Ташкент");

    private static MatchScoreBreakdown Score(HhVacancyBrief vacancy, HhResumeData resume, CompanyProfile? company = null, string? hr = null,
        IReadOnlyList<HhJobProfileDraft>? ai = null)
    {
        var profile = CompetencyProfiles.Vacancy(vacancy, company);
        var (text, _) = HhMatchRules.ResumeText(resume);
        var candidate = CompetencyProfiles.Candidate(resume, ai, ScreeningRules.NormalizeSource(text), Now);
        return AdvancedMatching.Evaluate(new MatchInput(profile, candidate, resume, vacancy, null, MatchThresholds.Default, false, hr, null, Now));
    }

    private static readonly HhResumeData FmcgSupervisor = Resume(true,
        Job("Супервайзер", "Управлял командой из 8 торговых агентов, контроль выполнения плана продаж и маршрутов, работа с продуктовыми магазинами и дистрибьюторами, "
            + "дебиторская задолженность. Продажа кондитерских изделий и напитков. Выполнение плана 115%.", "2021-01-01"),
        Job("Торговый агент", "Продажа продуктов питания в торговые точки по маршруту, сбор заказов, выкладка.", "2018-03-01", "2020-12-01"));

    [Fact]
    public void Vacancy_profile_is_built_from_text_and_company_profile()
    {
        var p = CompetencyProfiles.Vacancy(Supervisor);
        Assert.Equal(IndustryTaxonomy.SalesSupervisor, p.Role);
        Assert.Contains("confectionery", p.Products);
        Assert.Contains("retail_outlets", p.Channels);
        Assert.Contains("wholesale_distribution", p.Channels);
        Assert.Equal("field_route", p.Model);
        Assert.True(p.ManagementRequired);
        Assert.Equal(24, p.RequiredMonths);
        Assert.Contains("manage_agents", p.Duties);
        Assert.Contains("receivables", p.Duties);
        Assert.NotEmpty(p.Critical);
        Assert.Equal(100, p.Weights.Values.Sum());
        Assert.Equal(20, p.Weights["management"]);

        // Вакансия без товаров и каналов в тексте — из профиля компании, с пометкой источника; управление агенту не нужно (вес перераспределён).
        var bare = CompetencyProfiles.Vacancy(new HhVacancyBrief("Торговый агент", null, "Работа по Ташкенту.", null, null, "Ташкент", null, null, null),
            new CompanyProfile(["confectionery", "food"], ["retail_outlets"], "field_route"));
        Assert.Equal(["confectionery", "food"], bare.Products);
        Assert.Contains(bare.Evidence, e => e.Source == "company");
        Assert.Equal(0, bare.Weights["management"]);
        Assert.Equal(100, bare.Weights.Values.Sum());
    }

    [Fact]
    public void Fmcg_supervisor_gets_high_score_and_is_eligible()
    {
        var b = Score(Supervisor, FmcgSupervisor);
        Assert.True(b.Score >= 80, $"score {b.Score}");
        Assert.Equal("A", b.Group);
        Assert.True(b.IndustryMatch >= 85, $"industry {b.IndustryMatch}");
        Assert.True(b.ManagementMatch >= 90);
        Assert.Equal(ContactUnlockEligibility.Eligible, b.Eligibility);
        Assert.Equal(8, b.Candidate.MaxTeamSize);
        Assert.Contains(b.Why, w => w.Text.Contains("до 8 человек"));
        Assert.Contains(b.Why, w => w.Text.Contains("хорошо соответствует"));
        Assert.Contains(b.Candidate.Results, r => r.Text.Contains("115%"));
    }

    [Fact]
    public void Beverages_supervisor_with_same_channels_scores_high()
    {
        var b = Score(Supervisor, Resume(true, Job("Супервайзер",
            "Команда из 6 торговых представителей. Продажа напитков (соки, газированные напитки) в магазины и мини-маркеты, контроль маршрутов, выкладка, "
            + "дебиторская задолженность, выполнение плана продаж.", "2020-05-01")));
        Assert.True(b.Score >= 65, $"score {b.Score}");
        Assert.True(b.IndustryMatch >= 75, $"industry {b.IndustryMatch}");
        Assert.Contains(b.Group, new[] { "A", "B" });
    }

    [Fact]
    public void Industrial_chemicals_supervisor_is_not_rated_high_automatically()
    {
        var b = Score(Supervisor, Resume(true, Job("Руководитель группы продаж",
            "Продажа промышленной химии и химических реагентов предприятиям и заводам, тендеры, подготовка коммерческих предложений. В подчинении 5 менеджеров.",
            "2019-01-01")));
        Assert.True(b.Score < 65, $"score {b.Score}");
        Assert.True(b.IndustryMatch < 40, $"industry {b.IndustryMatch}");
        Assert.True(b.Industry.KnockOut);
        Assert.Equal(ContactUnlockEligibility.NotEligible, b.Eligibility);
        Assert.Contains("Нерелевантная отрасль", b.EligibilityReason.Text);
        Assert.Contains(b.Why, w => w.Text.Contains("не рекомендуется"));
    }

    [Fact]
    public void Food_agent_is_good_for_agent_vacancy()
    {
        var b = Score(Agent, Resume(true, Job("Торговый агент",
            "Ежедневный объезд торговых точек по маршруту, сбор заказов, выкладка, работа с дебиторской задолженностью, продажа продуктов питания (бакалея, "
            + "молочная продукция) в продуктовые магазины. Выполнение плана 105%.", "2022-01-01")));
        Assert.True(b.Score >= 65, $"score {b.Score}");
        Assert.True(b.IndustryMatch >= 85, $"industry {b.IndustryMatch}");
        Assert.Equal(ContactUnlockEligibility.Eligible, b.Eligibility);
        Assert.Equal("na", b.Criteria.First(c => c.Code == "management").State); // агенту управление не нужно — не ноль, а «неприменимо»
    }

    [Fact]
    public void Industrial_chemicals_agent_is_not_recommended_for_sweets()
    {
        var b = Score(Agent, Resume(true, Job("Торговый представитель",
            "Продажа промышленной химии предприятиям и заводам, работа по тендерам, длинный цикл сделки, подготовка коммерческих предложений.", "2021-02-01")));
        Assert.NotEqual(ContactUnlockEligibility.Eligible, b.Eligibility);
        Assert.NotEqual(ContactUnlockEligibility.NeedsReview, b.Eligibility);
        Assert.True(b.IndustryMatch < 40);
        Assert.Contains(b.LowReasons, r => r.Text.Contains("розничными торговыми точками"));
    }

    [Fact]
    public void Car_sales_manager_is_not_high_for_fmcg_supervisor()
    {
        var b = Score(Supervisor, Resume(true, Job("Менеджер по продаже автомобилей",
            "Консультирование покупателей в автосалоне, продажа автомобилей физическим лицам, выполнение плана 120%.", "2020-01-01")));
        Assert.True(b.Score < 65, $"score {b.Score}");
        Assert.NotEqual(ContactUnlockEligibility.Eligible, b.Eligibility);
        Assert.True(b.IndustryMatch < 50);
    }

    [Fact]
    public void Short_resume_gives_insufficient_data_not_invented_score()
    {
        var b = Score(Agent, Resume(false, Job("Менеджер", null, "2022-01-01", company: "Кондитерская фабрика")));
        Assert.Equal(ContactUnlockEligibility.InsufficientData, b.Eligibility);
        Assert.True(b.Confidence < 50);
        // Из названия компании отрасль не выводится: товаров нет — «неизвестно».
        Assert.Empty(b.Candidate.Products);
        Assert.Contains("products", b.Candidate.Unknown);
        Assert.Equal("unknown", b.Criteria.First(c => c.Code == "industry").State);
        Assert.Contains("полное резюме", b.EligibilityReason.Text);
    }

    [Fact]
    public void Fmcg_agent_without_management_is_not_a_ready_supervisor()
    {
        var b = Score(Supervisor, Resume(true, Job("Торговый агент",
            "Продажа кондитерских изделий в продуктовые магазины по маршруту, сбор заказов, выкладка, дебиторская задолженность. Выполнение плана 110%.",
            "2019-01-01")));
        Assert.True(b.ManagementMatch < 50);
        Assert.NotEqual(ContactUnlockEligibility.Eligible, b.Eligibility);
        Assert.True(b.IndustryMatch >= 85);

        // HR проверил вручную и допустил — допуск с причиной.
        var approved = Score(Supervisor, Resume(true, Job("Торговый агент",
            "Продажа кондитерских изделий в продуктовые магазины по маршруту, сбор заказов, выкладка, дебиторская задолженность. Выполнение плана 110%.",
            "2019-01-01")), hr: "approve");
        if (b.Eligibility == ContactUnlockEligibility.NeedsReview)
        {
            Assert.Equal(ContactUnlockEligibility.Eligible, approved.Eligibility);
            Assert.Contains("Допущен HR", approved.EligibilityReason.Text);
        }
    }

    [Fact]
    public void Ai_job_findings_without_verified_quote_are_ignored()
    {
        var resume = Resume(true, Job("Менеджер", "Работа с клиентами, оформление документов.", "2021-01-01"));
        var fake = new HhJobProfileDraft(1, ["confectionery"], ["retail_outlets"], "field_route", IndustryTaxonomy.SalesAgent, 12, ["рост продаж на 300%"],
            ["продавал конфеты в 200 магазинов"]);
        var b = Score(Agent, resume, ai: [fake]);
        Assert.Empty(b.Candidate.Products);
        Assert.Null(b.Candidate.MaxTeamSize);
        Assert.Empty(b.Candidate.Results);

        var real = fake with { Quotes = ["Работа с клиентами, оформление документов"] };
        Assert.Contains("confectionery", Score(Agent, resume, ai: [real]).Candidate.Products);
    }

    [Fact]
    public void Non_sales_vacancies_use_their_own_competencies()
    {
        var accountant = Score(Accountant, Resume(true, Job("Главный бухгалтер",
            "Ведение учёта в 1С, налоговая отчётность, НДС, первичная документация, акты сверки, расчёт зарплаты.", "2018-01-01")));
        Assert.Equal(IndustryTaxonomy.Accountant, CompetencyProfiles.Vacancy(Accountant).Role);
        Assert.True(accountant.Score >= 65, $"score {accountant.Score}");
        Assert.True(accountant.SkillsMatch >= 60);

        var admin = Score(Accountant, Resume(true, Job("Системный администратор",
            "Администрирование Windows Server и Linux, Active Directory, сети, резервное копирование.", "2018-01-01")));
        Assert.True(admin.Score < 50, $"score {admin.Score}");
        Assert.Equal("D", admin.Group);
        Assert.Equal(ContactUnlockEligibility.NotEligible, admin.Eligibility);

        var sysadminVacancy = new HhVacancyBrief("Системный администратор", "ИТ", "Обслуживание серверов, сети, резервное копирование.",
            "Windows Server, Linux, Active Directory, Kerio, виртуализация.", null, "Ташкент", null, null, null);
        var sa = Score(sysadminVacancy, Resume(true, Job("Системный администратор",
            "Администрирование Windows Server и Linux, Active Directory, Kerio Control, VMware, резервное копирование, сети.", "2019-01-01")));
        Assert.True(sa.Score >= 80, $"score {sa.Score}");
        Assert.Equal(35, CompetencyProfiles.Vacancy(sysadminVacancy).Weights["skills"]);
    }

    [Fact]
    public void Household_chemicals_in_retail_is_medium_or_high_when_channels_match()
    {
        var b = Score(Supervisor, Resume(true, Job("Супервайзер",
            "Команда из 7 торговых агентов, продажа бытовой химии в продуктовые магазины и мини-маркеты по маршруту, работа с дистрибьюторами.", "2020-01-01")));
        Assert.InRange(b.IndustryMatch ?? 0, 60, 89);
        Assert.False(b.Industry.KnockOut);
    }

    [Fact]
    public void Already_unlocked_and_thresholds()
    {
        var profile = CompetencyProfiles.Vacancy(Supervisor);
        var (text, _) = HhMatchRules.ResumeText(FmcgSupervisor);
        var candidate = CompetencyProfiles.Candidate(FmcgSupervisor, null, ScreeningRules.NormalizeSource(text), Now);
        var opened = AdvancedMatching.Evaluate(new MatchInput(profile, candidate, FmcgSupervisor, Supervisor, null, MatchThresholds.Default, true, null, null, Now));
        Assert.Equal(ContactUnlockEligibility.AlreadyUnlocked, opened.Eligibility);

        Assert.NotNull(new MatchThresholds(60, 70, 50).Invalid());
        Assert.Null(new MatchThresholds(90, 70, 40, 60).Invalid());
        var strict = AdvancedMatching.Evaluate(new MatchInput(profile, candidate, FmcgSupervisor, Supervisor, null, new MatchThresholds(99, 98, 97), false, null, null, Now));
        Assert.Equal("D", strict.Group);
        Assert.Equal(ContactUnlockEligibility.NotEligible, strict.Eligibility);
    }
}
