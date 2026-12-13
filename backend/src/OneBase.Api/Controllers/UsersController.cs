using System.Security.Claims;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OneBase.Api.Auth;
using OneBase.Application.Abstractions;
using OneBase.Application.Security;
using OneBase.Domain.Audit;
using OneBase.Domain.Identity;

namespace OneBase.Api.Controllers;

/// <summary>
/// «Настройки → Пользователи и роли». Удаления нет — сотрудника отключают (вход закрывается, история остаётся).
/// Назначать роль и менять пользователя можно, только если у вас есть все права этой роли (и текущей роли пользователя):
/// директор не выдаст себе или другим права администратора и не изменит администратора. Разделы (UserSections) и права в разделах отделов
/// и настройках (UserRights) отмечаются галочками: роль подставляет свои, выдать можно только то, что есть у вас; совпали с ролью —
/// хранится «как у роли» (null). Свои разделы и права изменить нельзя.
/// </summary>
[ApiController]
[Route("api/users")]
[HasPermission(Permissions.UsersManage)]
public sealed partial class UsersController(
    IAppDbContext db,
    IPasswordHasher<User> hasher,
    UserAccessCache access,
    IAuditLogger audit,
    OneBase.Application.Sales.Access.SalesScopeAdmin? salesScopes = null) : ControllerBase
{
    public const int MinPasswordLength = 8;

    public sealed record UserInput(
        string? Login,
        string? FirstName,
        string? LastName,
        string? Email,
        string? Phone,
        string? Position,
        Guid? RoleId,
        string? Password,
        bool IsActive = true,
        IReadOnlyList<string>? Sections = null,
        Guid? DepartmentId = null,
        IReadOnlyList<string>? Rights = null,
        /// <summary>Регионы РМ / супервайзера продаж (роли «РМ», «Супервайзер продаж»): что пользователь видит в «Продажах». Другим ролям не нужны.</summary>
        IReadOnlyList<Guid>? SalesRegionIds = null);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var mine = MyPermissions();
        var roles = await RolesAsync(ct);
        var users = await db.Users.AsNoTracking()
            .Include(u => u.Roles)
            .AsSplitQuery()
            .OrderBy(u => u.LastName).ThenBy(u => u.FirstName).ThenBy(u => u.Login)
            .ToListAsync(ct);
        var departments = await db.Departments.AsNoTracking().OrderBy(d => d.Name).Select(d => new { d.Id, d.Code, d.Name }).ToListAsync(ct);
        // Последний вход — самый поздний сеанс входа (на любом устройстве); «в сети» — запрос за последние минуты (UserActivity).
        var logins = await db.UserSessions.AsNoTracking().GroupBy(s => s.UserId).Select(g => new { g.Key, Last = g.Max(s => s.CreatedAt) })
            .ToDictionaryAsync(x => x.Key, x => x.Last, ct);
        var onlineSince = DateTimeOffset.UtcNow - UserActivity.Online;
        var shownRights = UserRights.All.Where(x => AppModules.Allows(x.Key) && (x.Needs is null || AppModules.Allows(x.Needs))).ToList();

        return Ok(new
        {
            Users = users.Select(u =>
            {
                var userRoles = roles.Where(r => u.Roles.Any(ur => ur.RoleId == r.Id)).ToList();
                var effective = UserSections.Effective(userRoles.SelectMany(r => r.Permissions), u.Sections, u.Rights);
                return new
                {
                    u.Id,
                    u.Login,
                    u.FirstName,
                    u.LastName,
                    u.FullName,
                    u.Email,
                    u.Phone,
                    u.Position,
                    u.IsActive,
                    u.CreatedAt,
                    u.LastSeenAt,
                    Online = u.IsActive && u.LastSeenAt >= onlineSince,
                    LastLoginAt = logins.TryGetValue(u.Id, out var login) ? login : (DateTimeOffset?)null,
                    RoleId = userRoles.FirstOrDefault()?.Id,
                    RoleName = userRoles.Count == 0 ? null : string.Join(", ", userRoles.Select(r => r.Name)),
                    IsMe = u.Id == User.GetUserId(),
                    CanEdit = userRoles.All(r => r.Permissions.All(mine.Contains)) && effective.All(mine.Contains),
                    Sections = UserSections.Of(effective),
                    SectionsCustom = u.Sections is not null,
                    Rights = UserRights.Of(effective),
                    RightsCustom = u.Rights is not null,
                    u.DepartmentId,
                };
            }),
            Roles = roles.Select(r => new
            {
                r.Id,
                r.Name,
                r.Description,
                Department = r.DepartmentName,
                r.DepartmentId,
                IsEmployee = r.Name == SystemRoles.EmployeeRole,
                Permissions = r.Permissions.Select(p => new { Code = p, Label = SystemRoles.PermissionLabels.GetValueOrDefault(p, p) }),
                Users = users.Count(u => u.Roles.Any(ur => ur.RoleId == r.Id)),
                Assignable = r.Permissions.All(mine.Contains),
                OpensSettings = SystemRoles.SettingsPermissions.Any(r.Permissions.Contains),
                Sections = UserSections.Of(r.Permissions),
                Rights = UserRights.Of(UserSections.Effective(r.Permissions, null)),
            }),
            // Каталог разделов; Grantable — можете ли вы выдать раздел (его права есть у вас).
            // Разделы выключенных модулей (AppModules) не показываются; у пользователей они остаются — модуль включат, и раздел снова действует.
            Sections = UserSections.All.Where(x => x.Permissions.Any(AppModules.Allows))
                .Select(x => new { x.Key, x.Title, x.Description, Grantable = x.Grant.All(mine.Contains) }),
            // Права в разделах отделов и настройках по группам; Grantable — право (и то, что включается с ним) есть у вас.
            // Права выключенных модулей (и права, которым нужен выключенный раздел) не показываются, группа без прав — тоже.
            Rights = shownRights.Select(x => new
            {
                x.Key, x.Group, x.Title, x.Description, x.Requires, x.NeedsSection, Grantable = mine.Contains(x.Key) && x.Requires.All(mine.Contains),
            }),
            RightGroups = UserRights.Groups.Where(g => shownRights.Any(x => x.Group == g.Key)),
            Departments = departments,
        });
    }

    /// <summary>Регионы для роли «РМ» / «Супервайзер продаж» — проверка до сохранения пользователя; null — всё в порядке.</summary>
    private async Task<string?> SalesRegionsErrorAsync(string roleName, IReadOnlyList<Guid>? regionIds, CancellationToken ct)
    {
        if (salesScopes is null)
        {
            return null;
        }

        try
        {
            await salesScopes.ValidateRoleAsync(roleName, regionIds, ct);
            return null;
        }
        catch (OneBase.Application.Field.FieldValidationException e)
        {
            return e.Message;
        }
    }

    [HttpPost]
    public async Task<IActionResult> Create(UserInput input, CancellationToken ct)
    {
        var (values, error) = await ValidateAsync(input, null, ct);
        if (error is not null || values is null)
        {
            return BadRequest(new { error });
        }

        if (string.IsNullOrEmpty(input.Password) || input.Password.Length < MinPasswordLength)
        {
            return BadRequest(new { error = $"Пароль — не короче {MinPasswordLength} символов." });
        }

        if (await SalesRegionsErrorAsync(values.Role.Name, input.SalesRegionIds, ct) is { } regionsError)
        {
            return BadRequest(new { error = regionsError });
        }

        var user = new User { Login = values.Login, FullName = string.Empty };
        Apply(user, values);
        user.Sections = values.Sections;
        user.Rights = values.Rights;
        user.PasswordHash = hasher.HashPassword(user, input.Password);
        user.Roles.Add(new UserRole { RoleId = values.Role.Id });
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        // В журнал — только идентификаторы и роль, без имени, телефона и почты.
        await audit.LogAsync(ActorType.User, User.GetUserId().ToString(), "users.created", "user", user.Id.ToString(),
            new { role = values.Role.Name, sections = values.Sections, rights = values.Rights }, ct);
        if (salesScopes is not null)
        {
            await salesScopes.ApplyRoleAsync(User.GetUserId(), user.Id, values.Role.Name, input.SalesRegionIds, ct); // регионы РМ / СВР
        }

        return Ok(new { user.Id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UserInput input, CancellationToken ct)
    {
        var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null)
        {
            return NotFound();
        }

        var mine = MyPermissions();
        var roles = await RolesAsync(ct);
        var current = roles.Where(r => user.Roles.Any(ur => ur.RoleId == r.Id)).ToList();
        var currentEffective = UserSections.Effective(current.SelectMany(r => r.Permissions), user.Sections, user.Rights);
        if (!current.All(r => r.Permissions.All(mine.Contains)) || !currentEffective.All(mine.Contains))
        {
            return BadRequest(new { error = "У этого пользователя роль с правами, которых у вас нет, — изменить его может только администратор." });
        }

        var (validated, error) = await ValidateAsync(input, user, ct);
        if (error is not null || validated is null)
        {
            return BadRequest(new { error });
        }

        var values = validated;

        var isMe = user.Id == User.GetUserId();
        var roleChanged = current.Count != 1 || current[0].Id != values.Role.Id;
        if (isMe && roleChanged)
        {
            return BadRequest(new { error = "Свою роль изменить нельзя — иначе можно потерять доступ к этому разделу. Попросите другого администратора." });
        }

        var sectionsChanged = !UserSections.Of(UserSections.Effective(values.Role.Permissions, values.Sections)).SequenceEqual(UserSections.Of(currentEffective));
        if (isMe && sectionsChanged)
        {
            return BadRequest(new { error = "Свои разделы изменить нельзя — попросите другого администратора." });
        }

        var newRights = UserRights.Of(UserSections.Effective(values.Role.Permissions, values.Sections, values.Rights));
        var rightsChanged = !newRights.SequenceEqual(UserRights.Of(currentEffective));
        if (isMe && rightsChanged)
        {
            return BadRequest(new { error = "Свои права изменить нельзя — попросите другого администратора." });
        }

        if (isMe && !input.IsActive)
        {
            return BadRequest(new { error = "Нельзя отключить самого себя." });
        }

        var passwordChanged = !string.IsNullOrEmpty(input.Password);
        if (passwordChanged && input.Password!.Length < MinPasswordLength)
        {
            return BadRequest(new { error = $"Пароль — не короче {MinPasswordLength} символов." });
        }

        if (await SalesRegionsErrorAsync(values.Role.Name, input.SalesRegionIds, ct) is { } regionsError)
        {
            return BadRequest(new { error = regionsError });
        }

        var wasActive = user.IsActive;
        Apply(user, values);
        user.Sections = values.Sections;
        user.Rights = values.Rights;
        user.IsActive = input.IsActive;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        if (passwordChanged)
        {
            user.PasswordHash = hasher.HashPassword(user, input.Password!);
        }

        if (roleChanged)
        {
            user.Roles.Clear();
            user.Roles.Add(new UserRole { UserId = user.Id, RoleId = values.Role.Id });
        }

        await db.SaveChangesAsync(ct);
        access.Invalidate(user.Id); // новая роль, разделы или отключение действуют сразу
        if (salesScopes is not null && (!isMe || roleChanged))
        {
            // Регионы РМ / супервайзера продаж — по роли; свои не меняет никто (у себя роль и регионы не правятся).
            await salesScopes.ApplyRoleAsync(User.GetUserId(), user.Id, values.Role.Name, input.SalesRegionIds, ct);
        }
        if (passwordChanged)
        {
            // Новый пароль закрывает старые входы на всех устройствах; свой текущий вход администратор сохраняет.
            Guid? keep = Guid.TryParse(User.FindFirstValue(OneBaseClaims.Session), out var sid) && user.Id == User.GetUserId() ? sid : null;
            await db.RevokeAllAsync(user.Id, keep, ct);
        }
        if (wasActive && !user.IsActive)
        {
            await db.PushSubscriptions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
        }

        await audit.LogAsync(ActorType.User, User.GetUserId().ToString(), "users.updated", "user", user.Id.ToString(),
            new
            {
                role = roleChanged ? values.Role.Name : null,
                sections = sectionsChanged ? UserSections.Of(UserSections.Effective(values.Role.Permissions, values.Sections)) : null,
                rights = rightsChanged ? newRights : null,
                active = wasActive != user.IsActive ? user.IsActive : (bool?)null,
                passwordChanged,
            }, ct);
        return Ok(new { user.Id });
    }

    /// <summary>
    /// Sections и Rights — что сохранить: null — как у роли. DepartmentId — отдел роли, а у роли без отдела — выбранный.
    /// </summary>
    private sealed record Values(string Login, string FirstName, string LastName, string? Email, string? Phone, string Position, RoleInfo Role, List<string>? Sections,
        Guid? DepartmentId, List<string>? Rights = null);

    private sealed record RoleInfo(Guid Id, string Name, string? Description, Guid? DepartmentId, string? DepartmentName, IReadOnlyList<string> Permissions);

    private async Task<(Values? Values, string? Error)> ValidateAsync(UserInput input, User? existing, CancellationToken ct)
    {
        var login = (input.Login ?? string.Empty).Trim().ToLowerInvariant();
        var firstName = (input.FirstName ?? string.Empty).Trim();
        var lastName = (input.LastName ?? string.Empty).Trim();
        var position = (input.Position ?? string.Empty).Trim();
        var email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim().ToLowerInvariant();
        var phone = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim();

        if (login.Length == 0 || firstName.Length == 0 || lastName.Length == 0 || position.Length == 0 || input.RoleId is null)
        {
            return (null, "Обязательные поля: логин, имя, фамилия, должность и роль.");
        }

        if (login != existing?.Login && !LoginPattern().IsMatch(login))
        {
            return (null, "Логин — от 3 до 64 символов: латинские буквы, цифры, точка, дефис, подчёркивание или @.");
        }

        if (firstName.Length > 100 || lastName.Length > 100 || position.Length > 150)
        {
            return (null, "Имя и фамилия — до 100 символов, должность — до 150.");
        }

        if (email is not null && (email.Length > 256 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email))
        {
            return (null, "Почта указана неверно.");
        }

        if (phone is not null && !PhonePattern().IsMatch(phone))
        {
            return (null, "Телефон — цифры, пробелы, скобки, дефисы и «+», от 7 до 32 символов.");
        }

        var roles = await RolesAsync(ct);
        var role = roles.FirstOrDefault(r => r.Id == input.RoleId);
        if (role is null)
        {
            return (null, "Такой роли нет.");
        }

        var mine = MyPermissions();
        if (!role.Permissions.All(mine.Contains))
        {
            return (null, $"Роль «{role.Name}» даёт права, которых у вас нет, — назначить её может только администратор.");
        }

        // Разделы: null — как у роли; выбранные совпали с разделами роли — тоже «как у роли» (пользователь пойдёт за ролью).
        List<string>? sections = null;
        if (input.Sections is not null)
        {
            var unknown = input.Sections.Where(k => UserSections.Find(k?.Trim()) is null).ToList();
            if (unknown.Count > 0)
            {
                return (null, $"Неизвестный раздел: {string.Join(", ", unknown)}.");
            }

            var chosen = UserSections.Normalize(input.Sections);
            sections = chosen.SequenceEqual(UserSections.Of(role.Permissions)) ? null : chosen;
            var foreign = UserSections.All.Where(x => chosen.Contains(x.Key) && UserSections.Effective(role.Permissions, chosen).Intersect(x.Permissions).Any(p => !mine.Contains(p))).ToList();
            if (foreign.Count > 0)
            {
                return (null, $"Раздел «{foreign[0].Title}» выдать нельзя: у вас самих нет к нему доступа.");
            }
        }

        // Права в разделах отделов и настройках: null — как у роли; с включаемыми вместе (закупки — и просмотр); совпали с ролью — «как у роли».
        List<string>? rights = null;
        if (input.Rights is not null)
        {
            var unknown = input.Rights.Where(k => UserRights.Find(k?.Trim()) is null).ToList();
            if (unknown.Count > 0)
            {
                return (null, $"Неизвестное право: {string.Join(", ", unknown)}.");
            }

            var chosen = UserRights.Normalize(input.Rights);
            if (UserRights.All.FirstOrDefault(x => chosen.Contains(x.Key) && !mine.Contains(x.Key)) is { } foreign)
            {
                return (null, $"Право «{foreign.Title}» выдать нельзя: у вас самих его нет.");
            }

            var bySections = UserSections.Effective(role.Permissions, sections);
            if (UserRights.All.FirstOrDefault(x => chosen.Contains(x.Key) && x.Needs is not null && !bySections.Contains(x.Needs)) is { } needs)
            {
                return (null, $"«{needs.Title}» действует только вместе с разделом «{UserSections.Find(needs.NeedsSection)?.Title}» — отметьте раздел.");
            }

            rights = chosen.SequenceEqual(UserRights.Of(bySections)) ? null : chosen;
        }

        if (await db.Users.AnyAsync(u => u.Id != (existing == null ? Guid.Empty : existing.Id) && (u.Login == login || u.Email == login), ct))
        {
            return (null, $"Логин «{login}» уже занят.");
        }

        if (email is not null && await db.Users.AnyAsync(u => u.Id != (existing == null ? Guid.Empty : existing.Id) && (u.Email == email || u.Login == email), ct))
        {
            return (null, "Эта почта уже указана у другого пользователя.");
        }

        // Отдел — по роли; у роли без отдела (директор, «Сотрудник») — выбранный в карточке. «Сотруднику» отдел обязателен: по нему видны задачи и файлы отдела.
        var department = role.DepartmentId;
        if (department is null && input.DepartmentId is { } picked)
        {
            if (!await db.Departments.AnyAsync(d => d.Id == picked, ct))
            {
                return (null, "Такого отдела нет.");
            }

            department = picked;
        }

        if (department is null && role.Name == SystemRoles.EmployeeRole)
        {
            return (null, "Выберите отдел сотрудника.");
        }

        return (new Values(login, firstName, lastName, email, phone, position, role, sections, department, rights), null);
    }

    private static void Apply(User user, Values values)
    {
        user.Login = values.Login;
        user.FirstName = values.FirstName;
        user.LastName = values.LastName;
        user.FullName = Domain.Identity.User.FullNameOf(values.FirstName, values.LastName);
        user.Email = values.Email;
        user.Phone = values.Phone;
        user.Position = values.Position;
        user.DepartmentId = values.DepartmentId; // отдел — по роли, у роли без отдела — выбранный
    }

    private async Task<List<RoleInfo>> RolesAsync(CancellationToken ct) =>
        (await db.Roles.AsNoTracking()
            .Select(r => new
            {
                r.Id,
                r.Name,
                r.Description,
                r.DepartmentId,
                DepartmentName = r.Department != null ? r.Department.Name : null,
                Permissions = r.Permissions.Select(p => p.Code).ToList(),
            })
            .ToListAsync(ct))
        .Select(r => new RoleInfo(r.Id, r.Name, r.Description, r.DepartmentId, r.DepartmentName,
            r.Permissions.OrderBy(p => Permissions.All.ToList().IndexOf(p)).ToList()))
        .OrderBy(r => SystemRoles.OrderOf(r.Name)).ThenBy(r => r.Name)
        .ToList();

    /// <summary>
    /// Права, которые можно выдавать: свои и права выключенных модулей (AppModules) — они ни у кого не действуют, но остаются в ролях;
    /// без этого администратор не смог бы назначить роль с правом выключенного модуля.
    /// </summary>
    private HashSet<string> MyPermissions() =>
        User.FindAll(OneBaseClaims.Permission).Select(c => c.Value).Concat(AppModules.DisabledPermissions).ToHashSet();

    [GeneratedRegex("^[a-z0-9._@-]{3,64}$")]
    private static partial Regex LoginPattern();

    [GeneratedRegex(@"^\+?[0-9 ()\-]{7,32}$")]
    private static partial Regex PhonePattern();
}
