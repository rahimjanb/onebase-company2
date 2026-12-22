using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Workflow;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Procurement.Process;

/// <summary>Итог создания графика: сколько строк создано, какие части ждут своего события или данных, что не создаётся автоматически.</summary>
public sealed record ProcurementScheduleResult(int Created, IReadOnlyList<string> Pending, IReadOnlyList<string> Notes)
{
    public string Text(string party)
    {
        var who = party == ProcurementPaymentSchedule.Client ? "клиента" : "поставщику";
        var parts = new List<string> { Created > 0 ? $"создано строк платёжного календаря: {Created}" : "новых строк нет" };
        if (Pending.Count > 0)
        {
            parts.Add("позже: " + string.Join("; ", Pending));
        }

        if (Notes.Count > 0)
        {
            parts.Add(string.Join("; ", Notes));
        }

        return $"График платежей {who}: {string.Join(". ", parts)}";
    }
}

/// <summary>
/// График платежей заявки по закреплённым условиям оплаты (Requests.TermsSnapshot): строки платёжного календаря «Финансов»
/// (FinancePlannedPayment). Поставщику — по каждому оформленному заказу заявки (выплата, статья «Поставщик», ссылка на заказ и заявку),
/// сумма — инвойс заказа, а без инвойса — итог заказа в сумах. Клиенту — по заявке (поступление, статья «Клиент»), сумма — продажа клиенту
/// (ClientAmount). Дата части — дата её события (согласование, заказ, счёт, отгрузка поставщиком, приёмка, отгрузка клиенту) плюс
/// смещение в календарных или рабочих днях (рабочие — пн–пт без нерабочих дней календаря); клиенту по отгрузке добавляется отсрочка
/// клиента из CRM. Части, чьё событие ещё не наступило (или нет суммы, инвойса, заказа), создаются позже — фоновым обработчиком
/// (Requests.SchedulePending). Предоплата, которую этап оплаты требует до своего события, ставится на день этапа. Части «вручную» и
/// части без суммы не создаются — их вносят в календарь сами. Каждая часть — один раз (ScheduleKey); заказ, по которому оплаты уже внесены
/// вручную, не получает второй график. Строка только создаётся: оплату отмечают финансы (дата оплаты) или сверка с выпиской — закупки
/// оплату не ставят. Сохраняет вызывающий.
/// </summary>
public sealed class ProcurementPaymentSchedule(IAppDbContext db) : IWorkflowTick
{
    public string Name => "график платежей закупок";

    /// <summary>Досоздать части графиков, чьё событие наступило (отгрузка, приёмка, заказ, инвойс).</summary>
    public async Task<int> TickAsync(CancellationToken ct)
    {
        var created = await TopUpAsync(DateTimeOffset.UtcNow, ct);
        await db.SaveChangesAsync(ct);
        return created;
    }

    public const string Client = "client";
    public const string Supplier = "supplier";

    private static readonly ProcurementStockDocumentKind[] IssueKinds =
        [ProcurementStockDocumentKind.Issue, ProcurementStockDocumentKind.Sale, ProcurementStockDocumentKind.WarrantyIssue];

    private HashSet<DateOnly>? _holidays;

    public static bool IsParty(string? party) => party is Client or Supplier;

