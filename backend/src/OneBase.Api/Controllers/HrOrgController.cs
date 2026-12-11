using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Field;
using OneBase.Application.Hr;

namespace OneBase.Api.Controllers;

/// <summary>
/// HR → «Оргструктура»: штатное расписание OneBase — дерево подчинения со ставками, занятыми и открытыми вакансиями. Видят HR и руководители
/// отделов, правит HR; проверяет HrOrgService, а не интерфейс.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/hr/org")]
public sealed class HrOrgController(HrOrgService org, HrReplacementService replacements) : ControllerBase
{
    private Task<HrOrgAccess> AccessAsync(CancellationToken ct) =>
        org.ContextAsync(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet(), ct);

    [HttpGet]
    public async Task<HrOrgTree> Tree(CancellationToken ct) => await org.TreeAsync(await AccessAsync(ct), ct);

    private IReadOnlySet<string> Perms => User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet();

    /// <summary>Агенты на замену: ТП, три закрытых месяца подряд выполнившие план меньше чем на 30% (видят HR и пользователи «Продаж» в своём охвате).</summary>
    [HttpGet("replacements")]
    public async Task<HrReplacements> Replacements(CancellationToken ct)
    {
        await AccessAsync(ct);
        return await replacements.ListAsync(await replacements.ContextAsync(User.GetUserId(), Perms, ct), ct);
    }

    [HttpPost("replacements/{agentId:long}/keep")]
    public async Task<HrReplacementCandidate> Keep(long agentId, HrReplacementKeepInput input, CancellationToken ct)
    {
        await AccessAsync(ct);
        return await replacements.KeepAsync(await replacements.ContextAsync(User.GetUserId(), Perms, ct), agentId, input, ct);
    }

    /// <summary>Заявка на замену ТП: HR подтверждает предложение OneBase (system) или руководитель выдвигает своего ТП (причина обязательна).</summary>
    [HttpPost("replacements/{agentId:long}/request")]
    public async Task<HrReplacementRequestRef> RequestAgent(long agentId, HrReplacementRequestInput input, CancellationToken ct)
    {
        await AccessAsync(ct);
        return await replacements.RequestAgentAsync(await replacements.ContextAsync(User.GetUserId(), Perms, ct), agentId, input, ct);
    }

    /// <summary>ТП региона оргструктуры: филиалы Linko региона, выполнение плана по месяцам, на замене ли и заявка.</summary>
    [HttpGet("nodes/{id:guid}/people")]
    public async Task<HrRegionPeople> People(Guid id, CancellationToken ct)
    {
        await AccessAsync(ct);
        return await replacements.PeopleAsync(await replacements.ContextAsync(User.GetUserId(), Perms, ct), id, ct);
    }

    /// <summary>Заявка на замену человека из оргструктуры (PM, РОП, роль, СВР региона): руководитель — своего, HR — любого.</summary>
    [HttpPost("nodes/{id:guid}/replace")]
    public async Task<HrReplacementRequestRef> ReplaceNode(Guid id, HrReplacementRequestInput input, CancellationToken ct)
    {
        await AccessAsync(ct);
        return await replacements.RequestNodeAsync(User.GetUserId(), Perms, id, input, ct);
    }

    [HttpPost("replacements/{agentId:long}/task")]
    public async Task<HrReplacementCandidate> CreateTask(long agentId, HrReplacementTaskInput input, CancellationToken ct)
    {
        await AccessAsync(ct);
        return await replacements.TaskAsync(await replacements.ContextAsync(User.GetUserId(), Perms, ct), agentId, input, ct);
    }

    /// <summary>«Экспорт → Excel»: дерево с отступами и итогами уровней. Имя файла — в пути (iOS и браузеры берут его оттуда).</summary>
    [HttpGet("xlsx/{fileName}")]
    public async Task<IActionResult> Workbook([FromServices] OneBase.Application.Reports.IReportWorkbookWriter writer, string fileName, CancellationToken ct)
    {
        var tree = await org.TreeAsync(await AccessAsync(ct), ct);
        var now = DateTimeOffset.UtcNow;
        var name = OneBase.AI.Reports.ReportService.FileName(Path.GetFileNameWithoutExtension(fileName));
        return File(writer.Write(HrOrgExport.Build(tree, now), now), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    [HttpGet("nodes/{id:guid}/history")]
    public async Task<IReadOnlyList<HrOrgHistoryEntry>> History(Guid id, CancellationToken ct) => await org.HistoryAsync(await AccessAsync(ct), id, ct);

    [HttpPost("nodes")]
    public async Task<HrOrgNodeView> Create(HrOrgNodeInput input, CancellationToken ct) => await org.CreateAsync(await AccessAsync(ct), input, ct);

    [HttpPut("nodes/{id:guid}")]
    public async Task<HrOrgNodeView> Update(Guid id, HrOrgNodeInput input, CancellationToken ct) => await org.UpdateAsync(await AccessAsync(ct), id, input, ct);

    [HttpDelete("nodes/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await org.DeleteAsync(await AccessAsync(ct), id, ct);
        return NoContent();
    }
}
