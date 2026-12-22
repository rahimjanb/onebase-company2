using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Workflow;

public sealed partial class WorkflowEngine
{
    // ---------- Этап: выполнить, ответить, пропустить, вернуть ----------

    /// <summary>
    /// Выполнить рабочий этап или ответить на проверку — назначенный исполнитель. Нужны обязательные документы этапа. Если этап с
    /// подтверждением, соисполнитель отмечает только свою часть, этап закрывает главный. Документный этап проверяется заново.
    /// </summary>
    public async Task CompleteAsync(Guid instanceId, Guid stepId, WorkflowActor actor, WorkflowCompleteInput input, CancellationToken ct)
    {
        var run = await OpenAsync(instanceId, actor, input.Version, ct);
        var (step, node) = Current(run, stepId);
        var comment = Text(input.Comment, 2000);
        if (node.Kind == WorkflowNodeKinds.Document || (node.Kind is WorkflowNodeKinds.Wait or WorkflowNodeKinds.Payment))
        {
            if (!await CheckCurrentAsync(run, ct))
            {
                var missing = node.Kind == WorkflowNodeKinds.Document
                    ? await run.Subject.MissingDocumentsAsync(run, Codes(node.Documents, requiredOnly: false), ct)
                    : [];
                throw new FieldConflictException(missing.Count > 0
                    ? $"«{step.Name}»: ещё нет документов — {string.Join(", ", missing)}."
                    : $"«{step.Name}» ждёт: {WaitText(run, node)}.");
            }

            await FinishAsync(run, ct);
            return;
        }

        if (node.Kind is not (WorkflowNodeKinds.Task or WorkflowNodeKinds.Check))
        {
            throw new FieldConflictException($"«{step.Name}» — это не рабочий этап: здесь нужно решение согласующего.");
        }

        var mine = await MineAsync(step, actor, ct)
                   ?? throw new FieldForbiddenException($"Этап «{step.Name}» выполняет назначенный исполнитель.");
        if (node.Kind == WorkflowNodeKinds.Check && input.Answer is null)
        {
            throw new FieldValidationException($"Ответьте на вопрос этапа: «{node.Question}» — «Да» или «Нет».");
        }

        var missingDocs = await run.Subject.MissingDocumentsAsync(run, Codes(node.Documents, requiredOnly: true), ct);
        if (missingDocs.Count > 0)
        {
            throw new FieldValidationException($"«{step.Name}»: приложите документы — {string.Join(", ", missingDocs)}.");
        }

        var who = await NameAsync(actor.UserId!.Value, ct);
        if (node.Confirm && mine.Role == WorkflowAssigneeRoles.Co)
        {
            mine.Status = WorkflowAssignmentStatus.Done;
            mine.ClosedAt = run.Now;
            mine.Comment = comment;
            await CloseTaskAsync(run, mine, true, "Своя часть этапа выполнена", ct);
            await EventAsync(run, "step.part_done", node.Key, $"«{step.Name}»: {who} — своя часть выполнена" + Note(comment), ct);
            await FinishAsync(run, ct);
            return;
        }

        var outcome = node.Kind == WorkflowNodeKinds.Check ? input.Answer == true ? WorkflowEdgeKinds.Yes : WorkflowEdgeKinds.No : WorkflowEdgeKinds.Next;
        await EventAsync(run, "step.completed", node.Key,
            node.Kind == WorkflowNodeKinds.Check
                ? $"«{step.Name}»: {who} — {(input.Answer == true ? "да" : "нет")}" + Note(comment)
                : $"«{step.Name}» выполнен — {who}" + Note(comment), ct);
        var next = await PassAsync(run, node, step, outcome, ct, comment: comment);
        await EnterAsync(run, next, ct);
        await FinishAsync(run, ct);
    }