    public static IReadOnlyList<string> Parties(ProcurementRequest r) =>
        (r.ScheduleParties ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(IsParty).Distinct().ToList();

    /// <summary>
    /// Создать (досоздать) график: party — чей график запрошен сейчас (запоминается в заявке; null — досоздать уже запрошенные);
    /// stepDay — день этапа оплаты, который требует предоплату сейчас. Возвращает итог по party (или по всем, если party пусто).
    /// </summary>
    public async Task<ProcurementScheduleResult> PlanAsync(ProcurementRequest r, string? party, DateTimeOffset now, Guid? actor, DateOnly? stepDay,
        CancellationToken ct, bool skipped = false)
    {
        var parties = Parties(r).ToList();
        if (party is not null && !parties.Contains(party))
        {
            parties.Add(party);
            r.ScheduleParties = string.Join(",", parties.OrderBy(p => p));
        }

        var snapshot = ProcurementTermsSnapshot.Parse(r.TermsSnapshot);
        int created = 0;
        var pending = new List<string>();
        var notes = new List<string>();
        var anyPending = false;
        foreach (var p in parties)
        {
            var mine = p == party || party is null;
            var result = p == Client
                ? await ClientAsync(r, snapshot, now, actor, mine ? stepDay : null, skipped, ct)
                : await SupplierAsync(r, snapshot?.Supplier, now, actor, mine ? stepDay : null, ct);
            anyPending |= result.Pending.Count > 0;
            if (mine)
            {
                created += result.Created;
                pending.AddRange(result.Pending);
                notes.AddRange(result.Notes);
            }
        }

        r.SchedulePending = anyPending;
        return new ProcurementScheduleResult(created, pending, notes);
    }

    /// <summary>Досоздать графики заявок, у которых остались части (фоновый обработчик): возвращает, сколько строк создано.</summary>
    public async Task<int> TopUpAsync(DateTimeOffset now, CancellationToken ct)
    {
        var ids = await db.ProcurementRequests.AsNoTracking()
            .Where(r => r.SchedulePending && r.Status != ProcurementRequestStatus.Cancelled && r.Status != ProcurementRequestStatus.Rejected)
            .OrderBy(r => r.UpdatedAt).Select(r => r.Id).Take(200).ToListAsync(ct);
        var total = 0;
        foreach (var id in ids)
        {
            var r = await db.ProcurementRequests.Include(x => x.Items).FirstAsync(x => x.Id == id, ct);
            var skipped = await db.WorkflowInstances.AsNoTracking()
                .Where(i => i.Subject == Setup.ProcurementWorkflowCatalog.Subject && i.SubjectId == id).Select(i => i.Data).FirstOrDefaultAsync(ct) is { } data
                          && WorkflowRun.ParseData(data)[ProcurementProcessSubject.SkipPrepaymentKey]?.GetValue<bool>() == true;
            total += (await PlanAsync(r, null, now, null, null, ct, skipped)).Created;
        }

        return total;
    }

    // ---------- Клиент ----------

    private async Task<ProcurementScheduleResult> ClientAsync(ProcurementRequest r, ProcurementTermsSnapshot? snapshot, DateTimeOffset now, Guid? actor,
        DateOnly? stepDay, bool skipped, CancellationToken ct)
    {
        if (r.ClientId is not { } clientId)
        {
            return new ProcurementScheduleResult(0, [], ["закупка не для клиента — оплаты клиента нет"]);
        }

        if (r.ServiceTicketId is not null)
        {
            return new ProcurementScheduleResult(0, [], ["оплата клиента — по КП и оплатам сервисной заявки"]);
        }

        var prepayment = (snapshot ?? new ProcurementTermsSnapshot(null, null, null, r.Warranty, now)).ClientPrepayment(true, skipped);
        var (term, planNotes) = ClientTerm(snapshot?.Client, prepayment.Required, prepayment.Percent, r.Warranty);
        if (term is null)
        {
            return new ProcurementScheduleResult(0, [], planNotes.Count > 0 ? planNotes : ["условия оплаты клиента не выбраны — график клиента не создаётся"]);
        }

        if (term.Parts.Count == 0)
        {
            return new ProcurementScheduleResult(0, term.Individual ? [$"индивидуальные условия «{term.Name}» без частей — задайте части оплаты в заявке"] : [],
                planNotes);
        }

        if (r.ClientAmount is not { } total || total <= 0)
        {
            return new ProcurementScheduleResult(0, ["укажите в заявке сумму продажи клиенту — от неё считаются платежи клиента"], []);
        }

        var client = await db.CrmClients.AsNoTracking().Where(c => c.Id == clientId).Select(c => new { c.Name, c.Inn, c.PaymentTermDays }).FirstAsync(ct);
        var currency = r.ClientCurrency ?? term.Currency ?? "UZS";
        var orders = await OrdersAsync(r, ct);
        var context = new Context(r, term, currency, total, Prefix(Client, r.Id), FinanceFlow.In, FinancePaymentCategory.Customer, client.Name, client.Inn,
            r.Number, null, null, actor, now, stepDay);
        var made = await CreateAsync(context, basis => basis switch
        {
            ProcurementPaymentBase.Approval => Day(r.ApprovedAt),
            ProcurementPaymentBase.OrderDate => orders.Select(o => o.OrderDate ?? Day(o.OrderedAt)).Where(d => d is not null).Min(),
            ProcurementPaymentBase.SupplierShipment => orders.Count > 0 && orders.All(o => o.ShippedOn is not null) ? orders.Max(o => o.ShippedOn) : null,
            ProcurementPaymentBase.Receipt => orders.Count > 0 && orders.All(o => o.DeliveredAt is not null) ? Day(orders.Max(o => o.DeliveredAt)) : null,
            ProcurementPaymentBase.ClientShipment => null,
            _ => null,
        }, ProcurementPaymentBase.ClientShipment, async () => await ClientShipmentAsync(r, ct), client.PaymentTermDays ?? 0, ct);
        return made with { Notes = [.. planNotes, .. made.Notes] };
    }

    /// <summary>
    /// Части оплаты клиента с учётом решения о предоплате (правила клиента, гарантия, пропуск правилом процесса): предоплата не нужна —
    /// части до поставки убираются; нужна и процент совпадает с условиями — условия как есть; нужна, а в условиях её нет или процент другой —
    /// одна часть предоплаты нужного процента (номер «pre»), а части после поставки делят остаток в той же пропорции. Ключи частей шаблона
    /// не меняются (номер части в условиях), поэтому смена решения не дублирует уже созданные строки.
    /// </summary>
    public static (ProcurementTermsTemplate? Term, List<string> Notes) ClientTerm(ProcurementTermsTemplate? term, bool required, decimal percent, bool warranty)
    {
        var notes = new List<string>();
        var parts = term?.Parts.Select((p, i) => (Part: p, Key: i.ToString())).ToList() ?? [];
        var pre = parts.Where(x => ProcurementTermsTemplate.PrepaymentBases.Contains(x.Part.Base)).ToList();
        var post = parts.Except(pre).ToList();
        if (!required)
        {
            if (pre.Count > 0)
            {
                notes.Add(warranty ? "гарантия — предоплата клиента не требуется" : "предоплата клиента не требуется");
            }

            if (term is null || post.Count == 0)
            {
                return (null, notes);
            }

            return (Keyed(term, post), notes);
        }

        if (term is not null && term.PrepaymentPercent == percent)
        {
            return (Keyed(term, parts), notes);
        }

        var basis = pre.FirstOrDefault().Part?.Base ?? nameof(ProcurementPaymentBase.Approval);
        var prepay = new ProcurementTermsPart(percent, null, basis, 0, "предоплата по правилам клиента");
        var postPercent = post.Where(x => x.Part.Percent is > 0).Sum(x => x.Part.Percent!.Value);
        var rest = 100 - percent;
        var scaled = post.Select(x => x.Part.Percent is { } p && p > 0 && postPercent > 0
            ? (Part: x.Part with { Percent = Math.Round(p * rest / postPercent, 2) }, x.Key)
            : x).Where(x => x.Part.Percent is not 0).ToList();
        if (rest > 0 && postPercent == 0)
        {
            notes.Add($"остаток {rest:0.##} % — срок не задан условиями клиента, внесите в календарь вручную");
        }

        var name = term?.Name ?? "Правила клиента";
        var built = new ProcurementTermsTemplate(term?.Id ?? Guid.Empty, name, "Client", term?.Currency, term?.DayKind ?? nameof(ProcurementDayKind.Calendar),
            term?.Individual ?? false, term?.Summary ?? "", [prepay, .. scaled.Select(x => x.Part)]);
        return (Keyed(built, [(prepay, "pre"), .. scaled]), notes);
    }

    /// <summary>Шаблон с ключами частей (номер части в исходных условиях): ключи держим в примечании внутреннего списка.</summary>
    private static ProcurementTermsTemplate Keyed(ProcurementTermsTemplate term, List<(ProcurementTermsPart Part, string Key)> parts) =>
        term with { Parts = parts.Select(x => x.Part).ToList(), Keys = parts.Select(x => x.Key).ToList() };

    /// <summary>Отгрузка клиенту: всё по заявке выдано — день последнего документа выдачи.</summary>
    private async Task<DateOnly?> ClientShipmentAsync(ProcurementRequest r, CancellationToken ct)
    {
        var active = r.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled).ToList();
        if (active.Count == 0 || active.Any(i => i.IssuedQty < i.Quantity))
        {
            return null;
        }

        var last = await db.ProcurementStockDocuments.AsNoTracking()
            .Where(d => d.RequestId == r.Id && IssueKinds.Contains(d.Kind) && d.Status == ProcurementStockDocumentStatus.Posted)
            .MaxAsync(d => (DateTimeOffset?)(d.PostedAt ?? d.CreatedAt), ct);
        return Day(last) ?? Day(r.UpdatedAt);
    }

