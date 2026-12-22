using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Work;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Workflow;

/// <summary>
/// Движок процессов. Экземпляр идёт по закреплённой версии схемы: движок входит в узел, выполняет автоматические (развилки, действия,
/// уведомления) сразу и останавливается там, где нужно ждать человека (рабочий этап, проверка, согласование), срок, событие, оплату или
/// документ. Всё — в одной операции: изменения добавляются в контекст, сохраняет вызывающий (одна транзакция с действием пользователя).
/// Одновременная работа — версия строки экземпляра (каждая операция его меняет, второй получит 409). Больше MaxHops переходов подряд без
/// ожидания — ошибка (петля). Что делают действия и откуда поля — знает предмет (IWorkflowSubject).
/// </summary>
public sealed partial class WorkflowEngine(IAppDbContext db, UserNotifier notifier, IEnumerable<IWorkflowSubject> subjects)
{
    public const int MaxHops = 100;

    /// <summary>Опубликованные версии не меняются — их схемы держим разобранными.</summary>
    private static readonly ConcurrentDictionary<Guid, (WorkflowGraph Graph, int Number)> Graphs = new();

    private readonly Dictionary<Guid, string> _names = [];
    private HashSet<DateOnly>? _holidays;

    public IWorkflowSubject SubjectOf(string subject) =>
        subjects.FirstOrDefault(s => s.Subject == subject) ?? throw new InvalidOperationException($"Предмет процесса «{subject}» не подключён.");

    // ---------- Запуск ----------

    /// <summary>
    /// Запустить процесс для предмета: закрепляется опубликованная версия процесса (дальше экземпляр идёт по ней, даже если процесс
    /// изменят), движок проходит от начала до первого ожидания. Повторный запуск — 409.
    /// </summary>
    public async Task<WorkflowInstance> StartAsync(string subject, Guid subjectId, Guid definitionId, WorkflowActor actor, CancellationToken ct)
    {
        var s = SubjectOf(subject);
        if (await db.WorkflowInstances.AnyAsync(i => i.Subject == subject && i.SubjectId == subjectId, ct))
        {
            throw new FieldConflictException("Процесс уже запущен.");
        }

        var definition = await db.WorkflowDefinitions.AsNoTracking().FirstOrDefaultAsync(d => d.Id == definitionId, ct)
                         ?? throw new FieldNotFoundException("Процесс не найден.");
        if (!definition.IsActive || definition.ArchivedAt is not null)
        {
            throw new FieldValidationException($"Процесс «{definition.Name}» отключён.");
        }

        if (definition.PublishedVersionId is not { } versionId)
        {
            throw new FieldValidationException($"У процесса «{definition.Name}» нет опубликованной версии — опубликуйте схему в настройках.");
        }

        var (graph, number) = await GraphAsync(versionId, ct);
        var instance = new WorkflowInstance
        {
            DefinitionId = definition.Id,
            VersionId = versionId,
            Module = s.Module,
            Subject = subject,
            SubjectId = subjectId,
            StartedById = actor.UserId,
        };
        db.WorkflowInstances.Add(instance);
        var run = Attach(new WorkflowRun { Instance = instance, Graph = graph, Subject = s, Actor = actor, Data = [], VersionNumber = number });
        instance.StartedAt = run.Now;
        await s.LoadAsync(run, ct);
        await EventAsync(run, "process.started", null, $"Запущен процесс «{definition.Name}», версия {number}", ct);
        var start = graph.Nodes.First(n => n.Kind == WorkflowNodeKinds.Start);
        await EnterAsync(run, start.Key, ct);
        await FinishAsync(run, ct);
        return instance;
    }

    /// <summary>Схема версии (опубликованной или в архиве — у экземпляров); черновик не исполняется.</summary>
    public async Task<(WorkflowGraph Graph, int Number)> GraphAsync(Guid versionId, CancellationToken ct)
    {
        if (Graphs.TryGetValue(versionId, out var cached))
        {
            return cached;
        }

        var version = await db.WorkflowVersions.AsNoTracking().Where(v => v.Id == versionId).Select(v => new { v.Graph, v.Number, v.Status }).FirstOrDefaultAsync(ct)
                      ?? throw new FieldNotFoundException("Версия процесса не найдена.");
        if (version.Status == WorkflowVersionStatus.Draft)
        {
            throw new FieldConflictException("Черновик процесса не исполняется — опубликуйте его.");
        }

        var (graph, error) = WorkflowGraph.Parse(version.Graph);
        if (graph is null)
        {
            throw new FieldConflictException(error ?? "Схема процесса не читается.");
        }

        var entry = (graph, version.Number);
        Graphs[versionId] = entry;
        return entry;
    }

