using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Crm;
using OneBase.Domain.Work;

namespace OneBase.Application.Crm;

/// <summary>
/// «Управление → Вопросы»: трекер вопросов руководства — что решить, срочность (срочно / важно / можно позже), область, ответственный, срок,
/// решение и ход работы. Видят и ставят все с issues.use; вопрос ведут его автор, ответственный и руководство (issues.manage) — оно же удаляет
/// любые. Ответственному приходит уведомление о назначении и о заметках, о просрочке — раз на срок (RemindIssuesAsync).
/// </summary>
public sealed partial class CrmService
{
    /// <summary>Области-подсказки, пока своих не ввели.</summary>
    public static readonly string[] DefaultIssueAreas = ["Продажи", "Сервис", "Склад и закупки", "Финансы", "ВЭД и логистика", "Сырьё", "Персонал", "Общее"];

    public static IssueContext IssueContextOf(Guid userId, IReadOnlySet<string> permissions) => new(userId, permissions.Contains(Permissions.IssuesManage));

    private static bool IsClosed(ManageIssueStatus status) => status is ManageIssueStatus.Decided or ManageIssueStatus.Dropped;

    private static string IssueLink(Guid id) => $"/manage/issues/{id}";

    private static bool CanEditIssue(IssueContext ctx, ManageIssue issue) =>
        ctx.Manages || issue.CreatedById == ctx.UserId || issue.OwnerId == ctx.UserId;

    private sealed class IssueData
    {
        public required ManageIssue I { get; init; }
        public string? OwnerName { get; init; }
        public string? AuthorName { get; init; }
        public int NoteCount { get; init; }
        public string? LastNote { get; init; }
    }

    private IQueryable<IssueData> IssueQuery() =>
        db.ManageIssues.AsNoTracking().Select(i => new IssueData
        {
            I = i,
            OwnerName = i.Owner!.FullName,
            AuthorName = i.CreatedBy!.FullName,
            NoteCount = i.Notes.Count,
            LastNote = i.Notes.OrderByDescending(n => n.CreatedAt).Select(n => n.Text).FirstOrDefault(),
        });

    private IssueRow IssueRowOf(IssueContext ctx, IssueData d)
    {
        var i = d.I;
        var today = Today;
        var overdue = !IsClosed(i.Status) && i.DueDate is { } due && due < today;
        return new IssueRow(i.Id, i.Number, i.Title, i.Details, i.Urgency.ToString(), i.Status.ToString(), i.Area, Ref(i.OwnerId, d.OwnerName), i.DueDate, overdue,
            overdue ? today.DayNumber - i.DueDate!.Value.DayNumber : null, i.Decision, i.ClosedOn, Ref(i.CreatedById, d.AuthorName), i.CreatedAt, i.UpdatedAt,
            d.NoteCount, d.LastNote, CanEditIssue(ctx, i));
    }

    public async Task<IssuePage> SearchIssuesAsync(IssueContext ctx, IssueSearch s, CancellationToken ct)
    {
        var all = (await IssueQuery().ToListAsync(ct)).Select(d => IssueRowOf(ctx, d)).ToList();
        var today = Today;
        var month = new DateOnly(today.Year, today.Month, 1);
        bool Active(IssueRow r) => r.Status is nameof(ManageIssueStatus.Open) or nameof(ManageIssueStatus.InProgress);
        bool Mine(IssueRow r) => r.Owner?.Id == ctx.UserId || r.Author?.Id == ctx.UserId;
        var totals = new IssueTotals(all.Count(Active), all.Count(r => Active(r) && r.Urgency == nameof(ManageIssueUrgency.Urgent)), all.Count(r => r.Overdue),
            all.Count(r => Active(r) && Mine(r)), all.Count(r => r.Status == nameof(ManageIssueStatus.Decided) && r.ClosedOn >= month));

        IEnumerable<IssueRow> rows = s.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "active" => all.Where(Active),
            "open" => all.Where(r => r.Status == nameof(ManageIssueStatus.Open)),
            "inprogress" => all.Where(r => r.Status == nameof(ManageIssueStatus.InProgress)),
            "decided" => all.Where(r => r.Status == nameof(ManageIssueStatus.Decided)),
            "dropped" => all.Where(r => r.Status == nameof(ManageIssueStatus.Dropped)),
            "closed" => all.Where(r => !Active(r)),
            "all" => all,
            _ => throw new FieldValidationException("Состояние: active, open, inprogress, decided, dropped, closed или all."),
        };
        if (s.Urgency is { Length: > 0 } urgency)
        {
            var u = Parse<ManageIssueUrgency>(urgency, "Срочность")!.Value.ToString();
            rows = rows.Where(r => r.Urgency == u);
        }

