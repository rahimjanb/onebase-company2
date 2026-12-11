using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OneBase.AI.Consultant;
using OneBase.AI.Knowledge;
using OneBase.AI.Security;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Work;

namespace OneBase.AI.Tools.Data;

/// <summary>Значение аргумента-перечисления: код (он же в enum схемы), подпись по-русски и синонимы, которыми модель может его назвать.</summary>
internal sealed record ArgChoice<T>(T Value, string Code, string Label, params string[] Aliases);

/// <summary>Общее для инструментов задач отделов и Sales Base: разбор аргументов, подписи статусов, даты, страницы сервисов.</summary>
internal static class WorkFieldText
{
    public const int PageSize = 200;

    private static readonly string[] MeAliases = ["me", "self", "я", "мне", "мои", "мой", "мою", "себе"];

    public static string Key(string value) => value.Trim().ToLowerInvariant().Replace('ё', 'е').Replace('_', ' ').Replace('-', ' ');

    /// <summary>«me», «я», «мои» — сам пользователь.</summary>
    public static bool IsMe(string value) => MeAliases.Contains(Key(value));

    public static string[] Codes<T>(IEnumerable<ArgChoice<T>> choices) => choices.Select(c => c.Code).ToArray();

    public static string CodeOf<T>(IEnumerable<ArgChoice<T>> choices, T value) => choices.First(c => EqualityComparer<T>.Default.Equals(c.Value, value)).Code;

