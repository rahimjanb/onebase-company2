using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Reports;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

public sealed partial class CrmService
{
    // ---------- Сделки ----------

    /// <summary>Воронка (Stage = "board"): завершённые и проигранные сделки — только закрытые за последние 90 дней.</summary>
    public const int BoardClosedDays = 90;

    public async Task<PageResult<CrmDealRow>> SearchDealsAsync(CrmContext ctx, CrmDealSearch s, CancellationToken ct)
    {
        var q = FilterDeals(ctx, s);
        var total = await q.CountAsync(ct);
        var pageSize = Math.Clamp(s.PageSize, 5, 500);
        var page = Math.Max(s.Page, 1);
        var items = await DealRowsAsync(OrderDeals(q, s).Skip((page - 1) * pageSize).Take(pageSize), ct);
        return new PageResult<CrmDealRow>(items, total, page, pageSize);
    }

    /// <summary>
    /// Итоги этапов воронки по тем же отборам, что и список (по умолчанию Stage = "board"): сколько сделок, суммы по валютам (валюты не
    /// складываются, нулевые не показываются), суммы с учётом вероятности и разброс вероятности сделок этапа. Считается по всем сделкам этапа,
    /// а не по загруженным карточкам; этапы — все, по порядку воронки, пустые — с нулём.
    /// </summary>
    public async Task<IReadOnlyList<CrmDealStageTotal>> DealStagesAsync(CrmContext ctx, CrmDealSearch s, CancellationToken ct)
    {
        var groups = await FilterDeals(ctx, s with { Stage = string.IsNullOrWhiteSpace(s.Stage) ? "board" : s.Stage })
            .GroupBy(d => new { d.Stage, d.Currency })
            .Select(g => new
            {
                g.Key.Stage,
                g.Key.Currency,
                Deals = g.Count(),
                Amount = g.Sum(d => d.Amount),
                Weighted = g.Sum(d => d.Amount * d.Probability / 100m),
                MinProbability = g.Min(d => d.Probability),
                MaxProbability = g.Max(d => d.Probability),
            })
            .ToListAsync(ct);
        return CrmStages.Order.Select(stage =>
        {
            var at = groups.Where(g => g.Stage == stage).OrderBy(g => CurrencyRank(g.Currency)).ThenBy(g => g.Currency).ToList();
            return new CrmDealStageTotal(stage.ToString(), at.Sum(g => g.Deals),
                at.Where(g => g.Amount != 0).Select(g => new CrmMoney(g.Currency, g.Amount)).ToList(),
                at.Where(g => g.Weighted != 0).Select(g => new CrmMoney(g.Currency, Math.Round(g.Weighted, 2))).ToList(),
                at.Count == 0 ? null : at.Min(g => g.MinProbability),
                at.Count == 0 ? null : at.Max(g => g.MaxProbability));
        }).ToList();
    }

    /// <summary>«Экспорт» сделок: все сделки по отборам страницы (без постраничности, не больше 20 000) и итоги этапов — Excel.</summary>
    public async Task<AiReportContent> DealsWorkbookAsync(CrmContext ctx, CrmDealSearch s, CancellationToken ct)
    {
        var rows = await DealRowsAsync(OrderDeals(FilterDeals(ctx, s), s).Take(20_000), ct);
        var stages = await DealStagesAsync(ctx, s, ct);
        return CrmDealsExport.Build(rows, stages, s.Stage);
    }

    private static int CurrencyRank(string currency) => Array.IndexOf(Currencies, currency) is var i && i >= 0 ? i : Currencies.Length;