        if (s.Area?.Trim() is { Length: > 0 } area)
        {
            rows = rows.Where(r => string.Equals(r.Area, area, StringComparison.OrdinalIgnoreCase));
        }

        if (s.OwnerId is { } owner)
        {
            rows = rows.Where(r => r.Owner?.Id == owner);
        }

        if (s.Mine)
        {
            rows = rows.Where(Mine);
        }

        if (s.OverdueOnly)
        {
            rows = rows.Where(r => r.Overdue);
        }

        if (s.Search?.Trim() is { Length: > 0 } search)
        {
            var text = search.TrimStart('№', '#').Trim();
            var number = int.TryParse(text, out var n) ? n : -1;
            rows = rows.Where(r => r.Number == number || r.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
                                   || (r.Details?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
                                   || (r.Decision?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
                                   || (r.Owner?.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        // Сначала открытые: просроченные, по срочности, по сроку (без срока — в конце), новые выше; закрытые — недавно закрытые выше.
        var list = rows.OrderBy(r => Active(r) ? 0 : 1).ThenByDescending(r => r.Overdue).ThenBy(r => Active(r) ? (int)Enum.Parse<ManageIssueUrgency>(r.Urgency) : 0)
            .ThenBy(r => Active(r) ? r.DueDate ?? DateOnly.MaxValue : DateOnly.MaxValue).ThenByDescending(r => r.ClosedOn ?? DateOnly.MinValue).ThenByDescending(r => r.Number)
            .ToList();
        var pageSize = Math.Clamp(s.PageSize, 5, 500);
        var page = Math.Max(s.Page, 1);
        return new IssuePage(list.Skip((page - 1) * pageSize).Take(pageSize).ToList(), list.Count, page, pageSize, totals);
    }

    public async Task<IssueOptions> IssueOptionsAsync(IssueContext ctx, CancellationToken ct)
    {
        // Ответственным предлагаются те, кому открыт раздел «Управление»: иначе ответственный не увидит свой вопрос. Администратор — техническая
        // роль — в список не попадает.
        var allowed = await db.ActiveUsersWithAsync(Permissions.IssuesUse, ct, withoutAdmin: true);
        var users = await db.Users.AsNoTracking().Where(u => allowed.Contains(u.Id)).OrderBy(u => u.FullName).Select(u => new CrmRef(u.Id, u.FullName)).ToListAsync(ct);
        var used = await db.ManageIssues.AsNoTracking().Where(i => i.Area != null).Select(i => i.Area!).Distinct().ToListAsync(ct);
        var areas = used.Concat(DefaultIssueAreas).DistinctBy(a => a.ToLowerInvariant()).Order(StringComparer.CurrentCulture).ToList();
        return new IssueOptions(users, areas, ctx.Manages, ctx.UserId);
    }

    public async Task<IssueCard> GetIssueAsync(IssueContext ctx, Guid id, CancellationToken ct)
    {
        var data = await IssueQuery().FirstOrDefaultAsync(x => x.I.Id == id, ct) ?? throw new FieldNotFoundException("Вопрос не найден.");
        var notes = await db.ManageIssueNotes.AsNoTracking().Where(n => n.IssueId == id).OrderBy(n => n.CreatedAt)
            .Select(n => new { n.Id, n.Text, n.AuthorId, Author = n.Author!.FullName, n.CreatedAt }).ToListAsync(ct);
        return new IssueCard(IssueRowOf(ctx, data),
            notes.Select(n => new IssueNoteRow(n.Id, n.Text, Ref(n.AuthorId, n.Author), n.CreatedAt, ctx.Manages || n.AuthorId == ctx.UserId)).ToList());
    }

    public async Task<Guid> CreateIssueAsync(IssueContext ctx, IssueInput input, CancellationToken ct)
    {
        var issue = new ManageIssue { Title = "", CreatedById = ctx.UserId };
        await ApplyIssueAsync(issue, input, true, ct);
        db.ManageIssues.Add(issue);
        AuditIssue(ctx, "manage.issue.create", issue);
        NotifyOwner(ctx, issue, null);
        await db.SaveChangesAsync(ct);
        return issue.Id;
    }

    public async Task UpdateIssueAsync(IssueContext ctx, Guid id, IssueInput input, CancellationToken ct)
    {
        var issue = await db.ManageIssues.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new FieldNotFoundException("Вопрос не найден.");
        RequireIssueEdit(ctx, issue);
        var owner = issue.OwnerId;
        await ApplyIssueAsync(issue, input, false, ct);
        issue.UpdatedAt = clock.GetUtcNow();
        AuditIssue(ctx, "manage.issue.update", issue);
        NotifyOwner(ctx, issue, owner);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteIssueAsync(IssueContext ctx, Guid id, CancellationToken ct)
    {
        var issue = await db.ManageIssues.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new FieldNotFoundException("Вопрос не найден.");
        if (!ctx.Manages && issue.CreatedById != ctx.UserId)
        {
            throw new FieldForbiddenException("Удалить вопрос может его автор или руководство.");
        }

        db.ManageIssues.Remove(issue);
        AuditIssue(ctx, "manage.issue.delete", issue);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> AddIssueNoteAsync(IssueContext ctx, Guid issueId, IssueNoteInput input, CancellationToken ct)
    {
        var issue = await db.ManageIssues.FirstOrDefaultAsync(i => i.Id == issueId, ct) ?? throw new FieldNotFoundException("Вопрос не найден.");
        var note = new ManageIssueNote { IssueId = issueId, Text = Required(input.Text, 2000, "Текст заметки"), AuthorId = ctx.UserId };
        db.ManageIssueNotes.Add(note);
        issue.UpdatedAt = clock.GetUtcNow();
        var notifier = new UserNotifier(db);
        foreach (var to in new[] { issue.OwnerId, issue.CreatedById }.OfType<Guid>().Distinct().Where(u => u != ctx.UserId))
        {
            notifier.Notify(to, UserNotificationKind.TaskComment, $"Вопрос № {issue.Number}: {issue.Title}", note.Text.Length > 300 ? note.Text[..300] + "…" : note.Text,
                IssueLink(issue.Id));
        }

        await db.SaveChangesAsync(ct);
        return note.Id;
    }

    public async Task DeleteIssueNoteAsync(IssueContext ctx, Guid noteId, CancellationToken ct)
    {
        var note = await db.ManageIssueNotes.FirstOrDefaultAsync(n => n.Id == noteId, ct) ?? throw new FieldNotFoundException("Заметка не найдена.");
        if (!ctx.Manages && note.AuthorId != ctx.UserId)
        {
            throw new FieldForbiddenException("Удалить заметку может её автор или руководство.");
        }

        db.ManageIssueNotes.Remove(note);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Напоминания о просроченных вопросах: ответственному (нет — автору) — раз на срок; отметка ставится условным обновлением, поэтому
    /// повторный проход и второй экземпляр службы не дублируют, перенос срока — новое напоминание.
    /// </summary>
    public async Task<int> RemindIssuesAsync(DateOnly today, CancellationToken ct)
    {
        var due = await db.ManageIssues.AsNoTracking()
            .Where(i => (i.Status == ManageIssueStatus.Open || i.Status == ManageIssueStatus.InProgress) && i.DueDate < today
                        && (i.OverdueNotifiedFor == null || i.OverdueNotifiedFor != i.DueDate))
            .Select(i => new { i.Id, i.Number, i.Title, i.DueDate, To = i.OwnerId ?? i.CreatedById }).ToListAsync(ct);
        var sent = 0;
        foreach (var i in due)
        {
            var marked = await db.ManageIssues.Where(x => x.Id == i.Id && x.DueDate == i.DueDate && (x.OverdueNotifiedFor == null || x.OverdueNotifiedFor != i.DueDate))
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.OverdueNotifiedFor, i.DueDate), ct);
            if (marked == 0 || i.To is null)
            {
                continue;
            }

            new UserNotifier(db).Notify(i.To, UserNotificationKind.TaskOverdue, $"Просрочен вопрос № {i.Number}: {i.Title}",
                $"Срок был {i.DueDate:dd.MM.yyyy}. Отметьте решение или перенесите срок.", IssueLink(i.Id));
            sent++;
        }

        if (sent > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return sent;
    }

    private static void RequireIssueEdit(IssueContext ctx, ManageIssue issue)
    {
        if (!CanEditIssue(ctx, issue))
        {
            throw new FieldForbiddenException("Вопрос ведут его автор, ответственный и руководство.");
        }
    }

    private async Task ApplyIssueAsync(ManageIssue issue, IssueInput input, bool creating, CancellationToken ct)
    {
        issue.Title = Required(input.Title, 300, "Вопрос");
        issue.Details = Text(input.Details, 4000, "Подробности");
        issue.Urgency = Parse<ManageIssueUrgency>(input.Urgency, "Срочность") ?? (creating ? ManageIssueUrgency.Important : issue.Urgency);
        issue.Area = Text(input.Area, 60, "Сфера");
        if (input.OwnerId != issue.OwnerId && input.OwnerId is { } owner && !await db.Users.AnyAsync(u => u.Id == owner && u.IsActive, ct))
        {
            throw new FieldValidationException("Ответственный не найден или отключён.");
        }

        issue.OwnerId = input.OwnerId;
        var today = Today;
        if (input.DueDate is { } due && due != issue.DueDate && (due.DayNumber < today.DayNumber - 366 || due.DayNumber > today.DayNumber + 2 * 366))
        {
            throw new FieldValidationException("Срок — не раньше года назад и не дальше двух лет вперёд.");
        }

        issue.DueDate = input.DueDate;
        var status = creating ? ManageIssueStatus.Open : Parse<ManageIssueStatus>(input.Status, "Состояние") ?? issue.Status;
        var decision = Text(input.Decision, 4000, "Решение");
        if (status == ManageIssueStatus.Decided && decision is null)
        {
            throw new FieldValidationException("Чтобы отметить вопрос решённым, запишите решение.");
        }

        if (IsClosed(status) && !IsClosed(issue.Status))
        {
            issue.ClosedOn = today;
        }
        else if (!IsClosed(status))
        {
            issue.ClosedOn = null;
        }

        (issue.Status, issue.Decision) = (status, decision);
    }

    private void NotifyOwner(IssueContext ctx, ManageIssue issue, Guid? previousOwner)
    {
        if (issue.OwnerId is { } owner && owner != previousOwner && owner != ctx.UserId && !IsClosed(issue.Status))
        {
            var due = issue.DueDate is { } d ? $"Срок — {d:dd.MM.yyyy}." : "Срок не указан.";
            new UserNotifier(db).Notify(owner, UserNotificationKind.TaskAssigned, $"Вам поручен вопрос: {issue.Title}", due, IssueLink(issue.Id));
        }
    }

    private void AuditIssue(IssueContext ctx, string action, ManageIssue issue) =>
        Audit(new CrmContext(ctx.UserId, ctx.Manages), action, "manage.issue", issue.Id,
            new { issue.Number, issue.Title, Urgency = issue.Urgency.ToString(), Status = issue.Status.ToString(), issue.OwnerId, issue.DueDate });
}
