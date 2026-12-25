using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Reports;

namespace OneBase.AI.Tests;

/// <summary>Планирование товаров без базы: страховой запас, коробки, заказанное, погашение заказов закупками, «не списано в 1С», маржа, лишний запас.</summary>
public class CrmGoodsPlanningMathTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public void Need_adds_the_safety_stock_subtracts_what_is_on_order_and_rounds_up_to_whole_boxes()
    {
        // 50 в месяц × (3 + 30/30,4) = 199,3 + страховой месяц 50 − остаток 100 = 149,3 → 150.
        Assert.Equal(150m, CrmGoodsMath.Need(100, null, 50, 30, 3, 1));
        // Уже заказано 60 — 89,3 → 90; по 24 в коробке — 4 коробки, 96.
        Assert.Equal(90m, CrmGoodsMath.Need(100, null, 50, 30, 3, 1, 60));
        Assert.Equal(96m, CrmGoodsMath.Need(100, null, 50, 30, 3, 1, 60, 24));
        Assert.Equal(4m, CrmGoodsMath.Boxes(96, 24));
        Assert.Null(CrmGoodsMath.Boxes(96, null));
        Assert.Null(CrmGoodsMath.Boxes(0, 24));

        // Страховой запас — минимум или месяцы расхода, что больше.
        Assert.Equal(50m, CrmGoodsMath.Safety(10, 50, 1));
        Assert.Equal(80m, CrmGoodsMath.Safety(80, 50, 1));
        Assert.Equal(75m, CrmGoodsMath.Safety(null, 50, 1.5m));
    }

    [Fact]
    public void What_is_on_order_keeps_an_item_out_of_order_now()
    {
        var sold = Today.AddDays(-10);
        Assert.Equal("order", CrmGoodsMath.Status(Today, 40, 50, 0, null, sold, null));
        Assert.Equal("ok", CrmGoodsMath.Status(Today, 40, 50, 0, null, sold, null, onOrder: 20));
        Assert.Equal("ok", CrmGoodsMath.Status(Today, 0, null, 0, null, null, null, onOrder: 5));
    }

    [Fact]
    public void Purchases_close_orders_from_the_earliest_one_made_before_them()
    {
        var orders = new List<(DateOnly, decimal)> { (new DateOnly(2026, 12, 1), 10), (new DateOnly(2026, 12, 5), 5) };
        var purchases = new[] { (new DateOnly(2026, 11, 30), 100m), (new DateOnly(2026, 12, 3), 4m), (new DateOnly(2026, 12, 6), 8m) };
        // 30.11 — до обоих заказов, не в счёт; 03.12 — 4 в первый; 06.12 — 6 закрывают первый, 2 — во второй.
        Assert.Equal([0m, 3m], CrmGoodsMath.Outstanding(orders, purchases));
        Assert.Equal([10m, 5m], CrmGoodsMath.Outstanding(orders, []));
    }

    [Fact]
    public void Unrecorded_margin_and_overstock()
    {
        Assert.Equal(7m, CrmGoodsMath.Unrecorded(10, 3, 800, false));
        Assert.Equal(0m, CrmGoodsMath.Unrecorded(10, 3, 800, true));
        Assert.Equal(4m, CrmGoodsMath.Unrecorded(10, 0, 4, false));
        Assert.Equal(0m, CrmGoodsMath.Unrecorded(-5, 0, 800, false));
        Assert.Equal(0m, CrmGoodsMath.Unrecorded(10, 12, 800, false));

        Assert.Equal(40.0m, CrmGoodsMath.Margin(200, 120));
        Assert.Equal(-30.0m, CrmGoodsMath.Margin(100, 130));
        Assert.Null(CrmGoodsMath.Margin(null, 120));
        Assert.Null(CrmGoodsMath.Margin(200, null));

        Assert.Equal(200m, CrmGoodsMath.Excess(800, 100));
        Assert.Equal(0m, CrmGoodsMath.Excess(500, 100));
        Assert.Equal(0m, CrmGoodsMath.Excess(500, 0));
        Assert.True(CrmGoodsMath.Overstock(600, 100));
        Assert.False(CrmGoodsMath.Overstock(599, 100));
    }

    [Fact]
    public void Margin_is_seen_with_cost_or_goods_rights()
    {
        var user = Guid.NewGuid();
        Assert.False(CrmService.GoodsContextOf(user, new HashSet<string> { Permissions.GoodsRead }).SeesMargin);
        Assert.False(CrmService.GoodsContextOf(user, new HashSet<string> { Permissions.GoodsRead, Permissions.GoodsCount }).SeesMargin);
        Assert.True(CrmService.GoodsContextOf(user, new HashSet<string> { Permissions.GoodsRead, Permissions.CrmCost }).SeesMargin);
        Assert.True(CrmService.GoodsContextOf(user, new HashSet<string> { Permissions.GoodsManage }).SeesMargin);
    }
}

