using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Finance;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;
using OneBase.Finance.Integration.Contracts;

namespace OneBase.Application.Crm;

/// <summary>
/// «Финансы: план» — то, чего нет в 1С: P&L по направлениям (группы номенклатуры 1С → направления), платёжный календарь (графики сделок, долги
/// клиентов по журналу продаж, плановые платежи, кредиты; остаток денег — по 1С), реестр кредитов и займов с графиком, бюджет и план-факт по
/// статьям отчёта о финансовых результатах, наличные расходы вне 1С. Смотреть — finance.read, менять — finance.plan.
/// </summary>
public sealed partial class CrmService
{
    public static readonly string[] DefaultCashCategories =
        ["Транспорт и топливо", "Командировки", "Хозяйственные", "Представительские", "Таможня и логистика", "Ремонт и обслуживание", "Связь и интернет", "Прочее"];

    /// <summary>Строки бюджета: отчёт о финансовых результатах, наличные расходы вне 1С и прибыль с их учётом.</summary>
    public static readonly IReadOnlyList<(string Code, string Title, string Kind)> BudgetLines =
    [
        .. FinanceChart.PnlLines,
        ("cash_expenses", "Наличные расходы вне 1С", "expense"),
        ("net_after_cash", "Чистая прибыль с учётом наличных", "total"),
    ];

    private static readonly string[] CashAccounts = FinanceChart.Cash;

    public static PlanContext PlanContextOf(Guid userId, IReadOnlySet<string> permissions) => new(userId, permissions.Contains(Permissions.FinancePlan));

    private static void RequirePlan(PlanContext ctx)
    {
        if (!ctx.CanEdit)
        {
            throw new FieldForbiddenException("Менять план может сотрудник с правом «Финансы: план» (финансы, директор).");
        }
    }

    private void Audit(PlanContext ctx, string action, string entity, Guid id, object? data = null) => Audit(new CrmContext(ctx.UserId, false), action, entity, id, data);

    private static string PlanCurrency(string? value)
    {
        var currency = value?.Trim().ToUpperInvariant();
        return currency is not null && Currencies.Contains(currency) ? currency : throw new FieldValidationException($"Валюта — одна из: {string.Join(", ", Currencies)}.");
    }

    private static decimal PlanAmount(decimal? value, string missing)
    {
        var amount = value ?? throw new FieldValidationException(missing);
        return amount is > 0 and < MaxValue ? Math.Round(amount, 2) : throw new FieldValidationException("Сумма должна быть больше нуля.");
    }

    public async Task<PlanOptions> PlanOptionsAsync(PlanContext ctx, CancellationToken ct)
    {
        var directions = await db.CrmDictionary.AsNoTracking().Where(d => d.Kind == CrmDictionaryKind.Direction && d.IsActive).OrderBy(d => d.SortOrder).ThenBy(d => d.Name)
            .Select(d => new CrmRef(d.Id, d.Name)).ToListAsync(ct);
        var used = await db.FinanceCashExpenses.AsNoTracking().Select(x => x.Category).Distinct().ToListAsync(ct);
        return new PlanOptions(directions, Currencies, await RateRowsAsync(ct), DefaultCashCategories.Concat(used.Order()).Distinct().ToList(), ctx.CanEdit);
    }

    // ---------- Курсы ----------

    private async Task<List<PlanRateRow>> RateRowsAsync(CancellationToken ct)
    {
        var rates = await db.FinanceRates.AsNoTracking().ToDictionaryAsync(r => r.Currency, ct);
        return Currencies.Where(c => c != "UZS").Select(c => rates.TryGetValue(c, out var r) ? new PlanRateRow(c, r.Rate, r.UpdatedAt ?? r.CreatedAt) : new PlanRateRow(c, null, null))
            .ToList();
    }

    /// <summary>Курсы плана к суму; сум — 1.</summary>
    private async Task<Dictionary<string, decimal>> RatesAsync(CancellationToken ct)
    {
        var rates = await db.FinanceRates.AsNoTracking().ToDictionaryAsync(r => r.Currency, r => r.Rate, ct);
        rates["UZS"] = 1;
        return rates;
    }

    public async Task SetRateAsync(PlanContext ctx, PlanRateInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var currency = PlanCurrency(input.Currency);
        if (currency == "UZS")
        {
            throw new FieldValidationException("Курс сума к суму не задаётся.");
        }

        if (input.Rate is not ({ } value and > 0 and < 1_000_000_000))
        {
            throw new FieldValidationException("Курс — число больше нуля (сумов за единицу валюты).");
        }

        var rate = await db.FinanceRates.FirstOrDefaultAsync(r => r.Currency == currency, ct);
        if (rate is null)
        {
            rate = new FinanceRate { Currency = currency };
            db.FinanceRates.Add(rate);
        }
        else
        {
            rate.UpdatedAt = clock.GetUtcNow();
        }

        (rate.Rate, rate.UpdatedById) = (Math.Round(value, 4), ctx.UserId);
        Audit(ctx, "finance.rate.set", "finance.rate", rate.Id, new { currency, rate.Rate });
        await db.SaveChangesAsync(ct);
    }

    // ---------- P&L по направлениям ----------

    private sealed class ItemMonthAmount
    {
        public string? Item { get; init; }
        public int Year { get; init; }
        public int Month { get; init; }
        public decimal Amount { get; init; }
    }

    /// <summary>Направление номенклатуры: настройка товара («Товары»), иначе — ближайшая группа 1С с направлением; нет — null.</summary>
    private async Task<Func<string?, Guid?>> DirectionResolverAsync(IReadOnlyCollection<string> items, CancellationToken ct)
    {
        var own = await db.CrmGoodsItems.AsNoTracking().Where(x => x.DirectionId != null && items.Contains(x.ItemSourceId))
            .ToDictionaryAsync(x => x.ItemSourceId, x => x.DirectionId!.Value, ct);
        var mapped = await db.FinanceGroupDirections.AsNoTracking().ToDictionaryAsync(x => x.GroupSourceId, x => x.DirectionId, ct);
        var parents = (await db.OneCItems.AsNoTracking().Where(i => i.ParentSourceId != null && (i.IsGroup || items.Contains(i.SourceEntityId)))
                .Select(i => new { i.SourceEntityId, i.ParentSourceId, i.IsDeleted }).ToListAsync(ct))
            .GroupBy(i => i.SourceEntityId).ToDictionary(g => g.Key, g => g.OrderBy(i => i.IsDeleted).First().ParentSourceId);
        return item =>
        {
            if (item is null)
            {
                return null;
            }

            if (own.TryGetValue(item, out var direction))
            {
                return direction;
            }

            var group = parents.GetValueOrDefault(item);
            for (var depth = 0; group is not null && depth < 50; depth++)
            {
                if (mapped.TryGetValue(group, out var d))
                {
                    return d;
                }

                group = parents.GetValueOrDefault(group);
            }

            return null;
        };
    }