    /// <summary>
    /// Решение согласования — назначенный согласующий текущего уровня. Отклонить и вернуть — с комментарием; вернуть — если у этапа есть выход
    /// «На доработку». «Любой из» — решение одного закрывает уровень, «все» — ждём остальных. Отказ — по выходу «Отклонено».
    /// </summary>
    public async Task DecideAsync(Guid instanceId, Guid stepId, WorkflowActor actor, WorkflowDecisionInput input, CancellationToken ct)
    {
        var run = await OpenAsync(instanceId, actor, input.Version, ct);
        var (step, node) = Current(run, stepId);
        if (node.Kind != WorkflowNodeKinds.Approval)
        {
            throw new FieldConflictException($"«{step.Name}» — это не согласование.");
        }

        var mine = await MineAsync(step, actor, ct, step.Level)
                   ?? throw new FieldForbiddenException($"Решение на этапе «{step.Name}» принимает назначенный согласующий.");
        var comment = Text(input.Comment, 2000);
        if (input.Decision != WorkflowDecisionKind.Approved && comment is null)
        {
            throw new FieldValidationException(input.Decision == WorkflowDecisionKind.Rejected
                ? "Напишите комментарий: почему отказано в согласовании."
                : "Напишите комментарий: что нужно доработать.");
        }

        if (input.Decision == WorkflowDecisionKind.Returned && !run.Graph.From(node.Key).Any(e => e.Kind == WorkflowEdgeKinds.Returned))
        {
            throw new FieldConflictException($"На этапе «{step.Name}» возврат на доработку не настроен.");
        }

        db.WorkflowDecisions.Add(new WorkflowDecision
        {
            InstanceId = run.Instance.Id,
            StepId = step.Id,
            Level = step.Level,
            UserId = actor.UserId!.Value,
            Decision = input.Decision,
            Comment = comment,
            Amount = await run.Subject.AmountAsync(run, ct),
            At = run.Now,
        });
        mine.Status = WorkflowAssignmentStatus.Done;
        mine.ClosedAt = run.Now;
        mine.Comment = comment;
        var who = await NameAsync(actor.UserId.Value, ct);
        var data = WorkflowApprovalData.Of(step);
        var label = data.Levels.Count > 1 ? $"«{step.Name}», уровень {step.Level + 1}" : $"«{step.Name}»";
        string? next;
        switch (input.Decision)
        {
            case WorkflowDecisionKind.Approved:
                run.LastApproverId = actor.UserId;
                await EventAsync(run, "approval.decision", node.Key, $"{label}: согласовано — {who}" + Note(comment), ct);
                var others = db.WorkflowAssignments.Local.Where(a => a.StepId == step.Id && a.Level == step.Level && a.Status == WorkflowAssignmentStatus.Active).ToList();
                if (data.Level(step.Level)?.Mode == "all" && others.Count > 0)
                {
                    await FinishAsync(run, ct);
                    return;
                }

                foreach (var other in others)
                {
                    other.Status = WorkflowAssignmentStatus.Removed;
                    other.ClosedAt = run.Now;
                    other.Comment = "Решение уже принято";
                }

                next = await LevelAsync(run, node, step, step.Level + 1, ct);
                break;
            case WorkflowDecisionKind.Rejected:
                run.Rejected = true;
                run.SetFlag(WorkflowData.Rejected, true);
                run.SetFlag(WorkflowData.Approved, false);
                await EventAsync(run, "approval.rejected", node.Key, $"{label}: отказано — {who}" + Note(comment), ct);
                await NotifyInitiatorAsync(run, $"Отказано в согласовании: {await TitleAsync(run, ct)}", $"{who}: {comment}", ct);
                next = await PassAsync(run, node, step, WorkflowEdgeKinds.Rejected, ct, WorkflowStepStatus.Rejected, comment);
                break;
            default:
                var back = run.Graph.From(node.Key).First(e => e.Kind == WorkflowEdgeKinds.Returned).To;
                run.SetFlag(WorkflowData.Returned, true);
                run.Data[WorkflowData.ReturnedTo] = back;
                await EventAsync(run, "approval.returned", node.Key, $"{label}: возвращено на доработку — {who}" + Note(comment), ct);
                await NotifyInitiatorAsync(run, $"Возвращено на доработку: {await TitleAsync(run, ct)}", $"{who}: {comment}", ct);
                next = await PassAsync(run, node, step, WorkflowEdgeKinds.Returned, ct, WorkflowStepStatus.Returned, comment);
                break;
        }

        if (next is not null)
        {
            await EnterAsync(run, next, ct);
        }

        await FinishAsync(run, ct);
    }

