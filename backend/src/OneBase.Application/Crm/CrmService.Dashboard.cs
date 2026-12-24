using Microsoft.EntityFrameworkCore;
using OneBase.Application.Reports;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

public sealed partial class CrmService
{
    /// <summary>
    /// Сводка CRM за год: клиенты по статусам; воронка открытых сделок (сумма и взвешенная по вероятности — по валютам); выигранные за год
    /// (месяц выручки — указанный, иначе месяц договора) и комиссия продавца по прямым договорам; проигранные и их причины; выручка по месяцам; менеджеры;
    /// мои шаги, гарантии, которые кончаются, платежи клиентов к сроку и дебиторка по журналу продаж.
    /// </summary>
    public async Task<CrmDashboard> DashboardAsync(CrmContext ctx, int? year, CancellationToken ct)
    {
        var today = Today;
        var y = year is >= 2000 and <= 2100 ? year.Value : today.Year;
        var clients = await db.CrmClients.AsNoTracking().Where(c => c.ArchivedAt == null).Select(c => new { c.Status, c.ManagerId }).ToListAsync(ct);
        var deals = await db.CrmDeals.AsNoTracking().Select(d => new
        {
            d.Id, d.Stage, d.Amount, d.Currency, d.Probability, d.Scheme, d.CommissionPercent, d.ManagerId, d.ContractDate, d.RevenueMonth, d.ClosedOn, d.CreatedAt,
            Direction = d.Direction == null ? null : d.Direction.Name,
            LossReason = d.LossReason == null ? null : d.LossReason.Name,
        }).ToListAsync(ct);

        DateOnly? Month(DateOnly? revenue, DateOnly? contract) => revenue ?? (contract is { } c ? new DateOnly(c.Year, c.Month, 1) : null);
        var open = deals.Where(d => CrmStages.IsOpen(d.Stage)).ToList();
        var won = deals.Where(d => CrmStages.IsWon(d.Stage) && Month(d.RevenueMonth, d.ContractDate)?.Year == y).ToList();
        var lost = deals.Where(d => d.Stage == CrmDealStage.Lost && d.ClosedOn?.Year == y).ToList();

        static List<CrmMoney> Sum<T>(IEnumerable<T> items, Func<T, string> currency, Func<T, decimal> amount) =>
            items.GroupBy(currency).Select(g => new CrmMoney(g.Key, Math.Round(g.Sum(amount), 2))).OrderBy(m => Array.IndexOf(Currencies, m.Currency)).ToList();

        var stages = CrmStages.Open.Select(stage =>
        {
            var at = open.Where(d => d.Stage == stage).ToList();
            return new CrmStageSum(stage.ToString(), at.Count, Sum(at, d => d.Currency, d => d.Amount), Sum(at, d => d.Currency, d => d.Amount * d.Probability / 100m));
        }).ToList();
        var revenue = won.GroupBy(d => Month(d.RevenueMonth, d.ContractDate)!.Value).OrderBy(g => g.Key)
            .Select(g => new CrmMonthSum(g.Key, g.Count(), Sum(g, d => d.Currency, d => d.Amount))).ToList();

        var since = today.AddDays(-30);
        var activity = await db.CrmActivities.AsNoTracking().Where(a => a.Date >= since || (a.NextStep != null && a.NextStepDoneAt == null))
            .Select(a => new { a.AuthorId, a.Date, Pending = a.NextStep != null && a.NextStepDoneAt == null, a.NextStepDue }).ToListAsync(ct);
        var managerIds = clients.Select(c => c.ManagerId).Concat(deals.Select(d => d.ManagerId)).Distinct().ToList();
        var userIds = managerIds.OfType<Guid>().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var managers = managerIds
            .Select(id => new CrmManagerStat(
                id is { } m && names.TryGetValue(m, out var name) ? new CrmRef(m, name) : null,
                clients.Count(c => c.ManagerId == id),
                open.Count(d => d.ManagerId == id),
                won.Count(d => d.ManagerId == id),
                Sum(won.Where(d => d.ManagerId == id), d => d.Currency, d => d.Amount),
                activity.Count(a => a.AuthorId == id && a.Date >= since),
                activity.Count(a => a.AuthorId == id && a.Pending && a.NextStepDue < today)))
            .OrderByDescending(m => m.WonDeals).ThenByDescending(m => m.OpenDeals).ThenBy(m => m.Manager?.Name ?? "￿")
            .ToList();

        var mine = activity.Where(a => a.AuthorId == ctx.UserId && a.Pending).ToList();
        var week = today.AddDays(7);
        var mySteps = await ActivityRowsAsync(ctx,
            db.CrmActivities.Where(a => a.AuthorId == ctx.UserId && a.NextStep != null && a.NextStepDoneAt == null && a.NextStepDue <= week)
                .OrderBy(a => a.NextStepDue).Take(20), ct);
        var soon = today.AddDays(ExpiringDays);
        var warranty = await EquipmentRowsAsync(
            db.CrmEquipment.Where(e => e.InUse && e.WarrantyUntil >= today && e.WarrantyUntil <= soon).OrderBy(e => e.WarrantyUntil).Take(20), ct);
        var horizon = today.AddDays(30);
        var payments = (await db.CrmDealPayments.AsNoTracking()
                .Where(p => p.PaidOn == null && p.DueDate <= horizon && p.Deal!.Stage != CrmDealStage.Lost)
                .OrderBy(p => p.DueDate).Take(30)
                .Select(p => new { p.DealId, p.Deal!.Title, p.Deal.ClientId, Client = p.Deal.Client!.Name, p.DueDate, p.Amount, p.Deal.Currency })
                .ToListAsync(ct))
            .Select(p => new CrmPaymentDue(p.DealId, p.Title, new CrmRef(p.ClientId, p.Client), p.DueDate, p.Amount, p.Currency, p.DueDate < today)).ToList();

        return new CrmDashboard(
            y,
            clients.Count,
            Enum.GetValues<CrmClientStatus>().Select(s => new CrmCount(s.ToString(), clients.Count(c => c.Status == s))).ToList(),
            open.Count,
            Sum(open, d => d.Currency, d => d.Amount),
            Sum(open, d => d.Currency, d => d.Amount * d.Probability / 100m),
            won.Count,
            Sum(won, d => d.Currency, d => d.Amount),
            Sum(won.Where(d => d.Scheme == CrmDealScheme.Direct && d.CommissionPercent is not null), d => d.Currency, d => d.Amount * d.CommissionPercent!.Value / 100m),
            lost.Count,
            stages,
            revenue,
            lost.GroupBy(d => d.LossReason ?? "").Select(g => new CrmCount(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList(),
            won.GroupBy(d => d.Direction ?? "").Select(g => new CrmCount(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList(),
            managers,
            mine.Count(a => a.NextStepDue < today),
            mine.Count(a => a.NextStepDue == today),
            mySteps,
            warranty,
            payments,
            await ReceivablesAsync(ctx, ct),
            DashboardYears(deals.Select(d => (DateOnly?)DateOnly.FromDateTime(d.CreatedAt.ToOffset(TimeSpan.FromHours(5)).DateTime))
                .Concat(deals.Select(d => Month(d.RevenueMonth, d.ContractDate))).Concat(deals.Select(d => d.ClosedOn)), today.Year, y));
    }

    /// <summary>«Экспорт» обзора: те же цифры за год в Excel (CrmDashboardExport); должники — все, а не десять крупнейших.</summary>
    public async Task<(AiReportContent Report, int Year)> DashboardWorkbookAsync(CrmContext ctx, int? year, CancellationToken ct)
    {
        var data = await DashboardAsync(ctx, year, ct);
        var debts = await DebtsAsync(ctx, new CrmDebtSearch(), ct);
        return (CrmDashboardExport.Build(data, debts.Rows.Where(r => r.Debt > 0).ToList()), data.Year);
    }

    /// <summary>
    /// Годы для переключателя сводки: в которых есть сделки (заведены, выиграны или закрыты), текущий и выбранный — по возрастанию, не больше
    /// шести последних (выбранный — всегда).
    /// </summary>
    public static IReadOnlyList<int> DashboardYears(IEnumerable<DateOnly?> dates, int current, int selected)
    {
        var years = dates.OfType<DateOnly>().Select(d => d.Year).Where(v => v is >= 2000 and <= 2100 && v <= current).Append(current).Distinct()
            .OrderByDescending(v => v).Take(6).ToHashSet();
        years.Add(selected);
        return years.Order().ToList();
    }
}
