using Microsoft.EntityFrameworkCore;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Domain.Crm;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

// Обязательства (Committed) — плановые платежи платёжного календаря с юрлицом и статьёй ДДС; сверка с подтверждёнными оплатами: частичная,
// несколько оплат на одно обязательство и одна оплата на несколько. Сверка — в транзакции с блокировкой строк: обязательство не закрыть дважды.
public sealed partial class CashFlowService
{
    /// <summary>Обязательство видно: с юрлицом — по доступу к нему; без юрлица — сотруднику с правом «Финансы» (как в платёжном календаре).</summary>
    private static bool CanSee(FinanceAgentActor actor, FinancePlannedPayment p) =>
        p.LegalEntityId is { } e ? actor.Can(e, FinanceLegalEntityAccessLevel.View) : actor.CanReadFinance;

    private IQueryable<FinancePlannedPayment> Obligations(FinanceAgentActor actor, IReadOnlyCollection<Guid> scope, bool unassigned)
    {
        var withUnassigned = unassigned && actor.CanReadFinance;
        return db.FinancePlannedPayments.AsNoTracking()
            .Where(p => (p.LegalEntityId != null && scope.Contains(p.LegalEntityId.Value)) || (withUnassigned && p.LegalEntityId == null));
    }

    private ObligationView ObligationOf(FinancePlannedPayment p, string? entity, string? item, int matches)
    {
        var remaining = p.PaidOn is null ? Math.Max(p.Amount - p.MatchedAmount, 0) : 0;
        var status = p.MatchedAmount >= p.Amount ? "matched" : p.PaidOn is not null ? "paid" : p.MatchedAmount > 0 ? "partial" : "open";
        return new ObligationView(p.Id, p.Date, Code(p.Flow), Code(p.Category), p.Amount, p.Currency, p.MatchedAmount, remaining, status, p.PaidOn,
            remaining > 0 && p.Date < Today, p.Counterparty, p.CounterpartyInn, p.DocumentNumber, p.Note, p.LegalEntityId, entity, p.CashFlowItemId, item,
            p.PurchaseOrderId is not null, matches);
    }