    /// <summary>Вернуть на этап из настройки «куда можно вернуть» — исполнитель (согласующий) текущего этапа, с комментарием.</summary>
    public async Task ReturnAsync(Guid instanceId, Guid stepId, WorkflowActor actor, WorkflowReturnInput input, CancellationToken ct)
    {
        var run = await OpenAsync(instanceId, actor, input.Version, ct);
        var (step, node) = Current(run, stepId);
        if (node.ReturnTo is not { } targets || !targets.Contains(input.Target) || run.Graph.Node(input.Target) is not { } target)
        {
            throw new FieldValidationException($"С этапа «{step.Name}» можно вернуть только на этапы из его настройки.");
        }

        _ = await MineAsync(step, actor, ct, node.Kind == WorkflowNodeKinds.Approval ? step.Level : null)
            ?? throw new FieldForbiddenException($"Вернуть с этапа «{step.Name}» может его исполнитель.");
        var comment = Text(input.Comment, 2000) ?? throw new FieldValidationException("Напишите комментарий: что нужно исправить.");
        run.SetFlag(WorkflowData.Returned, true);
        run.Data[WorkflowData.ReturnedTo] = target.Key;
        await EventAsync(run, "step.returned", node.Key, $"«{step.Name}» возвращён на этап «{Title(target)}» — {await NameAsync(actor.UserId!.Value, ct)}" + Note(comment), ct);
        await CloseAsync(run, step, WorkflowStepStatus.Returned, "return", comment, ct);
        await EnterAsync(run, target.Key, ct);
        await FinishAsync(run, ct);
    }

    /// <summary>Пропустить необязательный этап — исполнитель или тот, кто назначает исполнителей.</summary>
    public async Task SkipAsync(Guid instanceId, Guid stepId, WorkflowActor actor, WorkflowSkipInput input, CancellationToken ct)
    {
        var run = await OpenAsync(instanceId, actor, input.Version, ct);
        var (step, node) = Current(run, stepId);
        if (!node.Optional || WorkflowNodeKinds.Find(node.Kind)?.Exits is not [WorkflowEdgeKinds.Next])
        {
            throw new FieldConflictException($"Этап «{step.Name}» обязательный — его нельзя пропустить.");
        }

        if (!actor.Manages && await MineAsync(step, actor, ct) is null)
        {
            throw new FieldForbiddenException($"Пропустить этап «{step.Name}» может его исполнитель.");
        }

        var comment = Text(input.Comment, 2000);
        await EventAsync(run, "step.skipped", node.Key, $"«{step.Name}» пропущен — {await NameAsync(actor.UserId!.Value, ct)}" + Note(comment), ct);
        var next = await PassAsync(run, node, step, WorkflowEdgeKinds.Next, ct, WorkflowStepStatus.Skipped, comment);
        await EnterAsync(run, next, ct);
        await FinishAsync(run, ct);
    }

    // ---------- Исполнители: сменить, передать, добавить ----------

    /// <summary>
    /// Сменить исполнителя: тот, кто назначает исполнителей (право модуля), или сам исполнитель — передать этап, если в этапе разрешена
    /// передача. Задача в «Задачах» переходит новому исполнителю.
    /// </summary>
    public async Task ReassignAsync(Guid assignmentId, WorkflowActor actor, WorkflowReassignInput input, CancellationToken ct)
    {
        var assignment = await db.WorkflowAssignments.FirstOrDefaultAsync(a => a.Id == assignmentId, ct) ?? throw new FieldNotFoundException("Исполнитель не найден.");
        if (assignment.Status != WorkflowAssignmentStatus.Active)
        {
            throw new FieldConflictException("Исполнитель уже сменился — обновите страницу.");
        }

        var run = await OpenAsync(assignment.InstanceId, actor, null, ct);
        var (step, node) = Current(run, assignment.StepId);
        var delegating = assignment.UserId == actor.UserId && node.CanDelegate;
        if (!actor.Manages && !delegating)
        {
            throw new FieldForbiddenException(assignment.UserId == actor.UserId
                ? $"Передавать этап «{step.Name}» другому сотруднику не разрешено в настройках этапа."
                : "Сменить исполнителя может сотрудник с правом назначать ответственных.");
        }

        await ReplaceAsync(run, node, step, assignment, input.UserId, Text(input.Comment, 1000) ?? (delegating ? "Передал этап" : "Сменён исполнитель"), ct);
        await FinishAsync(run, ct);
    }