    /// <summary>Открыть экземпляр для операции: схема закреплённой версии, текущий этап, предмет. version — что видел пользователь (409, если ход уже изменился).</summary>
    private async Task<WorkflowRun> OpenAsync(Guid instanceId, WorkflowActor actor, uint? version, CancellationToken ct)
    {
        var instance = await db.WorkflowInstances.FirstOrDefaultAsync(i => i.Id == instanceId, ct) ?? throw new FieldNotFoundException("Процесс не найден.");
        if (version is { } v && v != instance.Version)
        {
            throw new FieldConflictException("Ход процесса уже изменился — обновите страницу.");
        }

        var s = SubjectOf(instance.Subject);
        var (graph, number) = await GraphAsync(instance.VersionId, ct);
        var run = Attach(new WorkflowRun
        {
            Instance = instance, Graph = graph, Subject = s, Actor = actor, Data = WorkflowRun.ParseData(instance.Data), VersionNumber = number,
        });
        run.Seq = await db.WorkflowSteps.Where(x => x.InstanceId == instanceId).MaxAsync(x => (int?)x.Seq, ct) ?? 0;
        run.Current = await db.WorkflowSteps.Where(x => x.InstanceId == instanceId && x.Status == WorkflowStepStatus.Active)
            .OrderByDescending(x => x.Seq).FirstOrDefaultAsync(ct);
        await s.LoadAsync(run, ct);
        return run;
    }

    private WorkflowRun Attach(WorkflowRun run)
    {
        run.Resolve = async (list, ct) => (await ResolveAsync(run, list, ct)).Select(r => r.UserId).Distinct().ToList();
        return run;
    }

    /// <summary>Конец операции: данные процесса — в экземпляр, ход — в предмет; отметка времени меняет версию строки (одновременная операция получит 409).</summary>
    private async Task FinishAsync(WorkflowRun run, CancellationToken ct)
    {
        run.Instance.UpdatedAt = run.Now;
        run.Save();
        await run.Subject.SyncAsync(run, ct);
    }

    // ---------- Проход по схеме ----------

    /// <summary>Войти в узел и идти дальше, пока узлы не требуют ожидания.</summary>
    private async Task EnterAsync(WorkflowRun run, string key, CancellationToken ct)
    {
        string? next = key;
        while (next is not null && run.Instance.Status == WorkflowInstanceStatus.Running)
        {
            if (++run.Hops > MaxHops)
            {
                throw new FieldConflictException($"Процесс прошёл больше {MaxHops} этапов подряд без ожидания — похоже на петлю. Проверьте схему процесса.");
            }

            var node = run.Graph.Node(next) ?? throw new FieldConflictException($"В схеме процесса нет этапа «{next}» — проверьте схему.");
            var step = new WorkflowStep
            {
                InstanceId = run.Instance.Id,
                Seq = ++run.Seq,
                NodeKey = node.Key,
                Kind = node.Kind,
                Name = Title(node),
                EnteredAt = run.Now,
            };
            db.WorkflowSteps.Add(step);
            run.Current = step;
            if (node.Kind is not (WorkflowNodeKinds.Start or WorkflowNodeKinds.End or WorkflowNodeKinds.Cancel))
            {
                await EventAsync(run, "step.entered", node.Key, $"Этап «{step.Name}»", ct);
            }

            foreach (var action in node.OnEnter ?? [])
            {
                await ActAsync(run, step, action, ct);
            }

            next = await RunNodeAsync(run, node, step, ct);
        }
    }

