using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OneBase.Api.Auth;
using OneBase.Application.Crm;
using OneBase.Application.Security;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Финансы: план»: P&L по направлениям, платёжный календарь, плановые платежи и курсы, кредиты и займы, бюджет и план-факт, наличные расходы
/// вне 1С. Смотреть — finance.read; менять — finance.plan.
/// </summary>
[ApiController]
[Authorize]
[HasPermission(Permissions.FinanceRead)]
[FieldErrors]
[Route("api/finance/plan")]
public sealed class FinancePlanController(CrmService crm) : ControllerBase
{
    private PlanContext Ctx => CrmService.PlanContextOf(User.GetUserId(), User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).ToHashSet());

    public sealed record PaidInput(bool Paid = true, DateOnly? PaidOn = null);

    [HttpGet("options")]
    public Task<PlanOptions> Options(CancellationToken ct) => crm.PlanOptionsAsync(Ctx, ct);

    [HttpPut("rates")]
    public async Task<IActionResult> SetRate(PlanRateInput input, CancellationToken ct)
    {
        await crm.SetRateAsync(Ctx, input, ct);
        return NoContent();
    }

    // ---------- Направления ----------

    [HttpGet("directions")]
    public Task<DirectionPnl> Directions([FromQuery] string? organization, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        crm.DirectionPnlAsync(organization, from, to, ct);

    [HttpGet("groups")]
    public Task<List<PlanGroupRow>> Groups(CancellationToken ct) => crm.PlanGroupsAsync(ct);

    [HttpPut("groups")]
    public async Task<IActionResult> SetGroup(PlanGroupInput input, CancellationToken ct)
    {
        await crm.SetGroupDirectionAsync(Ctx, input, ct);
        return NoContent();
    }

    // ---------- Платёжный календарь ----------

    [HttpGet("calendar")]
    public Task<PaymentCalendar> Calendar([FromQuery] DateOnly? from, [FromQuery] int weeks = 8, CancellationToken ct = default) => crm.CalendarAsync(from, weeks, ct);

    [HttpGet("payments")]
    public Task<PlannedPage> Payments(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? flow,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        crm.SearchPlannedAsync(new PlannedSearch(from, to, flow, status, page, pageSize), ct);

    [HttpPost("payments")]
    public async Task<IActionResult> CreatePayment(PlannedInput input, CancellationToken ct) => Ok(new { id = await crm.CreatePlannedAsync(Ctx, input, ct) });

    [HttpPut("payments/{id:guid}")]
    public async Task<IActionResult> UpdatePayment(Guid id, PlannedInput input, CancellationToken ct)
    {
        await crm.UpdatePlannedAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("payments/{id:guid}/paid")]
    public async Task<IActionResult> PayPayment(Guid id, PaidInput input, CancellationToken ct)
    {
        await crm.PayPlannedAsync(Ctx, id, input.Paid, input.PaidOn, ct);
        return NoContent();
    }

    [HttpDelete("payments/{id:guid}")]
    public async Task<IActionResult> DeletePayment(Guid id, [FromQuery] bool series = false, CancellationToken ct = default)
    {
        await crm.DeletePlannedAsync(Ctx, id, series, ct);
        return NoContent();
    }

    // ---------- Кредиты и займы ----------

    [HttpGet("loans")]
    public Task<LoanList> Loans(CancellationToken ct) => crm.LoansAsync(ct);

    [HttpGet("loans/{id:guid}")]
    public Task<LoanCard> Loan(Guid id, CancellationToken ct) => crm.GetLoanAsync(Ctx, id, ct);

    [HttpPost("loans")]
    public async Task<IActionResult> CreateLoan(LoanInput input, CancellationToken ct) => Ok(new { id = await crm.CreateLoanAsync(Ctx, input, ct) });

    [HttpPut("loans/{id:guid}")]
    public async Task<IActionResult> UpdateLoan(Guid id, LoanInput input, CancellationToken ct)
    {
        await crm.UpdateLoanAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("loans/{id:guid}")]
    public async Task<IActionResult> DeleteLoan(Guid id, CancellationToken ct)
    {
        await crm.DeleteLoanAsync(Ctx, id, ct);
        return NoContent();
    }

    [HttpPost("loans/{id:guid}/payments")]
    public async Task<IActionResult> AddLoanPayment(Guid id, LoanPaymentInput input, CancellationToken ct) =>
        Ok(new { id = await crm.AddLoanPaymentAsync(Ctx, id, input, ct) });

    [HttpPut("loan-payments/{id:guid}")]
    public async Task<IActionResult> UpdateLoanPayment(Guid id, LoanPaymentInput input, CancellationToken ct)
    {
        await crm.UpdateLoanPaymentAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpPost("loan-payments/{id:guid}/paid")]
    public async Task<IActionResult> PayLoanPayment(Guid id, PaidInput input, CancellationToken ct)
    {
        await crm.PayLoanPaymentAsync(Ctx, id, input.Paid, input.PaidOn, ct);
        return NoContent();
    }

    [HttpDelete("loan-payments/{id:guid}")]
    public async Task<IActionResult> DeleteLoanPayment(Guid id, CancellationToken ct)
    {
        await crm.DeleteLoanPaymentAsync(Ctx, id, ct);
        return NoContent();
    }

    // ---------- Бюджет ----------

    [HttpGet("budget")]
    public Task<BudgetView> Budget([FromQuery] int? year, [FromQuery] string? organization, CancellationToken ct) =>
        crm.BudgetAsync(Ctx, year, organization, ct);

    [HttpPut("budget")]
    public async Task<IActionResult> SaveBudget(BudgetInput input, CancellationToken ct)
    {
        await crm.SaveBudgetAsync(Ctx, input, ct);
        return NoContent();
    }

    // ---------- Наличные расходы ----------

    [HttpGet("cash")]
    public Task<CashExpensePage> Cash(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? category,
        [FromQuery] Guid? direction,
        [FromQuery] string? q,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        crm.SearchCashExpensesAsync(from, to, category, direction, q, page, pageSize, ct);

    [HttpPost("cash")]
    public async Task<IActionResult> CreateCash(CashExpenseInput input, CancellationToken ct) => Ok(new { id = await crm.CreateCashExpenseAsync(Ctx, input, ct) });

    [HttpPut("cash/{id:guid}")]
    public async Task<IActionResult> UpdateCash(Guid id, CashExpenseInput input, CancellationToken ct)
    {
        await crm.UpdateCashExpenseAsync(Ctx, id, input, ct);
        return NoContent();
    }

    [HttpDelete("cash/{id:guid}")]
    public async Task<IActionResult> DeleteCash(Guid id, CancellationToken ct)
    {
        await crm.DeleteCashExpenseAsync(Ctx, id, ct);
        return NoContent();
    }
}
