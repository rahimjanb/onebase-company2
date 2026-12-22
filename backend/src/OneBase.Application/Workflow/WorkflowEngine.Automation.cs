using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Workflow;

/// <summary>Итог правила автоматизации на экземпляре: подошло ли условие и что сделано (строки журнала процесса).</summary>
public sealed record WorkflowAutomationResult(bool Matched, IReadOnlyList<string> Done);

/// <summary>
/// Правила модуля (этап 7): уведомление по правилу и правило автоматизации на экземпляре процесса. Выполняет обработчик правил модуля
/// (по событиям журнала и срокам) от имени системы; события, записанные правилом, помечены им (Data.rule) — правила на них не срабатывают,
/// поэтому правило не может запустить само себя или другое правило по кругу.
/// </summary>
public sealed partial class WorkflowEngine
{
    /// <summary>Действия, которые выполняет сам движок: им не нужен идущий процесс (уведомить и поставить задачу можно и после завершения).</summary>
    private static readonly HashSet<string> EngineActions = ["notify", "create_task", "assign", "escalate"];

    /// <summary>
    /// Уведомление по правилу: получатели (как исполнители этапов) по экземпляру, заголовок правила, текст — название предмета, подробности
    /// события и текст правила. Запись в журнал процесса (кому ушло). Возвращает получателей; сохранение — у вызывающего.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> NotifyByRuleAsync(Guid instanceId, string ruleName, IReadOnlyList<WorkflowAssignee> recipients, string title, string? body,
        string? details, CancellationToken ct)
    {
        var run = await OpenAsync(instanceId, WorkflowActor.System, null, ct);
        run.Rule = ruleName;
        var text = string.Join("\n", new[] { details, body }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var users = await NotifyAsync(run, recipients, title, text.Length > 0 ? text : null, ct);
        await EventAsync(run, "notification", run.Current?.NodeKey,
            $"Уведомление «{title}»: {(users.Count > 0 ? await NamesAsync(users, ct) : "получателей нет")}", ct);
        return users;
    }

    /// <summary>
    /// Правило автоматизации на экземпляре: условие по полям предмета (null — без условия) и действия каталога от имени системы. Действия
    /// предмета (склад, график платежей, …) — только у идущего процесса; уведомить, задача, ответственный, эскалация — всегда. Сохранение —
    /// у вызывающего (вместе с отметкой о выполнении правила).
    /// </summary>
    public async Task<WorkflowAutomationResult> AutomateAsync(Guid instanceId, string ruleName, WorkflowCondition? condition, IReadOnlyList<WorkflowAction> actions,
        CancellationToken ct)
    {
        var run = await OpenAsync(instanceId, WorkflowActor.System, null, ct);
        run.Rule = ruleName;
        if (condition is not null && !await ConditionAsync(run, condition, ct))
        {
            return new WorkflowAutomationResult(false, []);
        }

        // Действию нужен этап: текущий, а без него (процесс завершён или переходит) — условный этап правила, в базу он не пишется.
        var step = run.Current ?? new WorkflowStep
        {
            InstanceId = run.Instance.Id, NodeKey = "rule", Kind = WorkflowNodeKinds.Action, Name = $"правило «{ruleName}»", EnteredAt = run.Now,
        };
        var running = run.Instance.Status == WorkflowInstanceStatus.Running;
        var before = db.WorkflowEvents.Local.Count;
        foreach (var action in actions)
        {
            if (!running && !EngineActions.Contains(action.Code))
            {
                await EventAsync(run, "rule.skipped", step.NodeKey, $"Действие «{action.Code}» не выполнено: процесс не идёт", ct);
                continue;
            }

            await ActAsync(run, step, action, ct);
        }

        await FinishAsync(run, ct);
        var done = db.WorkflowEvents.Local.Skip(before).Where(e => e.InstanceId == instanceId).Select(e => e.Text).ToList();
        return new WorkflowAutomationResult(true, done);
    }

    /// <summary>Экземпляры модуля по предметам (для обработчика правил): предмет → экземпляр, его процесс и состояние.</summary>
    public async Task<Dictionary<Guid, (Guid InstanceId, Guid DefinitionId, WorkflowInstanceStatus Status)>> InstancesAsync(string subject,
        IReadOnlyCollection<Guid> subjectIds, CancellationToken ct) =>
        (await db.WorkflowInstances.AsNoTracking().Where(i => i.Subject == subject && subjectIds.Contains(i.SubjectId))
            .Select(i => new { i.SubjectId, i.Id, i.DefinitionId, i.Status, i.StartedAt }).ToListAsync(ct))
        .GroupBy(i => i.SubjectId)
        .ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.StartedAt).Select(i => (i.Id, i.DefinitionId, i.Status)).First());
}