    /// <summary>Узел: следующий ключ, если узел пройден сразу, иначе null (ждём или процесс закончился).</summary>
    private async Task<string?> RunNodeAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, CancellationToken ct)
    {
        switch (node.Kind)
        {
            case WorkflowNodeKinds.Start:
                return await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct);
            case WorkflowNodeKinds.Condition:
                var yes = await ConditionAsync(run, node.Condition!, ct);
                await EventAsync(run, "condition", node.Key, $"«{step.Name}» — {(yes ? "да" : "нет")}", ct);
                return await PassAsync(run, node, step, yes ? WorkflowEdgeKinds.Yes : WorkflowEdgeKinds.No, ct);
            case WorkflowNodeKinds.Notify:
                await NotifyAsync(run, node.Notify!.Recipients, node.Notify.Title, node.Notify.Body, ct);
                return await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct);
            case WorkflowNodeKinds.Action:
                foreach (var action in node.Actions ?? [])
                {
                    await ActAsync(run, step, action, ct);
                }

                return await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct);
            case WorkflowNodeKinds.End:
                await CloseAsync(run, step, WorkflowStepStatus.Done, null, null, ct);
                run.Instance.Status = WorkflowInstanceStatus.Completed;
                run.Instance.FinishedAt = run.Now;
                await EventAsync(run, "process.completed", node.Key, $"Процесс завершён: «{step.Name}»", ct);
                await NotifyInitiatorAsync(run, $"Завершено: {await TitleAsync(run, ct)}", step.Name, ct);
                return null;
            case WorkflowNodeKinds.Cancel:
                await CloseAsync(run, step, WorkflowStepStatus.Done, null, null, ct);
                run.Instance.Status = WorkflowInstanceStatus.Cancelled;
                run.Instance.FinishedAt = run.Now;
                await EventAsync(run, "process.cancelled", node.Key, $"Процесс завершён отменой: «{step.Name}»", ct);
                return null;
            case WorkflowNodeKinds.Task or WorkflowNodeKinds.Check:
                await DueAsync(run, node, step, ct);
                await AssignAsync(run, node, step, node.Assignees ?? [], 0, ct);
                return null;
            case WorkflowNodeKinds.Document:
                var missing = await run.Subject.MissingDocumentsAsync(run, Codes(node.Documents, requiredOnly: false), ct);
                if (missing.Count == 0)
                {
                    await EventAsync(run, "documents.received", node.Key, $"«{step.Name}»: документы уже есть", ct);
                    return await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct);
                }

                await DueAsync(run, node, step, ct);
                return null;
            case WorkflowNodeKinds.Approval:
                await DueAsync(run, node, step, ct);
                return await BeginApprovalAsync(run, node, step, ct);
            case WorkflowNodeKinds.Wait:
                return await BeginWaitAsync(run, node, step, ct);
            case WorkflowNodeKinds.Payment:
                var payment = await run.Subject.PaymentAsync(run, step, node.Payment!, entering: true, ct);
                await EventAsync(run, "payment", node.Key, $"«{step.Name}»: {payment.Text}", ct);
                if (node.Payment!.Await == "none" || payment.Satisfied)
                {
                    return await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct);
                }

                await DueAsync(run, node, step, ct);
                return null;
            default:
                throw new FieldConflictException($"Неизвестный тип этапа «{node.Kind}» — проверьте схему процесса.");
        }
    }

    /// <summary>Закрыть этап с итогом (действия «после выполнения» — только у выполненного) и вернуть, куда ведёт выход.</summary>
    private async Task<string> PassAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, string outcome, CancellationToken ct,
        WorkflowStepStatus status = WorkflowStepStatus.Done, string? comment = null)
    {
        await CloseAsync(run, step, status, outcome, comment, ct);
        if (status == WorkflowStepStatus.Done)
        {
            foreach (var action in node.OnComplete ?? [])
            {
                await ActAsync(run, step, action, ct);
            }

            // Этап, на который возвращали, выполнен — доработка закончена.
            if (run.Data[WorkflowData.ReturnedTo]?.GetValue<string>() == node.Key)
            {
                run.Data.Remove(WorkflowData.ReturnedTo);
                run.SetFlag(WorkflowData.Returned, false);
            }
        }

        var edge = run.Graph.From(node.Key).FirstOrDefault(e => e.Kind == outcome)
                   ?? throw new FieldConflictException($"У этапа «{step.Name}» нет выхода «{WorkflowEdgeKinds.Title(outcome)}» — проверьте схему процесса.");
        return edge.To;
    }

    /// <summary>
    /// Закрыть этап: исполнители — выполнил тот, кто закрыл (при решении, выполнении), остальные сняты; их задачи в «Задачах» закрываются;
    /// таймеры этапа больше не срабатывают.
    /// </summary>
    private async Task CloseAsync(WorkflowRun run, WorkflowStep step, WorkflowStepStatus status, string? outcome, string? comment, CancellationToken ct)
    {
        step.Status = status;
        step.Outcome = outcome;
        step.FinishedAt = run.Now;
        step.FinishedById = run.Actor.UserId;
        if (comment is not null)
        {
            step.Comment = comment;
        }

        await db.WorkflowAssignments.Where(a => a.StepId == step.Id && a.Status == WorkflowAssignmentStatus.Active).LoadAsync(ct);
        var finisher = status is WorkflowStepStatus.Done or WorkflowStepStatus.Rejected or WorkflowStepStatus.Returned or WorkflowStepStatus.Skipped
            ? run.Actor.UserId
            : null;
        foreach (var a in db.WorkflowAssignments.Local.Where(a => a.StepId == step.Id && a.Status == WorkflowAssignmentStatus.Active).ToList())
        {
            var done = a.UserId == finisher;
            a.Status = done ? WorkflowAssignmentStatus.Done : WorkflowAssignmentStatus.Removed;
            a.ClosedAt = run.Now;
            await CloseTaskAsync(run, a, done, done ? "Этап выполнен" : status == WorkflowStepStatus.Cancelled ? "Процесс отменён" : "Этап закрыт другим исполнителем", ct);
        }

        await db.WorkflowTimers.Where(t => t.StepId == step.Id && t.FiredAt == null).LoadAsync(ct);
        foreach (var timer in db.WorkflowTimers.Local.Where(t => t.StepId == step.Id && t.FiredAt == null))
        {
            timer.FiredAt = run.Now;
        }

        if (run.Current == step)
        {
            run.Current = null;
        }
    }

    // ---------- Условия ----------

    private async Task<bool> ConditionAsync(WorkflowRun run, WorkflowCondition condition, CancellationToken ct)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in Fields(condition).Distinct())
        {
            values[field] = await run.Subject.FieldAsync(run, field, ct);
        }

        return WorkflowConditions.Evaluate(condition, f => values.GetValueOrDefault(f), WorkflowCalendar.Today(run.Now));
    }

    private static IEnumerable<string> Fields(WorkflowCondition c) =>
        c.All is { } all ? all.SelectMany(Fields)
        : c.Any is { } any ? any.SelectMany(Fields)
        : c.Field is { } f ? [f] : [];

    // ---------- Сроки и ожидания ----------

    private async Task<IReadOnlySet<DateOnly>> HolidaysAsync(CancellationToken ct) =>
        _holidays ??= (await db.WorkflowHolidays.AsNoTracking().Select(h => h.Date).ToListAsync(ct)).ToHashSet();

    /// <summary>Срок этапа из настроек узла и таймер просрочки.</summary>
    private async Task DueAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, CancellationToken ct)
    {
        step.DueAt = WorkflowCalendar.Due(run.Now, node.DueDays, node.DueHours, node.BusinessDays, await HolidaysAsync(ct));
        if (step.DueAt is { } due)
        {
            db.WorkflowTimers.Add(new WorkflowTimer { InstanceId = run.Instance.Id, StepId = step.Id, Kind = WorkflowTimerKind.Due, DueAt = due });
        }
    }

    /// <summary>Ожидание: срок от входа — таймер; дата из поля — когда известна; событие — проверяется сразу и затем фоновым обработчиком.</summary>
    private async Task<string?> BeginWaitAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, CancellationToken ct)
    {
        var wait = node.Wait!;
        if (wait.Days is not null || wait.Hours is not null)
        {
            step.WaitUntil = WorkflowCalendar.Due(run.Now, wait.Days, wait.Hours, wait.BusinessDays, await HolidaysAsync(ct));
            if (step.WaitUntil is { } until)
            {
                db.WorkflowTimers.Add(new WorkflowTimer { InstanceId = run.Instance.Id, StepId = step.Id, Kind = WorkflowTimerKind.Wait, DueAt = until });
            }

            return null;
        }

        return await WaitDoneAsync(run, node, step, ct) ? await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct) : null;
    }

    /// <summary>Наступило ли то, чего ждёт узел «Ожидание».</summary>
    private async Task<bool> WaitDoneAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, CancellationToken ct)
    {
        var wait = node.Wait!;
        if (wait.Event is { } e)
        {
            if (!await run.Subject.HappenedAsync(run, e, ct))
            {
                return false;
            }

            await EventAsync(run, "wait.done", node.Key, $"«{step.Name}»: {EventTitle(run, e)}", ct);
            return true;
        }

        if (wait.Field is { } field)
        {
            if (await run.Subject.FieldAsync(run, field, ct) is not DateOnly date)
            {
                return false;
            }

            var day = WorkflowCalendar.AddDays(date, wait.OffsetDays, wait.BusinessDays, await HolidaysAsync(ct));
            var until = WorkflowCalendar.DayStart(day);
            if (step.WaitUntil != until)
            {
                step.WaitUntil = until;
            }

            if (until > run.Now)
            {
                return false;
            }

            await EventAsync(run, "wait.done", node.Key, $"«{step.Name}»: наступила дата {day:dd.MM.yyyy}", ct);
            return true;
        }

        if (step.WaitUntil is { } at && at <= run.Now)
        {
            await EventAsync(run, "wait.done", node.Key, $"«{step.Name}»: срок ожидания истёк", ct);
            return true;
        }

        return false;
    }

    private static string EventTitle(WorkflowRun run, string code) => run.Subject.Catalog.Events.FirstOrDefault(x => x.Code == code)?.Title ?? code;

    /// <summary>
    /// Ожидающий этап (ожидание, оплата, документ): проверить, наступило ли нужное, и если да — идти дальше. true — процесс продвинулся.
    /// </summary>
    private async Task<bool> CheckCurrentAsync(WorkflowRun run, CancellationToken ct)
    {
        if (run.Instance.Status != WorkflowInstanceStatus.Running || run.Current is not { } step || run.Graph.Node(step.NodeKey) is not { } node)
        {
            return false;
        }

        string? next = null;
        switch (node.Kind)
        {
            case WorkflowNodeKinds.Wait when await WaitDoneAsync(run, node, step, ct):
                next = await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct);
                break;
            case WorkflowNodeKinds.Payment:
                var payment = await run.Subject.PaymentAsync(run, step, node.Payment!, entering: false, ct);
                if (payment.Satisfied)
                {
                    await EventAsync(run, "payment.paid", node.Key, $"«{step.Name}»: {payment.Text}", ct);
                    next = await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct);
                }

                break;
            case WorkflowNodeKinds.Document:
                if ((await run.Subject.MissingDocumentsAsync(run, Codes(node.Documents, requiredOnly: false), ct)).Count == 0)
                {
                    await EventAsync(run, "documents.received", node.Key, $"«{step.Name}»: документы получены", ct);
                    next = await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct);
                }

                break;
        }

        if (next is null)
        {
            return false;
        }

        await EnterAsync(run, next, ct);
        return true;
    }

    private static List<string> Codes(IReadOnlyList<WorkflowDocumentRequirement>? docs, bool requiredOnly) =>
        (docs ?? []).Where(d => !requiredOnly || d.Required).Select(d => d.Type).Distinct().ToList();

    // ---------- Согласование ----------

    /// <summary>
    /// Вход в согласование: уровни — по правилам модуля (подходящее правило) или из этапа; закрепляются в этапе. Прежнее согласование не
    /// считается, пока не пройдено это. Ни одно правило не подошло — этап ждёт, пока согласующего назначат вручную.
    /// </summary>
    private async Task<string?> BeginApprovalAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, CancellationToken ct)
    {
        run.SetFlag(WorkflowData.Approved, false);
        List<WorkflowApprovalLevel> levels;
        string? rule = null;
        if (node.Approval!.Source == "levels")
        {
            levels = [.. node.Approval.Levels ?? []];
        }
        else if (await run.Subject.ApprovalPlanAsync(run, ct) is { } plan)
        {
            rule = plan.Rule;
            levels = [.. plan.Levels];
        }
        else
        {
            levels = [];
        }

        step.Data = JsonSerializer.Serialize(new WorkflowApprovalData(rule, levels), WorkflowGraph.Json);
        await EventAsync(run, "approval.waiting", node.Key,
            rule is not null ? $"«{step.Name}»: по правилу «{rule}», уровней: {levels.Count}"
            : levels.Count > 0 ? $"«{step.Name}»: уровней согласования: {levels.Count}"
            : $"«{step.Name}»: ни одно правило согласования не подошло — назначьте согласующего", ct);
        if (levels.Count == 0)
        {
            await UnassignedAsync(run, step, ct);
            return null;
        }

        return await LevelAsync(run, node, step, 0, ct);
    }

    /// <summary>
    /// Уровень согласования с номера index: согласующие уровня получают этап. Автор заявки свою заявку не согласует: если он — единственный
    /// согласующий уровня, уровень пройден; руководителя в отделе нет — уровень «руководитель отдела» пропускается (как в прежнем маршруте).
    /// Никого нет — ждём ручного назначения. Все уровни пройдены — согласовано, возвращает, куда идти дальше.
    /// </summary>
    private async Task<string?> LevelAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, int index, CancellationToken ct)
    {
        var data = WorkflowApprovalData.Of(step);
        var initiator = await run.Subject.InitiatorAsync(run, ct);
        for (var i = index; i < data.Levels.Count; i++)
        {
            step.Level = i;
            var level = data.Levels[i];
            var approvers = (await ResolveAsync(run, level.Approvers, ct)).Select(x => x.UserId).Distinct().ToList();
            if (approvers.Count > 1 && initiator is { } me)
            {
                approvers.Remove(me);
            }

            var label = data.Levels.Count > 1 ? $"«{step.Name}», уровень {i + 1}" : $"«{step.Name}»";
            if (approvers.Count == 1 && approvers[0] == initiator)
            {
                await EventAsync(run, "approval.skipped", node.Key, $"{label}: согласующий — сам автор, уровень пройден", ct);
                continue;
            }

            if (approvers.Count == 0 && level.Approvers.Count > 0 && level.Approvers.All(a => a.Kind == WorkflowAssigneeKinds.DepartmentHead))
            {
                await EventAsync(run, "approval.skipped", node.Key, $"{label}: в отделе нет руководителя — уровень пропущен", ct);
                continue;
            }

            if (approvers.Count == 0)
            {
                await EventAsync(run, "step.unassigned", node.Key, $"{label}: согласующий не найден — назначьте вручную", ct);
                await UnassignedAsync(run, step, ct);
                return null;
            }

            foreach (var user in approvers)
            {
                await AddAssignmentAsync(run, node, step, user, WorkflowAssigneeRoles.Main, i, null, null, ct);
            }

            await EventAsync(run, "step.assigned", node.Key, $"{label}: согласуют {await NamesAsync(approvers, ct)}" + (level.Mode == "all" ? " (все)" : ""), ct);
            return null;
        }

        step.Level = Math.Max(0, data.Levels.Count - 1);
        var next = await ApprovedAsync(run, node, step, ct);
        // Решений по этапу не было (все уровни пропущены) — этап прошёл сам: не от имени того, кто запустил процесс, а с причиной.
        if (!db.WorkflowDecisions.Local.Any(d => d.StepId == step.Id) && !await db.WorkflowDecisions.AnyAsync(d => d.StepId == step.Id, ct))
        {
            step.FinishedById = null;
            step.Comment ??= "Пройден без согласующих: уровни пропущены (нет руководителя отдела или согласующий — сам автор)";
        }

        return next;
    }

    private async Task<string> ApprovedAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, CancellationToken ct)
    {
        run.SetFlag(WorkflowData.Approved, true);
        run.SetFlag(WorkflowData.Rejected, false);
        run.SetFlag(WorkflowData.Returned, false);
        run.Data.Remove(WorkflowData.ReturnedTo);
        await EventAsync(run, "approval.approved", node.Key, $"«{step.Name}»: согласовано", ct);
        return await PassAsync(run, node, step, WorkflowEdgeKinds.Approved, ct);
    }

    // ---------- Исполнители ----------

    private sealed record Resolved(Guid UserId, string Role);

    /// <summary>
    /// Кто стоит за списком исполнителей: только действующие сотрудники; главный не найден или отключён — этап получают резервные (они
    /// становятся главными); соисполнители — отдельно.
    /// </summary>
    private async Task<List<Resolved>> ResolveAsync(WorkflowRun run, IReadOnlyList<WorkflowAssignee> list, CancellationToken ct)
    {
        var main = new List<Guid>();
        var co = new List<Guid>();
        var backup = new List<Guid>();
        foreach (var a in list)
        {
            var ids = await IdsAsync(run, a, ct);
            (a.Role switch { WorkflowAssigneeRoles.Co => co, WorkflowAssigneeRoles.Backup => backup, _ => main }).AddRange(ids);
        }

        var all = main.Concat(co).Concat(backup).Distinct().ToList();
        var active = (await db.Users.AsNoTracking().Where(u => all.Contains(u.Id) && u.IsActive).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        var mains = main.Where(active.Contains).Distinct().ToList();
        if (mains.Count == 0)
        {
            mains = backup.Where(active.Contains).Distinct().ToList();
        }

        var cos = co.Where(id => active.Contains(id) && !mains.Contains(id)).Distinct().ToList();
        return [.. mains.Select(id => new Resolved(id, WorkflowAssigneeRoles.Main)), .. cos.Select(id => new Resolved(id, WorkflowAssigneeRoles.Co))];
    }

    private async Task<IReadOnlyList<Guid>> IdsAsync(WorkflowRun run, WorkflowAssignee a, CancellationToken ct) => a.Kind switch
    {
        WorkflowAssigneeKinds.User => a.UserId is { } id ? [id] : [],
        WorkflowAssigneeKinds.Role => a.RoleId is { } roleId
            ? await db.Users.AsNoTracking().Where(u => u.IsActive && u.Roles.Any(r => r.RoleId == roleId)).Select(u => u.Id).ToListAsync(ct)
            : [],
        WorkflowAssigneeKinds.DepartmentHead => await run.Subject.DepartmentHeadsAsync(run, ct),
        WorkflowAssigneeKinds.Permission => a.Permission is { } p ? await db.ActiveUsersWithAsync(p, ct, withoutAdmin: true) : [],
        WorkflowAssigneeKinds.Field => a.Field is { } f && await run.Subject.FieldAsync(run, f, ct) is Guid user ? [user] : [],
        WorkflowAssigneeKinds.Slot => a.Slot is { } slot ? await run.Subject.SlotAsync(run, slot, ct) : [],
        WorkflowAssigneeKinds.Initiator => await run.Subject.InitiatorAsync(run, ct) is { } initiator ? [initiator] : [],
        _ => [],
    };

    /// <summary>Исполнители рабочего этапа или проверки; никого — этап ждёт ручного назначения.</summary>
    private async Task AssignAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, IReadOnlyList<WorkflowAssignee> assignees, int level, CancellationToken ct)
    {
        var resolved = await ResolveAsync(run, assignees, ct);
        if (resolved.Count == 0)
        {
            await EventAsync(run, "step.unassigned", node.Key, $"«{step.Name}»: исполнитель не найден — назначьте вручную", ct);
            await UnassignedAsync(run, step, ct);
            return;
        }

        foreach (var r in resolved)
        {
            await AddAssignmentAsync(run, node, step, r.UserId, r.Role, level, null, null, ct);
        }

        var mains = resolved.Where(r => r.Role == WorkflowAssigneeRoles.Main).Select(r => r.UserId).ToList();
        var cos = resolved.Where(r => r.Role == WorkflowAssigneeRoles.Co).Select(r => r.UserId).ToList();
        await EventAsync(run, "step.assigned", node.Key,
            $"«{step.Name}»: {await NamesAsync(mains, ct)}" + (cos.Count > 0 ? $"; соисполнители: {await NamesAsync(cos, ct)}" : ""), ct);
    }

    /// <summary>
    /// Назначение сотрудника на этап: для рабочего этапа и проверки — задача в «Задачах» (отдел сотрудника, а без отдела — отдел модуля);
    /// уведомление в OneBase и на устройство (кроме того, кто назначает).
    /// </summary>
    private async Task<WorkflowAssignment> AddAssignmentAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, Guid userId, string role, int level,
        Guid? from, string? comment, CancellationToken ct, Guid? taskId = null)
    {
        var assignment = new WorkflowAssignment
        {
            StepId = step.Id,
            InstanceId = run.Instance.Id,
            UserId = userId,
            Role = role,
            Level = level,
            ReassignedFromId = from,
            AssignedById = run.Actor.UserId,
            AssignedAt = run.Now,
            Comment = comment,
            TaskId = taskId,
        };
        db.WorkflowAssignments.Add(assignment);
        var title = await TitleAsync(run, ct);
        if (node.Kind is WorkflowNodeKinds.Task or WorkflowNodeKinds.Check && taskId is null)
        {
            assignment.TaskId = await CreateTaskAsync(run, userId, $"{step.Name}: {title}", node.Description, step.DueAt, "Создана этапом процесса", ct);
        }

        if (userId != run.Actor.UserId)
        {
            notifier.Notify(userId, run.Subject.ActionKind,
                node.Kind == WorkflowNodeKinds.Approval ? $"Ждёт вашего согласования: {title}" : $"Вам назначен этап «{step.Name}»: {title}",
                node.Kind == WorkflowNodeKinds.Approval ? step.Name : node.Description, run.Subject.Link(run.Instance.SubjectId), run.Now);
        }

        return assignment;
    }

    /// <summary>Этап без исполнителя — сообщить тем, кто назначает исполнителей модуля.</summary>
    private async Task UnassignedAsync(WorkflowRun run, WorkflowStep step, CancellationToken ct)
    {
        var title = await TitleAsync(run, ct);
        foreach (var id in await run.Subject.AssignersAsync(ct))
        {
            notifier.Notify(id, run.Subject.ActionKind, $"Этап без исполнителя: {title}", $"«{step.Name}» — назначьте исполнителя.", run.Subject.Link(run.Instance.SubjectId), run.Now);
        }
    }

    /// <summary>Задача в «Задачах»: отдел сотрудника, а без отдела — отдел модуля; нет и его — задача не создаётся.</summary>
    private async Task<Guid?> CreateTaskAsync(WorkflowRun run, Guid userId, string title, string? description, DateTimeOffset? due, string note, CancellationToken ct)
    {
        var department = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.DepartmentId).FirstOrDefaultAsync(ct)
                         ?? await run.Subject.TaskDepartmentAsync(run, ct);
        if (department is null)
        {
            return null;
        }

        var task = new WorkTask
        {
            DepartmentId = department.Value,
            Title = Trim(title, 300)!,
            Description = description,
            AssigneeId = userId,
            CreatedById = run.Actor.UserId,
            DueDate = due is { } d ? WorkflowCalendar.Today(d) : null,
            Link = run.Subject.Link(run.Instance.SubjectId),
        };
        db.WorkTasks.Add(task);
        db.WorkTaskEvents.Add(new WorkTaskEvent { TaskId = task.Id, ActorId = run.Actor.UserId, Kind = "created", Text = note });
        return task.Id;
    }

    /// <summary>Задача исполнителя: выполнена (done) или отменена; уже закрытая не меняется.</summary>
    private async Task CloseTaskAsync(WorkflowRun run, WorkflowAssignment a, bool done, string note, CancellationToken ct)
    {
        if (a.TaskId is not { } id || await db.WorkTasks.FindAsync([id], ct) is not { } task
            || task.Status is WorkTaskStatus.Done or WorkTaskStatus.Cancelled || task.AssigneeId != a.UserId)
        {
            return;
        }

        task.Status = done ? WorkTaskStatus.Done : WorkTaskStatus.Cancelled;
        task.CompletedAt = done ? run.Now : null;
        task.UpdatedAt = run.Now;
        db.WorkTaskEvents.Add(new WorkTaskEvent { TaskId = task.Id, ActorId = run.Actor.UserId, Kind = "status", Text = note });
    }

    // ---------- Действия и уведомления ----------

    /// <summary>
    /// Действие из каталога. Общие (уведомить, создать задачу, назначить ответственного, уведомить руководителя) выполняет движок, остальные —
    /// предмет. Текст — в журнал процесса.
    /// </summary>
    private async Task ActAsync(WorkflowRun run, WorkflowStep step, WorkflowAction action, CancellationToken ct)
    {
        string? text;
        switch (action.Code)
        {
            case "notify":
                var recipients = Param<List<WorkflowAssignee>>(action, "recipients") ?? [];
                var sent = await NotifyAsync(run, recipients, Param<string>(action, "title") ?? "", Param<string>(action, "body"), ct);
                text = $"Уведомление «{Param<string>(action, "title")}»: {(sent.Count > 0 ? await NamesAsync(sent, ct) : "получателей нет")}";
                break;
            case "create_task":
                var who = await ResolveAsync(run, Param<List<WorkflowAssignee>>(action, "assignees") ?? [], ct);
                var taskTitle = Param<string>(action, "title") ?? "Задача";
                var days = Param<int?>(action, "dueDays");
                var due = days is > 0 ? WorkflowCalendar.Due(run.Now, days, null, false, await HolidaysAsync(ct)) : null;
                var created = new List<Guid>();
                foreach (var r in who)
                {
                    if (await CreateTaskAsync(run, r.UserId, $"{taskTitle}: {await TitleAsync(run, ct)}", null, due, $"Создана процессом, этап «{step.Name}»", ct) is not null)
                    {
                        created.Add(r.UserId);
                        if (r.UserId != run.Actor.UserId)
                        {
                            notifier.Notify(r.UserId, UserNotificationKind.TaskAssigned, $"Вам поставлена задача: {taskTitle}", await TitleAsync(run, ct),
                                run.Subject.Link(run.Instance.SubjectId), run.Now);
                        }
                    }
                }

                text = created.Count > 0 ? $"Создана задача «{taskTitle}»: {await NamesAsync(created, ct)}" : $"Задача «{taskTitle}» не создана: нет исполнителя или отдела";
                break;
            case "assign":
                var responsible = (await ResolveAsync(run, Param<List<WorkflowAssignee>>(action, "assignees") ?? [], ct)).Select(r => r.UserId).ToList();
                run.Data[WorkflowData.Responsible] = new JsonArray([.. responsible.Select(id => (JsonNode)JsonValue.Create(id.ToString())!)]);
                foreach (var id in responsible.Where(id => id != run.Actor.UserId))
                {
                    notifier.Notify(id, run.Subject.ActionKind, $"Вы ответственный: {await TitleAsync(run, ct)}", null, run.Subject.Link(run.Instance.SubjectId), run.Now);
                }

                text = responsible.Count > 0 ? $"Ответственные: {await NamesAsync(responsible, ct)}" : "Ответственный не найден";
                break;
            case "escalate":
                text = await EscalateAsync(run, ct);
                break;
            default:
                text = await run.Subject.ActAsync(run, step, action, ct);
                break;
        }

        if (text is not null)
        {
            await EventAsync(run, "action." + action.Code, step.NodeKey, text, ct);
        }
    }

    /// <summary>Уведомить исполнителей текущей работы (или последнего этапа с исполнителями) и руководителей их отделов.</summary>
    private async Task<string> EscalateAsync(WorkflowRun run, CancellationToken ct)
    {
        var instanceId = run.Instance.Id;
        var users = await db.WorkflowAssignments.AsNoTracking().Where(a => a.InstanceId == instanceId && a.Status == WorkflowAssignmentStatus.Active)
            .Select(a => a.UserId).Distinct().ToListAsync(ct);
        if (users.Count == 0)
        {
            var last = await db.WorkflowAssignments.AsNoTracking().Where(a => a.InstanceId == instanceId).OrderByDescending(a => a.AssignedAt)
                .Select(a => a.StepId).FirstOrDefaultAsync(ct);
            users = await db.WorkflowAssignments.AsNoTracking().Where(a => a.StepId == last).Select(a => a.UserId).Distinct().ToListAsync(ct);
        }

        var departments = await db.Users.AsNoTracking().Where(u => users.Contains(u.Id) && u.DepartmentId != null).Select(u => u.DepartmentId!.Value).Distinct().ToListAsync(ct);
        var heads = await db.WorkDepartmentHeads.AsNoTracking().Where(h => departments.Contains(h.DepartmentId) && h.User!.IsActive).Select(h => h.UserId).ToListAsync(ct);
        var all = users.Concat(heads).Distinct().ToList();
        var title = await TitleAsync(run, ct);
        foreach (var id in all.Where(id => id != run.Actor.UserId))
        {
            notifier.Notify(id, run.Subject.ActionKind, $"Требует внимания: {title}", run.Current?.Name, run.Subject.Link(run.Instance.SubjectId), run.Now);
        }

        return all.Count > 0 ? $"Уведомлены исполнители и руководители: {await NamesAsync(all, ct)}" : "Некого уведомить: исполнителей нет";
    }

    /// <summary>Уведомление получателям (в OneBase и на устройство); возвращает, кому ушло.</summary>
    private async Task<List<Guid>> NotifyAsync(WorkflowRun run, IReadOnlyList<WorkflowAssignee> recipients, string title, string? body, CancellationToken ct)
    {
        var users = (await ResolveAsync(run, recipients, ct)).Select(r => r.UserId).Distinct().ToList();
        var subject = await TitleAsync(run, ct);
        foreach (var id in users)
        {
            notifier.Notify(id, run.Subject.StatusKind, title, string.IsNullOrWhiteSpace(body) ? subject : $"{subject}\n{body}", run.Subject.Link(run.Instance.SubjectId), run.Now);
        }

        return users;
    }

    private async Task NotifyInitiatorAsync(WorkflowRun run, string title, string? body, CancellationToken ct)
    {
        if (await run.Subject.InitiatorAsync(run, ct) is { } id && id != run.Actor.UserId)
        {
            notifier.Notify(id, run.Subject.StatusKind, title, body, run.Subject.Link(run.Instance.SubjectId), run.Now);
        }
    }

    private static T? Param<T>(WorkflowAction action, string name)
    {
        if (action.Params?.TryGetValue(name, out var value) != true || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return default;
        }

        try
        {
            return value.Deserialize<T>(WorkflowGraph.Json);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    // ---------- Журнал и подписи ----------

    private Task EventAsync(WorkflowRun run, string kind, string? node, string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        db.WorkflowEvents.Add(new WorkflowEvent
        {
            InstanceId = run.Instance.Id,
            At = run.Now,
            ActorId = run.Actor.UserId,
            ActorKind = run.Actor.IsSystem ? "system" : "user",
            Kind = kind,
            NodeKey = node,
            Text = Trim(run.Rule is { } rule ? $"Правило «{rule}»: {text}" : text, 2000)!,
            Data = run.Rule is { } name ? new JsonObject { ["rule"] = name }.ToJsonString() : null,
        });
        return Task.CompletedTask;
    }

    private async Task<string> TitleAsync(WorkflowRun run, CancellationToken ct) =>
        run.Title ??= (await run.Subject.TitlesAsync([run.Instance.SubjectId], ct)).GetValueOrDefault(run.Instance.SubjectId) ?? "";

    private async Task<string> NameAsync(Guid id, CancellationToken ct)
    {
        if (!_names.TryGetValue(id, out var name))
        {
            name = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? "сотрудник";
            _names[id] = name;
        }

        return name;
    }

    private async Task<string> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var names = new List<string>();
        foreach (var id in ids.Distinct())
        {
            names.Add(await NameAsync(id, ct));
        }

        return names.Count > 5 ? string.Join(", ", names.Take(5)) + $" и ещё {names.Count - 5}" : string.Join(", ", names);
    }

    public static string Title(WorkflowNode n) =>
        Trim(string.IsNullOrWhiteSpace(n.Name) ? WorkflowNodeKinds.Find(n.Kind)?.Title ?? n.Key : n.Name!, 200)!;

    private static string? Trim(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..(max - 1)] + "…";
}
