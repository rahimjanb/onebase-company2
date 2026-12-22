using OneBase.Domain.Common;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;

namespace OneBase.Domain.FinanceAgent;

// Движение денежных средств (ДДС) в схеме finance: статьи, счета юрлиц, лента фактических операций, правила разнесения, сверка
// обязательств платёжного календаря с оплатами. Факт (Actual) — только подтверждённые операции; обязательства (Committed) — плановые
// платежи календаря с неоплаченным остатком; прогноз (Forecast) — расчёт (графики оплат сделок CRM).

/// <summary>Раздел ДДС. Хранится строкой.</summary>
public enum CashFlowSection
{
    Operating,
    Investing,
    Financing,

    /// <summary>Технические операции: перемещения между своими счетами и конвертация — в чистый поток не входят.</summary>
    Technical,
}

/// <summary>Тип статьи: поступление, платёж или перемещение (обе стороны). Хранится строкой.</summary>
public enum CashFlowItemKind
{
    Inflow,
    Outflow,
    Transfer,
}

/// <summary>
/// Статья ДДС. Название — «Статья: подстатья» (как в справочнике финансового отдела: «От покупателей: запчасти»); статья (группа) —
/// часть до двоеточия. Общая для всех юрлиц или только для одного (если структура различается). Создаёт и меняет только сотрудник с правом
/// «Финансы: план»; AI статей не создаёт. Использованную статью не удаляют — выключают.
/// </summary>
public class CashFlowItem : Entity
{
    public required string Name { get; set; }

    /// <summary>Статья (группа) — часть названия до «: »; без двоеточия — само название.</summary>
    public required string Group { get; set; }

    public CashFlowSection Section { get; set; } = CashFlowSection.Operating;
    public CashFlowItemKind Kind { get; set; } = CashFlowItemKind.Outflow;

    /// <summary>Когда использовать: подсказка людям и правилам.</summary>
    public string? Hint { get; set; }

    /// <summary>Только для этого юрлица; пусто — общая.</summary>
    public Guid? LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    /// <summary>Статья ДДС 1С (SourceEntityId справочника reference:cash_flow_items), если сопоставлена.</summary>
    public string? OneCItemId { get; set; }

    public bool Active { get; set; } = true;
    public int SortOrder { get; set; }

    public Guid? UpdatedById { get; set; }
    public User? UpdatedBy { get; set; }
}

/// <summary>Вид счёта: банковский, корпоративная карта, касса. Хранится строкой.</summary>
public enum FinanceAccountKind
{
    Bank,
    Card,
    Cash,
}

/// <summary>Счёт юрлица (банк, карта, касса) в своей валюте; начальный остаток на дату — для остатков по ленте операций.</summary>
public class FinanceBankAccount : Entity
{
    public Guid LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    public required string Name { get; set; }
    public FinanceAccountKind Kind { get; set; } = FinanceAccountKind.Bank;
    public required string Currency { get; set; }
    public string? Bank { get; set; }
    public string? Number { get; set; }

    /// <summary>Остаток на начало дня OpeningDate в валюте счёта; пусто — не задан (остаток счёта не считается).</summary>
    public decimal? OpeningBalance { get; set; }
    public DateOnly? OpeningDate { get; set; }

