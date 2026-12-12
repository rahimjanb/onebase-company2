using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>
/// Сервис: заявки клиентов (пусконаладка, ТО, ремонт, гарантия, консультация) по оборудованию из CRM, инженеры, выезды (часы, стоимость работ,
/// расходы), запчасти; плановое ТО по интервалу оборудования; загрузка инженеров. Создают заявки все с разделом «Сервис» (service.use); ведёт
/// заявку её инженер, автор или руководитель сервиса (service.manage) — он же назначает инженеров, задаёт интервалы ТО и удаляет.
/// </summary>
public sealed partial class CrmService
{
    /// <summary>Плановое ТО «скоро» — в ближайшие 30 дней.</summary>
    public const int ServiceSoonDays = 30;

    public static bool IsClosed(CrmServiceStatus status) => status is CrmServiceStatus.Done or CrmServiceStatus.Cancelled;

    public static ServiceContext ServiceContextOf(Guid userId, IReadOnlySet<string> permissions) =>
        new(userId, permissions.Contains(Permissions.ServiceManage), permissions.Contains(Permissions.ServiceEngineer));

    /// <summary>Гарантия и пусконаладка (обычно по договору поставки) — бесплатно для клиента, остальное — платно.</summary>
    public static bool DefaultBillable(CrmServiceKind kind) => kind is not (CrmServiceKind.Warranty or CrmServiceKind.Commissioning);

    /// <summary>Заявку ведёт руководитель сервиса, её инженер, автор; заявку без инженера — любой инженер.</summary>
    private static bool CanEditTicket(ServiceContext ctx, Guid? engineerId, Guid? createdById) =>
        ctx.Manages || engineerId == ctx.UserId || createdById == ctx.UserId || (engineerId is null && ctx.Engineer);

    private static void RequireTicket(ServiceContext ctx, CrmServiceTicket ticket)
    {
        if (!CanEditTicket(ctx, ticket.EngineerId, ticket.CreatedById))
        {
            throw new FieldForbiddenException("Заявку ведёт другой инженер — изменить может он, автор заявки или руководитель сервиса.");
        }
    }

