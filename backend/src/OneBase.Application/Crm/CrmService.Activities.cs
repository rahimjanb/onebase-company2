using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

public sealed partial class CrmService
{
    // ---------- История и следующие шаги ----------

    /// <summary>Счётчик вкладки «Шаги»: мои невыполненные шаги с прошедшим сроком.</summary>
    public async Task<int> OverdueStepsAsync(CrmContext ctx, CancellationToken ct)
    {
        var today = Today;
        return await db.CrmActivities.CountAsync(a => a.AuthorId == ctx.UserId && a.NextStep != null && a.NextStepDoneAt == null && a.NextStepDue < today, ct);
    }

    public async Task<PageResult<CrmActivityRow>> SearchActivitiesAsync(CrmContext ctx, CrmActivitySearch s, CancellationToken ct)
    {
        var q = db.CrmActivities.AsNoTracking();
        if (s.ClientId is { } client)
        {
            q = q.Where(a => a.ClientId == client);
        }

        if (s.Mine)
        {
            q = q.Where(a => a.AuthorId == ctx.UserId);
        }
        else if (s.ManagerId is { } manager)
        {
            q = q.Where(a => a.AuthorId == manager);
        }

        var today = Today;
        var week = today.AddDays(7);
        var pending = q.Where(a => a.NextStep != null && a.NextStepDoneAt == null);
        q = s.View?.Trim().ToLowerInvariant() switch
        {
            "overdue" => pending.Where(a => a.NextStepDue < today),
            "today" => pending.Where(a => a.NextStepDue == today),
            "week" => pending.Where(a => a.NextStepDue >= today && a.NextStepDue <= week),
            "steps" => pending,
            _ => q,
        };
        var steps = s.View is { Length: > 0 } view && view.Trim().ToLowerInvariant() is "overdue" or "today" or "week" or "steps";
        var total = await q.CountAsync(ct);
        var pageSize = Math.Clamp(s.PageSize, 5, 500);
        var page = Math.Max(s.Page, 1);
        var ordered = steps
            ? q.OrderBy(a => a.NextStepDue).ThenBy(a => a.CreatedAt)
            : q.OrderByDescending(a => a.Date).ThenByDescending(a => a.CreatedAt);
        var items = await ActivityRowsAsync(ctx, ordered.Skip((page - 1) * pageSize).Take(pageSize), ct);
        return new PageResult<CrmActivityRow>(items, total, page, pageSize);
    }

    private async Task<List<CrmActivityRow>> ActivityRowsAsync(CrmContext ctx, IQueryable<CrmActivity> q, CancellationToken ct)
    {
        var rows = await q.AsNoTracking().Select(a => new
        {
            a.Id, a.Kind, a.Date, a.Summary, a.NextStep, a.NextStepDue, a.NextStepDoneAt, a.AuthorId,
            Author = a.Author == null ? null : new CrmRef(a.Author.Id, a.Author.FullName),
            Client = new CrmRef(a.ClientId, a.Client!.Name),
            ClientManager = a.Client.ManagerId,
            Deal = a.Deal == null ? null : new CrmRef(a.Deal.Id, a.Deal.Title),
        }).ToListAsync(ct);
        var today = Today;
        return rows.Select(r => new CrmActivityRow(r.Id, r.Kind.ToString(), r.Date, r.Summary, r.NextStep, r.NextStepDue, r.NextStepDoneAt,
            r.NextStep is not null && r.NextStepDoneAt is null && r.NextStepDue < today, r.Author, r.Client, r.Deal,
            ctx.Manages || r.AuthorId == ctx.UserId, ctx.Manages || r.AuthorId == ctx.UserId || r.ClientManager == ctx.UserId)).ToList();
    }

