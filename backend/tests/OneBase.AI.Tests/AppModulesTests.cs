using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Domain.Procurement;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Выключатель модулей хранит настройку статически (на процесс) — тесты идут одни, без параллельных: иначе соседние тесты прав увидели бы
/// выключенные «Продажи».
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AppModulesCollection
{
    public const string Name = "Выключатель модулей (общая настройка процесса)";
}

[Collection(AppModulesCollection.Name)]
public sealed class AppModulesTests : IDisposable
{
    public void Dispose() => AppModules.Configure(null);

    [Fact]
    public void Nothing_is_disabled_by_default()
    {
        AppModules.Configure("");
        Assert.Empty(AppModules.Disabled);
        Assert.True(AppModules.Allows(Permissions.SalesRead));
        Assert.Null(AppModules.OffByPath("/api/quality"));
    }

    [Fact]
    public void Only_sales_quality_and_finance_agent_can_be_switched_off()
    {
        Assert.Equal([AppModules.Sales, AppModules.Quality, AppModules.FinanceAgent], AppModules.All.Select(m => m.Key));
        // Производства и цифрового двойника в этой версии нет — старый ключ в настройке останавливает запуск, а не выключает пустоту.
        foreach (var removed in new[] { "production", "twin" })
        {
            var error = Assert.Throws<InvalidOperationException>(() => AppModules.Configure($"sales,{removed}"));
            Assert.Contains(removed, error.Message);
        }
    }

    [Fact]
    public void Shipped_default_switches_off_sales_and_quality()
    {
        var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../.."));
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(repo, "backend/src/OneBase.Api/appsettings.json"))
            .AddJsonFile(Path.Combine(repo, "backend/src/OneBase.Api/appsettings.Development.json"), optional: true)
            .Build();
        var compose = File.ReadAllText(Path.Combine(repo, "docker-compose.yml"));
        var example = File.ReadAllText(Path.Combine(repo, ".env.example"));

        Assert.Equal("sales,quality", config[AppModules.ConfigKey]);
        Assert.Equal("sales,quality", Regex.Match(compose, @"Modules__Disabled: \$\{ONEBASE_DISABLED_MODULES-([^}]*)\}").Groups[1].Value);
        Assert.Equal("sales,quality", Regex.Match(example, @"ONEBASE_DISABLED_MODULES=(\S*)").Groups[1].Value);

        var off = AppModules.Configure(config[AppModules.ConfigKey]);
        Assert.Equal([AppModules.Sales, AppModules.Quality], off.Select(m => m.Key));
        Assert.Equal(["/sales"], AppModules.OffPages);
    }

    [Fact]
    public void Disabled_module_takes_its_permissions_pages_and_api_away()
    {
        var off = AppModules.Configure(" Sales; ");

        Assert.Equal([AppModules.Sales], off.Select(m => m.Key));
        Assert.False(AppModules.IsEnabled(AppModules.Sales));
        Assert.True(AppModules.IsEnabled(AppModules.Quality));
        Assert.Equal(["/sales"], AppModules.OffPages);
        // У лаборатории качества своих страниц нет: её проверки — на страницах снабжения (приходы, партии).
        AppModules.Configure("quality");
        Assert.Empty(AppModules.OffPages);
        Assert.False(AppModules.Allows(Permissions.QualityCheck));
        AppModules.Configure(" Sales; ");

        var permissions = AppModules.Filter([Permissions.SalesRead, Permissions.SalesExport, Permissions.CrmUse, Permissions.QualityCheck]);
        Assert.Equal([Permissions.CrmUse, Permissions.QualityCheck], permissions.Order());

        Assert.Equal(AppModules.Sales, AppModules.OffByPath("/api/sales")?.Key);
        Assert.Equal(AppModules.Sales, AppModules.OffByPath("/api/sales/battle")?.Key);
        Assert.Equal(AppModules.Sales, AppModules.OffByPath("/api/integrations/linko/test")?.Key);
        Assert.Null(AppModules.OffByPath("/api/integrations"));
        Assert.Equal(AppModules.Sales, AppModules.OffByPath("/API/Sales")?.Key);
        Assert.Null(AppModules.OffByPath("/api/twin"));
        Assert.Null(AppModules.OffByPath("/api/production"));
        Assert.Null(AppModules.OffByPath("/api/salesx"));
        Assert.Null(AppModules.OffByPath("/api/crm/deals"));
        Assert.Null(AppModules.OffByPath("/api/quality"));
        Assert.Null(AppModules.OffByPath(null));
    }

    [Fact]
    public async Task Nobody_gets_notifications_by_a_disabled_permission()
    {
        AppModules.Configure(AppModules.Sales);
        // Право выключено — база не нужна: ответ пустой до запроса.
        Assert.Empty(await UserSections.ActiveUsersWithAsync(null!, Permissions.SalesRead, CancellationToken.None));
    }

    [Fact]
    public void Without_the_quality_module_arrivals_go_to_stock_without_a_check()
    {
        AppModules.Configure("");
        Assert.Equal(ProcurementQualityControl.Lab, ProcurementArrivalService.ControlOf(true, ProcurementQualityControl.Lab));
        Assert.Equal(ProcurementQualityControl.None, ProcurementArrivalService.ControlOf(false, ProcurementQualityControl.Lab));

        AppModules.Configure(AppModules.Quality);
        Assert.Equal(ProcurementQualityControl.None, ProcurementArrivalService.ControlOf(true, ProcurementQualityControl.Lab));
        Assert.Equal(ProcurementQualityControl.None, ProcurementArrivalService.ControlOf(true, ProcurementQualityControl.Documents));
    }

    [Fact]
    public void Unknown_module_stops_the_start_and_keeps_the_previous_setting()
    {
        AppModules.Configure(AppModules.Quality);
        var error = Assert.Throws<InvalidOperationException>(() => AppModules.Configure("sales,salse"));
        Assert.Contains("salse", error.Message);
        Assert.Equal([AppModules.Quality], AppModules.Disabled.Select(m => m.Key));
    }
}
