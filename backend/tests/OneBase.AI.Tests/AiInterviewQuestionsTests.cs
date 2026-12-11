using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.AI.Recruitment;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Jobs;
using OneBase.Application.Telegram;
using OneBase.Application.Telegram.Routing;
using OneBase.Domain.Identity;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Telegram;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Telegram;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// AI Dynamic Interview Questions без базы: промпт генерации строится из самой вакансии (10 разных должностей), очистка набора (повторы, в том
/// числе разными словами, выключенные категории, лишние вопросы, вопросы HR остаются), настройки, рекомендация отчёта, разбор ответа модели.
/// </summary>
public class AiQuestionRulesTests
{
    public static readonly TheoryData<string, string, string, string> Jobs = new()
    {
        { "Системный администратор", "Обеспечение бесперебойной работы компьютеров, серверов, Windows, 1С, Kerio, сетевой инфраструктуры, принтеров и резервного копирования", "Опыт от 2 лет, Active Directory", "Kerio" },
        { "Бухгалтер", "Ведение первичных документов, расчёт заработной платы, налоговая отчётность в 1С", "Знание НК РУз, 1С:Бухгалтерия", "налоговая отчётность" },
        { "Менеджер по продажам", "Поиск клиентов, переговоры, выполнение плана продаж, работа в CRM", "Опыт B2B продаж", "плана продаж" },
        { "HR-специалист", "Поиск кандидатов, проведение интервью, оценка компетенций, закрытие вакансий", "Опыт подбора от 1 года", "закрытие вакансий" },
        { "Маркетолог", "Маркетинговая стратегия, рекламные кампании, аналитика CAC, CPL, ROI, рекламные кабинеты", "Опыт таргетированной рекламы", "CPL" },
        { "Руководитель отдела продаж", "Управление командой из 12 торговых представителей, KPI, планирование, контроль эффективности", "Опыт руководства от 3 лет", "KPI" },
        { "Водитель-экспедитор", "Развозка кондитерских изделий по магазинам Ташкента, приём и сдача накладных", "Права категории C", "накладных" },
        { "Кладовщик", "Приёмка и отгрузка товара, инвентаризация, учёт в складской программе", "Опыт работы на складе", "инвентаризация" },
        { "Технолог кондитерского производства", "Контроль рецептур, выпуск партий, контроль качества сырья и готовой продукции", "Профильное образование", "рецептур" },
        { "Оператор call-центра", "Приём звонков клиентов, оформление заказов, работа с жалобами", "Грамотная речь, русский и узбекский", "жалобами" },
    };

    [Theory]
    [MemberData(nameof(Jobs))]
    public void Generation_prompt_is_built_from_the_vacancy_itself(string title, string duties, string requirements, string marker)
    {
        var vacancy = new Vacancy { Title = title, Description = duties, Requirements = requirements, Conditions = "Пн–пт", City = "Ташкент" };
        var message = VacancyQuestionGenerator.UserMessage(new QuestionGenerationRequest(vacancy, "Отдел", AiQuestionRules.Defaults, [], []));
        Assert.Contains($"Должность: {title}", message);
        Assert.Contains(marker, message);
        Assert.Contains(requirements, message);
        Assert.Contains("professional: on, вопросов — 7", message);
        Assert.Contains("management: auto", message);
        Assert.Contains("technical: auto", message);
        Assert.Contains("только из того, что есть в этой вакансии", VacancyQuestionGenerator.Prompt);
    }

