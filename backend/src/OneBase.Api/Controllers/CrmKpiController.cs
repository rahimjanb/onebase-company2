using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>«CRM → KPI»: показатели менеджеров продаж за месяц и план. Смотреть — crm.use (менеджер видит себя), план задаёт crm.manage.</summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.CrmUse)]
[FieldErrors]
[Route("api/crm/kpi")]
public sealed class CrmKpiController(CrmService crm) : ControllerBase
{
    private CrmContext Ctx => CrmService.Context(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    [HttpGet]
    public Task<ManagerKpi> Kpi([FromQuery] DateOnly? month, CancellationToken ct) => crm.ManagerKpiAsync(Ctx, month, ct);

    [HttpPut("targets")]
    public async Task<IActionResult> SetTarget(ManagerTargetInput input, CancellationToken ct)
    {
        await crm.SetManagerTargetAsync(Ctx, input, ct);
        return NoContent();
    }
}
