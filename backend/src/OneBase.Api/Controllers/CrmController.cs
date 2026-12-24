using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// CRM: справочники и данные форм, клиенты и контакты, сделки и графики платежей, история и следующие шаги, оборудование у клиентов, сводка.
/// Раздел — по праву crm.use; что можно менять (свои записи или все), решает CrmService по праву crm.manage.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.CrmUse)]
[FieldErrors]
[Route("api/crm")]
public sealed class CrmController(CrmService crm) : ControllerBase
{
    private CrmContext Ctx => CrmService.Context(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    [HttpGet("form")]
    public Task<CrmFormData> Form(CancellationToken ct) => crm.FormAsync(Ctx, ct);

    [HttpGet("nav")]
    public async Task<IActionResult> Nav(CancellationToken ct) => Ok(new { Overdue = await crm.OverdueStepsAsync(Ctx, ct) });

    [HttpGet("dashboard")]
    public Task<CrmDashboard> Dashboard([FromQuery] int? year, CancellationToken ct) => crm.DashboardAsync(Ctx, year, ct);

    /// <summary>«Экспорт» обзора CRM: показатели, воронка, клиенты, причины проигрыша, все должники и выручка по месяцам за год — Excel.</summary>
    [HttpGet("dashboard/xlsx")]
    public async Task<IActionResult> DashboardWorkbook([FromQuery] int? year, [FromServices] OneBase.Application.Reports.IReportWorkbookWriter excel, CancellationToken ct)
    {
        var (report, y) = await crm.DashboardWorkbookAsync(Ctx, year, ct);
        return File(excel.Write(report, DateTimeOffset.UtcNow), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"crm-overview-{y}.xlsx");
    }

    /// <summary>
    /// Загрузка из таблицы (Excel или CSV; листы клиентов, оборудования, сделок и истории узнаются сами) — руководитель продаж.
    /// dryRun=true — проверка файла: что и куда попадёт, без сохранения.
    /// </summary>
    [HttpPost("import")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<CrmImportResult> Import(IFormFile? file, [FromQuery] bool dryRun, [FromServices] CrmImportService import, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new FieldValidationException("Выберите файл Excel или CSV.");
        }

        await using var stream = file.OpenReadStream();
        return await import.ImportAsync(Ctx, stream, file.FileName, ct, dryRun);
    }

    // ---------- Перенос из Google-таблиц ----------

    /// <summary>Предпросмотр выгрузки (.xlsx таблицы CRM или каталога запчастей): что будет перенесено, ошибки, дубли — в базе ничего не меняется.</summary>
    [HttpPost("sheets-import/preview")]
    [RequestSizeLimit(CrmSheetsImportService.MaxBytes + 1024 * 1024)]
    public async Task<SheetsImportResult> SheetsImportPreview(IFormFile? file, [FromServices] CrmSheetsImportService import, CancellationToken ct)
    {
        await using var stream = Upload(file).OpenReadStream();
        return await import.PreviewAsync(Ctx, stream, file!.FileName, ct);
    }

    /// <summary>Запись после предпросмотра: тот же файл и его отпечаток (hash) из предпросмотра.</summary>
    [HttpPost("sheets-import/apply")]
    [RequestSizeLimit(CrmSheetsImportService.MaxBytes + 1024 * 1024)]
    public async Task<SheetsImportResult> SheetsImportApply(IFormFile? file, [FromForm] string? hash, [FromServices] CrmSheetsImportService import, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(hash))
        {
            throw new FieldValidationException("Сначала проверьте файл (предпросмотр), затем подтвердите загрузку.");
        }

        await using var stream = Upload(file).OpenReadStream();
        return await import.ApplyAsync(Ctx, stream, file!.FileName, hash, ct);
    }

    [HttpGet("sheets-import/runs")]
    public Task<IReadOnlyList<SheetsImportRunRow>> SheetsImportRuns([FromServices] CrmSheetsImportService import, CancellationToken ct) => import.RunsAsync(Ctx, ct);

    [HttpGet("sheets-import/runs/{id:guid}")]
    public Task<SheetsImportResult> SheetsImportRun(Guid id, [FromServices] CrmSheetsImportService import, CancellationToken ct) => import.RunAsync(Ctx, id, ct);

