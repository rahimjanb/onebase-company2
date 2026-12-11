using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Sales;
using OneBase.Application.Sales.Access;
using OneBase.Application.Sales.Metrics;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Audit;
using OneBase.Domain.Hr;
using OneBase.Domain.Recruitment;
using OneBase.Domain.Sales;
using OneBase.Domain.Work;

namespace OneBase.Application.Hr;

/// <summary>Кто смотрит: HR (право «HR») видит всех ТП; остальные — только с доступом к «Продажам», в пределах своего охвата.</summary>
public sealed record HrReplacementAccess(Guid UserId, IReadOnlySet<string> Permissions, bool Hr, SalesVisibility? Visibility)
{
    public bool Available => Visibility is not null;
}

/// <summary>Месяц ТП: план Linko и факт в кг, выполнение (доля), визиты, заказы, выручка.</summary>
public sealed record HrReplacementMonth(int Year, int Month, decimal? PlanKg, decimal FactKg, decimal? Execution, int Visits, int Orders, decimal Revenue);

public sealed record HrReplacementDecisionView(
    Guid Id,
    string Action,
    string? Reason,
    Guid? TaskId,
    string? TaskTitle,
    string? TaskStatus,
    string? Actor,
    DateTimeOffset At,
    int Year,
    int Month);

/// <summary>Действующая заявка на замену человека: поданная или одобренная (вакансия — черновик, открыта, на паузе).</summary>
public sealed record HrReplacementRequestRef(Guid Id, int Number, string Status, string? Source, Guid? VacancyId, int? VacancyNumber, string? VacancyStatus);

/// <summary>Кому поставить задачу: пользователь OneBase с охватом СВР региона агента или РМ его направления.</summary>
public sealed record HrReplacementAssignee(Guid Id, string Name, string Role);

/// <summary>
/// Агент на замену. Status: new — решения нет (или «оставить» истёк); kept — оставили до следующего закрытого месяца; recruiting — начат подбор;
/// task — поставлена задача СВР / PM. OrgNodeId — предложенный регион оргструктуры (по названию филиала Linko) для «+1 вакансия».
/// </summary>
public sealed record HrReplacementCandidate(
    long AgentId,
    string Name,
    Guid? RegionId,
    string RegionName,
    string? Supervisor,
    string? DirectionName,
    string? Manager,
    IReadOnlyList<HrReplacementMonth> Months,
    decimal AvgExecution,
    string Status,
    IReadOnlyList<HrReplacementDecisionView> Decisions,
    IReadOnlyList<HrReplacementAssignee> Assignees,
    Guid? OrgNodeId,
    string? OrgNodeTitle,
    HrReplacementRequestRef? Request = null);

/// <summary>
/// Список агентов на замену: Months — три закрытых месяца проверки («yyyy-MM»), Threshold — порог выполнения (0,30). Available = false —
/// пользователь не HR и без доступа к «Продажам» (Reason — почему). CanRecruit — может начать подбор (право «Подбор: управление»).
/// </summary>
public sealed record HrReplacements(
    bool Available,
    string? Reason,
    IReadOnlyList<string> Months,
    decimal Threshold,
    IReadOnlyList<HrReplacementCandidate> Candidates,
    bool CanConfirm,
    bool CanRequest,
    HrReplacementCheck? Check = null);

/// <summary>
/// Что проверено за три месяца: Agents — ТП (без вакансий) последнего месяца; Evaluated — с планом Linko во всех трёх месяцах (оцениваются);
/// NoPlan — без плана хотя бы в одном месяце (не оцениваются); FailedSome — ниже 30% в одном или двух месяцах (на замену не предлагаются).
/// </summary>
public sealed record HrReplacementCheck(int Agents, int Evaluated, int NoPlan, int FailedSome);

public sealed record HrReplacementKeepInput(string? Reason);

/// <summary>Заявка на замену: Note — почему (обязательно, если выдвигает руководитель); System — HR подтверждает предложение OneBase.</summary>
public sealed record HrReplacementRequestInput(string? Note, bool System);

/// <summary>ТП региона оргструктуры: выполнение плана по месяцам (три закрытых и текущий), на замене ли и есть ли заявка.</summary>
public sealed record HrRegionAgent(long AgentId, string Name, bool IsVacancy, string RegionName, IReadOnlyList<HrReplacementMonth> Months, bool Proposed,
    HrReplacementRequestRef? Request);

