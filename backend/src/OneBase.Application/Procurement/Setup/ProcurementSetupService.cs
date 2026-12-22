using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Application.Workflow;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Setup;

/// <summary>
/// «Настройки → Закупки» (сервер): типы закупок и их процессы с версиями, условия оплаты, правила согласования, условия клиентов и
/// поставщиков, виды документов, производственный календарь, правила автоматизации и уведомлений, журнал изменений с восстановлением.
/// Каждое изменение — в журнале настроек (до и после), правка устаревшей версии записи — 409. Права — ProcurementSetupContext; запущенные
/// закупки настройки не меняют: они закреплены за версией процесса и снимком условий.
/// </summary>
public sealed partial class ProcurementSetupService(IAppDbContext db, WorkflowDefinitionService workflows)
{
    private const string Module = ProcurementWorkflowCatalog.Module;
    private static readonly JsonSerializerOptions Json = WorkflowGraph.Json;

    // Сущности журнала.
    public const string TypeEntity = "type";
    public const string TermEntity = "term";
    public const string ApprovalEntity = "approval_rule";
    public const string RuleEntity = "rule";
    public const string NotificationEntity = "notification_rule";
    public const string DocumentEntity = "document_type";
    public const string ClientEntity = "client_terms";
    public const string SupplierEntity = "supplier_terms";
    public const string HolidayEntity = "holiday";
    public const string ServiceTypeEntity = "service_type";

    public static ProcurementSetupContext Context(Guid userId, IEnumerable<string> permissions) => new(userId, permissions.ToHashSet());

    private static void Need(bool allowed, string what)
    {
        if (!allowed)
        {
            throw new FieldForbiddenException($"Нет права «{what}».");
        }
    }

    private static void NeedRead(ProcurementSetupContext ctx) => Need(ctx.Reads, "Настройки закупок");

    private static void NeedWorkflow(ProcurementSetupContext ctx) => Need(ctx.Workflow, "Процессы закупок");

    private static void NeedTerms(ProcurementSetupContext ctx) => Need(ctx.Terms, "Условия оплаты закупок");

    private static void NeedSettings(ProcurementSetupContext ctx) => Need(ctx.Settings, "Настройки снабжения");

    private static void Fail(string? error)
    {
        if (error is not null)
        {
            throw new FieldValidationException(error);
        }
    }

    /// <summary>Версия строки, которую видел пользователь, должна совпасть с текущей.</summary>
    private static void Seen(uint? seen, uint current)
    {
        if (seen is null)
        {
            throw new FieldValidationException("Нет версии записи — обновите страницу.");
        }

        if (seen != current)
        {
            throw new FieldConflictException("Запись уже изменили одновременно с вами — обновите страницу.");
        }
    }

    /// <summary>Для записей без версии строки: время последнего изменения, которое видел пользователь (запас — 1 мс на округление).</summary>
    private static void SeenAt(DateTimeOffset? seen, DateTimeOffset? current)
    {
        if (current is not null && (seen is null || current > seen.Value.AddMilliseconds(1)))
        {
            throw new FieldConflictException("Запись уже изменили одновременно с вами — обновите страницу.");
        }
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private void Journal(string entity, Guid? id, string action, string? title, object? before, object? after, Guid actor, string? comment = null) =>
        WorkflowJournal.Add(db, Module, entity, id, action, title, before, after, actor, comment);

    private static T Read<T>(string? json, T fallback)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Json) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static string Write<T>(T value) => JsonSerializer.Serialize(value, Json);

    /// <summary>Контекст проверки схем и правил: каталог закупок, активные сотрудники, роли, права, активные виды документов.</summary>
    public async Task<WorkflowCheckContext> CheckContextAsync(CancellationToken ct)
    {
        var docs = (await db.ProcurementDocumentTypes.Where(d => d.IsActive).Select(d => d.Code).ToListAsync(ct)).ToHashSet();
        return await workflows.CheckContextAsync(ProcurementWorkflowCatalog.Catalog, docs, ct);
    }