/// <summary>«Товары» в Excel: остатки (маржа — только тому, кто её видит), категории, план по поставщикам и бланк заказа.</summary>
public class GoodsWorkbookTests
{
    private static GoodsRow Row(string id, string name, string status, decimal qty, decimal? margin = null) =>
        new(id, name, "K1", "ART-1", "шт", "Ножи", null, "Завод", qty, qty * 10, 10, 60, 10, qty / 10, null, 60, false, null, new DateOnly(2027, 1, 5), null, null, 2, "EUR",
            false, false, status, false, Unrecorded: 2, UnrecordedValue: 20, SalePrice: 15, CostPrice: 10, Margin: margin, MarginSum: 300);

    private static GoodsPage Page(bool seesMargin) =>
        new([Row("a", "Нож 1", "order", 30, 33.3m), Row("b", "Нож 2", "ok", 80)], 2, 1, 2,
            new GoodsTotals(2, 1100, 1, 0, 0, 0, 0, 1, 0, 2, 40, 0, 0, 0), new DateOnly(2026, 12, 10), null, true, 6, 180, 60,
            Categories: [new GoodsCategory("Ножи", 2, 1100, 100, 40)], SeesMargin: seesMargin);

    [Fact]
    public void Stock_sheet_has_numbers_status_and_margin_only_for_those_who_see_it()
    {
        using var withMargin = new XLWorkbook(new MemoryStream(GoodsWorkbook.WriteStock(Page(true))));
        var ws = withMargin.Worksheet("Остатки");
        Assert.Equal("Товар", ws.Cell(4, 1).GetString());
        Assert.Equal("Нож 1", ws.Cell(5, 1).GetString());
        Assert.Equal(30m, ws.Cell(5, 7).GetValue<decimal>());
        Assert.Equal(28m, ws.Cell(5, 9).GetValue<decimal>());
        Assert.Equal("Заказать сейчас", ws.Cell(5, 17).GetString());
        Assert.Contains(ws.Row(4).CellsUsed(), c => c.GetString() == "Маржа, %");
        Assert.Equal("Ножи", withMargin.Worksheet("По категориям").Cell(5, 1).GetString());

        using var without = new XLWorkbook(new MemoryStream(GoodsWorkbook.WriteStock(Page(false))));
        Assert.DoesNotContain(without.Worksheet("Остатки").Row(4).CellsUsed(), c => c.GetString().StartsWith("Маржа") || c.GetString().StartsWith("Цена продажи"));
    }

    [Fact]
    public void Plan_and_supplier_order_form()
    {
        var row = new GoodsPlanRow("a", "Нож 1", "K1", "ART-1", "шт", 30, 10, 10, 60, 96, 2, "EUR", 192, new DateOnly(2027, 1, 5), false, "order", 10, 24, 4, 10, "Завод");
        var group = new GoodsPlanGroup("Завод", [row], [new CrmMoney("EUR", 192)]);
        var plan = new GoodsPlan(new DateOnly(2026, 12, 10), 3, 12, [group], [new CrmMoney("EUR", 192)], 1, 0);

        using var full = new XLWorkbook(new MemoryStream(GoodsWorkbook.WritePlan(plan)));
        var ws = full.Worksheet("План закупок");
        Assert.Equal("Завод", ws.Cell(5, 1).GetString());
        Assert.Equal(("Нож 1", 96m, 4m), (ws.Cell(6, 1).GetString(), ws.Cell(6, 11).GetValue<decimal>(), ws.Cell(6, 13).GetValue<decimal>()));

        using var order = new XLWorkbook(new MemoryStream(GoodsWorkbook.WriteOrder(plan, group)));
        var os = order.Worksheet("Заказ");
        Assert.Equal("Заказ поставщику: Завод", os.Cell(1, 1).GetString());
        Assert.Equal((1m, "Нож 1", 96m, 192m), (os.Cell(5, 1).GetValue<decimal>(), os.Cell(5, 2).GetString(), os.Cell(5, 6).GetValue<decimal>(), os.Cell(5, 11).GetValue<decimal>()));
    }
}