    [Fact]
    public void Clean_keeps_hr_questions_first_and_drops_rephrased_duplicates_off_categories_and_overflow()
    {
        var settings = AiQuestionRules.Defaults with
        {
            Counts = AiQuestionRules.DefaultCounts.ToDictionary(x => x.Key, x => x.Key == AiQuestionRules.Professional ? 2 : x.Value),
            Modes = AiQuestionRules.DefaultModes.ToDictionary(x => x.Key, x => x.Key == AiQuestionRules.Management ? "off" : x.Value),
        };
        var keep = new[] { new AiQuestionRules.Draft("professional", "Домен", "Как вы диагностируете проблему, если пользователь не может войти в домен?", "standard", null, "hr", true) };
        var generated = new[]
        {
            Q("professional", "Как диагностировать проблему, когда пользователь не может войти в домен?"), // то же разными словами
            Q("professional", "Как организовать резервное копирование Windows Server?"),
            Q("professional", "Как работает Active Directory?"), // сверх количества (2 с вопросом HR)
            Q("management", "Как вы ставите KPI команде?"), // категория выключена
            Q("situational", "Сервер 1С перестал отвечать. Какие ваши первые действия?"),
            Q("unknown", "Вопрос неизвестной категории про что-то важное"),
            Q("behavioral", "коротко"),
        };
        var clean = AiQuestionRules.Clean(generated, keep, settings, out var notes);
        Assert.Equal(["Как вы диагностируете проблему, если пользователь не может войти в домен?", "Как организовать резервное копирование Windows Server?",
            "Сервер 1С перестал отвечать. Какие ваши первые действия?"], clean.Select(q => q.Text));
        Assert.True(clean[0].Approved);
        Assert.Contains(notes, n => n.StartsWith("повторов", StringComparison.Ordinal));
        Assert.Contains(notes, n => n.StartsWith("сверх настройки", StringComparison.Ordinal));
        Assert.Contains(notes, n => n.StartsWith("из выключенных", StringComparison.Ordinal));

        static AiQuestionRules.Draft Q(string c, string t) => new(c, "", t, "standard", "ожидаем ответ", "ai", false);
    }

    [Theory]
    [InlineData("Как вы будете искать причину, если у сотрудников пропал интернет?", "Как будете искать причину, когда у сотрудников пропал интернет?", true)]
    [InlineData("Как работает Active Directory?", "Как работает Active Directory", true)]
    [InlineData("Как диагностировать проблему DNS?", "Работали ли вы с Kerio Control?", false)]
    [InlineData("Как вы работаете с возражениями клиента?", "Как вы ищете новых клиентов?", false)]
    public void Same_question_in_other_words_is_a_duplicate(string a, string b, bool same) => Assert.Equal(same, AiQuestionRules.Same(a, b));

    [Theory]
    [InlineData(2, 9.0, false, AiQuestionRules.InsufficientInfo)]
    [InlineData(5, 7.5, false, AiQuestionRules.PassToHr)]
    [InlineData(5, 7.5, true, AiQuestionRules.AdditionalCheck)]
    [InlineData(6, 5.0, false, AiQuestionRules.AdditionalCheck)]
    public void Recommendation_is_advice_by_rules(int answered, double average, bool coreFailure, string expected) =>
        Assert.Equal(expected, AiQuestionRules.Recommendation(answered, (decimal)average, coreFailure));

    [Fact]
    public void Settings_fall_back_to_defaults_and_clamp_ranges()
    {
        Assert.Equal(AiQuestionRules.Defaults.Counts, AiQuestionRules.Of(null).Counts);
        var s = AiQuestionRules.Of(new VacancyQuestionSettings
        {
            Level = "senior", Difficulty = "nonsense", CountsJson = "{\"professional\":40,\"general\":3}", CategoriesJson = "{\"technical\":\"on\",\"general\":\"bad\"}", ChatBudget = 99,
        });
        Assert.Equal(("senior", "auto", 15, 3, "on", "on", 30), (s.Level, s.Difficulty, s.Counts["professional"], s.Counts["general"], s.Modes["technical"], s.Modes["general"], s.ChatBudget));
    }

    [Fact]
    public void Model_answer_carries_the_asked_question_and_answer_evaluations()
    {
        var d = RecruiterAgent.Parse("""
            {"action":"reply","message":"Как вы проверите DNS?","ask":{"question":"Q7"},
             "evaluations":[{"question":"Q6","answer":"Проверю кабель, роутер и шлюз","score":15,"competency":"Сети","rationale":"Логичный порядок",
               "confirmed":["диагностика сети"],"gaps":["DNS"],"follow_up":true}]}
            """)!;
        Assert.Equal("Q7", d.Ask!.QuestionCode);
        var e = Assert.Single(d.Evaluations!);
        Assert.Equal(("Q6", 15, true, "DNS"), (e.QuestionCode, e.Score, e.FollowUp, e.Gaps.Single()));
        Assert.Equal(AiQuestionRules.Situational, VacancyQuestionGenerator.Category("practical"));
        Assert.Equal(AiQuestionRules.Management, VacancyQuestionGenerator.Category("leadership"));
    }
}

