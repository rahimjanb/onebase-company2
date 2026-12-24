using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// «Склад»: права раздела (кто видит список и закупочную цену) и на настоящем PostgreSQL — позиции склада с остатком по всем складам и
/// детали каталога завода без карточки склада одним списком: совпадение по ключу артикула, порядок, вкладки и их счётчики, поиск по
/// артикулу в любой записи и по названию из каталога, отборы по категории, производителю и модели, страницы через границу «склад → каталог»,
/// цена закупки только с правом, карточка позиции и детали.
/// </summary>
public class CrmWarehouseTests
{
    [Fact]
    public void Section_is_seen_by_sales_service_goods_and_stock_and_the_purchase_price_only_with_cost_or_supply()
    {
        WarehouseContext Of(params string[] p) => CrmService.WarehouseContextOf(p.ToHashSet());
        Assert.Equal(new WarehouseContext(true, true), Of(Permissions.CrmUse, Permissions.CrmCost));
        Assert.Equal(new WarehouseContext(true, false), Of(Permissions.CrmUse));
        Assert.Equal(new WarehouseContext(true, false), Of(Permissions.ServiceUse, Permissions.ServiceEngineer));
        Assert.Equal(new WarehouseContext(true, false), Of(Permissions.GoodsRead));
        Assert.Equal(new WarehouseContext(true, false), Of(Permissions.ProcurementWarehouse));
        Assert.Equal(new WarehouseContext(true, true), Of(Permissions.ProcurementRead));
        Assert.Equal(new WarehouseContext(true, true), Of(Permissions.ProcurementManage));
        Assert.Equal(new WarehouseContext(false, false), Of(Permissions.FinanceRead, Permissions.IssuesUse));
    }
}

