using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;

namespace OneBase.Application.Procurement;

/// <summary>
/// Себестоимость прихода по заказу поставщику: цена строки заказа + доля затрат заказа «в себестоимость» (таможня, пошлина, фрахт, брокер… —
/// платежи платёжного календаря, привязанные к заказу), внесённых до приёмки. Затраты в сумах (валюта × курс затраты) делятся на позиции
/// пропорционально сумме строк: на единицу — затраты × цена ÷ сумма позиций; если у всех позиций цена 0 — поровну на единицу. Затраты,
/// внесённые после приёмки, уже принятое не пересчитывают.
/// </summary>
public static class ProcurementOrderCosts
{
    /// <summary>Сумма затраты в сумах: сумы — как есть, валюта — по курсу затраты (нет курса — 0).</summary>
    public static decimal Uzs(decimal amount, string currency, decimal? rate) => currency == "UZS" ? amount : amount * (rate ?? 0);

    /// <summary>Доля затрат «в себестоимость» на единицу позиции заказа, сум (позиция заказа → добавка к цене).</summary>
    public static async Task<Dictionary<Guid, decimal>> UnitExtrasAsync(IAppDbContext db, IReadOnlyCollection<Guid> orderIds, CancellationToken ct)
    {
        if (orderIds.Count == 0)
        {
            return [];
        }

        var costs = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.PurchaseOrderId != null && orderIds.Contains(p.PurchaseOrderId.Value) && p.CostKind != null && p.InCost)
            .Select(p => new { OrderId = p.PurchaseOrderId!.Value, p.Amount, p.Currency, p.Rate }).ToListAsync(ct);
        if (costs.Count == 0)
        {
            return [];
        }

        var totals = costs.GroupBy(c => c.OrderId).ToDictionary(g => g.Key, g => g.Sum(c => Uzs(c.Amount, c.Currency, c.Rate)));
        var orders = totals.Keys.ToList();
        var items = await db.ProcurementPurchaseOrderItems.AsNoTracking().Where(i => orders.Contains(i.OrderId))
            .Select(i => new { i.Id, i.OrderId, i.Quantity, i.UnitPrice }).ToListAsync(ct);
        var result = new Dictionary<Guid, decimal>();
        foreach (var order in items.GroupBy(i => i.OrderId))
        {
            foreach (var (id, extra) in Allocate(order.Select(i => (i.Id, i.Quantity, i.UnitPrice)).ToList(), totals[order.Key]))
            {
                result[id] = extra;
            }
        }

        return result;
    }

    /// <summary>Затраты заказа на единицу каждой позиции: пропорционально цене (затраты × цена ÷ сумма позиций); у всех цена 0 — поровну на единицу.</summary>
    public static Dictionary<Guid, decimal> Allocate(IReadOnlyList<(Guid Id, decimal Quantity, decimal UnitPrice)> lines, decimal total)
    {
        var value = lines.Sum(i => i.Quantity * i.UnitPrice);
        var quantity = lines.Sum(i => i.Quantity);
        return lines.ToDictionary(i => i.Id, i => value > 0 ? total * i.UnitPrice / value : quantity > 0 ? total / quantity : 0);
    }
}
