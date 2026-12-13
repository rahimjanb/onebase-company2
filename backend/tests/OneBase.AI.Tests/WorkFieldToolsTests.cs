using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OneBase.AI.Knowledge;
using OneBase.AI.Tools;
using OneBase.AI.Tools.Data;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Identity;
using OneBase.Domain.Sales;
using OneBase.Domain.Work;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Инструмент задач отделов: схема аргументов, понятные ошибки аргументов, выбор отдела по доступу пользователя. Без базы: ошибки аргументов возникают раньше обращения к сервисам.
/// </summary>
public class WorkFieldToolsTests
{
    private static GetDepartmentTasksTool DepartmentTasks() => new(null!, null!, null!);
    private static DataTool[] All() => [DepartmentTasks()];

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static Task<ToolResult> Run(ITool tool, object args, Guid? user = null) => tool.ExecuteAsync(new ToolContext("sales", user, 0), Json(args));

    [Fact]
    public void Schemas_are_objects_with_typed_and_described_optional_arguments()
    {
        foreach (var tool in All())
        {
            Assert.Matches("^[a-z_]+$", tool.Name);
            Assert.False(string.IsNullOrWhiteSpace(tool.Title));
            Assert.True(tool.Description.Length > 200, $"{tool.Name}: описание слишком короткое");
            Assert.Contains("yyyy-MM-dd", tool.Description);

            var schema = tool.InputSchema;
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.False(schema.TryGetProperty("required", out _), $"{tool.Name}: все аргументы необязательны");
            var properties = schema.GetProperty("properties").EnumerateObject().ToList();
            Assert.Contains(properties, p => p.Name == "limit");
            foreach (var p in properties)
            {
                var type = p.Value.GetProperty("type").GetString();
                Assert.True(type is "string" or "integer", $"{tool.Name}.{p.Name}: тип {type}");
                Assert.False(string.IsNullOrWhiteSpace(p.Value.GetProperty("description").GetString()), $"{tool.Name}.{p.Name}: нет описания");
                if (p.Value.TryGetProperty("enum", out var values))
                {
                    Assert.Equal("string", type);
                    Assert.All(values.EnumerateArray(), v => Assert.Matches("^[a-z_]+$", v.GetString()!));
                }
            }
        }

        Assert.Single(All().Select(t => t.Name).Distinct());
    }

    [Fact]
    public void Enum_codes_and_russian_words_are_accepted()
    {
        foreach (var c in GetDepartmentTasksTool.Statuses)
        {
            Assert.Equal(c.Value, WorkFieldText.Pick(c.Code, "status", default, GetDepartmentTasksTool.Statuses));
        }

        Assert.Equal(GetDepartmentTasksTool.StatusFilter.Overdue, WorkFieldText.Pick("Просроченные", "status", default, GetDepartmentTasksTool.Statuses));
        Assert.Equal(GetDepartmentTasksTool.StatusFilter.Cancelled, WorkFieldText.Pick("отменённые", "status", default, GetDepartmentTasksTool.Statuses));
    }

    [Fact]
    public void Department_tasks_need_the_tasks_section()
    {
        var departments = DepartmentTasks();
        Assert.Equal(KnowledgeSources.WorkTasks, departments.Source);
        Assert.Equal(Permissions.WorkTasks, departments.RequiredPermission); // раздел «Задачи»; отделы внутри проверяет сервис
    }

    [Fact]
    public async Task Wrong_arguments_are_explained_with_allowed_values()
    {
        var status = await Run(DepartmentTasks(), new { status = "срочные" });
        Assert.False(status.Success);
        Assert.Contains("Аргумент status: значения «срочные» нет", status.Content);
        foreach (var code in new[] { "open", "overdue", "done", "cancelled", "all" })
        {
            Assert.Contains(code, status.Content);
        }

        var limit = await Run(DepartmentTasks(), new { limit = 0 });
        Assert.Contains("limit — от 1 до 100", limit.Content);
    }

    [Fact]
    public async Task Nothing_is_read_without_a_user()
    {
        foreach (var tool in All())
        {
            var result = await Run(tool, new { });
            Assert.False(result.Success);
            Assert.Contains("от имени пользователя", result.Content);
        }
    }

    private static DepartmentView Dept(string code, string name, bool hasTasks) =>
        new(Guid.NewGuid(), code, name, hasTasks, hasTasks, hasTasks, 0, 0, 0);

    /// <summary>Сотрудник финансов: задачи видит только своего отдела.</summary>
    private static readonly DepartmentView[] Company =
    [
        Dept("sales", "Продажи", hasTasks: false),
        Dept("supply", "Снабжение", hasTasks: false),
        Dept("finance", "Финансы", hasTasks: true),
        Dept("marketing", "Маркетинг", hasTasks: false),
    ];

    private static string Single(string query) => Assert.Single(GetDepartmentTasksTool.SelectDepartments(Company, query)).Code;