    /// <summary>Добавить исполнителя (главного или соисполнителя) или согласующего текущего уровня — тот, кто назначает исполнителей.</summary>
    public async Task AddAssigneeAsync(Guid instanceId, Guid stepId, WorkflowActor actor, WorkflowAddAssigneeInput input, CancellationToken ct)
    {
        if (!actor.Manages)
        {
            throw new FieldForbiddenException("Назначать исполнителей может сотрудник с правом назначать ответственных.");
        }

        var run = await OpenAsync(instanceId, actor, null, ct);
        var (step, node) = Current(run, stepId);
        if (node.Kind is not (WorkflowNodeKinds.Task or WorkflowNodeKinds.Check or WorkflowNodeKinds.Approval))
        {
            throw new FieldConflictException($"На этапе «{step.Name}» нет исполнителей — он ждёт срок, событие, оплату или документ.");
        }

        var role = node.Kind == WorkflowNodeKinds.Approval ? WorkflowAssigneeRoles.Main : input.Role;
        if (role is not (WorkflowAssigneeRoles.Main or WorkflowAssigneeRoles.Co))
        {
            throw new FieldValidationException("Роль исполнителя — главный или соисполнитель.");
        }

        await RequireActiveUserAsync(input.UserId, ct);
        await db.WorkflowAssignments.Where(a => a.StepId == step.Id && a.Status == WorkflowAssignmentStatus.Active).LoadAsync(ct);
        if (db.WorkflowAssignments.Local.Any(a => a.StepId == step.Id && a.Status == WorkflowAssignmentStatus.Active && a.UserId == input.UserId && a.Level == step.Level))
        {
            throw new FieldConflictException("Этот сотрудник уже назначен на этап.");
        }

        await AddAssignmentAsync(run, node, step, input.UserId, role, step.Level, null, null, ct);
        await EventAsync(run, "step.assigned", node.Key,
            $"«{step.Name}»: назначен {await NameAsync(input.UserId, ct)}{(role == WorkflowAssigneeRoles.Co ? " (соисполнитель)" : "")} — {await NameAsync(actor.UserId!.Value, ct)}", ct);
        await FinishAsync(run, ct);
    }

    /// <summary>Передать всю работу сотрудника (обычно отключённого) другому — по всем идущим процессам модуля. Возвращает, сколько этапов передано.</summary>
    public async Task<int> ReassignUserAsync(string module, WorkflowActor actor, WorkflowReassignUserInput input, CancellationToken ct)
    {
        if (!actor.Manages)
        {
            throw new FieldForbiddenException("Передавать работу сотрудника может сотрудник с правом назначать ответственных.");
        }

        if (input.FromUserId == input.ToUserId)
        {
            throw new FieldValidationException("Выберите другого сотрудника.");
        }

        await RequireActiveUserAsync(input.ToUserId, ct);
        var ids = await (from a in db.WorkflowAssignments
                         join i in db.WorkflowInstances on a.InstanceId equals i.Id
                         where a.UserId == input.FromUserId && a.Status == WorkflowAssignmentStatus.Active && i.Module == module
                               && (i.Status == WorkflowInstanceStatus.Running || i.Status == WorkflowInstanceStatus.Error)
                         select a.Id).ToListAsync(ct);
        var count = 0;
        foreach (var id in ids)
        {
            var assignment = await db.WorkflowAssignments.FirstAsync(a => a.Id == id, ct);
            var run = await OpenAsync(assignment.InstanceId, actor, null, ct);
            if (run.Current?.Id != assignment.StepId || run.Graph.Node(run.Current.NodeKey) is not { } node)
            {
                continue;
            }

            await ReplaceAsync(run, node, run.Current, assignment, input.ToUserId, "Работа передана от другого сотрудника", ct);
            await FinishAsync(run, ct);
            count++;
        }

        return count;
    }