    // ---------- Поставщик ----------

    private async Task<ProcurementScheduleResult> SupplierAsync(ProcurementRequest r, ProcurementTermsTemplate? term, DateTimeOffset now, Guid? actor,
        DateOnly? stepDay, CancellationToken ct)
    {
        if (term is null)
        {
            return new ProcurementScheduleResult(0, [], ["условия оплаты поставщику не выбраны — платежи вносятся в календарь заказа вручную"]);
        }

        if (term.Parts.Count == 0)
        {
            return new ProcurementScheduleResult(0, [$"индивидуальные условия «{term.Name}» без частей — задайте части оплаты в заявке"], []);
        }

        var orders = (await OrdersAsync(r, ct)).Where(o => o.Status != ProcurementOrderStatus.Draft).ToList();
        if (orders.Count == 0)
        {
            return new ProcurementScheduleResult(0, ["заказа поставщику ещё нет — график создастся по оформленному заказу"], []);
        }

        var ids = orders.Select(o => o.Id).ToList();
        var manual = (await db.FinancePlannedPayments.AsNoTracking()
                .Where(p => p.PurchaseOrderId != null && ids.Contains(p.PurchaseOrderId.Value) && p.CostKind == null && p.ScheduleKey == null)
                .Select(p => p.PurchaseOrderId!.Value).Distinct().ToListAsync(ct))
            .ToHashSet();
        var suppliers = await db.ProcurementSuppliers.AsNoTracking().Where(s => orders.Select(o => o.SupplierId).Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => new { s.Name, s.Inn }, ct);
        int created = 0;
        var pending = new List<string>();
        var notes = new List<string>();
        foreach (var o in orders)
        {
            var prefix = Prefix(Supplier, o.Id);
            if (manual.Contains(o.Id) && !await HasKeysAsync(prefix, ct))
            {
                notes.Add($"по заказу {o.Number} оплаты внесены вручную — график по условиям не создаётся");
                continue;
            }

            var (amount, currency, rate) = o.InvoiceAmount is { } invoice
                ? (invoice, o.InvoiceCurrency ?? "UZS", o.InvoiceRate)
                : (o.Total, "UZS", (decimal?)null);
            if (o.InvoiceAmount is null && term.Currency is { } wanted && wanted != "UZS")
            {
                pending.Add($"заказ {o.Number}: условия в {wanted} — нужен инвойс поставщика");
                continue;
            }

            if (amount <= 0)
            {
                pending.Add($"заказ {o.Number}: сумма заказа не определена");
                continue;
            }

            var supplier = suppliers.GetValueOrDefault(o.SupplierId);
            var context = new Context(r, term, currency, amount, prefix, FinanceFlow.Out, FinancePaymentCategory.Supplier, supplier?.Name, supplier?.Inn,
                o.InvoiceNumber ?? o.Number, o.Id, currency == o.InvoiceCurrency ? rate : null, actor, now, stepDay, o.Number);
            var order = o;
            var result = await CreateAsync(context, basis => basis switch
            {
                ProcurementPaymentBase.Approval => Day(r.ApprovedAt),
                ProcurementPaymentBase.OrderDate => order.OrderDate ?? Day(order.OrderedAt),
                ProcurementPaymentBase.InvoiceDate => order.InvoiceDate,
                ProcurementPaymentBase.SupplierShipment => order.ShippedOn,
                ProcurementPaymentBase.Receipt => Day(order.DeliveredAt),
                _ => null,
            }, ProcurementPaymentBase.ClientShipment, async () => await ClientShipmentAsync(r, ct), 0, ct);
            created += result.Created;
            pending.AddRange(result.Pending);
            notes.AddRange(result.Notes);
        }

        return new ProcurementScheduleResult(created, pending, notes);
    }

