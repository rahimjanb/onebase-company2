namespace OneBase.Application.Crm;

/// <summary>
/// Кто работает с сервисом: Engineer — сервисный инженер (на него назначают заявки, он ведёт выезды; service.engineer), Manages — все заявки,
/// назначение инженеров, интервалы ТО, удаление (service.manage).
/// </summary>
public sealed record ServiceContext(Guid UserId, bool Manages, bool Engineer);

/// <summary>
/// Отбор заявок: поиск (номер, суть, клиент, модель, серийный №), статус (open — все открытые, closed — закрытые, или конкретный), вид,
/// срочность, инженер (mine — мои), клиент, оборудование, только просроченные.
/// </summary>
public sealed record ServiceSearch(
    string? Search = null,
    string? Status = null,
    string? Kind = null,
    string? Priority = null,
    string? Engineer = null,
    Guid? ClientId = null,
    Guid? EquipmentId = null,
    bool OverdueOnly = false,
    string? Sort = null,
    bool Desc = false,
    int Page = 1,
    int PageSize = 50);

/// <summary>Оборудование в заявке: модель, производитель, серийный №, гарантия до.</summary>
public sealed record ServiceEquipmentRef(Guid Id, string Model, string? Manufacturer, string? SerialNumber, DateOnly? WarrantyUntil);

/// <summary>
/// Строка заявки: номер, суть, клиент, оборудование, вид, срочность, статус, даты (обращение, срок, выезд, закрытие), инженер, просрочена
/// (открыта и срок прошёл), часы и деньги по выездам и запчастям (сум): работы, запчасти, всего для клиента, расходы на выезды.
/// </summary>
public sealed record ServiceRow(
    Guid Id,
    int Number,
    string Title,
    CrmRef Client,
    ServiceEquipmentRef? Equipment,
    string Kind,
    string Priority,
    string Status,
    DateOnly OpenedOn,
    DateOnly? DueDate,
    DateOnly? PlannedOn,
    DateOnly? ClosedOn,
    CrmRef? Engineer,
    bool Billable,
    bool Overdue,
    int Visits,
    decimal Hours,
    decimal Labor,
    decimal Parts,
    decimal Total,
    decimal Expenses);

/// <summary>Итоги: открытые, из них авария, просрочены, ждут запчасти, без инженера; выполнено и часы за текущий месяц.</summary>
public sealed record ServiceTotals(int Open, int Urgent, int Overdue, int WaitingParts, int Unassigned, int DoneThisMonth, decimal HoursThisMonth);

public sealed record ServicePage(IReadOnlyList<ServiceRow> Items, int Total, int Page, int PageSize, ServiceTotals Totals);

/// <summary>Данные форм: инженеры (право service.engineer), ведёт ли пользователь все заявки, инженер ли он сам.</summary>
public sealed record ServiceOptions(IReadOnlyList<CrmRef> Engineers, bool Manages, bool Engineer, Guid UserId);

public sealed record ServiceVisitRow(Guid Id, DateOnly Date, CrmRef? Engineer, decimal Hours, decimal LaborAmount, decimal Expenses, string? Summary);

public sealed record ServicePartRow(Guid Id, string? ItemId, string Name, string? Code, string? Unit, decimal Quantity, decimal? Price, decimal Amount);

/// <summary>Клиент в карточке заявки: телефон, адрес, основной контакт — чтобы инженеру не нужен был раздел CRM.</summary>
public sealed record ServiceClientInfo(Guid Id, string Name, string? Phone, string? Address, string? ContactName, string? ContactPhone);

/// <summary>Карточка заявки: строка, описание, контакт, сделка, что сделано, автор, выезды и запчасти, может ли пользователь менять.</summary>
public sealed record ServiceCard(
    ServiceRow Ticket,
    string? Description,
    string? Contact,
    string? Resolution,
    CrmRef? Deal,
    CrmRef? CreatedBy,
    DateTimeOffset CreatedAt,
    ServiceClientInfo Client,
    IReadOnlyList<ServiceVisitRow> Visits,
    IReadOnlyList<ServicePartRow> PartLines,
    bool CanEdit);

