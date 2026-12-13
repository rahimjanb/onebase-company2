using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Справочники CRM по умолчанию и права товаров — без базы.</summary>
public class CompanyAccessRulesTests
{
    [Fact]
    public void Default_dictionaries_cover_every_kind_with_the_company_directions_and_manufacturers()
    {
        var kinds = CrmService.DictionaryDefaults.Select(d => d.Kind).ToList();
        Assert.Equal(Enum.GetValues<CrmDictionaryKind>().Order(), kinds.Order());
        Assert.All(CrmService.DictionaryDefaults, d => Assert.NotEmpty(d.Names));
        Assert.Equal(["Оборудование", "Клипсы и петли", "Запчасти", "Сервис", "Курица"],
            CrmService.DictionaryDefaults.Single(d => d.Kind == CrmDictionaryKind.Direction).Names);
        Assert.Equal(["REX", "ULMA", "Tipper Tie", "Marel", "ТехноКлип"], CrmService.DictionaryDefaults.Single(d => d.Kind == CrmDictionaryKind.Manufacturer).Names);
    }

    [Fact]
    public void Stock_counts_need_the_count_or_manage_right_and_settings_only_manage()
    {
        var keeper = CrmService.GoodsContextOf(Guid.NewGuid(), new HashSet<string> { Permissions.GoodsRead, Permissions.GoodsCount });
        Assert.Equal((false, true), (keeper.Manages, keeper.Counts));
        var head = CrmService.GoodsContextOf(Guid.NewGuid(), new HashSet<string> { Permissions.GoodsRead, Permissions.GoodsManage });
        Assert.Equal((true, true), (head.Manages, head.Counts));
        var viewer = CrmService.GoodsContextOf(Guid.NewGuid(), new HashSet<string> { Permissions.GoodsRead });
        Assert.Equal((false, false), (viewer.Manages, viewer.Counts));
        Assert.Contains(Permissions.GoodsCount, UserSections.Find(UserSections.Goods)!.Permissions);
        Assert.Contains(Permissions.GoodsCount, Permissions.All);
    }
}

