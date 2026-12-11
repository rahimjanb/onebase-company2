using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Abstractions;
using OneBase.Application.DataManager;
using OneBase.Application.DataSources;
using OneBase.Infrastructure.DataSources;
using OneBase.Infrastructure.Persistence;
using Xunit;

namespace OneBase.AI.Tests;

/// <summary>
/// Листы «MM-2026 tonnajda» «Дашбоард СЕО»: блоки «Производство» и «Вторичка» в столбцах I–L с одинаковыми заголовками «Цех | План | Факт | %»,
/// рядом (B–C) — свои таблицы с теми же заголовками; под «Итог» блока — «Ретейл+Бозор» и общий «Итог». В октябре блок на строку выше.
/// </summary>
public static class CeoDashboard
{
    /// <summary>Лист в разметке дашборда: блок «Вторичка» начинается со строки blockRow (подпись), строки — (цех, план).</summary>
    public static ReportSheet Sheet(string name, int blockRow, params (string Shop, string Plan)[] secondary)
    {
        var rows = new List<string[]>();
        void Row(int number, Dictionary<int, string> cells)
        {
            while (rows.Count < number)
            {
                rows.Add(new string[14]);
            }

            foreach (var (col, value) in cells)
            {
                rows[number - 1][col] = value;
            }
        }

        Row(1, new() { [7] = "46387" });
        Row(2, new() { [8] = "Производство" });
        Row(3, new() { [1] = "Цех", [2] = "План", [8] = "Цех", [9] = "План", [10] = "Факт", [11] = "%" });
        Row(4, new() { [1] = "Бамбук", [2] = "1", [8] = "Цех Бамбук", [9] = "130000.0", [10] = "43126" });
        Row(5, new() { [8] = "Цех Могуль", [9] = "88000.0" });
        Row(6, new() { [8] = "Итог", [9] = "218000" });
        Row(blockRow, new() { [8] = "Вторичка" });
        Row(blockRow + 1, new() { [1] = "Цех", [2] = "План", [8] = "Цех", [9] = "План", [10] = "Факт", [11] = "%" });
        var r = blockRow + 2;
        foreach (var (shop, plan) in secondary)
        {
            Row(r++, new() { [8] = shop, [9] = plan, [11] = "0" });
        }

        Row(r, new() { [1] = "Итог", [8] = "Итог", [9] = "470000", [10] = "0" });
        Row(r + 1, new() { [8] = "Ретейл+Бозор", [9] = "5000" });
        Row(r + 2, new() { [8] = "Итог", [9] = "475,000" });
        Row(r + 4, new() { [1] = "Цех", [2] = "План" });
        var cells = rows.Select(x => (IReadOnlyList<string>)x.Select(c => c ?? string.Empty).ToList()).ToList();
        return new ReportSheet(name, cells, cells.Count, 14, false);
    }

    public static readonly (string, string)[] December =
    [
        ("Цех Бамбук", "150000.0"), ("Цех Могуль", "90000.0"), ("Цех Печенье", "5000.0"), ("Цех Кекс", "130000.0"), ("Цех Трубочка", "60000.0"),
        ("Цех Шоколад", "5000.0"), ("Цех Придзел", "10000.0"), ("Cripzel", "20000.0"),
    ];

    /// <summary>Ноябрь: у Шоколада и Cripzel плана нет (пустые ячейки).</summary>
    public static readonly (string, string)[] November =
    [
        ("Цех Бамбук", "165000.0"), ("Цех Могуль", "100000.0"), ("Цех Печенье", "5000.0"), ("Цех Кекс", "135000.0"), ("Цех Трубочка", "45000.0"),
        ("Цех Шоколад", ""), ("Цех Придзел", "25000.0"), ("Cripzel", ""),
    ];

    /// <summary>Сопоставление привязки для «Дашбоард СЕО» — то же, что в файле настроек для прода.</summary>
    public static FactoryTotalsMapping Mapping => new("I", "J", "Вторичка");

    public static readonly IReadOnlyDictionary<string, string> Headers = new Dictionary<string, string> { ["I"] = "Цех", ["J"] = "План" };
}