    public static string LabelOf<T>(IEnumerable<ArgChoice<T>> choices, T value) =>
        choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value))?.Label ?? $"{value}";

    /// <summary>Значение по коду, подписи или синониму; неизвестное — ошибка с перечнем допустимых.</summary>
    public static T Pick<T>(string? input, string arg, T fallback, IReadOnlyList<ArgChoice<T>> choices)
    {
        if (input is null)
        {
            return fallback;
        }

        var key = Key(input);
        foreach (var choice in choices)
        {
            if (Key(choice.Code) == key || Key(choice.Label) == key || choice.Aliases.Any(a => Key(a) == key))
            {
                return choice.Value;
            }
        }

        throw new ToolArgumentException($"Аргумент {arg}: значения «{input}» нет. Допустимо: {string.Join(", ", choices.Select(c => $"{c.Code} ({c.Label})"))}.");
    }

    /// <summary>
    /// Человек или команда по имени: точное совпадение, иначе все слова запроса входят в имя. Несколько — просим уточнить,
    /// ни одного — перечисляем, из кого можно выбрать (только доступных пользователю).
    /// </summary>
    public static T? Find<T>(IReadOnlyList<T> pool, string? query, Func<T, string> name, string arg, string available) where T : class
    {
        if (query is null)
        {
            return null;
        }

        var key = Key(query);
        var exact = pool.Where(p => Key(name(p)) == key).ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        var words = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var partial = exact.Count > 1 ? exact : pool.Where(p => Key(name(p)) is var n && words.All(w => n.Contains(w, StringComparison.Ordinal))).ToList();
        return partial.Count switch
        {
            1 => partial[0],
            > 1 => throw new ToolArgumentException($"Аргумент {arg}: «{query}» подходит нескольким — {List(partial.Select(name))}. Уточните имя."),
            _ => throw new ToolArgumentException($"Аргумент {arg}: «{query}» не найден. {available}: {List(pool.Select(name))}."),
        };
    }

    public static string List(IEnumerable<string> names, int max = 25)
    {
        var all = names.ToList();
        return all.Count == 0 ? "нет" : string.Join(", ", all.Take(max)) + (all.Count > max ? $" и ещё {all.Count - max}" : string.Empty);
    }

    public static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string? Day(DateOnly? day) => day is { } d ? Day(d) : null;

    /// <summary>Местная дата момента (Sales Base и задачи живут по времени Ташкента).</summary>
    public static string? LocalDay(DateTimeOffset? at) => at is { } a ? Day(FieldClock.LocalDate(a)) : null;

    public static string? LocalTime(DateTimeOffset? at) => at?.ToOffset(FieldClock.Offset).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Ru(DateOnly day) => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string RuPeriod(DateOnly from, DateOnly to) => from == to ? Ru(from) : $"{Ru(from)} — {Ru(to)}";

    /// <summary>На сколько дней просрочена открытая задача; не просрочена — null.</summary>
    public static int? OverdueDays(bool open, DateOnly? due, DateOnly today) => open && due is { } d && d < today ? today.DayNumber - d.DayNumber : null;

    public static string? Short(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = text.Trim();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>Дата yyyy-MM-dd (или «сегодня»/«вчера»); другой формат — ошибка аргумента.</summary>
    public static DateOnly? Date(ToolArgs args, string name)
    {
        var raw = args.Str(name);
        if (raw is null)
        {
            return null;
        }

        switch (Key(raw))
        {
            case "today" or "сегодня":
                return FieldClock.Today;
            case "yesterday" or "вчера":
                return FieldClock.Today.AddDays(-1);
        }

        return DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : throw new ToolArgumentException($"Аргумент {name} — дата в формате yyyy-MM-dd, например {Day(FieldClock.Today)}; передано «{raw}».");
    }

    /// <summary>Ссылка на страницу с параметрами (пустые пропускаются).</summary>
    public static string Link(string path, params (string Key, string? Value)[] query)
    {
        var parts = query.Where(q => !string.IsNullOrEmpty(q.Value)).Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value!)}").ToList();
        return parts.Count == 0 ? path : $"{path}?{string.Join("&", parts)}";
    }

    /// <summary>Все страницы списка сервиса подряд, но не больше maxRows строк: (строки, всего по данным сервиса, обрезано ли).</summary>
    public static async Task<(List<T> Rows, int Total, bool Truncated)> AllPagesAsync<T>(Func<int, Task<PageResult<T>>> page, int maxRows)
    {
        var rows = new List<T>();
        for (var n = 1; ; n++)
        {
            var result = await page(n);
            rows.AddRange(result.Items);
            if (result.Items.Count == 0 || rows.Count >= result.Total)
            {
                return (rows, result.Total, false);
            }

            if (rows.Count >= maxRows)
            {
                return (rows, result.Total, true);
            }
        }
    }

    public static string Label(WorkTaskStatus status) => status switch
    {
        WorkTaskStatus.New => "новая",
        WorkTaskStatus.InProgress => "в работе",
        WorkTaskStatus.Done => "выполнена",
        WorkTaskStatus.Cancelled => "отменена",
        _ => status.ToString(),
    };

    public static string Label(WorkTaskPriority priority) => priority switch
    {
        WorkTaskPriority.Low => "низкий",
        WorkTaskPriority.Medium => "средний",
        WorkTaskPriority.High => "высокий",
        WorkTaskPriority.Urgent => "срочно",
        _ => priority.ToString(),
    };
}

/// <summary>
/// Задачи отделов OneBase (раздел «Задачи»): сводка по отделам и список задач. Доступ — как на странице: WorkContext строится
/// по пользователю и его правам, отдел видят его сотрудники и руководство (право на пользователей). Чужой отдел — отказ, задачи не отдаются.
/// </summary>
internal sealed class GetDepartmentTasksTool(WorkTaskService tasks, IUserPermissions permissions, IAppDbContext db) : DataTool
{
    internal enum StatusFilter
    {
        Open,
        Overdue,
        Done,
        Cancelled,
        All,
    }

    internal static readonly IReadOnlyList<ArgChoice<StatusFilter>> Statuses =
    [
        new(StatusFilter.Open, "open", "открытые", "открыто", "открытая", "активные", "в работе", "new"),
        new(StatusFilter.Overdue, "overdue", "просроченные", "просрочено", "просроченная", "просрочка"),
        new(StatusFilter.Done, "done", "выполненные", "выполнено", "выполнена", "сделано", "completed", "closed", "закрытые"),
        new(StatusFilter.Cancelled, "cancelled", "отменённые", "отменено", "отменена", "canceled"),
        new(StatusFilter.All, "all", "все", "любые"),
    ];

    public override string Name => "get_department_tasks";
    public override string Title => "Задачи отделов";
    public override string Source => KnowledgeSources.WorkTasks;

