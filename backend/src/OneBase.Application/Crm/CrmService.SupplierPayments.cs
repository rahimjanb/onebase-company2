using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Оплаты поставщику по поставкам ВЭД. График оплат заводу — строки «Финансы → Плановые платежи» (выплата, статья «Поставщик») с привязкой к
/// поставке: они же в платёжном календаре, и отметка об оплате в одном месте сразу видна в другом. Суммы поставщика видит сотрудник с правом
/// «CRM: себестоимость, маржа и закупка» или «Финансы: план». График вносят и правят менеджер сделки и руководитель продаж (с правом на себестоимость) и
/// финансы; отмечают оплату — руководитель продаж и финансы; привязывают уже заведённые платежи из календаря — только финансы: список открывает
/// все выплаты календаря.
/// </summary>
public sealed partial class CrmService
{
    private const string NoSupplierRight = "Суммы поставщика видны сотрудникам с правом «CRM: себестоимость, маржа и закупка» или «Финансы: план».";
    private const string NoSupplierPlanRight = "График оплат поставщику по этой сделке вносят её менеджер, руководитель продаж или финансы.";
    private const string NoSupplierPayRight = "Отметить оплату поставщику может руководитель продаж или сотрудник с правом «Финансы: план».";
    private const string NoSupplierLinkRight = "Привязать платёж из платёжного календаря может сотрудник с правом «Финансы: план».";

    private sealed record SupplierShipment(Guid Id, Guid DealId, string Title, decimal? InvoiceAmount, string InvoiceCurrency, string? InvoiceNumber, bool Cancelled,
        Guid? ManagerId, string? Manufacturer);

    private Task<SupplierShipment?> SupplierShipmentAsync(Guid id, CancellationToken ct) =>
        db.CrmShipments.AsNoTracking().Where(s => s.Id == id)
            .Select(s => new SupplierShipment(s.Id, s.DealId, s.Title, s.InvoiceAmount, s.InvoiceCurrency, s.InvoiceNumber, s.Cancelled, s.Deal!.ManagerId,
                s.Deal.Manufacturer!.Name))
            .FirstOrDefaultAsync(ct);

    private static void RequireSupplierSees(SupplierAccess access)
    {
        if (!access.Sees)
        {
            throw new FieldForbiddenException(NoSupplierRight);
        }
    }

    private static bool CanPlanSupplier(CrmContext ctx, SupplierAccess access, Guid? managerId) => access.Finance || (access.SeesCost && CanEdit(ctx, managerId));

    private static bool CanPaySupplier(CrmContext ctx, SupplierAccess access) => access.Finance || (access.SeesCost && ctx.Manages);

    /// <summary>Оплачено по строке: отмечена оплаченной — вся сумма; нет — сколько сверено с выпиской (ДДС).</summary>
    public static decimal SupplierPaid(FinancePlannedPayment p) => p.PaidOn is null ? p.MatchedAmount : p.Amount;

    /// <summary>
    /// Итоги оплат поставщику по валютам. Всего по поставке — сумма инвойса завода в его валюте, а без инвойса (или у отменённой поставки) —
    /// сумма графика; осталось считается по каждой поставке (переплата по одной не уменьшает долг по другой); не распределено — инвойс минус
    /// график. Первой идёт валюта с наибольшей суммой.
    /// </summary>
    public static List<SupplierMoneyLine> SupplierLines(
        IEnumerable<(decimal? Invoice, string InvoiceCurrency, bool Cancelled, IReadOnlyCollection<FinancePlannedPayment> Rows)> shipments, DateOnly today)
    {
        var lines = new Dictionary<string, (decimal Total, decimal Scheduled, decimal Paid, decimal Left, decimal Overdue, decimal Unscheduled)>();
        foreach (var s in shipments)
        {
            foreach (var currency in s.Rows.Select(r => r.Currency).Append(s.InvoiceCurrency).Distinct())
            {
                var rows = s.Rows.Where(r => r.Currency == currency).ToList();
                var invoice = !s.Cancelled && currency == s.InvoiceCurrency ? s.Invoice : null;
                if (rows.Count == 0 && invoice is null)
                {
                    continue;
                }

                var scheduled = rows.Sum(r => r.Amount);
                var paid = rows.Sum(SupplierPaid);
                var overdue = rows.Where(r => r.PaidOn is null && r.Date < today).Sum(r => r.Amount - r.MatchedAmount);
                var total = invoice ?? scheduled;
                var line = (total, scheduled, paid, Math.Max(total - paid, 0), overdue, invoice is { } i ? i - scheduled : 0);
                lines[currency] = lines.TryGetValue(currency, out var l)
                    ? (l.Total + line.Item1, l.Scheduled + line.Item2, l.Paid + line.Item3, l.Left + line.Item4, l.Overdue + line.Item5, l.Unscheduled + line.Item6)
                    : line;
            }
        }

        return lines.OrderByDescending(x => x.Value.Total).ThenBy(x => x.Key)
            .Select(x => new SupplierMoneyLine(x.Key, x.Value.Total, x.Value.Scheduled, x.Value.Paid, x.Value.Left, x.Value.Overdue, x.Value.Unscheduled)).ToList();
    }