public partial class CrmGoodsDbTests
{
    private async Task<T> InScope<T>(Func<CrmService, OneBaseDbContext, Task<T>> action)
    {
        using var scope = fixture.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<CrmService>(), scope.ServiceProvider.GetRequiredService<OneBaseDbContext>());
    }

    private static OneCDocument Purchase(World w, DateOnly date, decimal qty) => new()
    {
        SourceEntityType = OneCEntityTypes.Document, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = w.Org, Type = OneCDocumentTypes.Purchase,
        SourceType = OneCDocumentTypes.Purchase, Number = $"p-{Guid.NewGuid():N}"[..10], DocumentDate = date, Posted = true, Currency = "EUR", Amount = qty * 2, AmountAccounting = qty * 2,
        WarehouseSourceId = w.Warehouse, Lines = [new OneCDocumentLine { LineNumber = 1, ItemSourceId = w.A, Quantity = qty, Price = 2, Amount = qty * 2 }],
    };

    [PostgresFact]
    public async Task An_order_lowers_the_plan_until_1C_purchases_close_it()
    {
        var w = await SeedAsync();
        var supplier = await InScope((crm, _) => crm.CreateDictionaryAsync(new CrmContext(w.Head.UserId, true), new CrmDictionaryInput("manufacturer", $"Поставщик {w.S}"), default));
        var settings = new GoodsSettingsInput(SupplierId: supplier, PurchasePrice: 2, Currency: "EUR", LeadTimeDays: 30, MinQty: 750);
        await InScope(async (crm, _) => { await crm.SaveGoodsSettingsAsync(w.Head, w.A, settings, default); return 0; });

        await InScope(async (crm, _) =>
        {
            await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateGoodsOrdersAsync(w.Seller, new GoodsOrdersInput([new GoodsOrderInput(w.A, 10)]), default));
            await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateGoodsOrdersAsync(w.Head, new GoodsOrdersInput([new GoodsOrderInput(w.A, 0)]), default));
            await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateGoodsOrdersAsync(w.Head, new GoodsOrdersInput([new GoodsOrderInput("нет-такого", 1)]), default));
            await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateGoodsOrdersAsync(w.Head, new GoodsOrdersInput([]), default));
            return 0;
        });

        // Заказали 100: «заказать сейчас» снято — с заказанным 900, до страхового запаса 750 — полтора месяца, заказать через 15 дней (скоро).
        var ids = await InScope((crm, _) => crm.CreateGoodsOrdersAsync(w.Head, new GoodsOrdersInput([new GoodsOrderInput(w.A, 100, Supplier: "Завод", Note: "счёт 15")]), default));
        var a = await InScope(async (crm, _) => (await RowsAsync(crm, w))[w.A]);
        Assert.Equal((100m, Today.AddDays(30), Today.AddDays(15), "soon"), (a.OnOrder, a.OnOrderBy, a.OrderBy, a.Status));
        var onOrder = await InScope((crm, _) => crm.SearchGoodsAsync(new GoodsSearch(w.S, Status: "onorder"), default));
        Assert.Equal([w.A], onOrder.Items.Select(r => r.ItemId));
        Assert.Equal(1, onOrder.Totals.OnOrder);

        // План: 150 − 100 заказанных = 49,3 → 50; по 24 в коробке — 3 коробки, 72.
        var plan = await InScope((crm, _) => crm.PlanAsync(new GoodsPlanSearch(3, 12, Search: w.S), default));
        var row = Assert.Single(Assert.Single(plan.Groups).Rows);
        Assert.Equal((50m, 100m, (decimal?)null, 1), (row.Need, row.OnOrder, row.Boxes, plan.OnOrder));
        await InScope(async (crm, _) => { await crm.SaveGoodsSettingsAsync(w.Head, w.A, settings with { PackQty = 24 }, default); return 0; });
        row = Assert.Single(Assert.Single((await InScope((crm, _) => crm.PlanAsync(new GoodsPlanSearch(3, 12, Search: w.S), default))).Groups).Rows);
        Assert.Equal((72m, 24m, 3m), (row.Need, row.PackQty, row.Boxes));

        // Закупка 1С в день заказа — 60 из 100 пришли; ещё 50 — заказ погашен, ежедневная проверка его закрывает.
        await InScope(async (_, db) => { db.OneCDocuments.Add(Purchase(w, Today, 60)); await db.SaveChangesAsync(); return 0; });
        Assert.Equal(40m, (await InScope(async (crm, _) => (await RowsAsync(crm, w))[w.A])).OnOrder);
        var card = await InScope((crm, _) => crm.GetGoodsItemAsync(w.Head, w.A, 6, default));
        var order = Assert.Single(card.Orders!);
        Assert.Equal((100m, 40m, "Open", "Завод", "счёт 15"), (order.Quantity, order.Outstanding, order.Status, order.Supplier, order.Note));

        await InScope(async (_, db) => { db.OneCDocuments.Add(Purchase(w, Today, 50)); await db.SaveChangesAsync(); return 0; });
        Assert.Equal(0m, (await InScope(async (crm, _) => (await RowsAsync(crm, w))[w.A])).OnOrder);
        Assert.Equal("Received", Assert.Single((await InScope((crm, _) => crm.GetGoodsItemAsync(w.Head, w.A, 6, default))).Orders!).Status);
        var result = await InScope((crm, _) => crm.RemindGoodsAsync(default));
        Assert.True(result.Closed >= 1);
        var stored = await InScope((_, db) => db.CrmGoodsOrders.AsNoTracking().SingleAsync(o => o.Id == ids[0]));
        Assert.Equal((CrmGoodsOrderStatus.Received, (Guid?)null), (stored.Status, stored.ClosedById));

        // Новые заказы: 100 из закупленных 110 ушли в первый (он получен), лишние 10 — в следующий; «Пришло» вручную и отмена.
        var second = (await InScope((crm, _) => crm.CreateGoodsOrdersAsync(w.Head, new GoodsOrdersInput([new GoodsOrderInput(w.A, 30), new GoodsOrderInput(w.A, 20)]), default)));
        Assert.Equal(40m, (await InScope(async (crm, _) => (await RowsAsync(crm, w))[w.A])).OnOrder);
        await InScope(async (crm, _) =>
        {
            await crm.ReceiveGoodsOrderAsync(w.Head, second[0], default);
            await crm.CancelGoodsOrderAsync(w.Head, second[1], default);
            await Assert.ThrowsAsync<FieldConflictException>(() => crm.ReceiveGoodsOrderAsync(w.Head, second[1], default));
            await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CancelGoodsOrderAsync(w.Seller, second[0], default));
            return 0;
        });
        Assert.Equal(0m, (await InScope(async (crm, _) => (await RowsAsync(crm, w))[w.A])).OnOrder);
    }

    [PostgresFact]
    public async Task A_count_shortage_stays_unrecorded_until_1C_writes_it_off_or_it_is_marked()
    {
        var w = await SeedAsync();
        // Пересчёт вчера: клипс 790 при 800 по 1С — недостача 10 (1 200 сум).
        var id = await InScope(async (crm, _) =>
        {
            var count = await crm.CreateCountAsync(w.Head, new GoodsCountInput(Today.AddDays(-1), w.Warehouse, Fill: false), default);
            await crm.UpdateCountAsync(w.Head, count, new GoodsCountLinesInput([new GoodsCountLineInput(w.A, 790), new GoodsCountLineInput(w.B, 50)]), default);
            await Assert.ThrowsAsync<FieldConflictException>(() => crm.MarkCountRecordedAsync(w.Head, count, true, default));
            await crm.CompleteCountAsync(w.Head, count, default);
            return count;
        });

        var page = await InScope((crm, _) => crm.SearchGoodsAsync(new GoodsSearch(w.S, Status: "unrecorded"), default));
        var a = Assert.Single(page.Items);
        Assert.Equal((w.A, 800m, 10m, 1_200m, 7.9m), (a.ItemId, a.Qty, a.Unrecorded, a.UnrecordedValue, a.CoverMonths));
        Assert.Equal((1, 1_200m), (page.Totals.Unrecorded, page.Totals.UnrecordedValue));
        var last = (await InScope((crm, _) => crm.GetGoodsItemAsync(w.Head, w.A, 6, default))).LastCount!;
        Assert.Equal((id, 790m, 800m, 10m, 0m, false), (last.Id, last.Counted, last.Book, last.Shortage, last.WrittenOff, last.Recorded));

        // 1С списала 4 сегодня — не списано 6.
        await InScope(async (_, db) =>
        {
            db.OneCEntries.Add(new OneCEntry
            {
                SourceEntityType = OneCEntityTypes.Entry, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = w.Org, RegistrarSourceId = Guid.NewGuid().ToString(),
                RegistrarType = OneCDocumentTypes.WriteOff, Period = new DateTimeOffset(Today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), PeriodDate = Today, Amount = 480,
                DebitAccount = "9430", CreditAccount = "2910", CreditItemId = w.A, CreditWarehouseId = w.Warehouse, CreditQuantity = 4,
            });
            await db.SaveChangesAsync();
            return 0;
        });
        a = (await InScope(async (crm, _) => (await RowsAsync(crm, w))[w.A]));
        Assert.Equal((796m, 6m, 720m), (a.Qty, a.Unrecorded, a.UnrecordedValue));

        // «Учтено в 1С» — больше не показывается; продавцу нельзя; вернули в черновик — отметка снята.
        await InScope(async (crm, _) =>
        {
            await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.MarkCountRecordedAsync(w.Seller, id, true, default));
            await crm.MarkCountRecordedAsync(w.Head, id, true, default);
            return 0;
        });
        Assert.Equal(0m, (await InScope(async (crm, _) => (await RowsAsync(crm, w))[w.A])).Unrecorded);
        var row = (await InScope((crm, _) => crm.SearchCountsAsync(null, 1, 50, default))).Items.Single(c => c.Id == id);
        Assert.NotNull(row.RecordedAt);
        Assert.Equal($"Снабженец {w.S}", row.RecordedBy!.Name);
        await InScope(async (crm, _) => { await crm.ReopenCountAsync(w.Head, id, default); return 0; });
        Assert.Null((await InScope((crm, _) => crm.SearchCountsAsync(null, 1, 50, default))).Items.Single(c => c.Id == id).RecordedAt);
    }

    [PostgresFact]
    public async Task Categories_overstock_and_margin()
    {
        var w = await SeedAsync();
        var group = $"g-{w.S}";
        await InScope(async (_, db) =>
        {
            db.OneCItems.Add(new OneCItem { SourceEntityType = OneCEntityTypes.Item, SourceEntityId = group, Name = $"Клипсы {w.S}", IsGroup = true });
            await db.SaveChangesAsync();
            await db.OneCItems.Where(i => i.SourceEntityId == w.A).ExecuteUpdateAsync(s => s.SetProperty(i => i.ParentSourceId, group));
            return 0;
        });

        var page = await InScope((crm, _) => crm.SearchGoodsAsync(new GoodsSearch(w.S), default));
        Assert.Equal([($"Клипсы {w.S}", 1, 96_000m, 95.0m), (CrmService.NoGroup, 1, 5_000m, 5.0m)],
            page.Categories!.Select(c => (c.Name, c.Items, c.Value, c.Share)).ToList());
        Assert.Equal([w.A], (await InScope((crm, _) => crm.SearchGoodsAsync(new GoodsSearch(w.S, Group: $"Клипсы {w.S}"), default))).Items.Select(r => r.ItemId));
        Assert.Equal([w.B], (await InScope((crm, _) => crm.SearchGoodsAsync(new GoodsSearch(w.S, Group: CrmService.NoGroup), default))).Items.Select(r => r.ItemId));

        // Клипс 800 при расходе 100 — на 8 месяцев: сверх 6 — 200 шт, 24 000 сум.
        var a = page.Items.Single(r => r.ItemId == w.A);
        Assert.Equal((true, 200m, 24_000m), (a.Overstock, a.Excess, a.ExcessValue));
        Assert.Equal((1, 24_000m), (page.Totals.Overstock, page.Totals.OverstockValue));
        Assert.Equal([w.A], (await InScope((crm, _) => crm.SearchGoodsAsync(new GoodsSearch(w.S, Status: "overstock"), default))).Items.Select(r => r.ItemId));

        // Маржа: выручка 120 000 за 600 шт — 200 за штуку при себестоимости 120 — 40 %, 48 000 за период; без права — пусто.
        Assert.Equal(((decimal?)null, (decimal?)null, false), (a.SalePrice, a.Margin, page.SeesMargin));
        var seen = await InScope((crm, _) => crm.SearchGoodsAsync(new GoodsSearch(w.S, Sort: "margin", Desc: true), default, seesMargin: true));
        a = seen.Items.Single(r => r.ItemId == w.A);
        Assert.Equal((200m, 120m, 40.0m, 48_000m, true), (a.SalePrice, a.CostPrice, a.Margin, a.MarginSum, seen.SeesMargin));
        Assert.Equal(w.A, seen.Items[0].ItemId);
        var card = await InScope((crm, _) => crm.GetGoodsItemAsync(w.Seller with { SeesMargin = true }, w.A, 6, default));
        Assert.Equal((40.0m, true), (card.Row.Margin, card.SeesMargin));
    }

    [PostgresFact]
    public async Task Safety_months_and_pack_are_item_settings()
    {
        var w = await SeedAsync();
        await InScope(async (crm, _) =>
        {
            await Assert.ThrowsAsync<FieldValidationException>(() => crm.SaveGoodsSettingsAsync(w.Head, w.A, new GoodsSettingsInput(PackQty: 0), default));
            await Assert.ThrowsAsync<FieldValidationException>(() => crm.SaveGoodsSettingsAsync(w.Head, w.A, new GoodsSettingsInput(SafetyMonths: 25), default));
            await crm.SaveGoodsSettingsAsync(w.Head, w.A, new GoodsSettingsInput(SafetyMonths: 2, PackQty: 12), default);
            return 0;
        });

        // Два страховых месяца (200): 800 − 200 = 600 — 6 месяцев (182 дня).
        var a = (await InScope(async (crm, _) => (await RowsAsync(crm, w))[w.A]));
        Assert.Equal((2m, true, 200m, 12m, Today.AddDays(182)), (a.SafetyMonths, a.SafetySet, a.SafetyQty, a.PackQty, a.RunOut));
        var settings = (await InScope((crm, _) => crm.GetGoodsItemAsync(w.Head, w.A, 6, default))).Settings!;
        Assert.Equal((12m, 2m), (settings.PackQty, settings.SafetyMonths));

        // Только коробка и страховой запас — тоже настройки; всё стёрли — запись удалена.
        await InScope(async (crm, _) => { await crm.SaveGoodsSettingsAsync(w.Head, w.A, new GoodsSettingsInput(), default); return 0; });
        Assert.Null((await InScope((crm, _) => crm.GetGoodsItemAsync(w.Head, w.A, 6, default))).Settings);
    }

    [PostgresFact]
    public async Task Settings_load_pack_and_safety_months_from_a_table()
    {
        var w = await SeedAsync();
        var reader = new Sheets(new ReportSheet("Запчасти",
        [
            ["Код", "Мин. остаток", "В коробке", "Страховой запас, мес"],
            [$"A{w.S}", "100", "24", "1,5"],
            [$"B{w.S}", "", "0", "30"],
        ], 3, 4, false));
        var result = await InScope((_, db) => new GoodsImportService(db, reader, fixture.Clock).ImportAsync(w.Head, Stream.Null, "goods.xlsx", default));
        Assert.Equal(["Код ← «Код»", "Минимум ← «Мин. остаток»", "В коробке ← «В коробке»", "Страховой запас, мес ← «Страховой запас, мес»"], result.Columns);
        Assert.Equal(2, result.Errors.Count);
        var rows = await InScope((crm, _) => RowsAsync(crm, w));
        Assert.Equal((100m, 24m, 1.5m), (rows[w.A].MinQty, rows[w.A].PackQty, rows[w.A].SafetyMonths));
        Assert.Equal(((decimal?)null, false), (rows[w.B].PackQty, rows[w.B].SafetySet));
    }

    [PostgresFact]
    public async Task Goods_managers_are_notified_once_when_an_item_needs_ordering()
    {
        var w = await SeedAsync();
        var manager = await InScope(async (_, db) =>
        {
            var role = new Role { Name = $"Товары {w.S}" };
            role.Permissions.Add(new RolePermission { Code = Permissions.GoodsManage });
            var user = new User { Login = $"goods-mgr-{w.S}", FullName = "Снабжение" };
            user.Roles.Add(new UserRole { Role = role });
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return user.Id;
        });
        Task<int> Notices() => InScope((_, db) => db.UserNotifications.CountAsync(n => n.RecipientId == manager && n.Link == "/goods?status=order"));
        // Минимум 900 при остатке 800 — ниже минимума.
        var settings = new GoodsSettingsInput(LeadTimeDays: 30, MinQty: 900);
        await InScope(async (crm, _) => { await crm.SaveGoodsSettingsAsync(w.Head, w.A, settings, default); return 0; });

        var first = await InScope((crm, _) => crm.RemindGoodsAsync(default));
        Assert.True(first.Alerts >= 1);
        Assert.Equal(1, await Notices());
        var notice = await InScope((_, db) => db.UserNotifications.AsNoTracking().SingleAsync(n => n.RecipientId == manager));
        Assert.Contains("ниже минимума", notice.Title);
        Assert.False(string.IsNullOrEmpty(notice.Body));

        // Повторная проверка — без нового уведомления; вышел из «заказать» — отметка снята; снова попал — снова уведомление.
        await InScope((crm, _) => crm.RemindGoodsAsync(default));
        Assert.Equal(1, await Notices());
        await InScope(async (crm, _) => { await crm.SaveGoodsSettingsAsync(w.Head, w.A, new GoodsSettingsInput(), default); return 0; });
        var recovered = await InScope((crm, _) => crm.RemindGoodsAsync(default));
        Assert.True(recovered.Recovered >= 1);
        Assert.False(await InScope((_, db) => db.CrmGoodsAlerts.AnyAsync(x => x.ItemSourceId == w.A)));
        await InScope(async (crm, _) => { await crm.SaveGoodsSettingsAsync(w.Head, w.A, settings, default); return 0; });
        await InScope((crm, _) => crm.RemindGoodsAsync(default));
        Assert.Equal(2, await Notices());
    }

    [PostgresFact]
    public async Task The_goods_card_shows_the_OneBase_warehouse_item_with_the_same_article()
    {
        var w = await SeedAsync();
        var (itemId, card) = await InScope(async (crm, db) =>
        {
            await db.OneCItems.Where(i => i.SourceEntityId == w.A).ExecuteUpdateAsync(s => s.SetProperty(i => i.Article, $"CL-15/8-{w.S}"));
            var unit = $"u{w.S}";
            db.ProcurementUnits.Add(new OneBase.Domain.Procurement.ProcurementUnit { Code = unit, Name = "шт" });
            var category = new OneBase.Domain.Procurement.ProcurementCategory { Name = $"Запчасти {w.S}", Code = $"cat-{w.S}" };
            var item = new OneBase.Domain.Procurement.ProcurementItem { Sku = $"cl 15 8 {w.S}", Name = $"Клипса {w.S}", Category = category, UnitCode = unit };
            db.ProcurementItems.Add(item);
            await db.SaveChangesAsync();
            return (item.Id, await crm.GetGoodsItemAsync(w.Head, w.A, 6, default));
        });
        var store = Assert.Single(card.Store!);
        Assert.Equal((itemId, 0m, 0m), (store.Id, store.OnHand, store.Available));
        var warehouse = await InScope((crm, _) => crm.WarehouseCardAsync(new WarehouseContext(true, true), itemId, null, default));
        Assert.Equal(w.A, warehouse.GoodsItemId);
    }
}