    /// <summary>Право «Задачи» (раздел пользователя); какие отделы видны, решает WorkTaskService (сотрудники отдела и руководство).</summary>
    public override string? RequiredPermission => Permissions.WorkTasks;

    public override string Description =>
        "Задачи отделов OneBase (раздел «Задачи»). Возвращает: по каждому отделу, доступному пользователю, — сколько задач открыто, просрочено " +
        "и выполнено за последние days дней (по умолчанию 30); список задач — название, отдел, исполнитель, автор, приоритет, срок (yyyy-MM-dd), статус, " +
        "просрочка в днях, дата и итог выполнения или причина отмены. Аргументы: department — код (sales, production, supply, finance, marketing, hr) " +
        "или название отдела, без него — все доступные отделы; status — open (по умолчанию) / overdue / done / cancelled / all; assignee — исполнитель " +
        "(имя или «me»); days; limit — сколько задач в списке (20). Задачи отдела видят его сотрудники и руководство — к чужим отделам доступа нет. " +
        "Задачи торговых агентов и супервайзеров — не здесь, а в get_field_tasks.";

    public override string? UsageHint =>
        "Для вопросов о задачах отделов: что просрочено и на ком, сколько выполнено за месяц, «мои задачи» (assignee = me). " +
        "Задачи полевой команды продаж — get_field_tasks.";

    public override JsonElement InputSchema { get; } = Schema(
        ("department", new { type = "string", description = "Отдел: код (sales, production, supply, finance, marketing, hr) или название («Финансы»). Без отдела — все отделы, доступные пользователю." }),
        ("status", new
        {
            type = "string",
            @enum = WorkFieldText.Codes(Statuses),
            description = "open — открытые (по умолчанию), overdue — просроченные, done — выполненные за days дней, cancelled — отменённые за days дней, all — открытые и закрытые за days дней.",
        }),
        ("assignee", new { type = "string", description = "Исполнитель: имя или часть имени; «me» — сам пользователь. Без него — все исполнители." }),
        ("days", new { type = "integer", description = "Окно для выполненных и отменённых задач, дней: по умолчанию 30, до 365." }),
        ("limit", new { type = "integer", description = "Сколько задач вернуть в списке: по умолчанию 20, до 100." }));

    private sealed record Line(
        Guid DepartmentId,
        string Title,
        string? Description,
        WorkTaskPriority Priority,
        WorkTaskStatus Status,
        DateOnly? Due,
        Guid? AssigneeId,
        string? Assignee,
        string? Author,
        DateTimeOffset CreatedAt,
        DateTimeOffset? ClosedAt,
        string? Result);

