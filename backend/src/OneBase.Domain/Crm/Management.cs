using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

/// <summary>Срочность вопроса: срочно — решить в ближайшие дни, важно — в плане, можно позже — когда дойдут руки.</summary>
public enum ManageIssueUrgency
{
    Urgent,
    Important,
    Later,
}

/// <summary>Состояние вопроса: открыт, в работе, решён (с решением), снят (не актуален).</summary>
public enum ManageIssueStatus
{
    Open,
    InProgress,
    Decided,
    Dropped,
}

/// <summary>
/// Вопрос руководства (трекер «Вопросы и решения»): что решить, срочность, область (продажи, сервис, склад, финансы…), ответственный, срок,
/// решение. Номер — по порядку (последовательность manage."IssueNumbers").
/// </summary>
public class ManageIssue : Entity
{
    public int Number { get; set; }
    public required string Title { get; set; }
    public string? Details { get; set; }
    public ManageIssueUrgency Urgency { get; set; } = ManageIssueUrgency.Important;
    public ManageIssueStatus Status { get; set; } = ManageIssueStatus.Open;

    /// <summary>Область — свободный текст с подсказками из уже введённых: «Продажи», «Сервис», «Склад», «Финансы», «ВЭД»…</summary>
    public string? Area { get; set; }

    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }
    public DateOnly? DueDate { get; set; }

    /// <summary>Что решили; обязательно для «решён».</summary>
    public string? Decision { get; set; }

    /// <summary>Когда решён или снят; при возврате в работу — пусто.</summary>
    public DateOnly? ClosedOn { get; set; }

    /// <summary>Отметка «напомнили о просрочке» на этот срок: перенос срока — новое напоминание.</summary>
    public DateOnly? OverdueNotifiedFor { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public List<ManageIssueNote> Notes { get; set; } = [];
}

/// <summary>Ход работы по вопросу: заметка участника (что сделано, что мешает).</summary>
public class ManageIssueNote : Entity
{
    public Guid IssueId { get; set; }
    public ManageIssue? Issue { get; set; }
    public required string Text { get; set; }
    public Guid? AuthorId { get; set; }
    public User? Author { get; set; }
}

/// <summary>Утренняя сводка руководителю в Telegram: включена ли и когда ушла последняя (одна в день).</summary>
public class ManageDigestSubscription : Entity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public bool Enabled { get; set; } = true;
    public DateOnly? LastSentOn { get; set; }
    public DateTimeOffset? LastSentAt { get; set; }

    /// <summary>Почему последняя сводка не ушла (Telegram не привязан…); пусто — ушла.</summary>
    public string? LastError { get; set; }
}

/// <summary>
/// План менеджера продаж на месяц (KPI): выигранные сделки, продажи журнала и поступления — в сумах, число записанных контактов. Пусто —
/// показатель без плана.
/// </summary>
public class CrmManagerTarget : Entity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    /// <summary>Первое число месяца.</summary>
    public DateOnly Month { get; set; }

    public decimal? WonUzs { get; set; }
    public decimal? SalesUzs { get; set; }
    public decimal? ReceiptsUzs { get; set; }
    public int? Activities { get; set; }
    public Guid? UpdatedById { get; set; }
}
