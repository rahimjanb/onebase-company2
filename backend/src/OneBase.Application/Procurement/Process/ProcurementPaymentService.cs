using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Security;
using OneBase.Application.Workflow;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Process;

/// <summary>
/// Платёж заявки: сторона (client, supplier), заказ, дата по плану, сумма, валюта, в сумах, дата оплаты, сопоставлено с выпиской, статус
/// (paid, overdue, due), чем подтверждено (bank — сверка с выпиской, mark — отметка финансов, partial — частично сверено), контрагент,
/// документ, основание (примечание), создан по условиям (график) или внесён вручную.
/// </summary>
public sealed record ProcurementPaymentRow(Guid Id, string Party, string? OrderNumber, DateOnly Date, decimal Amount, string Currency, decimal? AmountUzs,
    DateOnly? PaidOn, decimal Matched, string Status, string? Confirmation, string? Counterparty, string? Document, string? Note, bool Scheduled);

/// <summary>Итог стороны по валюте: всего по плану, оплачено, просрочено, ожидается.</summary>
public sealed record ProcurementPaymentTotal(string Party, string Currency, decimal Planned, decimal Paid, decimal Overdue, decimal Expected);

/// <summary>Закреплённые условия стороны: название, кратко, индивидуальные, части.</summary>
public sealed record ProcurementPaymentTerms(string Name, string Summary, bool Individual, string? Currency, string DayKind, IReadOnlyList<ProcurementTermsPart> Parts);

/// <summary>
/// Платежи заявки для карточки: продажа клиенту (сумма, валюта), условия поставщику и клиента, нужна ли предоплата клиента и сколько,
/// чьи графики запрошены и остались ли части на потом, строки и итоги; что можно делать пользователю.
/// </summary>
public sealed record ProcurementPaymentsView(Guid RequestId, bool HasClient, decimal? ClientAmount, string? ClientCurrency, ProcurementPaymentTerms? SupplierTerms,
    ProcurementPaymentTerms? ClientTerms, bool PrepaymentRequired, decimal PrepaymentPercent, string? ServiceNote, IReadOnlyList<string> Parties, bool Pending,
    IReadOnlyList<ProcurementPaymentRow> Rows, IReadOnlyList<ProcurementPaymentTotal> Totals, bool CanEditSale, bool CanSchedule, bool CanMarkPaid,
    bool CanEditTerms, uint Version);

/// <summary>Продажа клиенту по заявке: сумма (пусто — снять) и валюта.</summary>
public sealed record ProcurementSaleInput(decimal? Amount, string? Currency, uint? Version = null);

/// <summary>Индивидуальные условия в заявке: части оплаты стороны.</summary>
public sealed record ProcurementDealTermsInput(List<ProcurementTermPartInput>? Parts, uint? Version = null);

/// <summary>Отметка оплаты строки (финансы): оплачено (дата — не в будущем, пусто — сегодня) или снять.</summary>
public sealed record ProcurementPaymentMarkInput(bool Paid, DateOnly? PaidOn);

/// <summary>Фильтр финансов закупок: период создания заявки, тип, клиент, поставщик, только с просрочкой.</summary>
public sealed record ProcurementFinanceFilter(DateOnly? From, DateOnly? To, Guid? TypeId, Guid? ClientId, Guid? SupplierId, bool OverdueOnly = false);

/// <summary>
/// Строка финансов закупок (суммы в сумах): закупка (заказы по позициям заявки), себестоимость (закупка + затраты заказов «в себестоимость»
/// в доле заявки), продажа клиенту, разница продажи и закупки, валовая прибыль, предоплаты клиента и поставщику (оплачено по частям до
/// поставки), выплаты и поступления: оплачено, не оплачено, просрочено, ожидается; есть суммы без курса.
/// </summary>
public sealed record ProcurementFinanceRow(Guid RequestId, string Number, string Title, string? TypeName, string? ClientName, string Status, decimal Purchase,
    decimal Cost, decimal? Sale, decimal? Difference, decimal? GrossProfit, decimal ClientPrepaid, decimal SupplierPrepaid, decimal OutPaid, decimal OutUnpaid,
    decimal OutOverdue, decimal InPaid, decimal InUnpaid, decimal InOverdue, bool MissingRate);

