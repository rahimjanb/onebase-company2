using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Setup;

/// <summary>Правила согласования, правила автоматизации, уведомления, виды документов и производственный календарь.</summary>
public sealed partial class ProcurementSetupService
{
    // ---------- Правила согласования ----------

    public async Task<List<ProcurementApprovalRuleRow>> ApprovalRulesAsync(ProcurementSetupContext ctx, CancellationToken ct)
    {
        NeedRead(ctx);
        var rules = await db.ProcurementApprovalRules.AsNoTracking().OrderBy(r => r.Priority).ThenBy(r => r.Name).ToListAsync(ct);
        return rules.Select(r => new ProcurementApprovalRuleRow(r.Id, r.Name, r.IsActive, r.Priority, r.TypeId, r.DepartmentId, r.SupplierId, r.MinAmount,
            r.MaxAmount, Read<List<WorkflowApprovalLevel>>(r.Levels, []), r.UpdatedAt ?? r.CreatedAt, r.Version)).ToList();
    }

    public Task<Guid> CreateApprovalRuleAsync(ProcurementSetupContext ctx, ProcurementApprovalRuleInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return CreateApprovalRuleCoreAsync(ctx.UserId, input, null, ct);
    }

    private async Task<Guid> CreateApprovalRuleCoreAsync(Guid actor, ProcurementApprovalRuleInput input, string? comment, CancellationToken ct)
    {
        input = input with { Name = input.Name?.Trim() ?? "" };
        Fail(ProcurementSetupRules.ApprovalRuleError(input, await CheckContextAsync(ct)));
        await CheckApprovalRefsAsync(input, ct);
        var rule = new ProcurementApprovalRule { Name = input.Name, CreatedById = actor };
        Apply(rule, input);
        db.ProcurementApprovalRules.Add(rule);
        Journal(ApprovalEntity, rule.Id, "created", rule.Name, null, input with { Version = null }, actor, comment);
        await db.SaveChangesAsync(ct);
        return rule.Id;
    }

    public Task UpdateApprovalRuleAsync(ProcurementSetupContext ctx, Guid id, ProcurementApprovalRuleInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return UpdateApprovalRuleCoreAsync(ctx.UserId, id, input, "updated", true, ct);
    }

