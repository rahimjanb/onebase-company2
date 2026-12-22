using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Procurement;

/// <summary>Инвойс поставщика: номер, дата, валюта (UZS, EUR, USD), сумма в валюте, курс к суму (для EUR и USD).</summary>
public sealed record ProcurementInvoiceInput(string? Number, DateOnly? Date, string? Currency, decimal? Amount, decimal? Rate);

/// <summary>Доставка заказа: отгружено поставщиком, растаможено, номер ГТД.</summary>
public sealed record ProcurementDeliveryInput(DateOnly? ShippedOn, DateOnly? ClearedOn, string? CustomsDeclaration);

/// <summary>
/// Платёж по заказу — строка платёжного календаря: Kind — Payment (оплата поставщику по инвойсу) или статья затраты (Freight, Duty, ImportVat,
/// Broker, Certification, Storage, Insurance, LocalDelivery, Other); дата платежа (план) и дата оплаты (пусто — ещё не оплачено); сумма,
/// валюта и курс к суму; кому (пусто — поставщик заказа); номер документа (пусто — номер инвойса; у таможни — ГТД); примечание; затрата
/// «в себестоимость» (пусто — все статьи, кроме НДС на импорт); ключ повтора формы.
/// </summary>
public sealed record ProcurementOrderMoneyInput(string? Kind, DateOnly? Date, decimal? Amount, string? Currency, decimal? Rate = null, DateOnly? PaidOn = null,
    string? Counterparty = null, string? DocumentNumber = null, string? Note = null, bool? InCost = null, Guid? ClientKey = null);

/// <summary>Платёж по заказу: вид (Payment или статья затраты), дата, сумма, валюта, курс, в сумах, оплачен, кому, документ, примечание, в себестоимость.</summary>
public sealed record ProcurementOrderMoneyView(Guid Id, string Kind, DateOnly Date, decimal Amount, string Currency, decimal? Rate, decimal? AmountUzs, DateOnly? PaidOn,
    string? Counterparty, string? DocumentNumber, string? Note, bool InCost);

public sealed record ProcurementMoneyTotal(string Currency, decimal Amount);

/// <summary>
/// Заказ — инвойс, доставка и деньги: инвойс (номер, дата, валюта, сумма, курс, в сумах), отгружено, растаможено, ГТД; платежи и затраты по
/// заказу (строки платёжного календаря); оплачено поставщику по валютам, затраты «в себестоимость» в сумах; может ли пользователь вносить
/// платежи (снабжение или финансовый план).
/// </summary>
public sealed record ProcurementOrderFinance(string? InvoiceNumber, DateOnly? InvoiceDate, string? InvoiceCurrency, decimal? InvoiceAmount, decimal? InvoiceRate,
    decimal? InvoiceUzs, DateOnly? ShippedOn, DateOnly? ClearedOn, string? CustomsDeclaration, IReadOnlyList<ProcurementOrderMoneyView> Money,
    IReadOnlyList<ProcurementMoneyTotal> PaidToSupplier, decimal CostsUzs, bool CanMoney);

/// <summary>
/// Инвойс, доставка и деньги заказа поставщику. Инвойс — документ к оплате (номер, дата, валюта, сумма, курс); цены строк заказа остаются в
/// сумах и меняются правкой заказа. Оплата поставщику и затраты (таможня, пошлина, фрахт, брокер…) — строки платёжного календаря «Финансов»
/// (FinancePlannedPayment) со ссылкой на заказ: отдельного учёта денег нет, финансист видит их в календаре и отмечает оплату там же. Затраты
/// «в себестоимость» при приёмке делятся на позиции (ProcurementOrderCosts). Каждое действие — в истории заказа и в истории сервисных заявок,
/// чьи позиции в заказе.
/// </summary>
public sealed partial class ProcurementOrderService
{
    private static readonly string[] Currencies = ["UZS", "EUR", "USD"];
    private const string PaymentKind = "Payment";

    private static string Money(decimal value) => ProcurementRules.Money(value);

    /// <summary>Вносит оплаты и затраты по заказу: снабжение или финансист с правом «Финансы: план».</summary>
    private static void RequireMoney(ProcurementContext ctx)
    {
        if (!ctx.Manages && !ctx.Permissions.Contains(Permissions.FinancePlan))
        {
            throw new FieldForbiddenException("Оплаты и затраты по заказу вносят снабжение и финансы.");
        }
    }

    private static string CurrencyOf(string? value, string fallback)
    {
        var currency = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().ToUpperInvariant();
        return Currencies.Contains(currency) ? currency : throw new FieldValidationException("Валюта — UZS, EUR или USD.");
    }