    /// <summary>
    /// Отборы сделок. Stage: пусто или "all" — все; "board" — воронка (завершённые и проигранные — только закрытые за 90 дней); "board:&lt;Этап&gt;" —
    /// один этап воронки (колонка доски) с тем же окном для закрытых; "open", "won", "lost", "closed" — группы этапов; иначе — один этап.
    /// </summary>
    private IQueryable<CrmDeal> FilterDeals(CrmContext ctx, CrmDealSearch s)
    {
        var q = db.CrmDeals.AsNoTracking();
        var (open, won) = (CrmStages.Open, CrmStages.Won);
        var boardSince = Today.AddDays(-BoardClosedDays);
        var scope = s.Stage?.Trim().ToLowerInvariant();
        if (scope is not null && scope.StartsWith("board:", StringComparison.Ordinal))
        {
            var column = Parse<CrmDealStage>(s.Stage!.Trim()[6..], "Этап") ?? throw new FieldValidationException("Этап: укажите этап воронки.");
            q = q.Where(d => d.Stage == column && ((d.Stage != CrmDealStage.Completed && d.Stage != CrmDealStage.Lost) || d.ClosedOn >= boardSince));
        }
        else
        {
            q = scope switch
            {
                null or "" or "all" => q,
                "board" => q.Where(d => (d.Stage != CrmDealStage.Completed && d.Stage != CrmDealStage.Lost) || d.ClosedOn >= boardSince),
                "open" => q.Where(d => open.Contains(d.Stage)),
                "won" => q.Where(d => won.Contains(d.Stage)),
                "lost" => q.Where(d => d.Stage == CrmDealStage.Lost),
                "closed" => q.Where(d => d.Stage == CrmDealStage.Lost || d.Stage == CrmDealStage.Completed),
                _ => Parse<CrmDealStage>(s.Stage, "Этап") is { } stage ? q.Where(d => d.Stage == stage) : q,
            };
        }

        if (s.Mine)
        {
            q = q.Where(d => d.ManagerId == ctx.UserId);
        }
        else if (s.ManagerId is { } manager)
        {
            q = q.Where(d => d.ManagerId == manager);
        }

        if (s.DirectionId is { } direction)
        {
            q = q.Where(d => d.DirectionId == direction);
        }

        if (s.ClientId is { } client)
        {
            q = q.Where(d => d.ClientId == client);
        }

        if (s.Year is { } year)
        {
            var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
            // Выигранные — по году выручки, как в сводке: месяц выручки, без него — дата договора. Остальные — любая ключевая дата в году.
            q = s.Stage?.Trim().ToLowerInvariant() == "won"
                ? q.Where(d => d.RevenueMonth != null ? d.RevenueMonth >= from && d.RevenueMonth <= to : d.ContractDate >= from && d.ContractDate <= to)
                : q.Where(d => (d.ContractDate >= from && d.ContractDate <= to) || (d.ExpectedCloseDate >= from && d.ExpectedCloseDate <= to)
                               || (d.RevenueMonth >= from && d.RevenueMonth <= to) || (d.ClosedOn >= from && d.ClosedOn <= to));
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var text = s.Search.Trim().ToLower();
            q = q.Where(d => d.Title.ToLower().Contains(text) || d.Client!.Name.ToLower().Contains(text) || (d.ContractNumber != null && d.ContractNumber.ToLower().Contains(text)));
        }

        return q;
    }

    /// <summary>
    /// Порядок списка: сумма, срок закрытия, клиент, недавно изменённые; по умолчанию — сначала новые. Равные (например, сделки без суммы)
    /// дальше — по дате и Id: порядок однозначный, и «ещё N» в колонке доски не повторяет и не пропускает сделки.
    /// </summary>
    private static IQueryable<CrmDeal> OrderDeals(IQueryable<CrmDeal> q, CrmDealSearch s) =>
        ((s.Sort, s.Desc) switch
        {
            ("amount", false) => q.OrderBy(d => d.Amount),
            ("amount", true) => q.OrderByDescending(d => d.Amount),
            ("close", false) => q.OrderBy(d => d.ExpectedCloseDate == null).ThenBy(d => d.ExpectedCloseDate),
            ("close", true) => q.OrderBy(d => d.ExpectedCloseDate == null).ThenByDescending(d => d.ExpectedCloseDate),
            ("client", false) => q.OrderBy(d => d.Client!.Name),
            ("client", true) => q.OrderByDescending(d => d.Client!.Name),
            ("updated", _) => q.OrderByDescending(d => d.UpdatedAt ?? d.CreatedAt),
            (_, false) => q.OrderByDescending(d => d.CreatedAt),
            _ => q.OrderBy(d => d.CreatedAt),
        }).ThenByDescending(d => d.CreatedAt).ThenBy(d => d.Id);