/// <summary>Кого предлагают в полях «Менеджер» и «Ответственный», кто становится менеджером новой записи, кто ведёт пересчёт склада.</summary>
public class CompanyAccessDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private async Task<Guid> DepartmentAsync(string code, string name)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        if (await db.Departments.FirstOrDefaultAsync(d => d.Code == code) is { } existing)
        {
            return existing.Id;
        }

        var department = new Department { Code = code, Name = name };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.Id;
    }

    /// <summary>Пользователь с ролью из этих прав; отдел — у роли (как у ролей компании) или в карточке пользователя.</summary>
    private async Task<User> UserAsync(string name, Guid? roleDepartment, string[] permissions, Guid? userDepartment = null, bool active = true,
        string? roleName = null)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var user = new User { Login = $"ca-{Guid.NewGuid():N}"[..20], FullName = $"{name} {Guid.NewGuid():N}"[..30], DepartmentId = userDepartment, IsActive = active };
        if (permissions.Length > 0)
        {
            var role = roleName is not null && await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Name == roleName) is { } named
                ? named
                : new Role { Name = roleName ?? $"Роль {Guid.NewGuid():N}"[..30], DepartmentId = roleDepartment };
            foreach (var code in permissions.Where(c => role.Permissions.All(p => p.Code != c)))
            {
                role.Permissions.Add(new RolePermission { Code = code });
            }

            user.Roles.Add(new UserRole { Role = role });
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [PostgresFact]
    public async Task Manager_lists_offer_sales_people_and_crm_heads_only()
    {
        var sales = await DepartmentAsync("sales", "Продажи");
        var service = await DepartmentAsync("service", "Сервис");
        var manager = await UserAsync("Менеджер", sales, [Permissions.CrmUse, Permissions.GoodsRead]);
        var inCard = await UserAsync("Менеджер по карточке", null, [Permissions.CrmUse], userDepartment: sales);
        var head = await UserAsync("Коммерческий директор", null, [Permissions.CrmUse, Permissions.CrmManage]);
        var serviceHead = await UserAsync("Руководитель сервиса", service, [Permissions.CrmUse, Permissions.ServiceManage]);
        var accountant = await UserAsync("Бухгалтер", sales, [Permissions.FinanceRead]);
        var fired = await UserAsync("Уволенный менеджер", sales, [Permissions.CrmUse], active: false);
        var admin = await UserAsync("Администратор", null, Permissions.All.ToArray(), roleName: SystemRoles.Admin);

        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var ids = (await crm.ManagerOptionsAsync(default)).Select(m => m.Id).ToHashSet();
        Assert.Contains(manager.Id, ids);
        Assert.Contains(inCard.Id, ids);
        Assert.Contains(head.Id, ids);
        Assert.DoesNotContain(serviceHead.Id, ids);
        Assert.DoesNotContain(accountant.Id, ids);
        Assert.DoesNotContain(fired.Id, ids);
        Assert.DoesNotContain(admin.Id, ids);

        // Та же выборка — в данных форм CRM (клиент, сделка, отгрузка, запрос, партия, план KPI).
        Assert.Equal(ids, (await crm.FormAsync(new CrmContext(manager.Id, false), default)).Managers.Select(m => m.Id).ToHashSet());
    }

    [PostgresFact]
    public async Task New_records_get_their_author_as_manager_only_when_the_author_sells()
    {
        var sales = await DepartmentAsync("sales", "Продажи");
        var service = await DepartmentAsync("service", "Сервис");
        var manager = await UserAsync("Менеджер", sales, [Permissions.CrmUse]);
        var serviceHead = await UserAsync("Руководитель сервиса", service, [Permissions.CrmUse, Permissions.ServiceManage]);
        var admin = await UserAsync("Администратор", null, Permissions.All.ToArray(), roleName: SystemRoles.Admin);
        var s = Guid.NewGuid().ToString("N")[..6];
        CrmClientInput Client(string name, Guid? managerId = null) =>
            new(name, null, null, null, null, null, null, managerId, null, null, null, null, null, null, null, null);

        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        async Task<Guid?> ManagerOf(Guid id) => (await crm.GetClientAsync(new CrmContext(manager.Id, true), id, default)).Manager?.Id;

        Assert.Equal(manager.Id, await ManagerOf(await crm.CreateClientAsync(new CrmContext(manager.Id, false), Client($"Колбасный цех {s}"), default)));
        // Руководитель сервиса и администратор заводят клиента без менеджера — его назначит руководитель продаж.
        Assert.Null(await ManagerOf(await crm.CreateClientAsync(new CrmContext(serviceHead.Id, false), Client($"Мясокомбинат {s}"), default)));
        Assert.Null(await ManagerOf(await crm.CreateClientAsync(new CrmContext(admin.Id, true), Client($"Птицефабрика {s}"), default)));
        // Сотрудник не из продаж может взять клиента на себя явно, назначить другого — нет.
        Assert.Equal(serviceHead.Id,
            await ManagerOf(await crm.CreateClientAsync(new CrmContext(serviceHead.Id, false), Client($"Цех {s}", serviceHead.Id), default)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            crm.CreateClientAsync(new CrmContext(serviceHead.Id, false), Client($"Чужой {s}", manager.Id), default));
    }

    [PostgresFact]
    public async Task Issue_owners_are_people_who_can_open_the_manage_section()
    {
        var participant = await UserAsync("Финансист", null, [Permissions.IssuesUse, Permissions.FinanceRead]);
        var director = await UserAsync("Директор", null, [Permissions.IssuesUse, Permissions.IssuesManage]);
        var engineer = await UserAsync("Инженер", null, [Permissions.ServiceUse]);
        var admin = await UserAsync("Администратор", null, Permissions.All.ToArray(), roleName: SystemRoles.Admin);

        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var ids = (await crm.IssueOptionsAsync(new IssueContext(director.Id, true), default)).Users.Select(u => u.Id).ToHashSet();
        Assert.Contains(participant.Id, ids);
        Assert.Contains(director.Id, ids);
        Assert.DoesNotContain(engineer.Id, ids);
        Assert.DoesNotContain(admin.Id, ids);
    }

    [PostgresFact]
    public async Task Warehouse_keeper_counts_stock_but_cannot_change_item_settings()
    {
        var keeper = await UserAsync("Кладовщик", null, [Permissions.GoodsRead, Permissions.GoodsCount]);
        var viewer = await UserAsync("Менеджер", null, [Permissions.GoodsRead]);
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var keeperCtx = CrmService.GoodsContextOf(keeper.Id, new HashSet<string> { Permissions.GoodsRead, Permissions.GoodsCount });
        var viewerCtx = CrmService.GoodsContextOf(viewer.Id, new HashSet<string> { Permissions.GoodsRead });

        var count = await crm.CreateCountAsync(keeperCtx, new GoodsCountInput(Fill: false, Comment: "Пересчёт кладовщика"), default);
        Assert.True((await crm.GetCountAsync(keeperCtx, count, default)).CanEdit);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateCountAsync(viewerCtx, new GoodsCountInput(Fill: false), default));
        await Assert.ThrowsAsync<FieldForbiddenException>(() =>
            crm.SaveGoodsSettingsAsync(keeperCtx, "item-1", new GoodsSettingsInput(), default));
    }
}
