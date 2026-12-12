using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Управление»: вопросы руководства (срочность, область, ответственный, срок, решение, ход работы) и утренняя сводка по разделам — на
/// странице и в Telegram. Право issues.use; любые вопросы ведёт issues.manage, свой — автор и ответственный.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.IssuesUse)]
[FieldErrors]
[Route("api/manage")]
public sealed class ManageController(CrmService crm) : ControllerBase
{
    private IReadOnlySet<string> Granted => User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet();

    private IssueContext Ctx => CrmService.IssueContextOf(User.GetUserId(), Granted);

    // ---------- Вопросы ----------

    [HttpGet("issues")]
    public Task<IssuePage> Issues(
        [FromQuery] string? q,
        [FromQuery] string? status,
        [FromQuery] string? urgency,
        [FromQuery] string? area,
        [FromQuery] Guid? owner,
        [FromQuery] bool mine = false,
        [FromQuery] bool overdue = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        CancellationToken ct = default) =>
        crm.SearchIssuesAsync(Ctx, new IssueSearch(q, status, urgency, area, owner, mine, overdue, page, pageSize), ct);

    [HttpGet("issues/options")]
    public Task<IssueOptions> IssueOptions(CancellationToken ct) => crm.IssueOptionsAsync(Ctx, ct);

    [HttpGet("issues/{id:guid}")]
    public Task<IssueCard> Issue(Guid id, CancellationToken ct) => crm.GetIssueAsync(Ctx, id, ct);

    [HttpPost("issues")]
    public async Task<IActionResult> CreateIssue(IssueInput input, CancellationToken ct) => Ok(new { id = await crm.CreateIssueAsync(Ctx, input, ct) });

    [HttpPut("issues/{id:guid}")]
    public async Task<IActionResult> UpdateIssue(Guid id, IssueInput input, CancellationToken ct)
    {
        await crm.UpdateIssueAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("issues/{id:guid}")]
    public async Task<IActionResult> DeleteIssue(Guid id, CancellationToken ct)
    {
        await crm.DeleteIssueAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("issues/{id:guid}/notes")]
    public async Task<IActionResult> AddNote(Guid id, IssueNoteInput input, CancellationToken ct) => Ok(new { id = await crm.AddIssueNoteAsync(Ctx, id, input, ct) });

    [HttpDelete("issue-notes/{id:guid}")]
    public async Task<IActionResult> DeleteNote(Guid id, CancellationToken ct)
    {
        await crm.DeleteIssueNoteAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Сводка ----------

    [HttpGet("summary")]
    public Task<ManagementSummary> Summary(CancellationToken ct) => crm.ManagementSummaryAsync(User.GetUserId(), Granted, ct);

    [HttpPut("digest")]
    public Task<DigestState> SetDigest(DigestInput input, CancellationToken ct) => crm.SetDigestAsync(User.GetUserId(), input.Enabled, ct);

    [HttpPost("digest/send")]
    public async Task<IActionResult> SendDigest(CancellationToken ct)
    {
        await crm.SendDigestNowAsync(User.GetUserId(), Granted, ct);
        return NoContent();
    }
}
