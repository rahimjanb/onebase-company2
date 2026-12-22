using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OneBase.Api.Auth;
using OneBase.Application.Abstractions;
using OneBase.Application.Security;
using OneBase.Domain.Audit;
using OneBase.Domain.Identity;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Настройки → Пользователи и роли → Роли»: свои роли с набором прав и правка прав системных ролей. Правила — RoleRules: системные роли не
/// переименовываются и не удаляются, роль администратора не редактируется, выдать можно только свои права, права своей роли не меняются.
/// Правка сразу действует для всех сотрудников с этой ролью (кэш доступа сбрасывается); всё пишется в журнал аудита с «до/после».
/// Одновременная правка: клиент присылает UpdatedAt, который видел, — роль изменили после этого, ответ 409.
/// </summary>
[ApiController]
[Route("api/users/roles")]
[HasPermission(Permissions.UsersManage)]
public sealed class RolesController(IAppDbContext db, UserAccessCache access, IAuditLogger audit) : ControllerBase
{
    public sealed record RoleInput(string? Name, string? Description, Guid? DepartmentId, IReadOnlyList<string>? Permissions, DateTimeOffset? UpdatedAt = null);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var mine = MyPermissions();
        var myRoles = await MyRolesAsync(ct);
        var roles = await LoadAsync(ct);
        var users = await db.Users.AsNoTracking().SelectMany(u => u.Roles.Select(r => new { r.RoleId, u.IsActive })).ToListAsync(ct);
        var departments = await db.Departments.AsNoTracking().OrderBy(d => d.Name).Select(d => new { d.Id, d.Code, d.Name }).ToListAsync(ct);
        return Ok(new
        {
            Roles = roles.Select(r => new
            {
                r.Id,
                r.Name,
                r.Description,
                r.DepartmentId,
                Department = departments.FirstOrDefault(d => d.Id == r.DepartmentId)?.Name,
                System = RoleRules.IsSystem(r.Name),
                Admin = r.Name == SystemRoles.Admin,
                Permissions = r.Permissions,
                Users = users.Count(u => u.RoleId == r.Id && u.IsActive),
                UsersInactive = users.Count(u => u.RoleId == r.Id && !u.IsActive),
                Own = myRoles.Contains(r.Id),
                Editable = r.Name != SystemRoles.Admin && RoleRules.Normalize(r.Permissions).Known.All(mine.Contains),
                Deletable = RoleRules.CheckDelete(Draft(r), users.Count(u => u.RoleId == r.Id), mine) is null,
                r.UpdatedAt,
            }),
            // Каталог прав по группам; Grantable — право есть у вас (выдать и снять можно только такие). Права выключенных модулей не показываются.
            Permissions = Permissions.All.Where(AppModules.Allows).Select(p => new
            {
                Code = p,
                Label = RoleRules.Label(p),
                Group = RoleRules.GroupOf(p),
                Grantable = mine.Contains(p),
            }),
            RoleRules.Groups,
            Departments = departments,
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create(RoleInput input, CancellationToken ct)
    {
        var mine = MyPermissions();
        var draft = new RoleDraft(input.Name?.Trim() ?? "", Clean(input.Description), input.DepartmentId, input.Permissions ?? []);
        var roles = await LoadAsync(ct);
        var error = RoleRules.Check(draft, null, roles.Select(r => r.Name), mine, ownRole: false) ?? await DepartmentErrorAsync(draft.DepartmentId, ct);
        if (error is not null)
        {
            return BadRequest(new { error });
        }

        var permissions = RoleRules.Normalize(draft.Permissions).Known;
        var role = new Role { Name = draft.Name, Description = draft.Description, DepartmentId = draft.DepartmentId };
        foreach (var code in permissions)
        {
            role.Permissions.Add(new RolePermission { Code = code });
        }

        db.Roles.Add(role);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, User.GetUserId().ToString(), "roles.created", "role", role.Id.ToString(),
            new { after = new { role.Name, role.Description, role.DepartmentId, permissions } }, ct);
        return Ok(new { role.Id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, RoleInput input, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (role is null)
        {
            return NotFound();
        }

        if (input.UpdatedAt is { } seen && role.UpdatedAt is { } changed && changed > seen.AddMilliseconds(1))
        {
            return Conflict(new { error = "Роль уже изменили одновременно с вами — обновите страницу и повторите правку." });
        }

        var mine = MyPermissions();
        var before = new RoleDraft(role.Name, role.Description, role.DepartmentId, role.Permissions.Select(p => p.Code).ToList());
        var draft = new RoleDraft(input.Name?.Trim() ?? "", Clean(input.Description), input.DepartmentId, input.Permissions ?? []);
        var others = (await LoadAsync(ct)).Where(r => r.Id != id).Select(r => r.Name);
        var own = (await MyRolesAsync(ct)).Contains(id);
        var error = RoleRules.Check(draft, before, others, mine, own) ?? await DepartmentErrorAsync(draft.DepartmentId, ct);
        if (error is not null)
        {
            return BadRequest(new { error });
        }

        var permissions = RoleRules.Normalize(draft.Permissions).Known;
        role.Name = draft.Name;
        role.Description = draft.Description;
        role.DepartmentId = draft.DepartmentId;
        foreach (var removed in role.Permissions.Where(p => !permissions.Contains(p.Code)).ToList())
        {
            role.Permissions.Remove(removed);
        }

        foreach (var code in permissions.Where(c => role.Permissions.All(p => p.Code != c)))
        {
            role.Permissions.Add(new RolePermission { RoleId = role.Id, Code = code });
        }

        role.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await InvalidateAsync(role.Id, ct);
        await audit.LogAsync(ActorType.User, User.GetUserId().ToString(), "roles.updated", "role", role.Id.ToString(),
            new
            {
                before = new { before.Name, before.Description, before.DepartmentId, permissions = RoleRules.Normalize(before.Permissions).Known },
                after = new { role.Name, role.Description, role.DepartmentId, permissions },
            }, ct);
        return Ok(new { role.Id, role.UpdatedAt });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (role is null)
        {
            return NotFound();
        }

        var users = await db.Users.CountAsync(u => u.Roles.Any(r => r.RoleId == id), ct);
        var draft = new RoleDraft(role.Name, role.Description, role.DepartmentId, role.Permissions.Select(p => p.Code).ToList());
        if (RoleRules.CheckDelete(draft, users, MyPermissions()) is { } error)
        {
            return BadRequest(new { error });
        }

        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(ActorType.User, User.GetUserId().ToString(), "roles.deleted", "role", id.ToString(),
            new { before = new { role.Name, role.Description, role.DepartmentId, permissions = draft.Permissions } }, ct);
        return NoContent();
    }

    private sealed record Loaded(Guid Id, string Name, string? Description, Guid? DepartmentId, List<string> Permissions, DateTimeOffset? UpdatedAt);

    private static RoleDraft Draft(Loaded r) => new(r.Name, r.Description, r.DepartmentId, r.Permissions);

    private async Task<List<Loaded>> LoadAsync(CancellationToken ct) =>
        (await db.Roles.AsNoTracking()
            .Select(r => new { r.Id, r.Name, r.Description, r.DepartmentId, Permissions = r.Permissions.Select(p => p.Code).ToList(), r.UpdatedAt })
            .ToListAsync(ct))
        .Select(r => new Loaded(r.Id, r.Name, r.Description, r.DepartmentId, RoleRules.Normalize(r.Permissions).Known
            .Concat(r.Permissions.Where(p => !Permissions.All.Contains(p))).ToList(), r.UpdatedAt))
        .OrderBy(r => SystemRoles.OrderOf(r.Name)).ThenBy(r => r.Name)
        .ToList();

    private async Task<HashSet<Guid>> MyRolesAsync(CancellationToken ct)
    {
        var me = User.GetUserId();
        return (await db.Users.AsNoTracking().Where(u => u.Id == me).SelectMany(u => u.Roles.Select(r => r.RoleId)).ToListAsync(ct)).ToHashSet();
    }

    private async Task<string?> DepartmentErrorAsync(Guid? departmentId, CancellationToken ct) =>
        departmentId is { } id && !await db.Departments.AnyAsync(d => d.Id == id, ct) ? "Отдел не найден." : null;

    /// <summary>Новые права роли действуют сразу у всех её сотрудников.</summary>
    private async Task InvalidateAsync(Guid roleId, CancellationToken ct)
    {
        foreach (var userId in await db.Users.AsNoTracking().Where(u => u.Roles.Any(r => r.RoleId == roleId)).Select(u => u.Id).ToListAsync(ct))
        {
            access.Invalidate(userId);
        }
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Свои права и права выключенных модулей (они ни у кого не действуют, но остаются в ролях) — как в UsersController.</summary>
    private HashSet<string> MyPermissions() =>
        User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).Concat(AppModules.DisabledPermissions).ToHashSet();
}
