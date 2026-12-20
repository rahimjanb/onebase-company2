using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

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
        new(userId, permissions.Contains(Permissions.ServiceManage), permissions.Contains(Permissions.ServiceEngineer), permissions.Contains(Permissions.ServiceCash));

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
        public decimal Fees { get; init; }
        public decimal Expenses { get; init; }
        public decimal Parts { get; init; }
        public bool? Warranty { get; init; }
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
        // Запланированный выезд — без часов и сумм; считаются проведённые. Отменённые строки запчастей не считаются. Работы — по выездам и
        // стоимость работ по ремонту из диагноза (платная заявка).
        Visits = t.Visits.Count(v => v.Status == CrmServiceVisitStatus.Done), Hours = t.Visits.Sum(v => (decimal?)v.Hours) ?? 0,
        Labor = (t.Visits.Sum(v => (decimal?)v.LaborAmount) ?? 0) + (t.RepairPrice ?? 0), Fees = t.Visits.Sum(v => (decimal?)(v.VisitFee + v.DiagnosticsFee)) ?? 0,
        Expenses = t.Visits.Sum(v => (decimal?)v.Expenses) ?? 0, Parts = t.Parts.Where(p => p.CancelledAt == null).Sum(p => (decimal?)p.Amount) ?? 0,
        Warranty = t.Warranty,
    });

    private ServiceRow Row(TicketData t)
    {
        var equipment = t.EquipmentId is { } e ? new ServiceEquipmentRef(e, t.Model ?? "", t.Manufacturer, t.Serial, t.WarrantyUntil) : null;
        return new ServiceRow(t.Id, t.Number, t.Title, new CrmRef(t.ClientId, t.ClientName), equipment, t.Kind.ToString(), t.Priority.ToString(), t.Status.ToString(),
            t.OpenedOn, t.DueDate, t.PlannedOn, t.ClosedOn, Ref(t.EngineerId, t.EngineerName), t.Billable, !t.Closed && t.DueDate < Today, t.Visits, t.Hours, t.Labor,
            t.Parts, t.Labor + t.Fees + t.Parts, t.Expenses, t.Fees, ServiceFlow.Label(t.Status), t.Warranty);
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
            "total" => s.Desc ? data.OrderByDescending(t => t.Labor + t.Fees + t.Parts) : data.OrderBy(t => t.Labor + t.Fees + t.Parts),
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
        var hours = await scope.SelectMany(t => t.Visits).Where(v => v.Date >= month && v.Status == CrmServiceVisitStatus.Done).SumAsync(v => (decimal?)v.Hours, ct) ?? 0;
        return new ServiceTotals(open.Count, open.Count(t => t.Priority == CrmServicePriority.Urgent), open.Count(t => t.DueDate < today),
            open.Count(t => t.Status is CrmServiceStatus.WaitingParts or CrmServiceStatus.AwaitingInvoice), open.Count(t => t.EngineerId is null), done, hours);
    }

    public async Task<ServiceOptions> ServiceOptionsAsync(ServiceContext ctx, CancellationToken ct)
    {
        var ids = await db.ActiveUsersWithAsync(Permissions.ServiceEngineer, ct, withoutAdmin: true);
        var engineers = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).OrderBy(u => u.FullName).Select(u => new CrmRef(u.Id, u.FullName)).ToListAsync(ct);
        return new ServiceOptions(engineers, ctx.Manages, ctx.Engineer, ctx.UserId, ctx.Cash);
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
            t.ContactPhone, t.Address, t.Diagnosis, t.RequiredWork, t.DiagnosedAt, t.RepairedAt,
            DiagnosedBy = db.Users.Where(u => u.Id == t.DiagnosedById).Select(u => u.FullName).FirstOrDefault(),
            RepairedBy = db.Users.Where(u => u.Id == t.RepairedById).Select(u => u.FullName).FirstOrDefault(),
        }).FirstAsync(ct);
        var visits = await db.CrmServiceVisits.AsNoTracking().Where(v => v.TicketId == id).OrderBy(v => v.Date).ThenBy(v => v.CreatedAt)
            .Select(v => new ServiceVisitRow(v.Id, v.Date, v.Engineer == null ? null : new CrmRef(v.Engineer.Id, v.Engineer.FullName), v.Hours, v.LaborAmount, v.Expenses, v.Summary,
                v.Status.ToString(), v.VisitFee, v.DiagnosticsFee))
            .ToListAsync(ct);
        var parts = await db.CrmServiceParts.AsNoTracking().Where(p => p.TicketId == id).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        var itemIds = parts.Where(p => p.ItemSourceId != null).Select(p => p.ItemSourceId!).Distinct().ToList();
        var items = (await db.OneCItems.AsNoTracking().Where(i => itemIds.Contains(i.SourceEntityId)).Select(i => new { i.SourceEntityId, i.Code, i.Unit, i.IsDeleted })
            .ToListAsync(ct)).GroupBy(i => i.SourceEntityId).ToDictionary(g => g.Key, g => g.OrderBy(i => i.IsDeleted).First());

        // Строки карточкой склада: единица, остаток на складе по умолчанию, заявка снабжения, резерв и заказано.
        var stockIds = parts.Where(p => p.ItemId != null).Select(p => p.ItemId!.Value).Distinct().ToList();
        var units = await db.ProcurementItems.AsNoTracking().Where(i => stockIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.UnitCode, ct);
        var warehouse = stockIds.Count > 0 ? await stock.DefaultWarehouseIdAsync(ct) : Guid.Empty;
        var balances = await db.ProcurementStockBalances.AsNoTracking().Where(b => b.WarehouseId == warehouse && stockIds.Contains(b.ItemId))
            .ToDictionaryAsync(b => b.ItemId, b => (b.OnHand, b.Reserved), ct);
        var requestItemIds = parts.Where(p => p.RequestItemId != null).Select(p => p.RequestItemId!.Value).ToList();
        var requests = await db.ProcurementRequestItems.AsNoTracking().Where(i => requestItemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.RequestId, i.Request!.Number }).ToDictionaryAsync(i => i.Id, ct);
        var supply = await serviceSync.SupplyAsync(requestItemIds, ct);
        var invoices = await InvoiceCostsAsync(requestItemIds, ct);

        // КП по заявке: действующее (последнее не отменённое), устарело ли, источники цены строк-запчастей; модели, к которым подходит запчасть.
        var quoteList = await db.CrmQuotes.AsNoTracking().Where(q => q.ServiceTicketId == id).OrderBy(q => q.CreatedAt).ThenBy(q => q.Id).ToListAsync(ct);
        var activeQuote = ServiceTicketSync.ActiveQuote(quoteList);
        var quoteLines = activeQuote is null ? [] : await db.CrmQuoteLines.AsNoTracking().Where(l => l.QuoteId == activeQuote.Id).ToListAsync(ct);
        var outdated = activeQuote is not null && ServiceTicketSync.QuoteOutdated(parts.Where(p => p.ItemId != null && p.CancelledAt == null).ToList(), quoteLines);
        var quoteRows = quoteList.Select(q => new ServiceQuoteRow(q.Id, q.Number, q.Date, q.Status.ToString(), Plain(q.Subtotal), Plain(q.Total), Plain(q.PrepaymentPercent),
            ServiceTicketSync.PrepaymentOf(q), q.Id == activeQuote?.Id && outdated, q.Id == activeQuote?.Id, q.CancelReason)).ToList();
        var keys = parts.Where(p => p.Article != null).Select(p => ArticleKeyOf(p.Article)).Where(k => k.Length > 0).Distinct().ToList();
        var models = (await db.CrmCatalogUsages.AsNoTracking().Where(u => keys.Contains(u.Part!.ArticleKey))
                .Select(u => new { u.Part!.ArticleKey, u.CatalogModel!.Model }).Distinct().ToListAsync(ct))
            .GroupBy(m => m.ArticleKey).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(m => m.Model).OrderBy(m => m).Take(20).ToList());
        var partRows = parts.Select(p =>
        {
            var item = p.ItemSourceId is { } x ? items.GetValueOrDefault(x) : null;
            if (p.ItemId is not { } stockId)
            {
                return new ServicePartRow(p.Id, p.ItemSourceId, p.Name, item?.Code, item?.Unit, p.Quantity, p.Price, p.Amount);
            }

            var (onHand, reserved) = balances.GetValueOrDefault(stockId);
            var s = p.RequestItemId is { } ri ? supply.GetValueOrDefault(ri) : default;
            var request = p.RequestItemId is { } r ? requests.GetValueOrDefault(r) : null;
            var sources = quoteLines.Where(l => l.ServicePartId == p.Id).OrderBy(l => l.LineNo).Select(l => l.CostSource?.ToString() ?? "Price").Distinct().ToList();
            // Закупка за единицу из действующего КП (своя закупка вручную, склад или инвойс на момент сборки) — в валюте строки КП.
            var costLine = quoteLines.Where(l => l.ServicePartId == p.Id && l.UnitCost != null).OrderBy(l => l.LineNo).FirstOrDefault();
            return new ServicePartRow(p.Id, null, p.Name, null, units.GetValueOrDefault(stockId), p.Quantity, p.Price, p.Amount, stockId, p.Article, p.UnitCost,
                p.CostSource?.ToString(), p.IssuedQty, p.ReturnedQty, p.CancelledAt is not null, request?.RequestId, request?.Number, onHand, Math.Max(0, onHand - reserved),
                s.Reserved, s.OnOrder, PartStage(p, s.Reserved, s.OnOrder),
                p.RequestItemId is { } inv && invoices.TryGetValue(inv, out var invoice) ? invoice.Price : null, sources.Count == 0 ? null : string.Join(",", sources),
                models.GetValueOrDefault(ArticleKeyOf(p.Article)), costLine?.UnitCost, costLine?.CostCurrency);
        }).ToList();

        var events = await db.CrmServiceEvents.AsNoTracking().Where(e => e.TicketId == id).OrderBy(e => e.CreatedAt)
            .Select(e => new ServiceEventRow(e.Id, e.CreatedAt, e.Kind.ToString(), e.Text, e.Actor == null ? null : e.Actor.FullName,
                e.FromStatus == null ? null : e.FromStatus.ToString(), e.ToStatus == null ? null : e.ToStatus.ToString(), e.RefType, e.RefId))
            .ToListAsync(ct);
        var supplyRows = (await db.ProcurementRequests.AsNoTracking().Where(r => r.ServiceTicketId == id).OrderBy(r => r.CreatedAt)
                .Select(r => new { r.Id, r.Number, r.Status, r.CreatedAt }).ToListAsync(ct))
            .Select(r => new ServiceSupplyRow(r.Id, r.Number, r.Status.ToString(), OneBase.Application.Procurement.ProcurementRules.Label(r.Status), r.CreatedAt)).ToList();
        var movements = await db.ProcurementStockMovements.AsNoTracking().Where(m => m.Document!.ServiceTicketId == id)
            .Select(m => new { m.DocumentId, m.Document!.Number, m.Document.Kind, m.Document.CreatedAt, m.Document.Receiver, m.Document.Comment, m.Item!.Sku, m.Item.UnitCode, m.Quantity, m.UnitCost })
            .ToListAsync(ct);
        var documents = movements.GroupBy(m => m.DocumentId).Select(g =>
            {
                var d = g.First();
                var lines = string.Join(", ", g.GroupBy(m => (m.Sku, m.UnitCode)).Select(l => $"{l.Key.Sku} — {OneBase.Application.Procurement.ProcurementRules.Quantity(Math.Abs(l.Sum(m => m.Quantity)))} {l.Key.UnitCode}"));
                return new ServiceStockDocRow(g.Key, d.Number, d.Kind.ToString(), d.CreatedAt, d.Receiver, d.Comment, lines);
            })
            .OrderBy(d => d.At).ToList();

        // Расходы компании: гарантийная выдача по себестоимости за вычетом возвратов (у платной заявки возврат — к продаже); расходы на выезды.
        var ticket = await db.CrmServiceTickets.AsNoTracking().FirstAsync(t => t.Id == id, ct);
        var warrantyParts = ticket.Warranty != true ? 0
            : movements.Where(m => m.Kind is ProcurementStockDocumentKind.WarrantyIssue or ProcurementStockDocumentKind.ServiceReturn).Sum(m => -m.Quantity * (m.UnitCost ?? 0));
        var problems = IsClosed(ticket.Status) ? [] : ServiceFlow.CompletionProblems(await serviceSync.FactsAsync(ticket, ct));
        var details = new ServiceDetails(extra.ContactPhone, extra.Address, ticket.Warranty, data.WarrantyUntil is { } until && until >= data.OpenedOn, extra.Diagnosis,
            extra.RequiredWork, extra.DiagnosedAt, extra.DiagnosedBy, extra.RepairedAt, extra.RepairedBy, ServiceFlow.Label(ticket.Status), Plain(ticket.RepairPrice));

        var client = new ServiceClientInfo(extra.Client.Id, extra.Client.Name, extra.Client.Phone, extra.Client.Address, extra.Contact1?.Name, extra.Contact1?.Phone);
        return new ServiceCard(Row(data), extra.Description, extra.Contact, extra.Resolution, extra.Deal, extra.CreatedBy, extra.CreatedAt, client, visits, partRows,
            CanEditTicket(ctx, data.EngineerId, data.CreatedById), details, events, supplyRows, documents, problems,
            new ServiceCosts(Math.Round(warrantyParts, 2), data.Expenses), quoteRows, await ServicePurchasesAsync(parts, ct), await ServiceMoneyAsync(ctx, ticket, ct));
    }

    /// <summary>Этап строки запчасти карточкой склада: new, reserved, ordered, purchase, issued, returned, cancelled.</summary>
    public static string PartStage(CrmServicePart p, decimal reserved, decimal onOrder)
    {
        if (p.CancelledAt is not null)
        {
            return "cancelled";
        }

        if (p.IssuedQty > 0 && p.IssuedQty >= p.Quantity)
        {
            return p.ReturnedQty >= p.IssuedQty ? "returned" : "issued";
        }

        if (p.RequestItemId is null)
        {
            return "new";
        }

        var missing = Math.Max(0, p.Quantity - p.IssuedQty - reserved);
        return missing == 0 ? "reserved" : onOrder >= missing ? "ordered" : "purchase";
    }

    // ---------- Заявка ----------

    /// <summary>Новая заявка: статус — по фактам (новая, назначен инженер, запланирован выезд), запись «создана» в историю.</summary>
    public Task<Guid> CreateTicketAsync(ServiceContext ctx, ServiceTicketInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var ticket = new CrmServiceTicket { Title = "", CreatedById = ctx.UserId, OpenedOn = Today };
        await ApplyTicketAsync(ctx, ticket, input, true, ct);
        db.CrmServiceTickets.Add(ticket);
        ticket.Status = ServiceFlow.Status(await serviceSync.FactsAsync(ticket, ct));
        serviceSync.Event(ticket.Id, CrmServiceEventKind.Created, ctx.UserId, $"Заявка создана: {ticket.Title}. Статус — {ServiceFlow.Label(ticket.Status)}", to: ticket.Status);
        Audit(ctx, "service.ticket.create", ticket.Id, new { ticket.Title, Kind = ticket.Kind.ToString(), ticket.ClientId, ticket.EquipmentId });
        await db.SaveChangesAsync(ct);
        return ticket.Id;
    });

    /// <summary>Изменить заявку. Статус не выбирается — пересчитывается по фактам (назначен инженер, дата выезда); смена инженера и даты — в историю.</summary>
    public Task UpdateTicketAsync(ServiceContext ctx, Guid id, ServiceTicketInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var ticket = await db.CrmServiceTickets.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        RequireTicket(ctx, ticket);
        var (engineer, planned, warranty) = (ticket.EngineerId, ticket.PlannedOn, ticket.Warranty);
        await ApplyTicketAsync(ctx, ticket, input, false, ct);
        ticket.UpdatedAt = clock.GetUtcNow();
        if (ticket.EngineerId != engineer)
        {
            var name = ticket.EngineerId is { } e ? await db.Users.AsNoTracking().Where(u => u.Id == e).Select(u => u.FullName).FirstAsync(ct) : null;
            serviceSync.Event(ticket.Id, CrmServiceEventKind.Updated, ctx.UserId, name is null ? "Инженер снят" : $"Инженер: {name}");
        }

        if (ticket.PlannedOn != planned)
        {
            serviceSync.Event(ticket.Id, CrmServiceEventKind.Updated, ctx.UserId, ticket.PlannedOn is { } d ? $"Дата выезда: {d:dd.MM.yyyy}" : "Дата выезда снята");
        }

        if (ticket.Warranty != warranty)
        {
            serviceSync.Event(ticket.Id, CrmServiceEventKind.Updated, ctx.UserId, ticket.Warranty == true ? "Гарантийный случай — бесплатно для клиента" : "Платный ремонт");
        }

        if (!IsClosed(ticket.Status))
        {
            await serviceSync.RefreshAsync(ticket, ctx.UserId, ct);
        }

        Audit(ctx, "service.ticket.update", ticket.Id, new { ticket.Number, ticket.Title, Status = ticket.Status.ToString(), ticket.EngineerId });
        await db.SaveChangesAsync(ct);
        return true;
    });

    /// <summary>
    /// Статус из прежнего выбора: «выполнена» — выполнить с проверками, «отменена» — отменить (причина — в «что сделано»), открытый статус для
    /// закрытой заявки — вернуть в работу. «Ждём запчасти» вручную — только до диагноза и без запчастей карточкой склада (как раньше). Иначе
    /// статус меняется сам по событиям заявки — выбрать можно только тот, что уже есть.
    /// </summary>
    public async Task SetTicketStatusAsync(ServiceContext ctx, Guid id, ServiceStatusInput input, CancellationToken ct)
    {
        var status = Parse<CrmServiceStatus>(input.Status, "Статус") ?? throw new FieldValidationException("Выберите статус.");
        if (status == CrmServiceStatus.Done)
        {
            await CompleteTicketAsync(ctx, id, new ServiceCloseInput(input.Resolution, input.ClosedOn), ct);
            return;
        }

        if (status == CrmServiceStatus.Cancelled)
        {
            await CancelTicketAsync(ctx, id, new ServiceCancelInput(input.Resolution), ct);
            return;
        }

        var current = await db.CrmServiceTickets.AsNoTracking().Where(t => t.Id == id).Select(t => (CrmServiceStatus?)t.Status).FirstOrDefaultAsync(ct)
                      ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (IsClosed(current))
        {
            await ReopenTicketAsync(ctx, id, ct);
            return;
        }

        await stock.RetryAsync(async () =>
        {
            var t = await EditableTicketAsync(ctx, id, ct);
            var facts = await serviceSync.FactsAsync(t, ct);
            var next = status == CrmServiceStatus.WaitingParts && !facts.Diagnosed && facts.Parts.Count == 0
                ? CrmServiceStatus.WaitingParts
                : ServiceFlow.Status(facts with { Current = t.Status == CrmServiceStatus.WaitingParts ? CrmServiceStatus.InProgress : t.Status });
            // Снять ручное «ждём запчасти» — статус по фактам заявки, какой бы ни был выбран.
            var leavingManualWait = t.Status == CrmServiceStatus.WaitingParts && status != CrmServiceStatus.WaitingParts && facts.Parts.Count == 0;
            if (next != status && !leavingManualWait)
            {
                throw new FieldConflictException(
                    $"Статус меняется сам по событиям заявки (выезды, диагноз, запчасти, оплата) — сейчас «{ServiceFlow.Label(next)}». Выполнить и отменить заявку можно отдельными действиями.");
            }

            if (next != t.Status)
            {
                serviceSync.Event(t.Id, CrmServiceEventKind.Status, ctx.UserId, $"Статус: {ServiceFlow.Label(t.Status)} → {ServiceFlow.Label(next)}", from: t.Status, to: next);
                t.Status = next;
            }

            t.UpdatedAt = clock.GetUtcNow();
            Audit(ctx, "service.ticket.status", t.Id, new { t.Number, Status = next.ToString() });
            await db.SaveChangesAsync(ct);
            return true;
        });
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

        // Склад и снабжение по заявке — история учёта: такую заявку только отменяют.
        if (await db.ProcurementRequests.AnyAsync(r => r.ServiceTicketId == id, ct) || await db.ProcurementStockDocuments.AnyAsync(d => d.ServiceTicketId == id, ct))
        {
            throw new FieldConflictException("По заявке есть заявки снабжения или складские документы — её нельзя удалить, можно только отменить.");
        }

        if (await db.CrmQuotes.AnyAsync(q => q.ServiceTicketId == id, ct))
        {
            throw new FieldConflictException("По заявке собрано КП — её нельзя удалить, можно только отменить.");
        }

        if (await db.CrmServicePayments.AnyAsync(p => p.TicketId == id, ct) || await db.CrmSaleDocuments.AnyAsync(d => d.ServiceTicketId == id, ct))
        {
            throw new FieldConflictException("По заявке есть оплаты или продажи — её нельзя удалить, можно только отменить.");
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

        if (!creating && clientId != ticket.ClientId && await db.CrmQuotes.AnyAsync(q => q.ServiceTicketId == ticket.Id && q.Status != CrmQuoteStatus.Cancelled, ct))
        {
            throw new FieldConflictException("По заявке собрано КП на этого клиента — клиента не сменить (отмените КП или заведите новую заявку).");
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
        var phone = Text(input.ContactPhone, 50, "Телефон");
        var address = Text(input.Address, 300, "Адрес");

        // «Что сделано»: не передано — без изменений; у выполненной заявки не стирается.
        if (input.Resolution is not null)
        {
            var resolution = Text(input.Resolution, 4000, "Что сделано");
            if (resolution is null && ticket.Status == CrmServiceStatus.Done)
            {
                throw new FieldValidationException("Опишите, что сделано.");
            }

            ticket.Resolution = resolution;
        }

        (ticket.ClientId, ticket.EquipmentId, ticket.DealId, ticket.Kind, ticket.Priority, ticket.Title) = (clientId, input.EquipmentId, input.DealId, kind, priority, title);
        (ticket.Description, ticket.Contact, ticket.OpenedOn, ticket.DueDate, ticket.PlannedOn, ticket.EngineerId) =
            (Text(input.Description, 4000, "Описание"), Text(input.Contact, 300, "Контакт"), opened, input.DueDate, input.PlannedOn, engineer);
        (ticket.ContactPhone, ticket.Address) = (phone, address);
        if (input.Warranty is { } warranty && warranty != ticket.Warranty)
        {
            await ApplyWarrantyAsync(ticket, warranty, ct);
        }

        ticket.Billable = ticket.Warranty is { } w ? !w : input.Billable ?? (creating ? DefaultBillable(kind) : ticket.Billable);
    }

    /// <summary>
    /// Решение по гарантии. Гарантийный случай бесплатен для клиента: стоимость выездов для клиента должна быть пустой, цены запчастей
    /// карточкой склада обнуляются. Решение не меняется, если запчасти уже выданы.
    /// </summary>
    private async Task ApplyWarrantyAsync(CrmServiceTicket t, bool warranty, CancellationToken ct)
    {
        var parts = await serviceSync.StockPartsAsync(t.Id, ct);
        if (t.Warranty is { } was && was != warranty && parts.Any(p => p.IssuedQty > 0))
        {
            throw new FieldConflictException("По заявке уже выданы запчасти — решение по гарантии не изменить. Сначала оформите их возврат.");
        }

        if (warranty && t.Warranty == false)
        {
            var (quotes, _) = await serviceSync.QuotesAsync(t.Id, ct);
            if (ServiceTicketSync.ActiveQuote(quotes) is { Status: CrmQuoteStatus.Sent or CrmQuoteStatus.Accepted } issued)
            {
                throw new FieldConflictException($"Клиенту выставлено КП № {issued.Number} — гарантийным случай не сделать: сначала отмените КП (CRM → КП).");
            }
        }

        if (warranty)
        {
            t.RepairPrice = null;
            await RequireFreeVisitsAsync(t.Id, ct);
            foreach (var p in parts)
            {
                (p.Price, p.Amount) = (0, 0);
            }
        }

        (t.Warranty, t.Billable) = (warranty, !warranty);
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

    /// <summary>Выезд: проведённый (часы, суммы, что сделано) или запланированный (в том числе повторный). Статус заявки — по выездам.</summary>
    public Task<Guid> AddVisitAsync(ServiceContext ctx, Guid ticketId, ServiceVisitInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var ticket = await EditableTicketAsync(ctx, ticketId, ct);
        var visit = new CrmServiceVisit { TicketId = ticket.Id };
        await ApplyVisitAsync(ctx, ticket, visit, input, true, ct);
        db.CrmServiceVisits.Add(visit);

        // Заявка без инженера — на инженера выезда.
        ticket.EngineerId ??= visit.EngineerId;
        serviceSync.Event(ticket.Id, CrmServiceEventKind.Visit, ctx.UserId, VisitText(visit, null));
        await serviceSync.RefreshAsync(ticket, ctx.UserId, ct);
        Audit(ctx, "service.visit.create", ticket.Id, new { ticket.Number, visit.Date, Status = visit.Status.ToString(), visit.Hours, visit.LaborAmount });
        await db.SaveChangesAsync(ct);
        return visit.Id;
    });

    /// <summary>Изменить выезд; запланированный, который состоялся, — отметить проведённым (статус Done, дата не позже сегодня).</summary>
    public Task UpdateVisitAsync(ServiceContext ctx, Guid id, ServiceVisitInput input, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var visit = await db.CrmServiceVisits.FirstOrDefaultAsync(v => v.Id == id, ct) ?? throw new FieldNotFoundException("Выезд не найден.");
        var ticket = await EditableTicketAsync(ctx, visit.TicketId, ct);
        var was = visit.Status;
        await ApplyVisitAsync(ctx, ticket, visit, input, false, ct);
        visit.UpdatedAt = clock.GetUtcNow();
        serviceSync.Event(ticket.Id, CrmServiceEventKind.Visit, ctx.UserId, VisitText(visit, was));
        await serviceSync.RefreshAsync(ticket, ctx.UserId, ct);
        Audit(ctx, "service.visit.update", ticket.Id, new { ticket.Number, visit.Date, Status = visit.Status.ToString(), visit.Hours, visit.LaborAmount });
        await db.SaveChangesAsync(ct);
        return true;
    });

    public Task DeleteVisitAsync(ServiceContext ctx, Guid id, CancellationToken ct) => stock.RetryAsync(async () =>
    {
        var visit = await db.CrmServiceVisits.FirstOrDefaultAsync(v => v.Id == id, ct) ?? throw new FieldNotFoundException("Выезд не найден.");
        var ticket = await EditableTicketAsync(ctx, visit.TicketId, ct);
        db.CrmServiceVisits.Remove(visit);
        serviceSync.Event(ticket.Id, CrmServiceEventKind.Visit, ctx.UserId,
            visit.Status == CrmServiceVisitStatus.Planned ? $"Отменён запланированный выезд на {visit.Date:dd.MM.yyyy}" : $"Удалён выезд {visit.Date:dd.MM.yyyy}");
        await serviceSync.RefreshAsync(ticket, ctx.UserId, ct);
        Audit(ctx, "service.visit.delete", ticket.Id, new { ticket.Number, visit.Date, visit.Hours });
        await db.SaveChangesAsync(ct);
        return true;
    });

    private static string VisitText(CrmServiceVisit v, CrmServiceVisitStatus? was)
    {
        if (v.Status == CrmServiceVisitStatus.Planned)
        {
            return was is null ? $"Запланирован выезд на {v.Date:dd.MM.yyyy}" : $"Запланированный выезд: {v.Date:dd.MM.yyyy}";
        }

        var head = was is null or CrmServiceVisitStatus.Planned ? $"Выезд {v.Date:dd.MM.yyyy} проведён" : $"Выезд {v.Date:dd.MM.yyyy} изменён";
        return head + (v.Hours > 0 ? $", {v.Hours:0.##} ч" : "") + (v.Summary is { } s ? $": {s}" : "");
    }

    private async Task ApplyVisitAsync(ServiceContext ctx, CrmServiceTicket ticket, CrmServiceVisit visit, ServiceVisitInput input, bool creating, CancellationToken ct)
    {
        var status = Parse<CrmServiceVisitStatus>(input.Status, "Выезд") ?? (creating ? CrmServiceVisitStatus.Done : visit.Status);
        if (status == CrmServiceVisitStatus.Planned && input.Date is null)
        {
            throw new FieldValidationException("Укажите дату запланированного выезда.");
        }

        var date = input.Date ?? Today;
        CheckDate(date, creating ? null : visit.Date, "Дата выезда");
        if (status == CrmServiceVisitStatus.Done && date > Today)
        {
            throw new FieldValidationException("Проведённый выезд записывается после него — дата не может быть в будущем. Будущий выезд — запланированный.");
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

        if (input.VisitFee is < 0 or >= MaxValue || input.DiagnosticsFee is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Стоимость выезда или диагностики указана неверно.");
        }

        if (input.Expenses is < 0 or >= MaxValue)
        {
            throw new FieldValidationException("Расходы указаны неверно.");
        }

        var (labor, visitFee, diagnosticsFee, expenses) =
            (Math.Round(input.LaborAmount ?? 0, 2), Math.Round(input.VisitFee ?? 0, 2), Math.Round(input.DiagnosticsFee ?? 0, 2), Math.Round(input.Expenses ?? 0, 2));
        if (status == CrmServiceVisitStatus.Planned && (hours > 0 || labor > 0 || visitFee > 0 || diagnosticsFee > 0 || expenses > 0))
        {
            throw new FieldValidationException("Запланированный выезд — без часов и сумм: их записывают, когда выезд проведён.");
        }

        if (ticket.Warranty == true && (labor > 0 || visitFee > 0 || diagnosticsFee > 0))
        {
            throw new FieldValidationException("Гарантийный случай бесплатен для клиента — стоимость работ, выезда и диагностики не указывается (расходы компании — можно).");
        }

        var engineerId = input.EngineerId ?? (creating ? ticket.EngineerId ?? (ctx.Engineer ? ctx.UserId : null) : visit.EngineerId);
        visit.EngineerId = await EngineerAsync(engineerId, creating ? ticket.EngineerId : visit.EngineerId, ct);
        (visit.Status, visit.Date, visit.Hours, visit.LaborAmount, visit.VisitFee, visit.DiagnosticsFee, visit.Expenses, visit.Summary) =
            (status, date, Math.Round(hours, 2), labor, visitFee, diagnosticsFee, expenses, Text(input.Summary, 4000, "Что сделано"));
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

        var visits = await db.CrmServiceVisits.AsNoTracking().Where(v => v.Date >= start && v.Date <= end && v.Status == CrmServiceVisitStatus.Done)
            .Select(v => new { v.EngineerId, v.Hours, v.LaborAmount, v.Expenses, v.Ticket!.Kind }).ToListAsync(ct);
        var done = await db.CrmServiceTickets.AsNoTracking().Where(t => t.Status == CrmServiceStatus.Done && t.ClosedOn >= start && t.ClosedOn <= end)
            .Select(t => new { t.EngineerId, t.Kind, t.OpenedOn, ClosedOn = t.ClosedOn!.Value, Parts = t.Parts.Where(p => p.CancelledAt == null).Sum(p => (decimal?)p.Amount) ?? 0 })
            .ToListAsync(ct);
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
            visits.Sum(v => v.Expenses), avg, await ServiceMoneyReportAsync(start, end, ct));
    }

    /// <summary>
    /// Деньги сервиса за период: выручка по заявкам — проведённые продажи (запчасти — со складом, услуги — без), по дате продажи; расходы на
    /// гарантию — гарантийная выдача по себестоимости за вычетом возвратов (по дню документа, Ташкент) и расходы на проведённые выезды
    /// гарантийных заявок; оплаты по заявкам — проведённые за вычетом возвратов, по дате оплаты; наличные у инженеров — сейчас.
    /// </summary>
    private async Task<ServiceMoneyReport> ServiceMoneyReportAsync(DateOnly start, DateOnly end, CancellationToken ct)
    {
        var sales = await db.CrmSales.AsNoTracking()
            .Where(l => l.SaleDocument!.ServiceTicketId != null && l.SaleDocument.Status == CrmSaleDocumentStatus.Posted && l.Date >= start && l.Date <= end)
            .GroupBy(l => l.ItemId != null).Select(g => new { Parts = g.Key, Amount = g.Sum(l => l.Amount) }).ToListAsync(ct);
        var from = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(5)).ToUniversalTime();
        var to = new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(5)).ToUniversalTime();
        var warrantyParts = await db.ProcurementStockMovements.AsNoTracking()
            .Where(m => m.CreatedAt >= from && m.CreatedAt < to && m.Document!.ServiceTicketId != null
                        && (m.Kind == ProcurementMovementKind.WarrantyIssue
                            || (m.Kind == ProcurementMovementKind.ServiceReturn && db.CrmServiceTickets.Any(t => t.Id == m.Document.ServiceTicketId && t.Warranty == true))))
            .SumAsync(m => (decimal?)(-m.Quantity * (m.UnitCost ?? 0)), ct) ?? 0;
        var warrantyVisits = await db.CrmServiceVisits.AsNoTracking()
            .Where(v => v.Status == CrmServiceVisitStatus.Done && v.Date >= start && v.Date <= end && v.Ticket!.Warranty == true).SumAsync(v => (decimal?)v.Expenses, ct) ?? 0;
        var received = await db.CrmServicePayments.AsNoTracking().Where(p => p.Status == CrmServicePaymentStatus.Posted && p.Date >= start && p.Date <= end)
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
        var atEngineers = await db.CrmServicePayments.AsNoTracking().Where(p => p.Status == CrmServicePaymentStatus.AtEngineer).SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
        return new ServiceMoneyReport(sales.Where(x => x.Parts).Sum(x => x.Amount), sales.Where(x => !x.Parts).Sum(x => x.Amount), Math.Round(warrantyParts, 2),
            warrantyVisits, received, atEngineers);
    }
}
