using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Finance;
using OneBase.Domain.Identity;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Состояние товара без продаж и закупок в 1С (остатки только из файла): «залежалось» не определить.</summary>
public class GoodsStockFileMathTests
{
    [Fact]
    public void Without_any_1C_movement_a_stocked_item_is_not_called_stale()
    {
        var today = new DateOnly(2026, 12, 22);
        Assert.Equal(CrmGoodsMath.Stale, CrmGoodsMath.Status(today, 10, null, 0, null, null, null));
        Assert.Equal(CrmGoodsMath.Ok, CrmGoodsMath.Status(today, 10, null, 0, null, null, null, movementKnown: false));
        Assert.Equal(CrmGoodsMath.Order, CrmGoodsMath.Status(today, 10, 20, 0, null, null, null, movementKnown: false));
        Assert.Equal(CrmGoodsMath.None, CrmGoodsMath.Status(today, 0, null, 0, null, null, null, movementKnown: false));
    }
}

/// <summary>Общее для тестов остатков из файла: пользователи, файл-таблица в памяти, загрузка.</summary>
internal static class StockFiles
{
    public sealed class Reader(params ReportSheet[] sheets) : IReportReader
    {
        public IReadOnlyCollection<string> Extensions => [".xlsx"];

        public ReportDocument Read(Stream content, string fileName) => new(sheets);
    }

    public static ReportSheet Sheet(string title, params string[][] rows) =>
        new("Остатки", [[title], ["Номенклатура", "Артикул", "Группа", "Счёт", "Количество", "Сумма"], .. rows], rows.Length + 2, 6, false);

    public static async Task<(GoodsContext Head, GoodsContext Seller)> UsersAsync(DataManagerDb fixture, string s)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var (head, seller) = (new User { Login = $"stock-head-{s}", FullName = $"Снабженец {s}" }, new User { Login = $"stock-seller-{s}", FullName = $"Продавец {s}" });
        db.Users.AddRange(head, seller);
        await db.SaveChangesAsync();
        return (new GoodsContext(head.Id, true), new GoodsContext(seller.Id, false));
    }

    public static async Task<GoodsStockImportResult> LoadAsync(DataManagerDb fixture, GoodsContext ctx, ReportSheet sheet, bool dryRun = false)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        return await new GoodsImportService(db, new Reader(sheet), fixture.Clock).ImportStockAsync(ctx, Stream.Null, "ostatki.xlsx", default, dryRun);
    }

    public static async Task<GoodsPage> PageAsync(DataManagerDb fixture, string search)
    {
        using var scope = fixture.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CrmService>().SearchGoodsAsync(new GoodsSearch(search), default);
    }
}

