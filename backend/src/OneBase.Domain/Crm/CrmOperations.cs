using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

/// <summary>Состояние продажи: проведена (в журнале, товар списан) или отменена (товар возвращён сторно, в расчётах не участвует).</summary>
public enum CrmSaleDocumentStatus
{
    Posted,
    Cancelled,
}

/// <summary>
/// Продажа — документ с позициями (CrmSale — строки журнала отгрузок). Проводится одной записью: строки журнала и складской документ
/// «Отгрузка» (StockDocumentId), который списывает товар со склада (WarehouseId). ClientKey — ключ повтора формы: повторное нажатие не
/// проводит продажу второй раз. Не удаляется: отмена — с причиной, товар возвращается сторно (ReversalDocumentId), строки получают
/// отметку отмены и выпадают из расчётов, дашборда и долгов. Исправление — отмена и новая продажа одной записью: у новой ReplacesId.
/// </summary>
public class CrmSaleDocument : Entity
{
    /// <summary>SL-год-NNNNN.</summary>
    public required string Number { get; set; }

    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    /// <summary>Дата отгрузки.</summary>
    public DateOnly Date { get; set; }

    public CrmSaleDocumentStatus Status { get; set; } = CrmSaleDocumentStatus.Posted;

    /// <summary>Склад, с которого списан товар; null — в продаже нет позиций со склада.</summary>
    public Guid? WarehouseId { get; set; }

    /// <summary>Складской документ списания (SHP-…); null — нет позиций со склада.</summary>
    public Guid? StockDocumentId { get; set; }

    public Guid? ClientKey { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledById { get; set; }
    public User? CancelledBy { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>Сторно складского документа при отмене (STN-…).</summary>
    public Guid? ReversalDocumentId { get; set; }

    /// <summary>Исправление: какую (отменённую) продажу заменяет эта.</summary>
    public Guid? ReplacesId { get; set; }

    /// <summary>
    /// Продажа по сервисной заявке: запчасти при выдаче (списание из резерва заявки) или услуги (выезд, диагностика, работы) при выполнении.
    /// Отменяется и исправляется только из заявки (возврат запчастей, возврат заявки в работу).
    /// </summary>
    public Guid? ServiceTicketId { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public ICollection<CrmSale> Lines { get; set; } = [];
}

/// <summary>
/// Журнал исправлений операций CRM: что (продажа, оплата), действие (отмена, исправление, правка), кто, когда, причина, было и стало
/// (JSON). Не правится и не удаляется. ClientId — для хронологии клиента.
/// </summary>
public class CrmChange : Entity
{
    /// <summary>sale, receipt.</summary>
    public required string Entity { get; set; }

    public Guid EntityId { get; set; }

    /// <summary>cancel, correct, update.</summary>
    public required string Action { get; set; }

    public Guid? ClientId { get; set; }

    public Guid? ActorId { get; set; }
    public User? Actor { get; set; }

    public required string Reason { get; set; }

    /// <summary>Было (JSON).</summary>
    public string? Before { get; set; }

    /// <summary>Стало (JSON); у отмены — null.</summary>
    public string? After { get; set; }
}

/// <summary>Сущности и действия журнала исправлений.</summary>
public static class CrmChanges
{
    public const string Sale = "sale";
    public const string Receipt = "receipt";
    public const string Quote = "quote";

    public const string Cancel = "cancel";
    public const string Correct = "correct";
    public const string Update = "update";
    public const string Status = "status";

    /// <summary>КП привязано к сделке или отвязано: было и стало — { dealId, deal }.</summary>
    public const string Deal = "deal";
}
