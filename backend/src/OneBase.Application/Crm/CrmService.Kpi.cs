using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// «CRM → KPI»: показатели менеджеров продаж за месяц и план. Сделки — по тем же правилам, что обзор CRM (выигранная — в месяце выручки,
/// иначе в месяце договора; проигранная — в месяце закрытия); суммы в сумах — по курсу сделки, иначе по курсу плана «Финансов». Журнал продаж:
/// продажа — тому, кто продал, иначе менеджеру клиента; поступления и долг — менеджеру клиента (долг — по той же отнесённой продаже). Контакты —
/// по автору записи. Руководитель продаж (crm.manage) видит всех и задаёт планы, менеджер — только себя.
/// </summary>
public sealed partial class CrmService
{
    private sealed record KpiAcc(Guid? Manager)
    {
        public int NewDeals { get; set; }
        public int WonDeals { get; set; }
        public List<(string Currency, decimal Amount, decimal? Uzs)> Won { get; } = [];
        public int LostDeals { get; set; }
        public int OpenDeals { get; set; }
        public decimal? Pipeline { get; set; } = 0;
        public decimal Sales { get; set; }
        public decimal Receipts { get; set; }
        public decimal Debt { get; set; }
        public decimal Overdue { get; set; }
        public int Activities { get; set; }
        public int OverdueSteps { get; set; }
    }

    private static decimal? Percent(decimal fact, decimal? plan) => plan is > 0 ? Math.Round(fact / plan.Value * 100, 1) : null;

