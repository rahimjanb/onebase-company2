using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Hh;
using OneBase.Infrastructure.Recruitment;

namespace OneBase.Api.Controllers;

/// <summary>
/// HR → «Подбор» → «HeadHunter AI Search»: настройки поиска по базе резюме HH, поиск по вакансиям (участие, приоритет, веса, порог, запрос),
/// «Запустить поиск сейчас» (по всем открытым вакансиям или по одной), «Остановить», история запусков. Смотреть — «Подбор: просмотр»,
/// менять и запускать — «Подбор: управление».
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/hr/recruitment/hh-search")]
public sealed class RecruitmentHhSearchController(RecruitmentService recruitment, HhSearchStore store, HhSearchRunner runner, HhMatchAnalysis analysis,
    HhProspects prospects, HhContacts contacts, HhMatchEvaluator evaluator, IEnumerable<IHhQueryWriter> writers) : ControllerBase
{
    private Task<RecruitmentContext> ContextAsync(CancellationToken ct) =>
        recruitment.ContextAsync(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet(), ct);

    public sealed record RunInput(Guid? VacancyId);
    public sealed record VacancyInput(Guid VacancyId);
    public sealed record ResumeInput(Guid ResumeRowId);
    public sealed record DismissInput(bool Dismiss);

    private static void Manage(RecruitmentContext ctx)
    {
        if (!ctx.CanManage)
        {
            throw new FieldForbiddenException("Поиск HH запускает и настраивает HR (право «Подбор персонала: управление»).");
        }
    }

    private static void See(RecruitmentContext ctx)
    {
        if (!ctx.SeesCandidates)
        {
            throw new FieldForbiddenException("Нет доступа к подбору.");
        }
    }

    [HttpGet("settings")]
    public async Task<HhSearchSettingsView> Settings(CancellationToken ct) => await store.SettingsViewAsync(await ContextAsync(ct), ct);

    [HttpPut("settings")]
    public async Task<HhSearchSettingsView> SaveSettings(HhSearchSettingsInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        await store.SaveSettingsAsync(ctx, input, ct);
        if (input.CompanyProducts is not null || input.CompanyChannels is not null || input.CompanyModel is not null)
        {
            await evaluator.EvaluateOpenVacanciesAsync(ct); // профиль компании входит в профили вакансий — оценки пересчитываются (без AI)
        }

        return await store.SettingsViewAsync(ctx, ct);
    }

    [HttpGet("vacancies")]
    public async Task<IReadOnlyList<HhVacancySearchView>> Vacancies(CancellationToken ct) => await store.VacanciesAsync(await ContextAsync(ct), ct);

    [HttpPut("vacancies/{vacancyId:guid}")]
    public async Task<IReadOnlyList<HhVacancySearchView>> SaveVacancy(Guid vacancyId, HhVacancySearchInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        await store.SaveVacancySearchAsync(ctx, vacancyId, input, ct);
        if (input.Thresholds is not null || input.ResetThresholds || input.Profile is not null || input.ResetProfile || input.Weights is not null)
        {
            await evaluator.EvaluateVacancyAsync(vacancyId, ct); // профиль, пороги или веса изменились — пересчёт по правилам, без AI
        }

        return await store.VacanciesAsync(ctx, ct);
    }

    /// <summary>
    /// «Составить профиль AI»: профиль компетенций вакансии по её описанию (данные вакансии OneBase, данные HH в модель не уходят; один платный
    /// вызов). Правленый HR профиль не заменяется — сначала «Вернуть автоматический».
    /// </summary>
    [HttpPost("vacancies/{vacancyId:guid}/profile")]
    public async Task<IReadOnlyList<HhVacancySearchView>> BuildProfile(Guid vacancyId, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        Manage(ctx);
        await evaluator.BuildAiProfileAsync(ctx, vacancyId, writers.FirstOrDefault(), ct);
        return await store.VacanciesAsync(ctx, ct);
    }

    /// <summary>Справочники отраслевого анализа: роли, товары, каналы, модели продаж, обязанности, навыки.</summary>
    [HttpGet("taxonomy")]
    public async Task<HhTaxonomyView> Taxonomy(CancellationToken ct)
    {
        See(await ContextAsync(ct));
        return HhTaxonomyView.Instance;
    }

    /// <summary>Обратная связь HR по оценкам (по вакансии или по всем): решения по группам, причины отказов, исходы подбора, подсказки.</summary>
    [HttpGet("feedback")]
    public async Task<HhFeedbackView> Feedback([FromQuery] Guid? vacancyId, CancellationToken ct) =>
        await evaluator.FeedbackAsync(await ContextAsync(ct), vacancyId, ct);

    /// <summary>Ручная проверка HR кандидата из «нужна проверка»: допустить к платному открытию контакта или «не подходит».</summary>
    [HttpPost("matches/{matchId:guid}/eligibility")]
    public async Task<IActionResult> Eligibility(Guid matchId, HhEligibilityInput input, CancellationToken ct)
    {
        var match = await evaluator.DecideAsync(await ContextAsync(ct), matchId, input, ct);
        return Ok(new { match.Id, match.Eligibility, match.EligibilityReason, match.Score, match.MatchGroup });
    }

    /// <summary>«Запустить поиск сейчас»: запуск выполняется в фоне; уже идёт другой — 409.</summary>
    [HttpPost("runs")]
    public async Task<HhSearchRunView> Run(RunInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        Manage(ctx);
        return await runner.StartAsync(ctx.UserId, input.VacancyId, ct);
    }

    [HttpGet("runs")]
    public async Task<IReadOnlyList<HhSearchRunView>> Runs([FromQuery] int take = 30, CancellationToken ct = default)
    {
        See(await ContextAsync(ct));
        return await runner.RunsAsync(take, ct);
    }

    [HttpGet("runs/{runId:guid}")]
    public async Task<HhSearchRunView> RunView(Guid runId, CancellationToken ct)
    {
        See(await ContextAsync(ct));
        return await runner.RunAsync(runId, ct);
    }

    /// <summary>Найденные: панель, фильтры (вакансия, процент, стаж, город, зарплата, дата, статус), сортировка, страница по 30.</summary>
    [HttpGet("prospects")]
    public async Task<HhSearchPage> Prospects([FromQuery] Guid? vacancyId, [FromQuery] int? minScore, [FromQuery] int? minExperience, [FromQuery] string? city,
        [FromQuery] int? salaryFrom, [FromQuery] int? salaryTo, [FromQuery] DateTimeOffset? foundFrom, [FromQuery] string? status, [FromQuery] string? sort,
        [FromQuery] int page = 1, [FromQuery] string? group = null, [FromQuery] string? eligibility = null, CancellationToken ct = default) =>
        await prospects.ListAsync(await ContextAsync(ct), new HhProspectQuery(vacancyId, minScore, minExperience, city, salaryFrom, salaryTo, foundFrom, status,
            sort ?? "score", page, group, eligibility), ct);

    /// <summary>Карточка найденного: резюме, соответствия вакансиям с разбором оценки и историей, история действий (открытие — в историю).</summary>
    [HttpGet("prospects/{prospectId:guid}")]
    public async Task<HhProspectView> Prospect(Guid prospectId, CancellationToken ct) => await prospects.ViewAsync(await ContextAsync(ct), prospectId, ct);

    [HttpPost("prospects/{prospectId:guid}/review")]
    public async Task<HhProspectView> Review(Guid prospectId, HhReviewInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        await prospects.ReviewAsync(ctx, prospectId, input, ct);
        return await prospects.ViewAsync(ctx, prospectId, ct);
    }

    [HttpPost("prospects/{prospectId:guid}/comment")]
    public async Task<HhProspectView> Comment(Guid prospectId, HhCommentInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        await prospects.CommentAsync(ctx, prospectId, input, ct);
        return await prospects.ViewAsync(ctx, prospectId, ct);
    }

    [HttpPost("prospects/{prospectId:guid}/dismiss")]
    public async Task<HhProspectView> Dismiss(Guid prospectId, DismissInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        await prospects.DismissAsync(ctx, prospectId, input.Dismiss, ct);
        return await prospects.ViewAsync(ctx, prospectId, ct);
    }

    /// <summary>«Загрузить полное резюме» — расходует 1 запрос пакета API HH (подтверждение — в окне на экране), без контактов.</summary>
    [HttpPost("prospects/{prospectId:guid}/full")]
    public async Task<HhProspectView> Full(Guid prospectId, ResumeInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        await prospects.LoadFullAsync(ctx, prospectId, input.ResumeRowId, ct);
        return await prospects.ViewAsync(ctx, prospectId, ct);
    }

    /// <summary>«Добавить в базу OneBase» (и к вакансии): обычный приём кандидата, кандидату ничего не отправляется.</summary>
    [HttpPost("prospects/{prospectId:guid}/add-to-base")]
    public async Task<IActionResult> AddToBase(Guid prospectId, HhAddToBaseInput input, CancellationToken ct) =>
        Ok(new { candidateId = await prospects.AddToBaseAsync(await ContextAsync(ct), prospectId, input, ct) });

    /// <summary>Окно подтверждения перед платным открытием контактов: кандидат, вакансия, причина, что будет списано, можно ли открыть.</summary>
    [HttpGet("prospects/{prospectId:guid}/contacts/quote")]
    public async Task<HhContactQuote> ContactsQuote(Guid prospectId, [FromQuery] Guid? vacancyId, CancellationToken ct) =>
        await contacts.QuoteAsync(await ContextAsync(ct), prospectId, vacancyId, ct);

    /// <summary>«Открыть контакты HeadHunter» — после подтверждения: платный запрос (право «открытие платных контактов HH»).</summary>
    [HttpPost("prospects/{prospectId:guid}/contacts/open")]
    public async Task<HhContactResult> OpenContacts(Guid prospectId, RunInput input, CancellationToken ct) =>
        await contacts.OpenAsync(await ContextAsync(ct), prospectId, input.VacancyId, ct);

    /// <summary>«Проверить, открылись ли контакты» — после «без ответа HH»: обычный просмотр резюме, без нового списания контакта.</summary>
    [HttpPost("prospects/{prospectId:guid}/contacts/check")]
    public async Task<HhContactResult> CheckContacts(Guid prospectId, CancellationToken ct) => await contacts.CheckAsync(await ContextAsync(ct), prospectId, ct);

    /// <summary>Журнал платных открытий контактов.</summary>
    [HttpGet("contact-openings")]
    public async Task<IReadOnlyList<HhOpeningView>> ContactOpenings([FromQuery] int take = 50, CancellationToken ct = default) =>
        await contacts.JournalAsync(await ContextAsync(ct), take, ct);

    /// <summary>«Проанализировать» / «Пересчитать»: AI-оценка соответствия в очередь (с разрешением на данные HH, в пределах суточного числа).</summary>
    [HttpPost("matches/{matchId:guid}/analyze")]
    public async Task<IActionResult> Analyze(Guid matchId, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        Manage(ctx);
        await analysis.QueueMatchAsync(matchId, ctx.UserId, ct);
        return Accepted();
    }

    /// <summary>«Оценить для другой вакансии»: соответствие человека выбранной открытой вакансии и AI-оценка.</summary>
    [HttpPost("prospects/{prospectId:guid}/matches")]
    public async Task<IActionResult> AddVacancy(Guid prospectId, VacancyInput input, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        Manage(ctx);
        return Ok(new { matchId = await analysis.AddVacancyAsync(prospectId, input.VacancyId, ctx.UserId, ct) });
    }

    [HttpPost("runs/{runId:guid}/stop")]
    public async Task<HhSearchRunView> Stop(Guid runId, CancellationToken ct)
    {
        var ctx = await ContextAsync(ct);
        Manage(ctx);
        return await runner.StopAsync(runId, ctx.UserId, ct);
    }
}
