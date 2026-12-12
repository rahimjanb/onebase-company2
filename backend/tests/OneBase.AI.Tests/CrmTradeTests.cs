using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Crm;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>Этап поставки и следующая плановая дата — без базы.</summary>
public class CrmTradeRulesTests
{
    private static readonly DateOnly D = new(2026, 12, 1);

    [Theory]
    [InlineData(false, false, false, false, false, "ordered")]
    [InlineData(false, true, false, false, false, "transit")]
    [InlineData(false, true, true, false, false, "customs")]
    [InlineData(false, true, true, true, false, "cleared")]
    [InlineData(false, true, true, true, true, "delivered")]
    [InlineData(false, false, false, false, true, "delivered")]
    [InlineData(true, true, false, false, false, "cancelled")]
    public void Stage_follows_the_last_actual_date(bool cancelled, bool shipped, bool arrived, bool cleared, bool delivered, string stage)
    {
        DateOnly? On(bool set) => set ? D : null;
        Assert.Equal(stage, CrmService.ShipmentStage(cancelled, On(shipped), On(arrived), On(cleared), On(delivered)));
    }

    [Fact]
    public void Next_date_is_the_plan_of_the_next_milestone()
    {
        var (ship, arrive, deliver) = (D, D.AddDays(10), D.AddDays(20));
        Assert.Equal(ship, CrmService.ShipmentNextDate("ordered", ship, arrive, deliver));
        Assert.Equal(arrive, CrmService.ShipmentNextDate("transit", ship, arrive, deliver));
        Assert.Equal(deliver, CrmService.ShipmentNextDate("customs", ship, arrive, deliver));
        Assert.Equal(deliver, CrmService.ShipmentNextDate("cleared", ship, arrive, deliver));
        Assert.Null(CrmService.ShipmentNextDate("delivered", ship, arrive, deliver));
    }
}