    private async Task UpdateApprovalRuleCoreAsync(Guid actor, Guid id, ProcurementApprovalRuleInput input, string action, bool check, CancellationToken ct)
    {
        var rule = await db.ProcurementApprovalRules.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new FieldNotFoundException("Правило согласования не найдено.");
        if (check)
        {
            Seen(input.Version, rule.Version);
        }

        input = input with { Name = input.Name?.Trim() ?? "", Version = null };
        Fail(ProcurementSetupRules.ApprovalRuleError(input, await CheckContextAsync(ct)));
        await CheckApprovalRefsAsync(input, ct);
        var before = ToInput(rule);
        Apply(rule, input);
        rule.UpdatedAt = DateTimeOffset.UtcNow;
        rule.UpdatedById = actor;
        Journal(ApprovalEntity, id, action, rule.Name, before, input, actor);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Удаление правила; начатые согласования идут по уже назначенным согласующим. Из журнала правило можно вернуть.</summary>
    public async Task DeleteApprovalRuleAsync(ProcurementSetupContext ctx, Guid id, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        var rule = await db.ProcurementApprovalRules.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new FieldNotFoundException("Правило согласования не найдено.");
        db.ProcurementApprovalRules.Remove(rule);
        Journal(ApprovalEntity, id, "deleted", rule.Name, ToInput(rule), null, ctx.UserId);
        await db.SaveChangesAsync(ct);
    }

    private async Task CheckApprovalRefsAsync(ProcurementApprovalRuleInput input, CancellationToken ct)
    {
        if (input.TypeId is { } type && !await db.ProcurementTypes.AnyAsync(t => t.Id == type, ct))
        {
            throw new FieldValidationException("Тип закупки не найден — обновите страницу.");
        }

        if (input.DepartmentId is { } dep && !await db.Departments.AnyAsync(d => d.Id == dep, ct))
        {
            throw new FieldValidationException("Отдел не найден — обновите страницу.");
        }

        if (input.SupplierId is { } supplier && !await db.ProcurementSuppliers.AnyAsync(s => s.Id == supplier, ct))
        {
            throw new FieldValidationException("Поставщик не найден — обновите страницу.");
        }
    }

    private static void Apply(ProcurementApprovalRule rule, ProcurementApprovalRuleInput input)
    {
        rule.Name = input.Name;
        rule.IsActive = input.IsActive;
        rule.Priority = input.Priority;
        rule.TypeId = input.TypeId;
        rule.DepartmentId = input.DepartmentId;
        rule.SupplierId = input.SupplierId;
        rule.MinAmount = input.MinAmount;
        rule.MaxAmount = input.MaxAmount;
        rule.Levels = Write(input.Levels ?? []);
    }

    private static ProcurementApprovalRuleInput ToInput(ProcurementApprovalRule r) => new(r.Name, r.IsActive, r.Priority, r.TypeId, r.DepartmentId, r.SupplierId,
        r.MinAmount, r.MaxAmount, Read<List<WorkflowApprovalLevel>>(r.Levels, []));

    // ---------- Правила автоматизации ----------

    public async Task<List<WorkflowRuleRow>> RulesAsync(ProcurementSetupContext ctx, CancellationToken ct)
    {
        NeedRead(ctx);
        var types = await TypeByDefinitionAsync(ct);
        var rules = await db.WorkflowRules.AsNoTracking().Where(r => r.Module == Module).OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ToListAsync(ct);
        return rules.Select(r => new WorkflowRuleRow(r.Id, r.Name, r.DefinitionId is { } d ? types.GetValueOrDefault(d) : null, r.Trigger,
            Read<WorkflowCondition?>(r.Condition, null), Read<List<WorkflowAction>>(r.Actions, []), r.SortOrder, r.IsActive, r.UpdatedAt ?? r.CreatedAt,
            r.Version)).ToList();
    }

    public Task<Guid> CreateRuleAsync(ProcurementSetupContext ctx, WorkflowRuleInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return CreateRuleCoreAsync(ctx.UserId, input, null, ct);
    }

    private async Task<Guid> CreateRuleCoreAsync(Guid actor, WorkflowRuleInput input, string? comment, CancellationToken ct)
    {
        input = input with { Name = input.Name?.Trim() ?? "", Version = null };
        Fail(ProcurementSetupRules.RuleError(input, await CheckContextAsync(ct)));
        var rule = new WorkflowRule { Module = Module, Name = input.Name, Trigger = input.Trigger, Actions = "[]", CreatedById = actor };
        rule.DefinitionId = await DefinitionOfTypeAsync(input.TypeId, ct);
        Apply(rule, input);
        db.WorkflowRules.Add(rule);
        Journal(RuleEntity, rule.Id, "created", rule.Name, null, input, actor, comment);
        await db.SaveChangesAsync(ct);
        return rule.Id;
    }

    public Task UpdateRuleAsync(ProcurementSetupContext ctx, Guid id, WorkflowRuleInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return UpdateRuleCoreAsync(ctx.UserId, id, input, "updated", true, ct);
    }

    private async Task UpdateRuleCoreAsync(Guid actor, Guid id, WorkflowRuleInput input, string action, bool check, CancellationToken ct)
    {
        var rule = await db.WorkflowRules.FirstOrDefaultAsync(r => r.Id == id && r.Module == Module, ct) ?? throw new FieldNotFoundException("Правило не найдено.");
        if (check)
        {
            Seen(input.Version, rule.Version);
        }

        input = input with { Name = input.Name?.Trim() ?? "", Version = null };
        Fail(ProcurementSetupRules.RuleError(input, await CheckContextAsync(ct)));
        var before = await RuleInputAsync(rule, ct);
        rule.DefinitionId = await DefinitionOfTypeAsync(input.TypeId, ct);
        Apply(rule, input);
        rule.UpdatedAt = DateTimeOffset.UtcNow;
        rule.UpdatedById = actor;
        Journal(RuleEntity, id, action, rule.Name, before, input, actor);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteRuleAsync(ProcurementSetupContext ctx, Guid id, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        var rule = await db.WorkflowRules.FirstOrDefaultAsync(r => r.Id == id && r.Module == Module, ct) ?? throw new FieldNotFoundException("Правило не найдено.");
        var before = await RuleInputAsync(rule, ct);
        db.WorkflowRules.Remove(rule);
        Journal(RuleEntity, id, "deleted", rule.Name, before, null, ctx.UserId);
        await db.SaveChangesAsync(ct);
    }

    private static void Apply(WorkflowRule rule, WorkflowRuleInput input)
    {
        rule.Name = input.Name;
        rule.Trigger = input.Trigger;
        rule.Condition = input.Condition is null ? null : Write(input.Condition);
        rule.Actions = Write(input.Actions ?? []);
        rule.SortOrder = input.SortOrder;
        rule.IsActive = input.IsActive;
    }

    private async Task<WorkflowRuleInput> RuleInputAsync(WorkflowRule r, CancellationToken ct) => new(r.Name, await TypeOfDefinitionAsync(r.DefinitionId, ct),
        r.Trigger, Read<WorkflowCondition?>(r.Condition, null), Read<List<WorkflowAction>>(r.Actions, []), r.SortOrder, r.IsActive);

    // ---------- Уведомления ----------

    public async Task<List<WorkflowNotificationRuleRow>> NotificationsAsync(ProcurementSetupContext ctx, CancellationToken ct)
    {
        NeedRead(ctx);
        var types = await TypeByDefinitionAsync(ct);
        var rules = await db.WorkflowNotificationRules.AsNoTracking().Where(r => r.Module == Module).OrderBy(r => r.Event).ThenBy(r => r.Name).ToListAsync(ct);
        return rules.Select(r => new WorkflowNotificationRuleRow(r.Id, r.Name, r.DefinitionId is { } d ? types.GetValueOrDefault(d) : null, r.Event,
            Read<List<WorkflowAssignee>>(r.Recipients, []), r.OffsetDays, r.Title, r.Body, r.IsActive, r.UpdatedAt ?? r.CreatedAt, r.Version)).ToList();
    }

    public Task<Guid> CreateNotificationAsync(ProcurementSetupContext ctx, WorkflowNotificationRuleInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return CreateNotificationCoreAsync(ctx.UserId, input, null, ct);
    }

    private async Task<Guid> CreateNotificationCoreAsync(Guid actor, WorkflowNotificationRuleInput input, string? comment, CancellationToken ct)
    {
        input = Normalize(input);
        Fail(ProcurementSetupRules.NotificationRuleError(input, await CheckContextAsync(ct)));
        var rule = new WorkflowNotificationRule
        {
            Module = Module, Name = input.Name, Event = input.Event, Recipients = "[]", Title = input.Title, CreatedById = actor,
        };
        rule.DefinitionId = await DefinitionOfTypeAsync(input.TypeId, ct);
        Apply(rule, input);
        db.WorkflowNotificationRules.Add(rule);
        Journal(NotificationEntity, rule.Id, "created", rule.Name, null, input, actor, comment);
        await db.SaveChangesAsync(ct);
        return rule.Id;
    }

    public Task UpdateNotificationAsync(ProcurementSetupContext ctx, Guid id, WorkflowNotificationRuleInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return UpdateNotificationCoreAsync(ctx.UserId, id, input, "updated", true, ct);
    }

    private async Task UpdateNotificationCoreAsync(Guid actor, Guid id, WorkflowNotificationRuleInput input, string action, bool check, CancellationToken ct)
    {
        var rule = await db.WorkflowNotificationRules.FirstOrDefaultAsync(r => r.Id == id && r.Module == Module, ct)
            ?? throw new FieldNotFoundException("Уведомление не найдено.");
        if (check)
        {
            Seen(input.Version, rule.Version);
        }

        input = Normalize(input);
        Fail(ProcurementSetupRules.NotificationRuleError(input, await CheckContextAsync(ct)));
        var before = await NotificationInputAsync(rule, ct);
        rule.DefinitionId = await DefinitionOfTypeAsync(input.TypeId, ct);
        Apply(rule, input);
        rule.UpdatedAt = DateTimeOffset.UtcNow;
        rule.UpdatedById = actor;
        Journal(NotificationEntity, id, action, rule.Name, before, input, actor);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteNotificationAsync(ProcurementSetupContext ctx, Guid id, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        var rule = await db.WorkflowNotificationRules.FirstOrDefaultAsync(r => r.Id == id && r.Module == Module, ct)
            ?? throw new FieldNotFoundException("Уведомление не найдено.");
        var before = await NotificationInputAsync(rule, ct);
        db.WorkflowNotificationRules.Remove(rule);
        Journal(NotificationEntity, id, "deleted", rule.Name, before, null, ctx.UserId);
        await db.SaveChangesAsync(ct);
    }

    private static WorkflowNotificationRuleInput Normalize(WorkflowNotificationRuleInput input) => input with
    {
        Name = input.Name?.Trim() ?? "",
        Title = input.Title?.Trim() ?? "",
        Body = Clean(input.Body),
        Version = null,
    };

    private static void Apply(WorkflowNotificationRule rule, WorkflowNotificationRuleInput input)
    {
        rule.Name = input.Name;
        rule.Event = input.Event;
        rule.Recipients = Write(input.Recipients ?? []);
        rule.OffsetDays = input.OffsetDays;
        rule.Title = input.Title;
        rule.Body = input.Body;
        rule.IsActive = input.IsActive;
    }

    private async Task<WorkflowNotificationRuleInput> NotificationInputAsync(WorkflowNotificationRule r, CancellationToken ct) =>
        new(r.Name, await TypeOfDefinitionAsync(r.DefinitionId, ct), r.Event, Read<List<WorkflowAssignee>>(r.Recipients, []), r.OffsetDays, r.Title, r.Body,
            r.IsActive);

    /// <summary>Правило только для одного типа хранит процесс этого типа; без типа — для всех закупок.</summary>
    private async Task<Guid?> DefinitionOfTypeAsync(Guid? typeId, CancellationToken ct)
    {
        if (typeId is not { } id)
        {
            return null;
        }

        return await db.ProcurementTypes.Where(t => t.Id == id).Select(t => (Guid?)t.DefinitionId).FirstOrDefaultAsync(ct)
            ?? throw new FieldValidationException("Тип закупки не найден — обновите страницу.");
    }

    private async Task<Guid?> TypeOfDefinitionAsync(Guid? definitionId, CancellationToken ct) => definitionId is { } d
        ? await db.ProcurementTypes.Where(t => t.DefinitionId == d).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct)
        : null;

    private async Task<Dictionary<Guid, Guid?>> TypeByDefinitionAsync(CancellationToken ct) =>
        await db.ProcurementTypes.ToDictionaryAsync(t => t.DefinitionId, t => (Guid?)t.Id, ct);

    // ---------- Виды документов ----------

    public async Task<List<ProcurementDocumentTypeRow>> DocumentTypesAsync(ProcurementSetupContext ctx, CancellationToken ct)
    {
        NeedRead(ctx);
        return await db.ProcurementDocumentTypes.AsNoTracking().OrderBy(d => d.SortOrder).ThenBy(d => d.Name)
            .Select(d => new ProcurementDocumentTypeRow(d.Id, d.Code, d.Name, d.Formats, d.IsActive, d.SortOrder, d.System, d.UpdatedAt ?? d.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<Guid> CreateDocumentTypeAsync(ProcurementSetupContext ctx, ProcurementDocumentTypeInput input, CancellationToken ct)
    {
        NeedSettings(ctx);
        input = Normalize(input);
        Fail(ProcurementSetupRules.DocumentTypeError(input));
        await CheckDocumentTypeAsync(input, null, ct);
        var doc = new ProcurementDocumentType { Code = input.Code, Name = input.Name };
        Apply(doc, input);
        db.ProcurementDocumentTypes.Add(doc);
        Journal(DocumentEntity, doc.Id, "created", doc.Name, null, ToInput(doc), ctx.UserId);
        await db.SaveChangesAsync(ct);
        return doc.Id;
    }

    public Task UpdateDocumentTypeAsync(ProcurementSetupContext ctx, Guid id, ProcurementDocumentTypeInput input, CancellationToken ct)
    {
        NeedSettings(ctx);
        return UpdateDocumentTypeCoreAsync(ctx.UserId, id, input, "updated", true, ct);
    }

    /// <summary>Код системного вида не меняется (на него ссылаются процессы по умолчанию); отключённый вид не предлагается в новых схемах.</summary>
    private async Task UpdateDocumentTypeCoreAsync(Guid actor, Guid id, ProcurementDocumentTypeInput input, string action, bool check, CancellationToken ct)
    {
        var doc = await db.ProcurementDocumentTypes.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw new FieldNotFoundException("Вид документа не найден.");
        if (check)
        {
            SeenAt(input.Seen, doc.UpdatedAt);
        }

        input = Normalize(input);
        Fail(ProcurementSetupRules.DocumentTypeError(input));
        if (doc.System && input.Code != doc.Code)
        {
            throw new FieldValidationException("Код системного вида документа не меняется.");
        }

        await CheckDocumentTypeAsync(input, id, ct);
        var before = ToInput(doc);
        Apply(doc, input);
        doc.UpdatedAt = DateTimeOffset.UtcNow;
        Journal(DocumentEntity, id, action, doc.Name, before, ToInput(doc), actor);
        await db.SaveChangesAsync(ct);
    }

    private async Task CheckDocumentTypeAsync(ProcurementDocumentTypeInput input, Guid? id, CancellationToken ct)
    {
        if (await db.ProcurementDocumentTypes.AnyAsync(d => d.Id != id && d.Code == input.Code, ct))
        {
            throw new FieldValidationException("Вид документа с таким кодом уже есть.");
        }

        var name = input.Name.ToLower();
        if (await db.ProcurementDocumentTypes.AnyAsync(d => d.Id != id && d.Name.ToLower() == name, ct))
        {
            throw new FieldValidationException("Вид документа с таким названием уже есть.");
        }
    }

    private static ProcurementDocumentTypeInput Normalize(ProcurementDocumentTypeInput input) => input with
    {
        Code = input.Code?.Trim() ?? "",
        Name = input.Name?.Trim() ?? "",
        Formats = Clean(input.Formats)?.ToLowerInvariant(),
    };

    private static void Apply(ProcurementDocumentType doc, ProcurementDocumentTypeInput input)
    {
        doc.Code = input.Code;
        doc.Name = input.Name;
        doc.Formats = input.Formats ?? "";
        doc.IsActive = input.IsActive;
        doc.SortOrder = input.SortOrder;
    }

    private static ProcurementDocumentTypeInput ToInput(ProcurementDocumentType d) => new(d.Code, d.Name, d.Formats, d.IsActive, d.SortOrder);

    // ---------- Производственный календарь ----------

    public async Task<List<WorkflowHolidayRow>> HolidaysAsync(ProcurementSetupContext ctx, int? year, CancellationToken ct)
    {
        NeedRead(ctx);
        var query = db.WorkflowHolidays.AsNoTracking();
        if (year is { } y)
        {
            var from = new DateOnly(Math.Clamp(y, 2000, 2100), 1, 1);
            var to = from.AddYears(1);
            query = query.Where(h => h.Date >= from && h.Date < to);
        }

        return await query.OrderBy(h => h.Date).Select(h => new WorkflowHolidayRow(h.Date, h.Name)).ToListAsync(ct);
    }

    public Task SaveHolidayAsync(ProcurementSetupContext ctx, DateOnly date, WorkflowHolidayInput input, CancellationToken ct)
    {
        NeedSettings(ctx);
        return SaveHolidayCoreAsync(ctx.UserId, date, input, "updated", ct);
    }

    /// <summary>Нерабочий день для расчёта сроков в рабочих днях (суббота и воскресенье — нерабочие и без календаря).</summary>
    private async Task SaveHolidayCoreAsync(Guid actor, DateOnly date, WorkflowHolidayInput input, string action, CancellationToken ct)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 200)
        {
            throw new FieldValidationException("Название дня — от 2 до 200 символов.");
        }

        if (date.Year is < 2000 or > 2100)
        {
            throw new FieldValidationException("Дата — с 2000 по 2100 год.");
        }

        var holiday = await db.WorkflowHolidays.FirstOrDefaultAsync(h => h.Date == date, ct);
        var before = holiday is null ? null : new WorkflowHolidayRow(holiday.Date, holiday.Name);
        if (holiday is null)
        {
            db.WorkflowHolidays.Add(new WorkflowHoliday { Date = date, Name = name });
        }
        else
        {
            holiday.Name = name;
        }

        Journal(HolidayEntity, null, before is null && action == "updated" ? "created" : action, $"{date:dd.MM.yyyy} — {name}", before,
            new WorkflowHolidayRow(date, name), actor);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteHolidayAsync(ProcurementSetupContext ctx, DateOnly date, CancellationToken ct)
    {
        NeedSettings(ctx);
        var holiday = await db.WorkflowHolidays.FirstOrDefaultAsync(h => h.Date == date, ct) ?? throw new FieldNotFoundException("Такого дня в календаре нет.");
        db.WorkflowHolidays.Remove(holiday);
        Journal(HolidayEntity, null, "deleted", $"{date:dd.MM.yyyy} — {holiday.Name}", new WorkflowHolidayRow(holiday.Date, holiday.Name), null, ctx.UserId);
        await db.SaveChangesAsync(ct);
    }
}
