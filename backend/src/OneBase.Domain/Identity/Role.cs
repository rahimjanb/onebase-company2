using OneBase.Domain.Common;

namespace OneBase.Domain.Identity;

public class Role : Entity
{
    public required string Name { get; set; }
    public string? Description { get; set; }

    /// <summary>Отдел роли: пользователь с этой ролью относится к отделу. null — роль не отдела (администратор, директор).</summary>
    public Guid? DepartmentId { get; set; }
    public Department? Department { get; set; }

    public ICollection<RolePermission> Permissions { get; set; } = [];
    public ICollection<UserRole> Users { get; set; } = [];
}

public class UserRole
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;
}

/// <summary>
/// Добавление права системной роли из SystemRoles.Upgrades, уже применённое к этой роли: при следующих запусках оно не повторяется, поэтому
/// право, снятое в редакторе ролей, не возвращается.
/// </summary>
public class RoleUpgrade
{
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;

    public required string Permission { get; set; }

    public DateTimeOffset AppliedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Код разрешения, выданный роли (например, "files.write"). Список кодов — в Application.Security.Permissions.</summary>
public class RolePermission
{
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;

    public required string Code { get; set; }
}
