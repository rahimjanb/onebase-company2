using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// Продажи расходников в CRM: журнал отгрузок, оплаты клиентов, долги и просрочка, сводка продаж, запросы на расходники, сверка с 1С.
/// Раздел — по праву crm.use; менять отгрузки и оплаты клиента может его менеджер или руководитель (crm.manage), сверка с 1С — руководитель.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.CrmUse)]
[FieldErrors]
[Route("api/crm")]
public sealed class CrmSalesController(CrmService crm) : ControllerBase
{
    private CrmContext Ctx => CrmService.Context(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    // ---------- Отгрузки ----------

    [HttpGet("sales")]
    public Task<CrmSalePage> Sales(
        [FromQuery] string? q,
        [FromQuery] Guid? client,
        [FromQuery] Guid? direction,
        [FromQuery] Guid? manager,
        [FromQuery] bool mine = false,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? pay = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        CancellationToken ct = default) =>
        crm.SearchSalesAsync(Ctx, new CrmSaleSearch(q, client, direction, manager, mine, from, to, pay, page, pageSize), ct);

    [HttpGet("sales/form")]
    public Task<CrmSaleForm> SaleForm([FromQuery] Guid? client, CancellationToken ct) => crm.SaleFormAsync(client, ct);

    [HttpGet("sales/overview")]
    public Task<CrmSalesOverview> Overview([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) => crm.SalesOverviewAsync(from, to, ct);

    /// <summary>Сверка с 1С за месяц (month — любой день месяца; пусто — текущий месяц).</summary>
    [HttpGet("sales/reconcile")]
    public Task<CrmReconcileReport> Reconcile([FromQuery] DateOnly? month, [FromQuery] Guid? direction, [FromQuery] string? item, CancellationToken ct) =>
        crm.ReconcileAsync(Ctx, month ?? crm.Today, direction, item, ct);

    [HttpPost("sales")]
    public async Task<IActionResult> CreateSale(CrmSaleInput input, CancellationToken ct) => Ok(new { id = await crm.CreateSaleAsync(Ctx, input, ct) });

    /// <summary>Исправить отгрузку (причина обязательна); id — исправленной строки (при замене товара или количества — новой).</summary>
    [HttpPut("sales/{id:guid}")]
    public async Task<IActionResult> UpdateSale(Guid id, CrmSaleInput input, CancellationToken ct) => Ok(new { id = await crm.UpdateSaleAsync(Ctx, id, input, ct) });

    /// <summary>Отменить отгрузку с её продажей (причина обязательна): товар возвращается на склад. Удаления нет.</summary>
    [HttpPost("sales/{id:guid}/cancel")]
    public async Task<IActionResult> CancelSale(Guid id, CrmCancelInput input, CancellationToken ct)
    {
        await crm.CancelSaleAsync(Ctx, id, input, ct);
        return NoContent();
    }

    // ---------- Продажи (документы с позициями) ----------

    /// <summary>
    /// Товары склада продаж для формы: остаток, резерв, доступно, последняя цена (client — последняя цена этого клиента, если он товар брал);
    /// id (можно несколько) — свежие остатки этих товаров.
    /// </summary>
    [HttpGet("stock/items")]
    public Task<List<CrmStockItem>> StockItems([FromQuery] string? q, [FromQuery] Guid? client, [FromQuery(Name = "id")] Guid[]? ids, [FromQuery] int take = 30,
        CancellationToken ct = default) =>
        crm.StockItemsAsync(q, take, ct, client, ids);

    [HttpPost("sale-documents")]
    public Task<CrmSalePosted> CreateSaleDocument(CrmSaleDocumentInput input, CancellationToken ct) => crm.CreateSaleDocumentAsync(Ctx, input, ct);

    [HttpGet("sale-documents/{id:guid}")]
    public Task<CrmSaleDocumentView> SaleDocument(Guid id, CancellationToken ct) => crm.GetSaleDocumentAsync(Ctx, id, ct);

    [HttpPost("sale-documents/{id:guid}/cancel")]
    public async Task<IActionResult> CancelSaleDocument(Guid id, CrmCancelInput input, CancellationToken ct)
    {
        await crm.CancelSaleDocumentAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Сохранить отгрузку из окна целиком: правка на месте, если товары и количества те же, иначе — исправление продажи (причина обязательна).</summary>
    [HttpPut("sale-documents/{id:guid}")]
    public Task<CrmSalePosted> UpdateSaleDocument(Guid id, CrmSaleDocumentInput input, CancellationToken ct) => crm.UpdateSaleDocumentAsync(Ctx, id, input, ct);

    [HttpPost("sale-documents/{id:guid}/correct")]
    public Task<CrmSalePosted> CorrectSaleDocument(Guid id, CrmSaleDocumentInput input, CancellationToken ct) => crm.CorrectSaleDocumentAsync(Ctx, id, input, ct);

    /// <summary>
    /// «Скачать накладную»: накладная по продаже в Excel (бланк «Накладной лист»). Поставщик — реквизиты из «CRM → Настройки КП», покупатель —
    /// из карточки клиента и 1С; отменённая продажа — 409. Имя файла — в пути, чтобы его взяли iOS и браузеры.
    /// </summary>
    [HttpGet("sale-documents/{id:guid}/waybill/{fileName}")]
    public async Task<IActionResult> Waybill(Guid id, string fileName, CancellationToken ct)
    {
        var waybill = await crm.WaybillAsync(id, ct);
        var name = OneBase.AI.Reports.ReportService.FileName(Path.GetFileNameWithoutExtension(fileName));
        return File(OneBase.Infrastructure.Reports.CrmWaybillWorkbook.Write(waybill), OneBase.Infrastructure.Reports.CrmWaybillWorkbook.ContentType, name);
    }

    // ---------- Оплаты ----------

    [HttpGet("receipts")]
    public Task<CrmReceiptPage> Receipts(
        [FromQuery] string? q,
        [FromQuery] Guid? client,
        [FromQuery] Guid? direction,
        [FromQuery] Guid? manager,
        [FromQuery] bool mine = false,
        [FromQuery] string? method = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        CancellationToken ct = default) =>
        crm.SearchReceiptsAsync(Ctx, new CrmReceiptSearch(q, client, direction, manager, mine, method, from, to, page, pageSize), ct);

    [HttpPost("receipts")]
    public async Task<IActionResult> CreateReceipt(CrmReceiptInput input, CancellationToken ct) => Ok(new { id = await crm.CreateReceiptAsync(Ctx, input, ct) });

    [HttpPut("receipts/{id:guid}")]
    public async Task<IActionResult> UpdateReceipt(Guid id, CrmReceiptInput input, CancellationToken ct)
    {
        await crm.UpdateReceiptAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Отменить оплату (причина обязательна). Удаления нет.</summary>
    [HttpPost("receipts/{id:guid}/cancel")]
    public async Task<IActionResult> CancelReceipt(Guid id, CrmCancelInput input, CancellationToken ct)
    {
        await crm.CancelReceiptAsync(Ctx, id, input, ct);
        return NoContent();
    }

    // ---------- Долги ----------

    [HttpGet("debts")]
    public Task<CrmDebtReport> Debts(
        [FromQuery] string? q,
        [FromQuery] Guid? direction,
        [FromQuery] Guid? manager,
        [FromQuery] bool mine = false,
        [FromQuery] bool overdue = false,
        [FromQuery] string? sort = null,
        [FromQuery] bool desc = true,
        CancellationToken ct = default) =>
        crm.DebtsAsync(Ctx, new CrmDebtSearch(q, direction, manager, mine, overdue, sort, desc), ct);

    // ---------- Запросы на расходники ----------

    [HttpGet("requests")]
    public Task<PageResult<CrmRequestRow>> Requests(
        [FromQuery] string? q,
        [FromQuery] string? status,
        [FromQuery] Guid? client,
        [FromQuery] Guid? manufacturer,
        [FromQuery] Guid? manager,
        [FromQuery] bool mine = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        CancellationToken ct = default) =>
        crm.SearchRequestsAsync(Ctx, new CrmRequestSearch(q, status, client, manufacturer, manager, mine, page, pageSize), ct);

    [HttpPost("requests")]
    public async Task<IActionResult> CreateRequest(CrmRequestInput input, CancellationToken ct) => Ok(new { id = await crm.CreateRequestAsync(Ctx, input, ct) });

    [HttpPut("requests/{id:guid}")]
    public async Task<IActionResult> UpdateRequest(Guid id, CrmRequestInput input, CancellationToken ct)
    {
        await crm.UpdateRequestAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/status")]
    public async Task<IActionResult> RequestStatus(Guid id, CrmRequestStatusInput input, CancellationToken ct)
    {
        await crm.SetRequestStatusAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("requests/{id:guid}")]
    public async Task<IActionResult> DeleteRequest(Guid id, CancellationToken ct)
    {
        await crm.DeleteRequestAsync(Ctx, id, ct);
        return NoContent();
    }
}