    [Fact]
    public void Department_is_found_by_code_name_or_word_stem()
    {
        Assert.Equal("finance", Single("finance"));
        Assert.Equal("finance", Single("Финансы"));
        Assert.Equal("finance", Single("отдел финансов"));
        Assert.Equal("finance", Single("FIN"));
    }

    [Fact]
    public void Unknown_department_lists_departments()
    {
        var e = Assert.Throws<ToolArgumentException>(() => GetDepartmentTasksTool.SelectDepartments(Company, "склад"));
        Assert.Contains("отдела «склад» нет", e.Message);
        Assert.Contains("finance (Финансы)", e.Message);
        Assert.Contains("marketing (Маркетинг)", e.Message);
    }

    [Fact]
    public void Department_without_access_is_refused_and_left_out_of_overview()
    {
        var e = Assert.Throws<ToolArgumentException>(() => GetDepartmentTasksTool.SelectDepartments(Company, "supply"));
        Assert.Contains("Нет доступа к задачам отдела «Снабжение»", e.Message);
        Assert.Contains("Доступные отделы: finance (Финансы)", e.Message);

        Assert.Equal(new[] { "finance" }, GetDepartmentTasksTool.SelectDepartments(Company, null).Select(d => d.Code));

        var none = Assert.Throws<ToolArgumentException>(() => GetDepartmentTasksTool.SelectDepartments(Company.Where(d => d.Code != "finance").ToList(), null));
        Assert.Contains("нет доступа к задачам ни одного отдела", none.Message);
    }
}

public class WorkFieldDatabaseTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    [PostgresFact]
    public async Task Employee_sees_tasks_of_own_department_only()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var finance = new Department { Code = $"wf-fin-{suffix}", Name = $"Финансы {suffix}" };
        var supply = new Department { Code = $"wf-sup-{suffix}", Name = $"Снабжение {suffix}" };
        var role = new Role { Name = $"Сотрудник {suffix}" };
        role.Permissions.Add(new RolePermission { Code = Permissions.FilesRead });
        var accountant = new User { Login = $"wf-acc-{suffix}", FullName = "Бухгалтер Тестовый", Department = finance };
        accountant.Roles.Add(new UserRole { Role = role });
        var buyer = new User { Login = $"wf-buy-{suffix}", FullName = "Закупщик Тестовый", Department = supply };
        buyer.Roles.Add(new UserRole { Role = role });
        var today = FieldClock.Today;

        using (var seed = fixture.Services.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.Users.AddRange(accountant, buyer);
            db.WorkTasks.AddRange(
                new WorkTask { Department = finance, Title = "Сверка оплат дилеров", AssigneeId = accountant.Id, CreatedById = buyer.Id, DueDate = today.AddDays(-3), Priority = WorkTaskPriority.High },
                new WorkTask
                {
                    Department = finance, Title = "Закрыть акты сентября", AssigneeId = accountant.Id, Status = WorkTaskStatus.Done,
                    CompletedAt = DateTimeOffset.UtcNow.AddDays(-2), Result = "Акты подписаны",
                },
                new WorkTask { Department = supply, Title = "Заказать упаковку", AssigneeId = buyer.Id, DueDate = today.AddDays(-1) });
            await db.SaveChangesAsync();
        }

        using var scope = fixture.Services.CreateScope();
        var tool = ActivatorUtilities.CreateInstance<GetDepartmentTasksTool>(scope.ServiceProvider);
        Task<ToolResult> Ask(User user, object args) => tool.ExecuteAsync(new ToolContext("finance", user.Id, 0), Json(args));

        var own = await Ask(accountant, new { department = finance.Code, status = "all" });
        Assert.True(own.Success, own.Content);
        Assert.Contains("Сверка оплат дилеров", own.Content);
        Assert.Contains("\"overdueDays\":3", own.Content);
        Assert.Contains("Акты подписаны", own.Content);
        Assert.Contains("\"done\":1", own.Content);
        Assert.Contains($"/tasks/{finance.Code}", JsonSerializer.Serialize(own.Sources));

        var foreign = await Ask(accountant, new { department = supply.Code });
        Assert.False(foreign.Success);
        Assert.Contains($"Нет доступа к задачам отдела «{supply.Name}»", foreign.Content);
        Assert.DoesNotContain("упаковку", foreign.Content);

        var overview = await Ask(accountant, new { status = "all" });
        Assert.True(overview.Success, overview.Content);
        Assert.Contains("Сверка оплат дилеров", overview.Content);
        Assert.DoesNotContain("упаковку", overview.Content);
        Assert.Contains(supply.Name, overview.Content); // отдел назван среди недоступных — без задач

        var mine = await Ask(accountant, new { assignee = "me", status = "overdue" });
        Assert.Contains("\"mine\":true", mine.Content);

        var buyerView = await Ask(buyer, new { status = "overdue" });
        Assert.True(buyerView.Success, buyerView.Content);
        Assert.Contains("Заказать упаковку", buyerView.Content);
        Assert.DoesNotContain("Сверка оплат", buyerView.Content);
    }
}
