using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// ВЭД и партии: поставки по сделкам (даты завода, прибытия, растаможки, доставки; затраты) и партии сырья (фуры, остаток, продажи в журнал
/// продаж). Смотреть — crm.use; менять поставку — менеджер сделки или руководитель продаж, партию — её ответственный или руководитель продаж.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.CrmUse)]
[FieldErrors]
[Route("api/crm")]
public sealed class CrmTradeController(CrmService crm) : ControllerBase
{
    private CrmContext Ctx => CrmService.Context(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    // ---------- Поставки ----------

    [HttpGet("shipments")]
    public Task<ShipmentPage> Shipments(
        [FromQuery] string? q,
        [FromQuery] string? stage,
        [FromQuery] bool late = false,
        [FromQuery] Guid? deal = null,
        [FromQuery] bool mine = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        crm.SearchShipmentsAsync(Ctx, new ShipmentSearch(q, stage, late, deal, mine, page, pageSize), ct);

    [HttpGet("shipments/{id:guid}")]
    public Task<ShipmentCard> Shipment(Guid id, CancellationToken ct) => crm.GetShipmentAsync(Ctx, id, ct);

    [HttpPost("shipments")]
    public async Task<IActionResult> CreateShipment(ShipmentInput input, CancellationToken ct) => Ok(new { id = await crm.CreateShipmentAsync(Ctx, input, ct) });

    [HttpPut("shipments/{id:guid}")]
    public async Task<IActionResult> UpdateShipment(Guid id, ShipmentInput input, CancellationToken ct)
    {
        await crm.UpdateShipmentAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("shipments/{id:guid}")]
    public async Task<IActionResult> DeleteShipment(Guid id, CancellationToken ct)
    {
        await crm.DeleteShipmentAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("shipments/{id:guid}/costs")]
    public async Task<IActionResult> AddCost(Guid id, ShipmentCostInput input, CancellationToken ct) => Ok(new { id = await crm.AddShipmentCostAsync(Ctx, id, input, ct) });

    [HttpPut("shipment-costs/{id:guid}")]
    public async Task<IActionResult> UpdateCost(Guid id, ShipmentCostInput input, CancellationToken ct)
    {
        await crm.UpdateShipmentCostAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("shipment-costs/{id:guid}")]
    public async Task<IActionResult> DeleteCost(Guid id, CancellationToken ct)
    {
        await crm.DeleteShipmentCostAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Партии сырья ----------

    [HttpGet("lots")]
    public Task<LotPage> Lots(
        [FromQuery] string? q,
        [FromQuery] string? status,
        [FromQuery] Guid? direction,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        crm.SearchLotsAsync(Ctx, new LotSearch(q, status, direction, page, pageSize), ct);

    [HttpGet("lots/{id:guid}")]
    public Task<LotCard> Lot(Guid id, CancellationToken ct) => crm.GetLotAsync(Ctx, id, ct);

    [HttpPost("lots")]
    public async Task<IActionResult> CreateLot(LotInput input, CancellationToken ct) => Ok(new { id = await crm.CreateLotAsync(Ctx, input, ct) });

    [HttpPut("lots/{id:guid}")]
    public async Task<IActionResult> UpdateLot(Guid id, LotInput input, CancellationToken ct)
    {
        await crm.UpdateLotAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("lots/{id:guid}")]
    public async Task<IActionResult> DeleteLot(Guid id, CancellationToken ct)
    {
        await crm.DeleteLotAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("lots/{id:guid}/trucks")]
    public async Task<IActionResult> AddTruck(Guid id, LotTruckInput input, CancellationToken ct) => Ok(new { id = await crm.AddLotTruckAsync(Ctx, id, input, ct) });

    [HttpPut("lot-trucks/{id:guid}")]
    public async Task<IActionResult> UpdateTruck(Guid id, LotTruckInput input, CancellationToken ct)
    {
        await crm.UpdateLotTruckAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("lot-trucks/{id:guid}")]
    public async Task<IActionResult> DeleteTruck(Guid id, CancellationToken ct)
    {
        await crm.DeleteLotTruckAsync(Ctx, id, ct);
        return NoContent();
    }

    /// <summary>Продать из партии: отгрузка в журнал продаж; долг и оплаты покупателя — по журналу.</summary>
    [HttpPost("lots/{id:guid}/sales")]
    public async Task<IActionResult> Sell(Guid id, LotSaleInput input, CancellationToken ct) => Ok(new { id = await crm.SellLotAsync(Ctx, id, input, ct) });
}
