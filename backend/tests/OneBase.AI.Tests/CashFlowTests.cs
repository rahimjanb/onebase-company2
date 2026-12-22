using System.Runtime.CompilerServices;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.FinanceAgent;
using OneBase.Domain.Procurement;
using OneBase.Infrastructure.FinanceAgent;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>ДДС без базы: разбор сумм, дат, валют, контрагентов, ключи строк, классификатор, шапки файлов, сборка отчёта.</summary>
public class CashFlowRulesTests
{
    [Theory]
    [InlineData("1 234 567,89", 1234567.89)]
    [InlineData("1,234,567.89", 1234567.89)]
    [InlineData("1.234.567,5", 1234567.5)]
    [InlineData("-1234.5", -1234.5)]
    [InlineData("(1 000)", -1000)]
    [InlineData("1234 сум", 1234)]
    [InlineData("$ 250", 250)]
    [InlineData("12,5", 12.5)]
    [InlineData("200000000", 200000000)]
    public void Amounts_are_parsed_in_any_common_format(string text, double expected) =>
        Assert.Equal((decimal)expected, CashFlowText.ParseAmount(text));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12-34")]
    public void Garbage_is_not_an_amount(string text) => Assert.Null(CashFlowText.ParseAmount(text));

    [Fact]
    public void Dates_currencies_and_inn_are_parsed()
    {
        Assert.Equal(new DateOnly(2026, 3, 5), CashFlowText.ParseDate("2026-03-05"));
        Assert.Equal(new DateOnly(2026, 3, 5), CashFlowText.ParseDate("05.03.2026"));
        Assert.Equal(new DateOnly(2026, 3, 5), CashFlowText.ParseDate("05.03.2026 10:15"));
        Assert.Equal(new DateOnly(2026, 3, 5), CashFlowText.ParseDate("5/3/2026"));
        Assert.Equal(new DateOnly(2026, 1, 5), CashFlowText.ParseDate("46027")); // число Excel
        Assert.Null(CashFlowText.ParseDate("1999-01-01"));
        Assert.Null(CashFlowText.ParseDate("31.02.2026"));
        Assert.Null(CashFlowText.ParseDate("не дата"));

        Assert.Equal("UZS", CashFlowText.Currency("сум"));
        Assert.Equal("UZS", CashFlowText.Currency("so'm"));
        Assert.Equal("USD", CashFlowText.Currency("$"));
        Assert.Equal("EUR", CashFlowText.Currency("€"));
        Assert.Equal("RUB", CashFlowText.Currency("руб."));
        Assert.Equal("KZT", CashFlowText.Currency("kzt"));
        Assert.Null(CashFlowText.Currency("доллар США"));

        Assert.Equal("123456789", CashFlowText.Inn("СТИР 123 456 789"));
        Assert.Null(CashFlowText.Inn("12345"));
    }

    [Fact]
    public void Rate_from_the_file_is_checked_against_the_known_rate()
    {
        Assert.Null(CashFlowText.FileRateWarning(100m, 1_000_000m, "UZS", null));
        Assert.Contains("около 1 сума", CashFlowText.FileRateWarning(650_000m, 650_000m, "EUR", null));
        Assert.Contains("около 1 сума", CashFlowText.FileRateWarning(650_000m, 650_000m, "EUR", 14_000m));
        Assert.Contains("около 1 сума", CashFlowText.FileRateWarning(50_000_000.5m, 50_000_000m, "USD", null)); // разница в округлении
        Assert.Null(CashFlowText.FileRateWarning(1_000_000m, 780_000m, "IDR", null)); // курс меньше 1 — бывает у некоторых валют
        Assert.Null(CashFlowText.FileRateWarning(50m, 720_000m, "EUR", null)); // курса нет — сверять не с чем
        Assert.Null(CashFlowText.FileRateWarning(50m, 720_000m, "EUR", 14_000m)); // 14 400 — расчётный курс, в допуске
        Assert.Null(CashFlowText.FileRateWarning(100m, 1_250_000m, "USD", 12_000m));
        var far = CashFlowText.FileRateWarning(10m, 1_000_000m, "EUR", 14_000m);
        Assert.NotNull(far);
        Assert.Contains("сильно отличается", far);
        Assert.Contains("100 000", far.Replace(' ', ' ').Replace(' ', ' '));
        Assert.NotNull(CashFlowText.FileRateWarning(100m, 140_000m, "EUR", 14_000m)); // в 10 раз меньше
    }

    [Fact]
    public void Counterparty_key_ignores_case_quotes_and_legal_form()
    {
        var key = CashFlowText.CounterpartyKey("ООО \"Alpha Trade\"");
        Assert.Equal("alpha trade", key);
        Assert.Equal(key, CashFlowText.CounterpartyKey("Alpha Trade MChJ"));
        Assert.Equal(key, CashFlowText.CounterpartyKey("  ALPHA   trade  "));
        Assert.Equal(("От покупателей", "запчасти"), CashFlowText.SplitItem("От покупателей: запчасти"));
        Assert.Equal(("Налоги", (string?)null), CashFlowText.SplitItem("Налоги"));
    }

    [Fact]
    public void Source_key_is_stable_and_counts_identical_rows()
    {
        var entity = Guid.NewGuid();
        var date = new DateOnly(2026, 1, 5);
        string Key(string? counterparty, int occurrence) =>
            CashFlowText.SourceKey(entity, "Основной счёт", date, CashFlowDirection.Out, 194000m, "UZS", counterparty, "Оплата", null, null, occurrence);

        Assert.Equal(Key("ООО «Альфа»", 0), Key("Альфа MChJ", 0));
        Assert.NotEqual(Key("Альфа", 0), Key("Альфа", 1));
        Assert.NotEqual(Key("Альфа", 0), Key("Бета", 0));
        Assert.NotEqual(Key("Альфа", 0),
            CashFlowText.SourceKey(Guid.NewGuid(), "Основной счёт", date, CashFlowDirection.Out, 194000m, "UZS", "Альфа", "Оплата", null, null, 0));
        Assert.StartsWith("import:", Key("Альфа", 0));
    }

    private static readonly Guid Entity = Guid.NewGuid();
    private static readonly Guid ItemA = Guid.NewGuid();
    private static readonly Guid ItemB = Guid.NewGuid();

    private static CashFlowRuleCandidate Rule(Guid item, string? counterparty = null, string? words = null, int priority = 0, CashFlowItemKind kind = CashFlowItemKind.Outflow,
        string? inn = null) =>
        new(Guid.NewGuid(), null, null, null, inn, counterparty, words, item, item == ItemA ? "Статья А" : "Статья Б", kind, null, priority);

    private static CashFlowClassifyInput Op(string? counterparty, string? purpose = null, CashFlowDirection direction = CashFlowDirection.Out, string? inn = null) =>
        new(Entity, direction, null, counterparty, inn, purpose);

    [Fact]
    public void Exact_rule_classifies_automatically_and_history_only_suggests()
    {
        var byRule = CashFlowClassifier.Classify(Op("ООО Гамма"), [Rule(ItemA, "Гамма")], [], 95, 75);
        Assert.Equal(ItemA, byRule.ItemId);
        Assert.Equal(CashFlowClassifiedBy.Rule, byRule.By);
        Assert.Equal(97, byRule.Confidence);

        var withWords = CashFlowClassifier.Classify(Op("Гамма", "Аренда склада за май"), [Rule(ItemA, "Гамма"), Rule(ItemB, "Гамма", "аренда")], [], 95, 75);
        Assert.Equal(ItemB, withWords.ItemId);
        Assert.Equal(99, withWords.Confidence);

        var history = CashFlowClassifier.Classify(Op("Гамма"), [], [new CashFlowHistoryStat(ItemA, "Статья А", CashFlowItemKind.Outflow, 5)], 95, 75);
        Assert.Null(history.ItemId);
        Assert.Equal(ItemA, history.SuggestedItemId);
        Assert.Equal(CashFlowClassifiedBy.History, history.By);
        Assert.True(history.Confidence < 95);

        var little = CashFlowClassifier.Classify(Op("Гамма"), [], [new CashFlowHistoryStat(ItemA, "Статья А", CashFlowItemKind.Outflow, 1)], 95, 75);
        Assert.Null(little.ItemId);
        Assert.Null(little.SuggestedItemId);
    }

