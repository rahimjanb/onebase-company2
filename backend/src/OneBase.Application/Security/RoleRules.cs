namespace OneBase.Application.Security;

/// <summary>Группа прав в редакторе ролей.</summary>
public sealed record PermissionGroup(string Key, string Title);

/// <summary>Роль в том виде, в каком её проверяет редактор ролей: имя, права и есть ли она у самого редактирующего.</summary>
public sealed record RoleDraft(string Name, string? Description, Guid? DepartmentId, IReadOnlyList<string> Permissions);

/// <summary>
/// Правила редактора ролей («Настройки → Пользователи и роли → Роли»), чистые функции — проверяются тестами.
/// Системные роли (SystemRoles) нельзя переименовать и удалить: их находят по имени (маршруты, охват продаж, заполнение базы при запуске).
/// У администратора всегда все права — его роль не редактируется. Своя роль редактирующего не меняется по правам и отделу — иначе можно
/// потерять доступ. Выдать и снять можно только права, которые есть у самого редактирующего (как при назначении роли пользователю).
/// </summary>
public static class RoleRules
{
    public const int NameMax = 100;
    public const int DescriptionMax = 500;

    /// <summary>Имена ролей, занятые системой: свои роли так называть нельзя (в том числе роли, которые здесь не созданы, но ищутся по имени).</summary>
    public static readonly IReadOnlySet<string> Reserved = SystemRoles.All.Select(r => r.Name)
        .Concat([SystemRoles.LegacyAdmin, SystemRoles.AnalystRole, SystemRoles.SalesRm, SystemRoles.SalesSupervisor])
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<PermissionGroup> Groups =
    [
        new("admin", "Администрирование"),
        new("procurement", "Заявки, снабжение и склад"),
        new("crm", "CRM, товары и сервис"),
        new("finance", "Финансы"),
        new("sales", "Продажи Linko"),
        new("work", "Задачи и управление"),
        new("ai", "AI и аналитика"),
        new("files", "Файлы"),
    ];

    /// <summary>Группа права по его коду.</summary>
    public static string GroupOf(string code) => code.Split('.')[0] switch
    {
        "procurement" or "quality" => "procurement",
        "crm" or "goods" or "service" => "crm",
        "finance" or "finagent" => "finance",
        "sales" => "sales",
        "work" or "issues" => "work",
        "ai" or "analytik" => "ai",
        "files" => "files",
        _ => "admin",
    };

    public static bool IsSystem(string name) => Reserved.Contains(name.Trim());

    /// <summary>Только известные права, без повторов, в порядке каталога Permissions.All; неизвестные — в Unknown.</summary>
    public static (List<string> Known, List<string> Unknown) Normalize(IEnumerable<string>? codes)
    {
        var set = (codes ?? []).Select(c => c.Trim()).Where(c => c.Length > 0).ToHashSet(StringComparer.Ordinal);
        var known = Permissions.All.Where(set.Contains).ToList();
        var unknown = set.Where(c => !Permissions.All.Contains(c)).OrderBy(c => c, StringComparer.Ordinal).ToList();
        return (known, unknown);
    }

    /// <summary>
    /// Ошибка новой или изменённой роли; null — можно сохранить. current — роль до правки (null — новая); others — имена остальных ролей;
    /// mine — права редактирующего (свои и права выключенных модулей); ownRole — эта роль есть у редактирующего.
    /// </summary>
    public static string? Check(RoleDraft draft, RoleDraft? current, IEnumerable<string> others, IReadOnlySet<string> mine, bool ownRole)
    {
        var name = draft.Name.Trim();
        if (name.Length < 2 || name.Length > NameMax)
        {
            return $"Название роли — от 2 до {NameMax} символов.";
        }

        if ((draft.Description?.Length ?? 0) > DescriptionMax)
        {
            return $"Описание роли — не длиннее {DescriptionMax} символов.";
        }

        // Устаревшие коды, которые уже были у роли (право убрали из системы), не мешают правке — при сохранении они просто снимаются.
        var (permissions, unknown) = Normalize(draft.Permissions);
        var had = current?.Permissions.ToHashSet(StringComparer.Ordinal) ?? [];
        if (unknown.Any(u => !had.Contains(u)))
        {
            return $"Неизвестные права: {string.Join(", ", unknown.Where(u => !had.Contains(u)))}.";
        }

        if (current is not null && current.Name == SystemRoles.Admin)
        {
            return "Роль администратора не редактируется: у неё всегда все права.";
        }

        if (current is not null && IsSystem(current.Name) && !string.Equals(current.Name, name, StringComparison.Ordinal))
        {
            return "Системную роль нельзя переименовать — по её названию работают маршруты и правила доступа.";
        }

        if ((current is null || !string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase)) && IsSystem(name))
        {
            return $"Название «{name}» занято системной ролью.";
        }

        if (others.Any(o => string.Equals(o.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Роль «{name}» уже есть.";
        }

        if (current is not null && Normalize(current.Permissions).Known.Any(p => !mine.Contains(p)))
        {
            return "У этой роли есть права, которых нет у вас, — изменить её может только администратор.";
        }

        var missing = permissions.Where(p => !mine.Contains(p)).ToList();
        if (missing.Count > 0)
        {
            return "Выдать роли можно только права, которые есть у вас: " + string.Join(", ", missing.Select(Label)) + ".";
        }

        if (current is not null && ownRole
            && (!Normalize(current.Permissions).Known.SequenceEqual(permissions) || current.DepartmentId != draft.DepartmentId))
        {
            return "Права и отдел своей роли изменить нельзя — иначе можно потерять доступ. Попросите другого администратора.";
        }

        return null;
    }

    /// <summary>Ошибка удаления роли; null — можно удалить.</summary>
    public static string? CheckDelete(RoleDraft role, int users, IReadOnlySet<string> mine)
    {
        if (IsSystem(role.Name))
        {
            return "Системную роль удалить нельзя.";
        }

        if (users > 0)
        {
            return $"На роль назначены сотрудники ({users}) — сначала назначьте им другую роль.";
        }

        return Normalize(role.Permissions).Known.Any(p => !mine.Contains(p))
            ? "У этой роли есть права, которых нет у вас, — удалить её может только администратор."
            : null;
    }

    public static string Label(string code) => SystemRoles.PermissionLabels.GetValueOrDefault(code, code);
}
