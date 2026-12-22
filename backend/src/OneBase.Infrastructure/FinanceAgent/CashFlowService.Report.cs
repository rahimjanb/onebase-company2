using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Domain.Crm;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

// Отчёт ДДС по месяцам: факт — подтверждённые операции; обязательства — остатки плановых платежей (и, для всех юрлиц и права «Финансы»,
// долги клиентов по отгрузкам и графики кредитов); прогноз — графики оплат сделок CRM. План — только с текущего месяца, просроченное — в текущий.
public sealed partial class CashFlowService
{
    public const int MaxReportMonths = 24;

    public async Task<CashFlowReport> ReportAsync(Guid userId, Guid? legalEntityId, DateOnly? from, int months, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        if (months is < 1 or > MaxReportMonths)
        {
            throw new FieldValidationException($"Отчёт — от 1 до {MaxReportMonths} месяцев.");
        }

        var scope = Scope(actor, legalEntityId);
        var today = Today;
        var start = from is { } f ? new DateOnly(f.Year, f.Month, 1) : new DateOnly(today.Year, 1, 1);
        var end = start.AddMonths(months).AddDays(-1);
        int MonthOf(DateOnly d) => (d.Year - start.Year) * 12 + d.Month - start.Month;
        var current = MonthOf(today);

        var items = await db.CashFlowItems.AsNoTracking().Where(i => i.LegalEntityId == null || scope.Contains(i.LegalEntityId.Value))
            .Select(i => new CashFlowReportItem(i.Id, i.Name, i.Section, i.Kind, i.SortOrder, i.Active)).ToListAsync(ct);
        var facts = await db.CashFlowOperations.AsNoTracking()
            .Where(o => scope.Contains(o.LegalEntityId) && o.DeletedAt == null && o.Status == CashFlowOperationStatus.Confirmed && o.Date >= start && o.Date <= end)
            .GroupBy(o => new { o.Date.Year, o.Date.Month, o.ItemId, o.Direction })
            .Select(g => new
            {
                g.Key.Year, g.Key.Month, g.Key.ItemId, g.Key.Direction, Uzs = g.Sum(o => o.AmountUzs ?? 0), Count = g.Count(), Missing = g.Count(o => o.AmountUzs == null),
            })
            .ToListAsync(ct);
        var factCells = facts.Select(x => new CashFlowFactCell(MonthOf(new DateOnly(x.Year, x.Month, 1)), x.ItemId, x.Direction, x.Uzs, x.Count)).ToList();

        var withCalendar = legalEntityId is null && actor.CanReadFinance;
        var plan = new List<CashFlowPlanCell>();
        var missingRates = new SortedSet<string>();
        if (current < months)
        {
            var rates = await RatesAsync([], today, today, ct);
            var itemIds = items.Select(i => i.Id).ToHashSet();

            void Add(DateOnly date, Guid? item, string source, CashFlowLayer layer, FinanceFlow flow, decimal amount, string currency, decimal? fallbackRate = null)
            {
                var m = Math.Max(MonthOf(date), current);
                if (m < 0 || m >= months || amount <= 0)
                {
                    return;
                }

                var uzs = rates.Plan(amount, currency) ?? (fallbackRate is > 0 and var r ? Math.Round(amount * r, 2) : null);
                if (uzs is null)
                {
                    missingRates.Add(currency);
                    return;
                }

                plan.Add(new CashFlowPlanCell(m, item, source, layer, flow == FinanceFlow.In ? CashFlowDirection.In : CashFlowDirection.Out, uzs.Value));
            }

            var planned = await db.FinancePlannedPayments.AsNoTracking()
                .Where(p => p.PaidOn == null && p.MatchedAmount < p.Amount && p.Date <= end
                            && ((p.LegalEntityId != null && scope.Contains(p.LegalEntityId.Value)) || (withCalendar && p.LegalEntityId == null)))
                .Select(p => new { p.Date, p.Flow, p.Amount, p.MatchedAmount, p.Currency, p.CashFlowItemId }).ToListAsync(ct);
            foreach (var p in planned)
            {
                Add(p.Date, p.CashFlowItemId is { } i && itemIds.Contains(i) ? i : null, "planned", CashFlowLayer.Committed, p.Flow, p.Amount - p.MatchedAmount, p.Currency);
            }

            if (withCalendar)
            {
                // Долги клиентов по журналу продаж — тот же расчёт, что в платёжном календаре.
                var sales = await db.CrmSales.AsNoTracking().Select(x => new CrmLedgerSale(x.Id, x.ClientId, x.DirectionId, x.Date, x.DueDate, x.Amount)).ToListAsync(ct);
                var receipts = await db.CrmReceipts.AsNoTracking().Select(x => new CrmLedgerReceipt(x.ClientId, x.DirectionId, x.Date, x.Amount, x.CreatedAt)).ToListAsync(ct);
                foreach (var (sale, remaining) in CrmLedger.Build(sales, receipts).Open().Where(x => x.Remaining > 0 && x.Sale.DueDate <= end))
                {
                    Add(sale.DueDate, null, "sales", CashFlowLayer.Committed, FinanceFlow.In, remaining, "UZS");
                }

                var loans = await db.FinanceLoanPayments.AsNoTracking().Where(p => p.PaidOn == null && p.DueDate <= end)
                    .Select(p => new { p.DueDate, p.Principal, p.Interest, p.Loan!.Kind, p.Loan.Currency }).ToListAsync(ct);
                foreach (var p in loans)
                {
                    var given = p.Kind == FinanceLoanKind.LoanGiven;
                    Add(p.DueDate, null, given ? "loans_given" : "loans", CashFlowLayer.Committed, given ? FinanceFlow.In : FinanceFlow.Out, p.Principal + p.Interest, p.Currency);
                }

                var deals = await db.CrmDealPayments.AsNoTracking().Where(p => p.PaidOn == null && p.DueDate <= end && p.Deal!.Stage != CrmDealStage.Lost)
                    .Select(p => new { p.DueDate, p.Amount, p.Deal!.Currency, p.Deal.ExchangeRate }).ToListAsync(ct);
                foreach (var p in deals)
                {
                    Add(p.DueDate, null, "deals", CashFlowLayer.Forecast, FinanceFlow.In, p.Amount, p.Currency, p.ExchangeRate);
                }
            }
        }

        var (sections, netActual, netCommitted, netForecast) = CashFlowReportBuilder.Build(months, items, factCells, plan);

        var accounts = await db.FinanceBankAccounts.AsNoTracking().Where(a => scope.Contains(a.LegalEntityId) && a.Active).OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .Select(a => new { Account = a, Entity = a.LegalEntity!.Name }).ToListAsync(ct);
        var asOf = end < today ? end : today;
        var balances = await BalancesAsync(accounts.Select(a => a.Account).ToList(), asOf, ct);

        var warnings = new List<string>();
        // Без суммы в сумах: перемещения (технический раздел) на чистый поток не влияют — отдельным, более мягким предупреждением.
        var technical = items.Where(i => i.Section == CashFlowSection.Technical).Select(i => i.Id).ToHashSet();
        var missingTransfers = facts.Where(x => x.ItemId is { } id && technical.Contains(id)).Sum(x => x.Missing);
        var missing = facts.Sum(x => x.Missing) - missingTransfers;
        if (missing > 0)
        {
            warnings.Add($"{missing} подтверждённых операций без суммы в сумах (нет курса) — в отчёт не вошли: задайте курс плана или сумму в сумах.");
        }

        if (missingTransfers > 0)
        {
            warnings.Add($"{missingTransfers} перемещений между своими счетами без суммы в сумах (нет курса) — на чистый поток не влияют, но не видны в разделе перемещений.");
        }

        var pending = await db.CashFlowOperations.AsNoTracking()
            .CountAsync(o => scope.Contains(o.LegalEntityId) && o.DeletedAt == null && o.Status == CashFlowOperationStatus.Pending && o.Date >= start && o.Date <= end, ct);
        if (pending > 0)
        {
            warnings.Add($"{pending} операций ждут подтверждения — в факт не входят.");
        }

        if (missingRates.Count > 0)
        {
            warnings.Add($"Нет курса плана для {string.Join(", ", missingRates)} — эти обязательства в отчёт не вошли.");
        }

        if (withCalendar && current < months)
        {
            warnings.Add("Сделки CRM, долги клиентов и графики кредитов с оплатами автоматически не сверяются: отмечайте оплату в сделке, журнале продаж и графике.");
        }

        var labels = Enumerable.Range(0, months).Select(i => start.AddMonths(i).ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToList();
        return new CashFlowReport(labels, current >= 0 && current < months ? current : -1, legalEntityId, sections, netActual, netCommitted, netForecast,
            accounts.Select(a => new CashFlowAccountBalance(a.Account.Id, a.Account.Name, a.Entity, a.Account.Currency, balances.GetValueOrDefault(a.Account.Id), asOf,
                a.Account.OpeningBalance is null)).ToList(),
            warnings, withCalendar);
    }
}
