using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Abstractions;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Identity;
using OneBase.Domain.OneC;
using OneBase.Finance.Integration.Contracts;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Расчёты склада без базы: расход в месяц, на сколько хватит, когда закончится и когда заказать, состояние, сколько заказать.</summary>
public class CrmGoodsMathTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public void Cover_run_out_and_order_date_follow_the_monthly_consumption()
    {
        Assert.Equal(100m, CrmGoodsMath.PerMonth(600, 6));
        Assert.Equal(0m, CrmGoodsMath.PerMonth(-30, 6));
        Assert.Equal(8.0m, CrmGoodsMath.Cover(800, 100));
        Assert.Null(CrmGoodsMath.Cover(800, 0));

        // 800 − минимум 100 = 700 при расходе 100 в месяц — 7 месяцев (212 дней); заказать за 60 дней до этого.
        var runOut = CrmGoodsMath.RunOut(Today, 800, 100, 100);
        Assert.Equal(Today.AddDays(212), runOut);
        Assert.Equal(Today.AddDays(152), CrmGoodsMath.OrderBy(runOut, 60));
        Assert.Equal(Today, CrmGoodsMath.RunOut(Today, 90, 100, 100));
        Assert.Null(CrmGoodsMath.RunOut(Today, 800, 0, 0));
    }

    [Theory]
    [InlineData(800, null, 100, 200, -10, null, "ok")]
    [InlineData(800, null, 100, 20, -10, null, "soon")]
    [InlineData(800, null, 100, -1, -10, null, "order")]
    [InlineData(50, 50, 0, null, null, null, "order")]
    [InlineData(50, null, 0, null, -400, -200, "stale")]
    [InlineData(50, null, 0, null, -400, -30, "ok")]
    [InlineData(0, null, 0, null, null, null, "none")]
    public void Status_says_what_to_do_with_the_item(int qty, int? min, int perMonth, int? orderIn, int? soldDaysAgo, int? boughtDaysAgo, string expected) =>
        Assert.Equal(expected, CrmGoodsMath.Status(Today, qty, min, perMonth, orderIn is { } o ? Today.AddDays(o) : null,
            soldDaysAgo is { } sd ? Today.AddDays(sd) : null, boughtDaysAgo is { } bd ? Today.AddDays(bd) : null));

    [Fact]
    public void Need_covers_the_lead_time_and_the_horizon_above_the_minimum()
    {
        // 50 в месяц × (3 месяца + 30 дней поставки) + минимум 750 − остаток 800 = 149,3 → 150.
        Assert.Equal(150m, CrmGoodsMath.Need(800, 750, 50, 30, 3));
        Assert.Equal(0m, CrmGoodsMath.Need(800, null, 50, 30, 3));
        Assert.Equal(10m, CrmGoodsMath.Need(-5, 10, 0, 60, 3));
    }
}

