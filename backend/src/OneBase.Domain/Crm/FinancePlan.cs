using OneBase.Domain.Common;
using OneBase.Domain.FinanceAgent;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

// «Финансы: план» (схема finance): то, чего нет в 1С, — направления групп номенклатуры, курсы для плана, кредиты и займы с графиком,
// плановые платежи платёжного календаря, бюджет по статьям, наличные расходы вне 1С.

/// <summary>Группа номенклатуры 1С → направление бизнеса (справочник CRM): по ней выручка и себестоимость делятся по направлениям.</summary>
public class FinanceGroupDirection : Entity
{
    /// <summary>Группа номенклатуры 1С (SourceEntityId группы).</summary>
    public required string GroupSourceId { get; set; }

    public Guid DirectionId { get; set; }
    public CrmDictionaryItem? Direction { get; set; }
}

/// <summary>Курс валюты к суму для плана (платёжный календарь в сумах): задаётся вручную.</summary>
public class FinanceRate : Entity
{
    /// <summary>EUR, USD.</summary>
    public required string Currency { get; set; }

    /// <summary>Сумов за единицу валюты.</summary>
    public decimal Rate { get; set; }

    public Guid? UpdatedById { get; set; }
    public User? UpdatedBy { get; set; }
}

/// <summary>Вид долга: банковский кредит, полученный заём, лизинг, выданный заём (нам возвращают). Хранится строкой.</summary>
public enum FinanceLoanKind
{
    BankCredit,
    LoanReceived,
    Leasing,
    LoanGiven,
}

/// <summary>Кредит или заём: кредитор (заёмщик), сумма, валюта, ставка, срок, договор; график платежей — строками.</summary>
public class FinanceLoan : Entity
{
    public FinanceLoanKind Kind { get; set; } = FinanceLoanKind.BankCredit;

    /// <summary>Банк, кредитор или заёмщик.</summary>
    public required string Lender { get; set; }

    public string? ContractNumber { get; set; }
    public required string Currency { get; set; }
    public decimal Principal { get; set; }

    /// <summary>Годовая ставка, %.</summary>
    public decimal RatePercent { get; set; }

    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string? Notes { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public List<FinanceLoanPayment> Payments { get; set; } = [];
}

/// <summary>Платёж по графику кредита: срок, основной долг, проценты; оплачен — дата.</summary>
public class FinanceLoanPayment : Entity
{
    public Guid LoanId { get; set; }
    public FinanceLoan? Loan { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Principal { get; set; }
    public decimal Interest { get; set; }
    public DateOnly? PaidOn { get; set; }
}

/// <summary>Поступление или выплата в платёжном календаре. Хранится строкой.</summary>
public enum FinanceFlow
{
    In,
    Out,
}

/// <summary>Статья планового платежа: поставщик (проформа), налоги, зарплата, аренда, таможня и логистика, клиент, прочее. Хранится строкой.</summary>
public enum FinancePaymentCategory
{
    Supplier,
    Tax,
    Payroll,
    Rent,
    Logistics,
    Customer,
    Other,
}

/// <summary>
/// Плановый платёж платёжного календаря (то, чего нет в CRM и графиках кредитов): проформа поставщика, налог, зарплата, аренда… Повторяющиеся
/// платежи — серия (SeriesId). Оплачен — дата оплаты.
/// </summary>
public class FinancePlannedPayment : Entity
{
    public DateOnly Date { get; set; }
    public FinanceFlow Flow { get; set; } = FinanceFlow.Out;
    public FinancePaymentCategory Category { get; set; } = FinancePaymentCategory.Supplier;
    public decimal Amount { get; set; }
    public required string Currency { get; set; }

    /// <summary>Кому или от кого: поставщик, налоговая, банк.</summary>
    public string? Counterparty { get; set; }

    /// <summary>Номер проформы, счёта, договора.</summary>
    public string? DocumentNumber { get; set; }

    public string? Note { get; set; }
    public DateOnly? PaidOn { get; set; }

    /// <summary>Серия ежемесячных платежей, созданных вместе.</summary>
    public Guid? SeriesId { get; set; }

    /// <summary>
    /// Платёж по заказу поставщику (снабжение): оплата поставщику по инвойсу (CostKind пусто) или затрата заказа — таможня, пошлина, фрахт,
    /// брокер… (CostKind). Затрата «в себестоимость» (InCost) при приёмке делится на позиции заказа пропорционально их сумме; Rate — курс
    /// валюты к суму для этого пересчёта. ClientKey — повтор формы не запишет платёж второй раз.
    /// </summary>
    public Guid? PurchaseOrderId { get; set; }
    public CrmShipmentCostKind? CostKind { get; set; }
    public bool InCost { get; set; }
    public decimal? Rate { get; set; }
    public Guid? ClientKey { get; set; }

    /// <summary>Юрлицо обязательства (ДДС по юрлицам); пусто — не указано.</summary>
    public Guid? LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    /// <summary>Статья ДДС обязательства.</summary>
    public Guid? CashFlowItemId { get; set; }
    public CashFlowItem? CashFlowItem { get; set; }

    public string? CounterpartyInn { get; set; }

    /// <summary>
    /// Сколько закрыто оплатами (сверка с подтверждёнными операциями), в валюте платежа; остаток к оплате — Amount − MatchedAmount. Не больше
    /// суммы (ограничение в базе); пока есть связи с оплатами, платёж не удаляют.
    /// </summary>
    public decimal MatchedAmount { get; set; }

    /// <summary>
    /// Заявка на закупку, по условиям оплаты которой создана строка: оплата клиента по заявке (поступление) или оплата поставщику по заказу
    /// заявки (выплата, вместе с PurchaseOrderId). ScheduleKey — часть графика (заявка или заказ + номер части условий): повторное создание
    /// графика не дублирует строки. У строк, внесённых вручную, оба поля пусты (кроме заказа).
    /// </summary>
    public Guid? ProcurementRequestId { get; set; }
    public string? ScheduleKey { get; set; }

    /// <summary>
    /// Поставка по сделке (ВЭД), к оплатам поставщику которой относится платёж: график оплат заводу — строки плана, поэтому отметка об оплате
    /// в карточке поставки и в календаре — одна и та же. Пусто — платёж к поставке не привязан; поставку удалили — платёж остаётся в плане.
    /// </summary>
    public Guid? ShipmentId { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
}

/// <summary>Бюджет: план статьи отчёта о финансовых результатах (код строки) на месяц, сум.</summary>
public class FinanceBudgetLine : Entity
{
    public int Year { get; set; }
    public int Month { get; set; }

    /// <summary>Код статьи: revenue, cost_of_sales, selling… (FinanceChart.PnlLines) или cash_expenses.</summary>
    public required string Article { get; set; }

    public decimal Amount { get; set; }
}

/// <summary>Наличный расход вне 1С: дата, сумма в сумах, статья, направление, кто потратил, примечание.</summary>
public class FinanceCashExpense : Entity
{
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public required string Category { get; set; }

    public Guid? DirectionId { get; set; }
    public CrmDictionaryItem? Direction { get; set; }

    public string? PaidBy { get; set; }
    public string? Note { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
}
