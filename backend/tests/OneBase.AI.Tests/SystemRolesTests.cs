using OneBase.Application.Security;

namespace OneBase.AI.Tests;

/// <summary>Роли компании: продажи (коммерческий директор и менеджеры направлений), сервис, снабжение и склад, финансы, маркетинг.</summary>
public class SystemRolesTests
{
    private static SystemRoles.Definition Role(string name) => SystemRoles.All.Single(r => r.Name == name);

    [Fact]
    public void Admin_has_every_permission()
    {
        Assert.Equal(Permissions.All.Order(), Role(SystemRoles.Admin).Permissions.Order());
    }

    [Fact]
    public void Director_sees_only_users_and_departments_in_settings_but_all_department_data()
    {
        var director = Role(SystemRoles.Director).Permissions;

        // В «Настройках» директору — «Пользователи и роли», «Отделы» (маршрут заявок снабжения: финансист, директор, лимит) и настройки
        // закупок: процессы и условия оплаты.
        Assert.Equal([Permissions.UsersManage, Permissions.ProcurementSettings, Permissions.ProcurementWorkflow, Permissions.ProcurementTerms],
            SystemRoles.SettingsPermissions.Where(director.Contains));
        Assert.Contains(Permissions.FinanceRead, director);
        Assert.Contains(Permissions.CrmManage, director);
        Assert.Contains(Permissions.ServiceManage, director);
        Assert.Contains(Permissions.IssuesManage, director);
        Assert.DoesNotContain(Permissions.SalesRead, director); // модуль продаж Linko здесь выключен
    }

    [Fact]
    public void Roles_match_the_company_structure()
    {
        Assert.Equal(
        [
            SystemRoles.Admin, SystemRoles.Director, SystemRoles.SalesHead, SystemRoles.EquipmentManager, SystemRoles.ClipsManager,
            SystemRoles.PartsManager, SystemRoles.RawManager, SystemRoles.ServiceHeadRole, SystemRoles.ServiceEngineerRole, SystemRoles.SupplyRole,
            SystemRoles.WarehouseRole, SystemRoles.FinanceRole, SystemRoles.AccountantRole, SystemRoles.MarketingRole, SystemRoles.EmployeeRole,
        ], SystemRoles.All.Select(r => r.Name));

        // Роли выключенных и удалённых блоков не создаются.
        foreach (var gone in new[] { "Продажи", "HR", "Производство", "Лаборатория", "Технолог", "Оператор производства", "Админ 2",
                     SystemRoles.AnalystRole, SystemRoles.SalesRm, SystemRoles.SalesSupervisor })
        {
            Assert.DoesNotContain(SystemRoles.All, r => r.Name == gone);
        }

        // Права ролей — только существующие; ни одна роль не получает права выключенных модулей (продажи Linko, лаборатория).
        Assert.All(SystemRoles.All, r => Assert.All(r.Permissions, p => Assert.Contains(p, Permissions.All)));
        Assert.All(SystemRoles.All.Where(r => r.Name != SystemRoles.Admin), r =>
        {
            Assert.DoesNotContain(Permissions.SalesRead, r.Permissions);
            Assert.DoesNotContain(Permissions.QualityCheck, r.Permissions);
        });
    }

    [Theory]
    [InlineData("sales")]
    [InlineData("service")]
    [InlineData("supply")]
    [InlineData("finance")]
    [InlineData("marketing")]
    public void Every_department_has_roles_without_settings(string department)
    {
        var roles = SystemRoles.All.Where(r => r.DepartmentCode == department).ToList();
        Assert.NotEmpty(roles);
        Assert.All(roles, role =>
        {
            Assert.DoesNotContain(role.Permissions, SystemRoles.SettingsPermissions.Contains);
            Assert.Contains(Permissions.AgentsRun, role.Permissions);
            Assert.Contains(Permissions.ProcurementRequest, role.Permissions); // у сотрудника отдела есть отдел — свои заявки работают
        });
    }

    [Fact]
    public void Sales_head_manages_crm_and_managers_sell_their_own_clients()
    {
        var head = Role(SystemRoles.SalesHead).Permissions;
        Assert.Contains(Permissions.CrmUse, head);
        Assert.Contains(Permissions.CrmManage, head);
        Assert.Contains(Permissions.GoodsManage, head);

        foreach (var manager in new[] { SystemRoles.EquipmentManager, SystemRoles.ClipsManager, SystemRoles.PartsManager, SystemRoles.RawManager })
        {
            var role = Role(manager);
            Assert.Equal("sales", role.DepartmentCode); // попадают в список «Менеджер» клиента, сделки и запроса
            Assert.Contains(Permissions.CrmUse, role.Permissions);
            Assert.DoesNotContain(Permissions.CrmManage, role.Permissions);
            Assert.Contains(Permissions.GoodsRead, role.Permissions);
            Assert.Contains(Permissions.IssuesUse, role.Permissions);
        }

        // Сервисные заявки клиентов принимают менеджеры оборудования и запчастей; цены и минимумы товаров ведёт менеджер запчастей.
        Assert.Contains(Permissions.ServiceUse, Role(SystemRoles.EquipmentManager).Permissions);
        Assert.Contains(Permissions.ServiceUse, Role(SystemRoles.PartsManager).Permissions);
        Assert.DoesNotContain(Permissions.ServiceUse, Role(SystemRoles.ClipsManager).Permissions);
        Assert.Contains(Permissions.GoodsManage, Role(SystemRoles.PartsManager).Permissions);
        Assert.DoesNotContain(Permissions.GoodsManage, Role(SystemRoles.EquipmentManager).Permissions);
    }

    [Fact]
    public void Service_supply_finance_and_marketing_roles_have_their_own_work()
    {
        Assert.Equal("service", Role(SystemRoles.ServiceHeadRole).DepartmentCode);
        Assert.Contains(Permissions.ServiceManage, Role(SystemRoles.ServiceHeadRole).Permissions);
        Assert.Contains(Permissions.ServiceEngineer, Role(SystemRoles.ServiceEngineerRole).Permissions);
        Assert.DoesNotContain(Permissions.ServiceManage, Role(SystemRoles.ServiceEngineerRole).Permissions);
        Assert.DoesNotContain(Permissions.CrmUse, Role(SystemRoles.ServiceEngineerRole).Permissions);

        // Кладовщик пересчитывает склад, но цены и минимумы товаров не меняет.
        var keeper = Role(SystemRoles.WarehouseRole).Permissions;
        Assert.Contains(Permissions.ProcurementWarehouse, keeper);
        Assert.Contains(Permissions.GoodsCount, keeper);
        Assert.DoesNotContain(Permissions.GoodsManage, keeper);

        Assert.Contains(Permissions.FinancePlan, Role(SystemRoles.FinanceRole).Permissions);
        Assert.Contains(Permissions.FinanceRead, Role(SystemRoles.AccountantRole).Permissions);
        Assert.Contains(Permissions.CrmUse, Role(SystemRoles.MarketingRole).Permissions);
        Assert.DoesNotContain(Permissions.CrmManage, Role(SystemRoles.MarketingRole).Permissions);
    }

    [Fact]
    public void Upgrades_name_only_existing_roles_and_permissions()
    {
        Assert.All(SystemRoles.Upgrades, u =>
        {
            Assert.Contains(SystemRoles.All, r => r.Name == u.Role);
            Assert.Contains(u.Permission, Permissions.All);
            Assert.Contains(u.Permission, Role(u.Role).Permissions); // новая база и обновлённая получают одно и то же
        });
    }
}
