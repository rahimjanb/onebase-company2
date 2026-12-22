using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.Domain.Workflow;

namespace OneBase.Application.Workflow;

public sealed partial class WorkflowEngine
{
    /// <summary>Экземпляр процесса предмета (null — процесс не запускался).</summary>
    public Task<WorkflowInstance?> InstanceAsync(string subject, Guid subjectId, CancellationToken ct) =>
        db.WorkflowInstances.AsNoTracking().FirstOrDefaultAsync(i => i.Subject == subject && i.SubjectId == subjectId, ct);

    /// <summary>
    /// Ход процесса предмета для карточки: этапы с исполнителями, решения, журнал (последние 300 записей), схема закреплённой версии и что
    /// может смотрящий на текущем этапе. canCancel — решает модуль (кто может отменить процесс).
    /// </summary>
    public async Task<WorkflowInstanceView?> ViewAsync(string subject, Guid subjectId, WorkflowActor viewer, bool canCancel, CancellationToken ct)
    {
        var instance = await InstanceAsync(subject, subjectId, ct);
        if (instance is null)
        {
            return null;
        }

        var definition = await db.WorkflowDefinitions.AsNoTracking().Where(d => d.Id == instance.DefinitionId)
            .Select(d => new { d.Name, d.PublishedVersionId }).FirstAsync(ct);
        var published = definition.PublishedVersionId is { } pid
            ? await db.WorkflowVersions.AsNoTracking().Where(v => v.Id == pid).Select(v => (int?)v.Number).FirstOrDefaultAsync(ct)
            : null;
        var (graph, number) = await GraphAsync(instance.VersionId, ct);
        var steps = await db.WorkflowSteps.AsNoTracking().Where(s => s.InstanceId == instance.Id).OrderBy(s => s.Seq).ToListAsync(ct);
        var assignments = await db.WorkflowAssignments.AsNoTracking().Where(a => a.InstanceId == instance.Id).OrderBy(a => a.AssignedAt).ToListAsync(ct);
        var decisions = await db.WorkflowDecisions.AsNoTracking().Where(d => d.InstanceId == instance.Id).OrderBy(d => d.At).ToListAsync(ct);
        var events = await db.WorkflowEvents.AsNoTracking().Where(e => e.InstanceId == instance.Id).OrderByDescending(e => e.Id).Take(300).ToListAsync(ct);
        var data = WorkflowRun.ParseData(instance.Data);
        var responsible = data[WorkflowData.Responsible] is System.Text.Json.Nodes.JsonArray list
            ? list.Select(x => Guid.TryParse(x?.ToString(), out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList()
            : [];
        var userIds = assignments.SelectMany(a => new[] { a.UserId, a.ReassignedFromId ?? Guid.Empty })
            .Concat(steps.Select(s => s.FinishedById ?? Guid.Empty)).Concat(decisions.Select(d => d.UserId))
            .Concat(events.Select(e => e.ActorId ?? Guid.Empty)).Concat(responsible).Where(g => g != Guid.Empty).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.FullName, u.IsActive }).ToDictionaryAsync(u => u.Id, ct);
        string Name(Guid? id) => id is { } g && users.TryGetValue(g, out var u) ? u.FullName : "—";

        var now = DateTimeOffset.UtcNow;
        var stepNames = steps.ToDictionary(s => s.Id, s => s.Name);
        var stepViews = steps.Select(s =>
        {
            var approval = s.Kind == WorkflowNodeKinds.Approval ? WorkflowApprovalData.Of(s) : null;
            return new WorkflowStepView(s.Id, s.Seq, s.NodeKey, s.Kind, s.Name, s.Status, s.Outcome, s.EnteredAt, s.DueAt,
                s.Status == WorkflowStepStatus.Active && s.DueAt is { } due && due < now, s.WaitUntil, s.FinishedAt,
                s.FinishedById is { } f ? Name(f) : null, s.Comment, s.Level, approval?.Levels.Count ?? 0, approval?.Rule,
                assignments.Where(a => a.StepId == s.Id).Select(a => new WorkflowAssigneeView(a.Id, a.UserId, Name(a.UserId),
                    users.TryGetValue(a.UserId, out var u) && u.IsActive, a.Role, a.Level, a.Status, a.ReassignedFromId is { } r ? Name(r) : null, a.AssignedAt,
                    a.ClosedAt, a.Comment, a.TaskId)).ToList());
        }).ToList();
        var current = instance.Status is WorkflowInstanceStatus.Running or WorkflowInstanceStatus.Error
            ? steps.LastOrDefault(s => s.Status == WorkflowStepStatus.Active)
            : null;
        var can = await AbilitiesAsync(instance, graph, current, assignments, viewer, canCancel, ct);
        return new WorkflowInstanceView(instance.Id, instance.DefinitionId, definition.Name, instance.VersionId, number,
            published, instance.Status, instance.Error, instance.StartedAt, instance.FinishedAt, current?.Id, stepViews,
            decisions.Select(d => new WorkflowDecisionView(d.Id, d.StepId, stepNames.GetValueOrDefault(d.StepId) ?? "", d.Level, Name(d.UserId), d.Decision, d.Comment,
                d.Amount, d.At)).ToList(),
            events.Select(e => new WorkflowEventView(e.Id, e.At, e.ActorId is { } a ? Name(a) : "Система", e.Kind, e.NodeKey, e.Text)).ToList(),
            responsible.Select(r => Name(r)).ToList(), can, JsonSerializer.SerializeToElement(graph, WorkflowGraph.Json), instance.Version);
    }

