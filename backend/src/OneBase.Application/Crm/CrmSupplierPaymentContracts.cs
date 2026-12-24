namespace OneBase.Application.Crm;

// Оплаты поставщику по поставкам ВЭД — ответы и формы api/crm/shipments/{id}/payments, api/crm/shipment-payments/*, api/crm/deals/{id}/supplier.
// Оплата поставщику — строка «Финансы → Плановые платежи» (выплата, статья «Поставщик») с привязкой к поставке: одна запись на оба места.

/// <summary>
/// Кто работает с оплатами поставщику: SeesCost — право «CRM: себестоимость, маржа и закупка» (crm.cost), Finance — «Финансы: план» (finance.plan).
/// Суммы поставщика видит тот, у кого есть хотя бы одно из них.
/// </summary>
public sealed record SupplierAccess(bool SeesCost, bool Finance)
{
    public bool Sees => SeesCost || Finance;
}

/// <summary>
/// Оплата поставщику: срок, сумма и валюта, дата оплаты; Paid — оплачено (отмечено — вся сумма, иначе сверено с выпиской), Matched — сверено
/// с оплатами ДДС, курс к суму и оплачено в сумах (нет курса — null), кому, номер документа, примечание, просрочена.
/// </summary>
public sealed record ShipmentPaymentRow(Guid Id, DateOnly Date, decimal Amount, string Currency, DateOnly? PaidOn, decimal Paid, decimal Matched, decimal? Rate,
    string? Counterparty, string? DocumentNumber, string? Note, bool Overdue);

/// <summary>
/// Итог по валюте: всего (инвойс завода, а нет инвойса — график), в графике, оплачено, осталось, просрочено, не распределено по графику (инвойс
/// минус график; меньше нуля — в графике больше инвойса).
/// </summary>
public sealed record SupplierMoneyLine(string Currency, decimal Total, decimal Scheduled, decimal Paid, decimal Left, decimal Overdue, decimal Unscheduled);

public sealed record SupplierNextPayment(DateOnly Date, decimal Amount, string Currency);

/// <summary>
/// Оплаты поставщику по поставке: строки, итоги по валютам, ближайший платёж, поставщик (производитель сделки) и инвойс — значения по
/// умолчанию для новой строки; CanPlan — вносить и править график, CanPay — отмечать оплату, CanLink — привязывать платежи из календаря.
/// </summary>
public sealed record ShipmentPayments(IReadOnlyList<ShipmentPaymentRow> Items, IReadOnlyList<SupplierMoneyLine> Totals, SupplierNextPayment? Next, string? Supplier,
    string? InvoiceNumber, string InvoiceCurrency, bool CanPlan, bool CanPay, bool CanLink);

/// <summary>Строка графика: срок, сумма, валюта, кому, номер документа, примечание, курс к суму; PaidOn — уже оплачено (вся сумма).</summary>
public sealed record ShipmentPaymentInput(DateOnly? Date, decimal? Amount, string? Currency, string? Counterparty, string? DocumentNumber, string? Note, decimal? Rate,
    DateOnly? PaidOn = null);

/// <summary>Отметка об оплате: дата (пусто — сегодня), оплаченная сумма (пусто — вся; меньше — остаток остаётся к оплате тем же сроком), курс.</summary>
public sealed record ShipmentPaymentPayInput(DateOnly? PaidOn, decimal? Amount, decimal? Rate);

public sealed record ShipmentPaymentLinkInput(Guid? PaymentId);

/// <summary>Плановый платёж, который можно привязать к поставке: выплата без заказа, заявки и поставки.</summary>
public sealed record LinkablePaymentRow(Guid Id, DateOnly Date, decimal Amount, string Currency, string Category, string? Counterparty, string? DocumentNumber,
    string? Note, DateOnly? PaidOn);

/// <summary>
/// «Поставщику» в карточке сделки: итоги по валютам всех поставок сделки, ближайший платёж, поставки; получено от клиента и оплачено поставщику
/// в сумах и разница (нет курса — null, валюта в MissingRates).
/// </summary>
public sealed record DealSupplierSummary(IReadOnlyList<SupplierMoneyLine> Totals, SupplierNextPayment? Next, IReadOnlyList<CrmRef> Shipments, decimal? ClientPaidUzs,
    decimal? SupplierPaidUzs, decimal? DifferenceUzs, IReadOnlyList<string> MissingRates);