    // ---------- Общее ----------

    private sealed record Context(ProcurementRequest Request, ProcurementTermsTemplate Term, string Currency, decimal Total, string Prefix, FinanceFlow Flow,
        FinancePaymentCategory Category, string? Counterparty, string? Inn, string Document, Guid? OrderId, decimal? Rate, Guid? Actor, DateTimeOffset Now,
        DateOnly? StepDay, string? OrderNumber = null);

    /// <summary>
    /// Строки частей условий: сумма части — процент от суммы (последняя процентная часть при итоге 100 % забирает остаток округления) или
    /// фиксированная сумма; дата — событие + смещение. lateBase — событие, к которому добавляется extraDays (отсрочка клиента).
    /// </summary>
    private async Task<ProcurementScheduleResult> CreateAsync(Context c, Func<ProcurementPaymentBase, DateOnly?> dayOf, ProcurementPaymentBase lateBase,
        Func<Task<DateOnly?>> lateDay, int extraDays, CancellationToken ct)
    {
        var amounts = Amounts(c.Term.Parts, c.Total);
        var business = c.Term.DayKind == nameof(ProcurementDayKind.Business);
        var where = c.OrderNumber is { } n ? $"заказ {n}: " : "";
        int created = 0;
        var pending = new List<string>();
        var notes = new List<string>();
        for (var i = 0; i < c.Term.Parts.Count; i++)
        {
            var part = c.Term.Parts[i];
            var label = PartLabel(part, i);
            var key = c.Prefix + (c.Term.Keys is { } keys && i < keys.Count ? keys[i] : i.ToString());
            if (await KeyExistsAsync(key, ct))
            {
                continue;
            }

            if (!Enum.TryParse<ProcurementPaymentBase>(part.Base, out var basis) || basis == ProcurementPaymentBase.Manual)
            {
                notes.Add($"{where}{label} — по договорённости, внесите платёж в календарь вручную");
                continue;
            }

            if (amounts[i] is not { } amount || amount <= 0)
            {
                notes.Add($"{where}{label} — без суммы, не создаётся");
                continue;
            }

            var day = basis == lateBase ? await lateDay() : dayOf(basis);
            if (day is null && c.StepDay is { } step && ProcurementTermsTemplate.PrepaymentBases.Contains(part.Base))
            {
                day = step;
            }

            if (day is not { } baseDay)
            {
                pending.Add($"{where}{label} — после события «{BaseTitle(basis)}»");
                continue;
            }

            var offset = part.OffsetDays + (basis == ProcurementPaymentBase.ClientShipment ? extraDays : 0);
            var date = WorkflowCalendar.AddDays(baseDay, offset, business, await HolidaysAsync(ct));
            var currency = part.Amount is not null && part.Percent is null ? c.Term.Currency ?? c.Currency : c.Currency;
            db.FinancePlannedPayments.Add(new FinancePlannedPayment
            {
                Date = date,
                Flow = c.Flow,
                Category = c.Category,
                Amount = amount,
                Currency = currency,
                Rate = currency == c.Currency ? c.Rate : null,
                Counterparty = Cut(c.Counterparty, 200),
                CounterpartyInn = Cut(c.Inn, 20),
                DocumentNumber = Cut(c.Document, 100),
                Note = Cut($"Заявка {c.Request.Number}: «{c.Term.Name}», {label}" + (part.Note is { } note ? $" — {note}" : ""), 1000),
                PurchaseOrderId = c.OrderId,
                ProcurementRequestId = c.Request.Id,
                ScheduleKey = key,
                CreatedById = c.Actor,
                CreatedAt = c.Now,
            });
            created++;
        }

        return new ProcurementScheduleResult(created, pending, notes);
    }