    /// <summary>Сопоставления «старый идентификатор строки таблицы → Id записи OneBase» (CSV).</summary>
    [HttpGet("sheets-import/links.csv")]
    public async Task<IActionResult> SheetsImportLinks([FromServices] CrmSheetsImportService import, CancellationToken ct) =>
        File(await import.LinksCsvAsync(Ctx, ct), "text/csv; charset=utf-8", "sopostavleniya-tablitsy.csv");

    private static IFormFile Upload(IFormFile? file) =>
        file is { Length: > 0 } ? file : throw new FieldValidationException("Выберите файл .xlsx — выгрузку Google-таблицы («Файл → Скачать → Microsoft Excel»).");

    // ---------- Справочники ----------

    [HttpPost("dictionary")]
    public async Task<IActionResult> CreateDictionary(CrmDictionaryInput input, CancellationToken ct) => Ok(new { id = await crm.CreateDictionaryAsync(Ctx, input, ct) });

    [HttpPut("dictionary/{id:guid}")]
    public async Task<IActionResult> UpdateDictionary(Guid id, CrmDictionaryInput input, CancellationToken ct)
    {
        await crm.UpdateDictionaryAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("dictionary/{id:guid}")]
    public async Task<IActionResult> DeleteDictionary(Guid id, CancellationToken ct)
    {
        await crm.DeleteDictionaryAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("dictionary/defaults")]
    public Task<CrmSeedResult> SeedDefaults(CancellationToken ct) => crm.SeedDefaultsAsync(Ctx, ct);

    // ---------- Клиенты ----------

