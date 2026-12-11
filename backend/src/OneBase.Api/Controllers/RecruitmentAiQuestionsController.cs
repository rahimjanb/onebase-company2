using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Recruitment;

namespace OneBase.Api.Controllers;

/// <summary>
/// AI-вопросы вакансии (вкладка «AI-вопросы»): набор, версии, настройки, генерация в очереди, правка HR; AI-интервью кандидата (вкладка
/// «AI-интервью»): вопросы, ответы с оценками, итоговый отчёт. Права — как у подбора: смотреть — «Подбор: просмотр», менять — «Подбор: управление».
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/hr/recruitment")]
public sealed class RecruitmentAiQuestionsController(RecruitmentService recruitment, AiQuestionsService questions, AiInterviewService interview) : ControllerBase
{
    private Task<RecruitmentContext> ContextAsync(CancellationToken ct) =>
        recruitment.ContextAsync(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet(), ct);

    [HttpGet("vacancies/{id:guid}/ai-questions")]
    public async Task<AiQuestionsView> View(Guid id, CancellationToken ct) => await questions.ViewAsync(await ContextAsync(ct), id, ct);

    [HttpGet("vacancies/{id:guid}/ai-questions/versions/{setId:guid}")]
    public async Task<AiQuestionSetView> Version(Guid id, Guid setId, CancellationToken ct) => await questions.VersionAsync(await ContextAsync(ct), id, setId, ct);

    [HttpPut("vacancies/{id:guid}/ai-questions/settings")]
    public async Task<AiQuestionsView> Settings(Guid id, AiQuestionSettingsInput input, CancellationToken ct) =>
        await questions.SaveSettingsAsync(await ContextAsync(ct), id, input, ct);

    /// <summary>Сгенерировать новый набор (в очереди; ответ — сразу, с признаком «идёт генерация»).</summary>
    [HttpPost("vacancies/{id:guid}/ai-questions/generate")]
    public async Task<AiQuestionsView> Generate(Guid id, CancellationToken ct) => await questions.GenerateAsync(await ContextAsync(ct), id, ct);

    /// <summary>Сохранить версию набора (правка HR) — новая действующая версия.</summary>
    [HttpPost("vacancies/{id:guid}/ai-questions")]
    public async Task<AiQuestionsView> Save(Guid id, SaveQuestionsInput input, CancellationToken ct) => await questions.SaveVersionAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("vacancies/{id:guid}/ai-questions/versions/{setId:guid}/activate")]
    public async Task<AiQuestionsView> Activate(Guid id, Guid setId, CancellationToken ct) => await questions.ActivateAsync(await ContextAsync(ct), id, setId, ct);

    [HttpGet("candidates/{id:guid}/ai-interview")]
    public async Task<AiInterviewView> Interview(Guid id, CancellationToken ct) => await interview.ViewAsync(await ContextAsync(ct), id, ct);

    /// <summary>«Сформировать отчёт» по отклику (в очереди).</summary>
    [HttpPost("applications/{id:guid}/ai-interview/report")]
    public async Task<AiInterviewView> Report(Guid id, CancellationToken ct) => await interview.RequestReportAsync(await ContextAsync(ct), id, ct);
}