public sealed record ProcurementFinanceTotals(decimal Purchase, decimal Cost, decimal Sale, decimal Difference, decimal GrossProfit, decimal ClientPrepaid,
    decimal SupplierPrepaid, decimal Paid, decimal Unpaid, decimal Overdue, decimal Expected, decimal OutPaid, decimal OutUnpaid, decimal OutOverdue, decimal InPaid,
    decimal InUnpaid, decimal InOverdue, int Requests, int WithoutRate);

public sealed record ProcurementFinanceView(DateOnly From, DateOnly To, ProcurementFinanceTotals Totals, IReadOnlyList<ProcurementFinanceRow> Rows,
    IReadOnlyList<ProcurementPaymentRow> Overdue, IReadOnlyList<ProcurementPaymentRow> Upcoming);

/// <summary>
/// Платежи заявки и финансы закупок. Смотрят снабжение, «Финансы закупок» (procurement.finance) и финансы («Финансы: план»). Сумму продажи
/// клиенту вносят автор незакрытой заявки, снабжение и финансы закупок; график по условиям вручную — снабжение и финансы закупок; части
/// индивидуальных условий — снабжение, «Условия оплаты» и финансы закупок, пока по стороне нет строк графика. Отметить оплату (дату) —
/// только «Финансы: план»: закупки оплату не ставят. Каждое изменение — в историю заявки.
/// </summary>
public sealed class ProcurementPaymentService(IAppDbContext db, ProcurementRequestService requests, ProcurementPaymentSchedule schedule, ProcurementStockLedger ledger,
    WorkflowEngine engine)
{
    private static readonly string[] Currencies = ["UZS", "USD", "EUR"];

    private static bool Sees(ProcurementContext ctx) =>
        ctx.Manages || ctx.Permissions.Contains(Permissions.ProcurementFinance) || ctx.Permissions.Contains(Permissions.FinancePlan);

    private static bool Finance(ProcurementContext ctx) => ctx.Permissions.Contains(Permissions.ProcurementFinance);

    private static void RequireSee(ProcurementContext ctx)
    {
        if (!Sees(ctx))
        {
            throw new FieldForbiddenException("Платежи закупок видят снабжение и финансы.");
        }
    }

    // ---------- Платежи заявки ----------

    public async Task<ProcurementPaymentsView> GetAsync(ProcurementContext ctx, Guid requestId, CancellationToken ct)
    {
        RequireSee(ctx);
        var r = await db.ProcurementRequests.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == requestId, ct)
                ?? throw new FieldNotFoundException("Заявка не найдена.");
        var snapshot = ProcurementTermsSnapshot.Parse(r.TermsSnapshot);
        var skipped = await SkippedAsync(r.Id, ct);
        var (required, percent) = r.ServiceTicketId is not null ? (false, 0m)
            : (snapshot ?? new ProcurementTermsSnapshot(null, null, null, r.Warranty, DateTimeOffset.UtcNow)).ClientPrepayment(r.ClientId is not null, skipped);
        var rows = await RowsAsync([r.Id], ct);
        var today = FieldClock.Today;
        var view = rows.Select(x => Row(x.Payment, x.Party, x.Order, today)).OrderBy(x => x.Party == "client" ? 0 : 1).ThenBy(x => x.Date).ToList();
        var totals = view.GroupBy(x => (x.Party, x.Currency)).OrderBy(g => g.Key.Party).ThenBy(g => g.Key.Currency).Select(g => new ProcurementPaymentTotal(g.Key.Party,
            g.Key.Currency, g.Sum(x => x.Amount), g.Sum(x => PaidOf(x)), g.Where(x => x.Status == "overdue").Sum(x => x.Amount - PaidOf(x)),
            g.Where(x => x.Status == "due").Sum(x => x.Amount - PaidOf(x)))).ToList();
        var parties = ProcurementPaymentSchedule.Parties(r);
        var open = r.Status is not (ProcurementRequestStatus.Cancelled or ProcurementRequestStatus.Rejected);
        var editTerms = open && (ctx.Manages || Finance(ctx) || ctx.Permissions.Contains(Permissions.ProcurementTerms))
                        && (snapshot?.Supplier?.Individual == true || snapshot?.Client?.Individual == true);
        return new ProcurementPaymentsView(r.Id, r.ClientId is not null, r.ClientAmount, r.ClientCurrency, Terms(snapshot?.Supplier), Terms(snapshot?.Client),
            required, percent, r.ServiceTicketId is not null ? "Оплата клиента за запчасти — по КП и оплатам сервисной заявки." : null, parties, r.SchedulePending,
            view, totals, open && r.ClientId is not null && r.ServiceTicketId is null && (ctx.Manages || Finance(ctx) || r.InitiatorId == ctx.UserId),
            open && snapshot is not null && (ctx.Manages || Finance(ctx)), ctx.Permissions.Contains(Permissions.FinancePlan), editTerms, r.Version);
    }

    private static decimal PaidOf(ProcurementPaymentRow x) => x.PaidOn is not null ? x.Amount : Math.Min(x.Matched, x.Amount);

    private static ProcurementPaymentTerms? Terms(ProcurementTermsTemplate? t) =>
        t is null ? null : new ProcurementPaymentTerms(t.Name, t.Summary, t.Individual, t.Currency, t.DayKind, t.Parts);

    private static ProcurementPaymentRow Row(FinancePlannedPayment p, string party, string? order, DateOnly today) =>
        new(p.Id, party, order, p.Date, p.Amount, p.Currency, ProcurementFinance.Uzs(p.Amount, p.Currency, p.Rate), p.PaidOn, p.MatchedAmount,
            ProcurementFinance.Status(p, today), ProcurementFinance.Confirmation(p), p.Counterparty, p.DocumentNumber, p.Note, p.ScheduleKey is not null);

    /// <summary>Платежи заявок: клиента (по заявке) и поставщику (по заказам позиций заявок, без затрат заказа — таможни, фрахта …).</summary>
    private async Task<List<(Guid RequestId, FinancePlannedPayment Payment, string Party, string? Order)>> RowsAsync(IReadOnlyCollection<Guid> requestIds,
        CancellationToken ct)
    {
        var client = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.ProcurementRequestId != null && requestIds.Contains(p.ProcurementRequestId.Value) && p.PurchaseOrderId == null && p.Flow == FinanceFlow.In)
            .ToListAsync(ct);
        var links = await db.ProcurementPurchaseOrderItems.AsNoTracking()
            .Where(i => requestIds.Contains(i.RequestItem!.RequestId) && i.Order!.Status != ProcurementOrderStatus.Cancelled)
            .Select(i => new { i.RequestItem!.RequestId, i.OrderId, i.Order!.Number }).Distinct().ToListAsync(ct);
        var orderIds = links.Select(l => l.OrderId).Distinct().ToList();
        var supplier = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.PurchaseOrderId != null && orderIds.Contains(p.PurchaseOrderId.Value) && p.CostKind == null).ToListAsync(ct);
        var result = client.Select(p => (p.ProcurementRequestId!.Value, p, "client", (string?)null)).ToList();
        foreach (var p in supplier)
        {
            var owners = links.Where(l => l.OrderId == p.PurchaseOrderId).ToList();
            // Заказ на несколько заявок: платёж по графику — заявке, по условиям которой создан; внесённый вручную — первой заявке заказа.
            var owner = p.ProcurementRequestId is { } own && owners.Any(o => o.RequestId == own) ? own : owners.Select(o => o.RequestId).Order().First();
            result.Add((owner, p, "supplier", owners.First().Number));
        }

        return result;
    }

    private async Task<bool> SkippedAsync(Guid requestId, CancellationToken ct) =>
        await db.WorkflowInstances.AsNoTracking().Where(i => i.Subject == ProcurementWorkflowCatalog.Subject && i.SubjectId == requestId)
            .Select(i => i.Data).FirstOrDefaultAsync(ct) is { } data
        && WorkflowRun.ParseData(data)[ProcurementProcessSubject.SkipPrepaymentKey]?.GetValue<bool>() == true;

    /// <summary>Сумма продажи клиенту (валюта: UZS, USD, EUR; пусто — валюта условий клиента, иначе сум).</summary>
    public Task SetSaleAsync(ProcurementContext ctx, Guid requestId, ProcurementSaleInput input, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        var r = await db.ProcurementRequests.FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (!(ctx.Manages || Finance(ctx) || r.InitiatorId == ctx.UserId))
        {
            throw new FieldForbiddenException("Сумму продажи клиенту вносят автор заявки, снабжение и финансы закупок.");
        }

        if (input.Version is { } v && v != r.Version)
        {
            throw new FieldConflictException("Заявку уже изменили — обновите страницу.");
        }

        if (r.ClientId is null || r.ServiceTicketId is not null)
        {
            throw new FieldConflictException(r.ServiceTicketId is not null
                ? "Запчасти сервисной заявки клиент оплачивает по КП сервиса."
                : "Заявка не для клиента — укажите клиента в заявке.");
        }

        if (r.Status is ProcurementRequestStatus.Cancelled or ProcurementRequestStatus.Rejected)
        {
            throw new FieldConflictException("Заявка закрыта.");
        }

        if (input.Amount is { } amount && (amount <= 0 || amount > ProcurementRules.MaxPrice * 1000 || decimal.Round(amount, 2) != amount))
        {
            throw new FieldValidationException("Сумма продажи — больше нуля, не больше двух знаков после запятой.");
        }

        var currency = string.IsNullOrWhiteSpace(input.Currency) ? null : input.Currency.Trim().ToUpperInvariant();
        if (currency is not null && !Currencies.Contains(currency))
        {
            throw new FieldValidationException("Валюта — UZS, USD или EUR.");
        }

        if (input.Amount is null)
        {
            currency = null;
        }

        if ((r.ClientAmount, r.ClientCurrency) == (input.Amount, currency))
        {
            return true;
        }

        r.ClientAmount = input.Amount;
        r.ClientCurrency = currency;
        r.UpdatedAt = DateTimeOffset.UtcNow;
        if (r.ScheduleParties?.Contains(ProcurementPaymentSchedule.Client) == true)
        {
            r.SchedulePending = true;
        }

        requests.LogProcess(r, ctx.UserId, "sale", null, null, input.Amount is { } a
            ? $"Продажа клиенту: {ProcurementRules.Money(a)} {currency ?? "(валюта условий клиента)"}"
              + (await db.FinancePlannedPayments.AnyAsync(p => p.ProcurementRequestId == r.Id && p.Flow == FinanceFlow.In && p.ScheduleKey != null, ct)
                  ? " — уже созданные строки графика клиента не меняются"
                  : "")
            : "Сумма продажи клиенту снята");
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Части индивидуальных условий стороны в заявке (снимок условий): только у индивидуальных условий и пока по стороне нет строк графика.
    /// Проверка — как у шаблона условий в настройках.
    /// </summary>
    public Task SetTermsAsync(ProcurementContext ctx, Guid requestId, string party, ProcurementDealTermsInput input, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        if (!(ctx.Manages || Finance(ctx) || ctx.Permissions.Contains(Permissions.ProcurementTerms)))
        {
            throw new FieldForbiddenException("Условия сделки задают снабжение, «Условия оплаты» и финансы закупок.");
        }

        if (!ProcurementPaymentSchedule.IsParty(party))
        {
            throw new FieldValidationException("Сторона — client или supplier.");
        }

        var r = await db.ProcurementRequests.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (input.Version is { } v && v != r.Version)
        {
            throw new FieldConflictException("Заявку уже изменили — обновите страницу.");
        }

        var snapshot = ProcurementTermsSnapshot.Parse(r.TermsSnapshot) ?? throw new FieldConflictException("У заявки нет закреплённых условий — отправьте заявку по типу.");
        var term = party == ProcurementPaymentSchedule.Client ? snapshot.Client : snapshot.Supplier;
        if (term is not { Individual: true })
        {
            throw new FieldConflictException("Части задаются только в индивидуальных условиях; шаблон правится в настройках и действует для новых заявок.");
        }

        var prefix = party == ProcurementPaymentSchedule.Client ? ProcurementPaymentSchedule.Prefix(party, r.Id) : null;
        var orders = party == ProcurementPaymentSchedule.Supplier
            ? await db.ProcurementPurchaseOrderItems.AsNoTracking().Where(i => i.RequestItem!.RequestId == r.Id).Select(i => i.OrderId).Distinct().ToListAsync(ct)
            : [];
        var made = await db.FinancePlannedPayments.AsNoTracking().AnyAsync(p => p.ScheduleKey != null && p.ProcurementRequestId == r.Id
            && (prefix != null ? p.ScheduleKey.StartsWith(prefix) : p.PurchaseOrderId != null && orders.Contains(p.PurchaseOrderId.Value)), ct);
        if (made)
        {
            throw new FieldConflictException("По этим условиям уже созданы строки графика — меняйте их в платёжном календаре.");
        }

        var parts = input.Parts ?? [];
        if (parts.Count == 0)
        {
            throw new FieldValidationException("Добавьте хотя бы одну часть оплаты.");
        }

        var check = new ProcurementTermInput(term.Name, party == ProcurementPaymentSchedule.Client ? "Client" : "Supplier", term.Currency, term.DayKind, true, null, parts);
        if (ProcurementSetupRules.TermError(check) is { } error)
        {
            throw new FieldValidationException(error);
        }

        var updated = term with
        {
            Parts = parts.Select(p => new ProcurementTermsPart(p.Percent, p.Amount, p.Base, p.OffsetDays, string.IsNullOrWhiteSpace(p.Note) ? null : p.Note.Trim())).ToList(),
        };
        updated = updated with { Summary = ProcurementSetupRules.TermSummary(check) };
        snapshot = party == ProcurementPaymentSchedule.Client ? snapshot with { Client = updated } : snapshot with { Supplier = updated };
        r.TermsSnapshot = snapshot.Serialize();
        r.UpdatedAt = DateTimeOffset.UtcNow;
        requests.LogProcess(r, ctx.UserId, "terms", null, null,
            $"Условия сделки ({(party == ProcurementPaymentSchedule.Client ? "клиент" : "поставщик")}): {updated.Summary}");
        if (ProcurementPaymentSchedule.Parties(r).Contains(party))
        {
            await schedule.PlanAsync(r, party, DateTimeOffset.UtcNow, ctx.UserId, null, ct, await SkippedAsync(r.Id, ct));
        }

        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>Создать (досоздать) график стороны по закреплённым условиям вручную — снабжение и финансы закупок. Возвращает итог.</summary>
    public Task<string> ScheduleAsync(ProcurementContext ctx, Guid requestId, string party, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        if (!(ctx.Manages || Finance(ctx)))
        {
            throw new FieldForbiddenException("График платежей создают снабжение и финансы закупок.");
        }

        if (!ProcurementPaymentSchedule.IsParty(party))
        {
            throw new FieldValidationException("Сторона — client или supplier.");
        }

        var r = await db.ProcurementRequests.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (r.TermsSnapshot is null)
        {
            throw new FieldConflictException("У заявки нет закреплённых условий оплаты (заявка не по типу) — платежи вносятся в календарь заказа.");
        }

        if (r.Status is ProcurementRequestStatus.Cancelled or ProcurementRequestStatus.Rejected or ProcurementRequestStatus.Draft)
        {
            throw new FieldConflictException(r.Status == ProcurementRequestStatus.Draft ? "Заявка ещё черновик." : "Заявка закрыта.");
        }

        var result = await schedule.PlanAsync(r, party, DateTimeOffset.UtcNow, ctx.UserId, null, ct, await SkippedAsync(r.Id, ct));
        var text = result.Text(party);
        requests.LogProcess(r, ctx.UserId, "schedule", null, null, text);
        await db.SaveChangesAsync(ct);
        return text;
    });

    /// <summary>
    /// Отметить оплату строки заявки (или снять) — только «Финансы: план»; сверенную с выпиской строку не снять. После отметки «оплачено»
    /// этап «Оплата» процесса заявки проверяется сразу, а не в следующую минуту фонового обработчика.
    /// </summary>
    public async Task MarkAsync(ProcurementContext ctx, Guid requestId, Guid paymentId, ProcurementPaymentMarkInput input, CancellationToken ct)
    {
        await MarkRowAsync(ctx, requestId, paymentId, input, ct);
        if (input.Paid)
        {
            await AdvanceAsync(requestId, ct);
        }
    }

    private Task MarkRowAsync(ProcurementContext ctx, Guid requestId, Guid paymentId, ProcurementPaymentMarkInput input, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        if (!ctx.Permissions.Contains(Permissions.FinancePlan))
        {
            throw new FieldForbiddenException("Оплату отмечают финансы (право «Финансы: план»).");
        }

        var rows = await RowsAsync([requestId], ct);
        if (rows.FirstOrDefault(x => x.Payment.Id == paymentId) is not { Payment: not null } found)
        {
            throw new FieldNotFoundException("Платёж заявки не найден.");
        }

        var p = await db.FinancePlannedPayments.FirstAsync(x => x.Id == paymentId, ct);
        DateOnly? date = null;
        if (input.Paid)
        {
            date = input.PaidOn ?? FieldClock.Today;
            if (date > FieldClock.Today || date.Value.Year < 2000)
            {
                throw new FieldValidationException("Дата оплаты — не в будущем.");
            }
        }
        else if (p.MatchedAmount >= p.Amount)
        {
            throw new FieldConflictException("Платёж сверен с выпиской — отметку не снять; сверку снимают в «AI-финансисте».");
        }

        if (p.PaidOn == date)
        {
            return true;
        }

        p.PaidOn = date;
        p.UpdatedAt = DateTimeOffset.UtcNow;
        var r = await db.ProcurementRequests.FirstAsync(x => x.Id == requestId, ct);
        requests.LogProcess(r, ctx.UserId, "payment", null, null,
            $"{(found.Party == "client" ? "Оплата клиента" : "Оплата поставщику")} {ProcurementRules.Money(p.Amount)} {p.Currency} от {p.Date:dd.MM.yyyy}: "
            + (date is { } d ? $"оплачено {d:dd.MM.yyyy} (отметка финансов)" : "отметка об оплате снята"));
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Процесс заявки ждёт оплаты на этапе «Оплата» — проверить его от имени системы (у финансов может не быть прав на процесс). Отметка уже
    /// сохранена: сбой проверки её не отменяет — этап проверит фоновый обработчик в следующую минуту.
    /// </summary>
    private async Task AdvanceAsync(Guid requestId, CancellationToken ct)
    {
        var instance = await engine.InstanceAsync(ProcurementWorkflowCatalog.Subject, requestId, ct);
        if (instance is not { Status: WorkflowInstanceStatus.Running }
            || !await db.WorkflowSteps.AnyAsync(s => s.InstanceId == instance.Id && s.Status == WorkflowStepStatus.Active && s.Kind == WorkflowNodeKinds.Payment, ct))
        {
            return;
        }

        try
        {
            await ledger.RetryAsync(async () =>
            {
                await engine.CheckAsync(instance.Id, WorkflowActor.System, ct);
                await db.SaveChangesAsync(ct);
                return true;
            });
        }
        catch (Exception e) when (e is FieldValidationException or FieldConflictException or FieldNotFoundException or FieldForbiddenException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
        }
    }

    // ---------- Финансы закупок ----------

    /// <summary>
    /// Финансы закупок за период (по дате создания заявки, по умолчанию — с начала года): по заявкам и итогом — закупка, себестоимость,
    /// продажа, разница, валовая прибыль, предоплаты, оплачено, не оплачено, просрочено, ожидается; просроченные и ближайшие платежи.
    /// Суммы в валюте переводятся по курсу строки, а без него — по курсу плана «Финансов»; без курса сумма не входит в итог (отметка).
    /// </summary>
    public async Task<ProcurementFinanceView> FinanceAsync(ProcurementContext ctx, ProcurementFinanceFilter filter, CancellationToken ct)
    {
        if (!(Finance(ctx) || ctx.Permissions.Contains(Permissions.FinancePlan)))
        {
            throw new FieldForbiddenException("Финансы закупок — право «Закупки: финансы».");
        }

        var today = FieldClock.Today;
        var from = filter.From ?? new DateOnly(today.Year, 1, 1);
        var to = filter.To ?? today;
        if (to < from)
        {
            throw new FieldValidationException("Период: «по» — не раньше «с».");
        }

        var start = WorkflowCalendar.DayStart(from);
        var end = WorkflowCalendar.DayStart(to.AddDays(1));
        var query = db.ProcurementRequests.AsNoTracking().Where(r => r.CreatedAt >= start && r.CreatedAt < end && r.Status != ProcurementRequestStatus.Draft);
        if (filter.TypeId is { } type)
        {
            query = query.Where(r => r.TypeId == type);
        }

        if (filter.ClientId is { } clientId)
        {
            query = query.Where(r => r.ClientId == clientId);
        }

        if (filter.SupplierId is { } supplierId)
        {
            query = query.Where(r => r.SupplierId == supplierId
                                     || r.Items.Any(i => db.ProcurementPurchaseOrderItems.Any(o => o.RequestItemId == i.Id && o.Order!.SupplierId == supplierId)));
        }

        var list = await query.OrderByDescending(r => r.CreatedAt).Take(2000)
            .Select(r => new { r.Id, r.Number, r.Title, r.TypeId, r.ClientId, r.Status, r.ClientAmount, r.ClientCurrency, r.TermsSnapshot }).ToListAsync(ct);
        var ids = list.Select(r => r.Id).ToList();
        var rates = await db.FinanceRates.AsNoTracking().ToDictionaryAsync(x => x.Currency, x => x.Rate, ct);
        decimal? Uzs(decimal amount, string currency, decimal? rate) =>
            ProcurementFinance.Uzs(amount, currency, rate) ?? (rates.TryGetValue(currency, out var r) ? Math.Round(amount * r, 2) : null);
        var types = await db.ProcurementTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var clientIds = list.Where(r => r.ClientId != null).Select(r => r.ClientId!.Value).Distinct().ToList();
        var clients = await db.CrmClients.AsNoTracking().Where(c => clientIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        // Закупка и себестоимость: строки заказов по позициям заявки; затраты заказа «в себестоимость» — в доле заявки от позиций заказа.
        var lines = await db.ProcurementPurchaseOrderItems.AsNoTracking()
            .Where(i => ids.Contains(i.RequestItem!.RequestId) && i.Order!.Status != ProcurementOrderStatus.Cancelled && i.Order.Status != ProcurementOrderStatus.Draft)
            .Select(i => new { i.RequestItem!.RequestId, i.OrderId, Amount = i.Quantity * i.UnitPrice, i.Order!.ShippedOn }).ToListAsync(ct);
        var orderIds = lines.Select(l => l.OrderId).Distinct().ToList();
        var subtotals = await db.ProcurementPurchaseOrderItems.AsNoTracking().Where(i => orderIds.Contains(i.OrderId))
            .GroupBy(i => i.OrderId).Select(g => new { g.Key, Sum = g.Sum(i => i.Quantity * i.UnitPrice) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        var costs = await db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.PurchaseOrderId != null && orderIds.Contains(p.PurchaseOrderId.Value) && p.CostKind != null && p.InCost)
            .Select(p => new { OrderId = p.PurchaseOrderId!.Value, p.Amount, p.Currency, p.Rate }).ToListAsync(ct);
        var rows = await RowsAsync(ids, ct);
        var shipped = lines.GroupBy(l => l.OrderId).ToDictionary(g => g.Key, g => g.First().ShippedOn);

        var result = new List<ProcurementFinanceRow>();
        var overdue = new List<ProcurementPaymentRow>();
        var upcoming = new List<ProcurementPaymentRow>();
        var withoutRate = 0;
        foreach (var r in list)
        {
            var missing = false;
            var purchase = lines.Where(l => l.RequestId == r.Id).Sum(l => l.Amount);
            var extra = 0m;
            foreach (var group in lines.Where(l => l.RequestId == r.Id).GroupBy(l => l.OrderId))
            {
                var share = subtotals.GetValueOrDefault(group.Key) is var sub && sub > 0 ? group.Sum(l => l.Amount) / sub : 0;
                foreach (var c in costs.Where(c => c.OrderId == group.Key))
                {
                    if (Uzs(c.Amount, c.Currency, c.Rate) is { } uzs)
                    {
                        extra += Math.Round(uzs * share, 2);
                    }
                    else
                    {
                        missing = true;
                    }
                }
            }

            var cost = purchase + extra;
            decimal? sale = r.ClientAmount is { } amount ? Uzs(amount, r.ClientCurrency ?? ProcurementTermsSnapshot.Parse(r.TermsSnapshot)?.Client?.Currency ?? "UZS", null) : null;
            missing |= r.ClientAmount is not null && sale is null;
            var snapshot = ProcurementTermsSnapshot.Parse(r.TermsSnapshot);
            decimal clientPrepaid = 0, supplierPrepaid = 0, outPaid = 0, outUnpaid = 0, outOverdue = 0, inPaid = 0, inUnpaid = 0, inOverdue = 0;
            foreach (var (_, p, party, order) in rows.Where(x => x.RequestId == r.Id))
            {
                var paid = Uzs(ProcurementFinance.PaidAmount(p), p.Currency, p.Rate);
                var left = Uzs(p.Amount - ProcurementFinance.PaidAmount(p), p.Currency, p.Rate);
                if (paid is null || left is null)
                {
                    missing = true;
                    continue;
                }

                var late = !ProcurementFinance.Paid(p) && p.Date < today;
                var prepayment = Prepayment(p, party == "client" ? snapshot?.Client : snapshot?.Supplier,
                    p.PurchaseOrderId is { } o ? shipped.GetValueOrDefault(o) : null);
                if (party == "client")
                {
                    inPaid += paid.Value;
                    inUnpaid += left.Value;
                    inOverdue += late ? left.Value : 0;
                    clientPrepaid += prepayment ? paid.Value : 0;
                }
                else
                {
                    outPaid += paid.Value;
                    outUnpaid += left.Value;
                    outOverdue += late ? left.Value : 0;
                    supplierPrepaid += prepayment ? paid.Value : 0;
                }

                if (!ProcurementFinance.Paid(p))
                {
                    var view = Row(p, party, order, today) with { Note = $"{r.Number}: {p.Note}" };
                    if (late)
                    {
                        overdue.Add(view);
                    }
                    else if (p.Date <= today.AddDays(14))
                    {
                        upcoming.Add(view);
                    }
                }
            }

            if (filter.OverdueOnly && inOverdue + outOverdue == 0)
            {
                continue;
            }

            withoutRate += missing ? 1 : 0;
            result.Add(new ProcurementFinanceRow(r.Id, r.Number, r.Title, r.TypeId is { } t ? types.GetValueOrDefault(t) : null,
                r.ClientId is { } c2 ? clients.GetValueOrDefault(c2) : null, ProcurementRules.Label(r.Status), purchase, cost, sale,
                // Без закупки (заказов поставщику ещё нет, продажа со склада) себестоимость неизвестна — разницы и прибыли нет, а не «вся продажа».
                sale is { } s && purchase > 0 ? s - purchase : null, sale is { } s2 && purchase > 0 ? s2 - cost : null, clientPrepaid, supplierPrepaid, outPaid, outUnpaid, outOverdue, inPaid, inUnpaid,
                inOverdue, missing));
        }

        var totals = new ProcurementFinanceTotals(result.Sum(x => x.Purchase), result.Sum(x => x.Cost), result.Sum(x => x.Sale ?? 0),
            result.Where(x => x.Difference is not null).Sum(x => x.Difference!.Value), result.Where(x => x.GrossProfit is not null).Sum(x => x.GrossProfit!.Value),
            result.Sum(x => x.ClientPrepaid), result.Sum(x => x.SupplierPrepaid), result.Sum(x => x.OutPaid + x.InPaid), result.Sum(x => x.OutUnpaid + x.InUnpaid),
            result.Sum(x => x.OutOverdue + x.InOverdue), result.Sum(x => x.OutUnpaid + x.InUnpaid - x.OutOverdue - x.InOverdue), result.Sum(x => x.OutPaid),
            result.Sum(x => x.OutUnpaid), result.Sum(x => x.OutOverdue), result.Sum(x => x.InPaid), result.Sum(x => x.InUnpaid), result.Sum(x => x.InOverdue),
            result.Count, withoutRate);
        return new ProcurementFinanceView(from, to, totals, result, overdue.OrderBy(x => x.Date).Take(100).ToList(), upcoming.OrderBy(x => x.Date).Take(100).ToList());
    }

    /// <summary>
    /// Предоплата: строка графика по части «до поставки» (согласование, заказ, счёт или предоплата по правилам клиента); строка, внесённая
    /// вручную, — если её срок не позже отгрузки заказа (или заказ ещё не отгружен).
    /// </summary>
    private static bool Prepayment(FinancePlannedPayment p, ProcurementTermsTemplate? term, DateOnly? shippedOn)
    {
        if (p.ScheduleKey is { } key)
        {
            var part = key[(key.LastIndexOf(':') + 1)..];
            if (part == "pre")
            {
                return true;
            }

            return int.TryParse(part, out var i) && term is not null && i < term.Parts.Count && ProcurementTermsTemplate.PrepaymentBases.Contains(term.Parts[i].Base);
        }

        return p.Flow == FinanceFlow.Out && (shippedOn is null || p.Date <= shippedOn);
    }
}