    private async Task<WorkflowAbilities> AbilitiesAsync(WorkflowInstance instance, WorkflowGraph graph, WorkflowStep? current, List<WorkflowAssignment> assignments,
        WorkflowActor viewer, bool canCancel, CancellationToken ct)
    {
        var running = instance.Status == WorkflowInstanceStatus.Running;
        var finished = instance.Status is WorkflowInstanceStatus.Completed or WorkflowInstanceStatus.Cancelled;
        if (current is null || graph.Node(current.NodeKey) is not { } node || !running)
        {
            return new WorkflowAbilities(false, false, null, false, false, [], false, false, false, canCancel && !finished,
                viewer.Manages && instance.Status == WorkflowInstanceStatus.Error, []);
        }

        var mine = assignments.FirstOrDefault(a => a.StepId == current.Id && a.UserId == viewer.UserId && a.Status == WorkflowAssignmentStatus.Active
                                                   && (node.Kind != WorkflowNodeKinds.Approval || a.Level == current.Level));
        var work = node.Kind is WorkflowNodeKinds.Task or WorkflowNodeKinds.Check;
        var approval = node.Kind == WorkflowNodeKinds.Approval;
        IReadOnlyList<string> missing = node.Documents is { Count: > 0 } docs
            ? await MissingForViewAsync(instance, SubjectOf(instance.Subject), docs, node.Kind == WorkflowNodeKinds.Document, ct)
            : [];
        return new WorkflowAbilities(
            Complete: (work && mine is not null) || node.Kind == WorkflowNodeKinds.Document,
            PartOnly: work && mine is not null && node.Confirm && mine.Role == WorkflowAssigneeRoles.Co,
            Question: node.Kind == WorkflowNodeKinds.Check ? node.Question : null,
            Decide: approval && mine is not null,
            Return: approval && mine is not null && graph.From(node.Key).Any(e => e.Kind == WorkflowEdgeKinds.Returned),
            ReturnTo: mine is not null && node.ReturnTo is { Count: > 0 } targets
                ? targets.Select(t => graph.Node(t)).Where(n => n is not null).Select(n => new WorkflowReturnTarget(n!.Key, Title(n))).ToList()
                : [],
            Skip: node.Optional && (mine is not null || viewer.Manages) && WorkflowNodeKinds.Find(node.Kind)?.Exits is [WorkflowEdgeKinds.Next],
            Delegate: mine is not null && node.CanDelegate,
            Assign: viewer.Manages && (work || approval),
            Cancel: canCancel,
            Resume: false,
            MissingDocuments: missing);
    }

    /// <summary>Каких документов не хватает (подсказка в карточке): предмет загружается только для чтения, ничего не сохраняется.</summary>
    private async Task<IReadOnlyList<string>> MissingForViewAsync(WorkflowInstance instance, IWorkflowSubject subject, IReadOnlyList<WorkflowDocumentRequirement> docs,
        bool all, CancellationToken ct)
    {
        var run = new WorkflowRun
        {
            Instance = instance, Graph = new WorkflowGraph([], []), Subject = subject, Actor = WorkflowActor.System, Data = WorkflowRun.ParseData(instance.Data),
        };
        await subject.LoadAsync(run, ct);
        return await subject.MissingDocumentsAsync(run, Codes(docs, requiredOnly: !all), ct);
    }