    /// <summary>Суммы частей: процент от суммы (2 знака), последняя процентная часть при итоге ровно 100 % — остаток; фиксированная — как есть.</summary>
    public static decimal?[] Amounts(IReadOnlyList<ProcurementTermsPart> parts, decimal total)
    {
        var result = new decimal?[parts.Count];
        var percentParts = Enumerable.Range(0, parts.Count).Where(i => parts[i].Percent is > 0).ToList();
        var exact = percentParts.Sum(i => parts[i].Percent!.Value) == 100;
        decimal used = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i].Percent is { } p && p > 0)
            {
                result[i] = exact && i == percentParts[^1] ? total - used : Math.Round(total * p / 100m, 2, MidpointRounding.AwayFromZero);
                used += result[i]!.Value;
            }
            else if (parts[i].Amount is { } a && a > 0)
            {
                result[i] = a;
            }
        }

        return result;
    }

    public static string PartLabel(ProcurementTermsPart part, int index)
    {
        var what = part.Percent is { } p ? $"{p:0.##} %" : part.Amount is { } a ? ProcurementRules.Money(a) : "сумма не задана";
        var when = Enum.TryParse<ProcurementPaymentBase>(part.Base, out var b) ? BaseTitle(b) : part.Base;
        var shift = part.OffsetDays switch
        {
            0 => "",
            > 0 => $" + {part.OffsetDays} дн.",
            _ => $" − {-part.OffsetDays} дн.",
        };
        return $"часть {index + 1}: {what} от «{when}»{shift}";
    }

    public static string BaseTitle(ProcurementPaymentBase b) => b switch
    {
        ProcurementPaymentBase.OrderDate => "дата заказа",
        ProcurementPaymentBase.Approval => "согласование",
        ProcurementPaymentBase.SupplierShipment => "отгрузка поставщиком",
        ProcurementPaymentBase.Receipt => "приёмка",
        ProcurementPaymentBase.ClientShipment => "отгрузка клиенту",
        ProcurementPaymentBase.InvoiceDate => "дата счёта",
        _ => "вручную",
    };

    public static string Prefix(string party, Guid id) => $"{(party == Client ? "pr" : "po")}:{id:N}:";

    private async Task<bool> KeyExistsAsync(string key, CancellationToken ct) =>
        db.FinancePlannedPayments.Local.Any(p => p.ScheduleKey == key) || await db.FinancePlannedPayments.AsNoTracking().AnyAsync(p => p.ScheduleKey == key, ct);

    private async Task<bool> HasKeysAsync(string prefix, CancellationToken ct) =>
        db.FinancePlannedPayments.Local.Any(p => p.ScheduleKey != null && p.ScheduleKey.StartsWith(prefix))
        || await db.FinancePlannedPayments.AsNoTracking().AnyAsync(p => p.ScheduleKey != null && p.ScheduleKey.StartsWith(prefix), ct);

    /// <summary>Оформленные заказы по позициям заявки (кроме отменённых).</summary>
    private async Task<List<ProcurementPurchaseOrder>> OrdersAsync(ProcurementRequest r, CancellationToken ct)
    {
        var items = r.Items.Select(i => i.Id).ToList();
        return await db.ProcurementPurchaseOrders.AsNoTracking()
            .Where(o => o.Status != ProcurementOrderStatus.Cancelled && o.Items.Any(i => items.Contains(i.RequestItemId)))
            .OrderBy(o => o.CreatedAt).ToListAsync(ct);
    }

    private async Task<IReadOnlySet<DateOnly>> HolidaysAsync(CancellationToken ct) =>
        _holidays ??= (await db.WorkflowHolidays.AsNoTracking().Select(h => h.Date).ToListAsync(ct)).ToHashSet();

    private static DateOnly? Day(DateTimeOffset? at) => at is { } a ? WorkflowCalendar.Today(a) : null;

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..(max - 1)] + "…";
}
