namespace OneBase.Application.Crm;

/// <summary>Отгрузка для расчёта долга: клиент, направление, дата, срок оплаты, сумма.</summary>
public sealed record CrmLedgerSale(Guid Id, Guid ClientId, Guid? DirectionId, DateOnly Date, DateOnly DueDate, decimal Amount);

/// <summary>Оплата для расчёта долга: клиент, направление (если указано), дата, сумма; Order — порядок ввода при одной дате.</summary>
public sealed record CrmLedgerReceipt(Guid ClientId, Guid? DirectionId, DateOnly Date, decimal Amount, DateTimeOffset Order);

/// <summary>Долг клиента: всего, просрочено (срок оплаты прошёл), аванс (оплачено сверх отгрузок), самый старый неоплаченный срок.</summary>
public sealed record CrmDebt(decimal Debt, decimal Overdue, decimal Advance, DateOnly? OldestDue)
{
    public static readonly CrmDebt None = new(0, 0, 0, null);
}

/// <summary>
/// Расчёты с клиентами по журналу продаж. Оплаты клиента идут по дате и гасят его отгрузки по порядку сроков оплаты (раньше срок — раньше
/// гасится); оплата с направлением гасит сначала отгрузки этого направления, остаток — остальные. Что осталось от оплат после всех
/// отгрузок — аванс клиента. Возврат денег клиенту (отрицательная оплата) сначала уменьшает аванс, остаток снова открывает долг по
/// отгрузкам — с самых поздних по сроку. Отгрузка оплачена не полностью и срок прошёл — долг просрочен. Сколько оплачено по каждой
/// отгрузке, не хранится: оплату можно исправить задним числом, и всё пересчитается.
/// </summary>
public sealed class CrmLedger
{
    private readonly Dictionary<Guid, decimal> paid = [];
    private readonly Dictionary<Guid, decimal> advance = [];
    private readonly Dictionary<Guid, CrmLedgerSale> sales = [];
    private Dictionary<Guid, List<CrmLedgerSale>> byClient = [];

    public static CrmLedger Build(IEnumerable<CrmLedgerSale> sales, IEnumerable<CrmLedgerReceipt> receipts)
    {
        var ledger = new CrmLedger();
        var byClient = ledger.byClient = sales.GroupBy(s => s.ClientId)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.DueDate).ThenBy(s => s.Date).ThenBy(s => s.Id).ToList());
        foreach (var sale in byClient.Values.SelectMany(x => x))
        {
            ledger.sales[sale.Id] = sale;
            ledger.paid[sale.Id] = 0;
        }

        foreach (var receipt in receipts.OrderBy(r => r.Date).ThenBy(r => r.Order))
        {
            if (receipt.Amount < 0)
            {
                ledger.Refund(receipt.ClientId, -receipt.Amount);
                continue;
            }

            var left = receipt.Amount;
            if (byClient.TryGetValue(receipt.ClientId, out var open))
            {
                if (receipt.DirectionId is { } direction)
                {
                    left = ledger.Apply(open.Where(s => s.DirectionId == direction), left);
                }

                left = ledger.Apply(open, left);
            }

            if (left > 0)
            {
                ledger.advance[receipt.ClientId] = ledger.advance.GetValueOrDefault(receipt.ClientId) + left;
            }
        }

        return ledger;
    }

    /// <summary>Возврат денег: из аванса клиента, остаток — снимается с оплаченного по отгрузкам, начиная с самых поздних по сроку.</summary>
    private void Refund(Guid clientId, decimal amount)
    {
        var fromAdvance = Math.Min(amount, advance.GetValueOrDefault(clientId));
        if (fromAdvance > 0)
        {
            advance[clientId] -= fromAdvance;
            amount -= fromAdvance;
        }

        foreach (var sale in Enumerable.Reverse(byClient.GetValueOrDefault(clientId, [])))
        {
            if (amount <= 0)
            {
                break;
            }

            var take = Math.Min(amount, paid[sale.Id]);
            paid[sale.Id] -= take;
            amount -= take;
        }
    }

    private decimal Apply(IEnumerable<CrmLedgerSale> open, decimal left)
    {
        foreach (var sale in open)
        {
            if (left <= 0)
            {
                break;
            }

            var take = Math.Min(left, sale.Amount - paid[sale.Id]);
            if (take > 0)
            {
                paid[sale.Id] += take;
                left -= take;
            }
        }

        return left;
    }

    /// <summary>Оплачено по отгрузке.</summary>
    public decimal Paid(Guid saleId) => paid.GetValueOrDefault(saleId);

    /// <summary>Не оплачено по отгрузке.</summary>
    public decimal Remaining(Guid saleId) => sales.TryGetValue(saleId, out var sale) ? sale.Amount - paid[saleId] : 0;

    /// <summary>Не оплачено и срок прошёл.</summary>
    public bool IsOverdue(Guid saleId, DateOnly today) => sales.TryGetValue(saleId, out var sale) && sale.DueDate < today && Remaining(saleId) > 0;

    /// <summary>Аванс клиента: оплачено сверх всех его отгрузок.</summary>
    public decimal Advance(Guid clientId) => advance.GetValueOrDefault(clientId);

    /// <summary>Неоплаченные отгрузки клиента с остатком; direction — только этого направления.</summary>
    public IEnumerable<(CrmLedgerSale Sale, decimal Remaining)> Open(Guid clientId, Guid? direction = null) =>
        byClient.GetValueOrDefault(clientId, []).Where(s => direction is null || s.DirectionId == direction).Select(s => (s, Remaining(s.Id))).Where(x => x.Item2 > 0);

    /// <summary>Долг клиента на сегодня; direction — только по отгрузкам направления (аванс тогда не считается).</summary>
    public CrmDebt Debt(Guid clientId, DateOnly today, Guid? direction = null)
    {
        var open = Open(clientId, direction).ToList();
        return new CrmDebt(
            open.Sum(x => x.Remaining),
            open.Where(x => x.Sale.DueDate < today).Sum(x => x.Remaining),
            direction is null ? Advance(clientId) : 0,
            open.Count == 0 ? null : open.Min(x => x.Sale.DueDate));
    }

    /// <summary>Неоплаченные отгрузки (по всем клиентам) с остатком.</summary>
    public IEnumerable<(CrmLedgerSale Sale, decimal Remaining)> Open() =>
        sales.Values.Select(s => (s, Remaining(s.Id))).Where(x => x.Item2 > 0);
}
