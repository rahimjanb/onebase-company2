using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Procurement.Process;
using OneBase.Application.Workflow;

namespace OneBase.Api.Controllers;

/// <summary>
/// Заявки по типам закупки и их процессы: создание и запуск (закрепляется версия процесса и условия), ход процесса, действия по этапу
/// (выполнить, ответить, согласовать, отказать, вернуть, вернуть на этап, пропустить), исполнители (сменить, передать, добавить, работа
/// отключённых), отмена, «Мои этапы». Права — по правам из токена и назначениям на этапы, никогда по параметрам запроса.
/// </summary>
[ApiController]
[Authorize]
[FieldErrors]
[Route("api/procurement/process")]
public sealed class ProcurementProcessController(ProcurementRequestService requests, ProcurementProcessService process, ProcurementPaymentService payments)
    : ControllerBase
{
    private Task<ProcurementContext> ContextAsync(CancellationToken ct) =>
        requests.ContextAsync(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet(), ct);

    [HttpPost("requests")]
    public async Task<IActionResult> Create(ProcurementRequestInput input, CancellationToken ct) =>
        Ok(new { id = await process.CreateAsync(await ContextAsync(ct), input, ct) });

    [HttpPost("requests/{id:guid}/start")]
    public async Task<IActionResult> Start(Guid id, CancellationToken ct)
    {
        await process.StartAsync(await ContextAsync(ct), id, ct);
        return NoContent();
    }

    [HttpGet("requests/{id:guid}")]
    public async Task<ProcurementProcessView> Get(Guid id, CancellationToken ct) => await process.GetAsync(await ContextAsync(ct), id, ct);

    // ---------- Платежи заявки и финансы закупок ----------

    [HttpGet("requests/{id:guid}/payments")]
    public async Task<ProcurementPaymentsView> Payments(Guid id, CancellationToken ct) => await payments.GetAsync(await ContextAsync(ct), id, ct);

    [HttpPut("requests/{id:guid}/sale")]
    public async Task<IActionResult> Sale(Guid id, ProcurementSaleInput input, CancellationToken ct)
    {
        await payments.SetSaleAsync(await ContextAsync(ct), id, input, ct);
        return NoContent();
    }

    [HttpPut("requests/{id:guid}/terms/{party}")]
    public async Task<IActionResult> DealTerms(Guid id, string party, ProcurementDealTermsInput input, CancellationToken ct)
    {
        await payments.SetTermsAsync(await ContextAsync(ct), id, party, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/payments/schedule/{party}")]
    public async Task<IActionResult> Schedule(Guid id, string party, CancellationToken ct) =>
        Ok(new { text = await payments.ScheduleAsync(await ContextAsync(ct), id, party, ct) });

    [HttpPost("requests/{id:guid}/payments/{paymentId:guid}/mark")]
    public async Task<IActionResult> MarkPaid(Guid id, Guid paymentId, ProcurementPaymentMarkInput input, CancellationToken ct)
    {
        await payments.MarkAsync(await ContextAsync(ct), id, paymentId, input, ct);
        return NoContent();
    }

    [HttpGet("finance")]
    public async Task<ProcurementFinanceView> Finance([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? typeId, [FromQuery] Guid? clientId,
        [FromQuery] Guid? supplierId, [FromQuery] bool overdue, CancellationToken ct) =>
        await payments.FinanceAsync(await ContextAsync(ct), new ProcurementFinanceFilter(from, to, typeId, clientId, supplierId, overdue), ct);

    [HttpPost("requests/{id:guid}/steps/{stepId:guid}/complete")]
    public async Task<IActionResult> Complete(Guid id, Guid stepId, WorkflowCompleteInput input, CancellationToken ct)
    {
        await process.CompleteAsync(await ContextAsync(ct), id, stepId, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/steps/{stepId:guid}/decide")]
    public async Task<IActionResult> Decide(Guid id, Guid stepId, WorkflowDecisionInput input, CancellationToken ct)
    {
        await process.DecideAsync(await ContextAsync(ct), id, stepId, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/steps/{stepId:guid}/return")]
    public async Task<IActionResult> Return(Guid id, Guid stepId, WorkflowReturnInput input, CancellationToken ct)
    {
        await process.ReturnAsync(await ContextAsync(ct), id, stepId, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/steps/{stepId:guid}/skip")]
    public async Task<IActionResult> Skip(Guid id, Guid stepId, WorkflowSkipInput input, CancellationToken ct)
    {
        await process.SkipAsync(await ContextAsync(ct), id, stepId, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/steps/{stepId:guid}/assignees")]
    public async Task<IActionResult> AddAssignee(Guid id, Guid stepId, WorkflowAddAssigneeInput input, CancellationToken ct)
    {
        await process.AddAssigneeAsync(await ContextAsync(ct), id, stepId, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/assignments/{assignmentId:guid}/reassign")]
    public async Task<IActionResult> Reassign(Guid id, Guid assignmentId, WorkflowReassignInput input, CancellationToken ct)
    {
        await process.ReassignAsync(await ContextAsync(ct), id, assignmentId, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, WorkflowCancelInput input, CancellationToken ct)
    {
        await process.CancelAsync(await ContextAsync(ct), id, input, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/resume")]
    public async Task<IActionResult> Resume(Guid id, CancellationToken ct)
    {
        await process.ResumeAsync(await ContextAsync(ct), id, ct);
        return NoContent();
    }

    [HttpPost("requests/{id:guid}/check")]
    public async Task<IActionResult> Check(Guid id, CancellationToken ct)
    {
        await process.CheckAsync(await ContextAsync(ct), id, ct);
        return NoContent();
    }

    [HttpPut("requests/{id:guid}/supplier")]
    public async Task<IActionResult> Supplier(Guid id, ProcurementProcessSupplierInput input, CancellationToken ct)
    {
        await process.SetSupplierAsync(await ContextAsync(ct), id, input, ct);
        return NoContent();
    }

    [HttpGet("types")]
    public async Task<List<ProcurementTypeOption>> Types(CancellationToken ct) => await process.TypesAsync(await ContextAsync(ct), ct);

    [HttpGet("filters")]
    public async Task<ProcurementProcessFilters> Filters(CancellationToken ct) => await process.FiltersAsync(await ContextAsync(ct), ct);

    [HttpGet("lookup/clients")]
    public async Task<List<ProcurementLookup>> Clients([FromQuery] string? q, CancellationToken ct) => await process.ClientsAsync(await ContextAsync(ct), q, ct);

    [HttpGet("lookup/clients/{clientId:guid}/equipment")]
    public async Task<List<ProcurementLookup>> Equipment(Guid clientId, CancellationToken ct) => await process.EquipmentAsync(await ContextAsync(ct), clientId, ct);

    [HttpGet("lookup/suppliers")]
    public async Task<List<ProcurementLookup>> Suppliers([FromQuery] string? q, CancellationToken ct) => await process.SuppliersAsync(await ContextAsync(ct), q, ct);

    [HttpGet("lookup/users")]
    public async Task<List<ProcurementLookup>> Users([FromQuery] string? q, CancellationToken ct) => await process.UsersAsync(await ContextAsync(ct), q, ct);

    [HttpGet("my-steps")]
    public async Task<List<WorkflowMyStep>> MySteps(CancellationToken ct) => await process.MyStepsAsync(await ContextAsync(ct), ct);

    [HttpGet("assignment-problems")]
    public async Task<IActionResult> AssignmentProblems(CancellationToken ct)
    {
        var (inactive, unassigned) = await process.AssignmentProblemsAsync(await ContextAsync(ct), ct);
        return Ok(new { inactive, unassigned });
    }

    [HttpPost("reassign-user")]
    public async Task<IActionResult> ReassignUser(WorkflowReassignUserInput input, CancellationToken ct) =>
        Ok(new { moved = await process.ReassignUserAsync(await ContextAsync(ct), input, ct) });
}