    [Fact]
    public void Counterparty_with_several_items_is_not_classified_automatically()
    {
        var stats = new List<CashFlowHistoryStat>
        {
            new(ItemA, "Статья А", CashFlowItemKind.Outflow, 4),
            new(ItemB, "Статья Б", CashFlowItemKind.Outflow, 3),
        };
        var rule = CashFlowClassifier.Classify(Op("Гамма"), [Rule(ItemA, "Гамма")], stats, 95, 75);
        Assert.Null(rule.ItemId);
        Assert.Equal(ItemA, rule.SuggestedItemId);
        Assert.Equal(85, rule.Confidence);

        var noRule = CashFlowClassifier.Classify(Op("Гамма"), [], stats, 95, 75);
        Assert.Null(noRule.ItemId);
        Assert.Null(noRule.SuggestedItemId);
        Assert.Contains("несколько статей", noRule.Note);
    }

    [Fact]
    public void Conflicting_rules_and_wrong_direction_are_not_applied()
    {
        var conflict = CashFlowClassifier.Classify(Op("Гамма"), [Rule(ItemA, "Гамма"), Rule(ItemB, "Гамма")], [], 95, 75);
        Assert.Null(conflict.ItemId);
        Assert.Contains("противоречат", conflict.Note);

        var priority = CashFlowClassifier.Classify(Op("Гамма"), [Rule(ItemA, "Гамма"), Rule(ItemB, "Гамма", priority: 5)], [], 95, 75);
        Assert.Equal(ItemB, priority.ItemId);

        // Статья поступлений к списанию не подходит; перемещение — к обоим направлениям.
        var inflow = CashFlowClassifier.Classify(Op("Гамма"), [Rule(ItemA, "Гамма", kind: CashFlowItemKind.Inflow)], [], 95, 75);
        Assert.Null(inflow.ItemId);
        Assert.True(CashFlowClassifier.Fits(CashFlowItemKind.Transfer, CashFlowDirection.In));
        Assert.True(CashFlowClassifier.Fits(CashFlowItemKind.Transfer, CashFlowDirection.Out));

        // ИНН — точнее названия.
        var inn = CashFlowClassifier.Classify(Op("Другое имя", inn: "123456789"), [Rule(ItemA, "Гамма"), Rule(ItemB, inn: "123456789")], [], 95, 75);
        Assert.Equal(ItemB, inn.ItemId);

        // Порог выше уверенности — только предложение.
        var strict = CashFlowClassifier.Classify(Op("Гамма"), [Rule(ItemA, "Гамма")], [], 98, 75);
        Assert.Null(strict.ItemId);
        Assert.Equal(ItemA, strict.SuggestedItemId);
    }

    [Fact]
    public void Register_and_bank_statement_headers_are_recognized()
    {
        IReadOnlyList<IReadOnlyList<string>> register =
        [
            ["Разнесение платежей"],
            ["Период: 2026"],
            [],
            ["Дата", "Месяц", "Тип операции", "Статья", "Раздел", "Контрагент", "Проект / направление", "Валюта", "Сумма в валюте счёта", "Сумма, сум (±)", "Счёт",
                "Назначение платежа / комментарий", "Источник"],
            ["2026-01-05", "2026-01-01", "Платёж", "Поставщикам: сырьё", "Операционная деятельность", "ИП Тест", "", "UZS", "-194000", "-194000", "Основной", "Оплата", "Банк"],
        ];
        var layout = CashFlowLayouts.Detect(register)!;
        Assert.Equal(3, layout.HeaderRow);
        Assert.Equal(0, layout[CashFlowColumn.Date]);
        Assert.Equal(2, layout[CashFlowColumn.Type]);
        Assert.Equal(3, layout[CashFlowColumn.Item]);
        Assert.Equal(6, layout[CashFlowColumn.Project]);
        Assert.Equal(8, layout[CashFlowColumn.Amount]);
        Assert.Equal(9, layout[CashFlowColumn.AmountUzs]);
        Assert.Equal(10, layout[CashFlowColumn.Account]);
        Assert.Equal(11, layout[CashFlowColumn.Purpose]);

        IReadOnlyList<IReadOnlyList<string>> statement = [["Дата", "№ документа", "Контрагент", "ИНН", "Дебет", "Кредит", "Назначение платежа"]];
        var bank = CashFlowLayouts.Detect(statement)!;
        Assert.Equal(4, bank[CashFlowColumn.Expense]);
        Assert.Equal(5, bank[CashFlowColumn.Income]);
        Assert.Equal(3, bank[CashFlowColumn.Inn]);

        Assert.Null(CashFlowLayouts.Detect([["Дата", "Контрагент", "Назначение"]])); // нет суммы
        var items = CashFlowLayouts.DetectItems([["Справочник"], ["Статья", "Раздел", "Тип", "Когда использовать", "Операций"]])!.Value;
        Assert.Equal((1, 0, 1, 2, 3), (items.HeaderRow, items.Name, items.Section, items.Kind, items.Hint!.Value));
    }

    [Fact]
    public void Report_groups_items_like_the_finance_summary()
    {
        var sales = new CashFlowReportItem(Guid.NewGuid(), "От покупателей: оборудование", CashFlowSection.Operating, CashFlowItemKind.Inflow, 1, true);
        var supply = new CashFlowReportItem(Guid.NewGuid(), "Поставщикам: сырьё", CashFlowSection.Operating, CashFlowItemKind.Outflow, 2, true);
        var equipment = new CashFlowReportItem(Guid.NewGuid(), "Покупка оборудования", CashFlowSection.Investing, CashFlowItemKind.Outflow, 3, true);
        var credit = new CashFlowReportItem(Guid.NewGuid(), "Кредит: получение", CashFlowSection.Financing, CashFlowItemKind.Inflow, 4, true);
        var transfer = new CashFlowReportItem(Guid.NewGuid(), "Перемещение", CashFlowSection.Technical, CashFlowItemKind.Transfer, 5, true);
        var old = new CashFlowReportItem(Guid.NewGuid(), "Старая статья", CashFlowSection.Operating, CashFlowItemKind.Outflow, 6, false);
        var foreign = Guid.NewGuid();
        var facts = new List<CashFlowFactCell>
        {
            new(0, sales.Id, CashFlowDirection.In, 1000, 2),
            new(0, supply.Id, CashFlowDirection.Out, 300, 1),
            new(1, equipment.Id, CashFlowDirection.Out, 500, 1),
            new(1, credit.Id, CashFlowDirection.In, 2000, 1),
            new(0, transfer.Id, CashFlowDirection.Out, 700, 1),
            new(0, transfer.Id, CashFlowDirection.In, 700, 1),
            new(1, null, CashFlowDirection.Out, 40, 1),
            new(1, foreign, CashFlowDirection.Out, 60, 1),
        };
        var plan = new List<CashFlowPlanCell>
        {
            new(2, supply.Id, "planned", CashFlowLayer.Committed, CashFlowDirection.Out, 100),
            new(2, null, "planned", CashFlowLayer.Committed, CashFlowDirection.In, 50),
            new(2, null, "deals", CashFlowLayer.Forecast, CashFlowDirection.In, 900),
        };
        var (sections, net, committed, forecast) = CashFlowReportBuilder.Build(3, [sales, supply, equipment, credit, transfer, old], facts, plan);

        Assert.Equal(["operating", "investing", "financing", "technical", "unclassified", "calendar"], sections.Select(s => s.Code));
        var operating = sections[0];
        Assert.Equal(["Поступления от операционной деятельности", "Платежи по операционной деятельности"], operating.Blocks.Select(b => b.Title));
        Assert.DoesNotContain(operating.Blocks.SelectMany(b => b.Rows), r => r.ItemId == old.Id); // выключенная без сумм — не строка
        Assert.Equal([700m, 0m, -100m], operating.Actual.Zip(operating.Committed, (a, c) => a + c));
        var technical = sections.Single(s => s.Code == "technical");
        Assert.False(technical.InNet);
        Assert.Equal(0m, technical.Actual[0]);
        Assert.Equal(-100m, sections.Single(s => s.Code == "unclassified").Actual[1]); // без статьи и чужая статья
        Assert.Equal([700m, 1400m, 0m], net);
        Assert.Equal([0m, 0m, -50m], committed);
        Assert.Equal([0m, 0m, 900m], forecast);
        var calendar = sections.Single(s => s.Code == "calendar").Blocks.Single().Rows;
        Assert.Contains(calendar, r => r.Key == "cal:planned:in" && r.Committed[2] == 50);
        Assert.Contains(calendar, r => r.Key == "cal:deals" && r.Forecast[2] == 900);
        var supplyRow = operating.Blocks[1].Rows.Single(r => r.ItemId == supply.Id);
        Assert.Equal(("Поставщикам", "сырьё"), (supplyRow.Group, supplyRow.Sub));
        Assert.Equal(-300m, supplyRow.TotalActual);
        Assert.Equal(-100m, supplyRow.TotalPlanned);
    }

