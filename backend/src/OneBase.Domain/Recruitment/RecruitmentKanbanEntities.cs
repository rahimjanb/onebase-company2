using OneBase.Domain.Common;

namespace OneBase.Domain.Recruitment;

/// <summary>
/// Внутренний комментарий HR к заявке (кандидату не отправляется). Правка сохраняет прежний текст в Edits (JSON-массив {text, at, by}),
/// удаление — мягкое (DeletedAt): история не теряется.
/// </summary>
public class ApplicationComment : Entity
{
    public Guid ApplicationId { get; set; }
    public Guid AuthorId { get; set; }
    public required string Text { get; set; }
    public string? Edits { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid? DeletedById { get; set; }
}

public enum OfferStatus
{
    /// <summary>Отправлен, ждём ответа.</summary>
    Pending,
    Accepted,
    Declined,

    /// <summary>Кандидат хочет обсудить условия.</summary>
    Negotiation,

    /// <summary>Отозван компанией (заявка ушла в отказ или оффер заменён новым).</summary>
    Withdrawn,
}

/// <summary>
/// Оффер по заявке: должность, зарплата, срок ответа. Утверждает и отправляет человек с правом «Подбор: офферы» (AI финансовые условия не
/// утверждает). Новый оффер заменяет действующий (прежний — Withdrawn).
/// </summary>
public class CandidateOffer : Entity
{
    public Guid ApplicationId { get; set; }
    public required string Position { get; set; }
    public decimal? Salary { get; set; }
    public string Currency { get; set; } = "UZS";
    public string? Conditions { get; set; }
    public DateTimeOffset SentAt { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    public OfferStatus Status { get; set; } = OfferStatus.Pending;
    public Guid ApprovedById { get; set; }

    /// <summary>Текст оффера ушёл кандидату сообщением в Telegram (иначе HR передал его сам).</summary>
    public bool MessageSent { get; set; }

    public DateTimeOffset? RespondedAt { get; set; }
    public string? ResponseNote { get; set; }
    public Guid? RespondedById { get; set; }
}

public enum InternshipStatus
{
    Active,
    Passed,
    Failed,
}

/// <summary>Стажировка по заявке после принятого оффера: сроки, руководитель, отдел, итог и оценка 1–5.</summary>
public class CandidateInternship : Entity
{
    public Guid ApplicationId { get; set; }
    public DateOnly StartOn { get; set; }
    public DateOnly? EndOn { get; set; }
    public Guid? SupervisorId { get; set; }
    public Guid? DepartmentId { get; set; }
    public InternshipStatus Status { get; set; } = InternshipStatus.Active;
    public int? Score { get; set; }
    public string? Result { get; set; }
    public string? SupervisorComment { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedById { get; set; }
}