/// <summary>Остатки склада из файла, пока 1С не подключена (своя база: остатков 1С в ней нет).</summary>
public class GoodsStockFileDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    [PostgresFact]
    public async Task Stock_from_a_file_feeds_goods_counts_and_plan_and_a_reload_replaces_only_its_month()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 22, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var (head, seller) = await StockFiles.UsersAsync(fixture, s);
        var november = StockFiles.Sheet("Оборотно-сальдовая ведомость по счету 2910 за 01.01.2025 - 15.11.2026",
            [$"Клипса тест {s}", "", $"Клипсы {s}", "2910", "1 000", "120 000,50"],
            [$"Нож тест {s}", $"N-{s}", $"Запчасти {s}", "", "2", "500 000"],
            [$"Клипса тест {s}", "", $"Клипсы {s}", "2910", "500", "60 000"],
            [$"Резина тест {s}", $"R-{s}", $"Запчасти {s}", "2910", "0", "0"],
            [$"Остаток стоимости {s}", $"K-{s}", "", "2910", "0", "−1 500,25"],
            ["Итого", "", "", "", "1 502", "678 500,25"]);

        await Assert.ThrowsAsync<FieldForbiddenException>(() => StockFiles.LoadAsync(fixture, seller, november));

        var check = await StockFiles.LoadAsync(fixture, head, november, dryRun: true);
        Assert.Equal((new DateOnly(2026, 11, 15), 5, 3, 1, 1, 1_502m, 678_500.25m, 3, 3, 0), (check.Date, check.Rows, check.Positions, check.Zero, check.Merged,
            check.Quantity, check.Amount, check.NewItems, check.Created, check.Errors.Count));
        Assert.Empty((await StockFiles.PageAsync(fixture, s)).Items);

        var loaded = await StockFiles.LoadAsync(fixture, head, november);
        Assert.Equal((3, 3, 0, 0), (loaded.Created, loaded.NewItems, loaded.Updated, loaded.Removed));
        var page = await StockFiles.PageAsync(fixture, s);
        var rows = page.Items.ToDictionary(r => r.Name);
        Assert.Equal(3, rows.Count);
        var clip = rows[$"Клипса тест {s}"];
        Assert.Equal((1_500m, 180_000.50m, 120.00m, $"Клипсы {s}", CrmGoodsMath.Ok), (clip.Qty, clip.Value, clip.UnitCost, clip.Group, clip.Status));
        Assert.Equal((2m, 500_000m, $"N-{s}"), (rows[$"Нож тест {s}"].Qty, rows[$"Нож тест {s}"].Value, rows[$"Нож тест {s}"].Article));
        Assert.Equal((0m, -1_500.25m), (rows[$"Остаток стоимости {s}"].Qty, rows[$"Остаток стоимости {s}"].Value));
        Assert.Equal((new DateOnly(2026, 11, 15), 3, new DateOnly(2026, 11, 1), false, false),
            (page.FileStock!.Date, page.FileStock.Positions, page.BalancesMonth, page.MovementKnown, page.StockFrom1C));

        var again = await StockFiles.LoadAsync(fixture, head, november);
        Assert.Equal((0, 0, 3, 0, 0), (again.Created, again.Updated, again.Unchanged, again.Removed, again.NewItems));

        // Тот же месяц, новая дата: клипс стало 700, ножа и остатка стоимости нет — убираются; прежний файл этого месяца заменяется.
        var later = StockFiles.Sheet("Остатки на 20.11.2026", [$"Клипса тест {s}", "", $"Клипсы {s}", "2910", "700", "84 000"]);
        var replaced = await StockFiles.LoadAsync(fixture, head, later);
        Assert.Equal((0, 1, 2, new DateOnly(2026, 11, 15)), (replaced.Created, replaced.Updated, replaced.Removed, replaced.Replaces));

        // Следующий месяц — отдельный файл: прежний остаётся для дат до него.
        var december = StockFiles.Sheet("Остатки на 10.12.2026", [$"Клипса тест {s}", "", $"Клипсы {s}", "2910", "400", "48 000"]);
        var next = await StockFiles.LoadAsync(fixture, head, december);
        Assert.Equal((1, 0, 0, (DateOnly?)null), (next.Created, next.Updated, next.Removed, next.Replaces));
        var now = await StockFiles.PageAsync(fixture, s);
        Assert.Equal((400m, new DateOnly(2026, 12, 10)), (now.Items.Single().Qty, now.FileStock!.Date));

        using (var scope = fixture.Services.CreateScope())
        {
            var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
            var id = await crm.CreateCountAsync(head, new GoodsCountInput(new DateOnly(2026, 11, 25)), default);
            var lines = (await crm.GetCountAsync(head, id, default)).Lines;
            Assert.Equal(700m, lines.Single(l => l.Name == $"Клипса тест {s}").Book);
            var early = await crm.CreateCountAsync(head, new GoodsCountInput(new DateOnly(2026, 11, 10)), default);
            Assert.DoesNotContain((await crm.GetCountAsync(head, early, default)).Lines, l => l.Name.EndsWith(s));

            Assert.Contains(await crm.GoodsItemOptionsAsync($"Нож тест {s}", 5, default), o => o.Article == $"N-{s}");
            Assert.Equal(new DateOnly(2026, 12, 10), (await crm.PlanAsync(new GoodsPlanSearch(Search: s), default)).FileStock!.Date);
        }

        // Финансы файл не видят: денег по 1С нет, группы финплана и счётчики 1С пустые.
        using (var scope = fixture.Services.CreateScope())
        {
            var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
            Assert.Null((await crm.CalendarAsync(null, 4, default)).OpeningAsOf);
            Assert.DoesNotContain(await crm.PlanGroupsAsync(default), g => g.Name.EndsWith(s));
            var counts = await scope.ServiceProvider.GetRequiredService<OneCAdminService>().CountsAsync(default);
            Assert.Equal((0, 0), (counts.Items, counts.Balances));
        }
    }

    [PostgresFact]
    public async Task A_file_with_errors_or_without_a_date_is_not_loaded()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 22, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var (head, _) = await StockFiles.UsersAsync(fixture, s);

        var noDate = StockFiles.Sheet("Остатки склада", [$"Товар {s}", "", "", "2910", "1", "10"]);
        await Assert.ThrowsAsync<FieldValidationException>(() => StockFiles.LoadAsync(fixture, head, noDate));
        var future = StockFiles.Sheet("Остатки на 23.12.2026", [$"Товар {s}", "", "", "2910", "1", "10"]);
        await Assert.ThrowsAsync<FieldValidationException>(() => StockFiles.LoadAsync(fixture, head, future));

        var bad = StockFiles.Sheet("Остатки на 21.12.2026",
            [$"Товар {s}", "", "", "2910", "1", "10"],
            [$"Деньги {s}", "", "", "5110", "1", "10"],
            [$"Кривой {s}", "", "", "2910", "много", "10"],
            ["2910", "", "", "", "3", "30"]);
        var check = await StockFiles.LoadAsync(fixture, head, bad, dryRun: true);
        Assert.Equal((3, 1), (check.Errors.Count, check.Positions));
        Assert.Contains(check.Errors, e => e.StartsWith("Строка 4:", StringComparison.Ordinal) && e.Contains("5110"));
        await Assert.ThrowsAsync<FieldValidationException>(() => StockFiles.LoadAsync(fixture, head, bad));
        Assert.Empty((await StockFiles.PageAsync(fixture, s)).Items);
    }
}

