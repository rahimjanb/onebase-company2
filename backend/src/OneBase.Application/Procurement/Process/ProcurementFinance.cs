using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Domain.Crm;

namespace OneBase.Application.Procurement.Process;

/// <summary>Предоплата клиента по запчастям сервисной заявки: решает сервис (гарантия, КП клиента и его предоплата).</summary>
public interface IProcurementServicePayment
{
    Task<(bool Paid, string Text)> PrepaidAsync(Guid ticketId, CancellationToken ct);
}

/// <summary>
/// Деньги закупок — общие правила. Платёж оплачен, только когда это подтвердили финансы: стоит дата оплаты (отметка сотрудника с правом
/// «Финансы: план» в платёжном календаре) или сумма полностью сопоставлена с подтверждёнными операциями выписки (MatchedAmount, ведёт сверка
/// AI-финансиста). Закупки оплату не отмечают.
/// </summary>
public static class ProcurementFinance
{
    public static bool Paid(FinancePlannedPayment p) => p.PaidOn is not null || p.MatchedAmount >= p.Amount;

    /// <summary>Сколько оплачено по строке: вся сумма (дата оплаты) или сопоставленная с выпиской часть.</summary>
    public static decimal PaidAmount(FinancePlannedPayment p) => p.PaidOn is not null ? p.Amount : Math.Min(p.MatchedAmount, p.Amount);

    /// <summary>Чем подтверждена оплата: bank — сверка с выпиской, mark — отметка финансов, partial — частично сверено, null — не оплачено.</summary>
    public static string? Confirmation(FinancePlannedPayment p) =>
        p.MatchedAmount >= p.Amount ? "bank" : p.PaidOn is not null ? "mark" : p.MatchedAmount > 0 ? "partial" : null;

    /// <summary>Статус строки: paid, overdue (срок прошёл), due (ожидается).</summary>
    public static string Status(FinancePlannedPayment p, DateOnly today) => Paid(p) ? "paid" : p.Date < today ? "overdue" : "due";

    /// <summary>Сумма в сумах: сум — как есть, валюта — по курсу строки, без курса — null.</summary>
    public static decimal? Uzs(decimal amount, string currency, decimal? rate) =>
        currency == "UZS" ? amount : rate is { } r ? Math.Round(amount * r, 2) : null;

    /// <summary>
    /// Просроченный долг клиента, сум: отгрузки журнала продаж CRM, не оплаченные к сроку (как в «Долгах клиентов»), плюс просроченные
    /// неоплаченные остатки платежей клиента по заявкам на закупку (валюта — по курсу строки; без курса не считается).
    /// </summary>
    public static async Task<decimal> ClientOverdueAsync(IAppDbContext db, Guid clientId, DateOnly today, CancellationToken ct)
    {
        var sales = await db.CrmSales.AsNoTracking().Where(s => s.ClientId == clientId)
            .Select(x => new CrmLedgerSale(x.Id, x.ClientId, x.DirectionId, x.Date, x.DueDate, x.Amount)).ToListAsync(ct);
        var receipts = await db.CrmReceipts.AsNoTracking().Where(r => r.ClientId == clientId)
            .Select(x => new CrmLedgerReceipt(x.ClientId, x.DirectionId, x.Date, x.Amount, x.CreatedAt)).ToListAsync(ct);
        var crm = sales.Count > 0 ? CrmLedger.Build(sales, receipts).Debt(clientId, today).Overdue : 0m;
        var requests = db.ProcurementRequests.Where(r => r.ClientId == clientId).Select(r => r.Id);
        var rows = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.ProcurementRequestId != null && requests.Contains(p.ProcurementRequestId.Value) && p.Flow == FinanceFlow.In && p.PurchaseOrderId == null
                        && p.PaidOn == null && p.MatchedAmount < p.Amount && p.Date < today)
            .Select(p => new { p.Amount, p.MatchedAmount, p.Currency, p.Rate }).ToListAsync(ct);
        var procurement = rows.Sum(p => Uzs(p.Amount - p.MatchedAmount, p.Currency, p.Rate) ?? 0);
        return crm + procurement;
    }
}