    private async Task<List<CrmDealRow>> DealRowsAsync(IQueryable<CrmDeal> q, CancellationToken ct)
    {
        var rows = await q.AsNoTracking().Select(d => new
        {
            d.Id, d.Title, d.Stage, d.Probability, d.Amount, d.Currency, d.Scheme, d.CommissionPercent, d.ExpectedCloseDate, d.ContractDate, d.RevenueMonth, d.UpdatedAt,
            Client = new CrmRef(d.ClientId, d.Client!.Name),
            Direction = d.Direction == null ? null : new CrmRef(d.Direction.Id, d.Direction.Name),
            Manufacturer = d.Manufacturer == null ? null : new CrmRef(d.Manufacturer.Id, d.Manufacturer.Name),
            Manager = d.Manager == null ? null : new CrmRef(d.Manager.Id, d.Manager.FullName),
            Step = db.CrmActivities.Where(a => a.DealId == d.Id && a.NextStep != null && a.NextStepDoneAt == null)
                .OrderBy(a => a.NextStepDue).Select(a => new { a.NextStep, a.NextStepDue }).FirstOrDefault(),
        }).ToListAsync(ct);
        var today = Today;
        return rows.Select(r => new CrmDealRow(r.Id, r.Title, r.Client, r.Stage.ToString(), r.Probability, r.Amount, r.Currency, r.Scheme.ToString(),
            Commission(r.Scheme, r.Amount, r.CommissionPercent),
            r.Direction, r.Manufacturer, r.Manager, r.ExpectedCloseDate, r.ContractDate, r.RevenueMonth, r.Step?.NextStep, r.Step?.NextStepDue,
            r.Step?.NextStepDue < today, r.UpdatedAt)).ToList();
    }

    /// <summary>Комиссия продавца в валюте сделки — только по прямому договору.</summary>
    private static decimal? Commission(CrmDealScheme scheme, decimal amount, decimal? percent) =>
        scheme == CrmDealScheme.Direct && percent is { } p ? Math.Round(amount * p / 100m, 2) : null;