    /// <summary>
    /// Новая запись истории. Записать контакт может любой сотрудник CRM у любого клиента. Новая запись закрывает прежние невыполненные шаги
    /// автора по тому же клиенту и той же сделке: следующий шаг — всегда последний.
    /// </summary>
    public async Task<Guid> AddActivityAsync(CrmContext ctx, CrmActivityInput input, CancellationToken ct)
    {
        var clientId = input.ClientId ?? throw new FieldValidationException("Выберите клиента.");
        if (!await db.CrmClients.AnyAsync(c => c.Id == clientId, ct))
        {
            throw new FieldNotFoundException("Клиент не найден.");
        }

        var activity = new CrmActivity { ClientId = clientId, Summary = "", AuthorId = ctx.UserId };
        await ApplyActivityAsync(activity, input, ct);
        var now = clock.GetUtcNow();
        var dealId = activity.DealId;
        var previous = await db.CrmActivities
            .Where(a => a.ClientId == clientId && a.DealId == dealId && a.AuthorId == ctx.UserId && a.NextStep != null && a.NextStepDoneAt == null)
            .ToListAsync(ct);
        previous.ForEach(a => a.NextStepDoneAt = now);
        db.CrmActivities.Add(activity);
        Audit(ctx, "crm.activity.create", "crm.client", clientId, new { Kind = activity.Kind.ToString(), activity.Date, Closed = previous.Count });
        await db.SaveChangesAsync(ct);
        return activity.Id;
    }

    public async Task UpdateActivityAsync(CrmContext ctx, Guid id, CrmActivityInput input, CancellationToken ct)
    {
        var activity = await db.CrmActivities.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Запись не найдена.");
        RequireAuthor(ctx, activity);
        if (input.ClientId is { } client && client != activity.ClientId)
        {
            throw new FieldValidationException("Запись истории нельзя перенести к другому клиенту.");
        }

        await ApplyActivityAsync(activity, input, ct);
        activity.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.activity.update", "crm.client", activity.ClientId, new { activity.Id });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteActivityAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var activity = await db.CrmActivities.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Запись не найдена.");
        RequireAuthor(ctx, activity);
        db.CrmActivities.Remove(activity);
        Audit(ctx, "crm.activity.delete", "crm.client", activity.ClientId, new { activity.Id, activity.Summary });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Отметить следующий шаг выполненным (или вернуть): автор, менеджер клиента, руководитель.</summary>
    public async Task SetStepDoneAsync(CrmContext ctx, Guid id, bool done, CancellationToken ct)
    {
        var activity = await db.CrmActivities.Include(a => a.Client).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Запись не найдена.");
        if (!ctx.Manages && activity.AuthorId != ctx.UserId && activity.Client!.ManagerId != ctx.UserId)
        {
            throw new FieldForbiddenException("Шаг закрывает автор записи, менеджер клиента или руководитель продаж.");
        }

        if (activity.NextStep is null)
        {
            throw new FieldValidationException("У записи нет следующего шага.");
        }

        activity.NextStepDoneAt = done ? activity.NextStepDoneAt ?? clock.GetUtcNow() : null;
        Audit(ctx, done ? "crm.step.done" : "crm.step.reopen", "crm.client", activity.ClientId, new { activity.Id });
        await db.SaveChangesAsync(ct);
    }

    private static void RequireAuthor(CrmContext ctx, CrmActivity activity)
    {
        if (!ctx.Manages && activity.AuthorId != ctx.UserId)
        {
            throw new FieldForbiddenException("Запись истории меняет её автор или руководитель продаж.");
        }
    }

    private async Task ApplyActivityAsync(CrmActivity activity, CrmActivityInput input, CancellationToken ct)
    {
        var kind = Parse<CrmActivityKind>(input.Kind, "Вид записи") ?? activity.Kind;
        var summary = Required(input.Summary, 4000, "Что было");
        var date = input.Date ?? Today;
        // Проверяется только новая дата: старую (история из таблицы — за прошлые годы) правка текста не трогает.
        if (date != activity.Date && Math.Abs(date.DayNumber - Today.DayNumber) > 366)
        {
            throw new FieldValidationException("Дата записи — в пределах года от сегодня.");
        }

        var nextStep = Text(input.NextStep, 500, "Следующий шаг");
        if (nextStep is not null && input.NextStepDue is null)
        {
            throw new FieldValidationException("Укажите срок следующего шага.");
        }

        if (nextStep is null && input.NextStepDue is not null)
        {
            throw new FieldValidationException("Опишите следующий шаг или уберите срок.");
        }

        if (input.DealId is { } deal && deal != activity.DealId && !await db.CrmDeals.AnyAsync(d => d.Id == deal && d.ClientId == activity.ClientId, ct))
        {
            throw new FieldValidationException("Сделка не найдена у этого клиента.");
        }

        if (nextStep != activity.NextStep || input.NextStepDue != activity.NextStepDue)
        {
            activity.NextStepDoneAt = null;
        }

        (activity.Kind, activity.Summary, activity.Date, activity.NextStep, activity.NextStepDue, activity.DealId) =
            (kind, summary, date, nextStep, nextStep is null ? null : input.NextStepDue, input.DealId);
    }

