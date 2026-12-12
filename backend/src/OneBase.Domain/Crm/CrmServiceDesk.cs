using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

/// <summary>Вид сервисной заявки: пусконаладка, плановое ТО, ремонт, гарантийный ремонт, консультация. Хранится строкой.</summary>
public enum CrmServiceKind
{
    Commissioning,
    Maintenance,
    Repair,
    Warranty,
    Consultation,
}

/// <summary>Срочность заявки: низкая, обычная, высокая, авария (линия стоит). Хранится строкой.</summary>
public enum CrmServicePriority
{
    Low,
    Normal,
    High,
    Urgent,
}

/// <summary>
/// Статус заявки: новая, выезд запланирован, в работе, ждём запчасти, выполнена, отменена. Выполненная и отменённая — закрытые. Хранится
/// строкой.
/// </summary>
public enum CrmServiceStatus
{
    New,
    Planned,
    InProgress,
    WaitingParts,
    Done,
    Cancelled,
}

/// <summary>
/// Сервисная заявка: клиент и его оборудование, вид работ, срочность, статус, ответственный инженер, срок и дата выезда. Выезды (часы, стоимость
/// работ, расходы на дорогу) и запчасти — строками. Выполненная заявка по оборудованию сдвигает его «последний сервис».
/// </summary>
public class CrmServiceTicket : Entity
{
    /// <summary>Номер заявки: сквозной, из последовательности PostgreSQL.</summary>
    public int Number { get; set; }

    public Guid ClientId { get; set; }
    public CrmClient? Client { get; set; }

    public Guid? EquipmentId { get; set; }
    public CrmEquipment? Equipment { get; set; }

    /// <summary>Сделка (для пусконаладки проданного оборудования).</summary>
    public Guid? DealId { get; set; }
    public CrmDeal? Deal { get; set; }

    public CrmServiceKind Kind { get; set; } = CrmServiceKind.Repair;
    public CrmServicePriority Priority { get; set; } = CrmServicePriority.Normal;
    public CrmServiceStatus Status { get; set; } = CrmServiceStatus.New;

    /// <summary>Суть обращения: «Не режет клипсатор», «Плановое ТО».</summary>
    public required string Title { get; set; }

    public string? Description { get; set; }

    /// <summary>Кто обратился у клиента и как связаться.</summary>
    public string? Contact { get; set; }

    /// <summary>Дата обращения.</summary>
    public DateOnly OpenedOn { get; set; }

    /// <summary>К какому сроку выполнить.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>Дата запланированного выезда.</summary>
    public DateOnly? PlannedOn { get; set; }

    /// <summary>Когда выполнена или отменена.</summary>
    public DateOnly? ClosedOn { get; set; }

    public Guid? EngineerId { get; set; }
    public User? Engineer { get; set; }

    /// <summary>Платная для клиента; гарантия и пусконаладка по договору — обычно нет.</summary>
    public bool Billable { get; set; } = true;

    /// <summary>Что сделано (или причина отмены).</summary>
    public string? Resolution { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public List<CrmServiceVisit> Visits { get; set; } = [];
    public List<CrmServicePart> Parts { get; set; } = [];
}

/// <summary>Выезд (или удалённая работа) инженера по заявке: дата, часы, стоимость работ для клиента, расходы на выезд, что сделано.</summary>
public class CrmServiceVisit : Entity
{
    public Guid TicketId { get; set; }
    public CrmServiceTicket? Ticket { get; set; }

    public DateOnly Date { get; set; }

    public Guid? EngineerId { get; set; }
    public User? Engineer { get; set; }

    public decimal Hours { get; set; }

    /// <summary>Стоимость работ для клиента, сум.</summary>
    public decimal LaborAmount { get; set; }

    /// <summary>Расходы на выезд (дорога, проживание, командировочные), сум.</summary>
    public decimal Expenses { get; set; }

    public string? Summary { get; set; }
}

/// <summary>Запчасть по заявке: позиция 1С (если выбрана) или название, количество, цена и сумма для клиента в сумах.</summary>
public class CrmServicePart : Entity
{
    public Guid TicketId { get; set; }
    public CrmServiceTicket? Ticket { get; set; }

    /// <summary>Номенклатура 1С; null — позиция без 1С (только название).</summary>
    public string? ItemSourceId { get; set; }

    public required string Name { get; set; }
    public decimal Quantity { get; set; }

    /// <summary>Цена за единицу, сум.</summary>
    public decimal? Price { get; set; }

    /// <summary>Сумма, сум.</summary>
    public decimal Amount { get; set; }
}