/// <summary>
/// Заявка: клиент, оборудование (этого клиента), сделка, вид, срочность, статус, суть, описание, контакт, даты, инженер, платная, что сделано.
/// Пустая дата обращения — сегодня; пустая «платная» — по виду (гарантия и пусконаладка — бесплатно).
/// </summary>
public sealed record ServiceTicketInput(
    Guid? ClientId,
    Guid? EquipmentId,
    Guid? DealId,
    string? Kind,
    string? Priority,
    string? Status,
    string? Title,
    string? Description,
    string? Contact,
    DateOnly? OpenedOn,
    DateOnly? DueDate,
    DateOnly? PlannedOn,
    Guid? EngineerId,
    bool? Billable,
    string? Resolution);

/// <summary>Выезд: дата (не позже сегодня), инженер (пусто — ответственный за заявку), часы, стоимость работ и расходы (сум), что сделано.</summary>
public sealed record ServiceVisitInput(DateOnly? Date, Guid? EngineerId, decimal? Hours, decimal? LaborAmount, decimal? Expenses, string? Summary);

/// <summary>Запчасть: позиция 1С или название, количество, цена (сум), сумма (пусто — количество × цена).</summary>
public sealed record ServicePartInput(string? ItemId, string? Name, decimal? Quantity, decimal? Price, decimal? Amount);

/// <summary>Смена статуса; при «выполнена» и «отменена» — что сделано (причина) и дата закрытия (пусто — сегодня).</summary>
public sealed record ServiceStatusInput(string? Status, string? Resolution, DateOnly? ClosedOn);

/// <summary>Отбор планового ТО: поиск (клиент, модель, серийный №), состояние (overdue, soon, planned, ok, nointerval), производитель.</summary>
public sealed record ServicePlanSearch(string? Search = null, string? State = null, Guid? ManufacturerId = null);

/// <summary>
/// Оборудование в плане ТО: клиент, модель, интервал (мес.), последний сервис (или установка), следующее ТО, дней до него, состояние
/// (overdue — просрочено, soon — в ближайшие 30 дней, planned — есть открытая заявка, ok, nointerval — интервал не задан), открытая заявка.
/// </summary>
public sealed record ServicePlanRow(
    Guid EquipmentId,
    CrmRef Client,
    string Model,
    string? Manufacturer,
    string? SerialNumber,
    int? IntervalMonths,
    DateOnly? LastServiceOn,
    DateOnly? InstalledOn,
    DateOnly? NextService,
    int? DaysLeft,
    DateOnly? WarrantyUntil,
    string State,
    Guid? OpenTicketId,
    int? OpenTicketNumber);

/// <summary>План ТО: строки и счётчики по состояниям.</summary>
public sealed record ServicePlan(IReadOnlyList<ServicePlanRow> Rows, int Overdue, int Soon, int Planned, int NoInterval);

/// <summary>Интервал планового ТО оборудования, мес. (1–60); пусто — без планового ТО.</summary>
public sealed record ServiceIntervalInput(int? Months);

/// <summary>Создать заявку на ТО из плана: инженер, дата выезда.</summary>
public sealed record ServicePlanTicketInput(Guid? EngineerId, DateOnly? PlannedOn);

/// <summary>
/// Инженер за период: выездов, часов, стоимость работ, расходы; заявок выполнено (как ответственный), открыто сейчас и из них просрочено.
/// </summary>
public sealed record ServiceEngineerRow(CrmRef Engineer, int Visits, decimal Hours, decimal Labor, decimal Expenses, int Done, int Open, int Overdue);

/// <summary>Сводка по виду работ за период: заявок открыто и выполнено, часов, сумма работ и запчастей.</summary>
public sealed record ServiceKindRow(string Kind, int Opened, int Done, decimal Hours, decimal Labor, decimal Parts);

/// <summary>Загрузка инженеров и сводка по видам работ за период [From; To].</summary>
public sealed record ServiceReport(DateOnly From, DateOnly To, IReadOnlyList<ServiceEngineerRow> Engineers, IReadOnlyList<ServiceKindRow> Kinds,
    decimal Hours, decimal Labor, decimal Parts, decimal Expenses, double? AvgCloseDays);
