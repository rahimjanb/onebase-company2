using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Analytik.Query;
using OneBase.Application.Field;
using OneBase.Domain.Work;

namespace OneBase.Application.Analytik.Business;

public sealed record WorkDepartmentRow(string Department, int Open, int Overdue, int DoneInPeriod, int Blocked, decimal? OnTimePercent);

public sealed record WorkBlock(AnalytikPeriod Period, IReadOnlyList<Kpi> Kpis, IReadOnlyList<WorkDepartmentRow> Departments, IReadOnlyList<string> Notes,
    IReadOnlyList<string> Sources) : IAnalytikBlock;

/// <summary>
/// Аналитика задач для «Аналитика»: задачи по отделам — только управляющему Аналитиком (видимость задач по отделам решает раздел «Задачи»).
/// Только читает.
/// </summary>
public sealed class OperationsAnalytik(IAppDbContext db, TimeProvider clock)
{
    // ---- задачи отделов ----

    /// <summary>Задачи по отделам: только управляющему Аналитиком (видимость задач отделов решает раздел «Задачи»).</summary>
    public async Task<WorkBlock?> WorkAsync(AnalytikPeriod period, AnalytikPrincipal principal, CancellationToken ct)
    {
        if (!principal.Manager)
        {
            return null;
        }

        var today = FieldClock.LocalDate(clock.GetUtcNow());
        var from = FieldClock.DayStartUtc(period.From);
        var to = FieldClock.DayStartUtc(period.To.AddDays(1));
        var tasks = await db.WorkTasks.AsNoTracking().Where(t => t.ArchivedAt == null)
            .Select(t => new { Department = t.Department!.Name, t.Status, t.DueDate, t.CompletedAt, t.IsBlocked })
            .ToListAsync(ct);
        bool Open(WorkTaskStatus s) => s is WorkTaskStatus.New or WorkTaskStatus.InProgress or WorkTaskStatus.Review;
        var rows = tasks.GroupBy(t => t.Department)
            .Select(g =>
            {
                var done = g.Where(t => t.Status == WorkTaskStatus.Done && t.CompletedAt >= from && t.CompletedAt < to).ToList();
                var onTime = done.Count(t => t.DueDate is null || FieldClock.LocalDate(t.CompletedAt!.Value) <= t.DueDate);
                return new WorkDepartmentRow(g.Key, g.Count(t => Open(t.Status)), g.Count(t => Open(t.Status) && t.DueDate < today), done.Count,
                    g.Count(t => Open(t.Status) && t.IsBlocked), done.Count > 0 ? Math.Round((decimal)onTime / done.Count * 100, 1) : null);
            })
            .OrderByDescending(r => r.Overdue).ToList();
        const string src = "OneBase → Задачи";
        var kpis = new List<Kpi>
        {
            Kpi.Of("work.open", "Открытых задач", rows.Sum(r => r.Open), "шт", null, KpiKinds.Fact, src, "/tasks"),
            Kpi.Of("work.overdue", "Просрочено", rows.Sum(r => r.Overdue), "шт", null, KpiKinds.Fact, src, "/tasks"),
            Kpi.Of("work.done", "Выполнено за период", rows.Sum(r => r.DoneInPeriod), "шт", null, KpiKinds.Fact, src, "/tasks"),
        };
        return new WorkBlock(period, kpis, rows, [], [src]);
    }
}
