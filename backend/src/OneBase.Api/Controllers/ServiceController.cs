using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Сервис»: заявки клиентов по оборудованию, выезды инженеров и запчасти, плановое ТО по интервалам, загрузка инженеров. Смотреть и создавать
/// заявки — service.use; вести заявку — её инженер (service.engineer), автор или руководитель сервиса (service.manage).
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.ServiceUse)]
[FieldErrors]
[Route("api/service")]
public sealed class ServiceController(CrmService crm) : ControllerBase
{
    private ServiceContext Ctx => CrmService.ServiceContextOf(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    [HttpGet("tickets")]
    public Task<ServicePage> List(
        [FromQuery] string? q,
        [FromQuery] string? status,
        [FromQuery] string? kind,
        [FromQuery] string? priority,
        [FromQuery] string? engineer,
        [FromQuery] Guid? client,
        [FromQuery] Guid? equipment,
        [FromQuery] bool overdue = false,
        [FromQuery] string? sort = null,
        [FromQuery] bool desc = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        crm.SearchTicketsAsync(Ctx, new ServiceSearch(q, status, kind, priority, engineer, client, equipment, overdue, sort, desc, page, pageSize), ct);

    [HttpGet("options")]
    public Task<ServiceOptions> Options(CancellationToken ct) => crm.ServiceOptionsAsync(Ctx, ct);

    [HttpGet("clients")]
    public Task<List<CrmRef>> Clients([FromQuery] string? q, [FromQuery] int take = 20, CancellationToken ct = default) => crm.ServiceClientsAsync(q, take, ct);

    [HttpGet("clients/{id:guid}/equipment")]
    public Task<List<ServiceEquipmentRef>> ClientEquipment(Guid id, CancellationToken ct) => crm.ServiceClientEquipmentAsync(id, ct);

    /// <summary>Позиции 1С для запчастей: поиск по названию, коду, артикулу.</summary>
    [HttpGet("items")]
    public Task<List<GoodsItemOption>> Items([FromQuery] string? q, [FromQuery] int take = 20, CancellationToken ct = default) => crm.GoodsItemOptionsAsync(q, take, ct);

    [HttpGet("tickets/{id:guid}")]
    public Task<ServiceCard> Ticket(Guid id, CancellationToken ct) => crm.GetTicketAsync(Ctx, id, ct);

    [HttpPost("tickets")]
    public async Task<IActionResult> Create(ServiceTicketInput input, CancellationToken ct) =>
        Ok(new { id = await crm.CreateTicketAsync(Ctx, input, ct) });

    [HttpPut("tickets/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, ServiceTicketInput input, CancellationToken ct)
    {
        await crm.UpdateTicketAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("tickets/{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, ServiceStatusInput input, CancellationToken ct)
    {
        await crm.SetTicketStatusAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("tickets/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await crm.DeleteTicketAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("tickets/{id:guid}/visits")]
    public async Task<IActionResult> AddVisit(Guid id, ServiceVisitInput input, CancellationToken ct) =>
        Ok(new { id = await crm.AddVisitAsync(Ctx, id, input, ct) });

    [HttpPut("visits/{id:guid}")]
    public async Task<IActionResult> UpdateVisit(Guid id, ServiceVisitInput input, CancellationToken ct)
    {
        await crm.UpdateVisitAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("visits/{id:guid}")]
    public async Task<IActionResult> DeleteVisit(Guid id, CancellationToken ct)
    {
        await crm.DeleteVisitAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("tickets/{id:guid}/parts")]
    public async Task<IActionResult> AddPart(Guid id, ServicePartInput input, CancellationToken ct) =>
        Ok(new { id = await crm.AddPartAsync(Ctx, id, input, ct) });

    [HttpPut("parts/{id:guid}")]
    public async Task<IActionResult> UpdatePart(Guid id, ServicePartInput input, CancellationToken ct)
    {
        await crm.UpdatePartAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("parts/{id:guid}")]
    public async Task<IActionResult> DeletePart(Guid id, CancellationToken ct)
    {
        await crm.DeletePartAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Плановое ТО ----------

    [HttpGet("plan")]
    public Task<ServicePlan> Plan([FromQuery] string? q, [FromQuery] string? state, [FromQuery] Guid? manufacturer, CancellationToken ct) =>
        crm.ServicePlanAsync(new ServicePlanSearch(q, state, manufacturer), ct);

    [HttpPut("plan/{equipmentId:guid}/interval")]
    public async Task<IActionResult> Interval(Guid equipmentId, ServiceIntervalInput input, CancellationToken ct)
    {
        await crm.SetServiceIntervalAsync(Ctx, equipmentId, input, ct);
        return NoContent();
    }

    [HttpPost("plan/{equipmentId:guid}/ticket")]
    public async Task<IActionResult> PlanTicket(Guid equipmentId, ServicePlanTicketInput input, CancellationToken ct) =>
        Ok(new { id = await crm.CreatePlanTicketAsync(Ctx, equipmentId, input, ct) });

    // ---------- Загрузка инженеров ----------

    [HttpGet("report")]
    public Task<ServiceReport> Report([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) => crm.ServiceReportAsync(from, to, ct);
}