    // ---------- Оборудование у клиентов ----------

    public async Task<PageResult<CrmEquipmentRow>> SearchEquipmentAsync(CrmContext ctx, CrmEquipmentSearch s, CancellationToken ct)
    {
        var q = db.CrmEquipment.AsNoTracking();
        if (s.InUse is { } inUse)
        {
            q = q.Where(e => e.InUse == inUse);
        }

        if (s.ClientId is { } client)
        {
            q = q.Where(e => e.ClientId == client);
        }

        if (s.ManufacturerId is { } manufacturer)
        {
            q = q.Where(e => e.ManufacturerId == manufacturer);
        }

        var today = Today;
        var soon = today.AddDays(ExpiringDays);
        q = s.Warranty?.Trim().ToLowerInvariant() switch
        {
            "active" => q.Where(e => e.WarrantyUntil >= today),
            "expiring" => q.Where(e => e.WarrantyUntil >= today && e.WarrantyUntil <= soon),
            "expired" => q.Where(e => e.WarrantyUntil < today),
            "none" => q.Where(e => e.WarrantyUntil == null),
            _ => q,
        };
        if (!string.IsNullOrWhiteSpace(s.Search))
        {
            var text = s.Search.Trim().ToLower();
            q = q.Where(e => e.Model.ToLower().Contains(text) || (e.SerialNumber != null && e.SerialNumber.ToLower().Contains(text))
                             || e.Client!.Name.ToLower().Contains(text) || (e.Manufacturer != null && e.Manufacturer.Name.ToLower().Contains(text)));
        }

        var total = await q.CountAsync(ct);
        var pageSize = Math.Clamp(s.PageSize, 5, 500);
        var page = Math.Max(s.Page, 1);
        var items = await EquipmentRowsAsync(q.OrderBy(e => e.Client!.Name).ThenBy(e => e.Model).Skip((page - 1) * pageSize).Take(pageSize), ct);
        return new PageResult<CrmEquipmentRow>(items, total, page, pageSize);
    }

    /// <summary>Гарантия «кончается» — в ближайшие 60 дней.</summary>
    public const int ExpiringDays = 60;

    private async Task<List<CrmEquipmentRow>> EquipmentRowsAsync(IQueryable<CrmEquipment> q, CancellationToken ct)
    {
        var rows = await q.AsNoTracking().Select(e => new
        {
            e.Id, e.Model, e.SerialNumber, e.Year, e.InstalledOn, e.WarrantyUntil, e.LastServiceOn, e.InUse, e.Notes,
            Client = new CrmRef(e.ClientId, e.Client!.Name),
            Manufacturer = e.Manufacturer == null ? null : new CrmRef(e.Manufacturer.Id, e.Manufacturer.Name),
            Deal = e.Deal == null ? null : new CrmRef(e.Deal.Id, e.Deal.Title),
            Quotes = db.CrmQuotes.Count(q => q.Status != CrmQuoteStatus.Cancelled && (q.Units.Any(u => u.EquipmentId == e.Id) || q.Lines.Any(l => l.EquipmentId == e.Id))),
        }).ToListAsync(ct);
        var today = Today;
        return rows.Select(r => new CrmEquipmentRow(r.Id, r.Client, r.Manufacturer, r.Model, r.SerialNumber, r.Year, r.InstalledOn, r.WarrantyUntil, r.LastServiceOn,
            r.InUse, WarrantyState(r.WarrantyUntil, today), r.Deal, r.Notes, r.Quotes)).ToList();
    }

    public static string WarrantyState(DateOnly? until, DateOnly today) => until switch
    {
        null => "none",
        { } d when d < today => "expired",
        { } d when d <= today.AddDays(ExpiringDays) => "expiring",
        _ => "active",
    };