public class CrmWarehouseDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly string[] Keeper = [Permissions.ProcurementRequest, Permissions.ProcurementWarehouse];

    [PostgresFact]
    public async Task Stock_and_factory_catalog_are_one_list_with_tabs_filters_pages_prices_and_cards()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 24, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var keeper = new User { Login = $"wh-keeper-{s}", FullName = $"Кладовщик {s}" };
        Guid category, other, makerA, makerB, model, p1, p2;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            await DbSeeder.SeedProcurementAsync(db, CancellationToken.None);
            db.Users.Add(keeper);
            var a = new CrmDictionaryItem { Kind = CrmDictionaryKind.Manufacturer, Name = $"Завод {s}" };
            var b = new CrmDictionaryItem { Kind = CrmDictionaryKind.Manufacturer, Name = $"Другой {s}" };
            db.CrmDictionary.AddRange(a, b);
            var m = new CrmCatalogModel { Manufacturer = a, Model = $"RVF {s}" };
            db.CrmCatalogModels.Add(m);
            // Деталь 01 есть и на складе (артикул записан иначе), 02–12 — только в каталоге; у другого завода — тот же артикул, что у 01.
            var parts = Enumerable.Range(1, 12).Select(n => new CrmCatalogPart
            {
                Manufacturer = n <= 2 ? a : b, Article = $"W{s}-{n:00}", ArticleKey = $"W{s}{n:00}", Name = $"part {n:00}", NameRu = n == 1 ? $"кольцо {s}" : $"деталь {n:00} {s}",
                PartType = n == 1 ? "износная" : null,
            }).ToList();
            var twin = new CrmCatalogPart { Manufacturer = b, Article = $"W{s}01", ArticleKey = $"W{s}01", NameRu = $"кольцо другого завода {s}" };
            db.CrmCatalogParts.AddRange(parts);
            db.CrmCatalogParts.Add(twin);
            db.CrmCatalogUsages.AddRange(
                new CrmCatalogUsage { CatalogModel = m, Part = parts[0], Node = "Насос", Position = "1", Quantity = 2, NameRu = "кольцо насоса" },
                new CrmCatalogUsage { CatalogModel = m, Part = parts[1], Node = "Привод", Position = "4" });
            await db.SaveChangesAsync();
            var categories = await db.ProcurementCategories.Where(c => c.IsActive && !c.IsProduction).OrderBy(c => c.SortOrder).Select(c => c.Id).Take(2).ToListAsync();
            (category, other, makerA, makerB, model, p1, p2) = (categories[0], categories[1], a.Id, b.Id, m.Id, parts[0].Id, parts[1].Id);
        }

        async Task<Guid> Item(string sku, string name, Guid cat, decimal qty, decimal minQty = 0)
        {
            using var scope = fixture.Services.CreateScope();
            var ctx = await scope.ServiceProvider.GetRequiredService<ProcurementRequestService>().ContextAsync(keeper.Id, Keeper.ToHashSet(), default);
            var stock = scope.ServiceProvider.GetRequiredService<ProcurementStockService>();
            var id = await stock.CreateItemAsync(ctx, new ProcurementCatalogInput(sku, name, cat, "шт", null, null, minQty), default);
            if (qty > 0)
            {
                await stock.ReceiptAsync(ctx, new ProcurementStockOperationInput([new(id, qty, 1_000)], "Начальный остаток", "ОСВ"), default);
            }

            return id;
        }

        var ring = await Item($"w{s.ToLowerInvariant()} 01", $"Кольцо уплотнительное {s}", category, 5, minQty: 4);
        var plate = await Item($"SKU-{s}-9", $"Шильдик {s}", category, 0);
        var bolt = await Item($"X{s}", $"Болт {s}", other, 10);
        using (var scope = fixture.Services.CreateScope())
        {
            // Резерв заявки: доступно 5 − 2 = 3 — меньше минимума 4.
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var balance = await db.ProcurementStockBalances.SingleAsync(x => x.ItemId == ring);
            balance.Reserved = 2;
            await db.SaveChangesAsync();
        }

        var priced = new WarehouseContext(true, true);
        var plain = new WarehouseContext(true, false);
        async Task<WarehousePage> List(WarehouseContext ctx, string? q = null, string? status = null, Guid? cat = null, Guid? maker = null, Guid? mdl = null, int page = 1,
            int size = 10)
        {
            using var scope = fixture.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<CrmService>().WarehouseAsync(ctx, new WarehouseSearch(q ?? s, status, cat, maker, mdl, page, size), default);
        }

        // Всё: склад с остатком (по названию), закончившиеся, потом каталог без карточки склада (по артикулу); двойник у другого завода — с позицией склада.
        var all = await List(priced, size: 50);
        Assert.Equal(3 + 11, all.Total);
        Assert.Equal(new WarehouseTotals(14, 2, 1, 1, 11, 15 * 1_000m), all.Totals);
        Assert.Equal([bolt, ring, plate], all.Items.Take(3).Select(r => r.ItemId!.Value));
        Assert.Equal(Enumerable.Range(2, 11).Select(n => $"W{s}-{n:00}"), all.Items.Skip(3).Select(r => r.Article));
        Assert.All(all.Items.Skip(3), r => Assert.Equal((null, (decimal?)null), (r.ItemId, r.OnHand)));
        var r1 = all.Items[1];
        // Название из каталога и производители — по алфавиту заводов: первый — «Другой».
        Assert.Equal(($"Кольцо уплотнительное {s}", $"кольцо другого завода {s}", $"Другой {s}, Завод {s}", "износная", 5m, 2m, 3m, (decimal?)4m, (decimal?)1_000m),
            (r1.Name, r1.CatalogName, r1.Maker, r1.PartType, r1.OnHand, r1.Reserved, r1.Available, r1.MinQty, r1.UnitCost));
        Assert.Equal(1, r1.Models);
        Assert.Equal([$"RVF {s}"], r1.ModelNames);
        var c2 = all.Items[3];
        Assert.Equal((p2, $"деталь 02 {s}", "part 02", $"Завод {s}", 1), (c2.PartId!.Value, c2.Name, c2.Original, c2.Maker, c2.Models));

        // Без права на закупку — ни цены, ни запаса по закупке.
        var cheap = await List(plain, size: 50);
        Assert.Null(cheap.Totals.Value);
        Assert.All(cheap.Items, r => Assert.Null(r.UnitCost));
        Assert.False(cheap.SeesCost);

        // Вкладки: счётчики — те же, строки — только своей вкладки.
        Assert.Equal([ring], (await List(plain, status: "low")).Items.Select(r => r.ItemId!.Value));
        Assert.Equal([plate], (await List(plain, status: "out")).Items.Select(r => r.ItemId!.Value));
        Assert.Equal([bolt, ring], (await List(plain, status: "stock")).Items.Select(r => r.ItemId!.Value));
        var onlyCatalog = await List(plain, status: "catalog", size: 50);
        Assert.Equal((11, 11), (onlyCatalog.Total, onlyCatalog.Items.Count));
        Assert.Equal(all.Totals with { Value = null }, onlyCatalog.Totals);

        // Страницы по 10: 3 позиции склада и 7 деталей, потом ещё 4 детали — без пропусков и повторов.
        var page1 = await List(plain);
        var page2 = await List(plain, page: 2);
        Assert.Equal((14, 10, 4), (page1.Total, page1.Items.Count, page2.Items.Count));
        Assert.Equal(all.Items.Select(r => r.Article), page1.Items.Concat(page2.Items).Select(r => r.Article));

        // Поиск: артикул в другой записи («W…01» → «w… 01»), название из каталога, оригинальное название завода.
        Assert.Equal([ring], (await List(plain, q: $"W{s}.01")).Items.Select(r => r.ItemId!.Value));
        Assert.Equal([ring], (await List(plain, q: $"КОЛЬЦО {s}")).Items.Select(r => r.ItemId!.Value));
        Assert.Equal([p2], (await List(plain, q: $"деталь 02 {s}")).Items.Select(r => r.PartId!.Value));

        // Отборы: категория склада — без каталога; производитель и модель — по деталям каталога, и у позиции склада тоже.
        var byCategory = await List(plain, cat: other);
        Assert.Equal([bolt], byCategory.Items.Select(r => r.ItemId!.Value));
        Assert.Equal(0, byCategory.Totals.CatalogOnly);
        Assert.Equal([$"W{s}-02"], (await List(plain, maker: makerA)).Items.Where(r => r.PartId is not null).Select(r => r.Article));
        Assert.Equal([ring], (await List(plain, maker: makerA)).Items.Where(r => r.ItemId is not null).Select(r => r.ItemId!.Value));
        Assert.Equal(10 + 1, (await List(plain, maker: makerB)).Total); // детали 03–12 и позиция склада с двойником
        var byModel = await List(plain, mdl: model);
        Assert.Equal([$"w{s.ToLowerInvariant()} 01", $"W{s}-02"], byModel.Items.Select(r => r.Article));

        // Карточки: остаток по складам, детали с этим артикулом у обоих заводов, применяемость; деталь каталога — без складов.
        using (var scope = fixture.Services.CreateScope())
        {
            var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
            var card = await crm.WarehouseCardAsync(priced, ring, null, default);
            var w = Assert.Single(card.Warehouses);
            Assert.Equal((5m, 2m), (w.OnHand, w.Reserved));
            Assert.Equal([$"Другой {s}", $"Завод {s}"], card.Parts.Select(p => p.Maker!));
            var u = Assert.Single(card.Usages);
            Assert.Equal(($"RVF {s}", $"Завод {s}", "Насос", "1", (decimal?)2m, "кольцо насоса", 1), (u.Model, u.Maker, u.Node, u.Position, u.Quantity, u.Name, card.UsagesTotal));
            Assert.Equal(1_000m, card.Row.UnitCost);
            Assert.Null((await crm.WarehouseCardAsync(plain, ring, null, default)).Row.UnitCost);

            var part = await crm.WarehouseCardAsync(plain, null, p2, default);
            Assert.Empty(part.Warehouses);
            Assert.Equal((p2, "Привод"), (part.Row.PartId!.Value, Assert.Single(part.Usages).Node));
            Assert.Equal(p1, Assert.Single((await crm.WarehouseCardAsync(plain, null, p1, default)).Parts).Id);

            await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.WarehouseAsync(new WarehouseContext(false, false), new WarehouseSearch(s, null, null, null, null), default));
            await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.WarehouseCardAsync(plain, Guid.NewGuid(), null, default));
            await Assert.ThrowsAsync<FieldValidationException>(() => crm.WarehouseCardAsync(plain, null, null, default));
        }

        // Справочники отборов: категории с позициями, производители и модели из каталога.
        using (var scope = fixture.Services.CreateScope())
        {
            var options = await scope.ServiceProvider.GetRequiredService<CrmService>().WarehouseOptionsAsync(plain, default);
            Assert.Contains(options.Categories, c => c.Id == other);
            Assert.Contains(options.Makers, x => x.Id == makerB);
            Assert.Contains(options.Models, x => x.Id == model && x.Name == $"Завод {s} · RVF {s}" && x.MakerId == makerA);
        }
    }
}
