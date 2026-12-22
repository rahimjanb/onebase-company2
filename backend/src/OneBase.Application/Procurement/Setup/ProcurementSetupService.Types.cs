using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Setup;

/// <summary>Типы закупок и их процессы: список, создание, правка, копия, архив, удаление неиспользованного; черновик, проверка, публикация, откат.</summary>
public sealed partial class ProcurementSetupService
{
    public async Task<List<ProcurementTypeRow>> TypesAsync(ProcurementSetupContext ctx, bool archived, CancellationToken ct)
    {
        NeedRead(ctx);
        var types = await db.ProcurementTypes.AsNoTracking().Where(t => archived || t.ArchivedAt == null)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct);
        var defs = types.Select(t => t.DefinitionId).ToList();
        var published = await db.WorkflowVersions.Where(v => defs.Contains(v.DefinitionId) && v.Status == WorkflowVersionStatus.Published)
            .Select(v => new { v.DefinitionId, v.Number }).ToListAsync(ct);
        var drafts = (await db.WorkflowVersions.Where(v => defs.Contains(v.DefinitionId) && v.Status == WorkflowVersionStatus.Draft)
            .Select(v => v.DefinitionId).ToListAsync(ct)).ToHashSet();
        var ids = types.Select(t => t.Id).ToList();
        var requests = await db.ProcurementRequests.Where(r => r.TypeId != null && ids.Contains(r.TypeId.Value))
            .GroupBy(r => r.TypeId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return types.Select(t => TypeRow(t, published.FirstOrDefault(p => p.DefinitionId == t.DefinitionId)?.Number, drafts.Contains(t.DefinitionId),
            requests.GetValueOrDefault(t.Id))).ToList();
    }

    public async Task<ProcurementTypeRow> TypeAsync(ProcurementSetupContext ctx, Guid id, CancellationToken ct)
    {
        NeedRead(ctx);
        var type = await db.ProcurementTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Тип закупки не найден.");
        var published = await db.WorkflowVersions.Where(v => v.DefinitionId == type.DefinitionId && v.Status == WorkflowVersionStatus.Published)
            .Select(v => (int?)v.Number).FirstOrDefaultAsync(ct);
        var draft = await db.WorkflowVersions.AnyAsync(v => v.DefinitionId == type.DefinitionId && v.Status == WorkflowVersionStatus.Draft, ct);
        return TypeRow(type, published, draft, await db.ProcurementRequests.CountAsync(r => r.TypeId == id, ct));
    }

    /// <summary>Новый тип получает начальный процесс (заявка → согласование по правилам → закупка) — дальше его правят в конструкторе.</summary>
    public async Task<Guid> CreateTypeAsync(ProcurementSetupContext ctx, ProcurementTypeInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        input = Normalize(input);
        Fail(ProcurementSetupRules.TypeError(input));
        await CheckTypeAsync(input, null, ct);
        var type = new ProcurementType { Code = input.Code, Name = input.Name, CreatedById = ctx.UserId };
        var def = workflows.Create(Module, DefinitionCode(type.Id), input.Name, input.Description, ProcurementSetupDefaults.StarterGraph(), ctx.UserId,
            "Начальная схема");
        type.DefinitionId = def.Id;
        Apply(type, input);
        db.ProcurementTypes.Add(type);
        Journal(TypeEntity, type.Id, "created", type.Name, null, ToInput(type), ctx.UserId);
        await db.SaveChangesAsync(ct);
        return type.Id;
    }

    public Task UpdateTypeAsync(ProcurementSetupContext ctx, Guid id, ProcurementTypeInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return UpdateTypeCoreAsync(ctx.UserId, id, input, "updated", true, ct);
    }