    private static decimal? RateOf(string currency, decimal? rate, bool required, string what)
    {
        if (currency == "UZS")
        {
            return null;
        }

        if (rate is null)
        {
            return required ? throw new FieldValidationException($"{what}: укажите курс {currency} к суму.") : null;
        }

        return rate is > 0 and < 10_000_000 && decimal.Round(rate.Value, 4) == rate ? rate : throw new FieldValidationException($"{what}: курс — больше нуля, до четырёх знаков.");
    }

    private static DateOnly PastDate(DateOnly? date, string what) =>
        date is { } d ? d <= FieldClock.Today && d.Year >= 2000 ? d : throw new FieldValidationException($"{what} — не в будущем.")
            : throw new FieldValidationException($"Укажите: {what.ToLowerInvariant()}.");

    /// <summary>Инвойс из формы: всё пусто — инвойса нет (если не обязателен); иначе номер, дата (не в будущем), валюта, сумма больше нуля, курс для валюты.</summary>
    internal static (string? Number, DateOnly? Date, string? Currency, decimal? Amount, decimal? Rate) InvoiceOf(string? number, DateOnly? date, string? currency,
        decimal? amount, decimal? rate, bool required)
    {
        var text = Text(number, 100, "Номер инвойса");
        if (text is null && date is null && amount is null && !required)
        {
            return (null, null, null, null, null);
        }

        var invoiceNumber = text ?? throw new FieldValidationException("Укажите номер инвойса.");
        var invoiceDate = PastDate(date, "Дата инвойса");
        var cur = CurrencyOf(currency, "UZS");
        if (amount is not { } a || a <= 0 || a > ProcurementRules.MaxPrice * 1000 || decimal.Round(a, 2) != a)
        {
            throw new FieldValidationException("Сумма инвойса — больше нуля, не больше двух знаков после запятой.");
        }

        return (invoiceNumber, invoiceDate, cur, a, RateOf(cur, rate, true, "Инвойс"));
    }

    private async Task<List<Guid>> OrderRequestIdsAsync(Guid orderId, CancellationToken ct) =>
        await db.ProcurementPurchaseOrderItems.AsNoTracking().Where(i => i.OrderId == orderId).Select(i => i.RequestItem!.RequestId).Distinct().ToListAsync(ct);

    // ---------- Инвойс ----------

