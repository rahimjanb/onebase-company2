using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// Коммерческие предложения (КП) в CRM: список, заготовка, карточка, создание и правка, статусы, отмена, копия; подсказки формы (клиент,
/// условия, каталог, склад, курс ЦБ); настройки КП (реквизиты поставщика, логотип, значения по умолчанию). Раздел — по праву crm.use; менять
/// КП клиента может его менеджер или руководитель (crm.manage), настройки — руководитель. Себестоимость, маржу и прибыль видит только тот, у
/// кого есть crm.cost: остальным они не отдаются, а цену вручную нельзя поставить ниже цены с маржой КП.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.CrmUse)]
[FieldErrors]
[Route("api/crm")]
public sealed class CrmQuotesController(CrmService crm, IHttpClientFactory http) : ControllerBase
{
    private CrmContext Ctx => CrmService.Context(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    /// <summary>Видит ли пользователь себестоимость, маржу и прибыль в КП (crm.cost).</summary>
    private bool SeesCost => User.FindAll(OneBaseClaims.Permission).Any(c => c.Value == Permissions.CrmCost);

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
        [FromQuery] Guid? equipment = null,
        CancellationToken ct = default) =>
        crm.SearchQuotesAsync(Ctx, new CrmQuoteSearch(q, client, status, manager, mine, from, to, page, pageSize, equipment), ct);

    /// <summary>Заготовка нового КП (client — для покупателя и его оборудования; deal — сделка клиента, из карточки которой создают КП).</summary>
    [HttpGet("quotes/draft")]
    public Task<CrmQuoteDraft> Draft([FromQuery] Guid? client, CancellationToken ct, [FromQuery] Guid? deal = null) =>
        crm.QuoteDraftAsync(Ctx, client, ct, SeesCost, deal);

    [HttpGet("quotes/equipment")]
    public Task<List<CrmQuoteEquipment>> Equipment([FromQuery] Guid client, CancellationToken ct) => crm.QuoteEquipmentAsync(client, ct);

    /// <summary>История КП по единице оборудования: КП для неё (кроме отменённых) и привязанные к ней позиции.</summary>
    [HttpGet("quotes/equipment/{id:guid}")]
    public Task<CrmEquipmentQuotes> EquipmentQuotes(Guid id, CancellationToken ct) => crm.EquipmentQuotesAsync(id, ct);

    /// <summary>Карточка клиента для КП: юр. название, ИНН, город, статус, оборудование, последнее КП.</summary>
    [HttpGet("quotes/client/{id:guid}")]
    public Task<CrmQuoteClient> Client(Guid id, CancellationToken ct) => crm.QuoteClientAsync(id, ct);

    /// <summary>Подсказки «Условий»: оплата, срок и условия поставки, гарантия.</summary>
    [HttpGet("quotes/terms")]
    public Task<CrmQuoteTerms> Terms(CancellationToken ct) => crm.QuoteTermsAsync(ct);

    /// <summary>Позиции для строки «под заказ»: модели оборудования, детали каталога, товары склада.</summary>
    [HttpGet("quotes/catalog")]
    public Task<List<CrmQuoteCatalogItem>> Catalog([FromQuery] string? q, CancellationToken ct) => crm.QuoteCatalogAsync(q, SeesCost, ct);

    /// <summary>Товары склада для строки «со склада»: остаток и (с crm.cost) закупка; ids — остатки позиций сохранённого КП.</summary>
    [HttpGet("quotes/stock")]
    public Task<List<CrmStockItem>> Stock([FromQuery] string? q, [FromQuery] Guid[]? ids, CancellationToken ct) => crm.QuoteStockAsync(q, SeesCost, ct, ids);

    /// <summary>
    /// Курсы ЦБ Узбекистана (cbu.uz) EUR и USD на дату КП: на выходные и праздники — последний установленный, дата курса — в ответе. ЦБ не
    /// ответил ни по одной валюте за 10 секунд — 409 с подсказкой ввести курс вручную.
    /// </summary>
    [HttpGet("quotes/rates")]
    public async Task<CrmQuoteRates> Rates([FromQuery] DateOnly? date, CancellationToken ct)
    {
        var day = date ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        var client = http.CreateClient(nameof(CbuRates));
        async Task<CrmQuoteRate?> One(string currency)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                return CbuRates.Parse(await client.GetStringAsync(CbuRates.Url(currency, day), timeout.Token), currency);
            }
            catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                return null;
            }
        }

        var rates = await Task.WhenAll(One("EUR"), One("USD"));
        if (rates[0] is null && rates[1] is null)
        {
            throw new FieldConflictException("ЦБ не ответил — укажите курс вручную.");
        }

        return new CrmQuoteRates(day, rates[0], rates[1]);
    }

    /// <summary>
    /// Распознать инвойс (предложение) поставщика в PDF: позиции с ценой после скидки, суммы, оборудование, расходы — для строк «под заказ».
    /// В базе ничего не меняется: строки добавляет в КП сотрудник после проверки. Закупочные цены — только тому, кто видит себестоимость.
    /// </summary>
    [HttpPost("quotes/invoice")]
    [RequestSizeLimit(CrmService.MaxInvoiceBytes + 1024 * 1024)]
    public async Task<CrmQuoteInvoice> Invoice(IFormFile? file, [FromServices] IPdfWordReader pdf, CancellationToken ct)
    {
        if (!SeesCost)
        {
            throw new FieldForbiddenException("Распознать инвойс может тот, кто видит себестоимость в КП.");
        }

        if (file is not { Length: > 0 })
        {
            throw new FieldValidationException("Выберите PDF инвойса поставщика.");
        }

        if (file.Length > CrmService.MaxInvoiceBytes)
        {
            throw new FieldValidationException($"Файл больше {CrmService.MaxInvoiceBytes / 1024 / 1024} МБ.");
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        return await crm.QuoteInvoiceAsync(pdf.Read(buffer.ToArray(), CrmService.MaxInvoicePages), ct);
    }

    [HttpGet("quotes/{id:guid}")]
    public Task<CrmQuoteView> Get(Guid id, CancellationToken ct) => crm.GetQuoteAsync(Ctx, id, ct, SeesCost);

    [HttpPost("quotes")]
    public async Task<IActionResult> Create(CrmQuoteInput input, CancellationToken ct) =>
        Ok(new { id = await crm.CreateQuoteAsync(Ctx, input, ct, SeesCost) });

    /// <summary>Правка: черновик — свободно (и автосохранение), выставленное — с причиной (в журнал исправлений).</summary>
    [HttpPut("quotes/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, CrmQuoteInput input, CancellationToken ct)
    {
        await crm.UpdateQuoteAsync(Ctx, id, input, ct, SeesCost);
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

    /// <summary>Привязать КП к сделке его клиента, перенести в другую или отвязать (dealId = null); в журнале КП.</summary>
    [HttpPut("quotes/{id:guid}/deal")]
    public async Task<IActionResult> Deal(Guid id, CrmQuoteDealInput input, CancellationToken ct)
    {
        await crm.LinkQuoteDealAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>КП по сделке: привязанные КП, их события для истории сделки и КП клиента, которые можно привязать.</summary>
    [HttpGet("deals/{id:guid}/quotes")]
    public Task<CrmDealQuotes> DealQuotes(Guid id, CancellationToken ct) => crm.DealQuotesAsync(Ctx, id, ct);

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