/// <summary>
/// Товары на настоящем PostgreSQL (ONEBASE_TEST_POSTGRES, иначе пропускается): остатки по ведомости и проводкам 1С, расход по реализациям,
/// настройки и состояние позиции, карточка, план закупок, пересчёт склада, загрузка настроек из таблицы.
/// </summary>
public partial class CrmGoodsDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    /// <summary>«Сегодня» тестов — 10.12.2026 по Ташкенту.</summary>
    private static readonly DateOnly Today = new(2026, 12, 10);

    private sealed record World(string S, string Org, string Warehouse, string A, string B, string C, GoodsContext Head, GoodsContext Seller);

    private sealed class Sheets(params ReportSheet[] sheets) : IReportReader
    {
        public IReadOnlyCollection<string> Extensions => [".xlsx"];

        public ReportDocument Read(Stream content, string fileName) => new(sheets);
    }

    /// <summary>
    /// Склад одной организации 1С: клипса A — 1000 шт на конец ноября, 25.11 пришло 300, 05.12 списано 200 (сейчас 800 по 120 сум);
    /// продано за полгода 600 (с возвратом 50); нож B — 50 шт, не продавался и не закупался полгода; решётка C — без движения.
    /// </summary>
    private async Task<World> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        var (org, wh) = ($"org-{s}", $"w1-{s}");
        var (a, b, c) = ($"a-{s}", $"b-{s}", $"c-{s}");
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var (head, seller) = (new User { Login = $"goods-head-{s}", FullName = $"Снабженец {s}" }, new User { Login = $"goods-seller-{s}", FullName = $"Продавец {s}" });
        db.Users.AddRange(head, seller);
        db.OneCReferences.Add(new OneCReference { SourceEntityType = OneCEntityTypes.Warehouse, SourceEntityId = wh, SourceOrganizationId = org, Name = $"Основной склад {s}" });
        OneCItem Item(string id, string name, string code) => new() { SourceEntityType = OneCEntityTypes.Item, SourceEntityId = id, Name = name, Code = code, Unit = "шт" };
        db.OneCItems.AddRange(Item(a, $"Клипса 15-8 {s}", $"A{s}"), Item(b, $"Нож куттера {s}", $"B{s}"), Item(c, $"Решётка 3 мм {s}", $"C{s}"));
        var supplier = new OneCCounterparty { SourceEntityType = OneCEntityTypes.Counterparty, SourceEntityId = $"cp-{s}", Name = $"Завод {s}" };
        db.OneCCounterparties.Add(supplier);

        OneCBalance Balance(string item, string account, decimal qty, decimal value) => new()
        {
            SourceEntityType = OneCEntityTypes.Balance, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = org, Period = new DateOnly(2026, 11, 1),
            Account = account, ItemId = item, WarehouseId = wh, ClosingQuantityDebit = qty, ClosingDebit = value,
        };
        db.OneCBalances.AddRange(Balance(a, "2910", 1000, 120_000), Balance(b, "2910", 50, 5_000), Balance(a, "9110", 999, 99_999));

        OneCEntry Entry(DateOnly date, string debit, string credit, string item, decimal qty, decimal amount) => new()
        {
            SourceEntityType = OneCEntityTypes.Entry, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = org, RegistrarSourceId = Guid.NewGuid().ToString(),
            RegistrarType = "sale", Period = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), PeriodDate = date, Amount = amount,
            DebitAccount = debit, CreditAccount = credit,
            DebitItemId = debit.StartsWith("29") ? item : null, DebitWarehouseId = debit.StartsWith("29") ? wh : null, DebitQuantity = debit.StartsWith("29") ? qty : null,
            CreditItemId = credit.StartsWith("29") ? item : null, CreditWarehouseId = credit.StartsWith("29") ? wh : null, CreditQuantity = credit.StartsWith("29") ? qty : null,
        };
        db.OneCEntries.AddRange(Entry(new DateOnly(2026, 11, 25), "2910", "6010", a, 300, 36_000), Entry(new DateOnly(2026, 12, 5), "9110", "2910", a, 200, 24_000),
            Entry(new DateOnly(2026, 12, 12), "9110", "2910", a, 100, 12_000));

        OneCDocument Document(string type, DateOnly date, string item, decimal qty, decimal? price = null, bool posted = true, string currency = "UZS") => new()
        {
            SourceEntityType = OneCEntityTypes.Document, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = org, Type = type, SourceType = type,
            Number = $"{type}-{date:MMdd}", DocumentDate = date, Posted = posted, Currency = currency, Amount = qty * (price ?? 200), AmountAccounting = qty * (price ?? 200),
            CounterpartySourceId = type == OneCDocumentTypes.Purchase ? supplier.SourceEntityId : null, WarehouseSourceId = wh,
            Lines = [new OneCDocumentLine { LineNumber = 1, ItemSourceId = item, Quantity = qty, Price = price ?? 200, Amount = qty * (price ?? 200) }],
        };
        db.OneCDocuments.AddRange(
            Document(OneCDocumentTypes.Sale, new DateOnly(2026, 10, 15), a, 300), Document(OneCDocumentTypes.Sale, new DateOnly(2026, 11, 15), a, 200),
            Document(OneCDocumentTypes.Sale, new DateOnly(2026, 12, 5), a, 150), Document(OneCDocumentTypes.SaleReturn, new DateOnly(2026, 12, 6), a, 50),
            Document(OneCDocumentTypes.Sale, new DateOnly(2026, 12, 7), a, 10_000, posted: false), Document(OneCDocumentTypes.Sale, new DateOnly(2025, 1, 10), a, 1000),
            Document(OneCDocumentTypes.Sale, new DateOnly(2026, 1, 10), b, 12),
            Document(OneCDocumentTypes.Purchase, new DateOnly(2026, 11, 25), a, 300, 1.5m, currency: "EUR"), Document(OneCDocumentTypes.Purchase, new DateOnly(2025, 12, 1), b, 62, 10m, currency: "EUR"));
        await db.SaveChangesAsync();
        return new World(s, org, wh, a, b, c, new GoodsContext(head.Id, true), new GoodsContext(seller.Id, false));
    }

    private static async Task<Dictionary<string, GoodsRow>> RowsAsync(CrmService crm, World w, string? warehouse = null) =>
        (await crm.SearchGoodsAsync(new GoodsSearch(w.S, WarehouseId: warehouse), default)).Items.ToDictionary(r => r.ItemId);

    [PostgresFact]
    public async Task Stock_comes_from_the_1C_balance_and_later_entries_and_shows_cover_and_order_date()
    {
        var w = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();

        var rows = await RowsAsync(crm, w);
        Assert.Equal([w.A, w.B], rows.Keys.Order());
        var a = rows[w.A];
        // Ноябрь 1000 + 25.11 уже в ведомости; 05.12 −200; 12.12 — после сегодня; счёт 9110 не склад; неподписанная реализация не считается.
        Assert.Equal((800m, 96_000m, 120m), (a.Qty, a.Value, a.UnitCost));
        Assert.Equal((600m, 100m, 8.0m), (a.Sold, a.PerMonth, a.CoverMonths));
        // Страховой запас по умолчанию — месяц расхода (100): 800 − 100 = 700 — 7 месяцев (212 дней); заказать за 60 дней до этого.
        Assert.Equal((60, false, Today.AddDays(212), Today.AddDays(152)), (a.LeadTimeDays, a.LeadTimeSet, a.RunOut, a.OrderBy));
        Assert.Equal((1m, false, 100m), (a.SafetyMonths, a.SafetySet, a.SafetyQty));
        Assert.Equal((new DateOnly(2026, 12, 5), new DateOnly(2026, 11, 25)), (a.LastSale, a.LastPurchase));
        Assert.Equal((1.5m, "EUR", true, $"Завод {w.S}", "ok"), (a.PurchasePrice, a.Currency, a.PriceFrom1C, a.Supplier, a.Status));
        Assert.Equal((50m, "stale"), (rows[w.B].Qty, rows[w.B].Status));
        Assert.Empty(await RowsAsync(crm, w, "другой-склад"));

        var page = await crm.SearchGoodsAsync(new GoodsSearch(w.S, Status: "stale"), default);
        Assert.Equal([w.B], page.Items.Select(r => r.ItemId));
        Assert.Equal((2, 101_000m, 1, 5_000m), (page.Totals.Items, page.Totals.Value, page.Totals.Stale, page.Totals.StaleValue));
        Assert.Equal((1, 0), (page.Totals.Ok, page.Totals.None));

        // «По срочности»: залежавшийся нож — после клипсы в норме (а по состоянию — раньше неё).
        Assert.Equal([w.A, w.B], (await crm.SearchGoodsAsync(new GoodsSearch(w.S, Sort: "urgency"), default)).Items.Select(r => r.ItemId));
        Assert.Equal([w.B, w.A], (await crm.SearchGoodsAsync(new GoodsSearch(w.S, Sort: "status"), default)).Items.Select(r => r.ItemId));
        Assert.Equal(new DateOnly(2026, 11, 1), page.BalancesMonth);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SearchGoodsAsync(new GoodsSearch(Months: 0), default));

        // Минимум 750 и срок поставки 30 дней: до минимума — 15 дней, заказать надо было 15 дней назад; поставщик и цена — из настроек.
        var supplier = await crm.CreateDictionaryAsync(new CrmContext(w.Head.UserId, true), new CrmDictionaryInput("manufacturer", $"Поставщик {w.S}"), default);
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.SaveGoodsSettingsAsync(w.Seller, w.A, new GoodsSettingsInput(MinQty: 1), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.SaveGoodsSettingsAsync(w.Head, w.A, new GoodsSettingsInput(LeadTimeDays: 900), default));
        await crm.SaveGoodsSettingsAsync(w.Head, w.A, new GoodsSettingsInput(SupplierId: supplier, PurchasePrice: 2, Currency: "eur", LeadTimeDays: 30, MinQty: 750), default);
        a = (await RowsAsync(crm, w))[w.A];
        Assert.Equal((Today.AddDays(15), Today.AddDays(-15), "order"), (a.RunOut, a.OrderBy, a.Status));
        Assert.Equal((2m, "EUR", false, $"Поставщик {w.S}", true), (a.PurchasePrice, a.Currency, a.PriceFrom1C, a.Supplier, a.HasSettings));

        // Товар без движения появляется в списке, пока у него есть настройки; всё стёрто — запись удалена.
        await crm.SaveGoodsSettingsAsync(w.Head, w.C, new GoodsSettingsInput(WearPart: true, Notes: "держать 2 шт"), default);
        Assert.Equal(("none", true), ((await RowsAsync(crm, w))[w.C].Status, (await RowsAsync(crm, w))[w.C].WearPart));
        await crm.SaveGoodsSettingsAsync(w.Head, w.C, new GoodsSettingsInput(), default);
        Assert.DoesNotContain(w.C, (await RowsAsync(crm, w)).Keys);

        var card = await crm.GetGoodsItemAsync(w.Seller, w.A, 6, default);
        Assert.False(card.CanEdit);
        Assert.Equal(12, card.Months.Count);
        Assert.Equal((100m, 300m), (card.Months[^1].Sold, card.Months[^2].Purchased));
        var stock = Assert.Single(card.Warehouses);
        Assert.Equal(($"Основной склад {w.S}", 800m), (stock.Warehouse, stock.Qty));
        Assert.Equal((1.5m, $"Завод {w.S}"), (Assert.Single(card.Purchases).Price, card.Purchases[0].Supplier));
        Assert.Equal((750m, 30), (card.Settings!.MinQty, card.Settings.LeadTimeDays));
    }

    [PostgresFact]
    public async Task The_purchase_plan_orders_enough_for_the_horizon_and_lead_time_by_supplier()
    {
        var w = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var supplier = await crm.CreateDictionaryAsync(new CrmContext(w.Head.UserId, true), new CrmDictionaryInput("manufacturer", $"Поставщик {w.S}"), default);
        await crm.SaveGoodsSettingsAsync(w.Head, w.A, new GoodsSettingsInput(SupplierId: supplier, PurchasePrice: 2, Currency: "EUR", LeadTimeDays: 30, MinQty: 750), default);

        // Расход за 12 месяцев — 600 (50 в месяц): 50 × (3 + 30/30,4) + 750 − 800 = 149,3 → 150 по 2 € = 300 €; ножу B хватает.
        var plan = await crm.PlanAsync(new GoodsPlanSearch(3, 12, Search: w.S), default);
        var group = Assert.Single(plan.Groups);
        var row = Assert.Single(group.Rows);
        Assert.Equal(($"Поставщик {w.S}", w.A, 150m, 300m, "order"), (group.Supplier, row.ItemId, row.Need, row.Amount, row.Status));
        Assert.Equal([new CrmMoney("EUR", 300m)], plan.Totals);
        Assert.Equal(0, plan.NoPrice);
        Assert.Equal([$"Поставщик {w.S}"], plan.Suppliers!);
        Assert.True(plan.HasData);

        // Отбор по поставщику: позиции только его; список поставщиков для выбора — прежний.
        Assert.Single((await crm.PlanAsync(new GoodsPlanSearch(3, 12, Search: w.S, Supplier: $"Поставщик {w.S}"), default)).Groups);
        var other = await crm.PlanAsync(new GoodsPlanSearch(3, 12, Search: w.S, Supplier: "Поставщик не указан"), default);
        Assert.Equal((0, 0), (other.Groups.Count, other.Rows));
        Assert.Equal([$"Поставщик {w.S}"], other.Suppliers!);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.PlanAsync(new GoodsPlanSearch(0), default));
    }

    [PostgresFact]
    public async Task A_stock_count_compares_the_counted_quantity_with_1C_and_keeps_it_once_completed()
    {
        var w = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();

        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateCountAsync(w.Seller, new GoodsCountInput(), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateCountAsync(w.Head, new GoodsCountInput(Today.AddDays(1)), default));

        // На 20.11 — конец ноября минус приход 25.11: 700 клипс; нож — 50.
        var november = await crm.CreateCountAsync(w.Head, new GoodsCountInput(new DateOnly(2026, 11, 20), w.Warehouse), default);
        var lines = (await crm.GetCountAsync(w.Head, november, default)).Lines.ToDictionary(l => l.ItemId);
        Assert.Equal((700m, 50m), (lines[w.A].Book, lines[w.B].Book));

        var id = await crm.CreateCountAsync(w.Head, new GoodsCountInput(null, w.Warehouse, "годовой"), default);
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CompleteCountAsync(w.Head, id, default));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.UpdateCountAsync(w.Head, id, new GoodsCountLinesInput([new GoodsCountLineInput("нет-такого", 1)]), default));
        await crm.UpdateCountAsync(w.Head, id, new GoodsCountLinesInput([new GoodsCountLineInput(w.A, 790, "бой"), new GoodsCountLineInput(w.B, 50), new GoodsCountLineInput(w.C, 3)]), default);
        var card = await crm.GetCountAsync(w.Head, id, default);
        var a = card.Lines.Single(l => l.ItemId == w.A);
        Assert.Equal((800m, -10m, 120m, -1_200m, "бой"), (a.Book, a.Diff, a.UnitCost, a.DiffValue, a.Note));
        Assert.Equal((3, 3, 2, 1_200m, 0m), (card.Count.Lines, card.Count.Counted, card.Count.Diffs, card.Count.Shortage, card.Count.Surplus));

        await crm.CompleteCountAsync(w.Head, id, default);
        await Assert.ThrowsAsync<FieldConflictException>(() => crm.UpdateCountAsync(w.Head, id, new GoodsCountLinesInput([new GoodsCountLineInput(w.A, 1)]), default));

        // После проведения новая проводка 1С пересчёт не меняет; вернули в черновик — снова как сейчас в 1С.
        db.OneCEntries.Add(new OneCEntry
        {
            SourceEntityType = OneCEntityTypes.Entry, SourceEntityId = Guid.NewGuid().ToString(), SourceOrganizationId = w.Org, RegistrarSourceId = "r", RegistrarType = "write_off",
            Period = new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero), PeriodDate = new DateOnly(2026, 12, 8), Amount = 1_200, DebitAccount = "9430",
            CreditAccount = "2910", CreditItemId = w.A, CreditWarehouseId = w.Warehouse, CreditQuantity = 10,
        });
        await db.SaveChangesAsync();
        card = await crm.GetCountAsync(w.Head, id, default);
        Assert.Equal(("Done", 800m), (card.Count.Status, card.Lines.Single(l => l.ItemId == w.A).Book));
        await crm.ReopenCountAsync(w.Head, id, default);
        card = await crm.GetCountAsync(w.Head, id, default);
        Assert.Equal(("Draft", 790m, 0m), (card.Count.Status, card.Lines.Single(l => l.ItemId == w.A).Book, card.Lines.Single(l => l.ItemId == w.A).Diff));

        Assert.Contains((await crm.SearchCountsAsync("Draft", 1, 50, default)).Items, c => c.Id == id);
        await crm.DeleteCountAsync(w.Head, november, default);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.GetCountAsync(w.Head, november, default));
    }

    [PostgresFact]
    public async Task Settings_are_loaded_from_a_table_by_code_or_name_and_a_reload_changes_nothing()
    {
        var w = await SeedAsync();
        var reader = new Sheets(new ReportSheet("Запчасти",
        [
            ["Код", "Наименование", "Мин. остаток", "Срок поставки, дней", "Закупочная цена", "Валюта", "Поставщик", "Износная деталь"],
            [$"A{w.S}", "", "100", "45", "1,75", "EUR", $"Завод-2 {w.S}", "да"],
            ["", $"Нож куттера {w.S}", "5", "", "", "", "", "+"],
            ["", "Неизвестный товар", "1", "", "", "", "", ""],
            ["", $"Решётка 3 мм {w.S}", "минус", "", "", "", "", ""],
        ], 5, 8, false));

        async Task<GoodsImportResult> Load(bool dryRun, GoodsContext? ctx = null)
        {
            using var scope = fixture.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            return await new GoodsImportService(db, reader, fixture.Clock).ImportAsync(ctx ?? w.Head, Stream.Null, "goods.xlsx", default, dryRun);
        }

        await Assert.ThrowsAsync<FieldForbiddenException>(() => Load(false, w.Seller));
        var check = await Load(true);
        Assert.Equal((4, 3, 2, 1, 1, 1), (check.Rows, check.Matched, check.Updated, check.Unchanged, check.NotFound.Count, check.Errors.Count));

        using (var scope = fixture.Services.CreateScope())
        {
            Assert.Equal(0m, (await RowsAsync(scope.ServiceProvider.GetRequiredService<CrmService>(), w))[w.A].MinQty ?? 0);
        }

        var result = await Load(false);
        Assert.Equal((2, 1), (result.Updated, result.Unchanged));
        using (var scope = fixture.Services.CreateScope())
        {
            var rows = await RowsAsync(scope.ServiceProvider.GetRequiredService<CrmService>(), w);
            Assert.Equal((100m, 45, 1.75m, "EUR", $"Завод-2 {w.S}", true), (rows[w.A].MinQty, rows[w.A].LeadTimeDays, rows[w.A].PurchasePrice, rows[w.A].Currency,
                rows[w.A].Supplier, rows[w.A].WearPart));
            Assert.Equal((5m, true, 60), (rows[w.B].MinQty, rows[w.B].WearPart, rows[w.B].LeadTimeDays));
        }

        var again = await Load(false);
        Assert.Equal((0, 3), (again.Updated, again.Unchanged));
    }
}
