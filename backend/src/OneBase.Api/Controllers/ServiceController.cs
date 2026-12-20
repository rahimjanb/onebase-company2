using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Сервис»: заявки клиентов по оборудованию, выезды инженеров и запчасти, плановое ТО по интервалам, загрузка инженеров. Смотреть и создавать
/// заявки — service.use; вести заявку — её инженер (service.engineer), автор или руководитель сервиса (service.manage); касса сервиса —
/// проведение оплат, возвраты (service.cash).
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

    // ---------- Полный цикл: диагноз, склад и снабжение, выдача, возврат, закрытие ----------

    /// <summary>Запчасти для выбора: карточки склада (остаток, себестоимость) и детали каталога завода; подходящие к модели заявки — выше.</summary>
    [HttpGet("parts/search")]
    public Task<List<ServicePartOption>> PartOptions([FromQuery] string? q, [FromQuery] Guid? ticket, [FromQuery] int take = 20, CancellationToken ct = default) =>
        crm.ServicePartOptionsAsync(q, ticket, take, ct);

    [HttpPut("tickets/{id:guid}/diagnosis")]
    public async Task<IActionResult> Diagnosis(Guid id, ServiceDiagnosisInput input, CancellationToken ct)
    {
        await crm.SetDiagnosisAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Передать запчасти на склад и в снабжение: резерв имеющегося, закупка недостающего. Вернёт заявку снабжения.</summary>
    [HttpPost("tickets/{id:guid}/parts/supply")]
    public async Task<IActionResult> Supply(Guid id, ServiceSupplyInput input, CancellationToken ct) =>
        Ok(new { requestId = await crm.SupplyPartsAsync(Ctx, id, input, ct) });

    [HttpPost("parts/{id:guid}/cancel")]
    public async Task<IActionResult> CancelPart(Guid id, ServicePartCancelInput input, CancellationToken ct)
    {
        await crm.CancelPartAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Гарантийная выдача запчастей из резерва заявки (WR-). Вернёт складской документ.</summary>
    [HttpPost("tickets/{id:guid}/issue")]
    public async Task<IActionResult> Issue(Guid id, ServiceIssueInput input, CancellationToken ct) =>
        Ok(new { documentId = await crm.IssuePartsAsync(Ctx, id, input, ct) });

    /// <summary>Возврат выданных запчастей на склад (RT-) от инженера или клиента. Вернёт складской документ.</summary>
    [HttpPost("tickets/{id:guid}/returns")]
    public async Task<IActionResult> Return(Guid id, ServiceReturnInput input, CancellationToken ct) =>
        Ok(new { documentId = await crm.ReturnPartsAsync(Ctx, id, input, ct) });

    /// <summary>Действующее КП платной заявки (как в CRM); 204 — КП ещё нет.</summary>
    [HttpGet("tickets/{id:guid}/quote")]
    public async Task<IActionResult> Quote(Guid id, CancellationToken ct) =>
        await crm.ServiceQuoteAsync(Ctx, id, ct) is { } quote ? Ok(quote) : NoContent();

    /// <summary>Собрать КП из платной заявки (выезды, работы, запчасти со склада и под заказ). Вернёт КП.</summary>
    [HttpPost("tickets/{id:guid}/quote")]
    public async Task<IActionResult> BuildQuote(Guid id, ServiceQuoteInput input, CancellationToken ct) =>
        Ok(new { quoteId = await crm.BuildServiceQuoteAsync(Ctx, id, input, ct) });

    /// <summary>Статус действующего КП заявки: Sent — выставлено клиенту, Accepted — согласовано, Rejected — отказ, Draft — в черновик.</summary>
    [HttpPost("tickets/{id:guid}/quote/status")]
    public async Task<IActionResult> QuoteStatus(Guid id, CrmQuoteStatusInput input, CancellationToken ct)
    {
        await crm.SetServiceQuoteStatusAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Счёт на оплату по действующему КП (номер, дата) — тот, кто ведёт заявку, или касса.</summary>
    [HttpPost("tickets/{id:guid}/quote/invoice")]
    public async Task<IActionResult> QuoteInvoice(Guid id, ServiceInvoiceInput input, CancellationToken ct)
    {
        await crm.SetQuoteInvoiceAsync(Ctx, id, input, ct);
        return NoContent();
    }

    // ---------- Оплаты и касса сервиса ----------

    /// <summary>Записать оплату: наличные у инженера (кто ведёт заявку) или проведённую кассой (наличные, безнал по счёту). Вернёт оплату.</summary>
    [HttpPost("tickets/{id:guid}/payments")]
    public async Task<IActionResult> RecordPayment(Guid id, ServicePaymentInput input, CancellationToken ct) =>
        Ok(new { id = await crm.RecordPaymentAsync(Ctx, id, input, ct) });

    /// <summary>Касса принимает наличные инженера: номер ПКО или чека — оплата клиента появляется в журнале оплат.</summary>
    [HttpPost("payments/{id:guid}/post")]
    public async Task<IActionResult> PostPayment(Guid id, ServicePaymentPostInput input, CancellationToken ct)
    {
        await crm.PostPaymentAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Отменить ошибочную оплату или возврат (причина).</summary>
    [HttpPost("payments/{id:guid}/cancel")]
    public async Task<IActionResult> CancelPayment(Guid id, ServicePaymentCancelInput input, CancellationToken ct)
    {
        await crm.CancelPaymentAsync(Ctx, id, input, ct);
        return NoContent();
    }

    /// <summary>Вернуть деньги клиенту по проведённой оплате (касса). Вернёт запись возврата.</summary>
    [HttpPost("payments/{id:guid}/refund")]
    public async Task<IActionResult> RefundPayment(Guid id, ServiceRefundInput input, CancellationToken ct) =>
        Ok(new { id = await crm.RefundPaymentAsync(Ctx, id, input, ct) });

    /// <summary>Касса сервиса: наличные у инженеров и деньги к возврату по отменённым заявкам.</summary>
    [HttpGet("cash")]
    public Task<ServiceCashDesk> CashDesk(CancellationToken ct) => crm.ServiceCashDeskAsync(Ctx, ct);

    [HttpPost("tickets/{id:guid}/repaired")]
    public async Task<IActionResult> Repaired(Guid id, ServiceResultInput input, CancellationToken ct)
    {
        await crm.MarkRepairedAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("tickets/{id:guid}/complete")]
    public async Task<IActionResult> Complete(Guid id, ServiceCloseInput input, CancellationToken ct)
    {
        await crm.CompleteTicketAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("tickets/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, ServiceCancelInput input, CancellationToken ct)
    {
        await crm.CancelTicketAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("tickets/{id:guid}/reopen")]
    public async Task<IActionResult> Reopen(Guid id, CancellationToken ct)
    {
        await crm.ReopenTicketAsync(Ctx, id, ct);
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
