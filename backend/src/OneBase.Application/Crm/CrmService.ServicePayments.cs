using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Crm;

/// <summary>
/// Деньги сервисной заявки. Оплата клиента — только журнал оплат CRM (crm.Receipts): наличные инженер записывает «получил» (для заявки уже
/// оплачено), касса принимает их с номером ПКО или чека — тогда появляется оплата клиента; безнал касса отмечает по выписке — оплата клиента
/// сразу. Выручка — только продажи CRM (crm.Sales): запчасти — при выдаче (списание из резерва заявки), выезд, диагностика и работы — при
/// выполнении; цены — из согласованного КП с НДС, в сумме ровно итог КП. Оплата не создаёт выручку, выдача не создаёт оплату — деньги и
/// выручка учитываются по одному разу. Возврат денег — отрицательная оплата со ссылкой на исходную. Каждое действие — одна запись в базе
/// (оплата, журнал оплат, статус и история заявки) внутри повтора при одновременном изменении; создание — с ключом повтора формы.
/// </summary>
public sealed partial class CrmService
{
    private const string PartsDirection = "Запчасти";
    private const string ServiceDirection = "Сервис";

    private static CrmContext CrmOf(ServiceContext ctx) => new(ctx.UserId, ctx.Manages);

    private static void RequireCash(ServiceContext ctx)
    {
        if (!ctx.Cash)
        {
            throw new FieldForbiddenException("Это делает касса сервиса (бухгалтер).");
        }
    }

    private static string Sum(decimal value) => ProcurementRules.Money(value);