    protected override async Task<ToolResult> RunAsync(ToolContext context, ToolArgs args, CancellationToken ct)
    {
        var status = WorkFieldText.Pick(args.Str("status"), "status", StatusFilter.Open, Statuses);
        var days = args.Int("days", 1, 365) ?? 30;
        var limit = args.Int("limit", 1, 100) ?? 20;
        var take = args.Report ? 1000 : limit;
        var userId = context.UserId ?? throw new ToolArgumentException("Задачи отделов отдаются только от имени пользователя.");
        var granted = await permissions.GetAsync(userId, ct);
        if (granted.Count == 0)
        {
            throw new ToolArgumentException("Пользователь отключён или не найден — задачи отделов недоступны.");
        }

        // Как WorkController: права пользователя + его отдел из базы; какие отделы видны — решает сервис.
        var work = await tasks.ContextAsync(userId, granted, ct);
        var all = await tasks.DepartmentsAsync(work, ct);
        var departmentArg = args.Str("department");
        var selected = SelectDepartments(all, departmentArg);
        var assignee = await AssigneeAsync(work, selected, args.Str("assignee"), userId, ct);

        var today = FieldClock.Today;
        var from = today.AddDays(1 - days);
        var since = FieldClock.DayStartUtc(from);
        var ids = selected.Select(d => d.Id).ToArray();
        var lines = new List<Line>();
        var found = 0;

        // Открытые и просроченные — сервисом, как на странице отдела: срочные выше, затем по сроку.
        if (status is StatusFilter.Open or StatusFilter.Overdue or StatusFilter.All)
        {
            var open = new List<Line>();
            foreach (var department in selected)
            {
                var page = await tasks.ListAsync(work, department.Code,
                    new WorkTaskQuery(status == StatusFilter.Overdue ? "overdue" : "open", false, false, assignee?.Id, null, 1, Math.Clamp(take, 10, WorkFieldText.PageSize)), ct);
                found += page.Total;
                open.AddRange(page.Items.Select(r => new Line(department.Id, r.Title, r.Description, r.Priority, r.Status, r.DueDate, r.AssigneeId, r.AssigneeName,
                    r.CreatedByName, r.CreatedAt, r.CompletedAt, r.Result)));
            }

            lines.AddRange(open
                .OrderByDescending(l => (int)l.Priority)
                .ThenBy(l => l.Due is null)
                .ThenBy(l => l.Due)
                .ThenByDescending(l => l.CreatedAt)
                .Take(take));
        }

        // Выполненные и отменённые за окно — свежие сверху; только отделы, которые сервис открыл пользователю.
        if (status is StatusFilter.Done or StatusFilter.Cancelled or StatusFilter.All)
        {
            var q = db.WorkTasks.AsNoTracking().Where(t => ids.Contains(t.DepartmentId));
            if (assignee is not null)
            {
                q = q.Where(t => t.AssigneeId == assignee.Id);
            }

            q = status switch
            {
                StatusFilter.Done => q.Where(t => t.Status == WorkTaskStatus.Done && t.CompletedAt >= since),
                StatusFilter.Cancelled => q.Where(t => t.Status == WorkTaskStatus.Cancelled && (t.UpdatedAt ?? t.CreatedAt) >= since),
                _ => q.Where(t => (t.Status == WorkTaskStatus.Done && t.CompletedAt >= since) || (t.Status == WorkTaskStatus.Cancelled && (t.UpdatedAt ?? t.CreatedAt) >= since)),
            };
            found += await q.CountAsync(ct);
            lines.AddRange(await q
                .OrderByDescending(t => t.CompletedAt ?? t.UpdatedAt ?? t.CreatedAt)
                .Take(take)
                .Select(t => new Line(t.DepartmentId, t.Title, t.Description, t.Priority, t.Status, t.DueDate, t.AssigneeId,
                    t.Assignee == null ? null : t.Assignee.FullName, t.CreatedBy == null ? null : t.CreatedBy.FullName, t.CreatedAt, t.CompletedAt ?? t.UpdatedAt, t.Result))
                .ToListAsync(ct));
        }

        var done = await db.WorkTasks.AsNoTracking()
            .Where(t => ids.Contains(t.DepartmentId) && t.Status == WorkTaskStatus.Done && t.CompletedAt >= since)
            .GroupBy(t => t.DepartmentId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var names = selected.ToDictionary(d => d.Id, d => d.Name);
        var shown = lines.Take(take).ToList();
        args.Count("tasks", found, shown.Count);
        var noAccess = departmentArg is null ? all.Where(d => !d.HasTasks).Select(d => d.Name).ToList() : [];
        return Data(new
        {
            Date = WorkFieldText.Day(today),
            Departments = selected.Select(d => new
            {
                d.Code,
                d.Name,
                Mine = d.IsMine ? true : (bool?)null,
                Open = d.OpenTasks,
                Overdue = d.OverdueTasks,
                Done = done.GetValueOrDefault(d.Id),
            }),
            DonePeriod = $"{WorkFieldText.Day(from)} — {WorkFieldText.Day(today)} ({days} дн.)",
            NoAccess = noAccess.Count > 0 ? noAccess : null,
            Filter = new { Status = WorkFieldText.CodeOf(Statuses, status), Assignee = assignee?.Name },
            Found = found,
            Shown = shown.Count,
            Tasks = shown.Select(l => new
            {
                Department = selected.Count > 1 ? names.GetValueOrDefault(l.DepartmentId) : null,
                l.Title,
                Assignee = l.Assignee ?? (l.AssigneeId is null ? "без исполнителя" : null),
                Mine = l.AssigneeId == userId ? true : (bool?)null,
                l.Author,
                Priority = WorkFieldText.Label(l.Priority),
                Status = WorkFieldText.Label(l.Status),
                Due = WorkFieldText.Day(l.Due),
                OverdueDays = WorkFieldText.OverdueDays(l.Status is WorkTaskStatus.New or WorkTaskStatus.InProgress, l.Due, today),
                Closed = l.Status is WorkTaskStatus.Done or WorkTaskStatus.Cancelled ? WorkFieldText.LocalDay(l.ClosedAt) : null,
                Result = WorkFieldText.Short(l.Result, 200),
                Description = WorkFieldText.Short(l.Description, 160),
            }),
            Note = "Open и Overdue — счётчики раздела «Задачи» по отделу целиком (просрочена: срок раньше сегодняшнего дня, задача не выполнена и не отменена). " +
                   "Done — выполненные за DonePeriod по дате выполнения. Found — сколько задач подходит под фильтр, Shown — сколько в списке.",
        }, selected.Select(d => new DataSource($"OneBase → Задачи → {d.Name}", $"на {WorkFieldText.Ru(today)}", $"/tasks/{d.Code}")).ToArray());
    }

    /// <summary>
    /// Отделы для ответа: без аргумента — все, чьи задачи видит пользователь; с аргументом — отдел по коду, названию или началу названия.
    /// Отдел есть, но задачи его не видны пользователю — ошибка (задачи не отдаются).
    /// </summary>
    internal static IReadOnlyList<DepartmentView> SelectDepartments(IReadOnlyList<DepartmentView> all, string? query)
    {
        var visible = all.Where(d => d.HasTasks).ToList();
        if (query is null)
        {
            return visible.Count > 0
                ? visible
                : throw new ToolArgumentException("У пользователя нет доступа к задачам ни одного отдела: задачи отдела видят его сотрудники и руководство.");
        }

        var key = WorkFieldText.Key(query);
        if (key.StartsWith("отдел ", StringComparison.Ordinal))
        {
            key = key["отдел ".Length..].Trim();
        }

        var matches = all.Where(d => WorkFieldText.Key(d.Code) == key || WorkFieldText.Key(d.Name) == key).ToList();
        if (matches.Count == 0 && key.Length >= 3)
        {
            // «финансов», «продаж», «fin» — по началу названия или кода.
            var stem = key.Length > 5 ? key[..5] : key;
            matches = all.Where(d => WorkFieldText.Key(d.Name).StartsWith(stem, StringComparison.Ordinal) || WorkFieldText.Key(d.Code).StartsWith(stem, StringComparison.Ordinal)).ToList();
        }

        static string Names(IEnumerable<DepartmentView> departments) => string.Join(", ", departments.Select(d => $"{d.Code} ({d.Name})"));

        if (matches.Count == 0)
        {
            throw new ToolArgumentException($"Аргумент department: отдела «{query}» нет. Отделы: {Names(all)}.");
        }

        if (matches.Count > 1)
        {
            throw new ToolArgumentException($"Аргумент department: «{query}» подходит нескольким отделам — {Names(matches)}. Укажите код.");
        }

        var department = matches[0];
        if (!department.HasTasks)
        {
            var available = visible.Count > 0 ? $" Доступные отделы: {Names(visible)}." : " Доступных отделов нет.";
            throw new ToolArgumentException(
                $"Нет доступа к задачам отдела «{department.Name}»: их видят сотрудники отдела и руководство.{available}");
        }

        return [department];
    }

    private async Task<WorkAssignee?> AssigneeAsync(WorkContext work, IReadOnlyList<DepartmentView> departments, string? query, Guid userId, CancellationToken ct)
    {
        if (query is null)
        {
            return null;
        }

        if (WorkFieldText.IsMe(query))
        {
            return new WorkAssignee(userId, "сам пользователь", null);
        }

        // Исполнитель задачи — любой действующий пользователь OneBase: список один для всех доступных отделов.
        var people = departments.Count > 0 ? await tasks.AssigneesAsync(work, departments[0].Code, ct) : [];
        return WorkFieldText.Find(people, query, p => p.Name, "assignee", "Пользователи OneBase");
    }
}

