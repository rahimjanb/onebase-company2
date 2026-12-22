using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OneBase.Application.Security;
using OneBase.Domain.AI;
using OneBase.Domain.Identity;
using OneBase.Domain.Sales;

namespace OneBase.Infrastructure.Persistence;

/// <summary>Применяет миграции и создаёт базовые данные: отделы, роли (SystemRoles), первого администратора, гранты агентов.</summary>
public static class DbSeeder
{
    public const string AdminRole = SystemRoles.Admin;

    /// <summary>Отделы компании: продажи, сервис (инженеры и плановое ТО), снабжение и склад, финансы и бухгалтерия, маркетинг.</summary>
    private static readonly (string Code, string Name)[] Departments =
    [
        ("sales", "Продажи"),
        ("service", "Сервис"),
        ("supply", "Снабжение"),
        ("finance", "Финансы"),
        ("marketing", "Маркетинг"),
    ];

    /// <summary>
    /// Коды агентов, которым выдаётся инструмент delegate_to_agent (Agent-to-Agent): директор и AI-агенты отделов (AgentDefaults).
    /// У сервиса своего AI-агента нет — его вопросы ведут агенты продаж и снабжения.
    /// </summary>
    private static readonly string[] AgentCodes = ["director", "sales", "finance", "supply", "marketing"];

