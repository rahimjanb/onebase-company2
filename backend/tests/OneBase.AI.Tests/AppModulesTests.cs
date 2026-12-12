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
        Assert.Null(AppModules.OffByPath("/api/twin"));
    }

    [Fact]
    public void Disabled_module_takes_its_permissions_pages_and_api_away()
    {
        var off = AppModules.Configure(" Sales; twin ,production");

        Assert.Equal([AppModules.Sales, AppModules.Production, AppModules.Twin], off.Select(m => m.Key));
        Assert.False(AppModules.IsEnabled(AppModules.Sales));
        Assert.True(AppModules.IsEnabled(AppModules.Quality));
        Assert.Equal(["/sales", "/production", "/twin"], AppModules.OffPages);
        AppModules.Configure("quality");
        Assert.Equal(["/production/quality"], AppModules.OffPages);
        AppModules.Configure(" Sales; twin ,production");

        var permissions = AppModules.Filter([Permissions.SalesRead, Permissions.SalesExport, Permissions.CrmUse, Permissions.ProductionRead, Permissions.QualityCheck]);
        Assert.Equal([Permissions.CrmUse, Permissions.QualityCheck], permissions.Order());

        Assert.Equal(AppModules.Sales, AppModules.OffByPath("/api/sales")?.Key);
        Assert.Equal(AppModules.Sales, AppModules.OffByPath("/api/sales/battle")?.Key);
        Assert.Equal(AppModules.Sales, AppModules.OffByPath("/api/integrations/linko/test")?.Key);
        Assert.Null(AppModules.OffByPath("/api/integrations"));
        Assert.Equal(AppModules.Twin, AppModules.OffByPath("/API/Twin")?.Key);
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
        AppModules.Configure(AppModules.Twin);
        var error = Assert.Throws<InvalidOperationException>(() => AppModules.Configure("sales,salse"));
        Assert.Contains("salse", error.Message);
        Assert.Equal([AppModules.Twin], AppModules.Disabled.Select(m => m.Key));
    }
}
