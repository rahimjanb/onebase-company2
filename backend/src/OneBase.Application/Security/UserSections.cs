using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;

namespace OneBase.Application.Security;

/// <summary>
/// Раздел OneBase, который выбирается пользователю галочкой. Permissions — все права раздела (снимаются, если раздела нет);
/// Grant — что выдаётся, если раздел отмечен, а у роли его нет (у роли есть — остаются права роли: «Файлы» администратора остаются
/// со всеми отделами).
/// </summary>
public sealed record UserSection(string Key, string Title, string Description, IReadOnlyList<string> Permissions, IReadOnlyList<string> Grant);

/// <summary>
/// Разделы пользователя. Роль задаёт права на управление и настройки и разделы по умолчанию; у пользователя разделы можно отметить
/// галочками (User.Sections). Итоговые права — права роли без прав разделов плюс права отмеченных разделов: так видно в меню, на
/// страницах, в API и в ответах AI-сотрудников (все они берут права отсюда). Sections = null — разделы как у роли.
/// </summary>
public static class UserSections
{
    public const string Sales = "sales";
    public const string Finance = "finance";
    public const string Tasks = "tasks";
    public const string Files = "files";
    public const string Consultant = "consultant";
    public const string DataManager = "data";
    public const string Campaigns = "campaigns";
    public const string Analytik = "analytik";
    public const string Crm = "crm";
    public const string Goods = "goods";
    public const string Service = "service";
    public const string Manage = "manage";
    public const string FinanceAgent = "finagent";

    public static readonly IReadOnlyList<UserSection> All =
    [
        // Настройки продаж (sales.manage) — право в «Настройках» (UserRights): действует только вместе с этим разделом.
        // Права руководителя CRM (все клиенты, менеджеры, справочники) — только у роли с ними: галочка раздела их не выдаёт, снятая — убирает.
        // Себестоимость и маржа в КП (crm.cost) — право раздела и галочка в правах пользователя (UserRights): галочка раздела выдаёт её вместе
        // с CRM, как было до неё; снятая галочка права — скрывает.
        new(Crm, "CRM", "Клиенты, контакты, оборудование у клиентов, сделки, история и следующие шаги.",
            [Permissions.CrmUse, Permissions.CrmManage, Permissions.CrmCost], [Permissions.CrmUse, Permissions.CrmCost]),
        // Вести товары (цены, минимумы, пересчёт) и пересчёт склада (кладовщик) — только у роли с этими правами: галочка раздела даёт просмотр.
        new(Goods, "Товары", "Остатки товаров по 1С, когда заказать, залежавшиеся позиции, план закупок, пересчёт склада.",
            [Permissions.GoodsRead, Permissions.GoodsManage, Permissions.GoodsCount], [Permissions.GoodsRead]),
        // Инженер, руководитель сервиса и касса — только у роли с этими правами: галочка раздела даёт просмотр и приём заявок.
        new(Service, "Сервис", "Заявки клиентов по оборудованию: пусконаладка, ТО, ремонт, гарантия; выезды инженеров, запчасти, плановое ТО.",
            [Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage, Permissions.ServiceCash], [Permissions.ServiceUse]),
        // Вести любые вопросы и назначать ответственных — только у роли с этим правом: галочка раздела даёт участие (ставить, вести свои).
        new(Manage, "Управление", "Вопросы и решения руководства: срочность, сфера, ответственный, срок; утренняя сводка по разделам в OneBase и Telegram.",
            [Permissions.IssuesUse, Permissions.IssuesManage], [Permissions.IssuesUse]),
        new(Sales, "Продажи", "Вторичка, первичка, планы, АКБ, остатки, акции, KPI; AI отвечает по продажам, ассортименту и клиентам.",
            [Permissions.SalesRead], [Permissions.SalesRead]),
        new(Finance, "Финансы", "Оплаты, P&L дилеров и по направлениям, акт сверки, DSO, платёжный календарь, кредиты, бюджет, наличные; AI-сотрудник финансов.",
            [Permissions.FinanceRead, Permissions.FinancePlan], [Permissions.FinanceRead]),
        // Подтверждать операции и управлять ботом, группами и юрлицами — только у роли с этими правами: галочка раздела даёт присылать документы.
        new(FinanceAgent, "AI-финансист", "Финансовые документы через бота Telegram: счета, акты, платёжки, чеки — в личке и в группах юрлиц.",
            [Permissions.FinAgentUse, Permissions.FinAgentApprove, Permissions.FinAgentManage], [Permissions.FinAgentUse]),
        new(Tasks, "Задачи", "Задачи своего отдела и проектов; AI отвечает по задачам и просрочкам.",
            [Permissions.WorkTasks], [Permissions.WorkTasks]),
        new(Files, "Файлы", "Файлы своего отдела — просмотр и загрузка; документы базы знаний в ответах AI.",
            [Permissions.FilesRead, Permissions.FilesWrite, Permissions.FilesReadAll, Permissions.FilesManage], [Permissions.FilesRead, Permissions.FilesWrite]),
        new(Consultant, "AI-консультант", "Чат с консультантом и AI-сотрудниками отделов, Telegram-агент от имени пользователя.",
            [Permissions.AgentsRun], [Permissions.AgentsRun]),
        new(DataManager, "AI Data Manager", "Загрузка отчётов и изменение планов, целей и дилеров с подтверждением.",
            [Permissions.DataManage], [Permissions.DataManage]),
        new(Campaigns, "Рассылки", "Рассылки в Telegram: создание, запуск и отмена.",
            [Permissions.TelegramCampaigns], [Permissions.TelegramCampaigns]),
        // Управление Аналитиком (каталог базы, журнал запросов всех) — только у роли с ним (директор): галочка раздела его не выдаёт, снятая — убирает.
        new(Analytik, "Аналитик", "Панель компании, AI-аналитик, прогнозы, риски и отчёты — только по данным разделов, открытых сотруднику.",
            [Permissions.AnalytikUse, Permissions.AnalytikManage], [Permissions.AnalytikUse]),
    ];