public sealed class FactoryTotalsTests
{
    /// <summary>Категории отчёта и их слова — как Sales:Categories и PlanIndicatorCategories.</summary>
    private static readonly DataMatcher Matcher = new([],
    [
        new(4, "Бамбук", ["бамбук"]),
        new(10, "Кекс", ["кекс"]),
        new(9, "Трубочки", ["трубоч"]),
        new(6, "Печенье", ["печен", "фрулли", "frulli"]),
        new(5, "Шоколад", ["шоколад"]),
        new(7, "Песочный", ["песоч"]),
        new(22, "Придзел", ["придзел", "twizos", "снек"]),
        new(8, "Помадка", ["помадк", "могул"]),
        new(11, "Импорт", ["импорт"]),
        new(53, "Cripzel", ["cripzel", "крипзел"]),
    ]);

    private static IReadOnlyList<FactoryTotalValue> Read(ReportSheet sheet, FactoryTotalsMapping? map = null, IReadOnlyDictionary<string, string>? headers = null) =>
        FactoryTotalsExtraction.Values(new ReportDocument([sheet]), sheet.Name, 1, map ?? CeoDashboard.Mapping, headers ?? CeoDashboard.Headers, 2026, 12, Matcher);

    [Fact]
    public void TheSecondaryBlockOfTheCeoDashboardGivesTheFactoryTotals()
    {
        var values = Read(CeoDashboard.Sheet("12-2026 tonnajda", 14, CeoDashboard.December));

        Assert.Equal(470_000m, values.Sum(v => v.PlanKg)); // «Производство» выше и «Ретейл+Бозор» ниже «Итог» не берутся
        Assert.Equal(
            ["Бамбук 150000", "Помадка 90000", "Печенье 5000", "Кекс 130000", "Трубочки 60000", "Шоколад 5000", "Придзел 10000", "Cripzel 20000"],
            values.Select(v => $"{v.Category} {v.PlanKg:0}"));
        Assert.Equal("12-2026 tonnajda!J16", values[0].SourceRef);
        Assert.All(values, v => Assert.Equal((2026, 12), (v.Year, v.Month)));
    }

    [Fact]
    public void TheBlockIsFoundOnEverySheetEvenWhenItMovesAndEmptyPlansAreSkipped()
    {
        var october = Read(CeoDashboard.Sheet("10-2026 tonnajda", 13, CeoDashboard.December));
        Assert.Equal(470_000m, october.Sum(v => v.PlanKg));
        Assert.Equal("10-2026 tonnajda!J15", october[0].SourceRef);

        var november = Read(CeoDashboard.Sheet("11-2026 tonnajda", 14, CeoDashboard.November));
        Assert.Equal(475_000m, november.Sum(v => v.PlanKg));
        Assert.DoesNotContain(november, v => v.Category is "Шоколад" or "Cripzel");
    }

    [Fact]
    public void AnUnknownShopARepeatedCategoryOrNotANumberWritesNothing()
    {
        var unknown = Assert.Throws<DataManagerException>(() => Read(CeoDashboard.Sheet("12-2026 tonnajda", 14, [.. CeoDashboard.December, ("Цех Вафли", "1000")])));
        Assert.Contains("Вафли", unknown.Message);
        Assert.Contains("I24", unknown.Message);

        var twice = Assert.Throws<DataManagerException>(() => Read(CeoDashboard.Sheet("12-2026 tonnajda", 14, [("Цех Могуль", "90000"), ("Помадка", "1000")])));
        Assert.Contains("Помадка", twice.Message);

        var text = Assert.Throws<DataManagerException>(() => Read(CeoDashboard.Sheet("12-2026 tonnajda", 14, [("Цех Кекс", "много")])));
        Assert.Contains("не число", text.Message);
    }

    [Fact]
    public void AMissingOrRepeatedBlockOrAMovedColumnIsAnErrorNotAGuess()
    {
        var sheet = CeoDashboard.Sheet("12-2026 tonnajda", 14, CeoDashboard.December);
        Assert.Contains("блока «Ретейл» нет", Assert.Throws<DataManagerException>(() => Read(sheet, CeoDashboard.Mapping with { Block = "Ретейл" })).Message);

        // Подпись блока в столбце категорий задана буквой — ищется только там; заголовком — по всему листу, и «Цех» не одна.
        var anywhere = new FactoryTotalsMapping("Цех", "План", "Цех");
        Assert.Contains("встречается", Assert.Throws<DataManagerException>(() => Read(sheet, anywhere, new Dictionary<string, string>())).Message);

        // Столбец плана съехал (в J теперь «Факт»): по снимку заголовков — ошибка, а не чтение не того столбца.
        var moved = Assert.Throws<DataManagerException>(() => Read(sheet, headers: new Dictionary<string, string> { ["I"] = "Цех", ["J"] = "Факт" }));
        Assert.Contains("структура блока изменилась", moved.Message);
    }