/// <summary>
/// AI Dynamic Interview Questions на PostgreSQL, с подставными моделью и Telegram: набор при создании вакансии (в очереди, один вызов модели),
/// версии (правка HR, новая генерация, возврат), защита от повторной генерации, ошибка генерации; интервью: вопрос из набора своей вакансии,
/// оценки ответов, уточнение, закреплённая версия, отдельные отклики не смешиваются, итоговый отчёт и рекомендация.
/// </summary>
public class AiInterviewQuestionsDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private async Task<(IServiceScope Scope, OneBaseDbContext Db, RecruitmentContext Hr, Guid Department)> StartAsync()
    {
        await fixture.ResetAsync();
        fixture.Clock.Now = null;
        var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        await db.RecruitmentJobs.ExecuteDeleteAsync();
        await db.RecruitmentExceptions.ExecuteDeleteAsync();
        await db.TelegramOutgoingMessages.ExecuteDeleteAsync();
        await db.Candidates.ExecuteDeleteAsync();
        await db.VacancyQuestionSets.ExecuteDeleteAsync();
        await db.Vacancies.ExecuteDeleteAsync();
        foreach (var (code, name) in new[] { ("it", "IT"), ("hr", "HR") })
        {
            if (!await db.Departments.AnyAsync(d => d.Code == code))
            {
                db.Departments.Add(new Department { Code = code, Name = name });
            }
        }

        await db.SaveChangesAsync();

        fixture.Gateway.Script.Clear();
        return (scope, db, new RecruitmentContext(fixture.AdminId, true, true, []), (await db.Departments.FirstAsync(d => d.Code == "it")).Id);
    }

    private async Task DrainAsync()
    {
        fixture.Clock.Now = DateTimeOffset.UtcNow.AddMinutes(1); // автоматическая генерация ставится с задержкой 30 с
        await fixture.Services.GetRequiredService<RecruitmentJobRunner>().DrainAsync(default);
        fixture.Clock.Now = null;
    }

    private const string SysAdminSet = """
        {"profile":{"level":"middle","summary":"Поддержка ИТ-инфраструктуры офиса","keyTasks":["серверы","1С","Kerio"],"mandatorySkills":["Windows Server","Active Directory"],
         "technical":true,"managerial":false},
         "questions":[
          {"category":"general","competency":"Опыт","text":"Расскажите о своём опыте работы системным администратором.","difficulty":"basic","expected":"Сроки, масштаб, задачи"},
          {"category":"general","competency":"Опыт","text":"С каким количеством пользователей вы работали?","difficulty":"basic"},
          {"category":"professional","competency":"Active Directory","text":"Как вы диагностируете проблему, если пользователь не может войти в домен?","difficulty":"standard","expected":"DNS, время, учётная запись, сеть"},
          {"category":"professional","competency":"Active Directory","text":"Как диагностировать проблему, когда пользователь не может войти в домен?","difficulty":"standard"},
          {"category":"professional","competency":"Резервное копирование","text":"Как организовать резервное копирование Windows Server?","difficulty":"standard"},
          {"category":"technical","competency":"Kerio","text":"Работали ли вы с Kerio Control и что в нём настраивали?","difficulty":"standard"},
          {"category":"situational","competency":"1С","text":"Сервер 1С перестал отвечать. Какие ваши первые действия?","difficulty":"advanced"},
          {"category":"behavioral","competency":"Нагрузка","text":"Как вы расставляете приоритеты, когда одновременно жалуются директор и пять сотрудников?","difficulty":"standard"},
          {"category":"management","competency":"KPI","text":"Как вы ставите KPI своей команде?","difficulty":"advanced"}
         ]}
        """;

    private static async Task<Guid> VacancyAsync(IServiceProvider sp, RecruitmentContext hr, Guid department, string title, string description, string requirements)
    {
        var service = sp.GetRequiredService<RecruitmentService>();
        var v = await service.CreateVacancyAsync(hr, new VacancyInput(title, department, description, requirements, "Пн–пт 9:00–18:00", 8_000_000, 12_000_000, "Ташкент",
            "full", 1, null), default);
        return v.Id;
    }

    [PostgresFact]
    public async Task New_vacancy_gets_an_individual_versioned_set_hr_edits_and_regeneration_make_new_versions_and_identical_data_is_not_regenerated()
    {
        var (scope, db, hr, department) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var questions = sp.GetRequiredService<AiQuestionsService>();

        // Создание вакансии — генерация в очереди, по её описанию; один вызов модели.
        var vacancyId = await VacancyAsync(sp, hr, department, "Системный администратор",
            "Обеспечение бесперебойной работы компьютеров сотрудников, серверов, Windows, 1С, Kerio, сетевой инфраструктуры, принтеров и резервного копирования.",
            "Опыт от 2 лет, Active Directory, Windows Server");
        Assert.True((await questions.ViewAsync(hr, vacancyId, default)).Generating);
        fixture.Gateway.Script.Enqueue(m =>
        {
            Assert.Contains("Kerio", m[1].Content);
            Assert.Contains("Системный администратор", m[1].Content);
            return SysAdminSet;
        });
        var calls = fixture.Gateway.Calls.Count;
        await DrainAsync();
        Assert.Equal(calls + 1, fixture.Gateway.Calls.Count);
        Assert.Equal("hr.questions.generate", fixture.Gateway.Calls[^1].Options.Context.Purpose);

        var view = await questions.ViewAsync(hr, vacancyId, default);
        var v1 = view.Active!;
        Assert.Equal((1, "Active", "ai"), (v1.Version, v1.Status, v1.Origin));
        Assert.False(view.Outdated);
        Assert.Equal(8, v1.Questions.Count); // повтор «войти в домен» отброшен
        Assert.Equal(Enumerable.Range(1, 8).Select(i => $"Q{i}"), v1.Questions.Select(q => q.Code));
        Assert.Contains(v1.Questions, q => q.Category == "management"); // auto: модель решила, что относится (для теста)
        Assert.Equal("middle", v1.Profile!.Value.GetProperty("level").GetString());
        Assert.Contains("повторов отброшено: 1", v1.Note);

        // Та же вакансия ещё раз — автоматически не генерируется (набор есть); правка описания — набор «устарел», но не перезаписан.
        Assert.False(await AiQuestionsService.RequestAutoAsync(db, fixture.Clock, vacancyId, default));
        var service = sp.GetRequiredService<RecruitmentService>();
        await service.UpdateVacancyAsync(hr, vacancyId, new VacancyInput("Системный администратор", department, "Серверы, 1С, Kerio, Mikrotik и видеонаблюдение.",
            "Опыт от 2 лет", "Пн–пт 9:00–18:00", 8_000_000, 12_000_000, "Ташкент", "full", 1, null), default);
        view = await questions.ViewAsync(hr, vacancyId, default);
        Assert.True(view.Outdated);
        Assert.False(view.Generating);
        Assert.Equal(1, view.Active!.Version);

        // Правка HR: утвердил вопрос, добавил свой, удалил один — новая версия; повтор разными словами — ошибка.
        var edited = v1.Questions.Where(q => q.Code != "Q8")
            .Select(q => new AiQuestionInput(q.Category, q.Competency, q.Text, q.Difficulty, q.Expected, q.Code == "Q3", q.Origin))
            .Append(new AiQuestionInput("professional", "Видеонаблюдение", "Как вы обслуживали системы видеонаблюдения?", "standard", null, true, "hr")).ToList();
        await Assert.ThrowsAsync<FieldValidationException>(() => questions.SaveVersionAsync(hr, vacancyId,
            new SaveQuestionsInput([.. edited, new AiQuestionInput("professional", null, "Как вы обслуживали системы видеонаблюдения", null, null, false, "hr")], null, v1.Id), default));
        view = await questions.SaveVersionAsync(hr, vacancyId, new SaveQuestionsInput(edited, "Добавил видеонаблюдение", v1.Id), default);
        Assert.Equal((2, "ai+hr", 8), (view.Active!.Version, view.Active.Origin, view.Active.Questions.Count));
        Assert.False(view.Outdated); // сохранено по текущему описанию
        Assert.Equal(["Active", "Archived"], view.Versions.Select(r => r.Status));
        Assert.NotNull(view.Active.Profile); // профиль перенесён с версии 1

        // Новая генерация по команде HR: утверждённые вопросы — первыми и без изменений; прежние вопросы просим не повторять.
        fixture.Gateway.Script.Enqueue(m =>
        {
            Assert.Contains("<keep>", m[1].Content);
            Assert.Contains("Как вы обслуживали системы видеонаблюдения?", m[1].Content);
            Assert.Contains("<avoid>", m[1].Content);
            return """
                {"profile":{"level":"middle"},"questions":[{"category":"professional","competency":"Mikrotik","text":"Как вы настраивали VPN на Mikrotik?","difficulty":"standard"},
                {"category":"professional","competency":"Видеонаблюдение","text":"Как вы обслуживали системы видеонаблюдения?","difficulty":"standard"}]}
                """;
        });
        view = await questions.GenerateAsync(hr, vacancyId, default);
        Assert.True(view.Generating);
        await DrainAsync();
        view = await questions.ViewAsync(hr, vacancyId, default);
        var v3 = view.Active!;
        Assert.Equal((3, "ai+hr"), (v3.Version, v3.Origin));
        Assert.Equal(["Как вы диагностируете проблему, если пользователь не может войти в домен?", "Как вы обслуживали системы видеонаблюдения?", "Как вы настраивали VPN на Mikrotik?"],
            v3.Questions.Select(q => q.Text));
        Assert.True(v3.Questions[0].Approved && v3.Questions[1].Approved && !v3.Questions[2].Approved);

        // Возврат к версии 2; модель недоступна при новой генерации — версия «ошибка», действующий набор не тронут.
        view = await questions.ActivateAsync(hr, vacancyId, view.Versions.Single(r => r.Version == 2).Id, default);
        Assert.Equal(2, view.Active!.Version);
        await questions.GenerateAsync(hr, vacancyId, default);
        await DrainAsync(); // в Script пусто — «AI не настроен»
        view = await questions.ViewAsync(hr, vacancyId, default);
        Assert.Equal(2, view.Active!.Version);
        Assert.Contains("AI не настроен", view.LastError);
        Assert.Contains(view.Versions, r => r.Status == "Failed");
    }

    private async Task<Guid> HrAccountAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<OneBaseDbContext>();
        if (await db.TelegramAccountDepartments.AsNoTracking().Where(d => d.Department == "hr").Select(d => (Guid?)d.AccountId).FirstOrDefaultAsync() is { } existing)
        {
            return existing;
        }

        fixture.Telegram.Me = new TelegramMe(777_000_555, "onebase_hr_ai", "HR");
        var accounts = sp.GetRequiredService<TelegramAccountService>();
        await accounts.SaveCredentialsAsync(123456, "0123456789abcdef0123456789abcdef", fixture.AdminId);
        var account = await accounts.CreateAccountAsync("HR AI", fixture.AdminId);
        await accounts.StartLoginAsync(account.Id, "+998 90 000 00 55", fixture.AdminId);
        await accounts.SubmitCodeAsync(account.Id, fixture.Telegram.Code, fixture.AdminId);
        await sp.GetRequiredService<TelegramDepartmentService>().SaveAsync(account.Id, new TelegramDepartmentsInput(["hr"], "hr"), fixture.AdminId);
        return account.Id;
    }

    private async Task DeliverAsync(Guid account, long peer, int id, string text)
    {
        var p = new TelegramPeerRef(peer, TelegramChatType.Private, false, peer + 1);
        var m = new TelegramIncoming(account, p, "Кандидат", id, peer, $"user_{peer}", $"Кандидат {peer}", text, fixture.Clock.GetUtcNow(), false, false);
        using var scope = fixture.Services.CreateScope();
        var route = await scope.ServiceProvider.GetRequiredService<TelegramMessageRouter>().RouteAsync(m, default);
        await scope.ServiceProvider.GetServices<ITelegramDepartmentHandler>().Single(h => h.Department == "hr").HandleAsync(m, route, default);
    }

    private static string Reply(string message, string? ask = null, string? followUp = null, string evaluations = "[]", string action = "reply") =>
        $"{{\"action\":\"{action}\",\"message\":{JsonSerializer.Serialize(message)},\"ask\":{{\"question\":\"{ask}\",\"follow_up\":\"{followUp}\"}}," +
        $"\"intent\":{{\"code\":\"NONE\",\"confidence\":0}},\"evaluations\":{evaluations}}}";

    [PostgresFact]
    public async Task Recruiter_asks_from_its_own_vacancy_set_evaluates_answers_follows_up_keeps_the_pinned_version_and_writes_the_report()
    {
        var (scope, db, hr, department) = await StartAsync();
        using var _ = scope;
        var sp = scope.ServiceProvider;
        var account = await HrAccountAsync(sp);
        await RecruitmentFlowTests.EnableRecruiterAsync(sp);
        var service = sp.GetRequiredService<RecruitmentService>();
        var questions = sp.GetRequiredService<AiQuestionsService>();
        var settings = new AiQuestionSettingsInput(null, null, null, null, 6, false);

        // Две вакансии со своими наборами (HR составил сам, без генерации).
        var admin = await VacancyAsync(sp, hr, department, "Системный администратор", "Серверы, 1С, Kerio", "Active Directory");
        var accountant = await VacancyAsync(sp, hr, department, "Бухгалтер", "Первичные документы, зарплата, налоговая отчётность", "1С:Бухгалтерия");
        foreach (var id in new[] { admin, accountant })
        {
            await questions.SaveSettingsAsync(hr, id, settings, default);
            await service.SetVacancyStatusAsync(hr, id, VacancyStatus.Open, default);
        }

        await questions.SaveVersionAsync(hr, admin, new SaveQuestionsInput(
        [
            new("general", "Опыт", "С каким количеством пользователей вы работали?", "basic", null, true, "hr"),
            new("professional", "Active Directory", "Как вы диагностируете проблему, если пользователь не может войти в домен?", "standard", "DNS, время, учётка", true, "hr"),
            new("situational", "1С", "Сервер 1С перестал отвечать. Какие ваши первые действия?", "advanced", null, true, "hr"),
        ], null, null), default);
        await questions.SaveVersionAsync(hr, accountant, new SaveQuestionsInput(
        [
            new("professional", "Налоги", "Какие налоговые отчёты вы сдавали ежемесячно?", "standard", null, true, "hr"),
            new("situational", "Зарплата", "Сотрудник оспаривает расчёт отпускных. Ваши действия?", "standard", null, true, "hr"),
        ], null, null), default);
        var adminNumber = (await db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == admin)).Number;
        var accountantNumber = (await db.Vacancies.AsNoTracking().SingleAsync(v => v.Id == accountant)).Number;

        // Кандидат A — сисадмин: в промпте его набор (а не бухгалтерский); AI задаёт вопрос из набора.
        fixture.Gateway.Script.Enqueue(m =>
        {
            var prompt = string.Join("\n", m.Select(x => x.Content));
            Assert.Contains("AI-интервью по вакансии", prompt);
            Assert.Contains("- Q2 [Профессиональные · Active Directory · standard] Как вы диагностируете проблему", prompt);
            Assert.DoesNotContain("налоговые отчёты", prompt);
            Assert.Contains("Оценивай только содержание ответа", prompt);
            return Reply("Здравствуйте! Как Вы диагностируете проблему, если пользователь не может войти в домен?", ask: "Q2");
        });
        await DeliverAsync(account, 9101, 1, $"Здравствуйте, я по вакансии #V{adminNumber}, работаю сисадмином 4 года на 80 пользователей");
        var appA = (await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.VacancyId == admin)).Id;
        var first = await db.AiInterviewItems.AsNoTracking().SingleAsync(i => i.ApplicationId == appA);
        Assert.Equal(("Q2", "asked"), (first.QuestionCode, first.Status));

        // Кандидат B — бухгалтер, пишет по-узбекски: его набор, его отклик.
        fixture.Gateway.Script.Enqueue(m =>
        {
            var prompt = string.Join("\n", m.Select(x => x.Content));
            Assert.Contains("налоговые отчёты", prompt);
            Assert.DoesNotContain("войти в домен", prompt);
            return Reply("Assalomu alaykum! Har oy qaysi soliq hisobotlarini topshirgansiz?", ask: "Q1");
        });
        await DeliverAsync(account, 9102, 1, $"Assalomu alaykum, #V{accountantNumber} vakansiyasi bo'yicha yozyapman, buxgalter bo'lib 3 yil ishlaganman");
        var appB = (await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.VacancyId == accountant)).Id;

        // HR меняет набор сисадмина — интервью кандидата A идёт по своей (первой) версии.
        await questions.SaveVersionAsync(hr, admin, new SaveQuestionsInput([new("professional", "Сети", "Как вы найдёте причину пропажи интернета у всех сотрудников?", "standard", null, true, "hr")],
            null, null), default);

        // Ответ A: оценка (выше 10 — 10), подтверждено и пробелы; следующий вопрос. Набор в промпте — версия 1, вопрос отмечен «?».
        fixture.Gateway.Script.Enqueue(m =>
        {
            var prompt = string.Join("\n", m.Select(x => x.Content));
            Assert.Contains("набор вопросов (версия 1)", prompt);
            Assert.Contains("? Q2 ", prompt);
            Assert.DoesNotContain("пропажи интернета", prompt);
            return Reply("Спасибо! Сервер 1С перестал отвечать — какие Ваши первые действия?", ask: "Q3",
                evaluations: """[{"question":"Q2","answer":"Проверю DNS, время на ПК и учётку в AD","score":12,"competency":"Active Directory","rationale":"Назвал основные причины","confirmed":["DNS","синхронизация времени"],"gaps":[],"follow_up":false}]""");
        });
        await DeliverAsync(account, 9101, 2, "Сначала проверю DNS, время на компьютере и учётную запись в AD");
        var q2 = await db.AiInterviewItems.AsNoTracking().SingleAsync(i => i.ApplicationId == appA && i.QuestionCode == "Q2" && i.Category != "clarifying");
        Assert.Equal(("answered", 10, "Active Directory"), (q2.Status, q2.Score!.Value, q2.Competency!));
        Assert.Contains("DNS", q2.ConfirmedJson);

        // Неполный ответ — уточнение (follow_up), затем ответ на уточнение и приглашение: итоговый отчёт в очереди.
        fixture.Gateway.Script.Enqueue(_ => Reply("А как Вы проверите, что сервер 1С вообще запущен?", followUp: "Q3",
            evaluations: """[{"question":"Q3","answer":"Перезагружу сервер","score":4,"competency":"1С","rationale":"Без диагностики","confirmed":[],"gaps":["диагностика службы 1С"],"follow_up":true}]"""));
        await DeliverAsync(account, 9101, 3, "Перезагружу сервер");
        Assert.Contains(await db.AiInterviewItems.AsNoTracking().Where(i => i.ApplicationId == appA).ToListAsync(), i => i.Category == "clarifying" && i.QuestionCode == "Q3" && i.Status == "asked");
        fixture.Gateway.Script.Enqueue(_ => Reply("Спасибо! Приглашаем на собеседование.", action: "propose_interview",
            evaluations: """[{"question":"Q3","answer":"Посмотрю службу агента сервера 1С и консоль кластера","score":7,"competency":"1С","rationale":"Знает консоль кластера","confirmed":["консоль кластера"],"gaps":[],"follow_up":false}]"""));
        await DeliverAsync(account, 9101, 4, "Посмотрю службу агента сервера 1С и консоль кластера");
        Assert.True(await db.RecruitmentJobs.AnyAsync(j => j.Queue == RecruitmentQueues.InterviewReport && j.RelatedId == appA));

        // Отчёт: краткое резюме — от AI (назначение hr.interview.report), метрики и рекомендация — по правилам.
        fixture.Gateway.Script.Enqueue(_ => """{"experience":"4 года сисадмином, 80 пользователей","skills":["AD","1С"],"strengths":["диагностика AD"],"weaknesses":["1С"],"salary":"не названы","fit":"Подходит, проверить 1С"}""");
        await DrainAsync();
        var view = await sp.GetRequiredService<AiInterviewService>().ViewAsync(hr, (await db.CandidateApplications.AsNoTracking().SingleAsync(a => a.Id == appA)).CandidateId, default);
        var interview = Assert.Single(view.Applications);
        Assert.Equal((1, 6), (interview.SetVersion, interview.Budget));
        Assert.Equal(3, interview.Items.Count); // Q2, Q3, уточнение к Q3 — и только сисадмин
        var report = interview.Report!;
        Assert.Equal((3, 7m), (report.Answered, report.Average!.Value)); // (10 + 4 + 7) / 3
        Assert.Equal(AiQuestionRules.PassToHr, report.Recommendation); // средняя 7, провала (≤ 3) в ключевых нет — совет передать HR
        Assert.Contains("диагностика службы 1С", report.Gaps);
        Assert.Contains(report.ToVerify, t => t.StartsWith("Уточнить:", StringComparison.Ordinal));
        Assert.Equal("4 года сисадмином, 80 пользователей", report.Summary!.Experience);

        // Отклик B не смешан: один заданный вопрос своего набора.
        var bItems = await db.AiInterviewItems.AsNoTracking().Where(i => i.ApplicationId == appB).ToListAsync();
        Assert.Equal("Какие налоговые отчёты вы сдавали ежемесячно?", Assert.Single(bItems).QuestionText);
        Assert.Equal("uz-Latn", bItems[0].Language);
    }
}