    [HttpGet("clients")]
    public Task<PageResult<CrmClientRow>> Clients(
        [FromQuery] string? q,
        [FromQuery] string? status,
        [FromQuery] Guid? manager,
        [FromQuery] Guid? segment,
        [FromQuery] Guid? region,
        [FromQuery] Guid? direction,
        [FromQuery] bool mine = false,
        [FromQuery] bool archived = false,
        [FromQuery] string? sort = null,
        [FromQuery] bool desc = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        crm.SearchClientsAsync(Ctx, new CrmClientSearch(q, status, manager, segment, region, direction, mine, archived, sort, desc, page, pageSize), ct);

    [HttpGet("clients/{id:guid}")]
    public Task<CrmClientCard> Client(Guid id, CancellationToken ct) => crm.GetClientAsync(Ctx, id, ct);

    [HttpPost("clients")]
    public async Task<IActionResult> CreateClient(CrmClientInput input, CancellationToken ct) => Ok(new { id = await crm.CreateClientAsync(Ctx, input, ct) });

    [HttpPut("clients/{id:guid}")]
    public async Task<IActionResult> UpdateClient(Guid id, CrmClientInput input, CancellationToken ct)
    {
        await crm.UpdateClientAsync(Ctx, id, input, ct);
        return NoContent();
    }

    public sealed record ArchiveInput(bool Archived);

    [HttpPost("clients/{id:guid}/archive")]
    public async Task<IActionResult> ArchiveClient(Guid id, ArchiveInput input, CancellationToken ct)
    {
        await crm.ArchiveClientAsync(Ctx, id, input.Archived, ct);
        return NoContent();
    }

    [HttpDelete("clients/{id:guid}")]
    public async Task<IActionResult> DeleteClient(Guid id, CancellationToken ct)
    {
        await crm.DeleteClientAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("clients/{id:guid}/contacts")]
    public async Task<IActionResult> AddContact(Guid id, CrmContactInput input, CancellationToken ct) => Ok(new { id = await crm.AddContactAsync(Ctx, id, input, ct) });

    [HttpPut("contacts/{id:guid}")]
    public async Task<IActionResult> UpdateContact(Guid id, CrmContactInput input, CancellationToken ct)
    {
        await crm.UpdateContactAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("contacts/{id:guid}")]
    public async Task<IActionResult> DeleteContact(Guid id, CancellationToken ct)
    {
        await crm.DeleteContactAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Сделки ----------

    [HttpGet("deals")]
    public Task<PageResult<CrmDealRow>> Deals(
        [FromQuery] string? q,
        [FromQuery] string? stage,
        [FromQuery] Guid? manager,
        [FromQuery] Guid? direction,
        [FromQuery] Guid? client,
        [FromQuery] bool mine = false,
        [FromQuery] int? year = null,
        [FromQuery] string? sort = null,
        [FromQuery] bool desc = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        CancellationToken ct = default) =>
        crm.SearchDealsAsync(Ctx, new CrmDealSearch(q, stage, manager, direction, client, mine, year, sort, desc, page, pageSize), ct);

    /// <summary>Итоги этапов воронки по тем же отборам (по умолчанию — воронка, stage=board): сделок, суммы по валютам, вероятность.</summary>
    [HttpGet("deals/stages")]
    public Task<IReadOnlyList<CrmDealStageTotal>> DealStages(
        [FromQuery] string? q,
        [FromQuery] string? stage,
        [FromQuery] Guid? manager,
        [FromQuery] Guid? direction,
        [FromQuery] Guid? client,
        [FromQuery] bool mine = false,
        [FromQuery] int? year = null,
        CancellationToken ct = default) =>
        crm.DealStagesAsync(Ctx, new CrmDealSearch(q, stage, manager, direction, client, mine, year), ct);

    /// <summary>«Экспорт» страницы «Сделки»: сделки по отборам страницы и итоги этапов — Excel.</summary>
    [HttpGet("deals/xlsx")]
    public async Task<IActionResult> DealsWorkbook(
        [FromQuery] string? q,
        [FromQuery] string? stage,
        [FromQuery] Guid? manager,
        [FromQuery] Guid? direction,
        [FromQuery] Guid? client,
        [FromServices] OneBase.Application.Reports.IReportWorkbookWriter excel,
        [FromQuery] bool mine = false,
        [FromQuery] int? year = null,
        [FromQuery] string? sort = null,
        [FromQuery] bool desc = false,
        CancellationToken ct = default)
    {
        var report = await crm.DealsWorkbookAsync(Ctx, new CrmDealSearch(q, stage, manager, direction, client, mine, year, sort, desc), ct);
        return File(excel.Write(report, DateTimeOffset.UtcNow), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"crm-deals-{crm.Today:yyyy-MM-dd}.xlsx");
    }

    [HttpGet("deals/{id:guid}")]
    public Task<CrmDealCard> Deal(Guid id, CancellationToken ct) => crm.GetDealAsync(Ctx, id, ct);

    [HttpPost("deals")]
    public async Task<IActionResult> CreateDeal(CrmDealInput input, CancellationToken ct) => Ok(new { id = await crm.CreateDealAsync(Ctx, input, ct) });

    [HttpPut("deals/{id:guid}")]
    public async Task<IActionResult> UpdateDeal(Guid id, CrmDealInput input, CancellationToken ct)
    {
        await crm.UpdateDealAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("deals/{id:guid}/stage")]
    public async Task<IActionResult> MoveDeal(Guid id, CrmStageInput input, CancellationToken ct)
    {
        await crm.MoveDealAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Удаление сделки — вместе с файлами договора (и их содержимым в хранилище).</summary>
    [HttpDelete("deals/{id:guid}")]
    public async Task<IActionResult> DeleteDeal(Guid id, [FromServices] IFileStorage storage, CancellationToken ct)
    {
        await crm.DeleteDealWithFilesAsync(Ctx, id, storage, ct);
        return NoContent();
    }

    // ---------- Файлы договора сделки ----------

    [HttpGet("deals/{id:guid}/files")]
    public Task<IReadOnlyList<CrmDealFileRow>> DealFiles(Guid id, CancellationToken ct) => crm.DealFilesAsync(id, ct);

    /// <summary>Файл договора (multipart, поле file): до 5 МБ, PDF, Word, JPG или PNG — менеджер сделки или руководитель продаж.</summary>
    [HttpPost("deals/{id:guid}/files")]
    [RequestSizeLimit(CrmService.MaxDealFileBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = CrmService.MaxDealFileBytes + 1024 * 1024)]
    public async Task<IActionResult> AddDealFile(Guid id, IFormFile? file, [FromServices] IFileStorage storage, CancellationToken ct)
    {
        if (file is null)
        {
            throw new FieldValidationException("Выберите файл договора.");
        }

        await using var stream = file.OpenReadStream();
        return Ok(new { id = await crm.AddDealFileAsync(Ctx, id, file.FileName, stream, storage, ct) });
    }

    /// <summary>Скачивание файла договора — всегда как файл (не открывается в браузере как страница).</summary>
    [HttpGet("deal-files/{id:guid}")]
    public async Task<IActionResult> DealFile(Guid id, [FromServices] IFileStorage storage, CancellationToken ct)
    {
        var file = await crm.DealFileAsync(id, ct);
        var buffer = new MemoryStream();
        await storage.DownloadAsync(file.ObjectKey, buffer, ct);
        buffer.Position = 0;
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(buffer, file.ContentType, file.FileName);
    }

    [HttpDelete("deal-files/{id:guid}")]
    public async Task<IActionResult> DeleteDealFile(Guid id, [FromServices] IFileStorage storage, CancellationToken ct)
    {
        await crm.DeleteDealFileAsync(Ctx, id, storage, ct);
        return NoContent();
    }

    [HttpPost("deals/{id:guid}/payments")]
    public async Task<IActionResult> AddPayment(Guid id, CrmPaymentInput input, CancellationToken ct) => Ok(new { id = await crm.AddPaymentAsync(Ctx, id, input, ct) });

    [HttpPut("payments/{id:guid}")]
    public async Task<IActionResult> UpdatePayment(Guid id, CrmPaymentInput input, CancellationToken ct)
    {
        await crm.UpdatePaymentAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("payments/{id:guid}")]
    public async Task<IActionResult> DeletePayment(Guid id, CancellationToken ct)
    {
        await crm.DeletePaymentAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- История и шаги ----------

    [HttpGet("activities")]
    public Task<PageResult<CrmActivityRow>> Activities(
        [FromQuery] string? view,
        [FromQuery] bool mine = true,
        [FromQuery] Guid? manager = null,
        [FromQuery] Guid? client = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        CancellationToken ct = default) =>
        crm.SearchActivitiesAsync(Ctx, new CrmActivitySearch(view, mine, manager, client, page, pageSize), ct);

    [HttpPost("activities")]
    public async Task<IActionResult> AddActivity(CrmActivityInput input, CancellationToken ct) => Ok(new { id = await crm.AddActivityAsync(Ctx, input, ct) });

    [HttpPut("activities/{id:guid}")]
    public async Task<IActionResult> UpdateActivity(Guid id, CrmActivityInput input, CancellationToken ct)
    {
        await crm.UpdateActivityAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("activities/{id:guid}")]
    public async Task<IActionResult> DeleteActivity(Guid id, CancellationToken ct)
    {
        await crm.DeleteActivityAsync(Ctx, id, ct);
        return NoContent();
    }

    public sealed record DoneInput(bool Done);

    [HttpPost("activities/{id:guid}/done")]
    public async Task<IActionResult> StepDone(Guid id, DoneInput input, CancellationToken ct)
    {
        await crm.SetStepDoneAsync(Ctx, id, input.Done, ct);
        return NoContent();
    }

    // ---------- Оборудование у клиентов ----------

    [HttpGet("equipment")]
    public Task<PageResult<CrmEquipmentRow>> Equipment(
        [FromQuery] string? q,
        [FromQuery] Guid? manufacturer,
        [FromQuery] string? warranty,
        [FromQuery] string? inUse,
        [FromQuery] Guid? client,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        CancellationToken ct = default) =>
        crm.SearchEquipmentAsync(Ctx, new CrmEquipmentSearch(q, manufacturer, warranty, inUse == "all" ? null : inUse != "false", client, page, pageSize), ct);

    [HttpPost("equipment")]
    public async Task<IActionResult> AddEquipment(CrmEquipmentInput input, CancellationToken ct) => Ok(new { id = await crm.AddEquipmentAsync(Ctx, input, ct) });

    [HttpPut("equipment/{id:guid}")]
    public async Task<IActionResult> UpdateEquipment(Guid id, CrmEquipmentInput input, CancellationToken ct)
    {
        await crm.UpdateEquipmentAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("equipment/{id:guid}")]
    public async Task<IActionResult> DeleteEquipment(Guid id, CancellationToken ct)
    {
        await crm.DeleteEquipmentAsync(Ctx, id, ct);
        return NoContent();
    }
}