    private static void RequireServiceManage(ServiceContext ctx)
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Это может руководитель сервиса.");
        }
    }

    private static void RequireOpen(CrmServiceTicket ticket)
    {
        if (IsClosed(ticket.Status))
        {
            throw new FieldConflictException("Заявка закрыта — сначала верните её в работу.");
        }
    }

    private void Audit(ServiceContext ctx, string action, Guid id, object? data = null) => Audit(new CrmContext(ctx.UserId, ctx.Manages), action, "service.ticket", id, data);

    /// <summary>Инженер — активный пользователь с правом service.engineer.</summary>
    private async Task<Guid?> EngineerAsync(Guid? id, Guid? current, CancellationToken ct)
    {
        if (id is null || id == current)
        {
            return id;
        }

        var permissions = await db.EffectivePermissionsAsync(id.Value, ct);
        return permissions?.Contains(Permissions.ServiceEngineer) == true
            ? id
            : throw new FieldValidationException("Инженер не найден или у него нет права вести сервисные заявки.");
    }

    // ---------- Список и карточка ----------

    private sealed class TicketData
    {
        public Guid Id { get; init; }
        public int Number { get; init; }
        public required string Title { get; init; }
        public Guid ClientId { get; init; }
        public required string ClientName { get; init; }
        public Guid? EquipmentId { get; init; }
        public string? Model { get; init; }
        public string? Manufacturer { get; init; }
        public string? Serial { get; init; }
        public DateOnly? WarrantyUntil { get; init; }
        public CrmServiceKind Kind { get; init; }
        public CrmServicePriority Priority { get; init; }
        public int PriorityRank { get; init; }
        public CrmServiceStatus Status { get; init; }
        public bool Closed { get; init; }
        public DateOnly OpenedOn { get; init; }
        public DateOnly? DueDate { get; init; }
        public DateOnly? PlannedOn { get; init; }
        public DateOnly? ClosedOn { get; init; }
        public Guid? EngineerId { get; init; }
        public string? EngineerName { get; init; }
        public Guid? CreatedById { get; init; }
        public bool Billable { get; init; }
        public int Visits { get; init; }
        public decimal Hours { get; init; }
        public decimal Labor { get; init; }
        public decimal Expenses { get; init; }
        public decimal Parts { get; init; }
    }

    private static IQueryable<TicketData> TicketRows(IQueryable<CrmServiceTicket> q) => q.Select(t => new TicketData
    {
        Id = t.Id, Number = t.Number, Title = t.Title, ClientId = t.ClientId, ClientName = t.Client!.Name,
        EquipmentId = t.EquipmentId, Model = t.Equipment != null ? t.Equipment.Model : null,
        Manufacturer = t.Equipment != null && t.Equipment.Manufacturer != null ? t.Equipment.Manufacturer.Name : null,
        Serial = t.Equipment != null ? t.Equipment.SerialNumber : null, WarrantyUntil = t.Equipment != null ? t.Equipment.WarrantyUntil : null,
        Kind = t.Kind, Priority = t.Priority,
        PriorityRank = t.Priority == CrmServicePriority.Urgent ? 3 : t.Priority == CrmServicePriority.High ? 2 : t.Priority == CrmServicePriority.Normal ? 1 : 0,
        Status = t.Status, Closed = t.Status == CrmServiceStatus.Done || t.Status == CrmServiceStatus.Cancelled,
        OpenedOn = t.OpenedOn, DueDate = t.DueDate, PlannedOn = t.PlannedOn, ClosedOn = t.ClosedOn,
        EngineerId = t.EngineerId, EngineerName = t.Engineer != null ? t.Engineer.FullName : null, CreatedById = t.CreatedById, Billable = t.Billable,
        Visits = t.Visits.Count, Hours = t.Visits.Sum(v => (decimal?)v.Hours) ?? 0, Labor = t.Visits.Sum(v => (decimal?)v.LaborAmount) ?? 0,
        Expenses = t.Visits.Sum(v => (decimal?)v.Expenses) ?? 0, Parts = t.Parts.Sum(p => (decimal?)p.Amount) ?? 0,
    });

    private ServiceRow Row(TicketData t)
    {
        var equipment = t.EquipmentId is { } e ? new ServiceEquipmentRef(e, t.Model ?? "", t.Manufacturer, t.Serial, t.WarrantyUntil) : null;
        return new ServiceRow(t.Id, t.Number, t.Title, new CrmRef(t.ClientId, t.ClientName), equipment, t.Kind.ToString(), t.Priority.ToString(), t.Status.ToString(),
            t.OpenedOn, t.DueDate, t.PlannedOn, t.ClosedOn, Ref(t.EngineerId, t.EngineerName), t.Billable, !t.Closed && t.DueDate < Today, t.Visits, t.Hours, t.Labor,
            t.Parts, t.Labor + t.Parts, t.Expenses);
    }

    public async Task<ServicePage> SearchTicketsAsync(ServiceContext ctx, ServiceSearch s, CancellationToken ct)
    {
        var today = Today;
        var q = db.CrmServiceTickets.AsNoTracking();
        if (Parse<CrmServiceKind>(s.Kind, "Вид работ") is { } kind)
        {
            q = q.Where(t => t.Kind == kind);
        }

        if (Parse<CrmServicePriority>(s.Priority, "Срочность") is { } priority)
        {
            q = q.Where(t => t.Priority == priority);
        }

        switch (s.Engineer?.Trim().ToLowerInvariant())
        {
            case null or "":
                break;
            case "mine":
                q = q.Where(t => t.EngineerId == ctx.UserId);
                break;
            case "none":
                q = q.Where(t => t.EngineerId == null);
                break;
            default:
                var engineer = Guid.TryParse(s.Engineer, out var id) ? id : throw new FieldValidationException("Инженер указан неверно.");
                q = q.Where(t => t.EngineerId == engineer);
                break;
        }

        if (s.ClientId is { } client)
        {
            q = q.Where(t => t.ClientId == client);
        }

        if (s.EquipmentId is { } equipmentId)
        {
            q = q.Where(t => t.EquipmentId == equipmentId);
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            // «№12» и «#12» — только номер; просто «12» — номер или текст (модель, серийный №).
            var raw = s.Search.Trim();
            var byNumber = raw.StartsWith('№') || raw.StartsWith('#');
            var text = raw.TrimStart('№', '#').Trim().ToLower();
            var number = int.TryParse(text, out var n) ? n : -1;
            q = byNumber
                ? q.Where(t => t.Number == number)
                : q.Where(t => t.Number == number || t.Title.ToLower().Contains(text) || t.Client!.Name.ToLower().Contains(text)
                               || (t.Equipment != null && (t.Equipment.Model.ToLower().Contains(text) || (t.Equipment.SerialNumber != null && t.Equipment.SerialNumber.ToLower().Contains(text)))));
        }

        // Итоги — по отбору без статуса и «просроченных»: вкладки статусов не меняют счётчики.
        var totals = await ServiceTotalsAsync(q, ct);
        switch (s.Status?.Trim().ToLowerInvariant())
        {
            case null or "" or "all":
                break;
            case "open":
                q = q.Where(t => t.Status != CrmServiceStatus.Done && t.Status != CrmServiceStatus.Cancelled);
                break;
            case "closed":
                q = q.Where(t => t.Status == CrmServiceStatus.Done || t.Status == CrmServiceStatus.Cancelled);
                break;
            default:
                var status = Parse<CrmServiceStatus>(s.Status, "Статус");
                q = q.Where(t => t.Status == status);
                break;
        }

        if (s.OverdueOnly)
        {
            q = q.Where(t => t.Status != CrmServiceStatus.Done && t.Status != CrmServiceStatus.Cancelled && t.DueDate < today);
        }

        var total = await q.CountAsync(ct);
        var pageSize = Math.Clamp(s.PageSize, 5, 200);
        var page = Math.Max(s.Page, 1);
        var data = TicketRows(q);
        var sorted = s.Sort?.ToLowerInvariant() switch
        {
            "number" => s.Desc ? data.OrderByDescending(t => t.Number) : data.OrderBy(t => t.Number),
            "opened" => s.Desc ? data.OrderByDescending(t => t.OpenedOn).ThenByDescending(t => t.Number) : data.OrderBy(t => t.OpenedOn).ThenBy(t => t.Number),
            "due" => s.Desc ? data.OrderByDescending(t => t.DueDate) : data.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate),
            "planned" => s.Desc ? data.OrderByDescending(t => t.PlannedOn) : data.OrderBy(t => t.PlannedOn == null).ThenBy(t => t.PlannedOn),
            "closed" => s.Desc ? data.OrderByDescending(t => t.ClosedOn) : data.OrderBy(t => t.ClosedOn == null).ThenBy(t => t.ClosedOn),
            "client" => s.Desc ? data.OrderByDescending(t => t.ClientName) : data.OrderBy(t => t.ClientName),
            "total" => s.Desc ? data.OrderByDescending(t => t.Labor + t.Parts) : data.OrderBy(t => t.Labor + t.Parts),
            "hours" => s.Desc ? data.OrderByDescending(t => t.Hours) : data.OrderBy(t => t.Hours),
            // По умолчанию: открытые выше, авария выше, ближе срок выше, новые выше.
            _ => data.OrderBy(t => t.Closed).ThenByDescending(t => t.PriorityRank).ThenBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenByDescending(t => t.Number),
        };
        var rows = await sorted.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new ServicePage(rows.Select(Row).ToList(), total, page, pageSize, totals);
    }

    private async Task<ServiceTotals> ServiceTotalsAsync(IQueryable<CrmServiceTicket> scope, CancellationToken ct)
    {
        var today = Today;
        var month = new DateOnly(today.Year, today.Month, 1);
        var open = await scope.Where(t => t.Status != CrmServiceStatus.Done && t.Status != CrmServiceStatus.Cancelled)
            .Select(t => new { t.Priority, t.Status, t.DueDate, t.EngineerId }).ToListAsync(ct);
        var done = await scope.CountAsync(t => t.Status == CrmServiceStatus.Done && t.ClosedOn >= month, ct);
        var hours = await scope.SelectMany(t => t.Visits).Where(v => v.Date >= month).SumAsync(v => (decimal?)v.Hours, ct) ?? 0;
        return new ServiceTotals(open.Count, open.Count(t => t.Priority == CrmServicePriority.Urgent), open.Count(t => t.DueDate < today),
            open.Count(t => t.Status == CrmServiceStatus.WaitingParts), open.Count(t => t.EngineerId is null), done, hours);
    }

    public async Task<ServiceOptions> ServiceOptionsAsync(ServiceContext ctx, CancellationToken ct)
    {
        var ids = await db.ActiveUsersWithAsync(Permissions.ServiceEngineer, ct, withoutAdmin: true);
        var engineers = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).OrderBy(u => u.FullName).Select(u => new CrmRef(u.Id, u.FullName)).ToListAsync(ct);
        return new ServiceOptions(engineers, ctx.Manages, ctx.Engineer, ctx.UserId);
    }

    /// <summary>Клиенты для заявки (без архивных): поиск по названию, ИНН, телефону — инженеру раздел CRM не нужен.</summary>
    public async Task<List<CrmRef>> ServiceClientsAsync(string? search, int take, CancellationToken ct)
    {
        var q = db.CrmClients.AsNoTracking().Where(c => c.ArchivedAt == null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            q = q.Where(c => c.Name.ToLower().Contains(text) || (c.LegalName != null && c.LegalName.ToLower().Contains(text)) || (c.Inn != null && c.Inn.Contains(text))
                             || (c.Phone != null && c.Phone.Contains(text)));
        }

        return await q.OrderBy(c => c.Name).Take(Math.Clamp(take, 1, 50)).Select(c => new CrmRef(c.Id, c.Name)).ToListAsync(ct);
    }

    /// <summary>Оборудование клиента для заявки: сначала в работе, по модели.</summary>
    public async Task<List<ServiceEquipmentRef>> ServiceClientEquipmentAsync(Guid clientId, CancellationToken ct) =>
        await db.CrmEquipment.AsNoTracking().Where(e => e.ClientId == clientId).OrderByDescending(e => e.InUse).ThenBy(e => e.Model)
            .Select(e => new ServiceEquipmentRef(e.Id, e.Model, e.Manufacturer == null ? null : e.Manufacturer.Name, e.SerialNumber, e.WarrantyUntil)).ToListAsync(ct);

    public async Task<ServiceCard> GetTicketAsync(ServiceContext ctx, Guid id, CancellationToken ct)
    {
        var data = await TicketRows(db.CrmServiceTickets.AsNoTracking().Where(t => t.Id == id)).FirstOrDefaultAsync(ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        var extra = await db.CrmServiceTickets.AsNoTracking().Where(t => t.Id == id).Select(t => new
        {
            t.Description, t.Contact, t.Resolution, t.CreatedAt,
            Deal = t.Deal == null ? null : new CrmRef(t.Deal.Id, t.Deal.Title),
            CreatedBy = t.CreatedBy == null ? null : new CrmRef(t.CreatedBy.Id, t.CreatedBy.FullName),
            Client = new { t.Client!.Id, t.Client.Name, t.Client.Phone, t.Client.Address },
            Contact1 = t.Client.Contacts.OrderByDescending(c => c.IsPrimary).ThenBy(c => c.Name).Select(c => new { c.Name, c.Phone }).FirstOrDefault(),
        }).FirstAsync(ct);
        var visits = await db.CrmServiceVisits.AsNoTracking().Where(v => v.TicketId == id).OrderBy(v => v.Date).ThenBy(v => v.CreatedAt)
            .Select(v => new ServiceVisitRow(v.Id, v.Date, v.Engineer == null ? null : new CrmRef(v.Engineer.Id, v.Engineer.FullName), v.Hours, v.LaborAmount, v.Expenses, v.Summary))
            .ToListAsync(ct);
        var parts = await db.CrmServiceParts.AsNoTracking().Where(p => p.TicketId == id).OrderBy(p => p.CreatedAt)
            .Select(p => new { p.Id, p.ItemSourceId, p.Name, p.Quantity, p.Price, p.Amount }).ToListAsync(ct);
        var itemIds = parts.Where(p => p.ItemSourceId != null).Select(p => p.ItemSourceId!).Distinct().ToList();
        var items = (await db.OneCItems.AsNoTracking().Where(i => itemIds.Contains(i.SourceEntityId)).Select(i => new { i.SourceEntityId, i.Code, i.Unit, i.IsDeleted })
            .ToListAsync(ct)).GroupBy(i => i.SourceEntityId).ToDictionary(g => g.Key, g => g.OrderBy(i => i.IsDeleted).First());
        var partRows = parts.Select(p =>
        {
            var item = p.ItemSourceId is { } x ? items.GetValueOrDefault(x) : null;
            return new ServicePartRow(p.Id, p.ItemSourceId, p.Name, item?.Code, item?.Unit, p.Quantity, p.Price, p.Amount);
        }).ToList();
        var client = new ServiceClientInfo(extra.Client.Id, extra.Client.Name, extra.Client.Phone, extra.Client.Address, extra.Contact1?.Name, extra.Contact1?.Phone);
        return new ServiceCard(Row(data), extra.Description, extra.Contact, extra.Resolution, extra.Deal, extra.CreatedBy, extra.CreatedAt, client, visits, partRows,
            CanEditTicket(ctx, data.EngineerId, data.CreatedById));
    }

    // ---------- Заявка ----------

    public async Task<Guid> CreateTicketAsync(ServiceContext ctx, ServiceTicketInput input, CancellationToken ct)
    {
        var ticket = new CrmServiceTicket { Title = "", CreatedById = ctx.UserId, OpenedOn = Today };
        await ApplyTicketAsync(ctx, ticket, input, true, ct);
        db.CrmServiceTickets.Add(ticket);
        Audit(ctx, "service.ticket.create", ticket.Id, new { ticket.Title, Kind = ticket.Kind.ToString(), ticket.ClientId, ticket.EquipmentId });
        await db.SaveChangesAsync(ct);
        return ticket.Id;
    }

    public async Task UpdateTicketAsync(ServiceContext ctx, Guid id, ServiceTicketInput input, CancellationToken ct)
    {
        var ticket = await db.CrmServiceTickets.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        RequireTicket(ctx, ticket);
        await ApplyTicketAsync(ctx, ticket, input, false, ct);
        ticket.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "service.ticket.update", ticket.Id, new { ticket.Number, ticket.Title, Status = ticket.Status.ToString(), ticket.EngineerId });
        await db.SaveChangesAsync(ct);
    }

    public async Task SetTicketStatusAsync(ServiceContext ctx, Guid id, ServiceStatusInput input, CancellationToken ct)
    {
        var ticket = await db.CrmServiceTickets.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        RequireTicket(ctx, ticket);
        var status = Parse<CrmServiceStatus>(input.Status, "Статус") ?? throw new FieldValidationException("Выберите статус.");
        await ChangeStatusAsync(ticket, status, input.Resolution is null ? ticket.Resolution : Text(input.Resolution, 4000, "Что сделано"), input.ClosedOn, ct);
        ticket.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "service.ticket.status", ticket.Id, new { ticket.Number, Status = status.ToString(), ticket.ClosedOn });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteTicketAsync(ServiceContext ctx, Guid id, CancellationToken ct)
    {
        var ticket = await db.CrmServiceTickets.Include(t => t.Visits).Include(t => t.Parts).FirstOrDefaultAsync(t => t.Id == id, ct)
                     ?? throw new FieldNotFoundException("Заявка не найдена.");
        // Автор может удалить свою пустую заявку (ошибся при вводе); с выездами и запчастями — только руководитель сервиса.
        if (!ctx.Manages && (ticket.CreatedById != ctx.UserId || ticket.Visits.Count > 0 || ticket.Parts.Count > 0))
        {
            throw new FieldForbiddenException("Удалить заявку с выездами или запчастями (или чужую) может руководитель сервиса.");
        }

        db.CrmServiceTickets.Remove(ticket);
        Audit(ctx, "service.ticket.delete", ticket.Id, new { ticket.Number, ticket.Title, ticket.ClientId });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyTicketAsync(ServiceContext ctx, CrmServiceTicket ticket, ServiceTicketInput input, bool creating, CancellationToken ct)
    {
        var clientId = input.ClientId ?? (creating ? throw new FieldValidationException("Выберите клиента.") : ticket.ClientId);
        if (clientId != ticket.ClientId && !await db.CrmClients.AnyAsync(c => c.Id == clientId, ct))
        {
            throw new FieldNotFoundException("Клиент не найден.");
        }

        if (input.EquipmentId is { } equipment && !await db.CrmEquipment.AnyAsync(e => e.Id == equipment && e.ClientId == clientId, ct))
        {
            throw new FieldValidationException("Оборудование не найдено у этого клиента.");
        }

        if (input.DealId is { } deal && !await db.CrmDeals.AnyAsync(d => d.Id == deal && d.ClientId == clientId, ct))
        {
            throw new FieldValidationException("Сделка не найдена у этого клиента.");
        }

        var kind = Parse<CrmServiceKind>(input.Kind, "Вид работ") ?? ticket.Kind;
        var priority = Parse<CrmServicePriority>(input.Priority, "Срочность") ?? ticket.Priority;
        var title = Required(input.Title, 300, "Суть обращения");
        var opened = input.OpenedOn ?? ticket.OpenedOn;
        CheckDate(opened, creating ? null : ticket.OpenedOn, "Дата обращения");
        if (opened > Today)
        {
            throw new FieldValidationException("Дата обращения не может быть в будущем.");
        }

        if (input.DueDate is { } due)
        {
            CheckDate(due, creating ? null : ticket.DueDate, "Срок");
            if (due < opened)
            {
                throw new FieldValidationException("Срок не может быть раньше обращения.");
            }
        }

        if (input.PlannedOn is { } planned)
        {
            CheckDate(planned, creating ? null : ticket.PlannedOn, "Дата выезда");
            if (planned < opened)
            {
                throw new FieldValidationException("Дата выезда не может быть раньше обращения.");
            }
        }

        // Назначить заявку на другого инженера может руководитель сервиса; при создании — кто угодно, инженер — на себя.
        if (!creating && input.EngineerId != ticket.EngineerId && !ctx.Manages && input.EngineerId != ctx.UserId)
        {
            throw new FieldForbiddenException("Назначить заявку на другого инженера может руководитель сервиса.");
        }

        var engineer = await EngineerAsync(input.EngineerId, ticket.EngineerId, ct);
        var resolution = Text(input.Resolution, 4000, "Что сделано");
        (ticket.ClientId, ticket.EquipmentId, ticket.DealId, ticket.Kind, ticket.Priority, ticket.Title) = (clientId, input.EquipmentId, input.DealId, kind, priority, title);
        (ticket.Description, ticket.Contact, ticket.OpenedOn, ticket.DueDate, ticket.PlannedOn, ticket.EngineerId) =
            (Text(input.Description, 4000, "Описание"), Text(input.Contact, 300, "Контакт"), opened, input.DueDate, input.PlannedOn, engineer);
        ticket.Billable = input.Billable ?? (creating ? DefaultBillable(kind) : ticket.Billable);
        var status = Parse<CrmServiceStatus>(input.Status, "Статус")
                     ?? (creating && input.PlannedOn is not null ? CrmServiceStatus.Planned : ticket.Status);
        await ChangeStatusAsync(ticket, status, resolution, null, ct);
    }

    /// <summary>
    /// Статус заявки. Закрытие — дата (пусто — сегодня, не раньше обращения и не в будущем); «выполнена» — нужно описать, что сделано, и по
    /// оборудованию (кроме консультации) сдвигается «последний сервис», пусконаладка ставит дату установки, если её не было. Возврат в работу
    /// снимает дату закрытия; «последний сервис» оборудования не откатывается.
    /// </summary>
    private async Task ChangeStatusAsync(CrmServiceTicket ticket, CrmServiceStatus status, string? resolution, DateOnly? closedOn, CancellationToken ct)
    {
        ticket.Resolution = resolution;
        if (!IsClosed(status))
        {
            (ticket.Status, ticket.ClosedOn) = (status, null);
            return;
        }

        if (status == CrmServiceStatus.Done && resolution is null)
        {
            throw new FieldValidationException("Опишите, что сделано.");
        }

        var date = closedOn ?? (ticket.Status == status && ticket.ClosedOn is { } was ? was : Today);
        if (date > Today || date < ticket.OpenedOn)
        {
            throw new FieldValidationException("Дата закрытия — от даты обращения до сегодня.");
        }

        var finishing = status == CrmServiceStatus.Done && (ticket.Status != CrmServiceStatus.Done || ticket.ClosedOn != date);
        (ticket.Status, ticket.ClosedOn) = (status, date);
        if (finishing && ticket.EquipmentId is { } id && ticket.Kind != CrmServiceKind.Consultation)
        {
            var equipment = await db.CrmEquipment.FirstAsync(e => e.Id == id, ct);
            if (equipment.LastServiceOn is null || equipment.LastServiceOn < date)
            {
                equipment.LastServiceOn = date;
            }

            if (ticket.Kind == CrmServiceKind.Commissioning && equipment.InstalledOn is null)
            {
                equipment.InstalledOn = date;
            }

            equipment.UpdatedAt = clock.GetUtcNow();
        }
    }

    // ---------- Выезды и запчасти ----------

    private async Task<CrmServiceTicket> EditableTicketAsync(ServiceContext ctx, Guid id, CancellationToken ct)
    {
        var ticket = await db.CrmServiceTickets.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        RequireTicket(ctx, ticket);
        RequireOpen(ticket);
        return ticket;
    }

    public async Task<Guid> AddVisitAsync(ServiceContext ctx, Guid ticketId, ServiceVisitInput input, CancellationToken ct)
    {
        var ticket = await EditableTicketAsync(ctx, ticketId, ct);
        var visit = new CrmServiceVisit { TicketId = ticket.Id };
        await ApplyVisitAsync(ctx, ticket, visit, input, true, ct);
        db.CrmServiceVisits.Add(visit);

        // Первый выезд: заявка — в работе, без инженера — на инженера выезда.
        if (ticket.Status is CrmServiceStatus.New or CrmServiceStatus.Planned)
        {
            ticket.Status = CrmServiceStatus.InProgress;
        }

        ticket.EngineerId ??= visit.EngineerId;
        ticket.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "service.visit.create", ticket.Id, new { ticket.Number, visit.Date, visit.Hours, visit.LaborAmount });
        await db.SaveChangesAsync(ct);
        return visit.Id;
    }

    public async Task UpdateVisitAsync(ServiceContext ctx, Guid id, ServiceVisitInput input, CancellationToken ct)
    {
        var visit = await db.CrmServiceVisits.FirstOrDefaultAsync(v => v.Id == id, ct) ?? throw new FieldNotFoundException("Выезд не найден.");
        var ticket = await EditableTicketAsync(ctx, visit.TicketId, ct);
        await ApplyVisitAsync(ctx, ticket, visit, input, false, ct);
        visit.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "service.visit.update", ticket.Id, new { ticket.Number, visit.Date, visit.Hours, visit.LaborAmount });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteVisitAsync(ServiceContext ctx, Guid id, CancellationToken ct)
    {
        var visit = await db.CrmServiceVisits.FirstOrDefaultAsync(v => v.Id == id, ct) ?? throw new FieldNotFoundException("Выезд не найден.");
        var ticket = await EditableTicketAsync(ctx, visit.TicketId, ct);
        db.CrmServiceVisits.Remove(visit);
        Audit(ctx, "service.visit.delete", ticket.Id, new { ticket.Number, visit.Date, visit.Hours });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyVisitAsync(ServiceContext ctx, CrmServiceTicket ticket, CrmServiceVisit visit, ServiceVisitInput input, bool creating, CancellationToken ct)
    {
        var date = input.Date ?? Today;
        CheckDate(date, creating ? null : visit.Date, "Дата выезда");
        if (date > Today)
        {
            throw new FieldValidationException("Выезд записывается после него — дата не может быть в будущем. Запланированный выезд — дата выезда в заявке.");
        }

        if (date < ticket.OpenedOn)
        {
            throw new FieldValidationException("Выезд не может быть раньше обращения.");
        }

        var hours = input.Hours ?? 0;
        if (hours is < 0 or > 500)
        {
            throw new FieldValidationException("Часы — от 0 до 500.");
        }

        if (input.LaborAmount is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Стоимость работ указана неверно.");
        }

        if (input.Expenses is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Расходы указаны неверно.");
        }

        var engineerId = input.EngineerId ?? (creating ? ticket.EngineerId ?? (ctx.Engineer ? ctx.UserId : null) : visit.EngineerId);
        visit.EngineerId = await EngineerAsync(engineerId, creating ? ticket.EngineerId : visit.EngineerId, ct);
        (visit.Date, visit.Hours, visit.LaborAmount, visit.Expenses, visit.Summary) =
            (date, Math.Round(hours, 2), Math.Round(input.LaborAmount ?? 0, 2), Math.Round(input.Expenses ?? 0, 2), Text(input.Summary, 4000, "Что сделано"));
    }

    public async Task<Guid> AddPartAsync(ServiceContext ctx, Guid ticketId, ServicePartInput input, CancellationToken ct)
    {
        var ticket = await EditableTicketAsync(ctx, ticketId, ct);
        var part = new CrmServicePart { TicketId = ticket.Id, Name = "" };
        await ApplyPartAsync(part, input, ct);
        db.CrmServiceParts.Add(part);
        Audit(ctx, "service.part.create", ticket.Id, new { ticket.Number, part.Name, part.Quantity, part.Amount });
        await db.SaveChangesAsync(ct);
        return part.Id;
    }

    public async Task UpdatePartAsync(ServiceContext ctx, Guid id, ServicePartInput input, CancellationToken ct)
    {
        var part = await db.CrmServiceParts.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Запчасть не найдена.");
        var ticket = await EditableTicketAsync(ctx, part.TicketId, ct);
        await ApplyPartAsync(part, input, ct);
        part.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "service.part.update", ticket.Id, new { ticket.Number, part.Name, part.Quantity, part.Amount });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeletePartAsync(ServiceContext ctx, Guid id, CancellationToken ct)
    {
        var part = await db.CrmServiceParts.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new FieldNotFoundException("Запчасть не найдена.");
        var ticket = await EditableTicketAsync(ctx, part.TicketId, ct);
        db.CrmServiceParts.Remove(part);
        Audit(ctx, "service.part.delete", ticket.Id, new { ticket.Number, part.Name, part.Quantity });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyPartAsync(CrmServicePart part, ServicePartInput input, CancellationToken ct)
    {
        var itemId = Text(input.ItemId, 100, "Позиция 1С");
        string? itemName = null;
        if (itemId is not null && itemId != part.ItemSourceId)
        {
            itemName = await db.OneCItems.AsNoTracking().Where(i => i.SourceEntityId == itemId && !i.IsGroup).OrderBy(i => i.IsDeleted).Select(i => i.Name).FirstOrDefaultAsync(ct)
                       ?? throw new FieldValidationException("Позиция 1С не найдена.");
        }

        var name = Text(input.Name, 300, "Название") ?? itemName ?? (itemId == part.ItemSourceId && itemId is not null ? part.Name : null)
            ?? throw new FieldValidationException("Выберите позицию 1С или укажите название.");
        var quantity = Positive(input.Quantity, "Укажите количество.", "Количество должно быть больше нуля.", 3);
        if (input.Price is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Цена указана неверно.");
        }

        var price = input.Price is { } p ? Math.Round(p, 2) : (decimal?)null;
        var amount = input.Amount ?? (price is { } x ? Math.Round(quantity * x, 2) : 0);
        if (amount is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Сумма указана неверно.");
        }

        (part.ItemSourceId, part.Name, part.Quantity, part.Price, part.Amount) = (itemId, name, quantity, price, Math.Round(amount, 2));
    }

    // ---------- Плановое ТО ----------

    /// <summary>Следующее ТО: последний сервис (или установка) + интервал; не обслуживалось и дата установки неизвестна — сегодня.</summary>
    public static DateOnly? NextService(int? interval, DateOnly? lastService, DateOnly? installed, DateOnly today) =>
        interval is { } months ? (lastService ?? installed)?.AddMonths(months) ?? today : null;

    /// <summary>Состояние планового ТО: planned — есть открытая заявка, nointerval, overdue — срок прошёл, soon — в ближайшие 30 дней, ok.</summary>
    public static string PlanState(DateOnly? next, bool hasOpenTicket, DateOnly today) => (next, hasOpenTicket) switch
    {
        (_, true) => "planned",
        (null, _) => "nointerval",
        ({ } d, _) when d < today => "overdue",
        ({ } d, _) when d <= today.AddDays(ServiceSoonDays) => "soon",
        _ => "ok",
    };

    public async Task<ServicePlan> ServicePlanAsync(ServicePlanSearch s, CancellationToken ct)
    {
        var today = Today;
        var q = db.CrmEquipment.AsNoTracking().Where(e => e.InUse && e.Client!.ArchivedAt == null);
        if (s.ManufacturerId is { } manufacturer)
        {
            q = q.Where(e => e.ManufacturerId == manufacturer);
        }

        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var text = s.Search.Trim().ToLower();
            q = q.Where(e => e.Model.ToLower().Contains(text) || (e.SerialNumber != null && e.SerialNumber.ToLower().Contains(text)) || e.Client!.Name.ToLower().Contains(text));
        }

        var equipment = await q.Select(e => new
        {
            e.Id, e.ClientId, Client = e.Client!.Name, e.Model, Manufacturer = e.Manufacturer == null ? null : e.Manufacturer.Name, e.SerialNumber,
            e.ServiceIntervalMonths, e.LastServiceOn, e.InstalledOn, e.WarrantyUntil,
        }).ToListAsync(ct);
        var ids = equipment.Select(e => e.Id).ToList();
        var open = (await db.CrmServiceTickets.AsNoTracking()
                .Where(t => t.EquipmentId != null && ids.Contains(t.EquipmentId.Value) && t.Status != CrmServiceStatus.Done && t.Status != CrmServiceStatus.Cancelled
                            && t.Kind != CrmServiceKind.Consultation)
                .Select(t => new { EquipmentId = t.EquipmentId!.Value, t.Id, t.Number }).ToListAsync(ct))
            .GroupBy(t => t.EquipmentId).ToDictionary(g => g.Key, g => g.OrderBy(t => t.Number).First());
        var rows = equipment.Select(e =>
        {
            var next = NextService(e.ServiceIntervalMonths, e.LastServiceOn, e.InstalledOn, today);
            var ticket = open.GetValueOrDefault(e.Id);
            return new ServicePlanRow(e.Id, new CrmRef(e.ClientId, e.Client), e.Model, e.Manufacturer, e.SerialNumber, e.ServiceIntervalMonths, e.LastServiceOn,
                e.InstalledOn, next, next is { } d ? d.DayNumber - today.DayNumber : null, e.WarrantyUntil, PlanState(next, ticket is not null, today), ticket?.Id, ticket?.Number);
        }).ToList();
        var state = s.State?.Trim().ToLowerInvariant();
        var filtered = rows.Where(r => state switch
        {
            null or "" or "all" => true,
            "due" => r.State is "overdue" or "soon",
            _ => r.State == state,
        }).OrderBy(r => r.NextService is null).ThenBy(r => r.NextService).ThenBy(r => r.Client.Name).ThenBy(r => r.Model).ToList();
        return new ServicePlan(filtered, rows.Count(r => r.State == "overdue"), rows.Count(r => r.State == "soon"), rows.Count(r => r.State == "planned"),
            rows.Count(r => r.State == "nointerval"));
    }

    public async Task SetServiceIntervalAsync(ServiceContext ctx, Guid equipmentId, ServiceIntervalInput input, CancellationToken ct)
    {
        RequireServiceManage(ctx);
        if (input.Months is < 1 or > 60)
        {
            throw new FieldValidationException("Интервал ТО — от 1 до 60 месяцев.");
        }

        var equipment = await db.CrmEquipment.FirstOrDefaultAsync(e => e.Id == equipmentId, ct) ?? throw new FieldNotFoundException("Оборудование не найдено.");
        equipment.ServiceIntervalMonths = input.Months;
        equipment.UpdatedAt = clock.GetUtcNow();
        Audit(new CrmContext(ctx.UserId, ctx.Manages), "service.equipment.interval", "crm.client", equipment.ClientId, new { equipment.Model, equipment.SerialNumber, input.Months });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Заявка на плановое ТО по оборудованию: срок — дата следующего ТО (прошла — сегодня). Открытая заявка по оборудованию уже есть — конфликт.</summary>
    public async Task<Guid> CreatePlanTicketAsync(ServiceContext ctx, Guid equipmentId, ServicePlanTicketInput input, CancellationToken ct)
    {
        var equipment = await db.CrmEquipment.AsNoTracking().FirstOrDefaultAsync(e => e.Id == equipmentId, ct) ?? throw new FieldNotFoundException("Оборудование не найдено.");
        var open = await db.CrmServiceTickets.AsNoTracking()
            .Where(t => t.EquipmentId == equipmentId && t.Status != CrmServiceStatus.Done && t.Status != CrmServiceStatus.Cancelled && t.Kind != CrmServiceKind.Consultation)
            .OrderBy(t => t.Number).Select(t => (int?)t.Number).FirstOrDefaultAsync(ct);
        if (open is { } number)
        {
            throw new FieldConflictException($"По этому оборудованию уже открыта заявка №{number}.");
        }

        var today = Today;
        var next = NextService(equipment.ServiceIntervalMonths, equipment.LastServiceOn, equipment.InstalledOn, today);
        var due = next is { } d && d > today ? d : today;
        return await CreateTicketAsync(ctx, new ServiceTicketInput(equipment.ClientId, equipment.Id, null, nameof(CrmServiceKind.Maintenance), null, null, "Плановое ТО", null, null,
            today, due, input.PlannedOn, input.EngineerId, true, null), ct);
    }

    // ---------- Загрузка инженеров ----------

    public async Task<ServiceReport> ServiceReportAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = Today;
        var start = from ?? new DateOnly(today.Year, today.Month, 1);
        var end = to ?? start.AddMonths(1).AddDays(-1);
        if (end < start || end.DayNumber - start.DayNumber > 366)
        {
            throw new FieldValidationException("Период — от одного дня до года.");
        }

        var visits = await db.CrmServiceVisits.AsNoTracking().Where(v => v.Date >= start && v.Date <= end)
            .Select(v => new { v.EngineerId, v.Hours, v.LaborAmount, v.Expenses, v.Ticket!.Kind }).ToListAsync(ct);
        var done = await db.CrmServiceTickets.AsNoTracking().Where(t => t.Status == CrmServiceStatus.Done && t.ClosedOn >= start && t.ClosedOn <= end)
            .Select(t => new { t.EngineerId, t.Kind, t.OpenedOn, ClosedOn = t.ClosedOn!.Value, Parts = t.Parts.Sum(p => (decimal?)p.Amount) ?? 0 }).ToListAsync(ct);
        var opened = await db.CrmServiceTickets.AsNoTracking().Where(t => t.OpenedOn >= start && t.OpenedOn <= end).GroupBy(t => t.Kind)
            .Select(g => new { Kind = g.Key, Count = g.Count() }).ToListAsync(ct);
        var open = await db.CrmServiceTickets.AsNoTracking().Where(t => t.EngineerId != null && t.Status != CrmServiceStatus.Done && t.Status != CrmServiceStatus.Cancelled)
            .Select(t => new { EngineerId = t.EngineerId!.Value, t.DueDate }).ToListAsync(ct);

        var engineerIds = visits.Where(v => v.EngineerId != null).Select(v => v.EngineerId!.Value)
            .Concat(done.Where(t => t.EngineerId != null).Select(t => t.EngineerId!.Value)).Concat(open.Select(t => t.EngineerId)).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => engineerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var engineers = engineerIds.Select(id =>
            {
                var mine = visits.Where(v => v.EngineerId == id).ToList();
                var openMine = open.Where(t => t.EngineerId == id).ToList();
                return new ServiceEngineerRow(new CrmRef(id, names.GetValueOrDefault(id) ?? "—"), mine.Count, mine.Sum(v => v.Hours), mine.Sum(v => v.LaborAmount),
                    mine.Sum(v => v.Expenses), done.Count(t => t.EngineerId == id), openMine.Count, openMine.Count(t => t.DueDate < today));
            })
            .OrderByDescending(r => r.Hours).ThenBy(r => r.Engineer.Name).ToList();
        var kinds = Enum.GetValues<CrmServiceKind>().Select(kind => new ServiceKindRow(kind.ToString(), opened.FirstOrDefault(o => o.Kind == kind)?.Count ?? 0,
                done.Count(t => t.Kind == kind), visits.Where(v => v.Kind == kind).Sum(v => v.Hours), visits.Where(v => v.Kind == kind).Sum(v => v.LaborAmount),
                done.Where(t => t.Kind == kind).Sum(t => t.Parts)))
            .Where(r => r.Opened > 0 || r.Done > 0 || r.Hours > 0 || r.Labor > 0).ToList();
        double? avg = done.Count > 0 ? Math.Round(done.Average(t => (double)(t.ClosedOn.DayNumber - t.OpenedOn.DayNumber)), 1) : null;
        return new ServiceReport(start, end, engineers, kinds, visits.Sum(v => v.Hours), visits.Sum(v => v.LaborAmount), done.Sum(t => t.Parts),
            visits.Sum(v => v.Expenses), avg);
    }
}
