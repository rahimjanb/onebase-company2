using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Recruitment;
using OneBase.Application.Security;
using OneBase.Domain.Hr;
using OneBase.Domain.Recruitment;

namespace OneBase.Application.Hr;

/// <summary>Заявка, которая закрывает свободные ставки узла: поданная или одобренная, пока вакансия не закрыта.</summary>
public sealed record HrOrgVacancyRequest(
    Guid Id,
    int Number,
    string Kind,
    string Status,
    int Headcount,
    string? ReplacedName,
    Guid? VacancyId,
    string? VacancyCode,
    string? VacancyStatus,
    string? CreatedBy,
    DateTimeOffset CreatedAt);

/// <summary>
/// Свободные ставки узла оргструктуры. Vacancies — вакансии узла по штатному расписанию; Covered — сколько из них уже в заявках (поданных или
/// с незакрытой вакансией); Free — без заявки. Path — руководители сверху вниз («Коммерческий директор», «РОП …», «PM 1»). Position и City —
/// подсказка для вакансии; CanRequest — пользователь может подать заявку за отдел ветки; AncestorIds — руководители (для перехода из
/// «Оргструктуры» на ветку: PM → вакансии его регионов).
/// </summary>
public sealed record HrOrgVacancyRow(
    Guid NodeId,
    string Kind,
    string Title,
    string? Tag,
    IReadOnlyList<string> Path,
    string? PersonName,
    int Positions,
    int Filled,
    int Vacancies,
    int Covered,
    int Free,
    Guid? DepartmentId,
    string? Department,
    string Position,
    string? City,
    IReadOnlyList<HrOrgVacancyRequest> Requests,
    bool CanRequest,
    IReadOnlyList<Guid> AncestorIds);

/// <summary>
/// «Заявки на сотрудника» → «Вакансии оргструктуры»: все узлы с вакансиями. Available = false — оргструктура пользователю не видна (Reason).
/// CanOpen — HR с правом «Подбор: управление» открывает вакансию сразу; остальные (руководители отделов) подают заявку в HR.
/// </summary>
public sealed record HrOrgVacancies(bool Available, string? Reason, IReadOnlyList<HrOrgVacancyRow> Rows, int Vacancies, int Covered, int Free, bool CanOpen,
    bool CanRequest);

/// <summary>Заявка на свободную ставку: должность, сколько человек (не больше свободных), причина, требования, зарплата, когда нужен.</summary>
public sealed record HrOrgVacancyRequestInput(
    string Position,
    int Headcount,
    string? Reason,
    string? Requirements,
    decimal? SalaryFrom,
    decimal? SalaryTo,
    DateOnly? DesiredStart);

