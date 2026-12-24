using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// ВЭД и партии: поставки по сделкам (даты завода, прибытия, растаможки, доставки; затраты) и партии сырья (фуры, остаток, продажи в журнал
/// продаж). Смотреть — crm.use; менять поставку — менеджер сделки или руководитель продаж, партию — её ответственный или руководитель продаж.
/// Закупочные суммы поставки (инвойс, затраты, маржа) и оплаты поставщику — только с правом «CRM: себестоимость, маржа и закупка» (оплаты — ещё и с
/// «Финансы: план»); без права оплаты и плитка «Поставщику» отвечают 204 — их просто не показывают.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.CrmUse)]
[FieldErrors]
[Route("api/crm")]
public sealed class CrmTradeController(CrmService crm) : ControllerBase
{
    private CrmContext Ctx => CrmService.Context(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    private bool Has(string permission) => User.FindAll(OneBaseClaims.Permission).Any(c => c.Value == permission);

    /// <summary>Видит закупочные суммы поставки: «CRM: себестоимость, маржа и закупка».</summary>
    private bool SeesCost => Has(Permissions.CrmCost);

    private SupplierAccess Supplier => new(Has(Permissions.CrmCost), Has(Permissions.FinancePlan));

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
        crm.SearchShipmentsAsync(Ctx, new ShipmentSearch(q, stage, late, deal, mine, page, pageSize), ct, SeesCost);

    [HttpGet("shipments/{id:guid}")]
    public Task<ShipmentCard> Shipment(Guid id, CancellationToken ct) => crm.GetShipmentAsync(Ctx, id, ct, SeesCost);

    [HttpPost("shipments")]
    public async Task<IActionResult> CreateShipment(ShipmentInput input, CancellationToken ct) => Ok(new { id = await crm.CreateShipmentAsync(Ctx, input, ct, SeesCost) });

    [HttpPut("shipments/{id:guid}")]
    public async Task<IActionResult> UpdateShipment(Guid id, ShipmentInput input, CancellationToken ct)
    {
        await crm.UpdateShipmentAsync(Ctx, id, input, ct, SeesCost);
        return NoContent();
    }

    [HttpDelete("shipments/{id:guid}")]
    public async Task<IActionResult> DeleteShipment(Guid id, CancellationToken ct)
    {
        await crm.DeleteShipmentAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("shipments/{id:guid}/costs")]
    public async Task<IActionResult> AddCost(Guid id, ShipmentCostInput input, CancellationToken ct) => Ok(new { id = await crm.AddShipmentCostAsync(Ctx, id, input, ct, SeesCost) });

    [HttpPut("shipment-costs/{id:guid}")]
    public async Task<IActionResult> UpdateCost(Guid id, ShipmentCostInput input, CancellationToken ct)
    {
        await crm.UpdateShipmentCostAsync(Ctx, id, input, ct, SeesCost);
        return NoContent();
    }

    [HttpDelete("shipment-costs/{id:guid}")]
    public async Task<IActionResult> DeleteCost(Guid id, CancellationToken ct)
    {
        await crm.DeleteShipmentCostAsync(Ctx, id, ct, SeesCost);
        return NoContent();
    }

    // ---------- Оплаты поставщику (строки «Плановых платежей» с привязкой к поставке) ----------

    [HttpGet("shipments/{id:guid}/payments")]
    public async Task<IActionResult> ShipmentPayments(Guid id, CancellationToken ct) =>
        Supplier.Sees ? Ok(await crm.ShipmentPaymentsAsync(Ctx, Supplier, id, ct)) : NoContent();

    [HttpPost("shipments/{id:guid}/payments")]
    public async Task<IActionResult> AddShipmentPayment(Guid id, ShipmentPaymentInput input, CancellationToken ct) =>
        Ok(new { id = await crm.AddShipmentPaymentAsync(Ctx, Supplier, id, input, ct) });

    [HttpPut("shipment-payments/{id:guid}")]
    public async Task<IActionResult> UpdateShipmentPayment(Guid id, ShipmentPaymentInput input, CancellationToken ct)
    {
        await crm.UpdateShipmentPaymentAsync(Ctx, Supplier, id, input, ct);
        return NoContent();
    }

    [HttpPost("shipment-payments/{id:guid}/pay")]
    public async Task<IActionResult> PayShipmentPayment(Guid id, ShipmentPaymentPayInput input, CancellationToken ct)
    {
        await crm.PayShipmentPaymentAsync(Ctx, Supplier, id, input, ct);
        return NoContent();
    }

    [HttpPost("shipment-payments/{id:guid}/unpay")]
    public async Task<IActionResult> UnpayShipmentPayment(Guid id, CancellationToken ct)
    {
        await crm.UnpayShipmentPaymentAsync(Ctx, Supplier, id, ct);
        return NoContent();
    }

    [HttpDelete("shipment-payments/{id:guid}")]
    public async Task<IActionResult> DeleteShipmentPayment(Guid id, CancellationToken ct)
    {
        await crm.DeleteShipmentPaymentAsync(Ctx, Supplier, id, ct);
        return NoContent();
    }

    [HttpGet("shipments/{id:guid}/payments/linkable")]
    public Task<List<LinkablePaymentRow>> LinkablePayments(Guid id, [FromQuery] string? q, CancellationToken ct) => crm.LinkablePaymentsAsync(Supplier, id, q, ct);

    [HttpPost("shipments/{id:guid}/payments/link")]
    public async Task<IActionResult> LinkShipmentPayment(Guid id, ShipmentPaymentLinkInput input, CancellationToken ct)
    {
        await crm.LinkShipmentPaymentAsync(Ctx, Supplier, id, input.PaymentId, ct);
        return NoContent();
    }

    [HttpDelete("shipment-payments/{id:guid}/link")]
    public async Task<IActionResult> UnlinkShipmentPayment(Guid id, CancellationToken ct)
    {
        await crm.UnlinkShipmentPaymentAsync(Ctx, Supplier, id, ct);
        return NoContent();
    }

    /// <summary>Плитка «Поставщику» в карточке сделки: без права на суммы поставщика — 204.</summary>
    [HttpGet("deals/{id:guid}/supplier")]
    public async Task<IActionResult> DealSupplier(Guid id, CancellationToken ct) => Supplier.Sees ? Ok(await crm.DealSupplierAsync(Supplier, id, ct)) : NoContent();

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