    /// <summary>Записать или исправить инвойс поставщика по заказу (снабжение). Цены строк не меняет.</summary>
    public Task SetInvoiceAsync(ProcurementContext ctx, Guid id, ProcurementInvoiceInput input, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        RequireManage(ctx);
        var order = await TrackedAsync(id, ct);
        if (order.Status == ProcurementOrderStatus.Cancelled)
        {
            throw new FieldConflictException("Заказ отменён — инвойс к нему не вносят.");
        }

        var (number, date, currency, amount, rate) = InvoiceOf(input.Number, input.Date, input.Currency, input.Amount, input.Rate, true);
        if ((order.InvoiceNumber, order.InvoiceDate, order.InvoiceCurrency, order.InvoiceAmount, order.InvoiceRate) == (number, date, currency, amount, rate))
        {
            return true;
        }

        var first = order.InvoiceNumber is null;
        (order.InvoiceNumber, order.InvoiceDate, order.InvoiceCurrency, order.InvoiceAmount, order.InvoiceRate) = (number, date, currency, amount, rate);
        order.UpdatedAt = Now;
        var text = $"{(first ? "Инвойс поставщика" : "Инвойс исправлен")}: № {number} от {date:dd.MM.yyyy} на {Money(amount!.Value)} {currency}"
                   + (rate is { } r ? $" (курс {Money(r)}, {Money(Math.Round(amount.Value * r, 2))} сум)" : "");
        Log(ctx, order, "invoice", null, null, text, null, null);
        await serviceTickets.AfterProcurementAsync(await OrderRequestIdsAsync(order.Id, ct), ctx.UserId, CrmServiceEventKind.Invoice, $"Заказ {order.Number}: {text}",
            "order", order.Id, ct);
        await db.SaveChangesAsync(ct);
        return true;
    });

    // ---------- Доставка ----------

    /// <summary>
    /// Доставка заказа (снабжение): отгружено поставщиком, растаможено (не раньше отгрузки), номер ГТД. Только у заказа, отправленного
    /// поставщику (не у покупки «Куплено сам»). Поступление — приёмкой на склад.
    /// </summary>
    public Task SetDeliveryAsync(ProcurementContext ctx, Guid id, ProcurementDeliveryInput input, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        RequireManage(ctx);
        var order = await TrackedAsync(id, ct);
        if (order.Direct || order.Status is not (ProcurementOrderStatus.Ordered or ProcurementOrderStatus.PartiallyDelivered or ProcurementOrderStatus.Delivered
                or ProcurementOrderStatus.Completed))
        {
            throw new FieldConflictException(order.Direct
                ? "Покупка «Куплено» уже на складе — доставки нет."
                : $"Заказ «{ProcurementOrderRules.Label(order.Status)}» — доставку отмечают после отправки заказа поставщику.");
        }

        DateOnly? shipped = input.ShippedOn is null ? null : PastDate(input.ShippedOn, "Дата отгрузки");
        DateOnly? cleared = input.ClearedOn is null ? null : PastDate(input.ClearedOn, "Дата растаможки");
        if (shipped is { } s && order.OrderDate is { } ordered && s < ordered)
        {
            throw new FieldValidationException("Отгрузка — не раньше даты заказа.");
        }

        if (cleared is { } c && shipped is { } sh && c < sh)
        {
            throw new FieldValidationException("Растаможка — не раньше отгрузки.");
        }

        var declaration = Text(input.CustomsDeclaration, 100, "Номер ГТД");
        var changes = new List<string>();
        if (shipped != order.ShippedOn)
        {
            changes.Add(shipped is { } x ? $"отгружено поставщиком {x:dd.MM.yyyy}" : "отметка об отгрузке снята");
        }

        if (cleared != order.ClearedOn)
        {
            changes.Add(cleared is { } x ? $"растаможено {x:dd.MM.yyyy}" : "отметка о растаможке снята");
        }

        if (declaration != order.CustomsDeclaration)
        {
            changes.Add(declaration is null ? "ГТД снята" : $"ГТД {declaration}");
        }

        if (changes.Count == 0)
        {
            return true;
        }

        (order.ShippedOn, order.ClearedOn, order.CustomsDeclaration) = (shipped, cleared, declaration);
        order.UpdatedAt = Now;
        var text = $"Доставка: {string.Join(", ", changes)}";
        Log(ctx, order, "delivery", null, null, text, null, null);
        await serviceTickets.AfterProcurementAsync(await OrderRequestIdsAsync(order.Id, ct), ctx.UserId, CrmServiceEventKind.Ordered, $"Заказ {order.Number}: {text}",
            "order", order.Id, ct);
        await db.SaveChangesAsync(ct);
        return true;
    });

    // ---------- Оплаты и затраты ----------

    /// <summary>
    /// Оплата поставщику или затрата по заказу — строка платёжного календаря со ссылкой на заказ. Оплата поставщику по умолчанию — в валюте
    /// инвойса, документ — номер инвойса, получатель — поставщик. Затрата «в себестоимость» в валюте требует курса. Повтор формы с тем же ключом
    /// возвращает уже записанный платёж.
    /// </summary>
    public Task<Guid> AddMoneyAsync(ProcurementContext ctx, Guid id, ProcurementOrderMoneyInput input, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        RequireMoney(ctx);
        if (input.ClientKey is { } key
            && await db.FinancePlannedPayments.AsNoTracking().Where(p => p.CreatedById == ctx.UserId && p.ClientKey == key).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct)
                is { } done)
        {
            return done;
        }

        var order = await db.ProcurementPurchaseOrders.Include(o => o.Supplier).FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw new FieldNotFoundException("Заказ не найден.");
        if (order.Status is ProcurementOrderStatus.Cancelled or ProcurementOrderStatus.Draft)
        {
            throw new FieldConflictException(order.Status == ProcurementOrderStatus.Draft
                ? "Заказ ещё черновик — оплаты и затраты вносят после оформления."
                : "Заказ отменён — оплаты и затраты к нему не вносят.");
        }

        CrmShipmentCostKind? kind = string.IsNullOrWhiteSpace(input.Kind) || input.Kind.Trim().Equals(PaymentKind, StringComparison.OrdinalIgnoreCase)
            ? null
            : Enum.TryParse<CrmShipmentCostKind>(input.Kind.Trim(), true, out var k) && Enum.IsDefined(k) ? k
            : throw new FieldValidationException("Вид — оплата поставщику или статья затрат: фрахт, пошлина, НДС на импорт, брокер, сертификация, хранение, страховка, доставка, прочее.");
        var what = kind is null ? "Оплата поставщику" : "Затрата";
        if (input.Amount is not { } amount || amount <= 0 || amount > ProcurementRules.MaxPrice * 1000 || decimal.Round(amount, 2) != amount)
        {
            throw new FieldValidationException($"{what}: сумма — больше нуля, не больше двух знаков после запятой.");
        }

        var currency = CurrencyOf(input.Currency, kind is null ? order.InvoiceCurrency ?? "UZS" : "UZS");
        var inCost = kind is not null && (input.InCost ?? kind != CrmShipmentCostKind.ImportVat);
        var rate = RateOf(currency, input.Rate ?? (kind is null && currency == order.InvoiceCurrency ? order.InvoiceRate : null), inCost, what);
        DateOnly? paidOn = input.PaidOn is null ? null : PastDate(input.PaidOn, "Дата оплаты");
        var date = input.Date ?? paidOn ?? throw new FieldValidationException($"{what}: укажите дату платежа (или дату оплаты).");
        if (date.Year < 2000 || date > FieldClock.Today.AddYears(3))
        {
            throw new FieldValidationException($"{what}: дата платежа — не дальше трёх лет вперёд.");
        }

        var payment = new FinancePlannedPayment
        {
            Date = date,
            Flow = FinanceFlow.Out,
            Category = kind switch
            {
                null => FinancePaymentCategory.Supplier,
                CrmShipmentCostKind.Duty or CrmShipmentCostKind.ImportVat => FinancePaymentCategory.Tax,
                CrmShipmentCostKind.Other => FinancePaymentCategory.Other,
                _ => FinancePaymentCategory.Logistics,
            },
            Amount = amount,
            Currency = currency,
            Counterparty = Text(input.Counterparty, 200, "Кому") ?? (kind is null ? order.Supplier!.Name : null),
            DocumentNumber = Text(input.DocumentNumber, 100, "Номер документа")
                             ?? (kind is null ? order.InvoiceNumber : kind is CrmShipmentCostKind.Duty or CrmShipmentCostKind.ImportVat ? order.CustomsDeclaration : null),
            Note = Text(input.Note, 1000, "Примечание") ?? $"Заказ {order.Number}",
            PaidOn = paidOn,
            PurchaseOrderId = order.Id,
            CostKind = kind,
            InCost = inCost,
            Rate = rate,
            ClientKey = input.ClientKey,
            CreatedById = ctx.UserId,
        };
        db.FinancePlannedPayments.Add(payment);
        var text = $"{(kind is null ? "Оплата поставщику" : $"Затрата «{CostLabel(kind.Value)}»")}: {Money(amount)} {currency}"
                   + (rate is { } r ? $" (курс {Money(r)})" : "") + (paidOn is { } p ? $", оплачено {p:dd.MM.yyyy}" : $", к оплате {date:dd.MM.yyyy}")
                   + (inCost ? ", в себестоимость" : "") + (payment.DocumentNumber is { } doc ? $", документ {doc}" : "");
        Log(ctx, order, kind is null ? "payment" : "cost", null, null, text, null, null);
        await serviceTickets.AfterProcurementAsync(await OrderRequestIdsAsync(order.Id, ct), ctx.UserId, CrmServiceEventKind.Ordered, $"Заказ {order.Number}: {text}",
            "order", order.Id, ct);
        await db.SaveChangesAsync(ct);
        return payment.Id;
    });

    /// <summary>Отметить оплату платежа по заказу (дата — не в будущем; пусто — сегодня) или снять отметку.</summary>
    public Task PayMoneyAsync(ProcurementContext ctx, Guid paymentId, bool paid, DateOnly? paidOn, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        RequireMoney(ctx);
        var (payment, order) = await OrderMoneyAsync(paymentId, ct);
        var date = paid ? PastDate(paidOn ?? FieldClock.Today, "Дата оплаты") : (DateOnly?)null;
        if (payment.PaidOn == date)
        {
            return true;
        }

        payment.PaidOn = date;
        payment.UpdatedAt = Now;
        var text = $"{MoneyLabel(payment)} {Money(payment.Amount)} {payment.Currency}: {(date is { } d ? $"оплачено {d:dd.MM.yyyy}" : "отметка об оплате снята")}";
        Log(ctx, order, "payment", null, null, text, null, null);
        await serviceTickets.AfterProcurementAsync(await OrderRequestIdsAsync(order.Id, ct), ctx.UserId, CrmServiceEventKind.Ordered, $"Заказ {order.Number}: {text}",
            "order", order.Id, ct);
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Удалить ошибочный платёж по заказу — только неоплаченный и не учтённый в приходе (затрата «в себестоимость» после приёмки по заказу
    /// остаётся: исправляют новой строкой).
    /// </summary>
    public Task DeleteMoneyAsync(ProcurementContext ctx, Guid paymentId, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        RequireMoney(ctx);
        var (payment, order) = await OrderMoneyAsync(paymentId, ct);
        if (payment.MatchedAmount > 0)
        {
            throw new FieldConflictException("Платёж сверен с оплатами ДДС — сначала снимите сверку в «AI-финансисте».");
        }

        if (payment.PaidOn is not null)
        {
            throw new FieldConflictException("Платёж оплачен — сначала снимите отметку об оплате.");
        }

        if (payment.InCost && await db.ProcurementStockDocuments.AnyAsync(d => d.OrderId == order.Id && d.Status == ProcurementStockDocumentStatus.Posted, ct))
        {
            throw new FieldConflictException("Затрата уже учтена в себестоимости принятого по заказу — её не удалить.");
        }

        db.FinancePlannedPayments.Remove(payment);
        var text = $"{MoneyLabel(payment)} {Money(payment.Amount)} {payment.Currency} удалена";
        Log(ctx, order, "payment", null, null, text, null, null);
        await serviceTickets.AfterProcurementAsync(await OrderRequestIdsAsync(order.Id, ct), ctx.UserId, CrmServiceEventKind.Ordered, $"Заказ {order.Number}: {text}",
            "order", order.Id, ct);
        await db.SaveChangesAsync(ct);
        return true;
    });

    private async Task<(FinancePlannedPayment Payment, ProcurementPurchaseOrder Order)> OrderMoneyAsync(Guid paymentId, CancellationToken ct)
    {
        var payment = await db.FinancePlannedPayments.FirstOrDefaultAsync(p => p.Id == paymentId && p.PurchaseOrderId != null, ct)
                      ?? throw new FieldNotFoundException("Платёж по заказу не найден.");
        var order = await db.ProcurementPurchaseOrders.FirstAsync(o => o.Id == payment.PurchaseOrderId, ct);
        return (payment, order);
    }

    private static string MoneyLabel(FinancePlannedPayment p) => p.CostKind is { } k ? $"Затрата «{CostLabel(k)}»" : "Оплата поставщику";

    public static string CostLabel(CrmShipmentCostKind kind) => kind switch
    {
        CrmShipmentCostKind.Freight => "Фрахт",
        CrmShipmentCostKind.Duty => "Пошлина",
        CrmShipmentCostKind.ImportVat => "НДС на импорт",
        CrmShipmentCostKind.Broker => "Брокер",
        CrmShipmentCostKind.Certification => "Сертификация",
        CrmShipmentCostKind.Storage => "Хранение",
        CrmShipmentCostKind.Insurance => "Страховка",
        CrmShipmentCostKind.LocalDelivery => "Доставка по Узбекистану",
        _ => "Прочее",
    };

    /// <summary>Инвойс, доставка и платежи заказа для карточки заказа.</summary>
    private async Task<ProcurementOrderFinance> FinanceAsync(ProcurementContext ctx, ProcurementPurchaseOrder o, CancellationToken ct)
    {
        var rows = await db.FinancePlannedPayments.AsNoTracking().Where(p => p.PurchaseOrderId == o.Id).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt).ToListAsync(ct);
        var money = rows.Select(p => new ProcurementOrderMoneyView(p.Id, p.CostKind?.ToString() ?? PaymentKind, p.Date, p.Amount, p.Currency, p.Rate,
            p.Currency == "UZS" || p.Rate is not null ? Math.Round(ProcurementOrderCosts.Uzs(p.Amount, p.Currency, p.Rate), 2) : null, p.PaidOn, p.Counterparty,
            p.DocumentNumber, p.Note, p.InCost)).ToList();
        var paid = rows.Where(p => p.CostKind is null && p.PaidOn is not null).GroupBy(p => p.Currency).OrderBy(g => g.Key)
            .Select(g => new ProcurementMoneyTotal(g.Key, g.Sum(p => p.Amount))).ToList();
        var costs = Math.Round(rows.Where(p => p.CostKind is not null && p.InCost).Sum(p => ProcurementOrderCosts.Uzs(p.Amount, p.Currency, p.Rate)), 2);
        return new ProcurementOrderFinance(o.InvoiceNumber, o.InvoiceDate, o.InvoiceCurrency, o.InvoiceAmount, o.InvoiceRate,
            o.InvoiceAmount is { } a ? o.InvoiceCurrency == "UZS" ? a : o.InvoiceRate is { } r ? Math.Round(a * r, 2) : null : null, o.ShippedOn, o.ClearedOn,
            o.CustomsDeclaration, money, paid, costs, ctx.Manages || ctx.Permissions.Contains(Permissions.FinancePlan));
    }
}