    [Fact]
    public void Api_contracts_have_distinct_json_names()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        string[] prefixes = ["CashFlow", "FinanceAccount", "Classification", "Obligation", "PaymentMatch", "MatchCandidate"];
        var types = typeof(CashFlowReport).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(CashFlowReport).Namespace && t.IsPublic && !t.IsAbstract && !t.IsInterface && !t.IsEnum && t.GetConstructors().Length > 0
                        && prefixes.Any(p => t.Name.StartsWith(p, StringComparison.Ordinal)) && t != typeof(CashFlowLayout))
            .ToList();
        Assert.Contains(typeof(CashFlowOperationView), types);
        Assert.Contains(typeof(ObligationView), types);
        foreach (var type in types)
        {
            JsonSerializer.Serialize(RuntimeHelpers.GetUninitializedObject(type), type, options);
        }
    }
}

/// <summary>ДДС на PostgreSQL: справочник, загрузка без повторов, факт только из подтверждённого, доступ, версии, правила, сверка, календарь.</summary>
public class CashFlowTests(FinanceAgentDb fixture) : IClassFixture<FinanceAgentDb>
{
    private static readonly CancellationToken None = CancellationToken.None;

    private Guid Manager => fixture.ManagerId;

    private static DateOnly Today => FieldClock.Today;

    private static DateOnly PrevMonth => new DateOnly(Today.Year, Today.Month, 1).AddMonths(-1);

    // ---------- Подготовка ----------