/// <summary>Остатки пришли из 1С — файл больше не учитывается (своя база: тест добавляет ведомость 1С).</summary>
public class GoodsStockFileAfter1CTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    [PostgresFact]
    public async Task Once_1C_sends_stock_the_file_is_ignored_and_cannot_be_loaded_again()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 22, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var (head, _) = await StockFiles.UsersAsync(fixture, s);
        var file = StockFiles.Sheet("Остатки на 20.12.2026", [$"Петля тест {s}", $"P-{s}", "", "2910", "100", "5 000"]);
        await StockFiles.LoadAsync(fixture, head, file);
        var fromFile = (await StockFiles.PageAsync(fixture, s)).Items.Single();
        using (var scope = fixture.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CrmService>().SaveGoodsSettingsAsync(head, fromFile.ItemId, new GoodsSettingsInput(MinQty: 10), default);
        }

        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            db.OneCItems.Add(new OneCItem { SourceEntityType = OneCEntityTypes.Item, SourceEntityId = $"item-{s}", Name = $"Петля тест {s}", Article = $"P-{s}", Unit = "шт" });
            db.OneCBalances.Add(new OneCBalance
            {
                SourceEntityType = OneCEntityTypes.Balance, SourceEntityId = $"bal-{s}", SourceOrganizationId = $"org-{s}", Period = new DateOnly(2026, 12, 1),
                Account = "2910", ItemId = $"item-{s}", ClosingQuantityDebit = 80, ClosingDebit = 4_000,
            });
            await db.SaveChangesAsync();
        }

        var page = await StockFiles.PageAsync(fixture, s);
        var row = Assert.Single(page.Items);
        Assert.Equal(($"item-{s}", 80m, (GoodsFileStock?)null, true), (row.ItemId, row.Qty, page.FileStock, page.StockFrom1C));

        using (var scope = fixture.Services.CreateScope())
        {
            var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
            Assert.Equal(new[] { $"item-{s}" }, (await crm.GoodsItemOptionsAsync($"Петля тест {s}", 5, default)).Select(o => o.Id));
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<OneBaseDbContext>().OneCItems.CountAsync(i => i.SourceSystem == GoodsStockFile.Source && i.Name == $"Петля тест {s}"));
        }

        var ex = await Assert.ThrowsAsync<FieldValidationException>(() => StockFiles.LoadAsync(fixture, head, file));
        Assert.Contains("из 1С", ex.Message);
    }
}