    [Fact]
    public void TheMonthComesFromADashboardSheetName()
    {
        Assert.Equal((2026, 12), DataSourceRules.SheetMonth("12-2026 tonnajda", null));
        Assert.Equal((2026, 1), DataSourceRules.SheetMonth("1-2026 tonnajda", null));
        Assert.Equal((2026, 9), DataSourceRules.SheetMonth("09.2026", null));
        Assert.Equal(((int?)null, (int?)null), DataValues.ParseMonth("01.12.2026")); // дата — не месяц листа
    }

    [Fact]
    public void ASheetPatternReadsTheMatchingSheetsInTableOrder()
    {
        string[] names = ["12-2026 tonnajda", "11-2026 tonnajda", "11-2026 summada", "10-2026 tonnajda", "Info"];
        Assert.Equal(["12-2026 tonnajda", "11-2026 tonnajda", "10-2026 tonnajda"], DataSourceRules.ResolveSheets(names, ["*tonnajda"]));
        Assert.Equal(["Info", "12-2026 tonnajda"], DataSourceRules.ResolveSheets(names, ["Info", "12-2026 tonnajda"])); // без шаблона — порядок привязки
        Assert.Contains("*tonaj", Assert.Throws<DataSourceException>(() => DataSourceRules.ResolveSheets(names, ["*tonaj"])).Message);
    }

    [Fact]
    public void TheFieldNeedsColumnsAndAMonth()
    {
        var month = new DataSourceFieldBinding(DataSourceCatalog.PlanFactoryTotals, Factory: CeoDashboard.Mapping);
        Assert.Contains("месяц", DataSourceRules.FieldsError("secondary", [month]));
        Assert.Null(DataSourceRules.FieldsError("secondary", [month with { MonthFromSheet = true }]));
        Assert.Null(DataSourceRules.FieldsError("plans", [month with { Factory = CeoDashboard.Mapping with { Year = 2026, Month = 12 } }]));
        Assert.NotNull(DataSourceRules.FieldsError("secondary", [month with { MonthFromSheet = true, Factory = CeoDashboard.Mapping with { ValueColumn = "" } }]));
        Assert.NotNull(DataSourceRules.FieldsError("primary", [month with { MonthFromSheet = true }])); // поле — вторички и «Планов»
    }
}

