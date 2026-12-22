using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement.Setup;
using OneBase.Application.Security;
using OneBase.Application.Workflow;
using OneBase.Domain.Procurement;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Procurement.Process;

/// <summary>Процесс заявки для карточки: заявка, тип, ход процесса (null — не запущен), можно ли запустить, каких обязательных полей не хватает.</summary>
public sealed record ProcurementProcessView(
    Guid RequestId,
    string Number,
    string Title,
    ProcurementRequestStatus Status,
    string StatusLabel,
    Guid? TypeId,
    string? TypeName,
    bool CanStart,
    IReadOnlyList<string> MissingFields,
    WorkflowInstanceView? Process);

/// <summary>Поставщик заявки по типу (на этапе условий сделки): null — снять.</summary>
public sealed record ProcurementProcessSupplierInput(Guid? SupplierId, uint? Version = null);

/// <summary>
/// Заявки по типам закупки и их процессы. Создание — как обычной заявки, но с типом (склад решает процесс); запуск — проверка обязательных
/// полей типа, закрепление условий оплаты и версии процесса, проход до первого ожидания. Дальше — этапы: выполнить, ответить, согласовать,
/// отказать, вернуть, пропустить, сменить исполнителя, отменить. Кто назначает исполнителей — право «Назначать ответственных»
/// (procurement.assign). Каждое действие — одной записью (вместе со складом и статусом заявки); одновременное — 409.
/// </summary>
public sealed partial class ProcurementProcessService(IAppDbContext db, ProcurementRequestService requests, WorkflowEngine engine, ProcurementStockLedger ledger)
    : IServiceSupplyProcess
{
    private const string Subject = ProcurementWorkflowCatalog.Subject;
    private const string Module = ProcurementWorkflowCatalog.Module;

    private static readonly ProcurementRequestStatus[] ApprovedStatuses =
        [ProcurementRequestStatus.Approved, ProcurementRequestStatus.PartiallyFulfilled, ProcurementRequestStatus.Fulfilled];

    private static WorkflowActor Actor(ProcurementContext ctx) => new(ctx.UserId, ctx.Permissions.Contains(Permissions.ProcurementAssign));

    // ---------- Создание и запуск ----------

    /// <summary>Создать заявку по типу (черновик); Submit — сразу запустить процесс (не прошла проверка — черновик остаётся).</summary>
    public async Task<Guid> CreateAsync(ProcurementContext ctx, ProcurementRequestInput input, CancellationToken ct)
    {
        if (input.TypeId is null)
        {
            throw new FieldValidationException("Выберите тип закупки.");
        }

        var id = await requests.CreateAsync(ctx, input with { Submit = false }, ct);
        if (input.Submit)
        {
            db.ChangeTracker.Clear();
            await StartAsync(ctx, id, ct);
        }

        return id;
    }

    /// <summary>
    /// Запустить процесс заявки по типу (отправить) — автор черновика: обязательные поля типа, позиции, состав без сырья; условия оплаты и
    /// опубликованная версия процесса закрепляются в заявке. Повтор (уже запущен) — ничего не меняет.
    /// </summary>
    public Task StartAsync(ProcurementContext ctx, Guid requestId, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        var r = await TrackedAsync(ctx, requestId, ct);
        if (await engine.InstanceAsync(Subject, r.Id, ct) is not null)
        {
            return true;
        }

        if (r.InitiatorId != ctx.UserId)
        {
            throw new FieldForbiddenException("Отправить заявку может её автор.");
        }

        if (r.Status != ProcurementRequestStatus.Draft)
        {
            throw new FieldConflictException($"Заявка «{ProcurementRules.Label(r.Status)}» — отправляется только черновик.");
        }

        var type = r.TypeId is { } typeId ? await requests.ActiveTypeAsync(typeId, ct) : throw new FieldConflictException("У заявки нет типа закупки — она идёт прежним маршрутом.");
        var missing = await MissingFieldsAsync(r, type, ct);
        if (missing.Count > 0)
        {
            throw new FieldValidationException($"Заполните обязательные поля типа «{type.Name}»: {string.Join(", ", missing)}.");
        }

        await requests.RequireSendableAsync(r, ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var item in r.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled))
        {
            item.FromStock = Math.Min(item.Quantity, item.IssuedQty);
        }

        r.SubmittedAt = now;
        r.ApprovalRound++;
        r.TermsSnapshot = (await ProcurementProcessTerms.BuildAsync(db, r, type, now, ct)).Serialize();
        r.UpdatedAt = now;
        ProcurementRequestService.RefreshByProcess(r);
        requests.LogProcess(r, ctx.UserId, "submitted", ProcurementRequestStatus.Draft, null, $"Заявка отправлена: процесс типа «{type.Name}»");
        await engine.StartAsync(Subject, r.Id, type.DefinitionId, Actor(ctx), ct);
        await db.SaveChangesAsync(ct);
        return true;
    });

    // ---------- Запчасти сервисных заявок ----------

    /// <summary>
    /// Запустить процесс типа по новой заявке снабжения из сервиса (ещё не сохранённой — сохраняет сервис одной записью): закрепляются
    /// условия и версия процесса, процесс проходит склад (проверка и резерв) и дальше до первого ожидания. Автор — сотрудник сервиса.
    /// </summary>
    async Task IServiceSupplyProcess.StartAsync(ProcurementRequest r, Guid actorId, CancellationToken ct)
    {
        var type = r.TypeId is { } typeId ? await requests.ActiveTypeAsync(typeId, ct) : throw new InvalidOperationException("У заявки нет типа.");
        var now = DateTimeOffset.UtcNow;
        r.TermsSnapshot = (await ProcurementProcessTerms.BuildAsync(db, r, type, now, ct)).Serialize();
        requests.LogProcess(r, actorId, "submitted", ProcurementRequestStatus.Draft, null, $"Заявка отправлена: процесс типа «{type.Name}»");
        await engine.StartAsync(Subject, r.Id, type.DefinitionId, new WorkflowActor(actorId, false), ct);
    }

    /// <summary>Сервис снял все позиции заявок — их идущие процессы отменяются (резерв уже снят сервисом).</summary>
    async Task IServiceSupplyProcess.CloseAsync(IReadOnlyCollection<Guid> requestIds, Guid actorId, string reason, CancellationToken ct)
    {
        var cancelled = await db.ProcurementRequests.Where(r => requestIds.Contains(r.Id) && r.TypeId != null && r.Status == ProcurementRequestStatus.Cancelled)
            .Select(r => r.Id).ToListAsync(ct);
        var local = db.ProcurementRequests.Local.Where(r => requestIds.Contains(r.Id) && r.TypeId != null && r.Status == ProcurementRequestStatus.Cancelled).Select(r => r.Id).ToList();
        foreach (var id in cancelled.Union(local).ToList())
        {
            if (await engine.InstanceAsync(Subject, id, ct) is { Status: WorkflowInstanceStatus.Running or WorkflowInstanceStatus.Error } instance)
            {
                await engine.CancelAsync(instance.Id, WorkflowActor.System, new WorkflowCancelInput($"Сервис снял все позиции: {reason}", null), ct);
            }
        }
    }

    /// <summary>Каких обязательных полей типа нет (названия).</summary>
    private async Task<List<string>> MissingFieldsAsync(ProcurementRequest r, ProcurementType type, CancellationToken ct)
    {
        List<string> codes;
        try
        {
            codes = JsonSerializer.Deserialize<List<string>>(type.RequiredFields, WorkflowGraph.Json) ?? [];
        }
        catch (JsonException)
        {
            codes = [];
        }

        var active = r.Items.Where(i => i.Status != ProcurementItemStatus.Cancelled).ToList();
        var missing = new List<string>();
        foreach (var code in codes)
        {
            var ok = code switch
            {
                "client" => r.ClientId is not null,
                "equipment" => r.EquipmentId is not null,
                "desired_date" => r.DesiredDate is not null,
                "reason" => !string.IsNullOrWhiteSpace(r.Reason),
                "supplier" => r.SupplierId is not null,
                "estimated_price" => active.Count > 0 && active.All(i => i.EstimatedPrice is > 0),
                "attachment" => await db.ProcurementDocuments.AnyAsync(d => d.OwnerType == ProcurementRules.RequestDoc && d.OwnerId == r.Id, ct),
                _ => true,
            };
            if (!ok)
            {
                missing.Add(ProcurementSetupRules.RequiredFields.FirstOrDefault(f => f.Value == code)?.Title ?? code);
            }
        }

        return missing;
    }

    // ---------- Этапы ----------

    public Task CompleteAsync(ProcurementContext ctx, Guid requestId, Guid stepId, WorkflowCompleteInput input, CancellationToken ct) =>
        RunAsync(ctx, requestId, (instanceId, actor) => engine.CompleteAsync(instanceId, stepId, actor, input, ct), ct);

    public Task DecideAsync(ProcurementContext ctx, Guid requestId, Guid stepId, WorkflowDecisionInput input, CancellationToken ct) =>
        RunAsync(ctx, requestId, (instanceId, actor) => engine.DecideAsync(instanceId, stepId, actor, input, ct), ct);

    public Task ReturnAsync(ProcurementContext ctx, Guid requestId, Guid stepId, WorkflowReturnInput input, CancellationToken ct) =>
        RunAsync(ctx, requestId, (instanceId, actor) => engine.ReturnAsync(instanceId, stepId, actor, input, ct), ct);

    public Task SkipAsync(ProcurementContext ctx, Guid requestId, Guid stepId, WorkflowSkipInput input, CancellationToken ct) =>
        RunAsync(ctx, requestId, (instanceId, actor) => engine.SkipAsync(instanceId, stepId, actor, input, ct), ct);

    public Task AddAssigneeAsync(ProcurementContext ctx, Guid requestId, Guid stepId, WorkflowAddAssigneeInput input, CancellationToken ct) =>
        RunAsync(ctx, requestId, (instanceId, actor) => engine.AddAssigneeAsync(instanceId, stepId, actor, input, ct), ct);

    /// <summary>Сменить исполнителя этапа (право назначать ответственных) или передать свой этап, если передача разрешена в этапе.</summary>
    public Task ReassignAsync(ProcurementContext ctx, Guid requestId, Guid assignmentId, WorkflowReassignInput input, CancellationToken ct) =>
        RunAsync(ctx, requestId, async (instanceId, actor) =>
        {
            if (!await db.WorkflowAssignments.AnyAsync(a => a.Id == assignmentId && a.InstanceId == instanceId, ct))
            {
                throw new FieldNotFoundException("Исполнитель не найден в этой заявке.");
            }

            await engine.ReassignAsync(assignmentId, actor, input, ct);
        }, ct);

    /// <summary>
    /// Отменить процесс заявки: автор — пока заявка не утверждена; тот, кто назначает исполнителей, — в любой момент. Резерв снимается,
    /// невыданное отменяется.
    /// </summary>
    public Task CancelAsync(ProcurementContext ctx, Guid requestId, WorkflowCancelInput input, CancellationToken ct) =>
        RunAsync(ctx, requestId, async (instanceId, actor) =>
        {
            var r = await db.ProcurementRequests.AsNoTracking().Where(x => x.Id == requestId).Select(x => new { x.InitiatorId, x.Status }).FirstAsync(ct);
            if (!CanCancel(ctx, r.InitiatorId, r.Status))
            {
                throw new FieldForbiddenException("Отменить заявку может её автор до утверждения или сотрудник с правом назначать ответственных.");
            }

            await engine.CancelAsync(instanceId, actor, input, ct);
        }, ct);

    public Task ResumeAsync(ProcurementContext ctx, Guid requestId, CancellationToken ct) =>
        RunAsync(ctx, requestId, (instanceId, actor) => engine.ResumeAsync(instanceId, actor, ct), ct);

    /// <summary>Проверить ожидание сейчас (документ приложен, заказ отгружен, оплата пришла) — не дожидаясь фонового обработчика.</summary>
    public Task CheckAsync(ProcurementContext ctx, Guid requestId, CancellationToken ct) =>
        RunAsync(ctx, requestId, (instanceId, actor) => engine.CheckAsync(instanceId, actor, ct), ct);

    /// <summary>Поставщик заявки по типу (этап условий сделки) — снабжение, пока процесс идёт и заявка не утверждена.</summary>
    public Task SetSupplierAsync(ProcurementContext ctx, Guid requestId, ProcurementProcessSupplierInput input, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Поставщика заявки выбирает снабжение.");
        }

        var r = await TrackedAsync(ctx, requestId, ct);
        if (input.Version is { } v && v != r.Version)
        {
            throw new FieldConflictException("Заявку уже изменили — обновите страницу.");
        }

        if (r.TypeId is null || ApprovedStatuses.Contains(r.Status) || r.Status is ProcurementRequestStatus.Rejected or ProcurementRequestStatus.Cancelled)
        {
            throw new FieldConflictException("Поставщика заявки по типу выбирают до утверждения.");
        }

        if (input.SupplierId == r.SupplierId)
        {
            return true;
        }

        string? name = null;
        if (input.SupplierId is { } supplierId)
        {
            name = await db.ProcurementSuppliers.AsNoTracking().Where(s => s.Id == supplierId && s.IsActive).Select(s => s.Name).FirstOrDefaultAsync(ct)
                   ?? throw new FieldValidationException("Поставщик не найден или отключён.");
        }

        r.SupplierId = input.SupplierId;
        r.UpdatedAt = DateTimeOffset.UtcNow;
        requests.LogProcess(r, ctx.UserId, "supplier", null, null, name is null ? "Поставщик заявки снят" : $"Поставщик заявки: «{name}»");
        await db.SaveChangesAsync(ct);
        return true;
    });

    private Task RunAsync(ProcurementContext ctx, Guid requestId, Func<Guid, WorkflowActor, Task> operation, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        var instanceId = await RequireInstanceAsync(ctx, requestId, ct);
        await operation(instanceId, Actor(ctx));
        await db.SaveChangesAsync(ct);
        return true;
    });

    // ---------- Просмотр ----------

    /// <summary>Процесс заявки: видит тот, кто видит заявку, и исполнители её этапов.</summary>
    public async Task<ProcurementProcessView> GetAsync(ProcurementContext ctx, Guid requestId, CancellationToken ct)
    {
        var r = await db.ProcurementRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        var instance = await engine.InstanceAsync(Subject, r.Id, ct);
        await RequireViewAsync(ctx, r, instance, ct);
        var type = r.TypeId is { } typeId ? await db.ProcurementTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == typeId, ct) : null;
        var missing = type is not null && instance is null ? await MissingFieldsAsync(r, type, ct) : [];
        var view = instance is null ? null : await engine.ViewAsync(Subject, r.Id, Actor(ctx), CanCancel(ctx, r.InitiatorId, r.Status), ct);
        return new ProcurementProcessView(r.Id, r.Number, r.Title, r.Status, ProcurementRules.Label(r.Status), r.TypeId, type?.Name,
            type is not null && instance is null && r.Status == ProcurementRequestStatus.Draft && r.InitiatorId == ctx.UserId, missing, view);
    }

    /// <summary>«Мои этапы» в закупках.</summary>
    public async Task<List<WorkflowMyStep>> MyStepsAsync(ProcurementContext ctx, CancellationToken ct)
    {
        RequireOpen(ctx);
        return await engine.MyStepsAsync(Module, ctx.UserId, ct);
    }

    /// <summary>Работа отключённых сотрудников и этапы без исполнителя — для того, кто назначает исполнителей.</summary>
    public async Task<(List<WorkflowInactiveWork> Inactive, List<WorkflowUnassignedStep> Unassigned)> AssignmentProblemsAsync(ProcurementContext ctx, CancellationToken ct)
    {
        RequireAssign(ctx);
        return (await engine.InactiveWorkAsync(Module, ct), await engine.UnassignedAsync(Module, ct));
    }

    /// <summary>Передать всю работу сотрудника (обычно отключённого) другому; возвращает, сколько этапов передано.</summary>
    public Task<int> ReassignUserAsync(ProcurementContext ctx, WorkflowReassignUserInput input, CancellationToken ct) => ledger.RetryAsync(async () =>
    {
        RequireAssign(ctx);
        var count = await engine.ReassignUserAsync(Module, Actor(ctx), input, ct);
        await db.SaveChangesAsync(ct);
        return count;
    });

    // ---------- Права ----------

    private static bool CanCancel(ProcurementContext ctx, Guid initiatorId, ProcurementRequestStatus status) =>
        ctx.Permissions.Contains(Permissions.ProcurementAssign) || (initiatorId == ctx.UserId && !ApprovedStatuses.Contains(status));

    private static void RequireOpen(ProcurementContext ctx)
    {
        if (!ctx.CanOpen)
        {
            throw new FieldForbiddenException("Раздел «Заявки» вам недоступен — нужно право «Заявки».");
        }
    }

    private static void RequireAssign(ProcurementContext ctx)
    {
        if (!ctx.Permissions.Contains(Permissions.ProcurementAssign))
        {
            throw new FieldForbiddenException("Нужно право «Назначать ответственных» в закупках.");
        }
    }

    /// <summary>Видит заявку по правилам заявок или назначен на её этап (в том числе раньше).</summary>
    private async Task RequireViewAsync(ProcurementContext ctx, ProcurementRequest r, WorkflowInstance? instance, CancellationToken ct)
    {
        if (ProcurementRules.CanView(ctx, r))
        {
            return;
        }

        if (instance is not null && await db.WorkflowAssignments.AnyAsync(a => a.InstanceId == instance.Id && a.UserId == ctx.UserId, ct))
        {
            return;
        }

        throw new FieldForbiddenException("Эту заявку видят её автор, руководитель отдела, снабжение и исполнители её этапов.");
    }

    private async Task<Guid> RequireInstanceAsync(ProcurementContext ctx, Guid requestId, CancellationToken ct)
    {
        var r = await db.ProcurementRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new FieldNotFoundException("Заявка не найдена.");
        var instance = await engine.InstanceAsync(Subject, r.Id, ct) ?? throw new FieldConflictException("Процесс заявки не запущен — сначала отправьте заявку.");
        await RequireViewAsync(ctx, r, instance, ct);
        return instance.Id;
    }

    private async Task<ProcurementRequest> TrackedAsync(ProcurementContext ctx, Guid requestId, CancellationToken ct)
    {
        RequireOpen(ctx);
        var r = await db.ProcurementRequests.Include(x => x.Items).Include(x => x.Department).FirstOrDefaultAsync(x => x.Id == requestId, ct)
                ?? throw new FieldNotFoundException("Заявка не найдена.");
        if (!ProcurementRules.CanView(ctx, r))
        {
            throw new FieldForbiddenException("Эту заявку видят её автор, руководитель отдела и снабжение.");
        }

        return r;
    }
}