    /// <summary>Ближайший неоплаченный платёж с сегодняшнего дня (просроченные — в итогах «просрочено»); в один день в одной валюте — суммой.</summary>
    public static SupplierNextPayment? NextSupplierPayment(IEnumerable<FinancePlannedPayment> rows, DateOnly today)
    {
        var open = rows.Where(r => r.PaidOn is null && r.Date >= today && r.Amount > r.MatchedAmount).OrderBy(r => r.Date).ThenBy(r => r.CreatedAt).ToList();
        if (open.Count == 0)
        {
            return null;
        }

        var first = open[0];
        return new SupplierNextPayment(first.Date, open.Where(r => r.Date == first.Date && r.Currency == first.Currency).Sum(r => r.Amount - r.MatchedAmount), first.Currency);
    }

    public async Task<ShipmentPayments> ShipmentPaymentsAsync(CrmContext ctx, SupplierAccess access, Guid shipmentId, CancellationToken ct)
    {
        RequireSupplierSees(access);
        var s = await SupplierShipmentAsync(shipmentId, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        var rows = await db.FinancePlannedPayments.AsNoTracking().Where(p => p.ShipmentId == shipmentId).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt).ToListAsync(ct);
        var today = Today;
        var items = rows.Select(p => new ShipmentPaymentRow(p.Id, p.Date, p.Amount, p.Currency, p.PaidOn, SupplierPaid(p), p.MatchedAmount, p.Rate, p.Counterparty,
            p.DocumentNumber, p.Note, p.PaidOn is null && p.Date < today && p.Amount > p.MatchedAmount)).ToList();
        return new ShipmentPayments(items, SupplierLines([(s.InvoiceAmount, s.InvoiceCurrency, s.Cancelled, rows)], today), NextSupplierPayment(rows, today),
            s.Manufacturer, s.InvoiceNumber, s.InvoiceCurrency, CanPlanSupplier(ctx, access, s.ManagerId), CanPaySupplier(ctx, access), access.Finance);
    }