/// <summary>Люди региона оргструктуры: Available = false — нет доступа к данным «Продаж» (Reason); Branches — филиалы Linko, сопоставленные с регионом.</summary>
public sealed record HrRegionPeople(bool Available, string? Reason, IReadOnlyList<string> Branches, IReadOnlyList<HrRegionAgent> Agents, bool CanRequest);

/// <summary>Задача СВР / PM: исполнитель (null — без исполнителя, в отдел «Продажи»), срок, дополнение к описанию.</summary>
public sealed record HrReplacementTaskInput(Guid? AssigneeId, DateOnly? DueDate, string? Note);

/// <summary>
/// HR → «Оргструктура» → «Агенты на замену»: ТП, которые три закрытых месяца подряд выполнили план меньше чем на 30% (план ТП из Linko,
/// факт — как в «Продажах»; вакансии и ТП без плана хотя бы в одном месяце не оцениваются). Действия — оставить с причиной (до следующего
/// закрытого месяца), начать подбор (черновик вакансии в «Подборе» и +1 вакансия в регионе оргструктуры), задача СВР / PM в «Задачах».
/// Каждое решение — в истории агента и в журнале аудита (hr.replacement.*).
/// </summary>
public sealed class HrReplacementService(
    IAppDbContext db,
    SalesDataLoader loader,
    SalesAccess salesAccess,
    RecruitmentService recruitment,
    WorkTaskService work,
    IAuditLogger audit,
    TimeProvider time)
{
    /// <summary>Порог выполнения плана: меньше — месяц «провален».</summary>
    public const decimal Threshold = 0.30m;

    /// <summary>Сколько закрытых месяцев подряд.</summary>
    public const int MonthsInRow = 3;

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public async Task<HrReplacementAccess> ContextAsync(Guid userId, IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (permissions.Contains(Permissions.HrRead))
        {
            return new HrReplacementAccess(userId, permissions, true, SalesVisibility.All);
        }

        if (permissions.Contains(Permissions.SalesRead))
        {
            return new HrReplacementAccess(userId, permissions, false, (await salesAccess.ScopeAsync(userId, ct)).Visibility);
        }

        return new HrReplacementAccess(userId, permissions, false, null);
    }

    /// <summary>Три закрытых месяца проверки по местному времени: 8 декабря — сентябрь, октябрь, ноябрь.</summary>
    public IReadOnlyList<(int Year, int Month)> Window() => WindowOf(SecondarySales.Today(time.GetUtcNow()));

    public static IReadOnlyList<(int Year, int Month)> WindowOf(DateOnly today)
    {
        var first = new DateOnly(today.Year, today.Month, 1);
        return Enumerable.Range(1, MonthsInRow).Select(i => first.AddMonths(-i)).Reverse().Select(d => (d.Year, d.Month)).ToList();
    }

    public async Task<HrReplacements> ListAsync(HrReplacementAccess access, CancellationToken ct)
    {
        var window = Window();
        var months = window.Select(m => $"{m.Year:D4}-{m.Month:D2}").ToList();
        var rctx = await recruitment.ContextAsync(access.UserId, access.Permissions, ct);
        if (access.Visibility is not { } visibility)
        {
            return new HrReplacements(false, "Агенты на замену видны HR и тем, у кого есть доступ к «Продажам».", months, Threshold, [], false, false);
        }

        var byMonth = await ExecutionsAsync(window, visibility, ct);
        var candidates = await CandidatesAsync(window, visibility, ct, byMonth);
        return new HrReplacements(true, null, months, Threshold, candidates, rctx.CanManage, rctx.CanRequest, CheckOf(byMonth));
    }

    private async Task<List<IReadOnlyDictionary<long, AgentExecutionRow>>> ExecutionsAsync(IReadOnlyList<(int Year, int Month)> window, SalesVisibility visibility,
        CancellationToken ct)
    {
        var byMonth = new List<IReadOnlyDictionary<long, AgentExecutionRow>>();
        foreach (var (year, month) in window)
        {
            var analytics = await loader.LoadAsync(year, month, ct);
            byMonth.Add(analytics.AgentExecutions(visibility).ToDictionary(r => r.AgentId));
        }

        return byMonth;
    }

    /// <summary>Итог проверки окна: сколько ТП, сколько оценивается (план во всех месяцах), без плана, ниже 30% не каждый месяц.</summary>
    public static HrReplacementCheck CheckOf(IReadOnlyList<IReadOnlyDictionary<long, AgentExecutionRow>> months)
    {
        if (months.Count == 0)
        {
            return new HrReplacementCheck(0, 0, 0, 0);
        }

        var agents = months[^1].Values.Where(r => !r.IsVacancy).Select(r => r.AgentId).ToList();
        var evaluated = agents.Where(id => months.All(m => m.GetValueOrDefault(id) is { IsVacancy: false, PlanKg: > 0, Execution: not null })).ToList();
        var failedSome = evaluated.Count(id =>
        {
            var failed = months.Count(m => m[id].Execution < Threshold);
            return failed > 0 && failed < months.Count;
        });
        return new HrReplacementCheck(agents.Count, evaluated.Count, agents.Count - evaluated.Count, failedSome);
    }

    private async Task<List<HrReplacementCandidate>> CandidatesAsync(IReadOnlyList<(int Year, int Month)> window, SalesVisibility visibility, CancellationToken ct,
        IReadOnlyList<IReadOnlyDictionary<long, AgentExecutionRow>>? loaded = null)
    {
        var byMonth = loaded ?? await ExecutionsAsync(window, visibility, ct);
        var ids = Failing(byMonth);
        if (ids.Count == 0)
        {
            return [];
        }

        var decisions = await DecisionsAsync(ids, ct);
        var requests = await RequestsByAgentAsync(ids, ct);
        var regions = byMonth[^1].Values.Where(r => ids.Contains(r.AgentId)).Select(r => r.RegionId).OfType<Guid>().Distinct().ToList();
        var assignees = await AssigneesAsync(regions, ct);
        var orgRegions = await db.HrOrgNodes.AsNoTracking().Where(n => n.Kind == HrOrgKinds.Region).Select(n => new { n.Id, n.Title }).ToListAsync(ct);
        var (windowYear, windowMonth) = window[^1];

        return ids.Select(id =>
            {
                var last = byMonth[^1][id];
                var monthsOf = window.Select((m, i) =>
                {
                    var r = byMonth[i][id];
                    return new HrReplacementMonth(m.Year, m.Month, r.PlanKg, Math.Round(r.FactKg, 1), r.Execution, r.Visits, r.Orders, r.Revenue);
                }).ToList();
                var history = decisions.GetValueOrDefault(id) ?? [];
                var latest = history.FirstOrDefault();
                var request = requests.GetValueOrDefault(id);
                var status = request is not null ? (request.Status == "Submitted" ? "requested" : "recruiting")
                    : latest is null ? "new"
                    : latest.Action == HrReplacementActions.Kept && (latest.Year, latest.Month).CompareTo((windowYear, windowMonth)) < 0 ? "new"
                    : latest.Action;
                var node = MatchRegion(last.RegionName, orgRegions.Select(n => (n.Id, n.Title)));
                var people = assignees.Where(a => (a.Region is { } r && r == last.RegionId) || (a.Direction is { } d && d == last.DirectionId))
                    .Select(a => a.View).DistinctBy(a => a.Id).ToList();
                return new HrReplacementCandidate(
                    id, last.Name, last.RegionId, last.RegionName, last.Supervisor, last.DirectionName, last.Manager, monthsOf,
                    Math.Round(monthsOf.Average(m => m.Execution ?? 0), 4), status, history, people,
                    node?.Id, node?.Title, request);
            })
            .OrderBy(c => c.Status == HrReplacementActions.Kept)
            .ThenBy(c => c.AvgExecution)
            .ThenBy(c => c.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>
    /// ТП, которые провалили каждый месяц окна: есть в месяце, не вакансия, план больше нуля и выполнение меньше 30%. Нет плана хотя бы в одном
    /// месяце — не оценивается (выполнения нет). Порядок — как в последнем месяце.
    /// </summary>
    public static List<long> Failing(IReadOnlyList<IReadOnlyDictionary<long, AgentExecutionRow>> months)
    {
        static bool Failed(AgentExecutionRow? r) => r is { IsVacancy: false, PlanKg: > 0, Execution: { } e } && e < Threshold;
        return months.Count == 0 ? [] : months[^1].Keys.Where(id => months.All(m => Failed(m.GetValueOrDefault(id)))).ToList();
    }

    private sealed record ScopeUser(Guid? Region, Guid? Direction, HrReplacementAssignee View);

    /// <summary>Пользователи с охватом СВР региона или РМ направления — кому можно поставить задачу.</summary>
    private async Task<List<ScopeUser>> AssigneesAsync(IReadOnlyCollection<Guid> regions, CancellationToken ct)
    {
        var scopes = await db.SalesUserScopes.AsNoTracking().Where(s => s.Level == SalesScopeLevel.Supervisor || s.Level == SalesScopeLevel.Rm).ToListAsync(ct);
        if (scopes.Count == 0)
        {
            return [];
        }

        var userIds = scopes.Select(s => s.UserId).ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id) && u.IsActive).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var directions = await db.SalesRegions.AsNoTracking().Where(r => regions.Contains(r.Id) && r.DirectionId != null)
            .Select(r => r.DirectionId!.Value).Distinct().ToListAsync(ct);
        var result = new List<ScopeUser>();
        foreach (var s in scopes.Where(s => users.ContainsKey(s.UserId)))
        {
            if (s.Level == SalesScopeLevel.Supervisor)
            {
                result.AddRange(s.RegionIds.Where(regions.Contains).Select(r => new ScopeUser(r, null, new HrReplacementAssignee(s.UserId, users[s.UserId], "СВР"))));
            }
            else
            {
                result.AddRange(s.DirectionIds.Where(directions.Contains).Select(d => new ScopeUser(null, d, new HrReplacementAssignee(s.UserId, users[s.UserId], "РМ"))));
            }
        }

        return result;
    }

    private async Task<Dictionary<long, List<HrReplacementDecisionView>>> DecisionsAsync(IReadOnlyCollection<long> agents, CancellationToken ct)
    {
        var rows = await db.HrReplacementDecisions.AsNoTracking().Where(d => agents.Contains(d.LinkoUserId))
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var taskIds = rows.Select(r => r.TaskId).OfType<Guid>().ToList();
        var actorIds = rows.Select(r => r.CreatedById).Distinct().ToList();
        var tasks = await db.WorkTasks.AsNoTracking().Where(t => taskIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var actors = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return rows.GroupBy(r => r.LinkoUserId).ToDictionary(g => g.Key, g => g.Select(r =>
        {
            var t = r.TaskId is { } tid ? tasks.GetValueOrDefault(tid) : null;
            return new HrReplacementDecisionView(r.Id, r.Action, r.Reason, t?.Id, t?.Title, t?.Status.ToString(), actors.GetValueOrDefault(r.CreatedById),
                r.CreatedAt, r.Year, r.Month);
        }).ToList());
    }

    /// <summary>Действующие заявки на замену по ТП: поданные или одобренные с незакрытой вакансией (последняя — если их несколько).</summary>
    private async Task<Dictionary<long, HrReplacementRequestRef>> RequestsByAgentAsync(IReadOnlyCollection<long> agents, CancellationToken ct)
    {
        var rows = await db.HiringRequests.AsNoTracking()
            .Where(r => r.Kind == HiringRequestKind.Replacement && r.ReplacedLinkoUserId != null && agents.Contains(r.ReplacedLinkoUserId.Value)
                        && (r.Status == HiringRequestStatus.Submitted || r.Status == HiringRequestStatus.Approved))
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new
            {
                r.Id, r.Number, r.Status, r.Source, r.VacancyId, Agent = r.ReplacedLinkoUserId!.Value,
                Vacancy = db.Vacancies.Where(v => v.Id == r.VacancyId).Select(v => new { v.Number, v.Status }).FirstOrDefault(),
            })
            .ToListAsync(ct);
        return rows.Where(r => r.Status == HiringRequestStatus.Submitted || (r.Vacancy is not null && r.Vacancy.Status != VacancyStatus.Closed))
            .GroupBy(r => r.Agent)
            .ToDictionary(g => g.Key, g => g.Select(r => new HrReplacementRequestRef(r.Id, r.Number, r.Status.ToString(), r.Source, r.VacancyId, r.Vacancy?.Number,
                r.Vacancy?.Status.ToString())).First());
    }

    /// <summary>Кандидат текущего окна, видимый пользователю; нет — 404 (агент не на замене или не в охвате).</summary>
    private async Task<(HrReplacementCandidate Candidate, (int Year, int Month) Through)> RequireAsync(HrReplacementAccess access, long agentId, CancellationToken ct)
    {
        if (access.Visibility is not { } visibility)
        {
            throw new FieldForbiddenException("Агенты на замену видны HR и тем, у кого есть доступ к «Продажам».");
        }

        var window = Window();
        var candidate = (await CandidatesAsync(window, visibility, ct)).FirstOrDefault(c => c.AgentId == agentId)
            ?? throw new FieldNotFoundException("Агента нет в списке на замену.");
        return (candidate, window[^1]);
    }

    public async Task<HrReplacementCandidate> KeepAsync(HrReplacementAccess access, long agentId, HrReplacementKeepInput input, CancellationToken ct)
    {
        var reason = string.Join(' ', (input.Reason ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (reason.Length < 3)
        {
            throw new FieldValidationException("Напишите, почему агента оставляют.");
        }

        if (reason.Length > 1000)
        {
            throw new FieldValidationException("Причина — не длиннее 1000 символов.");
        }

        var (candidate, through) = await RequireAsync(access, agentId, ct);
        await SaveAsync(access, candidate, through, HrReplacementActions.Kept, reason, null, ct);
        return await ReloadAsync(access, agentId, ct);
    }

    /// <summary>
    /// Заявка на замену ТП: HR подтверждает предложение OneBase (System — агент сейчас в списке на замену) или руководитель выдвигает своего ТП
    /// (причина обязательна). Заявка — «Заявка на сотрудника» вида «замена» в отделе «Продажи»: должность «Торговый представитель», регион —
    /// регион оргструктуры, причина — выполнение плана по месяцам.
    /// </summary>
    public async Task<HrReplacementRequestRef> RequestAgentAsync(HrReplacementAccess access, long agentId, HrReplacementRequestInput input, CancellationToken ct)
    {
        if (access.Visibility is not { } visibility)
        {
            throw new FieldForbiddenException("Агенты видны HR и тем, у кого есть доступ к «Продажам».");
        }

        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        var window = Window();
        var candidate = (await CandidatesAsync(window, visibility, ct)).FirstOrDefault(c => c.AgentId == agentId);
        string name, reason, region;
        Guid? node;
        if (input.System)
        {
            if (candidate is null)
            {
                throw new FieldNotFoundException("Агента нет в списке на замену.");
            }

            (name, region, node) = (candidate.Name, candidate.OrgNodeTitle ?? candidate.RegionName, candidate.OrgNodeId);
            reason = Description(candidate) + (note is null ? "" : $" {note}");
        }
        else
        {
            if (note is null || note.Length < 3)
            {
                throw new FieldValidationException("Напишите, почему сотрудника нужно заменить.");
            }

            var agent = await AgentMonthsAsync(agentId, visibility, ct) ?? throw new FieldNotFoundException("Агент не найден или не в вашем охвате.");
            var orgRegions = await db.HrOrgNodes.AsNoTracking().Where(n => n.Kind == HrOrgKinds.Region).Select(n => new { n.Id, n.Title }).ToListAsync(ct);
            var match = MatchRegion(agent.Region, orgRegions.Select(n => (n.Id, n.Title)));
            (name, region, node) = (agent.Name, match?.Title ?? agent.Region, match?.Id);
            reason = $"Руководитель предлагает заменить ТП {agent.Name}: {note} Выполнение плана: " +
                     string.Join(", ", agent.Months.Select(m => $"{(m.Execution is { } e ? $"{Math.Round(e * 100)}%" : "нет плана")} ({MonthName(m)})")) + ".";
        }

        var sales = await db.Departments.AsNoTracking().Where(d => d.Code == "sales").Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct)
            ?? throw new FieldValidationException("Нет отдела «Продажи» — заявку не к чему привязать.");
        var rctx = await recruitment.ContextAsync(access.UserId, access.Permissions, ct);
        var view = await recruitment.CreateReplacementRequestAsync(rctx,
            new HiringRequestInput(sales, $"Торговый представитель — {region}", 1, Cut(reason, 1000), null, null, null, null),
            new HiringReplacement(name, agentId, node, input.System ? "system" : "manager"), ct);
        return new HrReplacementRequestRef(view.Id, view.Number, view.Status, view.Source, view.VacancyId, null, null);
    }

    /// <summary>ТП по Linko: имя, регион последнего месяца и выполнение плана за три закрытых месяца и текущий (в пределах видимости).</summary>
    private async Task<(string Name, string Region, IReadOnlyList<HrReplacementMonth> Months)?> AgentMonthsAsync(long agentId, SalesVisibility visibility, CancellationToken ct)
    {
        var rows = new List<(int Year, int Month, AgentExecutionRow? Row)>();
        foreach (var (year, month) in MonthsWithCurrent())
        {
            var analytics = await loader.LoadAsync(year, month, ct);
            rows.Add((year, month, analytics.AgentExecutions(visibility).FirstOrDefault(r => r.AgentId == agentId)));
        }

        var last = rows.LastOrDefault(r => r.Row is not null).Row;
        return last is null ? null : (last.Name, last.RegionName, rows.Select(r => Month(r.Year, r.Month, r.Row)).ToList());
    }

    /// <summary>Три закрытых месяца и текущий.</summary>
    private IReadOnlyList<(int Year, int Month)> MonthsWithCurrent()
    {
        var today = SecondarySales.Today(time.GetUtcNow());
        return [.. Window(), (today.Year, today.Month)];
    }

    private static HrReplacementMonth Month(int year, int month, AgentExecutionRow? r) =>
        new(year, month, r?.PlanKg, Math.Round(r?.FactKg ?? 0, 1), r?.Execution, r?.Visits ?? 0, r?.Orders ?? 0, r?.Revenue ?? 0);

    private static string MonthName(HrReplacementMonth m) => $"{Ru.DateTimeFormat.GetMonthName(m.Month).ToLower(Ru)} {m.Year}";

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    /// <summary>
    /// ТП региона оргструктуры («Нукус» → филиал Linko «Нукус»; регионы без своего филиала — пусто): каждый с выполнением плана по месяцам,
    /// отметкой «на замене» и заявкой. Нет доступа к «Продажам» (не HR) — Available = false.
    /// </summary>
    public async Task<HrRegionPeople> PeopleAsync(HrReplacementAccess access, Guid nodeId, CancellationToken ct)
    {
        var node = await db.HrOrgNodes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == nodeId, ct) ?? throw new FieldNotFoundException("Узел оргструктуры не найден.");
        var rctx = await recruitment.ContextAsync(access.UserId, access.Permissions, ct);
        if (access.Visibility is not { } visibility)
        {
            return new HrRegionPeople(false, "ТП региона видны HR и тем, у кого есть доступ к «Продажам».", [], [], rctx.CanRequest);
        }

        var branches = (await db.SalesRegions.AsNoTracking().Select(r => new { r.Id, r.Name }).ToListAsync(ct))
            .Where(r => MatchRegion(r.Name, [(node.Id, node.Title)]) is not null).ToList();
        if (branches.Count == 0)
        {
            return new HrRegionPeople(true, null, [], [], rctx.CanRequest);
        }

        var ids = branches.Select(b => b.Id).ToHashSet();
        var months = MonthsWithCurrent();
        var byMonth = new List<IReadOnlyDictionary<long, AgentExecutionRow>>();
        foreach (var (year, month) in months)
        {
            var analytics = await loader.LoadAsync(year, month, ct);
            byMonth.Add(analytics.AgentExecutions(visibility).ToDictionary(r => r.AgentId));
        }

        // ТП региона — по региону в текущем месяце, а если в нём ещё нет данных — в последнем закрытом.
        var agentIds = byMonth[^1].Values.Concat(byMonth[^2].Values.Where(r => !byMonth[^1].ContainsKey(r.AgentId)))
            .Where(r => r.RegionId is { } rid && ids.Contains(rid)).Select(r => r.AgentId).Distinct().ToList();
        var candidates = (await CandidatesAsync(Window(), visibility, ct)).Select(c => c.AgentId).ToHashSet();
        var requests = await RequestsByAgentAsync(agentIds, ct);
        var agents = agentIds.Select(id =>
            {
                var last = byMonth[^1].GetValueOrDefault(id) ?? byMonth[^2][id];
                return new HrRegionAgent(id, last.Name, last.IsVacancy, last.RegionName,
                    months.Select((m, i) => Month(m.Year, m.Month, byMonth[i].GetValueOrDefault(id))).ToList(), candidates.Contains(id), requests.GetValueOrDefault(id));
            })
            .OrderBy(a => a.IsVacancy)
            .ThenByDescending(a => a.Proposed)
            .ThenBy(a => a.Name, StringComparer.CurrentCulture)
            .ToList();
        return new HrRegionPeople(true, null, branches.Select(b => b.Name).Order(StringComparer.CurrentCulture).ToList(), agents, rctx.CanRequest);
    }

    /// <summary>
    /// Заявка на замену человека из оргструктуры (PM, РОП, роль, СВР региона): руководитель выдвигает своего сотрудника, HR — любого.
    /// Отдел — отдел директора ветки; должность — роль узла; причина обязательна.
    /// </summary>
    public async Task<HrReplacementRequestRef> RequestNodeAsync(Guid userId, IReadOnlySet<string> permissions, Guid nodeId, HrReplacementRequestInput input, CancellationToken ct)
    {
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        if (note is null || note.Length < 3)
        {
            throw new FieldValidationException("Напишите, почему сотрудника нужно заменить.");
        }

        var nodes = await db.HrOrgNodes.AsNoTracking().ToDictionaryAsync(n => n.Id, ct);
        var node = nodes.GetValueOrDefault(nodeId) ?? throw new FieldNotFoundException("Узел оргструктуры не найден.");
        var person = node.PersonName ?? throw new FieldValidationException(node.Kind == HrOrgKinds.Region
            ? "У региона нет СВР — заменять некого. Откройте вакансию через «Добавить ставку» или «Подбор»."
            : "На ставке нет человека — заменять некого.");
        var department = HrOrgVacancyService.DepartmentOf(nodes, node);
        department ??= await db.Departments.AsNoTracking().Where(d => d.Code == "sales").Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct);
        if (department is null)
        {
            throw new FieldValidationException("У ветки не указан отдел — заявку не к чему привязать.");
        }

        var position = node.Kind == HrOrgKinds.Region ? $"Супервайзер (СВР) — {node.Title}" : node.Title;
        var rctx = await recruitment.ContextAsync(userId, permissions, ct);
        var view = await recruitment.CreateReplacementRequestAsync(rctx,
            new HiringRequestInput(department.Value, Cut(position, 200), 1, Cut($"Руководитель предлагает заменить: {person} ({node.Title}). {note}", 1000), null, null, null, null),
            new HiringReplacement(person, null, node.Id, "manager"), ct);
        return new HrReplacementRequestRef(view.Id, view.Number, view.Status, view.Source, view.VacancyId, null, null);
    }

    public async Task<HrReplacementCandidate> TaskAsync(HrReplacementAccess access, long agentId, HrReplacementTaskInput input, CancellationToken ct)
    {
        var (candidate, through) = await RequireAsync(access, agentId, ct);
        if (input.AssigneeId is { } a && candidate.Assignees.All(x => x.Id != a) && !await db.Users.AnyAsync(u => u.Id == a && u.IsActive, ct))
        {
            throw new FieldValidationException("Исполнитель не найден.");
        }

        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        var description = new StringBuilder(Description(candidate));
        if (note is not null)
        {
            description.Append("\n\n").Append(note);
        }

        description.Append("\n\nРазберитесь с агентом: что мешает выполнять план, нужна ли помощь или замена. Итог напишите в задаче.");
        var wctx = await work.ContextAsync(access.UserId, access.Permissions, ct);
        var today = SecondarySales.Today(time.GetUtcNow());
        var taskId = await work.CreateAsync(wctx, "sales", new WorkTaskInput(
            $"ТП {candidate.Name}: план ниже 30% три месяца подряд",
            description.ToString(),
            input.AssigneeId,
            WorkTaskPriority.High,
            input.DueDate ?? today.AddDays(3)), ct);
        await SaveAsync(access, candidate, through, HrReplacementActions.Task, note, taskId, ct);
        return await ReloadAsync(access, agentId, ct);
    }

    private async Task SaveAsync(HrReplacementAccess access, HrReplacementCandidate candidate, (int Year, int Month) through, string action, string? reason,
        Guid? taskId, CancellationToken ct)
    {
        var decision = new HrReplacementDecision
        {
            LinkoUserId = candidate.AgentId,
            AgentName = candidate.Name,
            Action = action,
            Reason = reason,
            TaskId = taskId,
            Year = through.Year,
            Month = through.Month,
            CreatedById = access.UserId,
            CreatedAt = time.GetUtcNow(),
        };
        db.HrReplacementDecisions.Add(decision);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, access.UserId.ToString(), $"hr.replacement.{action}", "LinkoUser", candidate.AgentId.ToString(),
            new { agent = candidate.Name, reason, task = taskId, through = $"{through.Year:D4}-{through.Month:D2}",
                execution = candidate.Months.Select(m => m.Execution) }, ct);
    }

    private async Task<HrReplacementCandidate> ReloadAsync(HrReplacementAccess access, long agentId, CancellationToken ct) =>
        (await CandidatesAsync(Window(), access.Visibility!, ct)).First(c => c.AgentId == agentId);

    /// <summary>«Замена ТП Иванов: план выполнен на 22% (сентябрь 2026), 18% (октябрь 2026), 25% (ноябрь 2026). Регион …, СВР …».</summary>
    public static string Description(HrReplacementCandidate c)
    {
        var months = string.Join(", ", c.Months.Select(m =>
            $"{(m.Execution is { } e ? Math.Round(e * 100) : 0)}% ({Ru.DateTimeFormat.GetMonthName(m.Month).ToLower(Ru)} {m.Year})"));
        var parts = new List<string> { $"Регион {c.RegionName}" };
        if (c.Supervisor is { } svr)
        {
            parts.Add($"СВР {svr}");
        }

        if (c.DirectionName is { } dir)
        {
            parts.Add(c.Manager is { } pm ? $"{dir} (РМ {pm})" : dir);
        }

        return $"Замена ТП {c.Name}: план выполнен на {months} — три месяца подряд меньше 30%. {string.Join(", ", parts)}.";
    }

    /// <summary>
    /// Регион оргструктуры для филиала Linko по названию: «Андижон» → «Андижан», «Фаргона» → «Фергана · Маргилан», «Ташкент» → «Ташкент город».
    /// Сравниваются согласные (узбекское и русское написание отличаются гласными), «дж» = «ж», «х» = «к», двойные буквы — одна. Это подсказка:
    /// в «Начать подбор» регион можно сменить.
    /// </summary>
    public static (Guid Id, string Title)? MatchRegion(string linkoName, IEnumerable<(Guid Id, string Title)> nodes)
    {
        var key = RegionKey(linkoName);
        if (key.Length < 2)
        {
            return null;
        }

        var parts = nodes.SelectMany(n => n.Title.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => (n.Id, n.Title, Key: RegionKey(p)))).Where(p => p.Key.Length >= 2).ToList();
        // Сначала одинаковые согласные («Бухоро» = «Бухара»), потом начало от трёх букв («Ташкент» → «Ташкент город»), потом две буквы, если
        // длиннее на одну согласную («Денов» → «Денау»): короткие куски («Бука») не перехватывают «Бекобод» и «Бухоро».
        static bool Prefix(string a, string b, int min) => a.Length <= b.Length ? a.Length >= min && b.StartsWith(a, StringComparison.Ordinal)
            : b.Length >= min && a.StartsWith(b, StringComparison.Ordinal);
        foreach (var match in new Func<string, bool>[]
                 {
                     k => k == key,
                     k => Prefix(k, key, 3),
                     k => Prefix(k, key, 2) && Math.Abs(k.Length - key.Length) == 1 && Math.Max(k.Length, key.Length) <= 3,
                 })
        {
            if (parts.FirstOrDefault(p => match(p.Key)) is { Title: not null } hit)
            {
                return (hit.Id, hit.Title);
            }
        }

        return null;
    }

    public static string RegionKey(string name)
    {
        var text = name.ToLower(Ru).Replace('ё', 'е');
        var cut = text.IndexOf('(');
        if (cut >= 0)
        {
            text = text[..cut];
        }

        text = text.Replace("дж", "ж").Replace('х', 'к').Replace('қ', 'к').Replace('ғ', 'г').Replace("ў", "");
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch) || "аеиоуыэюяьъй".Contains(ch))
            {
                continue;
            }

            if (sb.Length == 0 || sb[^1] != ch)
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }
}