    private async Task ReplaceAsync(WorkflowRun run, WorkflowNode node, WorkflowStep step, WorkflowAssignment old, Guid to, string comment, CancellationToken ct)
    {
        if (old.UserId == to)
        {
            throw new FieldValidationException("Этот сотрудник уже исполнитель этапа.");
        }

        await RequireActiveUserAsync(to, ct);
        if (await db.WorkflowAssignments.AnyAsync(a => a.StepId == step.Id && a.Level == old.Level && a.UserId == to && a.Status == WorkflowAssignmentStatus.Active, ct))
        {
            throw new FieldConflictException("Этот сотрудник уже назначен на этап.");
        }

        old.Status = WorkflowAssignmentStatus.Removed;
        old.ClosedAt = run.Now;
        old.Comment = comment;
        Guid? taskId = null;
        if (old.TaskId is { } id && await db.WorkTasks.FindAsync([id], ct) is { } task
            && task.Status is not (OneBase.Domain.Work.WorkTaskStatus.Done or OneBase.Domain.Work.WorkTaskStatus.Cancelled))
        {
            task.AssigneeId = to;
            task.UpdatedAt = run.Now;
            db.WorkTaskEvents.Add(new OneBase.Domain.Work.WorkTaskEvent { TaskId = task.Id, ActorId = run.Actor.UserId, Kind = "assigned", Text = "Сменился исполнитель этапа" });
            taskId = task.Id;
        }

        await AddAssignmentAsync(run, node, step, to, old.Role, old.Level, old.UserId, comment, ct, taskId);
        await EventAsync(run, "step.reassigned", node.Key,
            $"«{step.Name}»: {await NameAsync(old.UserId, ct)} → {await NameAsync(to, ct)}" + (run.Actor.UserId is { } by ? $" — {await NameAsync(by, ct)}" : "") + Note(comment), ct);
    }