    public static UserSection? Find(string? key) => All.FirstOrDefault(s => s.Key == key);

    /// <summary>Права, которые принадлежат разделам (остальные — только роль).</summary>
    public static readonly IReadOnlySet<string> SectionPermissions = All.SelectMany(s => s.Permissions).ToHashSet(StringComparer.Ordinal);

    /// <summary>Итоговые права по роли и разделам (права в разделах отделов и настройках — как у роли).</summary>
    public static HashSet<string> Effective(IEnumerable<string> rolePermissions, IReadOnlyCollection<string>? sections) => Effective(rolePermissions, sections, null);

    /// <summary>
    /// Итоговые права: права роли; разделы выбраны — без прав невыбранных разделов и с правами выбранных; права в разделах отделов и
    /// настройках отмечены (UserRights) — они вместо прав роли из того списка. Право без нужного ему раздела не действует.
    /// </summary>
    public static HashSet<string> Effective(IEnumerable<string> rolePermissions, IReadOnlyCollection<string>? sections, IReadOnlyCollection<string>? rights)
    {
        var role = rolePermissions.ToHashSet(StringComparer.Ordinal);
        var result = role;
        if (sections is not null)
        {
            result = role.Where(p => !SectionPermissions.Contains(p)).ToHashSet(StringComparer.Ordinal);
            foreach (var section in All.Where(s => sections.Contains(s.Key)))
            {
                var own = section.Permissions.Where(role.Contains).ToList();
                result.UnionWith(own.Count > 0 ? own : section.Grant);
            }
        }

        UserRights.Apply(result, rights);
        return result;
    }

    /// <summary>Какие разделы открыты при этих правах (раздел открыт, если есть хоть одно его право) — в порядке каталога.</summary>
    public static List<string> Of(IEnumerable<string> permissions)
    {
        var set = permissions.ToHashSet(StringComparer.Ordinal);
        return All.Where(s => s.Permissions.Any(set.Contains)).Select(s => s.Key).ToList();
    }

    /// <summary>Только известные разделы, без повторов, в порядке каталога.</summary>
    public static List<string> Normalize(IEnumerable<string> keys)
    {
        var set = keys.Select(k => k.Trim()).ToHashSet(StringComparer.Ordinal);
        return All.Where(s => set.Contains(s.Key)).Select(s => s.Key).ToList();
    }

    /// <summary>
    /// Итоговые права пользователя из базы, без прав выключенных модулей (AppModules); null — пользователя нет или он отключён
    /// (includeInactive — права и у отключённого: чтобы понять, можно ли его менять).
    /// </summary>
    public static async Task<HashSet<string>?> EffectivePermissionsAsync(this IAppDbContext db, Guid userId, CancellationToken ct, bool includeInactive = false)
    {
        var row = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsActive, u.Sections, u.Rights, Permissions = u.Roles.SelectMany(r => r.Role.Permissions.Select(p => p.Code)).ToList() })
            .FirstOrDefaultAsync(ct);
        return row is not null && (row.IsActive || includeInactive) ? AppModules.Filter(Effective(row.Permissions, row.Sections, row.Rights)) : null;
    }

    /// <summary>
    /// Активные пользователи, у которых итоговые права (роль, разделы и отмеченные права) включают permission — уведомления, «кого назначить».
    /// withoutAdmin — права роли «Администратор» не считаются: техническая роль со всеми правами в получатели «по праву» не попадает (ей
    /// право можно отметить галочкой).
    /// </summary>
    public static async Task<List<Guid>> ActiveUsersWithAsync(this IAppDbContext db, string permission, CancellationToken ct, bool withoutAdmin = false)
    {
        // Право выключенного модуля не действует ни у кого — и уведомлений «по праву» нет.
        if (!AppModules.Allows(permission))
        {
            return [];
        }

        var rows = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && (u.Sections != null || u.Rights != null
                                       || u.Roles.Any(r => (!withoutAdmin || r.Role.Name != SystemRoles.Admin) && r.Role.Permissions.Any(p => p.Code == permission))))
            .Select(u => new
            {
                u.Id, u.Sections, u.Rights,
                Permissions = u.Roles.Where(r => !withoutAdmin || r.Role.Name != SystemRoles.Admin).SelectMany(r => r.Role.Permissions.Select(p => p.Code)).ToList(),
            })
            .ToListAsync(ct);
        return rows.Where(r => Effective(r.Permissions, r.Sections, r.Rights).Contains(permission)).Select(r => r.Id).ToList();
    }
}
