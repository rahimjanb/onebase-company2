using OneBase.AI.Work;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Work;

namespace OneBase.AI.Tests;

/// <summary>
/// «Мой день» — чистые правила: срок задачи со временем; личная эффективность; разбор плана от AI (только ссылки и числа из входа); роль «Сотрудник».
/// </summary>
public class MyDayTests
{
    [Fact]
    public void Due_time_makes_a_task_overdue_the_same_day()
    {
        var today = new DateOnly(2026, 10, 31);
        Assert.True(WorkTaskService.IsOverdue(WorkTaskStatus.InProgress, today, new TimeOnly(15, 0), today, new TimeOnly(15, 0)));
        Assert.False(WorkTaskService.IsOverdue(WorkTaskStatus.InProgress, today, new TimeOnly(15, 0), today, new TimeOnly(14, 59)));
        // Без времени — до конца дня.
        Assert.False(WorkTaskService.IsOverdue(WorkTaskStatus.New, today, null, today, new TimeOnly(23, 59)));
        Assert.True(WorkTaskService.IsOverdue(WorkTaskStatus.Review, today.AddDays(-1), null, today, new TimeOnly(0, 1)));
        Assert.False(WorkTaskService.IsOverdue(WorkTaskStatus.Done, today.AddDays(-3), null, today, new TimeOnly(12, 0)));
    }

    [Fact]
    public void Efficiency_counts_on_time_by_submission_and_weeks_by_completion()
    {
        var monday = new DateOnly(2026, 9, 21);
        DateTimeOffset Local(int month, int day, int hour) => new(2026, month, day, hour, 0, 0, TimeSpan.FromHours(5));
        var done = new List<WorkTaskService.MyDone>
        {
            // Сдал на проверку 30.10 в 14:00 при сроке «30.10 до 15:00», принят 31.10 — в срок.
            new(Local(10, 31, 10), Local(10, 30, 14), new DateOnly(2026, 10, 30), new TimeOnly(15, 0)),
            // Выполнен без проверки 29.10, срок 28.10 — не в срок.
            new(Local(10, 29, 12), null, new DateOnly(2026, 10, 28), null),
            // Без срока — в процент не входит.
            new(Local(10, 27, 12), null, null, null),
            new(Local(10, 20, 12), null, new DateOnly(2026, 10, 25), null),
        };

        var e = WorkTaskService.Efficiency(done, monday);

        Assert.Equal((2, 3, 67), (e.OnTime, e.ClosedWithDue, e.OnTimePct!.Value));
        Assert.Equal(6, e.Weeks.Count);
        Assert.Equal(3, e.DoneThisWeek);
        Assert.Equal(1, e.DoneLastWeek);
        Assert.Equal(44, e.Weeks[^1].Number);
        Assert.Null(WorkTaskService.Efficiency([new(Local(10, 27, 12), null, null, null)], monday).OnTimePct);
    }

    private static DailyPlanService.PlanInput Input() => new(
        """{"tasks":[{"ref":"t1","title":"Отчёт","dueTime":"15:00"}],"counts":{"open":4}}""",
        new Dictionary<string, string> { ["t1"] = "/tasks/task/1", ["e1"] = "/calendar?date=2026-11-02&event=2" },
        new HashSet<string> { "15", "00", "4" },
        "hash",
        false);

    [Fact]
    public void Plan_keeps_only_grounded_items_with_links_from_the_input()
    {
        const string answer = """
            ```json
            {"items":[
              {"text":"Начните с отчёта — срок сегодня в 15:00","tone":"warning","ref":"t1"},
              {"text":"Обновите статусы 4 задач","tone":"info","ref":"zz"},
              {"text":"Закройте 7 задач до вечера","tone":"danger","ref":"t1"},
              {"text":"Встреча 2 ноября","tone":"loud","ref":"e1"},
              {"text":"Четвёртая","tone":"info","ref":null}
            ]}
            ```
            """;

        var items = DailyPlanService.Parse(answer, Input());

        Assert.Equal(3, items.Count);
        Assert.Equal(new DailyPlanItem("Начните с отчёта — срок сегодня в 15:00", "warning", "/tasks/task/1"), items[0]);
        // Ссылки не на объект входа — без ссылки; число, которого нет во входе (7), — рекомендация отброшена; тон не из списка — info.
        Assert.Null(items[1].Href);
        Assert.Equal(("info", "/calendar?date=2026-11-02&event=2"), (items[2].Tone, items[2].Href));
        Assert.Empty(DailyPlanService.Parse("Просто текст", Input()));
    }

    [Fact]
    public void Employee_role_has_tasks_files_and_consultant_without_management()
    {
        var role = SystemRoles.All.Single(r => r.Name == SystemRoles.EmployeeRole);
        Assert.Null(role.DepartmentCode);
        // Свои заявки на закупку (раздел «Заявки») — у всех сотрудников; все заявки компании — нет.
        Assert.Equal(new[] { Permissions.AgentsRun, Permissions.FilesRead, Permissions.FilesWrite, Permissions.WorkTasks, Permissions.ProcurementRequest }.Order(),
            role.Permissions.Order());
        Assert.DoesNotContain(Permissions.ProcurementRead, role.Permissions);
        Assert.DoesNotContain(Permissions.UsersManage, role.Permissions);
    }

    [Fact]
    public void Calendar_audience_rules()
    {
        var employee = new WorkContext(Guid.NewGuid(), new HashSet<string> { Permissions.WorkTasks }, Guid.NewGuid());
        var head = employee with { HeadOf = new HashSet<Guid> { employee.DepartmentId!.Value } };
        var management = employee with { Permissions = new HashSet<string> { Permissions.UsersManage } };
        Assert.False(CalendarService.CanAddForEveryone(employee));
        Assert.False(CalendarService.CanAddForDepartment(employee, employee.DepartmentId!.Value));
        Assert.True(CalendarService.CanAddForDepartment(head, employee.DepartmentId!.Value));
        Assert.True(CalendarService.CanAddForEveryone(management));
        var e = new CalendarEvent { Title = "x", CreatedById = employee.UserId };
        Assert.True(CalendarService.CanEdit(employee, e));
        Assert.False(CalendarService.CanEdit(head with { UserId = Guid.NewGuid() }, e));
    }
}