    public static async Task SeedAsync(IServiceProvider rootServices, CancellationToken cancellationToken = default)
    {
        using var scope = rootServices.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OneBaseDbContext>();
        var config = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbSeeder));

        await db.Database.MigrateAsync(cancellationToken);

        foreach (var (code, name) in Departments)
        {
            if (!await db.Departments.AnyAsync(d => d.Code == code, cancellationToken))
            {
                db.Departments.Add(new Department { Code = code, Name = name });
            }
        }

        await db.SaveChangesAsync(cancellationToken); // отделы нужны ролям ниже
        var departments = await db.Departments.ToDictionaryAsync(d => d.Code, d => d.Id, cancellationToken);

        // Роли: недостающие создаются с правами по умолчанию; у администратора всегда все права.
        // Права уже созданных ролей (кроме администратора) не перезаписываются.
        Role? admin = null;
        foreach (var definition in SystemRoles.All)
        {
            var isAdmin = definition.Name == SystemRoles.Admin;
            var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Name == definition.Name, cancellationToken);
            if (role is null && isAdmin)
            {
                role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Name == SystemRoles.LegacyAdmin, cancellationToken);
                if (role is not null)
                {
                    role.Name = SystemRoles.Admin;
                }
            }

            var created = role is null;
            if (role is null)
            {
                role = new Role { Name = definition.Name };
                db.Roles.Add(role);
            }

            role.Description ??= definition.Description;
            if (isAdmin)
            {
                role.Description = definition.Description;
            }

            if (definition.DepartmentCode is { } code && role.DepartmentId is null && departments.TryGetValue(code, out var departmentId))
            {
                role.DepartmentId = departmentId;
            }

            if (created || isAdmin)
            {
                foreach (var permission in definition.Permissions.Except(role.Permissions.Select(p => p.Code)))
                {
                    role.Permissions.Add(new RolePermission { Code = permission });
                }
            }

            if (isAdmin)
            {
                admin = role;
            }
        }

        await ApplyRoleUpgradesAsync(db, cancellationToken);

        foreach (var agent in AgentCodes)
        {
            if (!await db.AgentToolGrants.AnyAsync(g => g.AgentCode == agent && g.ToolName == "delegate_to_agent", cancellationToken))
            {
                db.AgentToolGrants.Add(new AgentToolGrant { AgentCode = agent, ToolName = "delegate_to_agent" });
            }
        }

        await SeedProcurementAsync(db, cancellationToken);

        // Справочники CRM (направления, сегменты, источники, регионы, причины проигрыша, производители) — при первом запуске, чтобы в формах
        // клиента и сделки было что выбрать. Дальше их ведёт руководитель продаж: удалённые значения не возвращаются.
        if (!await db.CrmDictionary.AnyAsync(cancellationToken))
        {
            await OneBase.Application.Crm.CrmService.AddDictionaryDefaultsAsync(db, cancellationToken);
        }

        var targetKeys = await db.SalesTargets.Select(t => t.Key).ToListAsync(cancellationToken);
        foreach (var (key, value) in SalesTargetKeys.Defaults.Where(t => !targetKeys.Contains(t.Key)))
        {
            db.SalesTargets.Add(new SalesTarget { Key = key, Value = value });
        }

        // Seed:AdminEmail — логин первого администратора (если похож на почту — и почта).
        var login = config["Seed:AdminEmail"]?.Trim().ToLowerInvariant();
        var password = config["Seed:AdminPassword"];
        if (!string.IsNullOrEmpty(login) && !string.IsNullOrEmpty(password)
            && !await db.Users.AnyAsync(u => u.Login == login || u.Email == login, cancellationToken))
        {
            var user = new User
            {
                Login = login,
                Email = login.Contains('@') ? login : null,
                FirstName = "Administrator",
                FullName = "Administrator",
                Position = SystemRoles.Admin,
            };
            user.PasswordHash = services.GetRequiredService<IPasswordHasher<User>>().HashPassword(user, password);
            user.Roles.Add(new UserRole { Role = admin! });
            db.Users.Add(user);
            logger.LogInformation("Создан первый администратор");
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Категории закупок из ТЗ снабжения (дальше настраиваются в разделе «Заявки»).</summary>
    private static readonly (string Code, string Name)[] ProcurementCategories =
    [
        ("components", "Комплектующие"),
        ("equipment", "Оборудование"),
        ("spare_parts", "Запасные части"),
        ("tools", "Инструменты"),
        ("office_equipment", "Офисная техника"),
        ("furniture", "Мебель"),
        ("stationery", "Канцелярия"),
        ("it_equipment", "IT-оборудование"),
        ("household", "Хозяйственные товары"),
        ("logistics", "Транспорт и логистика"),
        ("services", "Услуги"),
        ("marketing", "Маркетинговые материалы"),
        ("other", "Прочие расходы"),
    ];

    private static readonly (string Code, string Name)[] ProcurementUnits =
    [
        ("шт", "штука"), ("кг", "килограмм"), ("г", "грамм"), ("т", "тонна"), ("л", "литр"), ("м", "метр"), ("м²", "квадратный метр"),
        ("м³", "кубический метр"), ("упак", "упаковка"), ("пачка", "пачка"), ("коробка", "коробка"), ("рулон", "рулон"), ("компл", "комплект"),
        ("услуга", "услуга"),
    ];

    /// <summary>
    /// Справочники снабжения: центральный склад, настройки, недостающие категории (по коду; категория с таким же названием, добавленная вручную, не дублируется)
    /// и единицы измерения. Переименованные и отключённые категории не трогаются.
    /// </summary>
    /// <summary>
    /// Новые права существующих ролей (SystemRoles.Upgrades) — каждое к роли один раз (RoleUpgrades): право, снятое потом в редакторе ролей,
    /// при следующем запуске не возвращается. Сохраняет вызывающий.
    /// </summary>
    public static async Task ApplyRoleUpgradesAsync(OneBaseDbContext db, CancellationToken cancellationToken)
    {
        var applied = (await db.RoleUpgrades.Select(u => new { u.RoleId, u.Permission }).ToListAsync(cancellationToken))
            .Select(u => (u.RoleId, u.Permission)).ToHashSet();
        foreach (var (roleName, permission) in SystemRoles.Upgrades)
        {
            var role = db.Roles.Local.FirstOrDefault(r => r.Name == roleName)
                       ?? await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Name == roleName, cancellationToken);
            if (role is null || !applied.Add((role.Id, permission)))
            {
                continue;
            }

            if (role.Permissions.All(p => p.Code != permission))
            {
                role.Permissions.Add(new RolePermission { Code = permission });
            }

            db.RoleUpgrades.Add(new RoleUpgrade { RoleId = role.Id, Permission = permission });
        }
    }

    public static async Task SeedProcurementAsync(OneBaseDbContext db, CancellationToken ct)
    {
        var categories = await db.ProcurementCategories.Select(c => new { c.Code, c.Name }).ToListAsync(ct);
        var codes = categories.Select(c => c.Code).OfType<string>().ToHashSet();
        var names = categories.Select(c => c.Name.ToLowerInvariant()).ToHashSet();
        for (var i = 0; i < ProcurementCategories.Length; i++)
        {
            var (code, name) = ProcurementCategories[i];
            if (!codes.Contains(code) && !names.Contains(name.ToLowerInvariant()))
            {
                db.ProcurementCategories.Add(new OneBase.Domain.Procurement.ProcurementCategory { Code = code, Name = name, SortOrder = (i + 1) * 10 });
            }
        }

        // Центральный склад и настройки (допуск без повторного согласования — 0 %): создаются один раз, дальше настраиваются.
        if (!await db.ProcurementWarehouses.AnyAsync(ct))
        {
            db.ProcurementWarehouses.Add(new OneBase.Domain.Procurement.ProcurementWarehouse { Code = "central", Name = "Центральный склад", IsDefault = true });
        }

        if (!await db.ProcurementSettings.AnyAsync(ct))
        {
            db.ProcurementSettings.Add(new OneBase.Domain.Procurement.ProcurementSettings());
        }

        var units = await db.ProcurementUnits.Select(u => u.Code).ToListAsync(ct);
        for (var i = 0; i < ProcurementUnits.Length; i++)
        {
            var (code, name) = ProcurementUnits[i];
            if (!units.Contains(code))
            {
                db.ProcurementUnits.Add(new OneBase.Domain.Procurement.ProcurementUnit { Code = code, Name = name, SortOrder = i + 1 });
            }
        }

        await db.SaveChangesAsync(ct);

        // Настраиваемые закупки: виды документов, шаблоны оплаты, правило согласования, типы с процессами, уведомления о сроках — один раз.
        var directorLimit = await db.ProcurementSettings.Select(s => (decimal?)s.DirectorLimit).FirstOrDefaultAsync(ct)
            ?? OneBase.Domain.Procurement.ProcurementSettings.DefaultDirectorLimit;
        await OneBase.Application.Procurement.Setup.ProcurementSetupDefaults.SeedAsync(db, directorLimit, ct);
    }
}