/// <summary>
/// Вакансии оргструктуры в «Заявках на сотрудника»: каждая вакансия штатного расписания (узел с Vacancies &gt; 0) — с тем, сколько из них уже
/// закрыто заявками. Заявка по ставке — обычная заявка на сотрудника (вид «новый», источник «org») с узлом; HR одобряет её с вакансией в
/// «Подборе». Заявок по узлу не больше, чем свободных ставок, — дубли не создаются.
/// </summary>
public sealed class HrOrgVacancyService(IAppDbContext db, RecruitmentService recruitment)
{
    public async Task<HrOrgVacancies> ListAsync(Guid userId, IReadOnlySet<string> permissions, CancellationToken ct)
    {
        var rctx = await recruitment.ContextAsync(userId, permissions, ct);
        var all = rctx.SeesCandidates || permissions.Contains(Permissions.HrRead);
        if (!all && rctx.HeadOf.Count == 0)
        {
            return new HrOrgVacancies(false, "Вакансии оргструктуры видят HR и руководители отделов.", [], 0, 0, 0, false, false);
        }

        var nodes = await db.HrOrgNodes.AsNoTracking().ToListAsync(ct);
        var byId = nodes.ToDictionary(n => n.Id);
        var children = nodes.Where(n => n.ParentId != null).ToLookup(n => n.ParentId!.Value);
        var sales = await SalesDepartmentAsync(ct);
        var departments = await db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var active = await ActiveAsync(null, ct);

        var rows = new List<HrOrgVacancyRow>();

        void Walk(IEnumerable<HrOrgNode> level, List<(Guid Id, string Title)> path, int depth)
        {
            if (depth > 64)
            {
                throw new InvalidOperationException("Оргструктура: цикл в подчинении.");
            }

            foreach (var n in level.OrderBy(x => x.SortOrder).ThenBy(x => x.Title, StringComparer.CurrentCulture))
            {
                var requests = active[n.Id].ToList();
                var department = DepartmentOf(byId, n) ?? sales;
                if ((n.Vacancies > 0 || requests.Count > 0) && (all || (department is { } d && rctx.HeadOf.Contains(d))))
                {
                    var covered = requests.Sum(r => r.Headcount);
                    rows.Add(new HrOrgVacancyRow(n.Id, n.Kind, n.Title, n.Tag, path.Select(p => p.Title).ToList(), n.PersonName, n.Positions, n.Filled, n.Vacancies, covered,
                        Math.Max(0, n.Vacancies - covered), department, department is { } dn ? departments.GetValueOrDefault(dn) : null, PositionOf(n), CityOf(n),
                        requests, department is { } rd && (rctx.CanManage || rctx.HeadOf.Contains(rd)), path.Select(p => p.Id).ToList()));
                }

                Walk(children[n.Id], [.. path, (n.Id, n.Title)], depth + 1);
            }
        }

        Walk(nodes.Where(n => n.ParentId == null), [], 0);
        return new HrOrgVacancies(true, null, rows, rows.Sum(r => r.Vacancies), rows.Sum(r => Math.Min(r.Covered, r.Vacancies)), rows.Sum(r => r.Free),
            rctx.CanManage, rctx.CanRequest);
    }

    /// <summary>
    /// Заявка на свободную ставку узла: руководитель — за свой отдел (отдел директора ветки), HR — за любой. Человек больше, чем свободных
    /// ставок, — отказ со ссылкой на заявки, которые их уже закрывают.
    /// </summary>
    public async Task<HiringRequestView> RequestAsync(Guid userId, IReadOnlySet<string> permissions, Guid nodeId, HrOrgVacancyRequestInput input,
        CancellationToken ct)
    {
        var rctx = await recruitment.ContextAsync(userId, permissions, ct);
        var nodes = await db.HrOrgNodes.AsNoTracking().ToDictionaryAsync(n => n.Id, ct);
        var node = nodes.GetValueOrDefault(nodeId) ?? throw new FieldNotFoundException("Узел оргструктуры не найден.");
        var department = DepartmentOf(nodes, node) ?? await SalesDepartmentAsync(ct)
                         ?? throw new FieldValidationException("У ветки не указан отдел — заявку не к чему привязать.");
        if (!rctx.CanManage && !rctx.HeadOf.Contains(department))
        {
            throw new FieldForbiddenException("Заявку по ставке подаёт руководитель отдела этой ветки или HR.");
        }

        var requests = (await ActiveAsync(nodeId, ct))[nodeId].ToList();
        var free = node.Vacancies - requests.Sum(r => r.Headcount);
        if (free <= 0)
        {
            throw new FieldConflictException(node.Vacancies == 0
                ? $"У «{node.Title}» нет вакансий в штатном расписании. Добавьте вакансию в «Оргструктуре»."
                : $"Все вакансии «{node.Title}» уже в заявках: {string.Join(", ", requests.Select(r => $"№ {r.Number}"))}.");
        }

        if (input.Headcount < 1 || input.Headcount > free)
        {
            throw new FieldValidationException(free == 1
                ? $"У «{node.Title}» свободна одна ставка — заявка на одного человека."
                : $"У «{node.Title}» свободно ставок: {free}. Укажите от 1 до {free} человек.");
        }

        var reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim();
        var path = string.Join(" › ", PathOf(nodes, node).Append(node.Title));
        var full = $"Вакансия оргструктуры: {path} (свободно {free} из {node.Vacancies})." + (reason is null ? string.Empty : $" {reason}");
        return await recruitment.CreateOrgRequestAsync(rctx,
            new HiringRequestInput(department, input.Position, input.Headcount, full.Length <= 1000 ? full : full[..999] + "…", input.Requirements,
                input.SalaryFrom, input.SalaryTo, input.DesiredStart),
            node.Id, ct);
    }

