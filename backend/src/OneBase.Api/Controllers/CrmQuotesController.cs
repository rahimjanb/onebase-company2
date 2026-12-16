using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// Коммерческие предложения (КП) в CRM: список, заготовка, карточка, создание и правка, статусы, отмена, копия; настройки КП (реквизиты
/// поставщика, логотип, значения по умолчанию). Раздел — по праву crm.use; менять КП клиента может его менеджер или руководитель (crm.manage),
/// настройки — руководитель.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.CrmUse)]
[FieldErrors]
[Route("api/crm")]
public sealed class CrmQuotesController(CrmService crm) : ControllerBase
{
    private CrmContext Ctx => CrmService.Context(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    [HttpGet("quotes")]
    public Task<CrmQuotePage> Quotes(
        [FromQuery] string? q,
        [FromQuery] Guid? client,
        [FromQuery] string? status,
        [FromQuery] Guid? manager,
        [FromQuery] bool mine = false,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        crm.SearchQuotesAsync(Ctx, new CrmQuoteSearch(q, client, status, manager, mine, from, to, page, pageSize), ct);

    /// <summary>Заготовка нового КП (client — для покупателя и его оборудования).</summary>
    [HttpGet("quotes/draft")]
    public Task<CrmQuoteDraft> Draft([FromQuery] Guid? client, CancellationToken ct) => crm.QuoteDraftAsync(Ctx, client, ct);

    [HttpGet("quotes/equipment")]
    public Task<List<CrmQuoteEquipment>> Equipment([FromQuery] Guid client, CancellationToken ct) => crm.QuoteEquipmentAsync(client, ct);

    [HttpGet("quotes/{id:guid}")]
    public Task<CrmQuoteView> Get(Guid id, CancellationToken ct) => crm.GetQuoteAsync(Ctx, id, ct);

    [HttpPost("quotes")]
    public async Task<IActionResult> Create(CrmQuoteInput input, CancellationToken ct) => Ok(new { id = await crm.CreateQuoteAsync(Ctx, input, ct) });

    /// <summary>Правка: черновик — свободно, выставленное — с причиной (в журнал исправлений).</summary>
    [HttpPut("quotes/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, CrmQuoteInput input, CancellationToken ct)
    {
        await crm.UpdateQuoteAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("quotes/{id:guid}/status")]
    public async Task<IActionResult> Status(Guid id, CrmQuoteStatusInput input, CancellationToken ct)
    {
        await crm.SetQuoteStatusAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Отменить КП (причина обязательна). Удаления нет.</summary>
    [HttpPost("quotes/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CrmCancelInput input, CancellationToken ct)
    {
        await crm.CancelQuoteAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Копия КП — новый черновик на сегодня.</summary>
    [HttpPost("quotes/{id:guid}/copy")]
    public async Task<IActionResult> Copy(Guid id, CancellationToken ct) => Ok(new { id = await crm.CopyQuoteAsync(Ctx, id, ct) });

    [HttpGet("quote-settings")]
    public Task<CrmQuoteSettingsView> Settings(CancellationToken ct) => crm.QuoteSettingsAsync(Ctx, ct);

    [HttpPut("quote-settings")]
    [RequestSizeLimit(1_000_000)]
    public async Task<IActionResult> SaveSettings(CrmQuoteSettingsInput input, CancellationToken ct)
    {
        await crm.SaveQuoteSettingsAsync(Ctx, input, ct);
        return NoContent();
    }
}