    private static string Day(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string PaymentStatusLabel(CrmServicePaymentStatus status) => status switch
    {
        CrmServicePaymentStatus.AtEngineer => "У инженера",
        CrmServicePaymentStatus.Posted => "Проведена",
        _ => "Отменена",
    };

    private static string MethodText(CrmServicePaymentMethod method) => method == CrmServicePaymentMethod.Cash ? "наличными" : "по счёту";

    /// <summary>Направление продаж по названию из справочника CRM («Запчасти», «Сервис»); нет — без направления.</summary>
    private async Task<Guid?> DirectionIdAsync(string name, CancellationToken ct) =>
        await db.CrmDictionary.AsNoTracking().Where(d => d.Kind == CrmDictionaryKind.Direction && d.IsActive && d.Name == name).Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync(ct);

    private async Task<CrmServiceTicket> MoneyTicketAsync(Guid id, CancellationToken ct) =>
        await db.CrmServiceTickets.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");

    private async Task<CrmServicePayment> PaymentAsync(Guid id, CancellationToken ct) =>
        await db.CrmServicePayments.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Оплата не найдена.");

    private DateOnly PastDate(DateOnly? value, string what)
    {
        var date = value ?? Today;
        if (date > Today)
        {
            throw new FieldValidationException($"{what} — не позже сегодняшнего дня.");
        }

        CheckDate(date, null, what);
        return date;
    }

    // ---------- Цены продажи из КП ----------

    /// <summary>
    /// Суммы строк КП с НДС: НДС КП делится по строкам пропорционально их сумме, по целым сумам, остаток — строкам с наибольшей дробной частью.
    /// Сумма по всем строкам — ровно итог КП.
    /// </summary>
    public static Dictionary<Guid, decimal> GrossOf(CrmQuote quote, IReadOnlyCollection<CrmQuoteLine> lines)
    {
        var result = lines.ToDictionary(l => l.Id, l => l.Amount);
        var subtotal = lines.Sum(l => l.Amount);
        if (subtotal <= 0 || quote.VatAmount <= 0)
        {
            return result;
        }

        var shares = lines.Select(l => (Line: l, Exact: quote.VatAmount * l.Amount / subtotal)).ToList();
        var whole = shares.ToDictionary(x => x.Line.Id, x => Math.Floor(x.Exact));
        var rest = quote.VatAmount - whole.Values.Sum();
        foreach (var x in shares.OrderByDescending(x => x.Exact - Math.Floor(x.Exact)).ThenBy(x => x.Line.LineNo))
        {
            if (rest < 1)
            {
                break;
            }

            whole[x.Line.Id] += 1;
            rest -= 1;
        }

        foreach (var l in lines)
        {
            result[l.Id] = l.Amount + whole[l.Id];
        }

        return result;
    }

    /// <summary>
    /// Сумма продажи запчасти за выдаваемое количество: доля её суммы в КП с НДС по нарастающей — (продано + выдаётся) минус уже продано, так что
    /// выданное целиком стоит ровно столько, сколько в КП.
    /// </summary>
    public static decimal PartSaleAmount(decimal gross, decimal quoted, decimal soldBefore, decimal quantity) =>
        quoted <= 0 ? 0 : Share(gross, quoted, soldBefore + quantity) - Share(gross, quoted, soldBefore);

    private static decimal Share(decimal gross, decimal quoted, decimal count) => Math.Round(gross * count / quoted, 2, MidpointRounding.AwayFromZero);

    // ---------- Оплаты ----------

    /// <summary>
    /// Записать оплату по заявке. Наличные у инженера — записывает тот, кто ведёт заявку (статус «у инженера», в кассе — уведомление); касса
    /// принимает наличные и безнал сразу проведёнными — с номером документа, оплата клиента появляется в журнале. Гарантийный случай не
    /// оплачивается. Платить можно и по закрытой заявке (долг остаётся в дебиторке). Повтор с тем же ключом возвращает записанную оплату.
    /// </summary>
    public Task<Guid> RecordPaymentAsync(ServiceContext ctx, Guid ticketId, ServicePaymentInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        if (input.ClientKey is { } key
            && await db.CrmServicePayments.AsNoTracking().Where(p => p.CreatedById == ctx.UserId && p.ClientKey == key).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct) is { } done)
        {
            return done;
        }

        var t = await MoneyTicketAsync(ticketId, ct);
        var method = Parse<CrmServicePaymentMethod>(input.Method, "Способ оплаты") ?? throw new FieldValidationException("Укажите способ оплаты: наличные или по счёту.");
        var posted = input.Posted ?? ctx.Cash;
        if (method == CrmServicePaymentMethod.Bank)
        {
            if (input.Posted == false)
            {
                throw new FieldValidationException("Оплата по счёту проводится сразу — по выписке банка.");
            }

            if (!ctx.Cash)
            {
                throw new FieldForbiddenException("Поступление по счёту отмечает касса сервиса (бухгалтер) по выписке банка.");
            }

            posted = true;
        }
        else if (posted)
        {
            RequireCash(ctx);
        }
        else
        {
            RequireTicket(ctx, t);
        }

        if (t.Warranty == true)
        {
            throw new FieldConflictException("Гарантийный случай бесплатен для клиента — оплаты по заявке нет.");
        }

        var amount = Positive(input.Amount, "Укажите сумму оплаты.", "Сумма оплаты должна быть больше нуля.", 2);
        var date = PastDate(input.Date, "Дата оплаты");
        var document = Text(input.DocumentNumber, 100, "Номер документа");
        if (posted && document is null)
        {
            throw new FieldValidationException(method == CrmServicePaymentMethod.Cash ? "Укажите номер приходного кассового ордера или чека." : "Укажите номер платёжного поручения.");
        }

        var (quotes, _) = await serviceSync.QuotesAsync(t.Id, ct);
        var quote = ServiceTicketSync.ActiveQuote(quotes);
        var before = await serviceSync.FactsAsync(t, ct);
        var payment = new CrmServicePayment
        {
            TicketId = t.Id, ClientId = t.ClientId, QuoteId = quote?.Id, Method = method, Status = CrmServicePaymentStatus.AtEngineer, Amount = amount, Date = date,
            InvoiceNumber = Text(input.InvoiceNumber, 100, "Счёт на оплату") ?? (method == CrmServicePaymentMethod.Bank ? quote?.InvoiceNumber : null),
            DocumentNumber = document, Note = Text(input.Note, 1000, "Примечание"), ReceivedById = ctx.UserId, ClientKey = input.ClientKey, CreatedById = ctx.UserId,
        };
        db.CrmServicePayments.Add(payment);
        var who = await db.Users.AsNoTracking().Where(u => u.Id == ctx.UserId).Select(u => u.FullName).FirstAsync(ct);
        string text;
        if (posted)
        {
            await PostReceiptAsync(ctx, t, payment, null, ct);
            text = method == CrmServicePaymentMethod.Cash
                ? $"Оплата наличными в кассу: {Sum(amount)} сум от {Day(date)}, ПКО № {document}"
                : $"Поступление по счёту{(payment.InvoiceNumber is { } inv ? $" № {inv}" : "")}: {Sum(amount)} сум от {Day(date)}, п/п № {document}";
        }
        else
        {
            text = $"Оплата наличными: {Sum(amount)} сум от {Day(date)} — у инженера ({who}), сдать в кассу";
        }

        serviceSync.Event(t.Id, CrmServiceEventKind.Payment, ctx.UserId, text + (payment.Note is { } note ? $". {note}" : ""), "payment", payment.Id);
        await AfterMoneyAsync(t, before, ctx.UserId, ct);
        if (!posted)
        {
            var client = await ClientNameAsync(t.ClientId, ct);
            await serviceSync.NotifyCashAsync(ctx.UserId, $"Наличные у инженера: {Sum(amount)} сум (заявка №{t.Number})",
                $"{who} получил от клиента «{client}» {Sum(amount)} сум {Day(date)} — принять в кассу.", $"/service/{t.Id}", ct);
        }

        Audit(ctx, "service.payment.create", t.Id, new { t.Number, Payment = payment.Id, Method = method.ToString(), amount, Posted = posted });
        await db.SaveChangesAsync(ct);
        return payment.Id;
    });

    /// <summary>
    /// Касса принимает наличные инженера: номер ПКО или чека — оплата проведена, в журнале оплат появляется оплата клиента (датой получения от
    /// клиента). Повторное проведение ничего не делает.
    /// </summary>
    public Task PostPaymentAsync(ServiceContext ctx, Guid id, ServicePaymentPostInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        RequireCash(ctx);
        var payment = await PaymentAsync(id, ct);
        if (payment.Status == CrmServicePaymentStatus.Posted)
        {
            return true;
        }

        if (payment.Status == CrmServicePaymentStatus.Cancelled)
        {
            throw new FieldConflictException("Оплата отменена — провести её нельзя.");
        }

        var t = await MoneyTicketAsync(payment.TicketId, ct);
        payment.DocumentNumber = Text(input.DocumentNumber, 100, "Номер документа") ?? throw new FieldValidationException("Укажите номер приходного кассового ордера или чека.");
        payment.UpdatedAt = ServiceNow;
        await PostReceiptAsync(ctx, t, payment, null, ct);
        var engineer = payment.ReceivedById is { } r ? await db.Users.AsNoTracking().Where(u => u.Id == r).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
        serviceSync.Event(t.Id, CrmServiceEventKind.Payment, ctx.UserId,
            $"Наличные {Sum(payment.Amount)} сум (получил{(engineer is null ? "" : $" {engineer}")} {Day(payment.Date)}) сданы в кассу: ПКО № {payment.DocumentNumber}", "payment",
            payment.Id);
        t.UpdatedAt = ServiceNow;
        Audit(ctx, "service.payment.post", t.Id, new { t.Number, Payment = payment.Id, payment.Amount, payment.DocumentNumber });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Оплата клиента в журнале оплат CRM по проведённой оплате заявки (возврат — отрицательная, со ссылкой на исходную оплату клиента); оплата
    /// заявки — «проведена». Направление — «Сервис». Не сохраняет.
    /// </summary>
    private async Task PostReceiptAsync(ServiceContext ctx, CrmServiceTicket t, CrmServicePayment payment, Guid? refundOfReceipt, CancellationToken ct)
    {
        var received = payment.ReceivedById is { } r && r != ctx.UserId
            ? await db.Users.AsNoTracking().Where(u => u.Id == r).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        var notes = payment.Amount < 0
            ? $"Возврат денег по сервисной заявке №{t.Number}{(payment.Note is { } why ? $": {why}" : "")}"
            : $"Сервисная заявка №{t.Number}"
              + (payment.InvoiceNumber is { } inv ? $", счёт № {inv}" : "")
              + (received is null ? "" : $"; наличные получил {received} {Day(payment.Date)}, сданы в кассу {Day(Today)}");
        var receipt = new CrmReceipt
        {
            ClientId = payment.ClientId, DirectionId = await DirectionIdAsync(ServiceDirection, ct), Date = payment.Date, Amount = payment.Amount,
            Method = payment.Method == CrmServicePaymentMethod.Cash ? CrmReceiptMethod.Cash : CrmReceiptMethod.Bank, DocumentNumber = payment.DocumentNumber,
            Notes = Cut(notes, 2000), RefundOfId = refundOfReceipt, CreatedById = ctx.UserId,
        };
        db.CrmReceipts.Add(receipt);
        (payment.ReceiptId, payment.Status, payment.PostedById, payment.PostedAt) = (receipt.Id, CrmServicePaymentStatus.Posted, ctx.UserId, ServiceNow);
        Audit(CrmOf(ctx), "crm.receipt.create", "crm.client", receipt.ClientId,
            new { Receipt = receipt.Id, receipt.Date, receipt.Amount, Method = receipt.Method.ToString(), Ticket = t.Number });
    }

    /// <summary>
    /// Отменить ошибочную оплату (или возврат) с причиной: проведённую — касса (оплата клиента в журнале отменяется вместе с ней), наличные у
    /// инженера — тот, кто их записал, руководитель сервиса или касса. Оплату с действующим возвратом не отменить — сначала возврат.
    /// </summary>
    public Task CancelPaymentAsync(ServiceContext ctx, Guid id, ServicePaymentCancelInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var payment = await PaymentAsync(id, ct);
        if (payment.Status == CrmServicePaymentStatus.Cancelled)
        {
            return true;
        }

        if (payment.Status == CrmServicePaymentStatus.Posted)
        {
            RequireCash(ctx);
        }
        else if (!ctx.Cash && !ctx.Manages && payment.ReceivedById != ctx.UserId)
        {
            throw new FieldForbiddenException("Отменить запись о наличных может тот, кто их получил, руководитель сервиса или касса.");
        }

        var reason = Required(input.Reason, 1000, "Причина отмены");
        if (payment.RefundOfId is null
            && await db.CrmServicePayments.AnyAsync(p => p.RefundOfId == payment.Id && p.Status != CrmServicePaymentStatus.Cancelled, ct))
        {
            throw new FieldConflictException("По этой оплате оформлен возврат денег — сначала отмените возврат.");
        }

        var t = await MoneyTicketAsync(payment.TicketId, ct);
        var before = await serviceSync.FactsAsync(t, ct);
        if (payment.ReceiptId is { } receiptId && await db.CrmReceipts.Include(r => r.Client).FirstOrDefaultAsync(r => r.Id == receiptId, ct) is { } receipt)
        {
            Change(CrmOf(ctx), CrmChanges.Receipt, receipt.Id, CrmChanges.Cancel, receipt.ClientId, reason, Snapshot(receipt, receipt.Client?.Name), null);
            (receipt.CancelledAt, receipt.CancelledById, receipt.CancelReason, receipt.UpdatedAt) = (ServiceNow, ctx.UserId, Cut(reason, 1000), ServiceNow);
            Audit(CrmOf(ctx), "crm.receipt.cancel", "crm.client", receipt.ClientId, new { Receipt = receipt.Id, receipt.Amount, reason, Ticket = t.Number });
        }

        var was = payment.Status;
        (payment.Status, payment.CancelledAt, payment.CancelledById, payment.CancelReason, payment.UpdatedAt) =
            (CrmServicePaymentStatus.Cancelled, ServiceNow, ctx.UserId, reason, ServiceNow);
        serviceSync.Event(t.Id, CrmServiceEventKind.Payment, ctx.UserId,
            $"{(payment.Amount < 0 ? "Отменён возврат денег" : was == CrmServicePaymentStatus.AtEngineer ? "Отменена запись о наличных" : "Отменена оплата")} "
            + $"{Sum(Math.Abs(payment.Amount))} сум от {Day(payment.Date)}: {reason}", "payment", payment.Id);
        await AfterMoneyAsync(t, before, ctx.UserId, ct);
        Audit(ctx, "service.payment.cancel", t.Id, new { t.Number, Payment = payment.Id, payment.Amount, reason });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Вернуть деньги клиенту по проведённой оплате (касса): не больше, чем по ней ещё не возвращено, и не больше свободных денег заявки
    /// (проведено минус продано по заявке). В журнале оплат — отрицательная оплата со ссылкой на исходную; аванс клиента уменьшается. Повтор
    /// с тем же ключом возвращает записанный возврат.
    /// </summary>
    public Task<Guid> RefundPaymentAsync(ServiceContext ctx, Guid id, ServiceRefundInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        RequireCash(ctx);
        if (input.ClientKey is { } key
            && await db.CrmServicePayments.AsNoTracking().Where(p => p.CreatedById == ctx.UserId && p.ClientKey == key).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct) is { } done)
        {
            return done;
        }

        var original = await PaymentAsync(id, ct);
        if (original.Status != CrmServicePaymentStatus.Posted || original.Amount <= 0)
        {
            throw new FieldConflictException(original.Status == CrmServicePaymentStatus.AtEngineer
                ? "Наличные ещё у инженера — сначала примите их в кассу (или отмените запись, если инженер вернул их клиенту)."
                : "Вернуть можно только по проведённой оплате.");
        }

        var t = await MoneyTicketAsync(original.TicketId, ct);
        var amount = Positive(input.Amount, "Укажите сумму возврата.", "Сумма возврата должна быть больше нуля.", 2);
        var payments = await serviceSync.PaymentsAsync(t.Id, ct);
        var left = original.Amount + payments.Where(p => p.RefundOfId == original.Id && p.Status != CrmServicePaymentStatus.Cancelled).Sum(p => p.Amount);
        if (amount > left)
        {
            throw new FieldConflictException($"По этой оплате можно вернуть не больше {Sum(left)} сум.");
        }

        var posted = payments.Where(p => p.Status == CrmServicePaymentStatus.Posted).Sum(p => p.Amount);
        var sold = await SoldAsync(t.Id, ct);
        if (amount > posted - sold)
        {
            throw new FieldConflictException(
                $"Свободных денег по заявке {Sum(Math.Max(0, posted - sold))} сум: проведено оплат {Sum(posted)}, продано по заявке {Sum(sold)} — больше не вернуть.");
        }

        var method = Parse<CrmServicePaymentMethod>(input.Method, "Способ возврата") ?? original.Method;
        var date = PastDate(input.Date, "Дата возврата");
        if (date < original.Date)
        {
            throw new FieldValidationException("Дата возврата — не раньше даты оплаты.");
        }

        var document = Text(input.DocumentNumber, 100, "Номер документа")
                       ?? throw new FieldValidationException(method == CrmServicePaymentMethod.Cash ? "Укажите номер расходного кассового ордера." : "Укажите номер платёжного поручения.");
        var reason = Required(input.Reason, 1000, "Причина возврата");
        var before = await serviceSync.FactsAsync(t, ct);
        var refund = new CrmServicePayment
        {
            TicketId = t.Id, ClientId = t.ClientId, QuoteId = original.QuoteId, Method = method, Status = CrmServicePaymentStatus.AtEngineer, Amount = -amount, Date = date,
            DocumentNumber = document, Note = reason, ReceivedById = ctx.UserId, RefundOfId = original.Id, ClientKey = input.ClientKey, CreatedById = ctx.UserId,
        };
        db.CrmServicePayments.Add(refund);
        await PostReceiptAsync(ctx, t, refund, original.ReceiptId, ct);
        serviceSync.Event(t.Id, CrmServiceEventKind.Payment, ctx.UserId,
            $"Возврат денег клиенту {MethodText(method)}: {Sum(amount)} сум {Day(date)}, {(method == CrmServicePaymentMethod.Cash ? "РКО" : "п/п")} № {document} "
            + $"(по оплате {Sum(original.Amount)} сум от {Day(original.Date)}). Причина: {reason}", "payment", refund.Id);
        await AfterMoneyAsync(t, before, ctx.UserId, ct);
        Audit(ctx, "service.payment.refund", t.Id, new { t.Number, Payment = refund.Id, Of = original.Id, amount, reason });
        await db.SaveChangesAsync(ct);
        return refund.Id;
    });

    /// <summary>
    /// После изменения денег заявки: открытая — статус по фактам; предоплата по КП стала внесённой — снабжению «можно заказывать», инженеру —
    /// «оплата внесена». Заявка помечается изменённой (её версия разводит одновременные действия).
    /// </summary>
    private async Task AfterMoneyAsync(CrmServiceTicket t, ServiceFacts before, Guid actorId, CancellationToken ct)
    {
        if (IsClosed(t.Status))
        {
            t.UpdatedAt = ServiceNow;
            return;
        }

        var after = await serviceSync.RefreshAsync(t, actorId, ct);
        var paidBefore = before.Quote == ServiceQuoteState.Accepted && before.Paid >= before.Required;
        var paidNow = after.Quote == ServiceQuoteState.Accepted && after.Paid >= after.Required;
        if (t.Warranty == false && paidNow && !paidBefore)
        {
            await serviceSync.NotifyOrderableAsync(t, after, actorId, ct);
            serviceSync.NotifyUser(t.EngineerId, actorId, $"Оплата по заявке №{t.Number} внесена",
                $"Оплачено {Sum(after.Paid)} сум из нужных до выдачи {Sum(after.Required)} — можно выдавать запчасти (что в резерве) и заказывать недостающее.", $"/service/{t.Id}");
        }
    }

    /// <summary>Продано по заявке: проведённые продажи (запчасти и услуги), сум с НДС.</summary>
    private async Task<decimal> SoldAsync(Guid ticketId, CancellationToken ct) =>
        await db.CrmSales.Where(l => l.SaleDocument!.ServiceTicketId == ticketId && l.SaleDocument.Status == CrmSaleDocumentStatus.Posted).SumAsync(l => (decimal?)l.Amount, ct) ?? 0;

    // ---------- Счёт на оплату ----------

    /// <summary>
    /// Счёт на оплату по действующему КП (выставленному клиенту или согласованному): номер и дата. Пишется в КП и в историю заявки; безналичная
    /// оплата по заявке по умолчанию — по этому счёту. Выставляет тот, кто ведёт заявку, или касса.
    /// </summary>
    public Task SetQuoteInvoiceAsync(ServiceContext ctx, Guid ticketId, ServiceInvoiceInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var t = await MoneyTicketAsync(ticketId, ct);
        if (!ctx.Cash)
        {
            RequireTicket(ctx, t);
        }

        if (t.Warranty != false)
        {
            throw new FieldConflictException("Счёт выставляют по платной заявке — после КП.");
        }

        var (quotes, _) = await serviceSync.QuotesAsync(t.Id, ct);
        var quote = ServiceTicketSync.ActiveQuote(quotes) ?? throw new FieldConflictException("По заявке ещё нет КП — соберите его.");
        if (quote.Status is not (CrmQuoteStatus.Sent or CrmQuoteStatus.Accepted))
        {
            throw new FieldConflictException("Счёт выставляют по КП, выставленному клиенту или согласованному.");
        }

        var number = Required(input.Number, 100, "Номер счёта");
        var date = PastDate(input.Date, "Дата счёта");
        if (date < quote.Date)
        {
            throw new FieldValidationException("Дата счёта — не раньше даты КП.");
        }

        if (quote.InvoiceNumber == number && quote.InvoicedOn == date)
        {
            return true;
        }

        var before = new { quote.InvoiceNumber, quote.InvoicedOn };
        (quote.InvoiceNumber, quote.InvoicedOn, quote.UpdatedAt) = (number, date, ServiceNow);
        Change(CrmOf(ctx), CrmChanges.Quote, quote.Id, CrmChanges.Update, quote.ClientId, $"Счёт на оплату № {number} от {Day(date)}", before,
            new { quote.InvoiceNumber, quote.InvoicedOn });
        serviceSync.Event(t.Id, CrmServiceEventKind.Quote, ctx.UserId,
            $"Счёт на оплату № {number} от {Day(date)} по КП № {quote.Number} на {Sum(quote.Total)} сум с НДС (к оплате до выдачи — {Sum(ServiceTicketSync.PrepaymentOf(quote))} сум)",
            "quote", quote.Id);
        t.UpdatedAt = ServiceNow;
        Audit(ctx, "service.ticket.invoice", t.Id, new { t.Number, Quote = quote.Number, number, date });
        await db.SaveChangesAsync(ct);
        return true;
    });

    // ---------- Продажи по заявке ----------

    /// <summary>
    /// Услуги к продаже (сум с НДС): по согласованному КП — его строки выезда, диагностики и работ (суммы с НДС — доли итога КП); проведённые
    /// выезды не из КП — их стоимость (выезд, диагностика, работы) с НДС КП (нет КП — НДС из настроек КП). Без согласованного КП стоимость работ
    /// по ремонту не продаётся. visitsOnly — только выезды и диагностика с работами выездов (при отмене). Уже проданные услуги — пусто.
    /// </summary>
    private async Task<List<ServiceChargeLine>> ServiceChargesAsync(CrmServiceTicket t, bool visitsOnly, CancellationToken ct)
    {
        if (t.Warranty != false
            || await db.CrmSaleDocuments.AnyAsync(d => d.ServiceTicketId == t.Id && d.Status == CrmSaleDocumentStatus.Posted && d.Lines.All(l => l.ItemId == null), ct))
        {
            return [];
        }

        await db.CrmServiceVisits.Where(v => v.TicketId == t.Id).LoadAsync(ct);
        var visits = db.CrmServiceVisits.Local.Where(v => v.TicketId == t.Id && v.Status == CrmServiceVisitStatus.Done).OrderBy(v => v.Date).ThenBy(v => v.CreatedAt).ToList();
        var (quotes, lines) = await serviceSync.QuotesAsync(t.Id, ct);
        var quote = ServiceTicketSync.ActiveQuote(quotes);
        var result = new List<ServiceChargeLine>();
        var quoted = new HashSet<Guid>();
        if (quote is { Status: CrmQuoteStatus.Accepted })
        {
            var mine = lines.Where(l => l.QuoteId == quote.Id).ToList();
            var gross = GrossOf(quote, mine);
            foreach (var l in mine.Where(l => l.ServiceKind is { } k && k != CrmQuoteServiceKind.Part).OrderBy(l => l.LineNo))
            {
                if (l.ServiceVisitId is { } visit)
                {
                    quoted.Add(visit);
                    if (visits.All(v => v.Id != visit))
                    {
                        continue;
                    }
                }
                else if (visitsOnly)
                {
                    continue;
                }

                result.Add(new ServiceChargeLine(l.ServiceKind!.Value.ToString(), l.Name, gross[l.Id]));
            }
        }

        var vat = quote?.VatPercent ?? (await QuoteSettingsEntityAsync(ct)).VatPercent;
        foreach (var v in visits.Where(v => !quoted.Contains(v.Id)))
        {
            var day = Day(v.Date);
            Add(CrmQuoteServiceKind.Visit, $"Выезд инженера {day}", v.VisitFee);
            Add(CrmQuoteServiceKind.Diagnostics, $"Диагностика {day}", v.DiagnosticsFee);
            Add(CrmQuoteServiceKind.Labor, $"Работы {day}{(string.IsNullOrWhiteSpace(v.Summary) ? "" : $": {v.Summary.Trim()}")}", v.LaborAmount);
        }

        return result.Where(l => l.Amount > 0).ToList();

        void Add(CrmQuoteServiceKind kind, string name, decimal net)
        {
            if (net > 0)
            {
                result.Add(new ServiceChargeLine(kind.ToString(), name, Math.Round(net * (100 + vat) / 100m, 0, MidpointRounding.AwayFromZero)));
            }
        }
    }

    /// <summary>Продажа услуг по заявке (направление «Сервис», без склада): строки — услуги, сум с НДС. Не сохраняет.</summary>
    private async Task<CrmSaleDocument> PostServicesSaleAsync(ServiceContext ctx, CrmServiceTicket t, IReadOnlyList<ServiceChargeLine> charges, CancellationToken ct)
    {
        var client = await db.CrmClients.Include(c => c.Directions).FirstAsync(c => c.Id == t.ClientId, ct);
        var direction = await DirectionIdAsync(ServiceDirection, ct);
        var date = Today;
        var due = DueDate(null, date, client.PaymentTermDays);
        var sale = new CrmSaleDocument
        {
            Number = await numbers.NextAsync(SalePrefix, ct), ClientId = client.Id, Client = client, Date = date, ServiceTicketId = t.Id, CreatedById = ctx.UserId,
        };
        db.CrmSaleDocuments.Add(sale);
        var no = 0;
        foreach (var c in charges)
        {
            sale.Lines.Add(new CrmSale
            {
                SaleDocumentId = sale.Id, LineNo = ++no, ClientId = client.Id, DirectionId = direction, Date = date, Article = Cut(c.Name, 200), Quantity = 1, Unit = ServiceUnit,
                Price = c.Amount, Amount = c.Amount, DueDate = due, Notes = $"Сервисная заявка №{t.Number}", CreatedById = ctx.UserId,
            });
        }

        TouchClient(client, date, [direction]);
        Audit(CrmOf(ctx), "crm.sale.create", "crm.client", client.Id, new { Sale = sale.Id, sale.Number, sale.Date, Amount = sale.Lines.Sum(l => l.Amount), Ticket = t.Number });
        return sale;
    }

    /// <summary>
    /// Отменить проданные услуги заявки (возврат заявки в работу): продажа — с отметкой отмены и записью в журнал исправлений; при выполнении
    /// услуги будут проданы заново. Не сохраняет. Возвращает номера отменённых продаж.
    /// </summary>
    private async Task<List<string>> CancelServicesSalesAsync(ServiceContext ctx, CrmServiceTicket t, string reason, CancellationToken ct)
    {
        var sales = await db.CrmSaleDocuments.Include(d => d.Lines).Include(d => d.Client)
            .Where(d => d.ServiceTicketId == t.Id && d.Status == CrmSaleDocumentStatus.Posted && d.Lines.All(l => l.ItemId == null)).ToListAsync(ct);
        foreach (var sale in sales)
        {
            Change(CrmOf(ctx), CrmChanges.Sale, sale.Id, CrmChanges.Cancel, sale.ClientId, reason, Snapshot(sale), null);
            await CancelCoreAsync(CrmOf(ctx), sale, reason, ct);
            Audit(CrmOf(ctx), "crm.sale.cancel", "crm.client", sale.ClientId, new { Sale = sale.Id, sale.Number, reason, Ticket = t.Number });
        }

        return sales.Select(s => s.Number).ToList();
    }

    /// <summary>
    /// Возврат запчастей по платной заявке — исправление продаж: возвращаемое снимается с последних продаж этой запчасти; продажа отменяется
    /// (товар уже вернулся на склад документом возврата) и, если в ней что-то осталось, проводится заново на остаток — сумма строки пропорционально
    /// количеству. Не сохраняет. Возвращает текст для истории.
    /// </summary>
    private async Task<string> CorrectSoldPartsAsync(ServiceContext ctx, CrmServiceTicket t, IReadOnlyList<(CrmServicePart Part, decimal Quantity)> lines, string reason,
        CancellationToken ct)
    {
        var partIds = lines.Select(l => l.Part.Id).ToList();
        var docs = await db.CrmSaleDocuments.Include(d => d.Lines).Include(d => d.Client)
            .Where(d => d.ServiceTicketId == t.Id && d.Status == CrmSaleDocumentStatus.Posted && d.Lines.Any(l => l.ServicePartId != null && partIds.Contains(l.ServicePartId.Value)))
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Number).ToListAsync(ct);
        var take = lines.GroupBy(l => l.Part.Id).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        var newQty = new Dictionary<Guid, decimal>();
        foreach (var doc in docs)
        {
            foreach (var line in doc.Lines.Where(l => l.ServicePartId is { } p && take.GetValueOrDefault(p) > 0).OrderByDescending(l => l.LineNo))
            {
                var part = line.ServicePartId!.Value;
                var minus = Math.Min(take[part], line.Quantity);
                take[part] -= minus;
                newQty[line.Id] = line.Quantity - minus;
            }
        }

        if (take.Values.Any(q => q > 0))
        {
            throw new FieldConflictException("Не найдена продажа на возвращаемое количество — вернуть по платной заявке можно только проданное.");
        }

        var texts = new List<string>();
        var why = $"Возврат запчастей по сервисной заявке №{t.Number}: {reason}";
        foreach (var doc in docs.Where(d => d.Lines.Any(l => newQty.ContainsKey(l.Id))))
        {
            var before = Snapshot(doc);
            var was = doc.Lines.Sum(l => l.Amount);
            var now = ServiceNow;
            (doc.Status, doc.CancelledAt, doc.CancelledById, doc.CancelReason, doc.UpdatedAt) = (CrmSaleDocumentStatus.Cancelled, now, ctx.UserId, Cut(why, 1000), now);
            foreach (var l in doc.Lines)
            {
                l.CancelledAt ??= now;
            }

            var keep = doc.Lines.OrderBy(l => l.LineNo).Select(l => (Line: l, Quantity: newQty.TryGetValue(l.Id, out var q) ? q : l.Quantity)).Where(x => x.Quantity > 0).ToList();
            if (keep.Count == 0)
            {
                Change(CrmOf(ctx), CrmChanges.Sale, doc.Id, CrmChanges.Cancel, doc.ClientId, why, before, null);
                texts.Add($"продажа {doc.Number} отменена ({Sum(was)} сум)");
                continue;
            }

            var replacement = new CrmSaleDocument
            {
                Number = await numbers.NextAsync(SalePrefix, ct), ClientId = doc.ClientId, Client = doc.Client, Date = doc.Date, WarehouseId = doc.WarehouseId,
                StockDocumentId = doc.StockDocumentId, ReplacesId = doc.Id, ServiceTicketId = t.Id, CreatedById = ctx.UserId,
            };
            db.CrmSaleDocuments.Add(replacement);
            var no = 0;
            foreach (var (l, quantity) in keep)
            {
                var amount = quantity == l.Quantity ? l.Amount : Math.Round(l.Amount * quantity / l.Quantity, 2, MidpointRounding.AwayFromZero);
                replacement.Lines.Add(new CrmSale
                {
                    SaleDocumentId = replacement.Id, LineNo = ++no, ClientId = l.ClientId, DirectionId = l.DirectionId, Date = l.Date, Article = l.Article, Quantity = quantity,
                    Unit = l.Unit, Price = Math.Round(amount / quantity, 2), Amount = amount, DueDate = l.DueDate, DocumentNumber = l.DocumentNumber, ManagerId = l.ManagerId,
                    Notes = l.Notes, ItemId = l.ItemId, ServicePartId = l.ServicePartId, CreatedById = ctx.UserId,
                });
            }

            Change(CrmOf(ctx), CrmChanges.Sale, doc.Id, CrmChanges.Correct, doc.ClientId, why, before, Snapshot(replacement));
            Audit(CrmOf(ctx), "crm.sale.correct", "crm.client", doc.ClientId, new { Sale = replacement.Id, replacement.Number, Replaces = doc.Number, reason, Ticket = t.Number });
            texts.Add($"продажа {doc.Number} исправлена — {replacement.Number} на {Sum(replacement.Lines.Sum(l => l.Amount))} сум (было {Sum(was)})");
        }

        return string.Join("; ", texts);
    }

    // ---------- Касса и блок «Оплаты» ----------

    /// <summary>Касса сервиса: наличные у инженеров (ещё не сданы) и деньги к возврату по отменённым заявкам, где решили вернуть.</summary>
    public async Task<ServiceCashDesk> ServiceCashDeskAsync(ServiceContext ctx, CancellationToken ct)
    {
        RequireCash(ctx);
        var today = Today;
        var cash = (await db.CrmServicePayments.AsNoTracking().Where(p => p.Status == CrmServicePaymentStatus.AtEngineer).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt)
                .Select(p => new { p.Id, p.TicketId, p.Ticket!.Number, Client = p.Ticket.Client!.Name, p.Amount, p.Date, ReceivedBy = p.ReceivedBy == null ? null : p.ReceivedBy.FullName, p.Note })
                .ToListAsync(ct))
            .Select(p => new ServiceCashRow(p.Id, p.TicketId, p.Number, p.Client, p.Amount, p.Date, p.ReceivedBy, today.DayNumber - p.Date.DayNumber, p.Note)).ToList();
        var cancelled = await db.CrmServiceTickets.AsNoTracking().Where(t => t.Status == CrmServiceStatus.Cancelled && t.CancelMoney == CrmServiceCancelMoney.Refund)
            .Select(t => new
            {
                t.Id, t.Number, Client = t.Client!.Name, t.ClosedOn,
                Paid = db.CrmServicePayments.Where(p => p.TicketId == t.Id && p.Status != CrmServicePaymentStatus.Cancelled).Sum(p => (decimal?)p.Amount) ?? 0,
                Sold = db.CrmSales.Where(l => l.SaleDocument!.ServiceTicketId == t.Id && l.SaleDocument.Status == CrmSaleDocumentStatus.Posted).Sum(l => (decimal?)l.Amount) ?? 0,
            }).ToListAsync(ct);
        var refunds = cancelled.Where(t => t.Paid - t.Sold > 0).OrderBy(t => t.ClosedOn).Select(t => new ServiceRefundDue(t.Id, t.Number, t.Client, t.Paid - t.Sold, t.ClosedOn)).ToList();
        return new ServiceCashDesk(cash, cash.Sum(c => c.Amount), refunds, refunds.Sum(r => r.Amount));
    }

    /// <summary>Блок «Оплаты» карточки заявки (гарантийная — пусто).</summary>
    private async Task<ServiceMoneyInfo?> ServiceMoneyAsync(ServiceContext ctx, CrmServiceTicket t, CancellationToken ct)
    {
        var payments = await db.CrmServicePayments.AsNoTracking().Where(p => p.TicketId == t.Id).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt)
            .Select(p => new
            {
                p.Id, p.Method, p.Status, p.Amount, p.Date, p.InvoiceNumber, p.DocumentNumber, p.Note, p.ReceivedById, p.PostedAt, p.ReceiptId, p.RefundOfId, p.CancelReason,
                ReceivedBy = p.ReceivedBy == null ? null : p.ReceivedBy.FullName, PostedBy = p.PostedBy == null ? null : p.PostedBy.FullName,
            }).ToListAsync(ct);
        var docs = await db.CrmSaleDocuments.AsNoTracking().IgnoreQueryFilters().Where(d => d.ServiceTicketId == t.Id).OrderBy(d => d.CreatedAt)
            .Select(d => new { d.Id, d.Number, d.Date, d.Status, d.StockDocumentId, d.CancelReason }).ToListAsync(ct);
        if (t.Warranty == true && payments.Count == 0 && docs.Count == 0)
        {
            return null;
        }

        var docIds = docs.Select(d => d.Id).ToList();
        var saleLines = await db.CrmSales.AsNoTracking().IgnoreQueryFilters().Where(l => l.SaleDocumentId != null && docIds.Contains(l.SaleDocumentId.Value))
            .Select(l => new { DocumentId = l.SaleDocumentId!.Value, l.LineNo, l.Article, l.Quantity, l.Unit, l.Amount, l.ItemId }).ToListAsync(ct);
        var stockIds = docs.Where(d => d.StockDocumentId != null).Select(d => d.StockDocumentId!.Value).Distinct().ToList();
        var stockNumbers = await db.ProcurementStockDocuments.AsNoTracking().Where(d => stockIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Number, ct);
        var sales = docs.Select(d =>
        {
            var mine = saleLines.Where(l => l.DocumentId == d.Id).OrderBy(l => l.LineNo).ToList();
            return new ServiceSaleRow(d.Id, d.Number, d.Date, mine.Any(l => l.ItemId != null) ? "Parts" : "Services", d.Status.ToString(), mine.Sum(l => l.Amount),
                string.Join(", ", mine.Select(l => l.ItemId is null ? l.Article : $"{l.Article} — {ProcurementRules.Quantity(l.Quantity)} {l.Unit}")),
                d.StockDocumentId is { } s ? stockNumbers.GetValueOrDefault(s) : null, d.CancelReason);
        }).ToList();
        var sold = sales.Where(s => s.Status == nameof(CrmSaleDocumentStatus.Posted)).Sum(s => s.Amount);
        var active = payments.Where(p => p.Status != CrmServicePaymentStatus.Cancelled).ToList();
        var paid = active.Sum(p => p.Amount);
        var refunded = -active.Where(p => p.Amount < 0).Sum(p => p.Amount);
        var rows = payments.Select(p =>
        {
            var back = -active.Where(r => r.RefundOfId == p.Id).Sum(r => r.Amount);
            return new ServicePaymentRow(p.Id, p.Method.ToString(), p.Status.ToString(), PaymentStatusLabel(p.Status), p.Amount, p.Date, p.InvoiceNumber, p.DocumentNumber, p.Note,
                p.ReceivedBy, p.PostedBy, p.PostedAt, p.ReceiptId, p.RefundOfId, back, p.CancelReason,
                ctx.Cash && p.Status == CrmServicePaymentStatus.AtEngineer,
                p.Status == CrmServicePaymentStatus.Posted ? ctx.Cash && (p.RefundOfId is not null || back == 0)
                : p.Status == CrmServicePaymentStatus.AtEngineer && (ctx.Cash || ctx.Manages || p.ReceivedById == ctx.UserId),
                ctx.Cash && p.Status == CrmServicePaymentStatus.Posted && p.Amount > 0 && p.Amount > back);
        }).ToList();
        var (quotes, _) = await serviceSync.QuotesAsync(t.Id, ct);
        var quote = ServiceTicketSync.ActiveQuote(quotes);
        var charges = IsClosed(t.Status) ? [] : await ServiceChargesAsync(t, false, ct);
        var canEdit = CanEditTicket(ctx, t.EngineerId, t.CreatedById);
        return new ServiceMoneyInfo(quote is null ? null : Plain(quote.Total), quote is { Status: CrmQuoteStatus.Accepted } ? ServiceTicketSync.PrepaymentOf(quote) : 0,
            quote?.InvoiceNumber, quote?.InvoicedOn, paid, active.Where(p => p.Status == CrmServicePaymentStatus.AtEngineer).Sum(p => p.Amount),
            active.Where(p => p.Status == CrmServicePaymentStatus.Posted && p.Amount > 0).Sum(p => p.Amount), refunded, sold, sold - paid, charges, charges.Sum(c => c.Amount),
            t.CancelMoney?.ToString(), t.CancelMoney == CrmServiceCancelMoney.Refund ? Math.Max(0, paid - sold) : 0, rows, sales,
            t.Warranty != true && (canEdit || ctx.Cash), t.Warranty != true && ctx.Cash,
            t.Warranty == false && (canEdit || ctx.Cash) && quote is { Status: CrmQuoteStatus.Sent or CrmQuoteStatus.Accepted });
    }
}
