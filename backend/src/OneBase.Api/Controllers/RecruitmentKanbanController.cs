using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Recruitment;
using OneBase.Application.Recruitment.Kanban;

namespace OneBase.Api.Controllers;

/// <summary>
/// HR → Подбор → Kanban: доска заявок по девяти колонкам, карточка кандидата (информация, действия, комментарии, история), переносы с проверкой
/// правил, офферы, стажировки, «Неразобранные» обращения и показатели. Права — как у подбора (KanbanService): нет права — 403.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/hr/recruitment/kanban")]
public sealed class RecruitmentKanbanController(RecruitmentService recruitment, KanbanService kanban) : ControllerBase
{
    private Task<RecruitmentContext> ContextAsync(CancellationToken ct) =>
        recruitment.ContextAsync(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet(), ct);

    [HttpGet]
    public async Task<KanbanBoardView> Board([FromQuery] KanbanQuery query, CancellationToken ct) => await kanban.BoardAsync(await ContextAsync(ct), query, ct);

    [HttpGet("columns/{key}")]
    public async Task<KanbanColumnView> Column(string key, [FromQuery] KanbanQuery query, [FromQuery] int offset = 0, [FromQuery] int size = KanbanRules.PageSize,
        CancellationToken ct = default) => await kanban.ColumnAsync(await ContextAsync(ct), key, query, offset, size, ct);

    [HttpGet("kpi")]
    public async Task<KanbanKpiView> Kpi([FromQuery] KanbanQuery query, CancellationToken ct) => await kanban.KpiAsync(await ContextAsync(ct), query, ct);

    [HttpPut("settings")]
    public async Task<IActionResult> Settings(KanbanSettingsInput input, CancellationToken ct)
    {
        var (automation, internship) = await kanban.SaveSettingsAsync(await ContextAsync(ct), input, ct);
        return Ok(new { automation, internshipAfterOffer = internship });
    }

    [HttpGet("cards/{id:guid}")]
    public async Task<KanbanCardDetail> Card(Guid id, CancellationToken ct) => await kanban.CardAsync(await ContextAsync(ct), id, ct);

    [HttpPost("cards/{id:guid}/move")]
    public async Task<KanbanCard> Move(Guid id, KanbanMoveInput input, CancellationToken ct) => await kanban.MoveAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("cards/{id:guid}/reopen")]
    public async Task<KanbanCard> Reopen(Guid id, KanbanReopenInput input, CancellationToken ct) => await kanban.ReopenAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("cards/{id:guid}/assign")]
    public async Task<KanbanCard> Assign(Guid id, KanbanAssignInput input, CancellationToken ct) => await kanban.AssignAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("cards/{id:guid}/vacancy")]
    public async Task<KanbanCard> Vacancy(Guid id, KanbanVacancyInput input, CancellationToken ct) => await kanban.ChangeVacancyAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("cards/{id:guid}/automation")]
    public async Task<KanbanCard> Automation(Guid id, KanbanToggleInput input, CancellationToken ct) =>
        await kanban.SetAutomationAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("cards/{id:guid}/ai")]
    public async Task<KanbanCardDetail> Ai(Guid id, KanbanAiInput input, CancellationToken ct) => await kanban.SetAiAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("cards/{id:guid}/reserve")]
    public async Task<KanbanCard> Reserve(Guid id, CancellationToken ct) => await kanban.ReserveAsync(await ContextAsync(ct), id, ct);

    [HttpGet("cards/{id:guid}/comments")]
    public async Task<IReadOnlyList<KanbanCommentView>> Comments(Guid id, CancellationToken ct) => await kanban.CommentsAsync(await ContextAsync(ct), id, ct);

    [HttpPost("cards/{id:guid}/comments")]
    public async Task<IReadOnlyList<KanbanCommentView>> AddComment(Guid id, KanbanCommentInput input, CancellationToken ct) =>
        await kanban.AddCommentAsync(await ContextAsync(ct), id, input, ct);

    [HttpPut("comments/{id:guid}")]
    public async Task<IReadOnlyList<KanbanCommentView>> EditComment(Guid id, KanbanCommentInput input, CancellationToken ct) =>
        await kanban.EditCommentAsync(await ContextAsync(ct), id, input, ct);

    [HttpDelete("comments/{id:guid}")]
    public async Task<IReadOnlyList<KanbanCommentView>> DeleteComment(Guid id, CancellationToken ct) => await kanban.DeleteCommentAsync(await ContextAsync(ct), id, ct);

    [HttpGet("cards/{id:guid}/history")]
    public async Task<IReadOnlyList<KanbanHistoryItem>> History(Guid id, CancellationToken ct) => await kanban.HistoryAsync(await ContextAsync(ct), id, ct);

    [HttpPost("cards/{id:guid}/offer")]
    public async Task<KanbanCardDetail> Offer(Guid id, KanbanOfferInput input, CancellationToken ct) => await kanban.SendOfferAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("offers/{id:guid}/response")]
    public async Task<KanbanCardDetail> OfferResponse(Guid id, KanbanOfferResponseInput input, CancellationToken ct) =>
        await kanban.RespondOfferAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("cards/{id:guid}/internship")]
    public async Task<KanbanCardDetail> Internship(Guid id, KanbanInternshipInput input, CancellationToken ct) =>
        await kanban.StartInternshipAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("internships/{id:guid}/result")]
    public async Task<KanbanCardDetail> InternshipResult(Guid id, KanbanInternshipResultInput input, CancellationToken ct) =>
        await kanban.CompleteInternshipAsync(await ContextAsync(ct), id, input, ct);

    [HttpGet("unsorted")]
    public async Task<IReadOnlyList<KanbanUnsortedItem>> Unsorted(CancellationToken ct) => await kanban.UnsortedAsync(await ContextAsync(ct), ct);

    [HttpPost("unsorted/{id:guid}/vacancy")]
    public async Task<IReadOnlyList<KanbanUnsortedItem>> UnsortedVacancy(Guid id, KanbanUnsortedVacancyInput input, CancellationToken ct) =>
        await kanban.UnsortedVacancyAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("unsorted/{id:guid}/link")]
    public async Task<IReadOnlyList<KanbanUnsortedItem>> UnsortedLink(Guid id, KanbanUnsortedLinkInput input, CancellationToken ct) =>
        await kanban.UnsortedLinkAsync(await ContextAsync(ct), id, input, ct);

    [HttpPost("unsorted/{id:guid}/close")]
    public async Task<IReadOnlyList<KanbanUnsortedItem>> UnsortedClose(Guid id, CancellationToken ct) => await kanban.UnsortedCloseAsync(await ContextAsync(ct), id, ct);
}