/// <summary>Синхронизация итогов «Завода» из «Дашбоард СЕО» на одноразовой базе: шаблон листов, месяц из названия, замена месяца, аудит.</summary>
public class FactoryTotalsSyncTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static DataSourceFieldBinding Field => new(DataSourceCatalog.PlanFactoryTotals, Factory: CeoDashboard.Mapping, MonthFromSheet: true,
        Headers: CeoDashboard.Headers, Period: new PeriodFilter(DataSourceRules.PeriodRangeMode, From: "2026-11", To: "2027-12"));

    [PostgresFact]
    public async Task TheCeoDashboardBlockReplacesTheFactoryTotalsOfItsMonths()
    {
        await fixture.ResetAsync();
        fixture.Sheets.Document = new ReportDocument(
        [
            CeoDashboard.Sheet("12-2026 tonnajda", 14, CeoDashboard.December),
            CeoDashboard.Sheet("11-2026 tonnajda", 14, CeoDashboard.November),
            CeoDashboard.Sheet("11-2026 summada", 14, [("Цех Бамбук", "999999999")]), // суммы — не тот лист: шаблон его не берёт
            CeoDashboard.Sheet("10-2026 tonnajda", 13, CeoDashboard.November), // вне периода
        ]);
        using var scope = fixture.Services.CreateScope();
        var sources = scope.ServiceProvider.GetRequiredService<DataSourceService>();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        db.SalesFactoryPlans.Add(new OneBase.Domain.Sales.SalesFactoryPlan { Year = 2026, Month = 12, CategoryId = 7, PlanKg = 1_000 }); // Песочный — в блоке его нет
        db.SalesFactoryPlans.Add(new OneBase.Domain.Sales.SalesFactoryPlan { Year = 2026, Month = 10, CategoryId = 4, PlanKg = 165_000 });
        await db.SaveChangesAsync();

        var connection = await sources.CreateConnectionAsync(new ConnectionInput("Дашбоард СЕО",
            "https://docs.google.com/spreadsheets/d/1BxiMVs0XRA5nFMdKvBdBZjgmUUqptlbs74OgvE2upms/edit", "link", null), fixture.AdminId, CancellationToken.None);
        var binding = await sources.SaveBindingAsync(null, new BindingInput("secondary", connection.Id, ["*tonnajda"], 1, [Field], "interval", 60, null, true),
            fixture.AdminId, CancellationToken.None);

        var first = await sources.RunAsync(binding.Id, "manual", fixture.AdminId, CancellationToken.None);
        Assert.Equal("ok", first.Status);
        var plans = await db.SalesFactoryPlans.AsNoTracking().ToListAsync();
        Assert.Equal(470_000m, plans.Where(p => p is { Year: 2026, Month: 12 }).Sum(p => p.PlanKg));
        Assert.Equal(475_000m, plans.Where(p => p is { Year: 2026, Month: 11 }).Sum(p => p.PlanKg));
        Assert.DoesNotContain(plans, p => p is { Month: 12, CategoryId: 7 }); // месяц заменён целиком
        Assert.Equal(165_000m, Assert.Single(plans, p => p.Month == 10).PlanKg); // вне периода — не тронут
        Assert.Equal(90_000m, Assert.Single(plans, p => p is { Month: 12, CategoryId: 8 }).PlanKg); // «Цех Могуль» — Помадка
        Assert.Equal(2, await db.AuditLogs.AsNoTracking().CountAsync(a => a.Action == "sales.factory_plan.updated"));

        // Повтор без изменений таблицы — без записи.
        Assert.Equal("unchanged", (await sources.RunAsync(binding.Id, "manual", fixture.AdminId, CancellationToken.None)).Status);

        // Цех без категории — ничего не пишется, прежний план остаётся.
        fixture.Sheets.Document = new ReportDocument([CeoDashboard.Sheet("12-2026 tonnajda", 14, [("Цех Бамбук", "1"), ("Цех Вафли", "2")])]);
        var broken = await sources.RunAsync(binding.Id, "manual", fixture.AdminId, CancellationToken.None);
        Assert.Equal("error", broken.Status);
        Assert.Contains("Вафли", broken.Message);
        Assert.Equal(470_000m, (await db.SalesFactoryPlans.AsNoTracking().Where(p => p.Month == 12).ToListAsync()).Sum(p => p.PlanKg));

        // Новый месяц: лист завели, план ещё пуст — ждём, декабрь не трогаем.
        fixture.Sheets.Document = new ReportDocument([CeoDashboard.Sheet("01-2027 tonnajda", 14, [("Цех Бамбук", "")])]);
        Assert.Equal("waiting", (await sources.RunAsync(binding.Id, "manual", fixture.AdminId, CancellationToken.None)).Status);
        Assert.Equal(470_000m, (await db.SalesFactoryPlans.AsNoTracking().Where(p => p.Month == 12).ToListAsync()).Sum(p => p.PlanKg));
    }

    /// <summary>Файл настроек для прода (onebase-plan-zavod-prod.json) как есть: импорт с ключом сервисного аккаунта, синхронизация — итоги за октябрь–декабрь.</summary>
    private const string ProdSettings = """
        {
          "kind": "onebase.data-sources",
          "version": 1,
          "exportedAt": "2026-12-09T12:00:00+05:00",
          "connections": [
            {
              "name": "Дашбоард СЕО",
              "spreadsheetId": "1sUm78mweXhIVpoZm3ZxGPAKGkJjo0oZUmux18y8fIJE",
              "url": "https://docs.google.com/spreadsheets/d/1sUm78mweXhIVpoZm3ZxGPAKGkJjo0oZUmux18y8fIJE/edit",
              "access": "service_account",
              "serviceAccountEmail": "onebase@mineral-cell-297912.iam.gserviceaccount.com"
            }
          ],
          "bindings": [
            {
              "section": "secondary",
              "spreadsheetId": "1sUm78mweXhIVpoZm3ZxGPAKGkJjo0oZUmux18y8fIJE",
              "sheets": [
                "*tonnajda"
              ],
              "headerRow": 1,
              "fields": [
                {
                  "field": "plan_factory_totals",
                  "factory": {
                    "categoryColumn": "I",
                    "valueColumn": "J",
                    "block": "Вторичка",
                    "multiplier": 1
                  },
                  "replace": true,
                  "monthFromSheet": true,
                  "currentMonth": false,
                  "headers": {
                    "I": "Цех",
                    "J": "План"
                  },
                  "period": {
                    "mode": "range",
                    "from": "2026-10",
                    "to": "2027-12"
                  }
                }
              ],
              "schedule": "interval",
              "intervalMinutes": 60,
              "enabled": true
            }
          ],
          "dealers": []
        }
        """;

    [PostgresFact]
    public async Task TheProdSettingsFileImportsAndSyncsTheCeoDashboard()
    {
        await fixture.ResetAsync();
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 9, 7, 0, 0, TimeSpan.Zero);
        (string, string)[] october =
        [
            ("Цех Бамбук", "165000.0"), ("Цех Могуль", "100000.0"), ("Цех Печенье", "4000.0"), ("Цех Кекс", "135000.0"), ("Цех Трубочка", "42000.0"),
            ("Цех Шоколад", ""), ("Цех Придзел", "25000.0"),
        ];
        fixture.Sheets.Document = new ReportDocument(
        [
            CeoDashboard.Sheet("12-2026 tonnajda", 14, CeoDashboard.December),
            CeoDashboard.Sheet("11-2026 tonnajda", 14, CeoDashboard.November),
            CeoDashboard.Sheet("11-2026 summada", 14, [("Цех Бамбук", "999999999")]),
            CeoDashboard.Sheet("10-2026 tonnajda", 13, october),
            CeoDashboard.Sheet("10-25", 3, [("Бамбук", "1")]),
        ]);
        using var scope = fixture.Services.CreateScope();
        var sources = scope.ServiceProvider.GetRequiredService<DataSourceService>();
        var transfer = scope.ServiceProvider.GetRequiredService<DataSourceTransfer>();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();

        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var key = System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "service_account",
            client_email = "onebase@mineral-cell-297912.iam.gserviceaccount.com",
            private_key = rsa.ExportPkcs8PrivateKeyPem(),
            token_uri = "https://oauth2.googleapis.com/token",
        });
        var settings = System.Text.Json.JsonSerializer.Deserialize<DataSourceExport>(ProdSettings, DataSourceRules.Json)!;

        var noKey = await transfer.ImportAsync(new DataSourceImportRequest(settings, null, DryRun: true), fixture.AdminId, CancellationToken.None);
        Assert.Contains(noKey.Items, i => i.Kind == "connection" && i.Message.Contains("ключ JSON")); // таблица закрытая — без ключа не подключить
        var dry = await transfer.ImportAsync(new DataSourceImportRequest(settings, key, DryRun: true), fixture.AdminId, CancellationToken.None);
        Assert.Equal(0, dry.Errors);
        var done = await transfer.ImportAsync(new DataSourceImportRequest(settings, key, DryRun: false), fixture.AdminId, CancellationToken.None);
        Assert.Equal(0, done.Errors);

        var binding = await db.DataSourceBindings.AsNoTracking().SingleAsync();
        var field = Assert.Single(DataSourceRules.ReadFields(binding.Fields));
        Assert.Equal(("Вторичка", "I", "J"), (field.Factory!.Block, field.Factory.CategoryColumn, field.Factory.ValueColumn));
        var run = await sources.RunAsync(binding.Id, "manual", fixture.AdminId, CancellationToken.None);
        Assert.Equal("ok", run.Status);
        var plans = await db.SalesFactoryPlans.AsNoTracking().ToListAsync();
        Assert.Equal([(10, 471_000m), (11, 475_000m), (12, 470_000m)],
            plans.GroupBy(p => p.Month).OrderBy(g => g.Key).Select(g => (g.Key, g.Sum(p => p.PlanKg))));
        Assert.All(plans, p => Assert.Equal(2026, p.Year));
    }
}