/// <summary>ВЭД и партии на базе: поставка по сделке от заказа до доставки, затраты и маржа; партия сырья — фуры, продажи, долги, остаток.</summary>
public class CrmTradeDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    private sealed record World(string S, CrmContext Manager, CrmContext Other, CrmContext Head, Guid Deal, Guid Buyer, Guid Direction);

    private async Task<World> SeedAsync()
    {
        fixture.Clock.Now = new DateTimeOffset(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);
        var s = Guid.NewGuid().ToString("N")[..6];
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        var manager = new User { Login = $"trade-m-{s}", FullName = $"Менеджер {s}" };
        var other = new User { Login = $"trade-o-{s}", FullName = $"Другой {s}" };
        var head = new User { Login = $"trade-h-{s}", FullName = $"Руководитель {s}" };
        db.Users.AddRange(manager, other, head);
        var client = new CrmClient { Name = $"Мясокомбинат {s}", ManagerId = manager.Id };
        var buyer = new CrmClient { Name = $"Колбасный цех {s}" };
        db.CrmClients.AddRange(client, buyer);
        var deal = new CrmDeal { Client = client, Title = $"Линия куттер + шприц {s}", Currency = "EUR", Amount = 100_000, ExchangeRate = 14_000, ManagerId = manager.Id, Stage = CrmDealStage.Contract };
        db.CrmDeals.Add(deal);
        var direction = new CrmDictionaryItem { Kind = CrmDictionaryKind.Direction, Name = $"Сырьё {s}" };
        db.CrmDictionary.Add(direction);
        if (!await db.FinanceRates.AnyAsync(r => r.Currency == "USD"))
        {
            db.FinanceRates.Add(new FinanceRate { Currency = "USD", Rate = 12_000 });
        }

        await db.SaveChangesAsync();
        return new World(s, new CrmContext(manager.Id, false), new CrmContext(other.Id, false), new CrmContext(head.Id, true), deal.Id, buyer.Id, direction.Id);
    }

    private static ShipmentInput Shipment(World w, DateOnly? shipped = null, DateOnly? arrived = null, DateOnly? cleared = null, DateOnly? delivered = null,
        DateOnly? shipPlanned = null, DateOnly? arrivalPlanned = null) =>
        new(w.Deal, $"Линия {w.S}", "INV-77", 80_000, "EUR", "dap", "Trans Logistic", "CMR-1", null, Today.AddDays(-40), shipPlanned ?? Today.AddDays(-5),
            shipped, arrivalPlanned ?? Today.AddDays(10), arrived, cleared, Today.AddDays(20), delivered);

    [PostgresFact]
    public async Task A_shipment_goes_from_the_factory_to_the_client_with_costs_and_margin()
    {
        var w = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();

        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.CreateShipmentAsync(w.Other, Shipment(w), default));
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateShipmentAsync(w.Manager, Shipment(w, arrived: Today), default)); // прибытие без отгрузки
        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateShipmentAsync(w.Manager, Shipment(w, shipped: Today.AddDays(1)), default)); // факт в будущем
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.CreateShipmentAsync(w.Manager, Shipment(w, shipPlanned: Today.AddDays(5), arrivalPlanned: Today.AddDays(1)), default));

        // Заказано, плановая отгрузка с завода прошла 5 дней назад — опаздывает.
        var id = await crm.CreateShipmentAsync(w.Manager, Shipment(w), default);
        var page = await crm.SearchShipmentsAsync(w.Head, new ShipmentSearch(w.S), default);
        var row = Assert.Single(page.Items);
        Assert.Equal(("ordered", true, (int?)5, (DateOnly?)Today.AddDays(-5), "DAP", true), (row.Stage, row.Late, row.LateDays, row.NextDate, row.Incoterms, row.CanEdit));
        Assert.Equal(new ShipmentTotals(1, 0, 0, 0, 1, 0), page.Totals);
        Assert.False((await crm.GetShipmentAsync(w.Other, id, default)).Shipment.CanEdit);

        // Отгружено 3 дня назад — в пути, прибытие по плану через 10 дней — не опаздывает.
        await crm.UpdateShipmentAsync(w.Manager, id, Shipment(w, shipped: Today.AddDays(-3)), default);
        row = (await crm.SearchShipmentsAsync(w.Manager, new ShipmentSearch(w.S, Mine: true), default)).Items.Single();
        Assert.Equal(("transit", false, (DateOnly?)Today.AddDays(10), (int?)3), (row.Stage, row.Late, row.NextDate, row.TransitDays));
        Assert.Empty((await crm.SearchShipmentsAsync(w.Head, new ShipmentSearch(w.S, LateOnly: true), default)).Items);

        // Затраты: фрахт 2 000 USD (курс плана 12 000), пошлина 5 млн сум; маржа сделки — по курсу сделки 14 000.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.AddShipmentCostAsync(w.Other, id, new ShipmentCostInput("Freight", 2_000, "USD", Today, null), default));
        await crm.AddShipmentCostAsync(w.Manager, id, new ShipmentCostInput("Freight", 2_000, "USD", Today, null), default);
        await crm.AddShipmentCostAsync(w.Manager, id, new ShipmentCostInput("Duty", 5_000_000, "UZS", Today, "ГТД 123"), default);
        var card = await crm.GetShipmentAsync(w.Manager, id, default);
        Assert.Equal((29_000_000m, 1_400_000_000m, 1_120_000_000m, 1_149_000_000m, 251_000_000m),
            (card.CostsUzs!.Value, card.DealUzs!.Value, card.InvoiceUzs!.Value, card.LandedUzs!.Value, card.MarginUzs!.Value));
        Assert.Empty(card.MissingRates);

        // Затрата в евро без курса плана — себестоимость не считается, валюта — в «нет курса».
        var euro = await crm.AddShipmentCostAsync(w.Manager, id, new ShipmentCostInput("Broker", 100, "EUR", null, null), default);
        card = await crm.GetShipmentAsync(w.Manager, id, default);
        Assert.Equal(((decimal?)null, (decimal?)null), (card.CostsUzs, card.LandedUzs));
        Assert.Equal(["EUR"], card.MissingRates);
        await crm.UpdateShipmentCostAsync(w.Manager, euro, new ShipmentCostInput("Broker", 1_000_000, "UZS", null, null), default);
        Assert.Equal(30_000_000m, (await crm.GetShipmentAsync(w.Manager, id, default)).CostsUzs);
        await crm.DeleteShipmentCostAsync(w.Manager, euro, default);

        // Прибыло, растаможено, доставлено — из активных уходит.
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.UpdateShipmentAsync(w.Manager, id, Shipment(w, shipped: Today.AddDays(-3), arrived: Today.AddDays(-4)), default));
        await crm.UpdateShipmentAsync(w.Manager, id, Shipment(w, shipped: Today.AddDays(-3), arrived: Today.AddDays(-1), cleared: Today, delivered: Today), default);
        page = await crm.SearchShipmentsAsync(w.Head, new ShipmentSearch(w.S), default);
        Assert.Equal((0, 1), (page.Total, page.Totals.DeliveredThisMonth));
        Assert.Equal("delivered", (await crm.SearchShipmentsAsync(w.Head, new ShipmentSearch(w.S, Stage: "all"), default)).Items.Single().Stage);
        Assert.Single((await crm.SearchShipmentsAsync(w.Head, new ShipmentSearch(Stage: "delivered", DealId: w.Deal), default)).Items);

        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.DeleteShipmentAsync(w.Other, id, default));
        await crm.DeleteShipmentAsync(w.Head, id, default);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.GetShipmentAsync(w.Head, id, default));
    }

    [PostgresFact]
    public async Task A_lot_tracks_trucks_stock_sales_debts_and_margin()
    {
        var w = await SeedAsync();
        using var scope = fixture.Services.CreateScope();
        var crm = scope.ServiceProvider.GetRequiredService<CrmService>();
        // Ответственный — менеджер (при создании — кто создаёт; при изменении передаётся как есть).
        LotInput Lot(decimal? rate = null, bool closed = false, Guid? manager = null) =>
            new($"МДМ куриный {w.S}", "Poultry Export", "Беларусь", "Д-15", w.Direction, manager, "USD", 1.2m, rate, 40_000, Today.AddDays(-20), closed);

        await Assert.ThrowsAsync<FieldValidationException>(() => crm.CreateLotAsync(w.Manager, Lot() with { PricePerKg = 0 }, default));
        var id = await crm.CreateLotAsync(w.Manager, Lot(), default);
        var lot = (await crm.GetLotAsync(w.Manager, id, default)).Lot;
        Assert.Equal((12_000m, true, 576_000_000m, 14_400m, 40_000m), (lot.Rate!.Value, lot.RateFromPlan, lot.PurchaseUzs!.Value, lot.CostPerKg!.Value, lot.AvailableKg));

        // Фуры: первая прибыла, вторая в пути; себестоимость кг — по фактическому весу с логистикой.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.AddLotTruckAsync(w.Other, id, new LotTruckInput("01 A 123 BC", 20_000, null, null, null, null, null, null), default));
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.AddLotTruckAsync(w.Manager, id, new LotTruckInput("01 A 123 BC", 20_000, Today.AddDays(-2), Today.AddDays(-3), null, null, null, null), default));
        await crm.AddLotTruckAsync(w.Manager, id, new LotTruckInput("01 a 123 bc", 20_000, Today.AddDays(-10), Today.AddDays(-2), 30_000_000, 10_000_000, null, null), default);
        var second = await crm.AddLotTruckAsync(w.Manager, id, new LotTruckInput("01 B 777 CD", 19_500, Today.AddDays(-3), null, 30_000_000, null, null, null), default);
        lot = (await crm.GetLotAsync(w.Manager, id, default)).Lot;
        Assert.Equal((39_500m, 20_000m, 19_500m, 568_800_000m, 70_000_000m, 16_172.15m),
            (lot.TruckKg, lot.ArrivedKg, lot.InTransitKg, lot.PurchaseUzs!.Value, lot.Logistics, lot.CostPerKg!.Value));

        // Продажи — отгрузки журнала продаж; больше непроданного веса — нельзя.
        await Assert.ThrowsAsync<FieldValidationException>(() =>
            crm.SellLotAsync(w.Manager, id, new LotSaleInput(w.Buyer, Today.AddDays(-1), 50_000, 20_000, null, null, null), default));
        await crm.SellLotAsync(w.Manager, id, new LotSaleInput(w.Buyer, Today.AddDays(-1), 15_000, 20_000, Today.AddDays(29), "Н-1", null), default);
        await crm.SellLotAsync(w.Manager, id, new LotSaleInput(w.Buyer, Today.AddDays(-1), 5_000, 21_000, Today.AddDays(-1), "Н-2", null), default);
        using (var scope2 = fixture.Services.CreateScope())
        {
            var db = scope2.ServiceProvider.GetRequiredService<OneBaseDbContext>();
            var journal = await db.CrmSales.Where(x => x.LotId == id).OrderBy(x => x.Quantity).ToListAsync();
            Assert.Equal(("кг", w.Direction, 105_000_000m), (journal[0].Unit, journal[0].DirectionId, journal[0].Amount));
            Assert.Contains("партия №", journal[0].Article);
            db.CrmReceipts.Add(new CrmReceipt { ClientId = w.Buyer, Date = Today, Amount = 50_000_000 });
            await db.SaveChangesAsync();
        }

        var card = await crm.GetLotAsync(w.Manager, id, default);
        lot = card.Lot;
        // Оплата гасит раньше срок: вторая продажа (срок вчера) — 55 млн просрочено, первая — 300 млн в срок.
        Assert.Equal((20_000m, 0m, 19_500m, 405_000_000m, 355_000_000m, 55_000_000m, 81_557_000m),
            (lot.SoldKg, lot.StockKg, lot.AvailableKg, lot.Revenue, lot.Debt, lot.Overdue, lot.Gross!.Value));
        Assert.Equal([(5_000m, 50_000_000m, true), (15_000m, 0m, false)], card.Sales.OrderBy(x => x.Kg).Select(x => (x.Kg, x.Paid, x.Overdue)));
        Assert.Equal(["01 A 123 BC", "01 B 777 CD"], card.Trucks.Select(t => t.Plate));

        var page = await crm.SearchLotsAsync(w.Head, new LotSearch($"№{lot.Number}"), default);
        Assert.Equal(id, Assert.Single(page.Items).Id);
        Assert.Equal(new LotTotals(1, 19_500, 0, 20_000, 355_000_000, 55_000_000), page.Totals);

        // Свой курс партии вместо курса плана; чужой менеджер не меняет; партию с продажами не удалить; закрытую — не продать.
        await Assert.ThrowsAsync<FieldForbiddenException>(() => crm.UpdateLotAsync(w.Other, id, Lot(12_500, manager: w.Manager.UserId), default));
        await crm.UpdateLotAsync(w.Manager, id, Lot(12_500, manager: w.Manager.UserId), default);
        lot = (await crm.GetLotAsync(w.Head, id, default)).Lot;
        Assert.Equal((12_500m, false, 592_500_000m), (lot.Rate!.Value, lot.RateFromPlan, lot.PurchaseUzs!.Value));
        await Assert.ThrowsAsync<FieldConflictException>(() => crm.DeleteLotAsync(w.Manager, id, default));
        await crm.DeleteLotTruckAsync(w.Manager, second, default);
        await crm.UpdateLotAsync(w.Manager, id, Lot(12_500, closed: true, manager: w.Manager.UserId), default);
        await Assert.ThrowsAsync<FieldConflictException>(() =>
            crm.SellLotAsync(w.Manager, id, new LotSaleInput(w.Buyer, Today, 1, 20_000, null, null, null), default));
        Assert.Empty((await crm.SearchLotsAsync(w.Head, new LotSearch(w.S), default)).Items);
        Assert.Single((await crm.SearchLotsAsync(w.Head, new LotSearch(w.S, "closed"), default)).Items);

        // Партия без продаж удаляется вместе с фурами.
        var empty = await crm.CreateLotAsync(w.Head, Lot(), default);
        await crm.AddLotTruckAsync(w.Head, empty, new LotTruckInput("10 Z 001 ZZ", 1_000, null, null, null, null, null, null), default);
        await crm.DeleteLotAsync(w.Head, empty, default);
        await Assert.ThrowsAsync<FieldNotFoundException>(() => crm.GetLotAsync(w.Head, empty, default));
    }
}