    public async Task<DirectionPnl> DirectionPnlAsync(string? organization, DateOnly? fromDate, DateOnly? toDate, CancellationToken ct)
    {
        var to = toDate ?? Today;
        var from = fromDate ?? new DateOnly(to.Year, to.Month, 1);
        if (from > to || to.DayNumber - from.DayNumber > 3 * 366)
        {
            throw new FieldValidationException("Период — от одного дня до трёх лет.");
        }

        var org = string.IsNullOrWhiteSpace(organization) ? null : organization.Trim();
        var months = new List<DateOnly>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
        {
            months.Add(m);
        }

        var revenue = await db.OneCDocuments.AsNoTracking()
            .Where(d => !d.IsDeleted && d.Posted && (d.Type == OneCDocumentTypes.Sale || d.Type == OneCDocumentTypes.SaleReturn) && d.DocumentDate >= from && d.DocumentDate <= to
                        && (org == null || d.SourceOrganizationId == org))
            .SelectMany(d => d.Lines, (d, l) => new { d, l })
            .GroupBy(x => new { x.l.ItemSourceId, x.d.DocumentDate.Year, x.d.DocumentDate.Month })
            .Select(g => new ItemMonthAmount
            {
                Item = g.Key.ItemSourceId, Year = g.Key.Year, Month = g.Key.Month,
                Amount = g.Sum(x => (x.d.Type == OneCDocumentTypes.SaleReturn ? -1 : 1) * (x.d.Amount != 0 ? x.l.Amount / x.d.Amount * x.d.AmountAccounting : x.l.Amount)),
            }).ToListAsync(ct);
        var entries = db.OneCEntries.AsNoTracking().Where(e => !e.IsDeleted && e.Active && e.PeriodDate >= from && e.PeriodDate <= to
                                                               && (org == null || e.SourceOrganizationId == org));
        // Себестоимость: списание в 91xx с номенклатурой в кредите; сторно (Дт запасов Кт 91xx) — минус.
        var costOut = await entries.Where(e => e.DebitAccount.StartsWith("91") && e.CreditItemId != null && !e.CreditAccount.StartsWith("9"))
            .GroupBy(e => new { e.CreditItemId, e.PeriodDate.Year, e.PeriodDate.Month })
            .Select(g => new ItemMonthAmount { Item = g.Key.CreditItemId, Year = g.Key.Year, Month = g.Key.Month, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var costBack = await entries.Where(e => e.CreditAccount.StartsWith("91") && e.DebitItemId != null && !e.DebitAccount.StartsWith("9"))
            .GroupBy(e => new { e.DebitItemId, e.PeriodDate.Year, e.PeriodDate.Month })
            .Select(g => new ItemMonthAmount { Item = g.Key.DebitItemId, Year = g.Key.Year, Month = g.Key.Month, Amount = -g.Sum(x => x.Amount) }).ToListAsync(ct);
        var cost = costOut.Concat(costBack).ToList();
        var turnovers = (await entries.Where(e => e.DebitAccount.StartsWith("9") || e.CreditAccount.StartsWith("9"))
                .GroupBy(e => new { e.DebitAccount, e.CreditAccount })
                .Select(g => new { g.Key.DebitAccount, g.Key.CreditAccount, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct))
            .Select(x => new FinanceChart.Turnover(x.DebitAccount, x.CreditAccount, from, x.Amount));
        var book = FinanceChart.Pnl(turnovers);

        var items = revenue.Concat(cost).Where(x => x.Item != null).Select(x => x.Item!).Distinct().ToList();
        var resolve = await DirectionResolverAsync(items, ct);
        var cash = await db.FinanceCashExpenses.AsNoTracking().Where(x => x.Date >= from && x.Date <= to).GroupBy(x => x.DirectionId)
            .Select(g => new { Direction = g.Key, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var directionIds = revenue.Concat(cost).Select(x => resolve(x.Item)).Concat(cash.Select(c => c.Direction)).Where(d => d != null).Select(d => d!.Value).Distinct().ToList();
        var names = await db.CrmDictionary.AsNoTracking().Where(d => directionIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        int MonthIndex(ItemMonthAmount x) => months.FindIndex(m => m.Year == x.Year && m.Month == x.Month);

        DirectionPnlRow Build(CrmRef? direction, IEnumerable<ItemMonthAmount> rev, IEnumerable<ItemMonthAmount> cst, decimal cashAmount, decimal totalRevenue)
        {
            var (r, c) = (rev.ToList(), cst.ToList());
            var monthRevenue = months.Select((_, i) => Math.Round(r.Where(x => MonthIndex(x) == i).Sum(x => x.Amount), 2)).ToList();
            var monthCost = months.Select((_, i) => c.Where(x => MonthIndex(x) == i).Sum(x => x.Amount)).ToList();
            var (revenueSum, costSum) = (Math.Round(r.Sum(x => x.Amount), 2), Math.Round(c.Sum(x => x.Amount), 2));
            var gross = revenueSum - costSum;
            return new DirectionPnlRow(direction, revenueSum, costSum, gross, revenueSum != 0 ? Math.Round(gross / revenueSum * 100, 1) : null,
                totalRevenue != 0 ? Math.Round(revenueSum / totalRevenue * 100, 1) : null, Math.Round(cashAmount, 2), monthRevenue,
                monthRevenue.Select((x, i) => Math.Round(x - monthCost[i], 2)).ToList());
        }

        var allRevenue = revenue.Sum(x => x.Amount);
        var rows = directionIds.Select(id => Build(new CrmRef(id, names.GetValueOrDefault(id) ?? "—"), revenue.Where(x => resolve(x.Item) == id), cost.Where(x => resolve(x.Item) == id),
                cash.Where(c => c.Direction == id).Sum(c => c.Amount), allRevenue))
            .OrderByDescending(r => r.Revenue).ThenBy(r => r.Direction!.Name).ToList();
        var none = Build(null, revenue.Where(x => resolve(x.Item) is null), cost.Where(x => resolve(x.Item) is null), cash.Where(c => c.Direction is null).Sum(c => c.Amount),
            allRevenue);
        if (none.Revenue != 0 || none.Cost != 0 || none.CashExpenses != 0)
        {
            rows.Add(none);
        }

        var total = Build(null, revenue, cost, cash.Sum(c => c.Amount), allRevenue);
        // Группы 1С без направления, по товарам которых была выручка: что стоит разнести.
        var unmappedItems = revenue.Where(x => x.Item != null && x.Amount != 0 && resolve(x.Item) is null).Select(x => x.Item!).Distinct().ToList();
        var unmappedGroups = await db.OneCItems.AsNoTracking().Where(i => unmappedItems.Contains(i.SourceEntityId)).Select(i => i.ParentSourceId).Distinct().CountAsync(ct);
        return new DirectionPnl(from, to, months, rows, total, book["net_revenue"], book["cost_of_sales"],
            book["selling"] + book["administrative"] + book["other_operating"] + book["future_deductible"], book["net_profit"], Math.Round(cash.Sum(c => c.Amount), 2),
            unmappedGroups);
    }

    /// <summary>Группы номенклатуры 1С с направлениями: своё и унаследованное от родительской группы; товаров — с подгруппами.</summary>
    public async Task<List<PlanGroupRow>> PlanGroupsAsync(CancellationToken ct)
    {
        // Только номенклатура 1С: товары и группы из файла остатков («Товары», пока 1С не подключена) в финплан не попадают.
        var all = (await db.OneCItems.AsNoTracking().Where(i => !i.IsDeleted && i.SourceSystem == OneCEntityTypes.SourceSystem).Select(i => new { i.SourceEntityId, i.Name, i.ParentSourceId, i.IsGroup }).ToListAsync(ct))
            .GroupBy(i => i.SourceEntityId).Select(g => g.First()).ToList();
        var groups = all.Where(i => i.IsGroup).ToDictionary(i => i.SourceEntityId);
        var mapped = await db.FinanceGroupDirections.AsNoTracking().Select(x => new { x.GroupSourceId, x.DirectionId, Name = x.Direction!.Name })
            .ToDictionaryAsync(x => x.GroupSourceId, x => new CrmRef(x.DirectionId, x.Name), ct);
        var counts = new Dictionary<string, int>();
        foreach (var item in all.Where(i => !i.IsGroup))
        {
            var group = item.ParentSourceId;
            for (var depth = 0; group is not null && depth < 50; depth++)
            {
                counts[group] = counts.GetValueOrDefault(group) + 1;
                group = groups.TryGetValue(group, out var g) ? g.ParentSourceId : null;
            }
        }

        List<string> Ancestors(string id)
        {
            var list = new List<string>();
            var parent = groups.TryGetValue(id, out var g) ? g.ParentSourceId : null;
            for (var depth = 0; parent is not null && depth < 50 && groups.TryGetValue(parent, out var p); depth++)
            {
                list.Add(parent);
                parent = p.ParentSourceId;
            }

            return list;
        }

        return groups.Values.Select(g =>
            {
                var ancestors = Ancestors(g.SourceEntityId);
                var path = ancestors.Count == 0 ? null : string.Join(" / ", ancestors.AsEnumerable().Reverse().Select(a => groups[a].Name));
                var inherited = ancestors.Select(a => mapped.GetValueOrDefault(a)).FirstOrDefault(x => x is not null);
                return new PlanGroupRow(g.SourceEntityId, g.Name, path, counts.GetValueOrDefault(g.SourceEntityId), mapped.GetValueOrDefault(g.SourceEntityId), inherited);
            })
            .OrderBy(r => r.Path is null ? r.Name : $"{r.Path} / {r.Name}", StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task SetGroupDirectionAsync(PlanContext ctx, PlanGroupInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var groupId = Required(input.GroupId, 128, "Группа 1С");
        if (!await db.OneCItems.AnyAsync(i => i.SourceEntityId == groupId && i.IsGroup && i.SourceSystem == OneCEntityTypes.SourceSystem, ct))
        {
            throw new FieldNotFoundException("Группа номенклатуры 1С не найдена.");
        }

        var map = await db.FinanceGroupDirections.FirstOrDefaultAsync(x => x.GroupSourceId == groupId, ct);
        if (input.DirectionId is null)
        {
            if (map is not null)
            {
                db.FinanceGroupDirections.Remove(map);
            }
        }
        else
        {
            var direction = await DictionaryAsync(input.DirectionId, CrmDictionaryKind.Direction, "Направление", map?.DirectionId, ct);
            if (map is null)
            {
                map = new FinanceGroupDirection { GroupSourceId = groupId };
                db.FinanceGroupDirections.Add(map);
            }

            map.DirectionId = direction!.Value;
        }

        Audit(ctx, "finance.group.direction", "finance.group", map?.Id ?? Guid.Empty, new { groupId, input.DirectionId });
        await db.SaveChangesAsync(ct);
    }

    // ---------- Платёжный календарь ----------

    /// <summary>
    /// Деньги на счетах 50–57 по 1С на дату: по каждой организации — ведомость за последний месяц не позже даты плюс проводки после неё; нет
    /// ведомости — сумма проводок. Null — данных 1С нет.
    /// </summary>
    private async Task<decimal?> CashAtAsync(DateOnly date, CancellationToken ct)
    {
        var limit = new DateOnly(date.Year, date.Month, 1);
        // Только ведомость 1С: остатки склада из файла («Товары») — не деньги и не организация 1С.
        var months = await db.OneCBalances.AsNoTracking().Where(b => b.SourceSystem == OneCEntityTypes.SourceSystem && !b.IsDeleted && b.Period <= limit)
            .GroupBy(b => b.SourceOrganizationId)
            .Select(g => new { Organization = g.Key, Month = g.Max(b => b.Period) }).ToListAsync(ct);
        decimal? total = null;
        static bool IsCash(string account) => FinanceChart.Is(account, CashAccounts);
        foreach (var m in months)
        {
            var closing = await db.OneCBalances.AsNoTracking()
                .Where(b => b.SourceSystem == OneCEntityTypes.SourceSystem && !b.IsDeleted && b.SourceOrganizationId == m.Organization && b.Period == m.Month)
                .GroupBy(b => b.Account).Select(g => new { Account = g.Key, Amount = g.Sum(x => x.ClosingDebit - x.ClosingCredit) }).ToListAsync(ct);
            var after = m.Month.AddMonths(1);
            total = (total ?? 0) + closing.Where(c => IsCash(c.Account)).Sum(c => c.Amount) + await CashMovesAsync(m.Organization, after, date, ct);
        }

        var known = months.Select(m => m.Organization).ToList();
        var others = await db.OneCEntries.AsNoTracking().Where(e => !e.IsDeleted && e.Active && e.PeriodDate <= date && !known.Contains(e.SourceOrganizationId))
            .Select(e => e.SourceOrganizationId).Distinct().ToListAsync(ct);
        foreach (var organization in others)
        {
            total = (total ?? 0) + await CashMovesAsync(organization, DateOnly.MinValue, date, ct);
        }

        return total is { } t ? Math.Round(t, 2) : null;
    }

    private async Task<decimal> CashMovesAsync(string organization, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var q = db.OneCEntries.AsNoTracking().Where(e => !e.IsDeleted && e.Active && e.SourceOrganizationId == organization && e.PeriodDate >= from && e.PeriodDate <= to);
        var debit = await q.Where(e => e.DebitAccount.StartsWith("50") || e.DebitAccount.StartsWith("51") || e.DebitAccount.StartsWith("52") || e.DebitAccount.StartsWith("55")
                                       || e.DebitAccount.StartsWith("56") || e.DebitAccount.StartsWith("57")).SumAsync(e => (decimal?)e.Amount, ct) ?? 0;
        var credit = await q.Where(e => e.CreditAccount.StartsWith("50") || e.CreditAccount.StartsWith("51") || e.CreditAccount.StartsWith("52") || e.CreditAccount.StartsWith("55")
                                        || e.CreditAccount.StartsWith("56") || e.CreditAccount.StartsWith("57")).SumAsync(e => (decimal?)e.Amount, ct) ?? 0;
        return debit - credit;
    }

    public async Task<PaymentCalendar> CalendarAsync(DateOnly? fromDate, int weeks, CancellationToken ct)
    {
        if (weeks is < 1 or > 26)
        {
            throw new FieldValidationException("Календарь — от 1 до 26 недель.");
        }

        var today = Today;
        var start = FinancePlanMath.WeekStart(fromDate ?? today);
        var end = start.AddDays(7 * weeks - 1);
        var rates = await RatesAsync(ct);
        var missing = new SortedSet<string>();
        var items = new List<CalendarItem>();

        void Add(string source, Guid? id, Guid? refId, DateOnly date, FinanceFlow flow, string category, string title, string? counterparty, decimal amount, string currency,
            decimal? fallbackRate = null)
        {
            decimal? uzs = rates.TryGetValue(currency, out var rate) ? amount * rate : fallbackRate is { } f ? amount * f : null;
            if (uzs is null)
            {
                missing.Add(currency);
            }

            items.Add(new CalendarItem(source, id, refId, date, date < today, flow.ToString(), category, title, counterparty, amount, currency, uzs is { } u ? Math.Round(u, 2) : null));
        }

        var deals = await db.CrmDealPayments.AsNoTracking().Where(p => p.PaidOn == null && p.DueDate <= end && p.Deal!.Stage != CrmDealStage.Lost)
            .Select(p => new { p.Id, p.DealId, p.DueDate, p.Amount, p.Deal!.Title, p.Deal.Currency, p.Deal.ExchangeRate, Client = p.Deal.Client!.Name }).ToListAsync(ct);
        foreach (var p in deals)
        {
            Add("deal", p.Id, p.DealId, p.DueDate, FinanceFlow.In, "deals", p.Title, p.Client, p.Amount, p.Currency, p.ExchangeRate);
        }

        // Долги клиентов по журналу продаж: остаток каждой отгрузки — к её сроку оплаты (по клиенту и сроку одной строкой).
        var ledger = await LedgerAsync(null, ct);
        var open = ledger.Open().Where(x => x.Sale.DueDate <= end && x.Remaining > 0).GroupBy(x => (x.Sale.ClientId, x.Sale.DueDate))
            .Select(g => (g.Key.ClientId, g.Key.DueDate, Amount: g.Sum(x => x.Remaining), Count: g.Count())).ToList();
        var clientIds = open.Select(x => x.ClientId).Distinct().ToList();
        var clients = await db.CrmClients.AsNoTracking().Where(c => clientIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        foreach (var (clientId, due, amount, count) in open)
        {
            Add("sale", null, clientId, due, FinanceFlow.In, "sales", count == 1 ? "Отгрузка по журналу продаж" : $"Отгрузки по журналу продаж: {count}",
                clients.GetValueOrDefault(clientId), amount, "UZS");
        }

        // Плановый платёж — его остаток: часть, сверенная с оплатами ДДС, уже деньги факта (одна сумма не считается дважды).
        var planned = await db.FinancePlannedPayments.AsNoTracking().Where(p => p.PaidOn == null && p.MatchedAmount < p.Amount && p.Date <= end).ToListAsync(ct);
        var plannedShipments = await ShipmentTitlesAsync(planned.Select(p => p.ShipmentId), ct);
        foreach (var p in planned)
        {
            var shipment = p.ShipmentId is { } sid && plannedShipments.TryGetValue(sid, out var title) ? $"Поставка «{title}»" : null;
            Add("planned", p.Id, p.Id, p.Date, p.Flow, p.Category.ToString().ToLowerInvariant(), string.Join(" · ", new[] { shipment, p.DocumentNumber, p.Note }.Where(x => x != null)),
                p.Counterparty, p.Amount - p.MatchedAmount, p.Currency);
        }

        var loans = await db.FinanceLoanPayments.AsNoTracking().Where(p => p.PaidOn == null && p.DueDate <= end)
            .Select(p => new { p.Id, p.LoanId, p.DueDate, p.Principal, p.Interest, p.Loan!.Lender, p.Loan.Kind, p.Loan.Currency, p.Loan.ContractNumber }).ToListAsync(ct);
        foreach (var p in loans)
        {
            var given = p.Kind == FinanceLoanKind.LoanGiven;
            Add("loan", p.Id, p.LoanId, p.DueDate, given ? FinanceFlow.In : FinanceFlow.Out, given ? "loans_given" : "loans", p.ContractNumber ?? "", p.Lender,
                p.Principal + p.Interest, p.Currency);
        }

        var starts = Enumerable.Range(0, weeks).Select(i => start.AddDays(7 * i)).ToList();
        int Week(DateOnly date) => date < start ? 0 : Math.Min((date.DayNumber - start.DayNumber) / 7, weeks - 1);
        var counted = items.Where(i => i.AmountUzs is not null).ToList();
        var order = new[] { "deals", "sales", "customer", "loans_given", "supplier", "tax", "payroll", "rent", "logistics", "loans", "other" };
        var rows = counted.GroupBy(i => (i.Flow, i.Category))
            .Select(g => new CalendarRow(g.Key.Flow, g.Key.Category,
                starts.Select((_, w) => Math.Round(g.Where(i => Week(i.Date) == w).Sum(i => i.AmountUzs!.Value), 2)).ToList(), Math.Round(g.Sum(i => i.AmountUzs!.Value), 2)))
            .OrderBy(r => r.Flow == "In" ? 0 : 1).ThenBy(r => Array.IndexOf(order, r.Category) is var i and >= 0 ? i : order.Length).ToList();
        var inflow = starts.Select((_, w) => rows.Where(r => r.Flow == "In").Sum(r => r.Weeks[w])).ToList();
        var outflow = starts.Select((_, w) => rows.Where(r => r.Flow == "Out").Sum(r => r.Weeks[w])).ToList();
        var opening = await CashAtAsync(today, ct);
        var closing = new List<decimal>();
        var balance = opening ?? 0;
        for (var w = 0; w < weeks; w++)
        {
            balance += inflow[w] - outflow[w];
            closing.Add(balance);
        }

        return new PaymentCalendar(start, weeks, opening ?? 0, opening is null ? null : today, starts, rows, inflow, outflow, closing,
            items.OrderBy(i => i.Date).ThenBy(i => i.Flow).ThenBy(i => i.Title).ToList(), missing.ToList(),
            Math.Round(counted.Where(i => i.Overdue && i.Flow == "In").Sum(i => i.AmountUzs!.Value), 2),
            Math.Round(counted.Where(i => i.Overdue && i.Flow == "Out").Sum(i => i.AmountUzs!.Value), 2));
    }

    // ---------- Плановые платежи ----------

    private PlannedRow PlannedRowOf(FinancePlannedPayment p, IReadOnlyDictionary<Guid, string> shipments) =>
        new(p.Id, p.Date, p.Flow.ToString(), p.Category.ToString(), p.Amount, p.Currency, p.Counterparty, p.DocumentNumber, p.Note, p.PaidOn, p.PaidOn is null && p.Date < Today,
            p.SeriesId, p.PurchaseOrderId, p.CostKind?.ToString(), p.InCost, p.MatchedAmount,
            p.ShipmentId is { } sid && shipments.TryGetValue(sid, out var title) ? new CrmRef(sid, title) : null);

    public async Task<PlannedPage> SearchPlannedAsync(PlannedSearch s, CancellationToken ct)
    {
        var q = db.FinancePlannedPayments.AsNoTracking();
        if (s.From is { } from)
        {
            q = q.Where(p => p.Date >= from);
        }

        if (s.To is { } to)
        {
            q = q.Where(p => p.Date <= to);
        }

        if (Parse<FinanceFlow>(s.Flow, "Поступление или выплата") is { } flow)
        {
            q = q.Where(p => p.Flow == flow);
        }

        var open = await q.Where(p => p.PaidOn == null).GroupBy(p => new { p.Flow, p.Currency })
            .Select(g => new { g.Key.Flow, g.Key.Currency, Amount = g.Sum(p => p.Amount - p.MatchedAmount) }).ToListAsync(ct);
        q = s.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => q,
            "open" => q.Where(p => p.PaidOn == null),
            "paid" => q.Where(p => p.PaidOn != null),
            _ => throw new FieldValidationException("Статус: open или paid."),
        };
        var total = await q.CountAsync(ct);
        var pageSize = Math.Clamp(s.PageSize, 5, 200);
        var page = Math.Max(s.Page, 1);
        var rows = await q.OrderBy(p => p.PaidOn != null).ThenBy(p => p.Date).ThenBy(p => p.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        List<CrmMoney> Money(FinanceFlow f) => open.Where(x => x.Flow == f).OrderBy(x => x.Currency).Select(x => new CrmMoney(x.Currency, x.Amount)).ToList();
        var shipments = await ShipmentTitlesAsync(rows.Select(p => p.ShipmentId), ct);
        return new PlannedPage(rows.Select(p => PlannedRowOf(p, shipments)).ToList(), total, page, pageSize, Money(FinanceFlow.In), Money(FinanceFlow.Out));
    }

    public async Task<Guid> CreatePlannedAsync(PlanContext ctx, PlannedInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var first = new FinancePlannedPayment { Currency = "UZS", CreatedById = ctx.UserId };
        ApplyPlanned(first, input, true);
        var series = new List<FinancePlannedPayment> { first };
        if (input.RepeatUntil is { } until)
        {
            if (first.PaidOn is not null)
            {
                throw new FieldValidationException("Повторяющиеся платежи создаются неоплаченными.");
            }

            if (until <= first.Date || until > first.Date.AddMonths(36))
            {
                throw new FieldValidationException("Повторять — до даты позже первого платежа и не дальше трёх лет (36 платежей).");
            }

            first.SeriesId = Guid.CreateVersion7();
            for (var i = 1; first.Date.AddMonths(i) <= until; i++)
            {
                series.Add(new FinancePlannedPayment
                {
                    Date = first.Date.AddMonths(i), Flow = first.Flow, Category = first.Category, Amount = first.Amount, Currency = first.Currency, Counterparty = first.Counterparty,
                    DocumentNumber = first.DocumentNumber, Note = first.Note, SeriesId = first.SeriesId, CreatedById = ctx.UserId,
                });
            }
        }

        db.FinancePlannedPayments.AddRange(series);
        Audit(ctx, "finance.planned.create", "finance.planned", first.Id, new { first.Date, Flow = first.Flow.ToString(), first.Amount, first.Currency, Count = series.Count });
        await db.SaveChangesAsync(ct);
        return first.Id;
    }

    public async Task UpdatePlannedAsync(PlanContext ctx, Guid id, PlannedInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var payment = await db.FinancePlannedPayments.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Платёж не найден.");
        var before = (payment.Flow, payment.Category, payment.Amount, payment.Currency, payment.PaidOn);
        ApplyPlanned(payment, input, false);
        if (payment.MatchedAmount > 0 && (payment.Flow != before.Flow || payment.Currency != before.Currency || payment.Amount < payment.MatchedAmount))
        {
            throw new FieldConflictException(
                $"Платёж сверен с оплатами ДДС на {payment.MatchedAmount:N2} {before.Currency}: направление и валюту не меняют, сумма — не меньше сверенной.");
        }

        if (payment.PurchaseOrderId is not null && (payment.Flow, payment.Category, payment.Amount, payment.Currency) != (before.Flow, before.Category, before.Amount, before.Currency))
        {
            throw new FieldConflictException("Платёж по заказу поставщику: сумму, валюту и статью меняют в заказе — удалите ошибочную строку там и внесите заново.");
        }

        payment.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "finance.planned.update", "finance.planned", payment.Id, new { payment.Date, payment.Amount, payment.Currency, payment.PaidOn });
        if (payment.PaidOn != before.PaidOn)
        {
            await OrderMoneyEventAsync(ctx, payment, payment.PaidOn is { } d ? $"оплачено {d:dd.MM.yyyy}" : "отметка об оплате снята", ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Отметить оплату (paidOn пусто — сегодня) или снять её (paid = false).</summary>
    public async Task PayPlannedAsync(PlanContext ctx, Guid id, bool paid, DateOnly? paidOn, CancellationToken ct)
    {
        RequirePlan(ctx);
        var payment = await db.FinancePlannedPayments.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Платёж не найден.");
        var before = payment.PaidOn;
        payment.PaidOn = paid ? PaidDate(paidOn) : null;
        payment.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "finance.planned.paid", "finance.planned", payment.Id, new { payment.PaidOn });
        if (payment.PaidOn != before)
        {
            await OrderMoneyEventAsync(ctx, payment, payment.PaidOn is { } d ? $"оплачено {d:dd.MM.yyyy}" : "отметка об оплате снята", ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Удалить платёж; series — и следующие неоплаченные платежи его серии.</summary>
    public async Task DeletePlannedAsync(PlanContext ctx, Guid id, bool series, CancellationToken ct)
    {
        RequirePlan(ctx);
        var payment = await db.FinancePlannedPayments.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Платёж не найден.");
        if (payment.MatchedAmount > 0)
        {
            throw new FieldConflictException("Платёж сверен с оплатами ДДС — сначала снимите сверку в «AI-финансисте».");
        }

        if (payment.PurchaseOrderId is { } orderId)
        {
            // Те же правила, что в заказе: оплаченное не удаляют; затрата, учтённая в себестоимости принятого, остаётся.
            if (payment.PaidOn is not null)
            {
                throw new FieldConflictException("Платёж по заказу оплачен — сначала снимите отметку об оплате.");
            }

            if (payment.InCost && await db.ProcurementStockDocuments.AnyAsync(d => d.OrderId == orderId && d.Status == ProcurementStockDocumentStatus.Posted, ct))
            {
                throw new FieldConflictException("Затрата уже учтена в себестоимости принятого по заказу — её не удалить.");
            }

            await OrderMoneyEventAsync(ctx, payment, "удалена", ct);
        }
        else
        {
            await ShipmentMoneyEventAsync(ctx, payment, "удалена", ct);
        }

        var remove = new List<FinancePlannedPayment> { payment };
        if (series && payment.SeriesId is { } seriesId)
        {
            remove.AddRange(await db.FinancePlannedPayments
                .Where(p => p.SeriesId == seriesId && p.Id != id && p.Date > payment.Date && p.PaidOn == null && p.MatchedAmount == 0).ToListAsync(ct));
        }

        db.FinancePlannedPayments.RemoveRange(remove);
        Audit(ctx, "finance.planned.delete", "finance.planned", payment.Id, new { payment.Date, payment.Amount, Count = remove.Count });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Платёж по заказу поставщику изменён в календаре — запись в историю заказа и сервисных заявок, чьи позиции в заказе.</summary>
    private async Task OrderMoneyEventAsync(PlanContext ctx, FinancePlannedPayment payment, string what, CancellationToken ct)
    {
        await ShipmentMoneyEventAsync(ctx, payment, what, ct);
        if (payment.PurchaseOrderId is not { } orderId)
        {
            return;
        }

        var number = await db.ProcurementPurchaseOrders.AsNoTracking().Where(o => o.Id == orderId).Select(o => o.Number).FirstAsync(ct);
        var label = payment.CostKind is { } kind ? $"Затрата «{OneBase.Application.Procurement.ProcurementOrderService.CostLabel(kind)}»" : "Оплата поставщику";
        var text = $"{label} {OneBase.Application.Procurement.ProcurementRules.Money(payment.Amount)} {payment.Currency}: {what} (платёжный календарь)";
        db.ProcurementAuditLogs.Add(new ProcurementAuditLog
        {
            DocType = OneBase.Application.Procurement.ProcurementOrderRules.OrderDoc, DocId = orderId, ActorId = ctx.UserId, Action = "payment", Text = text,
        });
        var requestIds = await db.ProcurementPurchaseOrderItems.AsNoTracking().Where(i => i.OrderId == orderId).Select(i => i.RequestItem!.RequestId).Distinct().ToListAsync(ct);
        await serviceSync.AfterProcurementAsync(requestIds, ctx.UserId, CrmServiceEventKind.Ordered, $"Заказ {number}: {text}", "order", orderId, ct);
    }

    private DateOnly PaidDate(DateOnly? paidOn)
    {
        var date = paidOn ?? Today;
        return date <= Today && date.DayNumber >= Today.DayNumber - 3 * 366 ? date : throw new FieldValidationException("Дата оплаты — не в будущем и не раньше трёх лет назад.");
    }

    private void ApplyPlanned(FinancePlannedPayment p, PlannedInput input, bool creating)
    {
        var date = input.Date ?? throw new FieldValidationException("Укажите дату платежа.");
        CheckDate(date, creating ? null : p.Date, "Дата платежа");
        p.Date = date;
        p.Flow = Parse<FinanceFlow>(input.Flow, "Поступление или выплата") ?? p.Flow;
        p.Category = Parse<FinancePaymentCategory>(input.Category, "Статья") ?? p.Category;
        p.Amount = PlanAmount(input.Amount, "Укажите сумму платежа.");
        p.Currency = PlanCurrency(input.Currency ?? p.Currency);
        (p.Counterparty, p.DocumentNumber, p.Note) = (Text(input.Counterparty, 200, "Контрагент"), Text(input.DocumentNumber, 100, "Номер документа"), Text(input.Note, 1000, "Примечание"));
        p.PaidOn = input.PaidOn is null ? null : PaidDate(input.PaidOn);
    }

    // ---------- Кредиты и займы ----------

    private LoanRow LoanRowOf(FinanceLoan loan)
    {
        var today = Today;
        var paid = loan.Payments.Where(p => p.PaidOn != null).ToList();
        var open = loan.Payments.Where(p => p.PaidOn == null).OrderBy(p => p.DueDate).ToList();
        var paidPrincipal = paid.Sum(p => p.Principal);
        var next = open.FirstOrDefault();
        return new LoanRow(loan.Id, loan.Kind.ToString(), loan.Lender, loan.ContractNumber, loan.Currency, loan.Principal, loan.RatePercent, loan.StartDate, loan.EndDate,
            paidPrincipal, loan.Principal - paidPrincipal, paid.Sum(p => p.Interest), open.Sum(p => p.Interest), next?.DueDate, next is null ? null : next.Principal + next.Interest,
            open.Count(p => p.DueDate < today), loan.Notes);
    }

    public async Task<LoanList> LoansAsync(CancellationToken ct)
    {
        var loans = await db.FinanceLoans.AsNoTracking().Include(l => l.Payments).OrderBy(l => l.EndDate).ThenBy(l => l.Lender).ToListAsync(ct);
        var rows = loans.Select(LoanRowOf).ToList();
        var soon = Today.AddDays(30);
        var debts = loans.Where(l => l.Kind != FinanceLoanKind.LoanGiven).ToList();
        var remaining = rows.Where(r => r.Kind != nameof(FinanceLoanKind.LoanGiven)).GroupBy(r => r.Currency).OrderBy(g => g.Key)
            .Select(g => new CrmMoney(g.Key, g.Sum(r => r.Remaining))).Where(m => m.Amount != 0).ToList();
        var next = debts.SelectMany(l => l.Payments.Where(p => p.PaidOn == null && p.DueDate <= soon).Select(p => (l.Currency, Amount: p.Principal + p.Interest)))
            .GroupBy(x => x.Currency).OrderBy(g => g.Key).Select(g => new CrmMoney(g.Key, g.Sum(x => x.Amount))).ToList();
        return new LoanList(rows, remaining, next);
    }

    public async Task<LoanCard> GetLoanAsync(PlanContext ctx, Guid id, CancellationToken ct)
    {
        var loan = await db.FinanceLoans.AsNoTracking().Include(l => l.Payments).FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new FieldNotFoundException("Кредит не найден.");
        var today = Today;
        var payments = loan.Payments.OrderBy(p => p.DueDate).ThenBy(p => p.CreatedAt)
            .Select(p => new LoanPaymentRow(p.Id, p.DueDate, p.Principal, p.Interest, p.Principal + p.Interest, p.PaidOn, p.PaidOn is null && p.DueDate < today)).ToList();
        return new LoanCard(LoanRowOf(loan), payments, ctx.CanEdit);
    }

    public async Task<Guid> CreateLoanAsync(PlanContext ctx, LoanInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var loan = new FinanceLoan { Lender = "", Currency = "UZS", CreatedById = ctx.UserId };
        ApplyLoan(loan, input);
        BuildSchedule(loan, input.Schedule ?? FinancePlanMath.Annuity);
        db.FinanceLoans.Add(loan);
        Audit(ctx, "finance.loan.create", "finance.loan", loan.Id, new { loan.Lender, loan.Principal, loan.Currency, Payments = loan.Payments.Count });
        await db.SaveChangesAsync(ct);
        return loan.Id;
    }

    public async Task UpdateLoanAsync(PlanContext ctx, Guid id, LoanInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var loan = await db.FinanceLoans.Include(l => l.Payments).FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new FieldNotFoundException("Кредит не найден.");
        ApplyLoan(loan, input);
        if (input.Schedule is { } schedule && schedule != FinancePlanMath.None)
        {
            if (loan.Payments.Any(p => p.PaidOn != null))
            {
                throw new FieldConflictException("По кредиту уже есть оплаты — график меняйте построчно.");
            }

            db.FinanceLoanPayments.RemoveRange(loan.Payments);
            loan.Payments.Clear();
            BuildSchedule(loan, schedule);
            db.FinanceLoanPayments.AddRange(loan.Payments);
        }

        loan.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "finance.loan.update", "finance.loan", loan.Id, new { loan.Lender, loan.Principal, loan.Currency, input.Schedule });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteLoanAsync(PlanContext ctx, Guid id, CancellationToken ct)
    {
        RequirePlan(ctx);
        var loan = await db.FinanceLoans.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new FieldNotFoundException("Кредит не найден.");
        db.FinanceLoans.Remove(loan);
        Audit(ctx, "finance.loan.delete", "finance.loan", loan.Id, new { loan.Lender, loan.Principal, loan.Currency });
        await db.SaveChangesAsync(ct);
    }

    private void ApplyLoan(FinanceLoan loan, LoanInput input)
    {
        loan.Kind = Parse<FinanceLoanKind>(input.Kind, "Вид") ?? loan.Kind;
        loan.Lender = Required(input.Lender, 200, "Кредитор");
        loan.ContractNumber = Text(input.ContractNumber, 100, "Номер договора");
        loan.Currency = PlanCurrency(input.Currency);
        loan.Principal = PlanAmount(input.Principal, "Укажите сумму кредита.");
        loan.RatePercent = (input.RatePercent ?? 0) is var rate and >= 0 and <= 100 ? Math.Round(rate, 3) : throw new FieldValidationException("Ставка — от 0 до 100 % годовых.");
        var start = input.StartDate ?? throw new FieldValidationException("Укажите дату выдачи.");
        var end = input.EndDate ?? throw new FieldValidationException("Укажите дату погашения.");
        if (end <= start || end > start.AddYears(30))
        {
            throw new FieldValidationException("Погашение — позже выдачи и не дальше 30 лет.");
        }

        if (Math.Abs(start.DayNumber - Today.DayNumber) > 30 * 366)
        {
            throw new FieldValidationException("Дата выдачи указана неверно.");
        }

        (loan.StartDate, loan.EndDate, loan.Notes) = (start, end, Text(input.Notes, 2000, "Примечание"));
    }

    private static void BuildSchedule(FinanceLoan loan, string schedule)
    {
        if (schedule == FinancePlanMath.None)
        {
            return;
        }

        if (schedule is not (FinancePlanMath.Annuity or FinancePlanMath.Equal or FinancePlanMath.Bullet))
        {
            throw new FieldValidationException("График: annuity, equal, bullet или none.");
        }

        if (FinancePlanMath.Months(loan.StartDate, loan.EndDate) > 360)
        {
            throw new FieldValidationException("График — не больше 360 платежей.");
        }

        // Нулевые платежи (льготный период без процентов) в график не пишем.
        foreach (var x in FinancePlanMath.Schedule(loan.Principal, loan.RatePercent, loan.StartDate, loan.EndDate, schedule).Where(x => x.Principal + x.Interest > 0))
        {
            loan.Payments.Add(new FinanceLoanPayment { LoanId = loan.Id, DueDate = x.Date, Principal = x.Principal, Interest = x.Interest });
        }
    }

    public async Task<Guid> AddLoanPaymentAsync(PlanContext ctx, Guid loanId, LoanPaymentInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var loan = await db.FinanceLoans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId, ct) ?? throw new FieldNotFoundException("Кредит не найден.");
        var payment = new FinanceLoanPayment { LoanId = loanId };
        ApplyLoanPayment(loan, payment, input);
        db.FinanceLoanPayments.Add(payment);
        Audit(ctx, "finance.loan.payment", "finance.loan", loanId, new { payment.DueDate, payment.Principal, payment.Interest });
        await db.SaveChangesAsync(ct);
        return payment.Id;
    }

    public async Task UpdateLoanPaymentAsync(PlanContext ctx, Guid id, LoanPaymentInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var payment = await db.FinanceLoanPayments.Include(p => p.Loan).FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Платёж не найден.");
        ApplyLoanPayment(payment.Loan!, payment, input);
        payment.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "finance.loan.payment", "finance.loan", payment.LoanId, new { payment.DueDate, payment.Principal, payment.Interest, payment.PaidOn });
        await db.SaveChangesAsync(ct);
    }

    public async Task PayLoanPaymentAsync(PlanContext ctx, Guid id, bool paid, DateOnly? paidOn, CancellationToken ct)
    {
        RequirePlan(ctx);
        var payment = await db.FinanceLoanPayments.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Платёж не найден.");
        payment.PaidOn = paid ? PaidDate(paidOn) : null;
        payment.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "finance.loan.paid", "finance.loan", payment.LoanId, new { payment.DueDate, payment.PaidOn });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteLoanPaymentAsync(PlanContext ctx, Guid id, CancellationToken ct)
    {
        RequirePlan(ctx);
        var payment = await db.FinanceLoanPayments.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Платёж не найден.");
        db.FinanceLoanPayments.Remove(payment);
        Audit(ctx, "finance.loan.payment.delete", "finance.loan", payment.LoanId, new { payment.DueDate, payment.Principal, payment.Interest });
        await db.SaveChangesAsync(ct);
    }

    private void ApplyLoanPayment(FinanceLoan loan, FinanceLoanPayment payment, LoanPaymentInput input)
    {
        var due = input.DueDate ?? throw new FieldValidationException("Укажите дату платежа.");
        if (due < loan.StartDate || due > loan.EndDate.AddYears(5))
        {
            throw new FieldValidationException("Дата платежа — от выдачи кредита до пяти лет после погашения.");
        }

        var (principal, interest) = (input.Principal ?? 0, input.Interest ?? 0);
        if (principal < 0 || interest < 0 || principal + interest <= 0 || principal + interest >= MaxValue)
        {
            throw new FieldValidationException("Основной долг и проценты — не меньше нуля, платёж — больше нуля.");
        }

        (payment.DueDate, payment.Principal, payment.Interest) = (due, Math.Round(principal, 2), Math.Round(interest, 2));
        payment.PaidOn = input.PaidOn is null ? null : PaidDate(input.PaidOn);
    }

    // ---------- Бюджет и план-факт ----------

    public async Task<BudgetView> BudgetAsync(PlanContext ctx, int? yearValue, string? organization, CancellationToken ct)
    {
        var today = Today;
        var year = yearValue ?? today.Year;
        if (year < 2000 || year > today.Year + 5)
        {
            throw new FieldValidationException($"Год — от 2000 до {today.Year + 5}.");
        }

        var org = string.IsNullOrWhiteSpace(organization) ? null : organization.Trim();
        var factMonths = year < today.Year ? 12 : year == today.Year ? today.Month : 0;
        var plan = (await db.FinanceBudgetLines.AsNoTracking().Where(b => b.Year == year).ToListAsync(ct)).ToDictionary(b => (b.Article, b.Month), b => b.Amount);
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var turnovers = factMonths == 0
            ? []
            : (await db.OneCEntries.AsNoTracking()
                    .Where(e => !e.IsDeleted && e.Active && e.PeriodDate >= from && e.PeriodDate <= to && (org == null || e.SourceOrganizationId == org)
                                && (e.DebitAccount.StartsWith("9") || e.CreditAccount.StartsWith("9")))
                    .GroupBy(e => new { e.DebitAccount, e.CreditAccount, e.PeriodDate.Month })
                    .Select(g => new { g.Key.DebitAccount, g.Key.CreditAccount, g.Key.Month, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct))
                .Select(x => new FinanceChart.Turnover(x.DebitAccount, x.CreditAccount, new DateOnly(year, x.Month, 1), x.Amount)).ToList();
        var cash = await db.FinanceCashExpenses.AsNoTracking().Where(x => x.Date >= from && x.Date <= to).GroupBy(x => x.Date.Month)
            .Select(g => new { Month = g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Month, x => x.Amount, ct);
        var facts = Enumerable.Range(1, 12).Select(m =>
        {
            if (m > factMonths)
            {
                return null;
            }

            var values = FinanceChart.Pnl(turnovers.Where(t => t.Month.Month == m));
            values["cash_expenses"] = cash.GetValueOrDefault(m);
            values["net_after_cash"] = values["net_profit"] - values["cash_expenses"];
            return values;
        }).ToList();
        var editable = BudgetLines.Where(l => l.Kind != "total").Select(l => l.Code).ToList();
        var plans = Enumerable.Range(1, 12).Select(m =>
        {
            var values = editable.ToDictionary(c => c, c => plan.TryGetValue((c, m), out var v) ? v : (decimal?)null);
            foreach (var (code, value) in FinancePlanMath.Totals(values))
            {
                values[code] = value;
            }

            return values;
        }).ToList();
        var lines = BudgetLines.Select(l =>
        {
            var p = plans.Select(x => x[l.Code]).ToList();
            var f = facts.Select(x => x?[l.Code]).ToList();
            return new BudgetLineView(l.Code, l.Title, l.Kind, l.Kind != "total", p, f, p.Sum(x => x ?? 0), f.Sum(x => x ?? 0), p.Take(factMonths).Sum(x => x ?? 0),
                f.Sum(x => x ?? 0));
        }).ToList();
        return new BudgetView(year, factMonths, lines, plan.Count > 0, ctx.CanEdit);
    }

    public async Task SaveBudgetAsync(PlanContext ctx, BudgetInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        if (input.Year < 2000 || input.Year > Today.Year + 5)
        {
            throw new FieldValidationException($"Год — от 2000 до {Today.Year + 5}.");
        }

        var article = input.Article?.Trim();
        if (article is null || !BudgetLines.Any(l => l.Code == article && l.Kind != "total"))
        {
            throw new FieldValidationException("Статья бюджета не найдена (итоговые строки считаются сами).");
        }

        if (input.Months is not { Count: 12 } months)
        {
            throw new FieldValidationException("Нужны суммы на 12 месяцев.");
        }

        if (months.Any(v => v is { } x && Math.Abs(x) >= MaxValue))
        {
            throw new FieldValidationException("Сумма указана неверно.");
        }

        var existing = await db.FinanceBudgetLines.Where(b => b.Year == input.Year && b.Article == article).ToListAsync(ct);
        db.FinanceBudgetLines.RemoveRange(existing);
        for (var m = 1; m <= 12; m++)
        {
            if (months[m - 1] is { } value)
            {
                db.FinanceBudgetLines.Add(new FinanceBudgetLine { Year = input.Year, Month = m, Article = article, Amount = Math.Round(value, 2) });
            }
        }

        Audit(ctx, "finance.budget.save", "finance.budget", Guid.Empty, new { input.Year, article, Total = months.Sum(v => v ?? 0) });
        await db.SaveChangesAsync(ct);
    }

    // ---------- Наличные расходы ----------

    public async Task<CashExpensePage> SearchCashExpensesAsync(DateOnly? from, DateOnly? to, string? category, Guid? directionId, string? search, int page, int pageSize,
        CancellationToken ct)
    {
        var q = db.FinanceCashExpenses.AsNoTracking();
        if (from is { } f)
        {
            q = q.Where(x => x.Date >= f);
        }

        if (to is { } t)
        {
            q = q.Where(x => x.Date <= t);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var c = category.Trim();
            q = q.Where(x => x.Category == c);
        }

        if (directionId is { } d)
        {
            q = q.Where(x => x.DirectionId == d);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            q = q.Where(x => x.Category.ToLower().Contains(text) || (x.Note != null && x.Note.ToLower().Contains(text)) || (x.PaidBy != null && x.PaidBy.ToLower().Contains(text)));
        }

        var total = await q.CountAsync(ct);
        var amount = await q.SumAsync(x => (decimal?)x.Amount, ct) ?? 0;
        var byCategory = await q.GroupBy(x => x.Category).Select(g => new CashCategoryTotal(g.Key, g.Sum(x => x.Amount), g.Count())).ToListAsync(ct);
        pageSize = Math.Clamp(pageSize, 5, 200);
        page = Math.Max(page, 1);
        var rows = await q.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new CashExpenseRow(x.Id, x.Date, x.Amount, x.Category, x.Direction == null ? null : new CrmRef(x.Direction.Id, x.Direction.Name), x.PaidBy, x.Note,
                x.CreatedBy == null ? null : new CrmRef(x.CreatedBy.Id, x.CreatedBy.FullName)))
            .ToListAsync(ct);
        return new CashExpensePage(rows, total, page, pageSize, amount, byCategory.OrderByDescending(c => c.Amount).ToList());
    }

    public async Task<Guid> CreateCashExpenseAsync(PlanContext ctx, CashExpenseInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var expense = new FinanceCashExpense { Category = "", CreatedById = ctx.UserId };
        await ApplyCashExpenseAsync(expense, input, true, ct);
        db.FinanceCashExpenses.Add(expense);
        Audit(ctx, "finance.cash.create", "finance.cash", expense.Id, new { expense.Date, expense.Amount, expense.Category });
        await db.SaveChangesAsync(ct);
        return expense.Id;
    }

    public async Task UpdateCashExpenseAsync(PlanContext ctx, Guid id, CashExpenseInput input, CancellationToken ct)
    {
        RequirePlan(ctx);
        var expense = await db.FinanceCashExpenses.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Расход не найден.");
        await ApplyCashExpenseAsync(expense, input, false, ct);
        expense.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "finance.cash.update", "finance.cash", expense.Id, new { expense.Date, expense.Amount, expense.Category });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteCashExpenseAsync(PlanContext ctx, Guid id, CancellationToken ct)
    {
        RequirePlan(ctx);
        var expense = await db.FinanceCashExpenses.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Расход не найден.");
        db.FinanceCashExpenses.Remove(expense);
        Audit(ctx, "finance.cash.delete", "finance.cash", expense.Id, new { expense.Date, expense.Amount, expense.Category });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyCashExpenseAsync(FinanceCashExpense expense, CashExpenseInput input, bool creating, CancellationToken ct)
    {
        var date = input.Date ?? Today;
        CheckDate(date, creating ? null : expense.Date, "Дата расхода");
        if (date > Today)
        {
            throw new FieldValidationException("Расход записывается после оплаты — дата не может быть в будущем.");
        }

        expense.Date = date;
        expense.Amount = PlanAmount(input.Amount, "Укажите сумму расхода.");
        expense.Category = Required(input.Category, 100, "Статья");
        expense.DirectionId = await DictionaryAsync(input.DirectionId, CrmDictionaryKind.Direction, "Направление", expense.DirectionId, ct);
        (expense.PaidBy, expense.Note) = (Text(input.PaidBy, 200, "Кто потратил"), Text(input.Note, 2000, "Примечание"));
    }
}
