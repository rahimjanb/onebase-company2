using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;

namespace OneBase.Application.Analytik.Simulation;

/// <summary>Оплаты точек за период: сумма принятых, средний срок оплаты (дней после реализации, взвешенно по сумме), первая и последняя дата загрузки.</summary>
public sealed record PaymentFacts(decimal Total, decimal? LagDays, DateOnly? First, DateOnly? Last);

/// <summary>
/// Чтение исходных данных симулятора, которых нет в готовых сервисах разделов: скидки и торговые представители по филиалам, срок оплаты
/// точек. Только читает.
/// </summary>
public sealed class SimulationSources(IAppDbContext db)
{
    /// <summary>Скидки по товарам за период: Σ скидки и Σ цены нетто по строкам проданных заказов (по дате реализации), только филиалы области.</summary>
    public async Task<IReadOnlyDictionary<long, (decimal Discount, decimal Net)>> DiscountsAsync(DateOnly from, DateOnly to, IReadOnlyCollection<long>? branches,
        IReadOnlyCollection<string> soldStatuses, CancellationToken ct)
    {
        var orders = db.LinkoOrders.AsNoTracking()
            .Where(o => o.AcceptedDate >= from && o.AcceptedDate <= to && soldStatuses.Contains(o.Status));
        if (branches is not null)
        {
            orders = orders.Where(o => o.BranchId != null && branches.Contains(o.BranchId.Value));
        }

        var rows = await db.LinkoOrderLines.AsNoTracking()
            .Join(orders, l => l.OrderId, o => o.Id, (l, o) => l)
            .Where(l => l.ProductId != null)
            .GroupBy(l => l.ProductId!.Value)
            .Select(g => new { ProductId = g.Key, Discount = g.Sum(l => l.TotalDiscount ?? 0), Net = g.Sum(l => l.TotalPrice) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.ProductId, r => (r.Discount, r.Net));
    }

    /// <summary>Торговые представители с продажами за период по филиалам Linko и последний день продаж в периоде.</summary>
    public async Task<(IReadOnlyDictionary<long, int> Agents, DateOnly? Through)> AgentsAsync(DateOnly from, DateOnly to, IReadOnlyCollection<string> soldStatuses,
        CancellationToken ct)
    {
        var orders = db.LinkoOrders.AsNoTracking()
            .Where(o => o.AcceptedDate >= from && o.AcceptedDate <= to && soldStatuses.Contains(o.Status) && o.BranchId != null);
        var agents = await orders.Where(o => o.AgentId != null).GroupBy(o => o.BranchId!.Value)
            .Select(g => new { Branch = g.Key, Agents = g.Select(o => o.AgentId).Distinct().Count() })
            .ToListAsync(ct);
        var through = await orders.MaxAsync(o => o.AcceptedDate, ct);
        return (agents.ToDictionary(a => a.Branch, a => a.Agents), through);
    }

    /// <summary>
    /// Принятые оплаты точек за период и средний срок оплаты: по оплатам с заказом — дней от реализации заказа до оплаты (0–180), взвешенно по
    /// сумме.
    /// </summary>
    public async Task<PaymentFacts> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var payments = db.LinkoPayments.AsNoTracking().Where(p => !p.IsDelete && p.Status == "accepted" && p.CreatedDate != null);
        var total = await payments.Where(p => p.CreatedDate >= from && p.CreatedDate <= to).SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
        var first = await payments.MinAsync(p => p.CreatedDate, ct);
        var last = await payments.MaxAsync(p => p.CreatedDate, ct);
        var linked = await payments.Where(p => p.CreatedDate >= from && p.CreatedDate <= to && p.OrderId != null && p.Amount > 0)
            .Join(db.LinkoOrders.AsNoTracking().Where(o => o.AcceptedDate != null), p => p.OrderId, o => o.Id,
                (p, o) => new { p.Amount, Paid = p.CreatedDate!.Value, Sold = o.AcceptedDate!.Value })
            .ToListAsync(ct);
        var valid = linked.Select(x => (x.Amount, Days: x.Paid.DayNumber - x.Sold.DayNumber)).Where(x => x.Days is >= 0 and <= 180).ToList();
        var weight = valid.Sum(x => x.Amount);
        return new PaymentFacts(total, weight > 0 ? Math.Round(valid.Sum(x => x.Amount * x.Days) / weight, 2) : null, first, last);
    }
}
