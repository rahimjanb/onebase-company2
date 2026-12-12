using System.Collections.Frozen;

namespace OneBase.Application.Security;

/// <summary>Модуль OneBase, который выключается настройкой установки: его права, API, страницы фронтенда.</summary>
public sealed record AppModule(string Key, string Title, IReadOnlyList<string> Permissions, IReadOnlyList<string> ApiPrefixes, IReadOnlyList<string> Pages);

/// <summary>
/// Выключатель модулей: <c>Modules:Disabled</c> — ключи через запятую (<c>sales,production,quality,twin</c>), пусто — всё включено.
/// Выключенный модуль:
/// <list type="bullet">
/// <item>его права не действуют ни у кого — запросы API (UserAccessCache), вход, <c>/api/auth/me</c>, <see cref="UserSections.EffectivePermissionsAsync"/>,
/// получатели «по праву»: меню, страницы, AI-инструменты и уведомления модуля пропадают сами;</item>
/// <item>его API отвечает 404 — и там, где права не нужны (цифровой двойник);</item>
/// <item>его фоновые службы не запускаются;</item>
/// <item>его страницы <c>/api/auth/me</c> отдаёт в <c>offPages</c> — фронтенд их не показывает и не открывает по ссылке.</item>
/// </list>
/// Роли, разделы пользователей и данные не меняются: модуль включили обратно — всё снова действует. Настройка читается при запуске,
/// одна на процесс.
/// </summary>
public static class AppModules
{
    public const string ConfigKey = "Modules:Disabled";

    public const string Sales = "sales";
    public const string Production = "production";
    public const string Quality = "quality";
    public const string Twin = "twin";

    public static readonly IReadOnlyList<AppModule> All =
    [
        new(Sales, "Продажи Linko: вторичка, планы, АКБ, KPI, акции и батлы, P&L продаж, фото товаров",
            [Permissions.SalesRead, Permissions.SalesManage, Permissions.SalesExport], ["/api/sales", "/api/integrations/linko"], ["/sales"]),
        new(Production, "Производство: задания на выпуск, рецептуры",
            [Permissions.ProductionRead, Permissions.ProductionManage, Permissions.ProductionRecipes, Permissions.ProductionOperate],
            ["/api/production"], ["/production"]),
        new(Quality, "Лаборатория качества сырья", [Permissions.QualityCheck], ["/api/quality"], ["/production/quality"]),
        new(Twin, "Цифровой двойник", [], ["/api/twin"], ["/twin"]),
    ];

    private sealed record State(IReadOnlyList<AppModule> Off, FrozenSet<string> Permissions);

    private static State state = new([], FrozenSet<string>.Empty);

    /// <summary>Выключенные модули — в порядке каталога.</summary>
    public static IReadOnlyList<AppModule> Disabled => Volatile.Read(ref state).Off;

    /// <summary>Права выключенных модулей.</summary>
    public static IReadOnlySet<string> DisabledPermissions => Volatile.Read(ref state).Permissions;

    /// <summary>Страницы фронтенда выключенных модулей.</summary>
    public static IReadOnlyList<string> OffPages => Disabled.SelectMany(m => m.Pages).ToList();

    public static bool IsEnabled(string key) => Disabled.All(m => m.Key != key);

    /// <summary>Право действует: не принадлежит выключенному модулю.</summary>
    public static bool Allows(string permission) => !DisabledPermissions.Contains(permission);

    /// <summary>Права без прав выключенных модулей.</summary>
    public static HashSet<string> Filter(IEnumerable<string> permissions)
    {
        var off = DisabledPermissions;
        return permissions.Where(p => !off.Contains(p)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Выключенный модуль, которому принадлежит путь API (<c>/api/sales</c> и <c>/api/sales/…</c>, но не <c>/api/salesx</c>); null — путь открыт.</summary>
    public static AppModule? OffByPath(string? path) =>
        string.IsNullOrEmpty(path)
            ? null
            : Disabled.FirstOrDefault(m => m.ApiPrefixes.Any(prefix =>
                path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (path.Length == prefix.Length || path[prefix.Length] == '/')));

    /// <summary>
    /// Читает настройку (ключи через запятую, точку с запятой или пробел; регистр не важен). Неизвестный ключ — ошибка запуска: опечатка
    /// не должна молча оставить модуль включённым.
    /// </summary>
    public static IReadOnlyList<AppModule> Configure(string? value)
    {
        var keys = (value ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(k => k.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var unknown = keys.Where(k => All.All(m => m.Key != k)).ToList();
        if (unknown.Count > 0)
        {
            throw new InvalidOperationException(
                $"{ConfigKey}: неизвестный модуль «{string.Join(", ", unknown)}». Можно: {string.Join(", ", All.Select(m => m.Key))}.");
        }

        var off = All.Where(m => keys.Contains(m.Key)).ToList();
        Volatile.Write(ref state, new State(off, off.SelectMany(m => m.Permissions).ToFrozenSet(StringComparer.Ordinal)));
        return off;
    }
}