/// <summary>
/// Продажи из файла — в своей базе (в общей базе тестов товаров есть продажи 1С, а с ними файл не загружается): расход по файлу, замена
/// периода, отказ, когда продажи пришли из 1С.
/// </summary>
public class CrmGoodsFileSalesDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    private sealed class Sheets(params ReportSheet[] sheets) : IReportReader
    {
        public IReadOnlyCollection<string> Extensions => [".xlsx"];

        public ReportDocument Read(Stream content, string fileName) => new(sheets);
    }

    [PostgresFact]
    public async Task Sales_from_a_file_give_the_consumption_while_1C_has_no_sales()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        Guid head;
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var user = new User { Login = $"goods-file-{s}", FullName = "Снабженец" };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            head = user.Id;
        }

        var ctx = new GoodsContext(head, true);
        IReadOnlyList<IReadOnlyList<string>> Header() => [["Продажи за период"], [], ["Дата", "Номенклатура", "Артикул", "Количество", "Сумма", "Покупатель"]];
        var good = new List<IReadOnlyList<string>>
        {
            new[] { "01.10.2026", $"Шприц {s}", $"SP-{s}", "30", "600 000", "Клиент 1" },
            new[] { "15.11.2026", $"Шприц {s}", $"SP-{s}", "30", "600 000", "Клиент 2" },
            new[] { "05.12.2026 12:00:00", $"Шприц {s}", $"SP-{s}", "-5", "100 000", "Клиент 2" },
            new[] { "2026-12-01", $"Лента {s}", "", "10", "", "" },
            new[] { "Итого", "", "", "65", "1 300 000", "" },
        };
        async Task<GoodsSalesImportResult> Load(IReadOnlyList<IReadOnlyList<string>> rows, bool dryRun = false, GoodsContext? who = null)
        {
            using var scope = fixture.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var all = Header().Concat(rows).ToList();
            var reader = new Sheets(new ReportSheet("Продажи", all, all.Count, 6, false));
            return await new GoodsImportService(db, reader, fixture.Clock).ImportSalesAsync(who ?? ctx, Stream.Null, "sales.xlsx", default, dryRun);
        }

        await Assert.ThrowsAsync<FieldForbiddenException>(() => Load(good, who: new GoodsContext(head, false)));
        var bad = good.Append(new[] { "32.13.2026", $"Шприц {s}", "", "1", "", "" }).ToList();
        var check = await Load(bad, dryRun: true);
        Assert.Equal((5, 4, 2, 1), (check.Rows, check.Lines, check.NewItems, check.Errors.Count));
        await Assert.ThrowsAsync<FieldValidationException>(() => Load(bad));

        var loaded = await Load(good);
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 5), 4, 2, 65m, 1_100_000m, 0),
            (loaded.From!.Value, loaded.To!.Value, loaded.Lines, loaded.NewItems, loaded.Quantity, loaded.Revenue, loaded.Replaced));

        // Расход: 55 шприцев за 01.10–05.12 (66 дней, 2,17 месяца); цена продажи — по строкам с суммой.
        using (var scope = fixture.Services.CreateScope())
        {
            var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
            var page = await crm.SearchGoodsAsync(new GoodsSearch(s), default, seesMargin: true);
            Assert.Equal((new DateOnly(2026, 10, 1), 4, false, true), (page.FileSales!.From, page.FileSales.Lines, page.SalesFrom1C, page.MovementKnown));
            var syringe = page.Items.Single(r => r.Name == $"Шприц {s}");
            Assert.Equal((0m, 55m, Math.Round(55m / 2.17m, 3), 20_000m), (syringe.Qty, syringe.Sold, syringe.PerMonth, syringe.SalePrice));
            // Последняя продажа — 15.11: 05.12 был возврат.
            Assert.Equal(new DateOnly(2026, 11, 15), syringe.LastSale);
            Assert.Equal(10m, page.Items.Single(r => r.Name == $"Лента {s}").Sold);
            var card = await crm.GetGoodsItemAsync(ctx, syringe.ItemId, 6, default);
            Assert.Equal((-5m, 30m, 30m), (card.Months[^1].Sold, card.Months[^2].Sold, card.Months[^3].Sold));
        }

        // Тот же файл ещё раз — заменяет свой период, а не удваивает.
        var again = await Load(good);
        Assert.Equal((4, 0), (again.Replaced, again.NewItems));
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            Assert.Equal(4, await db.CrmGoodsFileSales.CountAsync());

            // Продажи пришли из 1С — файл больше не учитывается и не загружается.
            db.OneCDocuments.Add(new OneCDocument
            {
                SourceEntityType = OneCEntityTypes.Document, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = "org", Type = OneCDocumentTypes.Sale,
                SourceType = OneCDocumentTypes.Sale, Number = "s-1", DocumentDate = Today, Posted = true, Currency = "UZS",
            });
            await db.SaveChangesAsync();
            var page = await scope.ServiceProvider.GetRequiredService<CrmService>().SearchGoodsAsync(new GoodsSearch(s), default);
            Assert.Equal(((GoodsFileSales?)null, true), (page.FileSales, page.SalesFrom1C));
        }

        await Assert.ThrowsAsync<FieldValidationException>(() => Load(good));
    }
}
