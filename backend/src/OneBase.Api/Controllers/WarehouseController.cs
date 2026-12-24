using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Field;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Склад»: позиции склада с остатком по всем складам и детали каталога завода, которых на складе нет, — одним списком, справочники отборов и
/// карточка позиции. Только просмотр. Видят продажи, сервис, «Товары», склад снабжения и директор (права — в WarehouseContextOf);
/// закупочную цену — с правом CRM на себестоимость или снабжение.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/warehouse")]
public sealed class WarehouseController(CrmService crm) : ControllerBase
{
    private WarehouseContext Ctx => CrmService.WarehouseContextOf(User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    [HttpGet]
    public Task<WarehousePage> List([FromQuery] string? q, [FromQuery] string? status, [FromQuery] Guid? category, [FromQuery] Guid? maker, [FromQuery] Guid? model,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        crm.WarehouseAsync(Ctx, new WarehouseSearch(q, status, category, maker, model, page, pageSize), ct);

    [HttpGet("options")]
    public Task<WarehouseOptions> Options(CancellationToken ct) => crm.WarehouseOptionsAsync(Ctx, ct);

    /// <summary>Карточка: item — позиция склада, part — деталь каталога без карточки склада.</summary>
    [HttpGet("card")]
    public Task<WarehouseCard> Card([FromQuery] Guid? item, [FromQuery] Guid? part, CancellationToken ct) => crm.WarehouseCardAsync(Ctx, item, part, ct);
}
