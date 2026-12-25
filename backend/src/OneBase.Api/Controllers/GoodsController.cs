using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Infrastructure.Reports;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Товары»: остатки по 1С, сколько хватит и когда заказать, залежавшиеся позиции, карточка товара и его настройки, план закупок, пересчёт
/// склада, отметки «Заказано», продажи из файла, выгрузка в Excel. Смотреть — goods.read; цены, минимумы, сроки, поставщиков, заказы,
/// загрузку из таблицы и пересчёт ведёт goods.manage; маржу видят crm.cost и goods.manage.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.GoodsRead)]
[FieldErrors]
[Route("api/goods")]
public sealed class GoodsController(CrmService crm) : ControllerBase
{
    private GoodsContext Ctx => CrmService.GoodsContextOf(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    [HttpGet]
    public Task<GoodsPage> List(
        [FromQuery] string? q,
        [FromQuery] Guid? direction,
        [FromQuery] string? status,
        [FromQuery] string? warehouse,
        [FromQuery] bool wear = false,
        [FromQuery] int months = 6,
        [FromQuery] string? sort = null,
        [FromQuery] bool desc = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        [FromQuery] string? group = null,
        CancellationToken ct = default) =>
        crm.SearchGoodsAsync(new GoodsSearch(q, direction, status, warehouse, wear, months, sort, desc, page, pageSize, group), ct, Ctx.SeesMargin);

    /// <summary>Остатки в Excel (все строки отбора, лист «По категориям»); фильтры — как у списка. Имя файла — в пути (iOS и браузеры).</summary>
    [HttpGet("export/{fileName}")]
    public async Task<IActionResult> Export(
        string fileName,
        [FromQuery] string? q,
        [FromQuery] Guid? direction,
        [FromQuery] string? status,
        [FromQuery] string? warehouse,
        [FromQuery] bool wear = false,
        [FromQuery] int months = 6,
        [FromQuery] string? sort = null,
        [FromQuery] bool desc = false,
        [FromQuery] string? group = null,
        CancellationToken ct = default)
    {
        var page = await crm.SearchGoodsAsync(new GoodsSearch(q, direction, status, warehouse, wear, months, sort, desc, 1, 500, group), ct, Ctx.SeesMargin, all: true);
        return File(GoodsWorkbook.WriteStock(page), GoodsWorkbook.ContentType, FileName(fileName));
    }

    private static string FileName(string name) => OneBase.AI.Reports.ReportService.FileName(Path.GetFileNameWithoutExtension(name));

    [HttpGet("options")]
    public Task<GoodsOptions> Options(CancellationToken ct) => crm.GoodsOptionsAsync(ct);

    [HttpGet("items")]
    public Task<List<GoodsItemOption>> Items([FromQuery] string? q, [FromQuery] int take = 20, CancellationToken ct = default) => crm.GoodsItemOptionsAsync(q, take, ct);

    /// <summary>Карточка товара; id — код номенклатуры 1С (SourceEntityId) в query, он может содержать «/».</summary>
    [HttpGet("item")]
    public Task<GoodsItemCard> Item([FromQuery] string id, [FromQuery] int months = 6, CancellationToken ct = default) => crm.GetGoodsItemAsync(Ctx, id, months, ct);

    [HttpPut("item")]
    public async Task<IActionResult> SaveItem([FromQuery] string id, GoodsSettingsInput input, CancellationToken ct)
    {
        await crm.SaveGoodsSettingsAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpGet("plan")]
    public Task<GoodsPlan> Plan([FromQuery] int horizon = 3, [FromQuery] int months = 12, [FromQuery] Guid? direction = null, [FromQuery] string? q = null,
        [FromQuery] bool wear = false, [FromQuery] string? supplier = null, CancellationToken ct = default) =>
        crm.PlanAsync(new GoodsPlanSearch(horizon, months, direction, q, wear, supplier), ct);

    /// <summary>План закупок в Excel; supplier — бланк заказа этому поставщику (название группы плана).</summary>
    [HttpGet("plan/export/{fileName}")]
    public async Task<IActionResult> PlanExport(string fileName, [FromQuery] int horizon = 3, [FromQuery] int months = 12, [FromQuery] Guid? direction = null,
        [FromQuery] string? q = null, [FromQuery] bool wear = false, [FromQuery] string? supplier = null, CancellationToken ct = default)
    {
        var plan = await crm.PlanAsync(new GoodsPlanSearch(horizon, months, direction, q, wear, supplier), ct);
        if (!string.IsNullOrWhiteSpace(supplier))
        {
            var group = plan.Groups.FirstOrDefault() ?? throw new FieldNotFoundException("По этому поставщику заказывать нечего.");
            return File(GoodsWorkbook.WriteOrder(plan, group), GoodsWorkbook.ContentType, FileName(fileName));
        }

        return File(GoodsWorkbook.WritePlan(plan), GoodsWorkbook.ContentType, FileName(fileName));
    }

    // ---------- Заказано ----------

    /// <summary>Отметить «Заказано» (одна позиция или все позиции поставщика из плана). goods.manage.</summary>
    [HttpPost("orders")]
    public async Task<IActionResult> CreateOrders(GoodsOrdersInput input, CancellationToken ct) => Ok(new { ids = await crm.CreateGoodsOrdersAsync(Ctx, input, ct) });

    [HttpPost("orders/{id:guid}/received")]
    public async Task<IActionResult> ReceiveOrder(Guid id, CancellationToken ct)
    {
        await crm.ReceiveGoodsOrderAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("orders/{id:guid}/cancel")]
    public async Task<IActionResult> CancelOrder(Guid id, CancellationToken ct)
    {
        await crm.CancelGoodsOrderAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("import")]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<GoodsImportResult> Import(IFormFile? file, [FromQuery] bool dryRun, [FromServices] GoodsImportService import, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new FieldValidationException("Выберите файл.");
        }

        await using var stream = file.OpenReadStream();
        return await import.ImportAsync(Ctx, stream, file.FileName, ct, dryRun);
    }