    private async Task<T> Cash<T>(Func<CashFlowService, Task<T>> action)
    {
        using var scope = fixture.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<CashFlowService>());
    }

    private async Task Cash(Func<CashFlowService, Task> action)
    {
        using var scope = fixture.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<CashFlowService>());
    }

    private async Task<T> Db<T>(Func<OneBaseDbContext, Task<T>> action)
    {
        using var scope = fixture.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private async Task<Guid> UserAsync(params string[] permissions)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var role = new OneBase.Domain.Identity.Role { Name = $"Роль ДДС {tag}" };
        foreach (var code in permissions)
        {
            role.Permissions.Add(new OneBase.Domain.Identity.RolePermission { Code = code });
        }

        var user = new OneBase.Domain.Identity.User { Login = $"cf-{tag}", FullName = $"Сотрудник {tag}" };
        user.Roles.Add(new OneBase.Domain.Identity.UserRole { Role = role });
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<Guid> EntityAsync()
    {
        using var scope = fixture.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>()
            .SaveLegalEntityAsync(Manager, null, new FinLegalEntityInput($"Юрлицо {Guid.NewGuid():N}"[..20], null), None);
    }

    private async Task GrantAsync(Guid entity, Guid user, string level)
    {
        using var scope = fixture.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FinanceAgentAdminService>().SetAccessAsync(Manager, entity, new FinLegalEntityAccessInput(user, level), None);
    }

    /// <summary>Юрлицо и финансист с доступом «подтверждать», правами «Финансы: план» и «Финансы».</summary>
    private async Task<(Guid Entity, Guid Boss)> SetupAsync()
    {
        var entity = await EntityAsync();
        var boss = await UserAsync(Permissions.FinAgentUse, Permissions.FinAgentApprove, Permissions.FinancePlan, Permissions.FinanceRead);
        await GrantAsync(entity, boss, "approve");
        return (entity, boss);
    }

    private Task<Guid> ItemAsync(Guid user, Guid entity, string name, string section = "operating", string kind = "outflow") =>
        Cash(c => c.SaveItemAsync(user, null, new CashFlowItemInput(name, section, kind, LegalEntityId: entity), None));

    private Task<Guid> OpAsync(Guid user, Guid entity, string direction, decimal amount, string? counterparty, DateOnly? date = null, Guid? item = null,
        bool confirm = true, string? purpose = null, string currency = "UZS") =>
        Cash(c => c.CreateOperationAsync(user, new CashFlowOperationInput(entity, null, date ?? Today, direction, amount, currency, Counterparty: counterparty,
            Purpose: purpose, ItemId: item, Confirm: confirm), None));

    private Task<CashFlowOperationView> ViewAsync(Guid user, Guid id) => Cash(async c => (await c.OperationAsync(user, id, None)).Operation);

    private static byte[] Xlsx(params (string Sheet, object?[][] Rows)[] sheets)
    {
        using var workbook = new XLWorkbook();
        foreach (var (name, rows) in sheets)
        {
            var sheet = workbook.AddWorksheet(name);
            for (var r = 0; r < rows.Length; r++)
            {
                for (var c = 0; c < rows[r].Length; c++)
                {
                    var cell = sheet.Cell(r + 1, c + 1);
                    switch (rows[r][c])
                    {
                        case DateOnly d:
                            cell.Value = d.ToDateTime(TimeOnly.MinValue);
                            break;
                        case decimal m:
                            cell.Value = (double)m;
                            break;
                        case int i:
                            cell.Value = i;
                            break;
                        case string s:
                            cell.Value = s;
                            break;
                    }
                }
            }
        }

        using var buffer = new MemoryStream();
        workbook.SaveAs(buffer);
        return buffer.ToArray();
    }

    private static readonly object?[][] ItemRows =
    [
        ["Справочник статей ДДС (тест)"],
        [],
        ["Статья", "Раздел", "Тип", "Когда использовать"],
        ["Операционная деятельность"],
        ["От покупателей: оборудование", "Операционная деятельность", "Поступление", "Оплаты клиентов за оборудование"],
        ["Поставщикам: сырьё", "Операционная деятельность", "Платёж", null],
        ["Поставщикам: импорт", "Операционная деятельность", "Платёж", null],
        ["Банк: комиссии", "Операционная деятельность", "Платёж", null],
        ["Кредиты: погашение", "Финансовая деятельность", "Платёж", null],
        ["Перемещение между счетами", "Технические операции", "Перемещение", "Между своими счетами"],
        ["Странная статья", "Неизвестный раздел", "Платёж", null],
    ];

    // ---------- Справочник и загрузка ----------

    [PostgresFact]
    public async Task Items_import_from_file_creates_the_directory_once()
    {
        var (entity, boss) = await SetupAsync();
        var file = Xlsx(("Справочник статей", ItemRows));
        var first = await Cash(c => c.ImportItemsAsync(boss, new MemoryStream(file), "Разнесение.xlsx", entity, None));
        Assert.Equal((6, 0, 1), (first.Created, first.Existing, first.Conflicts));
        Assert.Contains(first.Messages, m => m.Contains("Странная статья"));
        var again = await Cash(c => c.ImportItemsAsync(boss, new MemoryStream(file), "Разнесение.xlsx", entity, None));
        Assert.Equal((0, 6, 1), (again.Created, again.Existing, again.Conflicts));

        var items = await Cash(c => c.ItemsAsync(boss, None));
        var transfer = items.Single(i => i.LegalEntityId == entity && i.Name == "Перемещение между счетами");
        Assert.Equal(("technical", "transfer", "Между своими счетами"), (transfer.Section, transfer.Kind, transfer.Hint));
        var sales = items.Single(i => i.LegalEntityId == entity && i.Name == "От покупателей: оборудование");
        Assert.Equal(("От покупателей", "оборудование", "inflow"), (sales.Group, sales.Sub, sales.Kind));

        // Без права «Финансы: план» справочник не меняют; перемещение — только технические операции.
        var clerk = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(entity, clerk, "approve");
        await Assert.ThrowsAsync<FieldForbiddenException>(() => ItemAsync(clerk, entity, "Самовольная статья"));
        await Assert.ThrowsAsync<FieldValidationException>(() => ItemAsync(boss, entity, "Перемещение 2", "operating", "transfer"));
        await Assert.ThrowsAsync<FieldConflictException>(() => ItemAsync(boss, entity, "Поставщикам: сырьё"));
    }

    [PostgresFact]
    public async Task Register_is_previewed_loaded_once_and_reported_like_the_summary()
    {
        var (entity, boss) = await SetupAsync();
        await Cash(c => c.ImportItemsAsync(boss, new MemoryStream(Xlsx(("Справочник статей", ItemRows))), "Разнесение.xlsx", entity, None));
        await Db(async db =>
        {
            if (!await db.FinanceRates.AnyAsync(r => r.Currency == "EUR"))
            {
                db.FinanceRates.Add(new FinanceRate { Currency = "EUR", Rate = 14000 });
                await db.SaveChangesAsync();
            }

            return true;
        });
        var eur = await Db(db => db.FinanceRates.Where(r => r.Currency == "EUR").Select(r => r.Rate).SingleAsync());

        var (d1, d2, d3) = (PrevMonth.AddDays(2), PrevMonth.AddDays(5), PrevMonth.AddDays(10));
        object?[] Row(DateOnly? date, string type, string item, string? counterparty, string currency, decimal amount, decimal? uzs, string account, string purpose,
            string? project = null) =>
            [date, null, type, item, "Операционная деятельность", counterparty, project, currency, amount, uzs, account, purpose, "Банк"];
        var file = Xlsx(
            ("Справочник статей", ItemRows),
            ("Разнесение",
            [
                ["Разнесение платежей (тест)"],
                ["Период: прошлый месяц"],
                [],
                ["Дата", "Месяц", "Тип операции", "Статья", "Раздел", "Контрагент", "Проект / направление", "Валюта", "Сумма в валюте счёта", "Сумма, сум (±)", "Счёт",
                    "Назначение платежа / комментарий", "Источник"],
                Row(d1, "Поступление", "От покупателей: оборудование", "ООО «Альфа Тест»", "UZS", 1_500_000m, 1_500_000m, "Основной счёт", "Оплата по договору 7"),
                Row(d1, "Поступление", "От покупателей: оборудование", "ООО «Альфа Тест»", "UZS", 1_500_000m, 1_500_000m, "Основной счёт", "Оплата по договору 7"),
                Row(d2, "Платёж", "Поставщикам: сырьё", "ИП Бета Тест", "UZS", -700_000m, -700_000m, "Основной счёт", "За сырьё"),
                Row(d2, "Перемещение", "Перемещение между счетами", null, "EUR", 100m, 0m, "Валютный счёт EUR", "Конвертация"),
                Row(d3, "Платёж", "Поставщикам: импорт", "Gamma GmbH Test", "EUR", -50m, -720_000m, "Валютный счёт EUR", "Инвойс 15"),
                Row(d3, "Платёж", "Неизвестная статья", "ИП Бета Тест", "UZS", -10_000m, -10_000m, "Основной счёт", "Прочее"),
                ["не дата", null, "Платёж", "Банк: комиссии", null, null, null, "UZS", -5m, -5m, "Основной счёт", "Ошибка", "Банк"],
                ["Итого", null, null, null, null, null, null, null, 2_000_000m, null, null, null, null],
                Row(d3, "Платёж", "Банк: комиссии", null, "UZS", -15_000m, -15_000m, "Основной счёт", "Комиссия банка"),
                Row(d1, "Поступление", "От покупателей: оборудование", "ООО «Альфа Тест»", "UZS", 200_000m, 200_000m, "Основной счёт", "Оплата 8", "Несуществующее направление"),
            ]));
        var options = new CashFlowImportOptions(entity, CreateAccounts: true, Confirm: true);

        var preview = await Cash(c => c.PreviewImportAsync(boss, new MemoryStream(file), "Разнесение_тест.xlsx", options, None));
        Assert.Equal("Разнесение", preview.Sheet);
        Assert.Equal(4, preview.HeaderRow);
        Assert.Equal((9, 8, 0, 0, 1), (preview.Total, preview.New, preview.Loaded, preview.PossibleDuplicates, preview.Errors));
        Assert.Equal((7, 1), (preview.WithItem, preview.WithoutItem));
        Assert.Equal(["Валютный счёт EUR", "Основной счёт"], preview.NewAccounts);
        Assert.Equal(["Несуществующее направление"], preview.UnknownProjects);
        Assert.Equal(0, preview.MissingRates);
        Assert.False(preview.FileLoadedBefore);
        Assert.Equal(3_200_000m + 100 * eur, preview.InUzs);
        Assert.Equal(1_445_000m, preview.OutUzs);
        Assert.Contains(preview.Rows, r => r.Status == "error" && r.Message!.Contains("не дата"));
        Assert.Contains(preview.Rows, r => r.Status == "warning" && r.Message!.Contains("Неизвестная статья"));

        var result = await Cash(c => c.ImportAsync(boss, new MemoryStream(file), "Разнесение_тест.xlsx", options, None));
        Assert.Equal((8, 8, 2, 1), (result.Created, result.Confirmed, result.AccountsCreated, result.Failed));

        // Оригинал — в хранилище, ключ по юрлицу (без названий).
        var keys = new List<string>();
        await foreach (var key in fixture.Storage.ListKeysAsync())
        {
            keys.Add(key);
        }

        Assert.Contains(keys, k => k.StartsWith($"finance-documents/{entity:N}/") && k.EndsWith($"/imports/{result.ImportId:N}/original.xlsx"));
        var download = await Cash(c => c.ImportFileAsync(boss, result.ImportId, None));
        Assert.Equal(file.Length, download.Content.Length);

        var ops = await Db(db => db.CashFlowOperations.Where(o => o.ImportId == result.ImportId).ToListAsync());
        Assert.All(ops, o => Assert.Equal(CashFlowOperationStatus.Confirmed, o.Status));
        Assert.Equal(2, ops.Count(o => o.Amount == 1_500_000m)); // одинаковые строки файла — две операции
        var transfer = ops.Single(o => o.Currency == "EUR" && o.Direction == CashFlowDirection.In);
        Assert.Equal((100 * eur, "plan"), (transfer.AmountUzs, transfer.RateSource));
        var import = ops.Single(o => o.Currency == "EUR" && o.Direction == CashFlowDirection.Out);
        Assert.Equal((720_000m, "file", CashFlowClassifiedBy.Import), (import.AmountUzs, import.RateSource, import.ClassifiedBy));
        var unknown = ops.Single(o => o.Amount == 10_000m);
        Assert.Null(unknown.ItemId);

        // Тот же файл ещё раз — ничего нового.
        var again = await Cash(c => c.PreviewImportAsync(boss, new MemoryStream(file), "Разнесение_тест.xlsx", options, None));
        Assert.Equal((8, 0, true), (again.Loaded, again.New, again.FileLoadedBefore));
        await Assert.ThrowsAsync<FieldValidationException>(() => Cash(c => c.ImportAsync(boss, new MemoryStream(file), "Разнесение_тест.xlsx", options, None)));
        Assert.Equal(8, await Db(db => db.CashFlowOperations.CountAsync(o => o.LegalEntityId == entity)));

        var report = await Cash(c => c.ReportAsync(boss, entity, PrevMonth, 2, None));
        Assert.Equal(1, report.CurrentMonth);
        var operating = report.Sections.Single(s => s.Code == "operating");
        Assert.Equal(3_200_000m, operating.Blocks[0].Actual[0]);
        Assert.Equal(-1_435_000m, operating.Blocks[1].Actual[0]);
        Assert.Equal(100 * eur, report.Sections.Single(s => s.Code == "technical").Actual[0]);
        Assert.Equal(-10_000m, report.Sections.Single(s => s.Code == "unclassified").Actual[0]);
        Assert.Equal(3_200_000m - 1_435_000m - 10_000m, report.NetActual[0]); // перемещения в поток не входят
        Assert.Contains(operating.Blocks[1].Rows, r => r.Title == "Поставщикам: сырьё" && r.Actual[0] == -700_000m && r.Operations == 1);
        Assert.Contains(report.Sections.Single(s => s.Code == "financing").Blocks[0].Rows, r => r.Title == "Кредиты: погашение" && r.TotalActual == 0);
        Assert.Equal(2, report.Accounts.Count);
        Assert.All(report.Accounts, a => Assert.True(a.MissingOpening));
    }

    [PostgresFact]
    public async Task Import_without_file_storage_creates_nothing_and_says_why()
    {
        var (entity, boss) = await SetupAsync();
        var file = Xlsx(("Выписка",
        [
            ["Дата", "Контрагент", "Назначение платежа", "Дебет", "Кредит"],
            [Today.AddDays(-1), "ООО Хранилище Тест", "Оплата по счёту 5", 70_000m, null],
        ]));
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var cash = new CashFlowService(sp.GetRequiredService<OneBaseDbContext>(), sp.GetRequiredService<OneBase.Application.Abstractions.IReportReader>(), new BrokenStorage(),
            sp.GetRequiredService<OneBase.Application.Abstractions.IAuditLogger>(), sp.GetRequiredService<TimeProvider>());
        var error = await Assert.ThrowsAsync<FieldConflictException>(() =>
            cash.ImportAsync(boss, new MemoryStream(file), "выписка.xlsx", new CashFlowImportOptions(entity, CreateAccounts: true), None));
        Assert.Contains("Хранилище файлов недоступно", error.Message);
        Assert.Equal((0, 0, 0), await Db(async db => (
            await db.CashFlowImports.CountAsync(i => i.LegalEntityId == entity),
            await db.CashFlowOperations.CountAsync(o => o.LegalEntityId == entity),
            await db.FinanceBankAccounts.CountAsync(a => a.LegalEntityId == entity))));
    }

    /// <summary>Хранилище, которое не отвечает: загрузка выписки не должна оставить ни операций, ни счетов, ни записи о загрузке.</summary>
    private sealed class BrokenStorage : OneBase.Application.Abstractions.IFileStorage
    {
        public Task PutAsync(string objectKey, Stream content, long sizeBytes, string contentType, CancellationToken ct = default) =>
            throw new IOException("storage is down");

        public Task DownloadAsync(string objectKey, Stream destination, CancellationToken ct = default) => throw new IOException("storage is down");

        public Task DeleteAsync(string objectKey, CancellationToken ct = default) => throw new IOException("storage is down");

        public IAsyncEnumerable<string> ListKeysAsync(CancellationToken ct = default) => throw new IOException("storage is down");
    }

    [PostgresFact]
    public async Task Possible_duplicates_are_skipped_unless_allowed_and_pending_import_is_confirmed_later()
    {
        var (entity, boss) = await SetupAsync();
        var day = Today.AddDays(-3);
        await OpAsync(boss, entity, "out", 330_000m, "ООО Дельта Тест", day, purpose: "Оплата вручную");
        var file = Xlsx(("Выписка",
        [
            ["Дата", "Контрагент", "Назначение платежа", "Дебет", "Кредит"],
            [day.AddDays(1), "Дельта Тест MChJ", "Оплата по счёту 12", 330_000m, null],
            [day, "ООО Эпсилон Тест", "Поступление", null, 90_000m],
        ]));
        var options = new CashFlowImportOptions(entity);
        var preview = await Cash(c => c.PreviewImportAsync(boss, new MemoryStream(file), "выписка.xlsx", options, None));
        Assert.Equal((1, 1), (preview.New, preview.PossibleDuplicates));
        Assert.Contains(preview.Rows, r => r.Status == "duplicate" && r.Direction == "out");

        var first = await Cash(c => c.ImportAsync(boss, new MemoryStream(file), "выписка.xlsx", options, None));
        Assert.Equal((1, 1, 0), (first.Created, first.Skipped, first.Confirmed));
        var pending = await Cash(c => c.OperationsAsync(boss, new CashFlowOperationSearch(entity, Status: "pending"), None));
        Assert.Single(pending.Items);
        Assert.Equal("in", pending.Items[0].Direction);
        Assert.Equal(1, pending.Totals.Pending);

        var allowed = await Cash(c => c.ImportAsync(boss, new MemoryStream(file), "выписка.xlsx", options with { IncludePossibleDuplicates = true }, None));
        Assert.Equal(1, allowed.Created);
        var imports = await Cash(c => c.ImportsAsync(boss, entity, None));
        Assert.Equal(2, imports.Count);
        Assert.All(imports, i => Assert.Equal(1, i.Pending));

        var clerk = await UserAsync(Permissions.FinAgentUse);
        await GrantAsync(entity, clerk, "submit");
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Cash(c => c.ConfirmImportAsync(clerk, first.ImportId, None)));
        Assert.Equal(1, await Cash(c => c.ConfirmImportAsync(boss, first.ImportId, None)));
        Assert.Equal(1, await Cash(c => c.ConfirmImportAsync(boss, allowed.ImportId, None)));
        var duplicate = (await Cash(c => c.OperationsAsync(boss, new CashFlowOperationSearch(entity, ImportId: allowed.ImportId), None))).Items.Single().Id;
        var card = await Cash(c => c.OperationAsync(boss, duplicate, None));
        Assert.Single(card.PossibleDuplicates); // двойной учёт виден в карточке
        Assert.Contains(card.History, h => h.Action == "confirmed");
    }

    // ---------- Факт, доступ, версии ----------

    [PostgresFact]
    public async Task Only_confirmed_operations_are_actual()
    {
        var (entity, boss) = await SetupAsync();
        var day = Today.AddDays(-1);
        var confirmed = await OpAsync(boss, entity, "in", 1_000m, "Клиент Тест", day);
        var pending = await OpAsync(boss, entity, "in", 50m, "Клиент Тест", day, confirm: false);
        var month = new DateOnly(day.Year, day.Month, 1);
        async Task<decimal> ActualAsync() => (await Cash(c => c.ReportAsync(boss, entity, month, 1, None))).NetActual[0];

        Assert.Equal(1_000m, await ActualAsync());
        var report = await Cash(c => c.ReportAsync(boss, entity, month, 1, None));
        Assert.Contains(report.Warnings, w => w.Contains("ждут подтверждения"));

        var view = await ViewAsync(boss, pending);
        await Cash(c => c.SetStatusAsync(boss, pending, "confirmed", view.Version, None));
        Assert.Equal(1_050m, await ActualAsync());

        view = await ViewAsync(boss, confirmed);
        await Cash(c => c.SetStatusAsync(boss, confirmed, "rejected", view.Version, None));
        Assert.Equal(50m, await ActualAsync());
        var rejected = await ViewAsync(boss, confirmed);
        Assert.False(rejected.CanEdit);
        Assert.True(rejected.CanConfirm);

        view = await ViewAsync(boss, pending);
        await Cash(c => c.DeleteOperationAsync(boss, pending, view.Version, None));
        Assert.Equal(0m, await ActualAsync());
        await Assert.ThrowsAsync<FieldNotFoundException>(() => ViewAsync(boss, pending));
    }

    [PostgresFact]
    public async Task Operations_without_rate_are_reported_apart_from_transfers()
    {
        var (entity, boss) = await SetupAsync();
        Assert.False(await Db(db => db.FinanceRates.AnyAsync(r => r.Currency == "KZT")));
        var transfer = await ItemAsync(boss, entity, $"Перемещение {Guid.NewGuid():N}"[..20], "technical", "transfer");
        var fee = await ItemAsync(boss, entity, $"Комиссия {Guid.NewGuid():N}"[..18]);
        var day = Today.AddDays(-1);
        await OpAsync(boss, entity, "in", 5_000m, null, day, transfer, currency: "KZT");
        await OpAsync(boss, entity, "out", 300m, "Банк Тест", day, fee, currency: "KZT");
        await OpAsync(boss, entity, "out", 1_000m, "Банк Тест", day, fee);

        var report = await Cash(c => c.ReportAsync(boss, entity, new DateOnly(day.Year, day.Month, 1), 1, None));
        Assert.Equal(-1_000m, report.NetActual[0]);
        Assert.Contains(report.Warnings, w => w.StartsWith("1 подтверждённых операций без суммы в сумах"));
        Assert.Contains(report.Warnings, w => w.StartsWith("1 перемещений между своими счетами без суммы в сумах"));
    }

    [PostgresFact]
    public async Task Currency_amount_equal_to_sums_or_far_from_the_rate_is_flagged_in_preview()
    {
        var (entity, boss) = await SetupAsync();
        await Db(async db =>
        {
            if (!await db.FinanceRates.AnyAsync(r => r.Currency == "EUR"))
            {
                db.FinanceRates.Add(new FinanceRate { Currency = "EUR", Rate = 14000 });
                await db.SaveChangesAsync();
            }

            return true;
        });
        var day = Today.AddDays(-1);
        var file = Xlsx(("Выписка",
        [
            ["Дата", "Тип операции", "Валюта", "Сумма в валюте счёта", "Сумма, сум (±)", "Счёт", "Назначение платежа"],
            [day, "Платёж", "EUR", -650_000m, -650_000m, "Счёт EUR", "Сумы в колонке валюты"],
            [day, "Платёж", "EUR", -1_000m, -10_000m, "Счёт EUR", "Курс 10 сумов за евро"],
            [day, "Платёж", "KZT", -1_000m, -25_000m, "Счёт KZT", "Курса нет — сверять не с чем"],
        ]));

        var preview = await Cash(c => c.PreviewImportAsync(boss, new MemoryStream(file), "Выписка.xlsx", new CashFlowImportOptions(entity, CreateAccounts: true), None));
        Assert.Equal((3, 3, 0), (preview.Total, preview.New, preview.Errors));
        Assert.Equal(0, preview.MissingRates);
        Assert.Contains(preview.Rows, r => r.Status == "warning" && r.Message!.Contains("около 1 сума"));
        Assert.Contains(preview.Rows, r => r.Status == "warning" && r.Message!.Contains("сильно отличается"));
        Assert.Equal(2, preview.Rows.Count(r => r.Status == "warning"));
    }

    [PostgresFact]
    public async Task Access_levels_are_enforced()
    {
        var (entity, boss) = await SetupAsync();
        var other = await EntityAsync();
        var viewer = await UserAsync(Permissions.FinAgentUse);
        var submitter = await UserAsync(Permissions.FinAgentUse, Permissions.FinAgentApprove);
        await GrantAsync(entity, viewer, "view");
        await GrantAsync(entity, submitter, "submit");

        await Assert.ThrowsAsync<FieldForbiddenException>(() => OpAsync(viewer, entity, "out", 10m, "Тест", confirm: false));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => OpAsync(submitter, entity, "out", 10m, "Тест", confirm: true));
        var mine = await OpAsync(submitter, entity, "out", 10m, "Тест", confirm: false);
        var view = await ViewAsync(submitter, mine);
        Assert.True(view.CanEdit);
        Assert.False(view.CanConfirm);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Cash(c => c.SetStatusAsync(submitter, mine, "confirmed", view.Version, None)));

        var visible = await Cash(c => c.OperationsAsync(viewer, new CashFlowOperationSearch(entity), None));
        Assert.Contains(visible.Items, o => o.Id == mine && !o.CanEdit && !o.CanConfirm);

        // Чужое юрлицо: ни ленты, ни отчёта, ни карточки.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Cash(c => c.OperationsAsync(viewer, new CashFlowOperationSearch(other), None)));
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Cash(c => c.ReportAsync(viewer, other, null, 12, None)));
        var foreign = await OpAsync(Manager, other, "in", 5m, "Чужой", confirm: false);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => ViewAsync(viewer, foreign));

        // Сотрудник без finagent.use — нет доступа вообще.
        var stranger = await UserAsync(Permissions.FinanceRead);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => Cash(c => c.OptionsAsync(stranger, None)));

        var options = await Cash(c => c.OptionsAsync(viewer, None));
        Assert.Equal([(entity, "view")], options.LegalEntities.Select(e => (e.Id, e.Level)));
        Assert.False(options.CanPlan);
    }

    [PostgresFact]
    public async Task Stale_version_is_rejected_and_changes_are_kept_in_history()
    {
        var (entity, boss) = await SetupAsync();
        var item = await ItemAsync(boss, entity, "Хозяйственные расходы");
        var id = await OpAsync(boss, entity, "out", 120_000m, "ИП Канцтовары Тест", Today.AddDays(-2), confirm: false);
        var view = await ViewAsync(boss, id);
        var input = new CashFlowOperationInput(entity, null, view.Date, "out", 125_000m, "UZS", Counterparty: view.Counterparty, ItemId: item, Version: view.Version);
        await Cash(c => c.UpdateOperationAsync(boss, id, input, None));
        await Assert.ThrowsAsync<FieldConflictException>(() => Cash(c => c.UpdateOperationAsync(boss, id, input with { Amount = 130_000m }, None)));

        var card = await Cash(c => c.OperationAsync(boss, id, None));
        Assert.Equal((125_000m, item, "manual"), (card.Operation.Amount, card.Operation.ItemId, card.Operation.ClassifiedBy));
        static string Plain(string? text) => new((text ?? "").Select(ch => char.IsWhiteSpace(ch) ? ' ' : ch).ToArray()); // разряды — неразрывным пробелом
        Assert.Contains(card.History, h => h is { Action: "updated", Field: "amount" } && Plain(h.After) == "125 000" && Plain(h.Before) == "120 000");
        Assert.Contains(card.History, h => h is { Action: "updated", Field: "item", After: "Хозяйственные расходы" });

        // Будущая дата, статья поступлений к списанию, валюта не счёта — отказ.
        await Assert.ThrowsAsync<FieldValidationException>(() => OpAsync(boss, entity, "out", 1m, "Тест", Today.AddDays(1)));
        var inflow = await ItemAsync(boss, entity, "Прочие поступления", kind: "inflow");
        await Assert.ThrowsAsync<FieldValidationException>(() => OpAsync(boss, entity, "out", 1m, "Тест", item: inflow));
        var account = await Cash(c => c.SaveAccountAsync(boss, null, new FinanceAccountInput(entity, "Карта", "card", "UZS", OpeningBalance: 1_000_000m,
            OpeningDate: Today.AddDays(-30)), None));
        await Assert.ThrowsAsync<FieldValidationException>(() => Cash(c => c.CreateOperationAsync(boss,
            new CashFlowOperationInput(entity, account, Today, "out", 1m, "USD"), None)));
        await Cash(c => c.CreateOperationAsync(boss, new CashFlowOperationInput(entity, account, Today, "out", 250_000m, Confirm: true), None));
        var balance = (await Cash(c => c.AccountsAsync(boss, None))).Single(a => a.Id == account);
        Assert.Equal((750_000m, 1), (balance.Balance, balance.Operations));
    }

    // ---------- Правила ----------

    [PostgresFact]
    public async Task Remembered_rule_classifies_next_operation_and_ambiguous_counterparty_is_only_suggested()
    {
        var (entity, boss) = await SetupAsync();
        var rent = await ItemAsync(boss, entity, "Аренда");
        var service = await ItemAsync(boss, entity, "Обслуживание");

        var first = await OpAsync(boss, entity, "out", 5_000_000m, "ООО «Гамма Тест»", purpose: "Оплата");
        var view = await ViewAsync(boss, first);
        Assert.Null(view.ItemId);
        await Cash(c => c.ClassifyAsync(boss, first, new CashFlowClassifyRequest(rent, null, view.Version, Remember: true), None));
        var rules = (await Cash(c => c.RulesAsync(boss, None))).Where(r => r.LegalEntityId == entity).ToList();
        var rule = Assert.Single(rules);
        Assert.Equal(("ООО «Гамма Тест»", "out", rent), (rule.Counterparty, rule.Direction, rule.ItemId));
        Assert.Contains(await Cash(c => c.RuleHistoryAsync(boss, rule.Id, None)), h => h.Action == "created");

        var second = await ViewAsync(boss, await OpAsync(boss, entity, "out", 5_000_000m, "Гамма Тест MChJ"));
        Assert.Equal((rent, "rule", 97), (second.ItemId, second.ClassifiedBy, second.Confidence));

        // Другой вид операций того же контрагента вручную — правило по контрагенту больше не разносит само, только предлагает.
        var third = await OpAsync(boss, entity, "out", 800_000m, "Гамма Тест", purpose: "Обслуживание кондиционеров");
        view = await ViewAsync(boss, third);
        await Cash(c => c.ClassifyAsync(boss, third, new CashFlowClassifyRequest(service, null, view.Version), None));
        var fourth = await ViewAsync(boss, await OpAsync(boss, entity, "out", 700_000m, "Гамма Тест", purpose: "Счёт 44"));
        Assert.Null(fourth.ItemId);
        Assert.Equal((rent, 85), (fourth.SuggestedItemId, fourth.Confidence));

        // Правило со словами назначения точнее: разносит автоматически.
        await Cash(c => c.SaveRuleAsync(boss, null, new ClassificationRuleInput(service, entity, "out", Counterparty: "Гамма Тест", PurposeWords: "обслуживание"), None));
        var fifth = await ViewAsync(boss, await OpAsync(boss, entity, "out", 900_000m, "Гамма Тест", purpose: "Обслуживание за июнь"));
        Assert.Equal((service, 99), (fifth.ItemId, fifth.Confidence));

        // Применение правил к неразнесённым: предложение остаётся предложением, разнесённое не меняется.
        var applied = await Cash(c => c.ApplyRulesAsync(boss, entity, None));
        Assert.Equal((1, 0, 1), (applied.Checked, applied.Classified, applied.Suggested));
        Assert.Equal(rent, (await ViewAsync(boss, first)).ItemId);

        var candidates = await Cash(c => c.RuleCandidatesAsync(boss, entity, None));
        Assert.DoesNotContain(candidates, x => x.Operations < 3);
    }

    [PostgresFact]
    public async Task Conflicting_rules_are_rejected_and_priority_decides()
    {
        var (entity, boss) = await SetupAsync();
        var a = await ItemAsync(boss, entity, "Логистика");
        var b = await ItemAsync(boss, entity, "Таможня");
        var input = new ClassificationRuleInput(a, entity, "out", CounterpartyInn: "301234567");
        var first = await Cash(c => c.SaveRuleAsync(boss, null, input, None));
        await Assert.ThrowsAsync<FieldConflictException>(() => Cash(c => c.SaveRuleAsync(boss, null, input, None)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Cash(c => c.SaveRuleAsync(boss, null, input with { ItemId = b }, None)));
        await Assert.ThrowsAsync<FieldValidationException>(() => Cash(c => c.SaveRuleAsync(boss, null, new ClassificationRuleInput(a, entity), None)));
        var second = await Cash(c => c.SaveRuleAsync(boss, null, input with { ItemId = b, Priority = 10 }, None));

        var op = await ViewAsync(boss, await Cash(c => c.CreateOperationAsync(boss,
            new CashFlowOperationInput(entity, null, Today, "out", 10m, Counterparty: "Кто-то", CounterpartyInn: "301 234 567", Confirm: true), None)));
        Assert.Equal(b, op.ItemId);

        var rules = await Cash(c => c.RulesAsync(boss, None));
        var rule = rules.Single(r => r.Id == second);
        Assert.Equal(1, rule.Applied);
        await Cash(c => c.SetRuleEnabledAsync(boss, second, false, rule.Version, None));
        await Assert.ThrowsAsync<FieldConflictException>(() => Cash(c => c.SetRuleEnabledAsync(boss, second, true, rule.Version, None)));
        Assert.Equal(["created", "disabled"], (await Cash(c => c.RuleHistoryAsync(boss, second, None))).Select(h => h.Action));
        var again = await ViewAsync(boss, await Cash(c => c.CreateOperationAsync(boss,
            new CashFlowOperationInput(entity, null, Today, "out", 11m, CounterpartyInn: "301234567", Confirm: true), None)));
        Assert.Equal(a, again.ItemId);
        Assert.NotEqual(first, second);
    }

    // ---------- Обязательства и сверка ----------

    [PostgresFact]
    public async Task Matching_closes_obligation_partially_and_fully_without_double_counting()
    {
        var (entity, boss) = await SetupAsync();
        var item = await ItemAsync(boss, entity, "Поставщикам: материалы");
        var obligation = await Cash(c => c.CreateObligationAsync(boss,
            new ObligationInput(entity, Today.AddDays(-2), "out", 1_000_000m, "UZS", item, "ООО Поставщик Тест", null, "INV-77"), None));
        var op1 = await OpAsync(boss, entity, "out", 400_000m, "Поставщик Тест", Today.AddDays(-5), item, purpose: "Предоплата по INV-77");
        var op2 = await OpAsync(boss, entity, "out", 700_000m, "Поставщик Тест", Today.AddDays(-1), item);
        var pending = await OpAsync(boss, entity, "out", 1_000m, "Поставщик Тест", confirm: false);

        var card = await Cash(c => c.ObligationAsync(boss, obligation, None));
        Assert.Contains(card.Candidates, x => x.OperationId == op1 && x.Reason.Contains("номер документа"));
        await Assert.ThrowsAsync<FieldConflictException>(() => Cash(c => c.MatchAsync(boss, new PaymentMatchInput(obligation, pending), None)));

        await Cash(c => c.MatchAsync(boss, new PaymentMatchInput(obligation, op1), None));
        var partial = (await Cash(c => c.ObligationAsync(boss, obligation, None))).Obligation;
        Assert.Equal(("partial", 600_000m, (DateOnly?)null), (partial.Status, partial.Remaining, partial.PaidOn));

        var second = await Cash(c => c.MatchAsync(boss, new PaymentMatchInput(obligation, op2), None));
        var closed = (await Cash(c => c.ObligationAsync(boss, obligation, None))).Obligation;
        Assert.Equal(("matched", 0m, (DateOnly?)Today.AddDays(-1)), (closed.Status, closed.Remaining, closed.PaidOn));
        Assert.Equal(600_000m, (await ViewAsync(boss, op2)).MatchedAmount);
        await Assert.ThrowsAsync<FieldConflictException>(() => Cash(c => c.MatchAsync(boss, new PaymentMatchInput(obligation, op2, 1m), None)));

        // Календарь: закрытое не показывается; после снятия сверки — только остаток.
        using (var scope = fixture.Services.CreateScope())
        {
            var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
            Assert.DoesNotContain((await crm.CalendarAsync(Today.AddDays(-7), 2, None)).Items, i => i.Id == obligation);
        }

        await Cash(c => c.UnmatchAsync(boss, second, None));
        var reopened = (await Cash(c => c.ObligationAsync(boss, obligation, None))).Obligation;
        Assert.Equal(("partial", 600_000m, (DateOnly?)null), (reopened.Status, reopened.Remaining, reopened.PaidOn));
        using (var scope = fixture.Services.CreateScope())
        {
            var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
            var plan = new PlanContext(boss, true);
            var row = (await crm.CalendarAsync(Today.AddDays(-7), 2, None)).Items.Single(i => i.Id == obligation);
            Assert.Equal(600_000m, row.Amount);
            await Assert.ThrowsAsync<FieldConflictException>(() => crm.DeletePlannedAsync(plan, obligation, false, None));
            await Assert.ThrowsAsync<FieldConflictException>(() => crm.UpdatePlannedAsync(plan, obligation,
                new PlannedInput(Today.AddDays(-2), "Out", "Supplier", 300_000m, "UZS", null, null, null, null, null), None));
            var planned = (await crm.SearchPlannedAsync(new PlannedSearch(null, null, null, "open", 1, 200), None)).Items.Single(p => p.Id == obligation);
            Assert.Equal(400_000m, planned.MatchedAmount);
        }

        // Сверенную оплату не удалить и не отклонить; факт и обязательство в отчёте — без двойного счёта.
        var op1View = await ViewAsync(boss, op1);
        await Assert.ThrowsAsync<FieldConflictException>(() => Cash(c => c.DeleteOperationAsync(boss, op1, op1View.Version, None)));
        await Assert.ThrowsAsync<FieldConflictException>(() => Cash(c => c.SetStatusAsync(boss, op1, "rejected", op1View.Version, None)));
        var report = await Cash(c => c.ReportAsync(boss, entity, new DateOnly(Today.Year, Today.Month, 1), 1, None));
        var row2 = report.Sections.SelectMany(s => s.Blocks).SelectMany(b => b.Rows).Single(r => r.ItemId == item);
        var actual = (Today.AddDays(-5).Month == Today.Month ? -400_000m : 0) + (Today.AddDays(-1).Month == Today.Month ? -700_000m : 0);
        Assert.Equal((actual, -600_000m), (row2.Actual[0], row2.Committed[0]));
    }

    [PostgresFact]
    public async Task Concurrent_matches_cannot_overclose_an_obligation()
    {
        var (entity, boss) = await SetupAsync();
        for (var round = 0; round < 3; round++)
        {
            var obligation = await Cash(c => c.CreateObligationAsync(boss, new ObligationInput(entity, Today, "in", 500_000m, "UZS", null, "Клиент Тест"), None));
            var a = await OpAsync(boss, entity, "in", 500_000m, "Клиент Тест");
            var b = await OpAsync(boss, entity, "in", 500_000m, "Клиент Тест");
            var results = await Task.WhenAll(new[] { a, b }.Select(async op =>
            {
                try
                {
                    await Cash(c => c.MatchAsync(boss, new PaymentMatchInput(obligation, op), None));
                    return true;
                }
                catch (FieldConflictException)
                {
                    return false;
                }
            }));
            Assert.Single(results, r => r);
            var payment = await Db(db => db.FinancePlannedPayments.AsNoTracking().SingleAsync(p => p.Id == obligation));
            Assert.Equal(500_000m, payment.MatchedAmount);
            Assert.Equal(1, await Db(db => db.PaymentMatches.CountAsync(m => m.PlannedPaymentId == obligation)));
            Assert.Equal(500_000m, await Db(db => db.CashFlowOperations.Where(o => o.Id == a || o.Id == b).SumAsync(o => o.MatchedAmount)));
        }
    }

    [PostgresFact]
    public async Task Different_currencies_need_both_amounts_and_procurement_payment_with_matches_is_kept()
    {
        var (entity, boss) = await SetupAsync();
        var supplier = new ProcurementSupplier { Name = $"Поставщик {Guid.NewGuid():N}"[..20] };
        var order = new ProcurementPurchaseOrder { Number = $"PO-{Guid.NewGuid():N}"[..12], SupplierId = supplier.Id, ResponsibleId = boss };
        var payment = new FinancePlannedPayment
        {
            Date = Today, Flow = FinanceFlow.Out, Category = FinancePaymentCategory.Supplier, Amount = 100m, Currency = "USD", PurchaseOrderId = order.Id, LegalEntityId = entity,
        };
        await Db(async db =>
        {
            db.ProcurementSuppliers.Add(supplier);
            db.ProcurementPurchaseOrders.Add(order);
            db.FinancePlannedPayments.Add(payment);
            await db.SaveChangesAsync();
            return true;
        });
        var op = await OpAsync(boss, entity, "out", 1_250_000m, "Поставщик");
        await Assert.ThrowsAsync<FieldValidationException>(() => Cash(c => c.MatchAsync(boss, new PaymentMatchInput(payment.Id, op), None)));
        await Cash(c => c.MatchAsync(boss, new PaymentMatchInput(payment.Id, op, 40m, 500_000m), None));
        var view = await ViewAsync(boss, op);
        Assert.Equal(500_000m, view.MatchedAmount);

        using var scope = fixture.Services.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<ProcurementOrderService>();
        var ctx = new ProcurementContext(boss, new HashSet<string> { Permissions.FinancePlan }, null, new HashSet<Guid>());
        var error = await Assert.ThrowsAsync<FieldConflictException>(() => orders.DeleteMoneyAsync(ctx, payment.Id, None));
        Assert.Contains("сверен", error.Message);
    }
}