    private async Task RequireActiveUserAsync(Guid userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive, ct))
        {
            throw new FieldValidationException("Выберите действующего сотрудника.");
        }
    }

    // ---------- Процесс: отменить, продолжить, проверить ----------

    /// <summary>Отменить процесс (кто может — решает модуль): текущий этап закрывается, исполнители снимаются, предмет узнаёт об отмене.</summary>
    public async Task CancelAsync(Guid instanceId, WorkflowActor actor, WorkflowCancelInput input, CancellationToken ct)
    {
        var run = await OpenAsync(instanceId, actor, input.Version, ct);
        if (run.Instance.Status is not (WorkflowInstanceStatus.Running or WorkflowInstanceStatus.Error))
        {
            throw new FieldConflictException("Процесс уже завершён.");
        }

        var comment = Text(input.Comment, 2000);
        if (run.Current is { } step)
        {
            await CloseAsync(run, step, WorkflowStepStatus.Cancelled, "cancel", comment, ct);
        }

        run.Instance.Status = WorkflowInstanceStatus.Cancelled;
        run.Instance.FinishedAt = run.Now;
        run.Instance.Error = null;
        await EventAsync(run, "process.cancelled", null, $"Процесс отменён — {(actor.UserId is { } id ? await NameAsync(id, ct) : "система")}" + Note(comment), ct);
        await FinishAsync(run, ct);
    }

    /// <summary>Продолжить процесс, остановленный ошибкой (после исправления причины), — тот, кто назначает исполнителей.</summary>
    public async Task ResumeAsync(Guid instanceId, WorkflowActor actor, CancellationToken ct)
    {
        if (!actor.Manages)
        {
            throw new FieldForbiddenException("Продолжить процесс может сотрудник с правом назначать ответственных.");
        }

        var run = await OpenAsync(instanceId, actor, null, ct);
        if (run.Instance.Status != WorkflowInstanceStatus.Error)
        {
            throw new FieldConflictException("Процесс не остановлен ошибкой.");
        }

        run.Instance.Status = WorkflowInstanceStatus.Running;
        run.Instance.Error = null;
        await EventAsync(run, "process.resumed", run.Current?.NodeKey, $"Процесс продолжен — {await NameAsync(actor.UserId!.Value, ct)}", ct);
        await CheckCurrentAsync(run, ct);
        await FinishAsync(run, ct);
    }

    /// <summary>Проверить ожидание процесса сейчас (документ приложили, оплата пришла, заказ отгружен); true — процесс продвинулся.</summary>
    public async Task<bool> CheckAsync(Guid instanceId, WorkflowActor actor, CancellationToken ct)
    {
        var run = await OpenAsync(instanceId, actor, null, ct);
        if (!await CheckCurrentAsync(run, ct))
        {
            return false;
        }

        await FinishAsync(run, ct);
        return true;
    }

    // ---------- Фоновый обработчик ----------

    /// <summary>
    /// Проход фонового обработчика: сработавшие таймеры (просрочка этапа — событие и уведомление исполнителям; ожидание по времени — дальше)
    /// и проверка ожиданий (события, даты, оплаты, документы). Каждый процесс — своей записью: одновременное изменение пользователем — пропуск
    /// до следующего прохода; ошибка в процессе (действие не выполнилось, схема) — процесс останавливается с текстом ошибки.
    /// </summary>
    public async Task<WorkflowTickResult> TickAsync(CancellationToken ct)
    {
        int timers = 0, checkedCount = 0, advanced = 0, failed = 0;
        var now = DateTimeOffset.UtcNow;
        var due = await db.WorkflowTimers.AsNoTracking().Where(t => t.FiredAt == null && t.DueAt <= now).OrderBy(t => t.DueAt).Take(200)
            .Select(t => new { t.Id, t.InstanceId }).ToListAsync(ct);
        foreach (var timer in due)
        {
            var ok = await SafelyAsync(timer.InstanceId, async () =>
            {
                await FireAsync(timer.Id, ct);
                await db.SaveChangesAsync(ct);
            }, ct);
            timers += ok ? 1 : 0;
            failed += ok ? 0 : 1;
        }

        var waiting = await (from s in db.WorkflowSteps
                             join i in db.WorkflowInstances on s.InstanceId equals i.Id
                             where s.Status == WorkflowStepStatus.Active && i.Status == WorkflowInstanceStatus.Running
                                   && (s.Kind == WorkflowNodeKinds.Wait || s.Kind == WorkflowNodeKinds.Payment || s.Kind == WorkflowNodeKinds.Document)
                             select i.Id).Distinct().Take(500).ToListAsync(ct);
        foreach (var id in waiting)
        {
            checkedCount++;
            var moved = false;
            var ok = await SafelyAsync(id, async () =>
            {
                moved = await CheckAsync(id, WorkflowActor.System, ct);
                // Не продвинулось — сохраняем всё равно: предмет мог досоздать график платежей и т. п.
                await db.SaveChangesAsync(ct);
            }, ct);
            advanced += moved ? 1 : 0;
            failed += ok ? 0 : 1;
        }

        return new WorkflowTickResult(timers, checkedCount, advanced, failed);
    }

    private async Task FireAsync(Guid timerId, CancellationToken ct)
    {
        var timer = await db.WorkflowTimers.FirstAsync(t => t.Id == timerId, ct);
        if (timer.FiredAt is not null)
        {
            return;
        }

        timer.FiredAt = DateTimeOffset.UtcNow;
        var run = await OpenAsync(timer.InstanceId, WorkflowActor.System, null, ct);
        if (run.Instance.Status != WorkflowInstanceStatus.Running || run.Current?.Id != timer.StepId)
        {
            return;
        }

        var step = run.Current;
        if (timer.Kind == WorkflowTimerKind.Due)
        {
            await EventAsync(run, "step.overdue", step.NodeKey, $"Этап «{step.Name}» просрочен", ct);
            var title = await TitleAsync(run, ct);
            var users = await db.WorkflowAssignments.AsNoTracking().Where(a => a.StepId == step.Id && a.Status == WorkflowAssignmentStatus.Active)
                .Select(a => a.UserId).Distinct().ToListAsync(ct);
            foreach (var user in users)
            {
                notifier.Notify(user, run.Subject.ActionKind, $"Просрочен этап «{step.Name}»: {title}", null, run.Subject.Link(run.Instance.SubjectId), run.Now);
            }
        }
        else
        {
            await CheckCurrentAsync(run, ct);
        }

        await FinishAsync(run, ct);
    }

    /// <summary>Операция фонового обработчика над одним процессом; ошибка процесса — статус «ошибка» с текстом; true — выполнено.</summary>
    private async Task<bool> SafelyAsync(Guid instanceId, Func<Task> operation, CancellationToken ct)
    {
        try
        {
            await operation();
            return true;
        }
        catch (DbUpdateException)
        {
            // Процесс изменили одновременно — следующий проход проверит его снова.
            return false;
        }
        catch (Exception e) when (e is FieldConflictException or FieldValidationException or FieldNotFoundException or FieldForbiddenException)
        {
            db.ChangeTracker.Clear();
            if (await db.WorkflowInstances.FirstOrDefaultAsync(i => i.Id == instanceId, ct) is { Status: WorkflowInstanceStatus.Running } instance)
            {
                instance.Status = WorkflowInstanceStatus.Error;
                instance.Error = e.Message.Length <= 2000 ? e.Message : e.Message[..1999];
                instance.UpdatedAt = DateTimeOffset.UtcNow;
                db.WorkflowEvents.Add(new WorkflowEvent { InstanceId = instanceId, ActorKind = "system", Kind = "process.error", Text = instance.Error });
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                }
            }

            return false;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    // ---------- Общее ----------

    private static (WorkflowStep Step, WorkflowNode Node) Current(WorkflowRun run, Guid stepId)
    {
        if (run.Instance.Status == WorkflowInstanceStatus.Error)
        {
            throw new FieldConflictException($"Процесс остановлен ошибкой: {run.Instance.Error}");
        }

        if (run.Instance.Status != WorkflowInstanceStatus.Running)
        {
            throw new FieldConflictException("Процесс уже завершён.");
        }

        if (run.Current is not { } step || step.Id != stepId)
        {
            throw new FieldConflictException("Этап уже пройден — обновите страницу.");
        }

        var node = run.Graph.Node(step.NodeKey) ?? throw new FieldConflictException($"В схеме процесса нет этапа «{step.NodeKey}».");
        return (step, node);
    }

    /// <summary>Активное назначение сотрудника на этап (для согласования — на текущем уровне).</summary>
    private async Task<WorkflowAssignment?> MineAsync(WorkflowStep step, WorkflowActor actor, CancellationToken ct, int? level = null)
    {
        if (actor.UserId is not { } me)
        {
            return null;
        }

        await db.WorkflowAssignments.Where(a => a.StepId == step.Id && a.Status == WorkflowAssignmentStatus.Active).LoadAsync(ct);
        return db.WorkflowAssignments.Local.FirstOrDefault(a => a.StepId == step.Id && a.UserId == me && a.Status == WorkflowAssignmentStatus.Active
                                                                && (level is null || a.Level == level));
    }

    private static string WaitText(WorkflowRun run, WorkflowNode node) => node.Kind switch
    {
        WorkflowNodeKinds.Payment => node.Payment?.Await == "first" ? "первого платежа" : "оплаты",
        _ when node.Wait?.Event is { } e => $"событие «{EventTitle(run, e)}»",
        _ when node.Wait?.Field is not null => "наступления даты",
        _ => "истечения срока",
    };

    private static string Note(string? comment) => comment is null ? "" : $": {comment}";

    private static string? Text(string? value, int max)
    {
        var s = value?.Trim();
        if (string.IsNullOrEmpty(s))
        {
            return null;
        }

        return s.Length <= max ? s : throw new FieldValidationException($"Комментарий — не длиннее {max} символов.");
    }
}