    public async Task<ObligationPage> ObligationsAsync(Guid userId, ObligationSearch s, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var q = Obligations(actor, Scope(actor, s.LegalEntityId), s.LegalEntityId is null);
        if (Parse<FinanceFlow>(s.Flow, "Поступление или выплата") is { } flow)
        {
            q = q.Where(p => p.Flow == flow);
        }

        if (s.From is { } from)
        {
            q = q.Where(p => p.Date >= from);
        }

        if (s.To is { } to)
        {
            q = q.Where(p => p.Date <= to);
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var like = Like(s.Search);
            q = q.Where(p => (p.Counterparty != null && EF.Functions.ILike(p.Counterparty, like)) || (p.DocumentNumber != null && EF.Functions.ILike(p.DocumentNumber, like))
                             || (p.Note != null && EF.Functions.ILike(p.Note, like)));
        }

        var today = Today;
        q = s.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "open" => q.Where(p => p.PaidOn == null && p.MatchedAmount < p.Amount),
            "partial" => q.Where(p => p.PaidOn == null && p.MatchedAmount > 0 && p.MatchedAmount < p.Amount),
            "overdue" => q.Where(p => p.PaidOn == null && p.MatchedAmount < p.Amount && p.Date < today),
            "closed" => q.Where(p => p.PaidOn != null || p.MatchedAmount >= p.Amount),
            "all" => q,
            _ => throw new FieldValidationException("Статус: open, partial, overdue, closed или all."),
        };
        var open = await q.Where(p => p.PaidOn == null && p.MatchedAmount < p.Amount).GroupBy(p => new { p.Flow, p.Currency })
            .Select(g => new { g.Key.Flow, g.Key.Currency, Amount = g.Sum(p => p.Amount - p.MatchedAmount) }).ToListAsync(ct);
        var rates = await RatesAsync([], today, today, ct);
        var missing = new SortedSet<string>();
        decimal Uzs(FinanceFlow f) => open.Where(x => x.Flow == f).Sum(x =>
        {
            if (rates.Plan(x.Amount, x.Currency) is { } v)
            {
                return v;
            }

            missing.Add(x.Currency);
            return 0;
        });
        var (inUzs, outUzs) = (Uzs(FinanceFlow.In), Uzs(FinanceFlow.Out));
        var total = await q.CountAsync(ct);
        var closed = s.Status?.Trim().ToLowerInvariant() == "closed";
        var ordered = closed ? q.OrderByDescending(p => p.Date).ThenByDescending(p => p.CreatedAt) : q.OrderBy(p => p.Date).ThenBy(p => p.CreatedAt);
        var rows = await ordered.Skip(Math.Max(s.Skip, 0)).Take(Math.Clamp(s.Take, 1, 200))
            .Select(p => new { P = p, Entity = p.LegalEntity!.Name, Item = p.CashFlowItem!.Name, Matches = db.PaymentMatches.Count(m => m.PlannedPaymentId == p.Id) })
            .ToListAsync(ct);
        return new ObligationPage(rows.Select(r => ObligationOf(r.P, r.P.LegalEntityId is null ? null : r.Entity, r.P.CashFlowItemId is null ? null : r.Item, r.Matches)).ToList(),
            total, inUzs, outUzs, missing.ToList());
    }

    public async Task<ObligationCard> ObligationAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var row = await db.FinancePlannedPayments.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new { P = p, Entity = p.LegalEntity!.Name, Item = p.CashFlowItem!.Name }).FirstOrDefaultAsync(ct);
        if (row is null || !CanSee(actor, row.P))
        {
            throw new FieldNotFoundException("Обязательство не найдено.");
        }

        var matches = await MatchViewsAsync(db.PaymentMatches.AsNoTracking().Where(m => m.PlannedPaymentId == id), ct);
        var p = row.P;
        var candidates = p.PaidOn is null && p.MatchedAmount < p.Amount ? await MatchCandidatesAsync(actor, p, ct) : [];
        return new ObligationCard(ObligationOf(p, p.LegalEntityId is null ? null : row.Entity, p.CashFlowItemId is null ? null : row.Item, matches.Count), matches, candidates);
    }

    /// <summary>Новое обязательство (плановый платёж календаря) со статьёй ДДС и юрлицом — право «Финансы: план».</summary>
    public async Task<Guid> CreateObligationAsync(Guid userId, ObligationInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        if (input.LegalEntityId is { } entityId)
        {
            Require(actor, entityId, FinanceLegalEntityAccessLevel.View);
        }

        var date = input.Date ?? throw new FieldValidationException("Укажите дату платежа.");
        if (date < Today.AddYears(-3) || date > Today.AddYears(3))
        {
            throw new FieldValidationException("Дата платежа — не дальше трёх лет от сегодня.");
        }

        var flow = Parse<FinanceFlow>(input.Flow, "Поступление или выплата") ?? throw new FieldValidationException("Укажите: поступление или выплата.");
        var currency = input.Currency?.Trim().ToUpperInvariant() is { } c && CrmService.Currencies.Contains(c)
            ? c
            : throw new FieldValidationException($"Валюта — одна из: {string.Join(", ", CrmService.Currencies)}.");
        if (input.ItemId is { } itemId)
        {
            await CheckObligationItemAsync(input.LegalEntityId, itemId, flow, ct);
        }

        var payment = new FinancePlannedPayment
        {
            Date = date, Flow = flow,
            Category = Parse<FinancePaymentCategory>(input.Category, "Статья календаря") ?? (flow == FinanceFlow.In ? FinancePaymentCategory.Customer : FinancePaymentCategory.Other),
            Amount = Amount(input.Amount, "Обязательство"), Currency = currency, Counterparty = Optional(input.Counterparty, 200, "Контрагент"),
            CounterpartyInn = InnOf(input.CounterpartyInn), DocumentNumber = Optional(input.DocumentNumber, 100, "Номер документа"), Note = Optional(input.Note, 1000, "Примечание"),
            LegalEntityId = input.LegalEntityId, CashFlowItemId = input.ItemId, CreatedById = userId, CreatedAt = Now,
        };
        db.FinancePlannedPayments.Add(payment);
        await db.SaveChangesAsync(ct);
        await AuditAsync(userId, "cashflow.obligation.created", "finance.planned", payment.Id,
            new { payment.Date, Flow = Code(flow), payment.Amount, payment.Currency, payment.LegalEntityId, payment.CashFlowItemId }, ct);
        return payment.Id;
    }

    /// <summary>Юрлицо, статья ДДС и ИНН имеющегося планового платежа (в том числе по заказу поставщику) — право «Финансы: план».</summary>
    public async Task SetObligationDetailsAsync(Guid userId, Guid id, ObligationDetailsInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        RequirePlan(actor);
        var payment = await db.FinancePlannedPayments.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (payment is null || !CanSee(actor, payment))
        {
            throw new FieldNotFoundException("Обязательство не найдено.");
        }

        if (input.LegalEntityId is { } entityId)
        {
            Require(actor, entityId, FinanceLegalEntityAccessLevel.View);
        }

        if (input.LegalEntityId != payment.LegalEntityId
            && await db.PaymentMatches.AnyAsync(m => m.PlannedPaymentId == id && m.Operation!.LegalEntityId != input.LegalEntityId, ct))
        {
            throw new FieldConflictException("Обязательство сверено с оплатами другого юрлица — сначала снимите сверку.");
        }

        if (input.ItemId is { } itemId && itemId != payment.CashFlowItemId)
        {
            await CheckObligationItemAsync(input.LegalEntityId, itemId, payment.Flow, ct);
        }

        var before = new { payment.LegalEntityId, payment.CashFlowItemId, payment.CounterpartyInn };
        payment.LegalEntityId = input.LegalEntityId;
        payment.CashFlowItemId = input.ItemId;
        payment.CounterpartyInn = InnOf(input.CounterpartyInn);
        payment.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        await AuditAsync(userId, "cashflow.obligation.updated", "finance.planned", id,
            new { before, after = new { payment.LegalEntityId, payment.CashFlowItemId, payment.CounterpartyInn } }, ct);
    }

    private async Task CheckObligationItemAsync(Guid? legalEntityId, Guid itemId, FinanceFlow flow, CancellationToken ct)
    {
        var item = await db.CashFlowItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct) ?? throw new FieldNotFoundException("Статья не найдена.");
        if (item.LegalEntityId is { } own && own != legalEntityId)
        {
            throw new FieldValidationException($"Статья «{item.Name}» — только для своего юрлица.");
        }

        if (!item.Active)
        {
            throw new FieldValidationException($"Статья «{item.Name}» выключена.");
        }

        if (!CashFlowClassifier.Fits(item.Kind, flow == FinanceFlow.In ? CashFlowDirection.In : CashFlowDirection.Out))
        {
            throw new FieldValidationException($"Статья «{item.Name}» не подходит к {(flow == FinanceFlow.In ? "поступлению" : "выплате")}.");
        }
    }

    private static Task<List<PaymentMatchView>> MatchViewsAsync(IQueryable<PaymentMatch> query, CancellationToken ct) =>
        query.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new PaymentMatchView(m.Id, m.PlannedPaymentId, m.OperationId, m.Amount, m.PlannedPayment!.Currency, m.OperationAmount, m.Operation!.Currency,
                m.Operation.Date, m.PlannedPayment.Date, m.Operation.Counterparty ?? m.PlannedPayment.Counterparty, m.Operation.Purpose, m.PlannedPayment.DocumentNumber,
                m.CreatedBy!.FullName, m.CreatedAt))
            .ToListAsync(ct);

    // ---------- Кандидаты ----------

    private static (int Score, string Reason) Score(decimal remaining, decimal amount, string currency, DateOnly date, string? counterparty, string? inn, string? document,
        decimal opUnmatched, decimal opAmount, string opCurrency, DateOnly opDate, string? opCounterparty, string? opInn, string? opPurpose, string? opDocument)
    {
        var score = 0;
        var reasons = new List<string>();
        if (currency == opCurrency)
        {
            if (opUnmatched == remaining)
            {
                score += 50;
                reasons.Add("сумма = остатку");
            }
            else if (opAmount == amount)
            {
                score += 40;
                reasons.Add("сумма = обязательству");
            }
            else if (opUnmatched < remaining)
            {
                score += 10;
                reasons.Add("частичная оплата");
            }
        }

        if (CashFlowText.Inn(inn) is { } i && i == CashFlowText.Inn(opInn))
        {
            score += 40;
            reasons.Add("ИНН");
        }
        else
        {
            var a = CashFlowText.CounterpartyKey(counterparty);
            var b = CashFlowText.CounterpartyKey(opCounterparty);
            if (a.Length > 0 && b.Length > 0 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal)))
            {
                score += 30;
                reasons.Add("контрагент");
            }
        }

        if (document is { Length: >= 3 } doc)
        {
            var d = CashFlowText.Normalize(doc);
            if (d.Length > 0 && (CashFlowText.Normalize(opPurpose).Contains(d, StringComparison.Ordinal) || CashFlowText.Normalize(opDocument) == d))
            {
                score += 25;
                reasons.Add("номер документа");
            }
        }

        var days = Math.Abs(opDate.DayNumber - date.DayNumber);
        if (days <= 7)
        {
            score += 10;
            reasons.Add("дата рядом");
        }
        else if (days <= 31)
        {
            score += 5;
        }

        return (score, string.Join(", ", reasons));
    }

    private const int MinScore = 40;

    /// <summary>Оплаты для обязательства: подтверждённые, с несверенным остатком, того же направления, юрлица обязательства (без юрлица — любого
    /// доступного с правом подтверждения), дата — за 120 дней до срока и до 180 после.</summary>
    private async Task<List<MatchCandidateView>> MatchCandidatesAsync(FinanceAgentActor actor, FinancePlannedPayment p, CancellationToken ct)
    {
        var entities = (p.LegalEntityId is { } e ? [e] : actor.Entities.Keys).Where(x => actor.Can(x, FinanceLegalEntityAccessLevel.Approve)).ToList();
        if (entities.Count == 0)
        {
            return [];
        }

        var direction = p.Flow == FinanceFlow.In ? CashFlowDirection.In : CashFlowDirection.Out;
        var (from, to) = (p.Date.AddDays(-120), p.Date.AddDays(180));
        var ops = await db.CashFlowOperations.AsNoTracking()
            .Where(o => entities.Contains(o.LegalEntityId) && o.DeletedAt == null && o.Status == CashFlowOperationStatus.Confirmed && o.Direction == direction
                        && o.MatchedAmount < o.Amount && o.Date >= from && o.Date <= to)
            .Select(o => new { o.Id, o.Date, o.Amount, o.Currency, o.MatchedAmount, o.Counterparty, o.CounterpartyInn, o.Purpose, o.DocumentNumber, Entity = o.LegalEntity!.Name })
            .ToListAsync(ct);
        var remaining = p.Amount - p.MatchedAmount;
        return ops.Select(o => (o, s: Score(remaining, p.Amount, p.Currency, p.Date, p.Counterparty, p.CounterpartyInn, p.DocumentNumber, o.Amount - o.MatchedAmount, o.Amount,
                o.Currency, o.Date, o.Counterparty, o.CounterpartyInn, o.Purpose, o.DocumentNumber)))
            .Where(x => x.s.Score >= MinScore).OrderByDescending(x => x.s.Score).ThenBy(x => Math.Abs(x.o.Date.DayNumber - p.Date.DayNumber)).Take(15)
            .Select(x => new MatchCandidateView(x.o.Id, x.o.Date, x.o.Amount, x.o.Currency, x.o.Amount - x.o.MatchedAmount, x.o.Counterparty, x.o.Purpose, x.o.DocumentNumber,
                x.o.Entity, x.s.Score, x.s.Reason))
            .ToList();
    }

    /// <summary>Обязательства для оплаты: открытые, того же направления, юрлица операции (или без юрлица — сотруднику с правом «Финансы»).</summary>
    private async Task<List<ObligationCandidateView>> ObligationCandidatesAsync(FinanceAgentActor actor, CashFlowOperation op, CancellationToken ct)
    {
        var flow = op.Direction == CashFlowDirection.In ? FinanceFlow.In : FinanceFlow.Out;
        var (from, to) = (op.Date.AddDays(-180), op.Date.AddDays(120));
        var unassigned = actor.CanReadFinance;
        var rows = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => (p.LegalEntityId == op.LegalEntityId || (unassigned && p.LegalEntityId == null)) && p.PaidOn == null && p.MatchedAmount < p.Amount && p.Flow == flow
                        && p.Date >= from && p.Date <= to)
            .ToListAsync(ct);
        var unmatched = op.Amount - op.MatchedAmount;
        return rows.Select(p => (p, s: Score(p.Amount - p.MatchedAmount, p.Amount, p.Currency, p.Date, p.Counterparty, p.CounterpartyInn, p.DocumentNumber, unmatched, op.Amount,
                op.Currency, op.Date, op.Counterparty, op.CounterpartyInn, op.Purpose, op.DocumentNumber)))
            .Where(x => x.s.Score >= MinScore).OrderByDescending(x => x.s.Score).ThenBy(x => Math.Abs(x.p.Date.DayNumber - op.Date.DayNumber)).Take(15)
            .Select(x => new ObligationCandidateView(x.p.Id, x.p.Date, x.p.Amount - x.p.MatchedAmount, x.p.Currency, x.p.Counterparty, x.p.DocumentNumber, x.p.Note, x.s.Score,
                x.s.Reason))
            .ToList();
    }

    // ---------- Сверка ----------

    /// <summary>
    /// Связать подтверждённую оплату с обязательством. Сумма — в валюте обязательства (пусто — сколько можно закрыть при одной валюте) и в
    /// валюте оплаты (при разных валютах обязательна). Обе стороны блокируются (SELECT … FOR UPDATE) в одной транзакции: две одновременные
    /// сверки не закроют больше остатка. Полностью закрытое обязательство получает дату оплаты.
    /// </summary>
    public async Task<Guid> MatchAsync(Guid userId, PaymentMatchInput input, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (payment, op) = await LockAsync(input.PlannedPaymentId, input.OperationId, ct);
        if (payment is null || !CanSee(actor, payment))
        {
            throw new FieldNotFoundException("Обязательство не найдено.");
        }

        if (op is null || op.DeletedAt is not null || !actor.Can(op.LegalEntityId, FinanceLegalEntityAccessLevel.View))
        {
            throw new FieldNotFoundException("Операция не найдена.");
        }

        Require(actor, op.LegalEntityId, FinanceLegalEntityAccessLevel.Approve);
        if (op.Status != CashFlowOperationStatus.Confirmed)
        {
            throw new FieldConflictException("Сверять можно только подтверждённую оплату.");
        }

        if (payment.LegalEntityId is { } entity && entity != op.LegalEntityId)
        {
            throw new FieldValidationException("Обязательство другого юрлица.");
        }

        if ((payment.Flow == FinanceFlow.In) != (op.Direction == CashFlowDirection.In))
        {
            throw new FieldValidationException(payment.Flow == FinanceFlow.In ? "Поступление по обязательству закрывают поступлением." : "Выплату закрывают списанием.");
        }

        if (payment.PaidOn is not null)
        {
            throw new FieldConflictException(payment.MatchedAmount >= payment.Amount
                ? "Обязательство уже закрыто оплатами."
                : "Обязательство отмечено оплаченным вручную — снимите отметку в платёжном календаре и сверьте с оплатой.");
        }

        var remaining = payment.Amount - payment.MatchedAmount;
        var unmatched = op.Amount - op.MatchedAmount;
        if (remaining <= 0)
        {
            throw new FieldConflictException("Обязательство уже закрыто оплатами.");
        }

        if (unmatched <= 0)
        {
            throw new FieldConflictException("Оплата уже полностью сверена.");
        }

        decimal amount, opAmount;
        if (payment.Currency == op.Currency)
        {
            amount = input.Amount is { } a ? Amount(a, "Сумма сверки") : Math.Min(remaining, unmatched);
            if (input.OperationAmount is { } oa && oa != amount)
            {
                throw new FieldValidationException("Валюта одна: сумма в валюте оплаты равна сумме в валюте обязательства.");
            }

            opAmount = amount;
        }
        else
        {
            if (input.Amount is null || input.OperationAmount is null)
            {
                throw new FieldValidationException($"Валюты разные ({payment.Currency} и {op.Currency}): укажите сумму в валюте обязательства и в валюте оплаты.");
            }

            amount = Amount(input.Amount, "Сумма в валюте обязательства");
            opAmount = Amount(input.OperationAmount, "Сумма в валюте оплаты");
        }

        if (amount > remaining)
        {
            throw new FieldConflictException($"Остаток обязательства — {Money(remaining)} {payment.Currency}: больше не закрыть.");
        }

        if (opAmount > unmatched)
        {
            throw new FieldConflictException($"Несверенный остаток оплаты — {Money(unmatched)} {op.Currency}: больше не связать.");
        }

        if (await db.PaymentMatches.AnyAsync(m => m.PlannedPaymentId == payment.Id && m.OperationId == op.Id, ct))
        {
            throw new FieldConflictException("Эта оплата уже связана с обязательством — снимите связь и свяжите заново с новой суммой.");
        }

        var match = new PaymentMatch
        {
            PlannedPaymentId = payment.Id, OperationId = op.Id, Amount = amount, OperationAmount = opAmount, CreatedById = userId, CreatedAt = Now,
        };
        db.PaymentMatches.Add(match);
        payment.MatchedAmount += amount;
        payment.LegalEntityId ??= op.LegalEntityId;
        payment.UpdatedAt = Now;
        if (payment.MatchedAmount >= payment.Amount)
        {
            payment.PaidOn = op.Date;
        }

        op.MatchedAmount += opAmount;
        op.Version++;
        op.UpdatedAt = Now;
        Change(op, userId, "matched", "obligation", null,
            $"{Money(amount)} {payment.Currency} → обязательство {payment.Date:dd.MM.yyyy}{(payment.Counterparty is null ? "" : $", {payment.Counterparty}")}"
            + (payment.DocumentNumber is null ? "" : $", {payment.DocumentNumber}"));
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (IsUnique(e))
        {
            db.ChangeTracker.Clear();
            throw new FieldConflictException("Эта оплата уже связана с обязательством.");
        }

        await AuditAsync(userId, "cashflow.match.created", nameof(PaymentMatch), match.Id,
            new { match.PlannedPaymentId, match.OperationId, match.Amount, match.OperationAmount, Closed = payment.PaidOn is not null }, ct);
        return match.Id;
    }

    /// <summary>Снять сверку: суммы возвращаются обеим сторонам; обязательство, закрытое сверкой, снова открыто.</summary>
    public async Task UnmatchAsync(Guid userId, Guid matchId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var found = await db.PaymentMatches.AsNoTracking().FirstOrDefaultAsync(m => m.Id == matchId, ct) ?? throw new FieldNotFoundException("Связь не найдена.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (payment, op) = await LockAsync(found.PlannedPaymentId, found.OperationId, ct);
        var match = await db.PaymentMatches.FirstOrDefaultAsync(m => m.Id == matchId, ct);
        if (match is null || payment is null || op is null || !actor.Can(op.LegalEntityId, FinanceLegalEntityAccessLevel.View))
        {
            throw new FieldNotFoundException("Связь не найдена.");
        }

        Require(actor, op.LegalEntityId, FinanceLegalEntityAccessLevel.Approve);
        var wasClosed = payment.MatchedAmount >= payment.Amount;
        payment.MatchedAmount = Math.Max(payment.MatchedAmount - match.Amount, 0);
        if (wasClosed && payment.MatchedAmount < payment.Amount)
        {
            payment.PaidOn = null; // дату поставила сверка (вручную оплаченное не сверяется)
        }

        payment.UpdatedAt = Now;
        op.MatchedAmount = Math.Max(op.MatchedAmount - match.OperationAmount, 0);
        op.Version++;
        op.UpdatedAt = Now;
        Change(op, userId, "unmatched", "obligation", $"{Money(match.Amount)} {payment.Currency} → обязательство {payment.Date:dd.MM.yyyy}", null);
        db.PaymentMatches.Remove(match);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await AuditAsync(userId, "cashflow.match.deleted", nameof(PaymentMatch), matchId, new { match.PlannedPaymentId, match.OperationId, match.Amount }, ct);
    }

    /// <summary>Блокировка обеих сторон сверки — всегда в одном порядке (обязательство, затем операция): без взаимных блокировок.</summary>
    private async Task<(FinancePlannedPayment? Payment, CashFlowOperation? Operation)> LockAsync(Guid paymentId, Guid operationId, CancellationToken ct)
    {
        var payment = (await db.FinancePlannedPayments.FromSql($"SELECT * FROM finance.\"PlannedPayments\" WHERE \"Id\" = {paymentId} FOR UPDATE").ToListAsync(ct))
            .FirstOrDefault();
        var op = (await db.CashFlowOperations.FromSql($"SELECT * FROM finance.\"CashFlowOperations\" WHERE \"Id\" = {operationId} FOR UPDATE").ToListAsync(ct))
            .FirstOrDefault();
        return (payment, op);
    }
}