    public async Task<ProcurementSetupCatalog> CatalogAsync(ProcurementSetupContext ctx, CancellationToken ct)
    {
        NeedRead(ctx);
        var roles = await db.Roles.OrderBy(r => r.Name).Select(r => new SetupOption(r.Id.ToString(), r.Name)).ToListAsync(ct);
        var users = await db.Users.Where(u => u.IsActive).OrderBy(u => u.FullName).Select(u => new SetupOption(u.Id.ToString(), u.FullName)).ToListAsync(ct);
        var departments = await db.Departments.OrderBy(d => d.Name).Select(d => new SetupOption(d.Id.ToString(), d.Name)).ToListAsync(ct);
        var docs = await db.ProcurementDocumentTypes.Where(d => d.IsActive).OrderBy(d => d.SortOrder).ThenBy(d => d.Name)
            .Select(d => new SetupOption(d.Code, d.Name)).ToListAsync(ct);
        var types = await db.ProcurementTypes.Where(t => t.ArchivedAt == null).OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new SetupOption(t.Id.ToString(), t.Name)).ToListAsync(ct);
        var terms = await db.ProcurementPaymentTerms.Where(t => t.IsActive).OrderBy(t => t.Party).ThenBy(t => t.Name)
            .Select(t => new SetupOption(t.Id.ToString(), t.Name)).ToListAsync(ct);
        var permissions = Permissions.All.Select(p => new SetupOption(p, RoleRules.Label(p))).ToList();
        var byType = new[]
        {
            WorkflowFieldTypes.Number, WorkflowFieldTypes.Money, WorkflowFieldTypes.Bool, WorkflowFieldTypes.Enum, WorkflowFieldTypes.Ref,
            WorkflowFieldTypes.Date, WorkflowFieldTypes.Text, WorkflowFieldTypes.User,
        }.ToDictionary(t => t, WorkflowConditions.OperatorsFor);
        return new ProcurementSetupCatalog(
            ProcurementWorkflowCatalog.Catalog,
            WorkflowNodeKinds.All,
            WorkflowEdgeKinds.All.Select(k => new SetupOption(k, WorkflowEdgeKinds.Title(k))).ToList(),
            [
                new(WorkflowAssigneeKinds.User, "Сотрудник"),
                new(WorkflowAssigneeKinds.Role, "Роль"),
                new(WorkflowAssigneeKinds.DepartmentHead, "Руководитель отдела заявки"),
                new(WorkflowAssigneeKinds.Permission, "Все, у кого есть право"),
                new(WorkflowAssigneeKinds.Field, "Сотрудник из заявки"),
                new(WorkflowAssigneeKinds.Slot, "Место из настроек снабжения"),
                new(WorkflowAssigneeKinds.Initiator, "Автор заявки"),
            ],
            WorkflowConditions.Operators,
            byType,
            ProcurementSetupRules.RequiredFields,
            ProcurementSetupRules.BaseKinds,
            ProcurementSetupRules.PaymentBases,
            docs,
            roles,
            users,
            departments,
            permissions,
            types,
            terms,
            ctx.Workflow,
            ctx.Terms,
            ctx.Settings);
    }

    /// <summary>Проверка схемы без сохранения (кнопка «Проверить» конструктора).</summary>
    public async Task<List<WorkflowProblem>> ValidateAsync(ProcurementSetupContext ctx, JsonElement graph, CancellationToken ct)
    {
        NeedRead(ctx);
        return WorkflowDefinitionService.Validate(graph, await CheckContextAsync(ct));
    }

    // ---------- Журнал настроек ----------

    private static readonly HashSet<string> Updatable =
        [TypeEntity, TermEntity, ApprovalEntity, RuleEntity, NotificationEntity, DocumentEntity, ClientEntity, SupplierEntity, HolidayEntity];

    private static readonly HashSet<string> Recreatable = [TermEntity, ApprovalEntity, RuleEntity, NotificationEntity, ClientEntity, HolidayEntity];

    private static readonly HashSet<string> Archivable = [TypeEntity, TermEntity];

    /// <summary>
    /// Можно восстановить: правку и прошлое восстановление (вернуть «до»), удаление условий, правил, уведомлений и дней календаря (создать
    /// заново), перевод типа или условий в архив и обратно. Процессы откатываются своей кнопкой — версией.
    /// </summary>
    public static bool CanRestore(string entity, string action, bool hasBefore) => action switch
    {
        "updated" or "restored" => hasBefore && Updatable.Contains(entity),
        "deleted" => hasBefore && Recreatable.Contains(entity),
        "archived" or "unarchived" => Archivable.Contains(entity),
        _ => false,
    };

    public async Task<PageResult<WorkflowSettingChangeRow>> JournalAsync(ProcurementSetupContext ctx, string? entity, Guid? entityId, int page, int pageSize,
        CancellationToken ct)
    {
        NeedRead(ctx);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.WorkflowSettingChanges.AsNoTracking().Where(c => c.Module == Module);
        if (!string.IsNullOrWhiteSpace(entity))
        {
            query = query.Where(c => c.Entity == entity);
        }

        if (entityId is { } eid)
        {
            query = query.Where(c => c.EntityId == eid);
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(c => c.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var actors = rows.Select(r => r.ActorId).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.Where(u => actors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new PageResult<WorkflowSettingChangeRow>(rows.Select(r => new WorkflowSettingChangeRow(r.Id, r.Entity, r.EntityId, r.Action, r.Title,
            r.ActorId is { } a ? names.GetValueOrDefault(a) : null, r.At, r.Comment, CanRestore(r.Entity, r.Action, r.Before is not null),
            Element(r.Before), Element(r.After))).ToList(), total, page, pageSize);
    }

    /// <summary>Восстановить состояние из записи журнала. Проверяются те же правила и права, что и при обычной правке.</summary>
    public async Task RestoreAsync(ProcurementSetupContext ctx, long changeId, CancellationToken ct)
    {
        var change = await db.WorkflowSettingChanges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == changeId && c.Module == Module, ct)
            ?? throw new FieldNotFoundException("Запись журнала не найдена.");
        if (!CanRestore(change.Entity, change.Action, change.Before is not null))
        {
            throw new FieldValidationException("Это изменение не восстанавливается.");
        }

        var id = change.EntityId;
        const string comment = "Восстановлено из журнала";
        switch (change.Entity, change.Action)
        {
            case (TypeEntity, "archived" or "unarchived"):
                NeedWorkflow(ctx);
                await ArchiveTypeCoreAsync(ctx.UserId, id!.Value, change.Action == "unarchived", ct);
                break;
            case (TermEntity, "archived" or "unarchived"):
                NeedTerms(ctx);
                await ArchiveTermCoreAsync(ctx.UserId, id!.Value, change.Action == "unarchived", ct);
                break;
            case (TypeEntity, _):
                NeedWorkflow(ctx);
                await UpdateTypeCoreAsync(ctx.UserId, id!.Value, Restored<ProcurementTypeInput>(change), "restored", false, ct);
                break;
            case (TermEntity, "deleted"):
                NeedTerms(ctx);
                await CreateTermCoreAsync(ctx.UserId, Restored<ProcurementTermInput>(change), comment, ct);
                break;
            case (TermEntity, _):
                NeedTerms(ctx);
                await UpdateTermCoreAsync(ctx.UserId, id!.Value, Restored<ProcurementTermInput>(change), "restored", false, ct);
                break;
            case (ApprovalEntity, "deleted"):
                NeedWorkflow(ctx);
                await CreateApprovalRuleCoreAsync(ctx.UserId, Restored<ProcurementApprovalRuleInput>(change), comment, ct);
                break;
            case (ApprovalEntity, _):
                NeedWorkflow(ctx);
                await UpdateApprovalRuleCoreAsync(ctx.UserId, id!.Value, Restored<ProcurementApprovalRuleInput>(change), "restored", false, ct);
                break;
            case (RuleEntity, "deleted"):
                NeedWorkflow(ctx);
                await CreateRuleCoreAsync(ctx.UserId, Restored<WorkflowRuleInput>(change), comment, ct);
                break;
            case (RuleEntity, _):
                NeedWorkflow(ctx);
                await UpdateRuleCoreAsync(ctx.UserId, id!.Value, Restored<WorkflowRuleInput>(change), "restored", false, ct);
                break;
            case (NotificationEntity, "deleted"):
                NeedWorkflow(ctx);
                await CreateNotificationCoreAsync(ctx.UserId, Restored<WorkflowNotificationRuleInput>(change), comment, ct);
                break;
            case (NotificationEntity, _):
                NeedWorkflow(ctx);
                await UpdateNotificationCoreAsync(ctx.UserId, id!.Value, Restored<WorkflowNotificationRuleInput>(change), "restored", false, ct);
                break;
            case (DocumentEntity, _):
                NeedSettings(ctx);
                await UpdateDocumentTypeCoreAsync(ctx.UserId, id!.Value, Restored<ProcurementDocumentTypeInput>(change), "restored", false, ct);
                break;
            case (ClientEntity, _):
                NeedTerms(ctx);
                await SaveClientTermsCoreAsync(ctx.UserId, id!.Value, Restored<ProcurementClientTermsInput>(change), "restored", false, ct);
                break;
            case (SupplierEntity, _):
                NeedTerms(ctx);
                await SaveSupplierTermsCoreAsync(ctx.UserId, id!.Value, Restored<ProcurementSupplierTermsInput>(change), "restored", false, ct);
                break;
            case (HolidayEntity, _):
                NeedSettings(ctx);
                var holiday = Restored<WorkflowHolidayRow>(change);
                await SaveHolidayCoreAsync(ctx.UserId, holiday.Date, new WorkflowHolidayInput(holiday.Name), "restored", ct);
                break;
            default:
                throw new FieldValidationException("Это изменение не восстанавливается.");
        }
    }

    private static T Restored<T>(WorkflowSettingChange change) where T : class =>
        Read<T?>(change.Before, null) ?? throw new FieldValidationException("Снимок в журнале не читается — восстановить нельзя.");

    private static JsonElement? Element(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