    /// <summary>Действующие заявки по узлам (вид «новый» по ставке или замена с +1 вакансией): поданные или с незакрытой вакансией.</summary>
    private async Task<ILookup<Guid, HrOrgVacancyRequest>> ActiveAsync(Guid? nodeId, CancellationToken ct)
    {
        var query = db.HiringRequests.AsNoTracking().Where(r => r.OrgNodeId != null && r.OrgVacancyAdded
            && (r.Status == HiringRequestStatus.Submitted || r.Status == HiringRequestStatus.Approved));
        if (nodeId is { } id)
        {
            query = query.Where(r => r.OrgNodeId == id);
        }

        var rows = await query
            .Select(r => new
            {
                r.Id, r.Number, r.Kind, r.Status, r.Headcount, r.ReplacedName, r.VacancyId, r.CreatedById, r.CreatedAt, Node = r.OrgNodeId!.Value,
                Vacancy = db.Vacancies.Where(v => v.Id == r.VacancyId).Select(v => new { v.Number, v.Status, v.ArchivedAt }).FirstOrDefault(),
            })
            .ToListAsync(ct);
        var live = rows.Where(r => r.Status == HiringRequestStatus.Submitted
                                   || (r.Vacancy is { } v && v.Status != VacancyStatus.Closed && v.ArchivedAt == null)).ToList();
        var authors = live.Select(r => r.CreatedById).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => authors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return live.OrderBy(r => r.CreatedAt).ToLookup(r => r.Node, r => new HrOrgVacancyRequest(r.Id, r.Number, r.Kind.ToString(), r.Status.ToString(),
            r.Headcount, r.ReplacedName, r.VacancyId, r.Vacancy is { } v ? $"V{v.Number}" : null, r.Vacancy?.Status.ToString(),
            names.GetValueOrDefault(r.CreatedById), r.CreatedAt));
    }

    private async Task<Guid?> SalesDepartmentAsync(CancellationToken ct) =>
        await db.Departments.AsNoTracking().Where(d => d.Code == "sales").Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct);

    /// <summary>Отдел ветки: отдел ближайшего узла вверх (директора управляющей команды), у которого он указан.</summary>
    public static Guid? DepartmentOf(IReadOnlyDictionary<Guid, HrOrgNode> nodes, HrOrgNode node)
    {
        var n = node;
        for (var depth = 0; n is not null && depth <= 64; depth++)
        {
            if (n.DepartmentId is { } d)
            {
                return d;
            }

            n = n.ParentId is { } p ? nodes.GetValueOrDefault(p) : null;
        }

        return null;
    }

    private static IEnumerable<string> PathOf(IReadOnlyDictionary<Guid, HrOrgNode> nodes, HrOrgNode node)
    {
        var path = new List<string>();
        var n = node.ParentId is { } p ? nodes.GetValueOrDefault(p) : null;
        for (var depth = 0; n is not null && depth <= 64; depth++)
        {
            path.Add(n.Title);
            n = n.ParentId is { } pp ? nodes.GetValueOrDefault(pp) : null;
        }

        path.Reverse();
        return path;
    }

    /// <summary>Должность для вакансии: у региона — ТП региона (вакансии региона — ставки ТП), у остальных — роль узла.</summary>
    public static string PositionOf(HrOrgNode node) =>
        node.Kind == HrOrgKinds.Region ? $"Торговый представитель (ТП) — {node.Title}" : node.Title;

    /// <summary>Город вакансии: у региона — первый город из названия («Алмалык · Ахангаран · Ангрен» → «Алмалык»), у остальных — не указан.</summary>
    public static string? CityOf(HrOrgNode node) =>
        node.Kind == HrOrgKinds.Region ? node.Title.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[0] : null;
}