    private async Task UpdateTypeCoreAsync(Guid actor, Guid id, ProcurementTypeInput input, string action, bool check, CancellationToken ct)
    {
        var type = await db.ProcurementTypes.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Тип закупки не найден.");
        if (check)
        {
            Seen(input.Version, type.Version);
        }

        input = Normalize(input);
        Fail(ProcurementSetupRules.TypeError(input));
        await CheckTypeAsync(input, type, ct);
        var before = ToInput(type);
        Apply(type, input);
        type.UpdatedAt = DateTimeOffset.UtcNow;
        type.UpdatedById = actor;
        if (await db.WorkflowDefinitions.FirstOrDefaultAsync(d => d.Id == type.DefinitionId, ct) is { } def)
        {
            def.Name = type.Name;
            def.Description = type.Description;
            def.UpdatedAt = type.UpdatedAt;
            def.UpdatedById = actor;
        }

        Journal(TypeEntity, id, action, type.Name, before, ToInput(type), actor);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Копия типа: настройки, процесс (действующая схема — первая версия копии), правила автоматизации и уведомления этого типа.</summary>
    public async Task<Guid> CopyTypeAsync(ProcurementSetupContext ctx, Guid id, ProcurementTypeCopyInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        var source = await db.ProcurementTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Тип закупки не найден.");
        var copy = Normalize(ToInput(source) with { Code = input.Code, Name = input.Name });
        Fail(ProcurementSetupRules.TypeError(copy));
        await CheckTypeAsync(copy, null, ct);
        var type = new ProcurementType { Code = copy.Code, Name = copy.Name, CreatedById = ctx.UserId };
        var def = await workflows.CopyAsync(source.DefinitionId, DefinitionCode(type.Id), copy.Name, ctx.UserId, ct);
        type.DefinitionId = def.Id;
        Apply(type, copy);
        db.ProcurementTypes.Add(type);
        foreach (var rule in await db.WorkflowRules.AsNoTracking().Where(r => r.DefinitionId == source.DefinitionId).ToListAsync(ct))
        {
            db.WorkflowRules.Add(new WorkflowRule
            {
                Module = rule.Module, DefinitionId = def.Id, Name = rule.Name, Trigger = rule.Trigger, Condition = rule.Condition, Actions = rule.Actions,
                SortOrder = rule.SortOrder, IsActive = rule.IsActive, CreatedById = ctx.UserId,
            });
        }

        foreach (var rule in await db.WorkflowNotificationRules.AsNoTracking().Where(r => r.DefinitionId == source.DefinitionId).ToListAsync(ct))
        {
            db.WorkflowNotificationRules.Add(new WorkflowNotificationRule
            {
                Module = rule.Module, DefinitionId = def.Id, Name = rule.Name, Event = rule.Event, Recipients = rule.Recipients, OffsetDays = rule.OffsetDays,
                Title = rule.Title, Body = rule.Body, IsActive = rule.IsActive, CreatedById = ctx.UserId,
            });
        }

        Journal(TypeEntity, type.Id, "created", type.Name, null, ToInput(type), ctx.UserId, $"Копия типа «{source.Name}»");
        await db.SaveChangesAsync(ct);
        return type.Id;
    }

    /// <summary>Архив: тип не предлагается в новых заявках; начатые закупки этого типа идут дальше по своей версии процесса.</summary>
    public Task ArchiveTypeAsync(ProcurementSetupContext ctx, Guid id, bool archived, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return ArchiveTypeCoreAsync(ctx.UserId, id, archived, ct);
    }

    private async Task ArchiveTypeCoreAsync(Guid actor, Guid id, bool archived, CancellationToken ct)
    {
        var type = await db.ProcurementTypes.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Тип закупки не найден.");
        if ((type.ArchivedAt is not null) == archived)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        type.ArchivedAt = archived ? now : null;
        type.IsActive = !archived;
        type.UpdatedAt = now;
        type.UpdatedById = actor;
        if (await db.WorkflowDefinitions.FirstOrDefaultAsync(d => d.Id == type.DefinitionId, ct) is { } def)
        {
            def.ArchivedAt = type.ArchivedAt;
            def.IsActive = type.IsActive;
            def.UpdatedAt = now;
            def.UpdatedById = actor;
        }

        Journal(TypeEntity, id, archived ? "archived" : "unarchived", type.Name, null, null, actor);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Удаление — только типа, по которому не было ни одной заявки и который не указан в правилах согласования; иначе — в архив.</summary>
    public async Task DeleteTypeAsync(ProcurementSetupContext ctx, Guid id, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        var type = await db.ProcurementTypes.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new FieldNotFoundException("Тип закупки не найден.");
        if (await db.ProcurementRequests.AnyAsync(r => r.TypeId == id, ct))
        {
            throw new FieldValidationException("По этому типу уже есть заявки — переведите его в архив.");
        }

        if (await db.ProcurementApprovalRules.AnyAsync(r => r.TypeId == id, ct))
        {
            throw new FieldValidationException("Тип указан в правилах согласования — сначала измените или удалите эти правила.");
        }

        if (await db.ProcurementSettings.AnyAsync(x => x.ServiceTypeId == id, ct))
        {
            throw new FieldValidationException("Этим типом идут запчасти сервисных заявок — сначала выберите другой тип для сервиса.");
        }

        db.ProcurementTypes.Remove(type);
        if (await db.WorkflowDefinitions.FirstOrDefaultAsync(d => d.Id == type.DefinitionId, ct) is { } def)
        {
            db.WorkflowDefinitions.Remove(def);
        }

        Journal(TypeEntity, id, "deleted", type.Name, ToInput(type), null, ctx.UserId);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Процесс типа ----------

    private async Task<Guid> DefinitionOfAsync(Guid typeId, CancellationToken ct) =>
        await db.ProcurementTypes.Where(t => t.Id == typeId).Select(t => (Guid?)t.DefinitionId).FirstOrDefaultAsync(ct)
        ?? throw new FieldNotFoundException("Тип закупки не найден.");

    public async Task<WorkflowDefinitionView> WorkflowAsync(ProcurementSetupContext ctx, Guid typeId, CancellationToken ct)
    {
        NeedRead(ctx);
        return await workflows.ViewAsync(await DefinitionOfAsync(typeId, ct), ct);
    }

    public async Task<JsonElement> WorkflowVersionAsync(ProcurementSetupContext ctx, Guid typeId, Guid versionId, CancellationToken ct)
    {
        NeedRead(ctx);
        return await workflows.GraphAsync(await DefinitionOfAsync(typeId, ct), versionId, ct);
    }

    public async Task<WorkflowDraftResult> SaveDraftAsync(ProcurementSetupContext ctx, Guid typeId, WorkflowDraftInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return await workflows.SaveDraftAsync(await DefinitionOfAsync(typeId, ct), input, ctx.UserId, await CheckContextAsync(ct), ct);
    }

    public async Task<WorkflowPublishResult> PublishAsync(ProcurementSetupContext ctx, Guid typeId, WorkflowPublishInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return await workflows.PublishAsync(await DefinitionOfAsync(typeId, ct), input, ctx.UserId, await CheckContextAsync(ct), ct);
    }

    public async Task<WorkflowPublishResult> RollbackAsync(ProcurementSetupContext ctx, Guid typeId, Guid versionId, string? comment, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        return await workflows.RollbackAsync(await DefinitionOfAsync(typeId, ct), versionId, comment, ctx.UserId, await CheckContextAsync(ct), ct);
    }

    public async Task DiscardDraftAsync(ProcurementSetupContext ctx, Guid typeId, uint? version, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        await workflows.DiscardDraftAsync(await DefinitionOfAsync(typeId, ct), version, ctx.UserId, ct);
    }

    // ---------- Вспомогательное ----------

    public static string DefinitionCode(Guid typeId) => "type-" + typeId.ToString("N");

    private static ProcurementTypeInput Normalize(ProcurementTypeInput input) => input with
    {
        Code = input.Code?.Trim() ?? "",
        Name = input.Name?.Trim() ?? "",
        Description = Clean(input.Description),
        RequiredFields = input.RequiredFields ?? [],
        StockRules = input.StockRules ?? new ProcurementStockRules(),
        WarrantyClientTermId = input.WarrantyAllowed ? input.WarrantyClientTermId : null,
    };

    /// <summary>Код и название без повторов; шаблоны оплаты существуют, своей стороны и действуют (уже выбранный в архиве — можно оставить).</summary>
    private async Task CheckTypeAsync(ProcurementTypeInput input, ProcurementType? current, CancellationToken ct)
    {
        var id = current?.Id;
        if (await db.ProcurementTypes.AnyAsync(t => t.Id != id && t.Code == input.Code, ct))
        {
            throw new FieldValidationException("Тип с таким кодом уже есть.");
        }

        var name = input.Name.ToLower();
        if (await db.ProcurementTypes.AnyAsync(t => t.Id != id && t.Name.ToLower() == name, ct))
        {
            throw new FieldValidationException("Тип с таким названием уже есть.");
        }

        await CheckTermAsync(input.SupplierTermId, current?.SupplierTermId, ProcurementTermParty.Supplier, ct);
        await CheckTermAsync(input.ClientTermId, current?.ClientTermId, ProcurementTermParty.Client, ct);
        await CheckTermAsync(input.WarrantyClientTermId, current?.WarrantyClientTermId, ProcurementTermParty.Client, ct);
    }

    private async Task CheckTermAsync(Guid? termId, Guid? current, ProcurementTermParty party, CancellationToken ct)
    {
        if (termId is not { } tid)
        {
            return;
        }

        var term = await db.ProcurementPaymentTerms.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid, ct)
            ?? throw new FieldValidationException("Условия оплаты не найдены — обновите страницу.");
        if (term.Party != party)
        {
            throw new FieldValidationException(party == ProcurementTermParty.Supplier
                ? $"«{term.Name}» — условия для клиента, а нужны условия поставщика."
                : $"«{term.Name}» — условия для поставщика, а нужны условия клиента.");
        }

        if (!term.IsActive && tid != current)
        {
            throw new FieldValidationException($"Условия «{term.Name}» в архиве — выберите действующие.");
        }
    }

    private static void Apply(ProcurementType type, ProcurementTypeInput input)
    {
        type.Code = input.Code;
        type.Name = input.Name;
        type.Description = input.Description;
        type.BaseKind = Enum.Parse<ProcurementRequestKind>(input.BaseKind);
        type.SortOrder = input.SortOrder;
        type.RequiredFields = Write(input.RequiredFields ?? []);
        type.SupplierTermId = input.SupplierTermId;
        type.ClientTermId = input.ClientTermId;
        type.WarrantyClientTermId = input.WarrantyClientTermId;
        type.WarrantyAllowed = input.WarrantyAllowed;
        type.StockRules = Write(input.StockRules ?? new ProcurementStockRules());
    }

    private static ProcurementTypeInput ToInput(ProcurementType t) => new(t.Code, t.Name, t.Description, t.BaseKind.ToString(), t.SortOrder,
        Read<List<string>>(t.RequiredFields, []), t.SupplierTermId, t.ClientTermId, t.WarrantyClientTermId, t.WarrantyAllowed,
        Read(t.StockRules, new ProcurementStockRules()));

    private static ProcurementTypeRow TypeRow(ProcurementType t, int? published, bool draft, int requests) =>
        new(t.Id, t.Code, t.Name, t.Description, t.BaseKind.ToString(), t.IsActive, t.ArchivedAt, t.SortOrder, t.DefinitionId, published, draft,
            Read<List<string>>(t.RequiredFields, []), t.SupplierTermId, t.ClientTermId, t.WarrantyClientTermId, t.WarrantyAllowed,
            Read(t.StockRules, new ProcurementStockRules()), requests, t.UpdatedAt ?? t.CreatedAt, t.Version);

    // ---------- Запчасти сервисных заявок ----------

    /// <summary>Тип для запчастей сервисных заявок (null — прежним путём, без процесса).</summary>
    public async Task<ProcurementServiceTypeView> ServiceTypeAsync(ProcurementSetupContext ctx, CancellationToken ct)
    {
        NeedRead(ctx);
        var id = await db.ProcurementSettings.AsNoTracking().Select(x => x.ServiceTypeId).FirstOrDefaultAsync(ct);
        var name = id is { } t ? await db.ProcurementTypes.AsNoTracking().Where(x => x.Id == t).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        return new ProcurementServiceTypeView(id, name);
    }

    /// <summary>
    /// Выбрать тип для запчастей сервисных заявок (действующий, с опубликованным процессом) или вернуть прежний путь (null). Действует для
    /// новых заявок снабжения из сервиса; уже переданные идут, как начали. В журнал настроек.
    /// </summary>
    public async Task SetServiceTypeAsync(ProcurementSetupContext ctx, ProcurementServiceTypeInput input, CancellationToken ct)
    {
        NeedWorkflow(ctx);
        var settings = await db.ProcurementSettings.FirstOrDefaultAsync(ct);
        if (settings is null)
        {
            settings = new ProcurementSettings();
            db.ProcurementSettings.Add(settings);
        }

        if (settings.ServiceTypeId == input.TypeId)
        {
            return;
        }

        string? name = null;
        if (input.TypeId is { } typeId)
        {
            var type = await db.ProcurementTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == typeId, ct)
                       ?? throw new FieldValidationException("Тип закупки не найден — обновите страницу.");
            if (!type.IsActive || type.ArchivedAt is not null)
            {
                throw new FieldValidationException($"Тип «{type.Name}» отключён или в архиве.");
            }

            if (!await db.WorkflowDefinitions.AnyAsync(d => d.Id == type.DefinitionId && d.PublishedVersionId != null, ct))
            {
                throw new FieldValidationException($"У типа «{type.Name}» нет опубликованного процесса.");
            }

            name = type.Name;
        }

        var before = settings.ServiceTypeId;
        settings.ServiceTypeId = input.TypeId;
        Journal(ServiceTypeEntity, null, "changed", "Запчасти сервисных заявок", new ProcurementServiceTypeInput(before), new ProcurementServiceTypeInput(input.TypeId),
            ctx.UserId, name is null ? "прежним путём, без процесса" : $"тип «{name}»");
        await db.SaveChangesAsync(ct);
    }
}