    /// <summary>«Мои этапы»: активные назначения сотрудника на идущих процессах модуля — сначала просроченные, потом по сроку и времени входа.</summary>
    public async Task<List<WorkflowMyStep>> MyStepsAsync(string module, Guid userId, CancellationToken ct)
    {
        var rows = await (from a in db.WorkflowAssignments
                          join s in db.WorkflowSteps on a.StepId equals s.Id
                          join i in db.WorkflowInstances on a.InstanceId equals i.Id
                          where a.UserId == userId && a.Status == WorkflowAssignmentStatus.Active && s.Status == WorkflowStepStatus.Active
                                && i.Module == module && i.Status == WorkflowInstanceStatus.Running
                          select new { a.Id, StepId = s.Id, InstanceId = i.Id, i.Subject, i.SubjectId, s.Name, s.Kind, a.Role, a.Level, s.EnteredAt, s.DueAt })
            .Take(500).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var titles = await TitlesAsync(rows.Select(r => (r.Subject, r.SubjectId)), ct);
        return rows.Select(r => new WorkflowMyStep(r.Id, r.StepId, r.InstanceId, r.SubjectId, titles.GetValueOrDefault(r.SubjectId) ?? "", SubjectOf(r.Subject).Link(r.SubjectId),
                r.Name, r.Kind, r.Role, r.Level, r.EnteredAt, r.DueAt, r.DueAt is { } d && d < now))
            .OrderByDescending(r => r.Overdue).ThenBy(r => r.DueAt ?? DateTimeOffset.MaxValue).ThenBy(r => r.EnteredAt).ToList();
    }

    /// <summary>Работа отключённых сотрудников: их активные назначения на идущих процессах модуля (передать — ReassignUserAsync).</summary>
    public async Task<List<WorkflowInactiveWork>> InactiveWorkAsync(string module, CancellationToken ct)
    {
        var rows = await (from a in db.WorkflowAssignments
                          join s in db.WorkflowSteps on a.StepId equals s.Id
                          join i in db.WorkflowInstances on a.InstanceId equals i.Id
                          join u in db.Users on a.UserId equals u.Id
                          where !u.IsActive && a.Status == WorkflowAssignmentStatus.Active && s.Status == WorkflowStepStatus.Active
                                && i.Module == module && (i.Status == WorkflowInstanceStatus.Running || i.Status == WorkflowInstanceStatus.Error)
                          orderby u.FullName, a.AssignedAt
                          select new { a.Id, a.UserId, u.FullName, i.Subject, i.SubjectId, s.Name, s.Kind, a.AssignedAt })
            .Take(500).ToListAsync(ct);
        var titles = await TitlesAsync(rows.Select(r => (r.Subject, r.SubjectId)), ct);
        return rows.Select(r => new WorkflowInactiveWork(r.Id, r.UserId, r.FullName, r.SubjectId, titles.GetValueOrDefault(r.SubjectId) ?? "",
            SubjectOf(r.Subject).Link(r.SubjectId), r.Name, r.Kind, r.AssignedAt)).ToList();
    }

    /// <summary>Этапы без исполнителя (рабочие этапы, проверки, согласования, где никого не нашлось): назначить вручную.</summary>
    public async Task<List<WorkflowUnassignedStep>> UnassignedAsync(string module, CancellationToken ct)
    {
        var rows = await (from s in db.WorkflowSteps
                          join i in db.WorkflowInstances on s.InstanceId equals i.Id
                          where s.Status == WorkflowStepStatus.Active && i.Module == module && i.Status == WorkflowInstanceStatus.Running
                                && (s.Kind == WorkflowNodeKinds.Task || s.Kind == WorkflowNodeKinds.Check || s.Kind == WorkflowNodeKinds.Approval)
                                && !db.WorkflowAssignments.Any(a => a.StepId == s.Id && a.Status == WorkflowAssignmentStatus.Active)
                          orderby s.EnteredAt
                          select new { s.Id, InstanceId = i.Id, i.Subject, i.SubjectId, s.Name, s.Kind, s.EnteredAt })
            .Take(500).ToListAsync(ct);
        var titles = await TitlesAsync(rows.Select(r => (r.Subject, r.SubjectId)), ct);
        return rows.Select(r => new WorkflowUnassignedStep(r.Id, r.InstanceId, r.SubjectId, titles.GetValueOrDefault(r.SubjectId) ?? "", SubjectOf(r.Subject).Link(r.SubjectId),
            r.Name, r.Kind, r.EnteredAt)).ToList();
    }

    private async Task<Dictionary<Guid, string>> TitlesAsync(IEnumerable<(string Subject, Guid Id)> items, CancellationToken ct)
    {
        var result = new Dictionary<Guid, string>();
        foreach (var group in items.GroupBy(x => x.Subject))
        {
            foreach (var (id, title) in await SubjectOf(group.Key).TitlesAsync(group.Select(x => x.Id).Distinct().ToList(), ct))
            {
                result[id] = title;
            }
        }

        return result;
    }
}