    /// <summary>Остатки склада из файла (ведомость 1С на дату), пока остатки не приходят из 1С; dryRun — только проверка. goods.manage.</summary>
    [HttpPost("stock-import")]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<GoodsStockImportResult> StockImport(IFormFile? file, [FromQuery] bool dryRun, [FromServices] GoodsImportService import, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new FieldValidationException("Выберите файл.");
        }

        await using var stream = file.OpenReadStream();
        return await import.ImportStockAsync(Ctx, stream, file.FileName, ct, dryRun);
    }

    /// <summary>Продажи из файла (журнал продаж), пока продаж из 1С нет — для расхода и плана; dryRun — только проверка. goods.manage.</summary>
    [HttpPost("sales-import")]
    [RequestSizeLimit(30 * 1024 * 1024)]
    public async Task<GoodsSalesImportResult> SalesImport(IFormFile? file, [FromQuery] bool dryRun, [FromServices] GoodsImportService import, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new FieldValidationException("Выберите файл.");
        }

        await using var stream = file.OpenReadStream();
        return await import.ImportSalesAsync(Ctx, stream, file.FileName, ct, dryRun);
    }

    // ---------- Пересчёт склада ----------

    [HttpGet("counts")]
    public Task<PageResult<GoodsCountRow>> Counts([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        crm.SearchCountsAsync(status, page, pageSize, ct);

    [HttpGet("counts/{id:guid}")]
    public Task<GoodsCountCard> Count(Guid id, CancellationToken ct) => crm.GetCountAsync(Ctx, id, ct);

    [HttpPost("counts")]
    public async Task<IActionResult> CreateCount(GoodsCountInput input, CancellationToken ct) => Ok(new { id = await crm.CreateCountAsync(Ctx, input, ct) });

    [HttpPut("counts/{id:guid}")]
    public async Task<IActionResult> UpdateCount(Guid id, GoodsCountLinesInput input, CancellationToken ct)
    {
        await crm.UpdateCountAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("counts/{id:guid}/complete")]
    public async Task<IActionResult> CompleteCount(Guid id, CancellationToken ct)
    {
        await crm.CompleteCountAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("counts/{id:guid}/reopen")]
    public async Task<IActionResult> ReopenCount(Guid id, CancellationToken ct)
    {
        await crm.ReopenCountAsync(Ctx, id, ct);
        return NoContent();
    }

    /// <summary>«Учтено в 1С»: недостача пересчёта списана в 1С — «Не списано в 1С» её больше не показывает; value = false — снять отметку.</summary>
    [HttpPost("counts/{id:guid}/recorded")]
    public async Task<IActionResult> RecordedCount(Guid id, [FromQuery] bool value = true, CancellationToken ct = default)
    {
        await crm.MarkCountRecordedAsync(Ctx, id, value, ct);
        return NoContent();
    }

    [HttpDelete("counts/{id:guid}")]
    public async Task<IActionResult> DeleteCount(Guid id, CancellationToken ct)
    {
        await crm.DeleteCountAsync(Ctx, id, ct);
        return NoContent();
    }
}