    public bool Active { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>Поступление или списание по счёту. Хранится строкой.</summary>
public enum CashFlowDirection
{
    In,
    Out,
}

/// <summary>Статус операции: ждёт подтверждения (в факт не входит), подтверждена (факт), отклонена. Хранится строкой.</summary>
public enum CashFlowOperationStatus
{
    Pending,
    Confirmed,
    Rejected,
}

/// <summary>Откуда операция: ввод вручную, загрузка выписки или реестра, 1С, Telegram. Хранится строкой.</summary>
public enum CashFlowOperationSource
{
    Manual,
    Import,
    OneC,
    Telegram,
}

/// <summary>
/// Как определена статья: не определена, человеком, из файла (разнесено людьми до загрузки), правилом, по истории контрагента, AI.
/// Хранится строкой.
/// </summary>
public enum CashFlowClassifiedBy
{
    None,
    Manual,
    Import,
    Rule,
    History,
    Ai,
}

/// <summary>
/// Фактическая операция по счёту — строка ленты ДДС. Сумма — в валюте счёта (всегда больше нуля, знак — направление); сумма в сумах — по
/// курсу на дату (из файла, 1С или курса плана; нет курса — пусто, в итоги в сумах не входит). В факт ДДС входят только подтверждённые и не
/// удалённые операции. Повторная загрузка той же строки не создаёт вторую операцию: ключ источника уникален в юрлице.
/// </summary>
public class CashFlowOperation : Entity
{
    public Guid LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    public Guid? AccountId { get; set; }
    public FinanceBankAccount? Account { get; set; }

    public DateOnly Date { get; set; }
    public CashFlowDirection Direction { get; set; }
    public decimal Amount { get; set; }
    public required string Currency { get; set; }
    public decimal? AmountUzs { get; set; }

    /// <summary>Откуда сумма в сумах: file, uzs (валюта — сум), onec (курс 1С на дату), plan (курс плана), manual.</summary>
    public string? RateSource { get; set; }

    public string? Counterparty { get; set; }
    public string? CounterpartyInn { get; set; }

    /// <summary>Проект — направление бизнеса (справочник CRM).</summary>
    public Guid? ProjectId { get; set; }
    public CrmDictionaryItem? Project { get; set; }

    public string? Purpose { get; set; }
    public string? DocumentNumber { get; set; }

    /// <summary>Идентификатор операции в банке (если есть в выписке): одинаковый — та же операция.</summary>
    public string? BankReference { get; set; }

    public Guid? ItemId { get; set; }
    public CashFlowItem? Item { get; set; }
    public CashFlowClassifiedBy ClassifiedBy { get; set; } = CashFlowClassifiedBy.None;
    public Guid? RuleId { get; set; }
    public ClassificationRule? Rule { get; set; }

    /// <summary>Предложенная статья (уверенность ниже порога автоматического разнесения): ждёт решения человека.</summary>
    public Guid? SuggestedItemId { get; set; }
    public CashFlowItem? SuggestedItem { get; set; }

    /// <summary>Уверенность последнего определения статьи, 0–100; не гарантия правильности.</summary>
    public int? Confidence { get; set; }

    /// <summary>Обоснование: какое правило, какая история, почему не разнесено.</summary>
    public string? ClassificationNote { get; set; }

    public CashFlowOperationStatus Status { get; set; } = CashFlowOperationStatus.Pending;
    public CashFlowOperationSource Source { get; set; } = CashFlowOperationSource.Manual;

    /// <summary>Ключ источника (строка выписки, документ 1С, документ Telegram): уникален в юрлице — защита от повторной загрузки.</summary>
    public string? SourceKey { get; set; }

    public Guid? ImportId { get; set; }
    public CashFlowImport? Import { get; set; }

    /// <summary>Сколько из суммы операции уже закрыло обязательства (в валюте операции).</summary>
    public decimal MatchedAmount { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public Guid? ConfirmedById { get; set; }
    public User? ConfirmedBy { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>Версия записи: правка с устаревшей версией отклоняется (два человека не перезапишут друг друга).</summary>
    public int Version { get; set; } = 1;

    public DateTimeOffset? DeletedAt { get; set; }
    public Guid? DeletedById { get; set; }
}

/// <summary>История операции: что изменено, было, стало, кто и когда.</summary>
public class CashFlowOperationChange : Entity
{
    public Guid OperationId { get; set; }
    public CashFlowOperation? Operation { get; set; }

    public Guid? UserId { get; set; }
    public User? User { get; set; }

    /// <summary>created, updated, confirmed, rejected, classified, deleted, matched, unmatched.</summary>
    public required string Action { get; set; }

    public string? Field { get; set; }
    public string? Before { get; set; }
    public string? After { get; set; }
}

/// <summary>Загрузка выписки или реестра: файл (оригинал в хранилище), сколько строк загружено, повторов и ошибок.</summary>
public class CashFlowImport : Entity
{
    public Guid LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    public required string FileName { get; set; }
    public required string Sha256 { get; set; }
    public string? StorageKey { get; set; }

    public int RowsTotal { get; set; }
    public int RowsCreated { get; set; }
    public int RowsSkipped { get; set; }
    public int RowsFailed { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
}

/// <summary>
/// Правило разнесения: условия (юрлицо, направление, счёт, ИНН или название контрагента, слова назначения) → статья и проект. Подходит, если
/// выполнены все заданные условия; из подходящих — высший приоритет, затем самое точное. Правило без контрагента и слов назначения не
/// создаётся (слишком общее). Создаёт человек (вручную, «запомнить» при разнесении, из кандидатов по истории); AI правил не создаёт.
/// </summary>
public class ClassificationRule : Entity
{
    public Guid? LegalEntityId { get; set; }
    public FinanceLegalEntity? LegalEntity { get; set; }

    public CashFlowDirection? Direction { get; set; }

    public Guid? AccountId { get; set; }
    public FinanceBankAccount? Account { get; set; }

    public string? CounterpartyInn { get; set; }

    /// <summary>Название контрагента содержит (без регистра, кавычек и правовой формы).</summary>
    public string? Counterparty { get; set; }

    /// <summary>Назначение содержит все эти слова (через пробел, без регистра).</summary>
    public string? PurposeWords { get; set; }

    public Guid ItemId { get; set; }
    public CashFlowItem? Item { get; set; }

    public Guid? ProjectId { get; set; }
    public CrmDictionaryItem? Project { get; set; }

    public int Priority { get; set; }
    public bool Enabled { get; set; } = true;
    public string? Note { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public Guid? UpdatedById { get; set; }
    public User? UpdatedBy { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>История правила: действие и состояние правила после него (JSON).</summary>
public class ClassificationRuleChange : Entity
{
    public Guid RuleId { get; set; }
    public ClassificationRule? Rule { get; set; }

    public Guid? UserId { get; set; }
    public User? User { get; set; }

    /// <summary>created, updated, enabled, disabled.</summary>
    public required string Action { get; set; }

    public required string Snapshot { get; set; }
}

/// <summary>
/// Сверка: оплата (подтверждённая операция) закрывает обязательство (плановый платёж календаря) на сумму — в валюте обязательства (Amount)
/// и в валюте операции (OperationAmount; при одной валюте они равны). Сумма связей обязательства не больше его суммы, операции — не больше её
/// суммы: проверка в транзакции с блокировкой строк.
/// </summary>
public class PaymentMatch : Entity
{
    public Guid PlannedPaymentId { get; set; }
    public FinancePlannedPayment? PlannedPayment { get; set; }

    public Guid OperationId { get; set; }
    public CashFlowOperation? Operation { get; set; }

    public decimal Amount { get; set; }
    public decimal OperationAmount { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
}

/// <summary>Настройки ДДС (одна строка): пороги уверенности для автоматического разнесения и для предложения на подтверждение.</summary>
public class CashFlowSettings : Entity
{
    /// <summary>От этого значения — разнесение без подтверждения (только по правилу).</summary>
    public int AutoThreshold { get; set; } = 95;

    /// <summary>От этого значения — предложение на подтверждение; ниже — ручная проверка.</summary>
    public int ReviewThreshold { get; set; } = 75;

    public Guid? UpdatedById { get; set; }
    public User? UpdatedBy { get; set; }
}