    public async Task<ManagerKpi> ManagerKpiAsync(CrmContext ctx, DateOnly? monthValue, CancellationToken ct)
    {
        var today = Today;
        var m = monthValue ?? today;
        var month = new DateOnly(m.Year, m.Month, 1);
        var next = month.AddMonths(1);
        var from = new DateTimeOffset(month.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(5));
        var to = new DateTimeOffset(next.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(5));
        var rates = await RatesAsync(ct);
        var missing = new SortedSet<string>();
        var acc = new Dictionary<Guid, KpiAcc>();
        var unassigned = new KpiAcc(null);
        KpiAcc Of(Guid? id) => id is { } x ? acc.TryGetValue(x, out var a) ? a : acc[x] = new KpiAcc(x) : unassigned;
        decimal? ToUzs(decimal amount, string currency, decimal? own)
        {
            var value = Uzs(amount, currency, rates, currency == "UZS" ? null : own);
            if (value is null)
            {
                missing.Add(currency);
            }

            return value;
        }

        var deals = await db.CrmDeals.AsNoTracking()
            .Select(d => new { d.ManagerId, d.Stage, d.Amount, d.Currency, d.ExchangeRate, d.Probability, d.ContractDate, d.RevenueMonth, d.ClosedOn, d.CreatedAt })
            .ToListAsync(ct);
        foreach (var d in deals)
        {
            var a = Of(d.ManagerId);
            if (d.CreatedAt >= from && d.CreatedAt < to)
            {
                a.NewDeals++;
            }

            var wonMonth = d.RevenueMonth ?? (d.ContractDate is { } c ? new DateOnly(c.Year, c.Month, 1) : null);
            if (CrmStages.IsWon(d.Stage) && wonMonth == month)
            {
                a.WonDeals++;
                a.Won.Add((d.Currency, d.Amount, ToUzs(d.Amount, d.Currency, d.ExchangeRate)));
            }
            else if (d.Stage == CrmDealStage.Lost && d.ClosedOn >= month && d.ClosedOn < next)
            {
                a.LostDeals++;
            }
            else if (CrmStages.IsOpen(d.Stage))
            {
                a.OpenDeals++;
                var uzs = ToUzs(d.Amount * d.Probability / 100m, d.Currency, d.ExchangeRate);
                a.Pipeline = a.Pipeline is { } p && uzs is { } u ? Math.Round(p + u, 2) : null;
            }
        }

        var sales = await db.CrmSales.AsNoTracking().Where(s => s.Date >= month && s.Date < next)
            .Select(s => new { Manager = s.ManagerId ?? s.Client!.ManagerId, s.Amount }).ToListAsync(ct);
        foreach (var s in sales)
        {
            Of(s.Manager).Sales += s.Amount;
        }

        var receipts = await db.CrmReceipts.AsNoTracking().Where(r => r.Date >= month && r.Date < next)
            .Select(r => new { r.Client!.ManagerId, r.Amount }).ToListAsync(ct);
        foreach (var r in receipts)
        {
            Of(r.ManagerId).Receipts += r.Amount;
        }

        var open = (await LedgerAsync(null, ct)).Open().ToList();
        var openIds = open.Select(x => x.Sale.Id).ToList();
        var owners = await db.CrmSales.AsNoTracking().Where(s => openIds.Contains(s.Id))
            .Select(s => new { s.Id, Manager = s.ManagerId ?? s.Client!.ManagerId }).ToDictionaryAsync(s => s.Id, s => s.Manager, ct);
        foreach (var (sale, left) in open)
        {
            var a = Of(owners.GetValueOrDefault(sale.Id));
            a.Debt += left;
            if (sale.DueDate < today)
            {
                a.Overdue += left;
            }
        }

        var activities = await db.CrmActivities.AsNoTracking()
            .Where(x => (x.Date >= month && x.Date < next) || (x.NextStep != null && x.NextStepDoneAt == null && x.NextStepDue < today))
            .Select(x => new { x.AuthorId, x.Date, Overdue = x.NextStep != null && x.NextStepDoneAt == null && x.NextStepDue < today }).ToListAsync(ct);
        foreach (var x in activities)
        {
            var a = Of(x.AuthorId);
            if (x.Date >= month && x.Date < next)
            {
                a.Activities++;
            }

            if (x.Overdue)
            {
                a.OverdueSteps++;
            }
        }

        var targets = await db.CrmManagerTargets.AsNoTracking().Where(t => t.Month == month)
            .ToDictionaryAsync(t => t.UserId, t => new ManagerTargetRow(t.WonUzs, t.SalesUzs, t.ReceiptsUzs, t.Activities), ct);
        foreach (var id in targets.Keys)
        {
            Of(id);
        }

        var ids = acc.Keys.ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var all = acc.Values.Append(unassigned)
            .Where(a => a.Manager is not null || a.NewDeals + a.WonDeals + a.LostDeals + a.OpenDeals + a.Activities > 0 || a.Sales + a.Receipts + a.Debt != 0)
            .Where(a => ctx.Manages || a.Manager == ctx.UserId)
            .Select(a => Row(a, a.Manager is { } id ? new CrmRef(id, names.GetValueOrDefault(id) ?? "—") : null, a.Manager is { } t ? targets.GetValueOrDefault(t) : null))
            .Where(r => r.Manager is null || r.Target is not null || r.NewDeals + r.WonDeals + r.LostDeals + r.OpenDeals + r.Activities + r.OverdueSteps > 0
                        || r.Sales + r.Receipts + r.Debt != 0)
            .OrderByDescending(r => r.Manager is not null).ThenByDescending(r => r.WonUzs ?? 0).ThenByDescending(r => r.Sales).ThenBy(r => r.Manager?.Name)
            .ToList();

        var total = new KpiAcc(null);
        foreach (var r in all)
        {
            var a = r.Manager is { } manager ? acc[manager.Id] : unassigned;
            (total.NewDeals, total.WonDeals, total.LostDeals, total.OpenDeals) = (total.NewDeals + a.NewDeals, total.WonDeals + a.WonDeals, total.LostDeals + a.LostDeals,
                total.OpenDeals + a.OpenDeals);
            total.Won.AddRange(a.Won);
            total.Pipeline = total.Pipeline is { } p && a.Pipeline is { } q ? p + q : null;
            (total.Sales, total.Receipts, total.Debt, total.Overdue) = (total.Sales + a.Sales, total.Receipts + a.Receipts, total.Debt + a.Debt, total.Overdue + a.Overdue);
            (total.Activities, total.OverdueSteps) = (total.Activities + a.Activities, total.OverdueSteps + a.OverdueSteps);
        }

        var planned = all.Select(r => r.Target).OfType<ManagerTargetRow>().ToList();
        decimal? SumOf(Func<ManagerTargetRow, decimal?> pick) => planned.Select(pick).OfType<decimal>().ToList() is { Count: > 0 } v ? v.Sum() : null;
        var totalTarget = planned.Count == 0
            ? null
            : new ManagerTargetRow(SumOf(t => t.WonUzs), SumOf(t => t.SalesUzs), SumOf(t => t.ReceiptsUzs),
                planned.Select(t => t.Activities).OfType<int>().ToList() is { Count: > 0 } acts ? acts.Sum() : null);
        return new ManagerKpi(month, all, Row(total, null, totalTarget), missing.ToList(), ctx.Manages);
    }