    public async Task<Guid> AddShipmentPaymentAsync(CrmContext ctx, SupplierAccess access, Guid shipmentId, ShipmentPaymentInput input, CancellationToken ct)
    {
        RequireSupplierSees(access);
        var s = await SupplierShipmentAsync(shipmentId, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        if (!CanPlanSupplier(ctx, access, s.ManagerId))
        {
            throw new FieldForbiddenException(NoSupplierPlanRight);
        }

        if (input.PaidOn is not null && !CanPaySupplier(ctx, access))
        {
            throw new FieldForbiddenException(NoSupplierPayRight);
        }

        var payment = new FinancePlannedPayment
        {
            Currency = s.InvoiceCurrency, Flow = FinanceFlow.Out, Category = FinancePaymentCategory.Supplier, ShipmentId = shipmentId, CreatedById = ctx.UserId,
        };
        ApplyShipmentPayment(payment, input, true, s);
        payment.PaidOn = input.PaidOn is { } paidOn ? PaidDate(paidOn) : null;
        db.FinancePlannedPayments.Add(payment);
        Audit(ctx, "crm.shipment.payment.add", "crm.deal", s.DealId,
            new { Shipment = s.Id, Payment = payment.Id, payment.Date, payment.Amount, payment.Currency, payment.PaidOn });
        await db.SaveChangesAsync(ct);
        return payment.Id;
    }

    /// <summary>Изменить строку графика: неоплаченную — кто вносит график, оплаченную — кто отмечает оплату. Отметку об оплате здесь не меняют.</summary>
    public async Task UpdateShipmentPaymentAsync(CrmContext ctx, SupplierAccess access, Guid id, ShipmentPaymentInput input, CancellationToken ct)
    {
        var (payment, s) = await ShipmentPaymentAsync(access, id, ct);
        if (payment.PaidOn is not null ? !CanPaySupplier(ctx, access) : !CanPlanSupplier(ctx, access, s.ManagerId))
        {
            throw new FieldForbiddenException(payment.PaidOn is not null ? NoSupplierPayRight : NoSupplierPlanRight);
        }

        var before = (payment.Amount, payment.Currency);
        ApplyShipmentPayment(payment, input, false, s);
        if (payment.MatchedAmount > 0 && (payment.Currency != before.Currency || payment.Amount < payment.MatchedAmount))
        {
            throw new FieldConflictException(
                $"Платёж сверен с оплатами ДДС на {payment.MatchedAmount:N2} {before.Currency}: валюту не меняют, сумма — не меньше сверенной.");
        }

        payment.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.shipment.payment.update", "crm.deal", s.DealId, new { Shipment = s.Id, Payment = payment.Id, payment.Date, payment.Amount, payment.Currency });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Отметить оплату: дата (пусто — сегодня), оплаченная сумма (пусто — вся). Оплачено меньше — строка становится оплаченной на эту сумму, а
    /// остаток — новой строкой с тем же сроком: в календаре и плане остаётся ровно то, что ещё платить.
    /// </summary>
    public async Task PayShipmentPaymentAsync(CrmContext ctx, SupplierAccess access, Guid id, ShipmentPaymentPayInput input, CancellationToken ct)
    {
        var (payment, s) = await ShipmentPaymentAsync(access, id, ct);
        if (!CanPaySupplier(ctx, access))
        {
            throw new FieldForbiddenException(NoSupplierPayRight);
        }

        if (payment.PaidOn is not null)
        {
            throw new FieldConflictException("Платёж уже отмечен оплаченным.");
        }

        var paidOn = PaidDate(input.PaidOn);
        var paid = input.Amount is { } amount ? Math.Round(amount, 2) : payment.Amount;
        if (paid <= 0)
        {
            throw new FieldValidationException("Оплаченная сумма должна быть больше нуля.");
        }

        if (paid > payment.Amount)
        {
            throw new FieldValidationException(
                $"Оплачено больше суммы платежа ({payment.Amount:N2} {payment.Currency}) — увеличьте сумму платежа или добавьте ещё одну строку.");
        }

        if (paid < payment.MatchedAmount)
        {
            throw new FieldValidationException($"По выписке уже сверено {payment.MatchedAmount:N2} {payment.Currency} — оплачено не меньше.");
        }

        var rate = input.Rate is null ? payment.Rate : SupplierRate(input.Rate, payment.Currency);
        Guid? rest = null;
        if (paid < payment.Amount)
        {
            var remainder = new FinancePlannedPayment
            {
                Date = payment.Date, Flow = payment.Flow, Category = payment.Category, Amount = payment.Amount - paid, Currency = payment.Currency,
                Counterparty = payment.Counterparty, DocumentNumber = payment.DocumentNumber, Note = payment.Note, ShipmentId = payment.ShipmentId,
                LegalEntityId = payment.LegalEntityId, CashFlowItemId = payment.CashFlowItemId, CounterpartyInn = payment.CounterpartyInn, Rate = payment.Rate,
                CreatedById = ctx.UserId,
            };
            db.FinancePlannedPayments.Add(remainder);
            payment.Amount = paid;
            rest = remainder.Id;
        }

        (payment.PaidOn, payment.Rate, payment.UpdatedAt) = (paidOn, rate, clock.GetUtcNow());
        Audit(ctx, "crm.shipment.payment.paid", "crm.deal", s.DealId,
            new { Shipment = s.Id, Payment = payment.Id, payment.PaidOn, Paid = payment.Amount, payment.Currency, Remainder = rest });
        await db.SaveChangesAsync(ct);
    }

    public async Task UnpayShipmentPaymentAsync(CrmContext ctx, SupplierAccess access, Guid id, CancellationToken ct)
    {
        var (payment, s) = await ShipmentPaymentAsync(access, id, ct);
        if (!CanPaySupplier(ctx, access))
        {
            throw new FieldForbiddenException(NoSupplierPayRight);
        }

        if (payment.PaidOn is null)
        {
            return;
        }

        (payment.PaidOn, payment.UpdatedAt) = (null, clock.GetUtcNow());
        Audit(ctx, "crm.shipment.payment.unpaid", "crm.deal", s.DealId, new { Shipment = s.Id, Payment = payment.Id, payment.Amount, payment.Currency });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Удалить строку графика — только неоплаченную и не сверенную с выпиской (как в календаре).</summary>
    public async Task DeleteShipmentPaymentAsync(CrmContext ctx, SupplierAccess access, Guid id, CancellationToken ct)
    {
        var (payment, s) = await ShipmentPaymentAsync(access, id, ct);
        if (!CanPlanSupplier(ctx, access, s.ManagerId))
        {
            throw new FieldForbiddenException(NoSupplierPlanRight);
        }

        if (payment.PaidOn is not null)
        {
            throw new FieldConflictException("Платёж оплачен — сначала снимите отметку об оплате.");
        }

        if (payment.MatchedAmount > 0)
        {
            throw new FieldConflictException("Платёж сверен с оплатами ДДС — сначала снимите сверку в «AI-финансисте».");
        }

        db.FinancePlannedPayments.Remove(payment);
        Audit(ctx, "crm.shipment.payment.delete", "crm.deal", s.DealId, new { Shipment = s.Id, Payment = payment.Id, payment.Date, payment.Amount, payment.Currency });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Плановые выплаты, которые можно привязать к поставке: без заказа, заявки и другой поставки; текст — по контрагенту, номеру и примечанию.
    /// Сначала — платежи этому поставщику (по названию производителя сделки), затем статья «Поставщик», затем свежие.
    /// </summary>
    public async Task<List<LinkablePaymentRow>> LinkablePaymentsAsync(SupplierAccess access, Guid shipmentId, string? search, CancellationToken ct)
    {
        if (!access.Finance)
        {
            throw new FieldForbiddenException(NoSupplierLinkRight);
        }

        var s = await SupplierShipmentAsync(shipmentId, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        var q = db.FinancePlannedPayments.AsNoTracking()
            .Where(p => p.Flow == FinanceFlow.Out && p.ShipmentId == null && p.PurchaseOrderId == null && p.ProcurementRequestId == null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            q = q.Where(p => (p.Counterparty != null && p.Counterparty.ToLower().Contains(text)) || (p.DocumentNumber != null && p.DocumentNumber.ToLower().Contains(text))
                             || (p.Note != null && p.Note.ToLower().Contains(text)));
        }

        var rows = await q.OrderByDescending(p => p.Date).ThenByDescending(p => p.CreatedAt).Take(300).ToListAsync(ct);
        var supplier = s.Manufacturer?.Trim().ToLowerInvariant();
        return rows.OrderByDescending(p => !string.IsNullOrEmpty(supplier) && p.Counterparty?.ToLowerInvariant().Contains(supplier) == true)
            .ThenByDescending(p => p.Category == FinancePaymentCategory.Supplier).ThenByDescending(p => p.Date).Take(50)
            .Select(p => new LinkablePaymentRow(p.Id, p.Date, p.Amount, p.Currency, p.Category.ToString(), p.Counterparty, p.DocumentNumber, p.Note, p.PaidOn)).ToList();
    }

    public async Task LinkShipmentPaymentAsync(CrmContext ctx, SupplierAccess access, Guid shipmentId, Guid? paymentId, CancellationToken ct)
    {
        if (!access.Finance)
        {
            throw new FieldForbiddenException(NoSupplierLinkRight);
        }

        var s = await SupplierShipmentAsync(shipmentId, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        var id = paymentId ?? throw new FieldValidationException("Выберите платёж из платёжного календаря.");
        var payment = await db.FinancePlannedPayments.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Плановый платёж не найден.");
        if (payment.ShipmentId == shipmentId)
        {
            return;
        }

        if (payment.ShipmentId is not null)
        {
            throw new FieldConflictException("Платёж уже привязан к другой поставке — сначала отвяжите его там.");
        }

        if (payment.Flow != FinanceFlow.Out)
        {
            throw new FieldValidationException("К поставке привязывают только выплаты.");
        }

        if (payment.PurchaseOrderId is not null || payment.ProcurementRequestId is not null)
        {
            throw new FieldConflictException("Платёж относится к заказу или заявке снабжения — к поставке его не привязать.");
        }

        (payment.ShipmentId, payment.UpdatedAt) = (shipmentId, clock.GetUtcNow());
        Audit(ctx, "crm.shipment.payment.link", "crm.deal", s.DealId, new { Shipment = s.Id, Payment = payment.Id, payment.Date, payment.Amount, payment.Currency });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Отвязать платёж от поставки: он остаётся в плановых платежах.</summary>
    public async Task UnlinkShipmentPaymentAsync(CrmContext ctx, SupplierAccess access, Guid id, CancellationToken ct)
    {
        if (!access.Finance)
        {
            throw new FieldForbiddenException(NoSupplierLinkRight);
        }

        var (payment, s) = await ShipmentPaymentAsync(access, id, ct);
        (payment.ShipmentId, payment.UpdatedAt) = (null, clock.GetUtcNow());
        Audit(ctx, "crm.shipment.payment.unlink", "crm.deal", s.DealId, new { Shipment = s.Id, Payment = payment.Id, payment.Amount, payment.Currency });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// «Поставщику» по сделке: итоги оплат поставщику по всем её поставкам, ближайший платёж; получено от клиента (график сделки) и оплачено
    /// поставщику в сумах — по курсу строки, курсу сделки для её валюты или курсу плана — и разница: меньше нуля — поставщику платим из своих.
    /// </summary>
    public async Task<DealSupplierSummary> DealSupplierAsync(SupplierAccess access, Guid dealId, CancellationToken ct)
    {
        RequireSupplierSees(access);
        var deal = await db.CrmDeals.AsNoTracking().Where(d => d.Id == dealId)
                       .Select(d => new { d.Currency, d.ExchangeRate, Payments = d.Payments.Select(p => new { p.Amount, p.PaidOn, p.PaidAmount }).ToList() })
                       .FirstOrDefaultAsync(ct)
                   ?? throw new FieldNotFoundException("Сделка не найдена.");
        var shipments = await db.CrmShipments.AsNoTracking().Where(s => s.DealId == dealId).OrderBy(s => s.CreatedAt)
            .Select(s => new { s.Id, s.Title, s.InvoiceAmount, s.InvoiceCurrency, s.Cancelled }).ToListAsync(ct);
        var ids = shipments.Select(s => s.Id).ToList();
        var rows = ids.Count == 0
            ? []
            : await db.FinancePlannedPayments.AsNoTracking().Where(p => p.ShipmentId != null && ids.Contains(p.ShipmentId.Value)).ToListAsync(ct);
        var today = Today;
        var lines = SupplierLines(
            shipments.Select(s => (s.InvoiceAmount, s.InvoiceCurrency, s.Cancelled, (IReadOnlyCollection<FinancePlannedPayment>)rows.Where(r => r.ShipmentId == s.Id).ToList())),
            today);
        var rates = await RatesAsync(ct);
        var missing = new SortedSet<string>();
        decimal? ToUzs(decimal amount, string currency, decimal? own)
        {
            var value = Uzs(amount, currency, rates, own);
            if (value is null)
            {
                missing.Add(currency);
            }

            return value;
        }

        var clientPaid = deal.Payments.Sum(p => p.PaidAmount ?? (p.PaidOn is null ? 0 : p.Amount));
        var client = clientPaid == 0 ? 0 : ToUzs(clientPaid, deal.Currency, deal.Currency == "UZS" ? null : deal.ExchangeRate);
        var parts = rows.Where(r => SupplierPaid(r) > 0)
            .Select(r => ToUzs(SupplierPaid(r), r.Currency, r.Rate ?? (r.Currency == deal.Currency && deal.Currency != "UZS" ? deal.ExchangeRate : null))).ToList();
        decimal? supplier = parts.All(x => x is not null) ? Math.Round(parts.Sum(x => x!.Value), 2) : null;
        return new DealSupplierSummary(lines, NextSupplierPayment(rows, today), shipments.Select(s => new CrmRef(s.Id, s.Title)).ToList(), client, supplier,
            client is { } c && supplier is { } p ? c - p : null, missing.ToList());
    }

    private async Task<(FinancePlannedPayment Payment, SupplierShipment Shipment)> ShipmentPaymentAsync(SupplierAccess access, Guid id, CancellationToken ct)
    {
        RequireSupplierSees(access);
        var payment = await db.FinancePlannedPayments.FirstOrDefaultAsync(p => p.Id == id && p.ShipmentId != null, ct)
                      ?? throw new FieldNotFoundException("Оплата поставщику не найдена.");
        var shipment = await SupplierShipmentAsync(payment.ShipmentId!.Value, ct) ?? throw new FieldNotFoundException("Поставка не найдена.");
        return (payment, shipment);
    }

    private void ApplyShipmentPayment(FinancePlannedPayment p, ShipmentPaymentInput input, bool creating, SupplierShipment s)
    {
        var date = input.Date ?? throw new FieldValidationException("Укажите срок оплаты.");
        CheckDate(date, creating ? null : p.Date, "Срок оплаты");
        p.Date = date;
        p.Amount = PlanAmount(input.Amount, "Укажите сумму оплаты поставщику.");
        p.Currency = PlanCurrency(input.Currency ?? p.Currency);
        p.Counterparty = Text(input.Counterparty, 200, "Поставщик") ?? (creating ? s.Manufacturer?.Trim() : null);
        p.DocumentNumber = Text(input.DocumentNumber, 100, "Номер документа") ?? (creating ? s.InvoiceNumber : null);
        p.Note = Text(input.Note, 1000, "Примечание");
        p.Rate = SupplierRate(input.Rate, p.Currency);
    }

    /// <summary>Курс валюты платежа к суму (сумов за единицу); у сумового платежа курса нет.</summary>
    private static decimal? SupplierRate(decimal? rate, string currency) =>
        currency == "UZS" || rate is null ? null
        : rate is > 0 and < 1_000_000 ? Math.Round(rate.Value, 4)
        : throw new FieldValidationException("Курс к суму указан неверно.");

    /// <summary>Платёж по поставке изменён в платёжном календаре — запись в журнал сделки.</summary>
    private async Task ShipmentMoneyEventAsync(PlanContext ctx, FinancePlannedPayment payment, string what, CancellationToken ct)
    {
        if (payment.ShipmentId is not { } shipmentId)
        {
            return;
        }

        var dealId = await db.CrmShipments.AsNoTracking().Where(s => s.Id == shipmentId).Select(s => (Guid?)s.DealId).FirstOrDefaultAsync(ct);
        if (dealId is { } deal)
        {
            Audit(ctx, "crm.shipment.payment.calendar", "crm.deal", deal, new { Shipment = shipmentId, Payment = payment.Id, payment.Amount, payment.Currency, What = what });
        }
    }

    /// <summary>Названия поставок для строк плана и календаря.</summary>
    private async Task<Dictionary<Guid, string>> ShipmentTitlesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return list.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.CrmShipments.AsNoTracking().Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Title, ct);
    }
}