    public async Task<CrmDealCard> GetDealAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var d = await db.CrmDeals.AsNoTracking()
                    .Include(x => x.Client).Include(x => x.Direction).Include(x => x.Manufacturer).Include(x => x.Manager).Include(x => x.LossReason).Include(x => x.Payments)
                    .FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new FieldNotFoundException("Сделка не найдена.");
        var today = Today;
        var payments = d.Payments.OrderBy(p => p.DueDate)
            .Select(p => new CrmPaymentRow(p.Id, p.DueDate, p.Amount, p.PaidOn, p.PaidAmount, p.Note, p.PaidOn is null && p.DueDate < today)).ToList();
        var activities = await ActivityRowsAsync(ctx, db.CrmActivities.Where(a => a.DealId == id).OrderByDescending(a => a.Date).ThenByDescending(a => a.CreatedAt), ct);
        var equipment = await EquipmentRowsAsync(db.CrmEquipment.Where(e => e.DealId == id).OrderBy(e => e.Model), ct);
        return new CrmDealCard(d.Id, d.Title, new CrmRef(d.ClientId, d.Client!.Name), d.Stage.ToString(), d.Probability, d.Amount, d.Currency, d.Scheme.ToString(),
            d.CommissionPercent, Commission(d.Scheme, d.Amount, d.CommissionPercent), d.ExchangeRate, Ref(d.DirectionId, d.Direction?.Name), Ref(d.ManufacturerId, d.Manufacturer?.Name),
            Ref(d.ManagerId, d.Manager?.FullName), d.ExpectedCloseDate, d.ContractDate, d.ContractNumber, d.PrepaymentDate, d.ShipmentDate, d.InstallationDate,
            d.RevenueMonth, Ref(d.LossReasonId, d.LossReason?.Name), d.LossComment, d.Notes, d.ClosedOn, d.CreatedAt, CanEdit(ctx, d.ManagerId),
            d.Payments.Sum(p => p.Amount), d.Payments.Sum(p => p.PaidAmount ?? (p.PaidOn is null ? 0 : p.Amount)), payments, activities, equipment);
    }

    public async Task<Guid> CreateDealAsync(CrmContext ctx, CrmDealInput input, CancellationToken ct)
    {
        var deal = new CrmDeal { Title = "", Currency = "EUR", CreatedById = ctx.UserId, Stage = CrmDealStage.Lead };
        await ApplyDealAsync(ctx, deal, input, true, ct);
        db.CrmDeals.Add(deal);
        Audit(ctx, "crm.deal.create", "crm.deal", deal.Id, new { deal.Title, Stage = deal.Stage.ToString(), deal.Amount, deal.Currency });
        await db.SaveChangesAsync(ct);
        return deal.Id;
    }

    public async Task UpdateDealAsync(CrmContext ctx, Guid id, CrmDealInput input, CancellationToken ct)
    {
        var deal = await db.CrmDeals.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Сделка не найдена.");
        RequireEdit(ctx, deal.ManagerId, "Сделку");
        await ApplyDealAsync(ctx, deal, input, false, ct);
        deal.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.deal.update", "crm.deal", deal.Id, new { deal.Title, Stage = deal.Stage.ToString(), deal.Amount, deal.Currency });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Смена этапа (канбан): вероятность — по этапу, даты этапа заполняются сегодняшней, если пусты; «Проиграна» — с причиной.</summary>
    public async Task MoveDealAsync(CrmContext ctx, Guid id, CrmStageInput input, CancellationToken ct)
    {
        var deal = await db.CrmDeals.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Сделка не найдена.");
        RequireEdit(ctx, deal.ManagerId, "Сделку");
        var stage = Parse<CrmDealStage>(input.Stage, "Этап") ?? throw new FieldValidationException("Укажите этап.");
        var before = deal.Stage;
        var lossReason = await DictionaryAsync(input.LossReasonId, CrmDictionaryKind.LossReason, "Причина проигрыша", deal.LossReasonId, ct);
        await ApplyStageAsync(deal, stage, null, lossReason, Text(input.LossComment, 1000, "Комментарий к проигрышу"), ct);
        deal.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.deal.stage", "crm.deal", deal.Id, new { From = before.ToString(), To = stage.ToString() });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyDealAsync(CrmContext ctx, CrmDeal deal, CrmDealInput input, bool creating, CancellationToken ct)
    {
        var clientId = input.ClientId ?? throw new FieldValidationException("Выберите клиента.");
        if (clientId != deal.ClientId && !await db.CrmClients.AnyAsync(c => c.Id == clientId, ct))
        {
            throw new FieldValidationException("Клиент не найден.");
        }

        var title = Required(input.Title, 300, "Название сделки");
        var stage = Parse<CrmDealStage>(input.Stage, "Этап") ?? deal.Stage;
        var amount = input.Amount ?? 0;
        if (amount < 0)
        {
            throw new FieldValidationException("Сумма сделки не может быть отрицательной.");
        }

        var currency = input.Currency?.Trim().ToUpperInvariant() ?? deal.Currency;
        if (!Currencies.Contains(currency))
        {
            throw new FieldValidationException($"Валюта — одна из: {string.Join(", ", Currencies)}.");
        }

        // Тип договора не передан (старые клиенты API) — прежний; но комиссия бывает только у прямого договора.
        var scheme = Parse<CrmDealScheme>(input.Scheme, "Тип договора")
                     ?? (input.CommissionPercent is not null ? CrmDealScheme.Direct : deal.Scheme);
        var commission = scheme == CrmDealScheme.Direct ? input.CommissionPercent : null;
        if (commission is < 0 or > 100)
        {
            throw new FieldValidationException("Комиссия — от 0 до 100 %.");
        }

        if (input.ExchangeRate is <= 0)
        {
            throw new FieldValidationException("Курс должен быть больше нуля.");
        }

        if (input.Probability is < 0 or > 100)
        {
            throw new FieldValidationException("Вероятность — от 0 до 100 %.");
        }

        var direction = await DictionaryAsync(input.DirectionId, CrmDictionaryKind.Direction, "Направление", deal.DirectionId, ct);
        var manufacturer = await DictionaryAsync(input.ManufacturerId, CrmDictionaryKind.Manufacturer, "Производитель", deal.ManufacturerId, ct);
        var lossReason = await DictionaryAsync(input.LossReasonId, CrmDictionaryKind.LossReason, "Причина проигрыша", deal.LossReasonId, ct);
        var manager = await ManagerAsync(ctx, input.ManagerId, deal.ManagerId, creating, ct);
        var (contractNumber, lossComment, notes) = (Text(input.ContractNumber, 100, "Номер договора"), Text(input.LossComment, 1000, "Комментарий к проигрышу"),
            Text(input.Notes, 4000, "Примечание"));

        (deal.ClientId, deal.Title, deal.Amount, deal.Currency, deal.Scheme, deal.CommissionPercent, deal.ExchangeRate) =
            (clientId, title, amount, currency, scheme, commission, input.ExchangeRate);
        (deal.DirectionId, deal.ManufacturerId, deal.ManagerId, deal.ContractNumber, deal.Notes) = (direction, manufacturer, manager, contractNumber, notes);
        (deal.ExpectedCloseDate, deal.ContractDate, deal.PrepaymentDate, deal.ShipmentDate, deal.InstallationDate) =
            (input.ExpectedCloseDate, input.ContractDate, input.PrepaymentDate, input.ShipmentDate, input.InstallationDate);
        deal.RevenueMonth = input.RevenueMonth is { } month ? new DateOnly(month.Year, month.Month, 1) : null;
        var probability = input.Probability ?? (creating || stage != deal.Stage ? null : deal.Probability);
        await ApplyStageAsync(deal, stage, probability, lossReason, lossComment, ct, creating);
    }

    /// <summary>
    /// Этап сделки и всё, что из него следует: вероятность (не задана — по этапу), даты договора и этапа исполнения (пустые — сегодня),
    /// закрытие (завершена или проиграна — дата закрытия), причина проигрыша (обязательна для «Проиграна», у других этапов очищается),
    /// клиент выигранной сделки становится действующим.
    /// </summary>
    private async Task ApplyStageAsync(CrmDeal deal, CrmDealStage stage, int? probability, Guid? lossReason, string? lossComment, CancellationToken ct, bool creating = false)
    {
        if (stage == CrmDealStage.Lost && lossReason is null && lossComment is null)
        {
            throw new FieldValidationException("Укажите причину проигрыша.");
        }

        var changed = creating || stage != deal.Stage;
        deal.Stage = stage;
        deal.Probability = probability ?? (changed ? CrmStages.Probability(stage) : deal.Probability);
        (deal.LossReasonId, deal.LossComment) = stage == CrmDealStage.Lost ? (lossReason, lossComment) : (null, null);
        var today = Today;
        if (CrmStages.IsWon(stage))
        {
            deal.ContractDate ??= today;
        }

        switch (stage)
        {
            case CrmDealStage.Prepayment:
                deal.PrepaymentDate ??= today;
                break;
            case CrmDealStage.Shipment:
                deal.ShipmentDate ??= today;
                break;
            case CrmDealStage.Installation:
                deal.InstallationDate ??= today;
                break;
        }

        deal.ClosedOn = stage is CrmDealStage.Completed or CrmDealStage.Lost ? deal.ClosedOn ?? today : null;
        if (changed && CrmStages.IsWon(stage))
        {
            var client = await db.CrmClients.FirstOrDefaultAsync(c => c.Id == deal.ClientId, ct);
            if (client is { Status: not CrmClientStatus.Active })
            {
                client.Status = CrmClientStatus.Active;
                client.UpdatedAt = clock.GetUtcNow();
            }
        }
    }

    /// <summary>Удаление сделки — руководитель; история по ней остаётся у клиента (без ссылки на сделку), оборудование — без ссылки на сделку.</summary>
    public async Task DeleteDealAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        RequireManage(ctx);
        var deal = await db.CrmDeals.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Сделка не найдена.");
        db.CrmDeals.Remove(deal);
        Audit(ctx, "crm.deal.delete", "crm.deal", deal.Id, new { deal.Title, deal.Amount, deal.Currency });
        await db.SaveChangesAsync(ct);
    }

    // ---------- График платежей ----------

    public async Task<Guid> AddPaymentAsync(CrmContext ctx, Guid dealId, CrmPaymentInput input, CancellationToken ct)
    {
        var deal = await db.CrmDeals.FirstOrDefaultAsync(x => x.Id == dealId, ct) ?? throw new FieldNotFoundException("Сделка не найдена.");
        RequireEdit(ctx, deal.ManagerId, "Сделку");
        var payment = new CrmDealPayment { DealId = dealId };
        ApplyPayment(payment, input);
        db.CrmDealPayments.Add(payment);
        Audit(ctx, "crm.payment.create", "crm.deal", dealId, new { payment.DueDate, payment.Amount });
        await db.SaveChangesAsync(ct);
        return payment.Id;
    }

    public async Task UpdatePaymentAsync(CrmContext ctx, Guid id, CrmPaymentInput input, CancellationToken ct)
    {
        var payment = await db.CrmDealPayments.Include(p => p.Deal).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Платёж не найден.");
        RequireEdit(ctx, payment.Deal!.ManagerId, "Сделку");
        ApplyPayment(payment, input);
        payment.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.payment.update", "crm.deal", payment.DealId, new { payment.DueDate, payment.Amount, payment.PaidOn, payment.PaidAmount });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeletePaymentAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var payment = await db.CrmDealPayments.Include(p => p.Deal).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Платёж не найден.");
        RequireEdit(ctx, payment.Deal!.ManagerId, "Сделку");
        db.CrmDealPayments.Remove(payment);
        Audit(ctx, "crm.payment.delete", "crm.deal", payment.DealId, new { payment.DueDate, payment.Amount });
        await db.SaveChangesAsync(ct);
    }

    private static void ApplyPayment(CrmDealPayment payment, CrmPaymentInput input)
    {
        var due = input.DueDate ?? throw new FieldValidationException("Укажите срок платежа.");
        var amount = input.Amount ?? throw new FieldValidationException("Укажите сумму платежа.");
        if (amount <= 0 || input.PaidAmount is < 0)
        {
            throw new FieldValidationException("Сумма платежа должна быть больше нуля.");
        }

        if (input.PaidAmount is > 0 && input.PaidOn is null)
        {
            throw new FieldValidationException("Укажите дату оплаты.");
        }

        (payment.DueDate, payment.Amount, payment.PaidOn, payment.Note) = (due, amount, input.PaidOn, Text(input.Note, 500, "Примечание"));
        payment.PaidAmount = input.PaidOn is null ? null : input.PaidAmount ?? amount;
    }
}