    private static ManagerKpiRow Row(KpiAcc a, CrmRef? manager, ManagerTargetRow? target)
    {
        var won = a.Won.GroupBy(w => w.Currency).Select(g => new CrmMoney(g.Key, Math.Round(g.Sum(w => w.Amount), 2)))
            .OrderBy(x => Array.IndexOf(Currencies, x.Currency)).ToList();
        var wonUzs = a.Won.All(w => w.Uzs is not null) ? Math.Round(a.Won.Sum(w => w.Uzs!.Value), 2) : (decimal?)null;
        var closed = a.WonDeals + a.LostDeals;
        return new ManagerKpiRow(manager, a.NewDeals, a.WonDeals, won, wonUzs, a.LostDeals, closed > 0 ? Math.Round(a.WonDeals * 100m / closed, 1) : null, a.OpenDeals,
            a.Pipeline is { } p ? Math.Round(p, 2) : null, Math.Round(a.Sales, 2), Math.Round(a.Receipts, 2), Math.Round(a.Debt, 2), Math.Round(a.Overdue, 2), a.Activities,
            a.OverdueSteps, target, wonUzs is { } w ? Percent(w, target?.WonUzs) : null, Percent(a.Sales, target?.SalesUzs), Percent(a.Receipts, target?.ReceiptsUzs),
            Percent(a.Activities, target?.Activities));
    }

    /// <summary>План менеджера на месяц: задаёт руководитель продаж; все показатели пустые — план снимается.</summary>
    public async Task SetManagerTargetAsync(CrmContext ctx, ManagerTargetInput input, CancellationToken ct)
    {
        RequireManage(ctx);
        var userId = input.UserId ?? throw new FieldValidationException("Выберите менеджера.");
        if (!await db.Users.AnyAsync(u => u.Id == userId, ct))
        {
            throw new FieldValidationException("Менеджер не найден.");
        }

        var m = input.Month ?? throw new FieldValidationException("Укажите месяц.");
        var month = new DateOnly(m.Year, m.Month, 1);
        if (Math.Abs((month.Year - Today.Year) * 12 + month.Month - Today.Month) > 24)
        {
            throw new FieldValidationException("Месяц плана — не дальше двух лет от текущего.");
        }

        static decimal? Amount(decimal? value, string what) =>
            value is null ? null : value is >= 0 and < MaxValue ? Math.Round(value.Value, 2) : throw new FieldValidationException($"{what}: сумма указана неверно.");
        var (won, sales, receipts) = (Amount(input.WonUzs, "План выигранных сделок"), Amount(input.SalesUzs, "План продаж"), Amount(input.ReceiptsUzs, "План поступлений"));
        if (input.Activities is < 0 or > 100_000)
        {
            throw new FieldValidationException("План контактов — от 0 до 100 000.");
        }

        var target = await db.CrmManagerTargets.FirstOrDefaultAsync(t => t.UserId == userId && t.Month == month, ct);
        if (won is null && sales is null && receipts is null && input.Activities is null)
        {
            if (target is not null)
            {
                db.CrmManagerTargets.Remove(target);
            }
        }
        else
        {
            // Новый план — только работающему сотруднику; уже заданный план уволенного можно снять (выше), но не завести заново.
            if (target is null && !await db.Users.AnyAsync(u => u.Id == userId && u.IsActive, ct))
            {
                throw new FieldValidationException("Сотрудник отключён — план ему не ставится.");
            }

            if (target is null)
            {
                target = new CrmManagerTarget { UserId = userId, Month = month };
                db.CrmManagerTargets.Add(target);
            }
            else
            {
                target.UpdatedAt = clock.GetUtcNow();
            }

            (target.WonUzs, target.SalesUzs, target.ReceiptsUzs, target.Activities, target.UpdatedById) = (won, sales, receipts, input.Activities, ctx.UserId);
        }

        Audit(ctx, "crm.kpi.target", "user", userId, new { Month = month, won, sales, receipts, input.Activities });
        await db.SaveChangesAsync(ct);
    }
}