    public async Task<Guid> AddEquipmentAsync(CrmContext ctx, CrmEquipmentInput input, CancellationToken ct)
    {
        var clientId = input.ClientId ?? throw new FieldValidationException("Выберите клиента.");
        var client = await db.CrmClients.FirstOrDefaultAsync(c => c.Id == clientId, ct) ?? throw new FieldNotFoundException("Клиент не найден.");
        RequireEdit(ctx, client.ManagerId, "Клиента");
        var equipment = new CrmEquipment { ClientId = clientId, Model = "" };
        await ApplyEquipmentAsync(equipment, input, ct);
        db.CrmEquipment.Add(equipment);
        Audit(ctx, "crm.equipment.create", "crm.client", clientId, new { equipment.Model, equipment.SerialNumber });
        await db.SaveChangesAsync(ct);
        return equipment.Id;
    }

    public async Task UpdateEquipmentAsync(CrmContext ctx, Guid id, CrmEquipmentInput input, CancellationToken ct)
    {
        var equipment = await db.CrmEquipment.Include(e => e.Client).FirstOrDefaultAsync(e => e.Id == id, ct) ?? throw new FieldNotFoundException("Оборудование не найдено.");
        RequireEdit(ctx, equipment.Client!.ManagerId, "Клиента");
        if (input.ClientId is { } client && client != equipment.ClientId)
        {
            var target = await db.CrmClients.FirstOrDefaultAsync(c => c.Id == client, ct) ?? throw new FieldNotFoundException("Клиент не найден.");
            RequireEdit(ctx, target.ManagerId, "Клиента");
            equipment.ClientId = client;
        }

        await ApplyEquipmentAsync(equipment, input, ct);
        equipment.UpdatedAt = clock.GetUtcNow();
        Audit(ctx, "crm.equipment.update", "crm.client", equipment.ClientId, new { equipment.Model, equipment.SerialNumber });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteEquipmentAsync(CrmContext ctx, Guid id, CancellationToken ct)
    {
        var equipment = await db.CrmEquipment.Include(e => e.Client).FirstOrDefaultAsync(e => e.Id == id, ct) ?? throw new FieldNotFoundException("Оборудование не найдено.");
        RequireEdit(ctx, equipment.Client!.ManagerId, "Клиента");
        db.CrmEquipment.Remove(equipment);
        Audit(ctx, "crm.equipment.delete", "crm.client", equipment.ClientId, new { equipment.Model, equipment.SerialNumber });
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyEquipmentAsync(CrmEquipment equipment, CrmEquipmentInput input, CancellationToken ct)
    {
        var model = Required(input.Model, 200, "Модель");
        var serial = Text(input.SerialNumber, 100, "Серийный номер");
        if (input.Year is { } year && (year < 1950 || year > Today.Year + 1))
        {
            throw new FieldValidationException($"Год выпуска — от 1950 до {Today.Year + 1}.");
        }

        if (input.InstalledOn is { } installed && input.WarrantyUntil is { } warranty && warranty < installed)
        {
            throw new FieldValidationException("Гарантия не может кончаться раньше установки.");
        }

        var manufacturer = await DictionaryAsync(input.ManufacturerId, CrmDictionaryKind.Manufacturer, "Производитель", equipment.ManufacturerId, ct);
        if (serial is not null && await db.CrmEquipment.AnyAsync(e => e.Id != equipment.Id && e.SerialNumber == serial && e.ManufacturerId == manufacturer, ct))
        {
            throw new FieldValidationException($"Оборудование с серийным номером {serial} уже есть.");
        }

        // Сделка — всегда этого клиента (и после переноса оборудования к другому клиенту).
        if (input.DealId is { } deal && !await db.CrmDeals.AnyAsync(d => d.Id == deal && d.ClientId == equipment.ClientId, ct))
        {
            throw new FieldValidationException("Сделка не найдена у этого клиента.");
        }

        (equipment.Model, equipment.SerialNumber, equipment.Year, equipment.InstalledOn, equipment.WarrantyUntil, equipment.LastServiceOn) =
            (model, serial, input.Year, input.InstalledOn, input.WarrantyUntil, input.LastServiceOn);
        (equipment.ManufacturerId, equipment.DealId, equipment.InUse, equipment.Notes) = (manufacturer, input.DealId, input.InUse, Text(input.Notes, 2000, "Примечание"));
    }
}
