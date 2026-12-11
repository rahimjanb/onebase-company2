using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Sales;
using OneBase.Application.Sales.Primary;
using OneBase.Application.Sales.Stock;
using OneBase.Domain.Sales;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// График отгрузок постоянным дилерам на PostgreSQL (ONEBASE_TEST_POSTGRES): миграция кладёт график «Полевого контроля» от 25.11.2026;
/// строки находят контрагента первички (регион дилера, прямой клиент, склад вне справочника); календарь — факт, рейс по графику, рейс не
/// состоялся; план месяца, план прошлого года для января и среднее; состав рейса — факт и рекомендация с учётом завода; «Производству»;
/// автозаказ «по графику»; сохранение графика с проверками. Сегодня — пятница 04.12.2026.
/// </summary>
public class ShipmentScheduleDbTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private static readonly DateTimeOffset Friday = new(2026, 12, 4, 3, 0, 0, TimeSpan.Zero); // 08:00 Ташкент

    private const long FactoryStock = 9_812_001, KhorazmStock = 9_812_002, BukharaStock = 9_812_003, AaaStock = 9_812_004;
    private const long Cake = 100; // «Кекс 1 кг» фикстуры: весовой, коробка 1 кг, продажи Хоразма в сентябре
    private const long MurodMarket = 9_812_501;

    private static async Task SeedAsync(OneBaseDbContext db, Guid khorazm)
    {
        db.LinkoStocks.AddRange(new LinkoStock { Id = FactoryStock, Name = "Завод" }, new LinkoStock { Id = KhorazmStock, Name = "Хоразм" },
            new LinkoStock { Id = BukharaStock, Name = "Бухоро" }, new LinkoStock { Id = AaaStock, Name = "AAA" });
        db.LinkoProductBalances.AddRange(
            new LinkoProductBalance { ProductId = Cake, StockId = FactoryStock, Balance = 3000 },
            new LinkoProductBalance { ProductId = Cake, StockId = KhorazmStock, Balance = 50 },
            new LinkoProductBalance { ProductId = Cake, StockId = BukharaStock, Balance = 10 });

        var id = 9_812_100L;
        void Transfer(long from, long to, DateOnly day, decimal kg)
        {
            var t = new LinkoStockTransfer
            {
                Id = id++, Status = "accepted", FromStockId = from, ToStockId = to, CreatedAt = day.ToDateTime(new TimeOnly(9, 0)), CreatedDate = day,
                DeliveryDate = day, TotalWeight = kg, TotalPrice = kg * 30_000,
            };
            db.LinkoStockTransfers.Add(t);
            db.LinkoStockTransferLines.Add(new LinkoStockTransferLine { Id = id++, TransferId = t.Id, ProductId = Cake, Amount = kg, TotalWeight = kg, Price = 30_000, TotalPrice = kg * 30_000 });
        }

        Transfer(FactoryStock, KhorazmStock, new DateOnly(2026, 11, 24), 4000); // Вт — машина на день раньше рейса среды 25.11
        // Сб 28.11 — рейс по графику, отгрузки нет ни в этот день, ни на следующий: «не состоялся».
        Transfer(FactoryStock, KhorazmStock, new DateOnly(2026, 12, 2), 5362.4m); // Ср
        Transfer(KhorazmStock, FactoryStock, new DateOnly(2026, 12, 3), 34); // возврат на завод
        Transfer(FactoryStock, AaaStock, new DateOnly(2026, 12, 1), 500); // «AAA» — склад вне справочника регионов

        // Прямой клиент завода «Мурод бозор/Д63» (точка «Murod D/63» филиала «Завод»): плана нет — среднее за 6 месяцев.
        db.LinkoMarkets.Add(new LinkoMarket { Id = MurodMarket, Name = "Murod D/63", MarketTypeName = "Оптовая торговля", BranchId = 4, BranchName = "Завод" });
        db.LinkoOrders.Add(new LinkoOrder
        {
            Id = MurodMarket, CreatedAt = new DateTime(2026, 11, 10, 8, 0, 0), CreatedDate = new DateOnly(2026, 11, 10), AcceptedAt = new DateTime(2026, 11, 10, 18, 0, 0),
            AcceptedDate = new DateOnly(2026, 11, 10), Status = "delivered", MarketId = MurodMarket, BranchId = 4, BranchName = "Завод", AgentId = 70,
            TotalWeight = 900, TotalPrice = 900 * 30_000,
        });
        db.LinkoOrderLines.Add(new LinkoOrderLine { Id = MurodMarket, OrderId = MurodMarket, ProductId = Cake, Amount = 900, Price = 30_000, TotalPrice = 900 * 30_000, TotalWeight = 900 });

        // План первички Хоразма: декабрь 2026 — как в «Полевом контроле»; январь 2026 — для января 2027 (плана ещё нет).
        db.SalesRegionPlans.AddRange(
            new SalesRegionPlan { RegionId = khorazm, Kind = PlanKind.Primary, Year = 2026, Month = 12, PlanKg = 35_230 },
            new SalesRegionPlan { RegionId = khorazm, Kind = PlanKind.Primary, Year = 2026, Month = 1, PlanKg = 17_330 });
        await db.SaveChangesAsync();
    }

    [PostgresFact]
    public async Task Schedule_shows_fact_missed_and_planned_trips_composes_trips_and_feeds_the_autoorder()
    {
        fixture.Clock.Now = Friday;
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        var service = sp.GetRequiredService<ShipmentScheduleService>();

        // Миграция: график «Полевого контроля» от 25.11.2026 — 22 дилера.
        Assert.Equal(22, await db.SalesDealerSchedules.CountAsync());
        await SeedAsync(db, fixture.KhorazmId);
        sp.GetRequiredService<SalesCacheSignal>().InvalidateHistory();

        var december = await service.GetAsync(null, null);
        Assert.Equal((2026, 12, true), (december.Year, december.Month, december.IsCurrentMonth));
        Assert.Equal(new DateOnly(2026, 12, 4), december.Today);
        Assert.Equal([(2026, 11), (2026, 12), (2027, 1)], december.Months.Select(m => (m.Year, m.Month)).ToArray());

        var khorazm = december.Dealers.Single(d => d.Name == "Дилер Хоразм");
        Assert.Equal((ShipmentBindings.Region, "Дилер Хоразм", true), (khorazm.Binding, khorazm.PartyName, khorazm.HasStock));
        Assert.Equal((35_230m, ShipmentPlanSources.Plan, 4050m), (khorazm.PlanKg, khorazm.PlanSource, khorazm.TripKg));
        Assert.Equal(5328.4m, khorazm.FactKg); // 5362,4 − возврат 34
        Assert.Equal(8, khorazm.TripsLeft); // 5, 9, 12, 16, 19, 23, 26, 30 декабря
        Assert.Equal(32_400m, khorazm.ScheduledKg);
        Assert.Equal(35_230m - 5328.4m, khorazm.RestKg);
        Assert.Equal(new DateOnly(2026, 12, 5), khorazm.NextTrip);
        Assert.Equal(new DateOnly(2026, 12, 2), khorazm.LastShipment);
        Assert.Equal([(2, ShipmentCellKinds.Fact), (3, ShipmentCellKinds.Fact), (5, ShipmentCellKinds.Plan)], khorazm.Cells.Take(3).Select(c => (c.Day, c.Kind)).ToArray());
        Assert.Equal(-34m, khorazm.Cells[1].Kg);

        Assert.Equal(ShipmentBindings.Client, december.Dealers.Single(d => d.Name == "Мурод бозор/Д63").Binding);
        var murod = december.Dealers.Single(d => d.Name == "Мурод бозор/Д63");
        Assert.Equal((900m, true, ShipmentPlanSources.Average), (murod.PlanKg, murod.PlanIsAverage, murod.PlanSource));
        Assert.Null(murod.Execution); // среднее — без процента и не в итогах
        var aaa = december.Dealers.Single(d => d.Name == "Дилер ААА");
        Assert.Equal((ShipmentBindings.Stock, 500m), (aaa.Binding, aaa.FactKg));
        Assert.Equal(ShipmentBindings.Region, december.Dealers.Single(d => d.Name == "Дилер Бухоро").Binding);
        Assert.Equal(ShipmentBindings.None, december.Dealers.Single(d => d.Name == "Дилер Самарканд").Binding);
        Assert.Contains(december.Notes, n => n.Contains("Дилер Самарканд"));
        Assert.Equal(35_230m, december.Totals.PlanKg); // только Хоразм с настоящим планом
        Assert.Equal(1, december.Totals.AverageDealers);

        // Дни: воскресенья без отгрузок не показываются; итог дня — факт + график.
        Assert.DoesNotContain(december.Days, d => d.Date == new DateOnly(2026, 12, 6));
        Assert.Equal(4050m, december.Days.Single(d => d.Day == 5).PlanKg);

        // Ноябрь: 24.11 — факт (машина на день раньше рейса 25.11 — он состоялся), 28.11 — рейс не состоялся (ни в этот, ни в соседние дни
        // отгрузки нет).
        var november = await service.GetAsync(2026, 11);
        var khorazmNov = november.Dealers.Single(d => d.Name == "Дилер Хоразм");
        Assert.Equal([(24, ShipmentCellKinds.Fact), (28, ShipmentCellKinds.Missed)], khorazmNov.Cells.Select(c => (c.Day, c.Kind)).ToArray());
        Assert.Equal(0, khorazmNov.TripsLeft);

        // Январь 2027: плана нет — план января 2026 (как в «Полевом контроле»: 17 330 ÷ 8,67 = 2 000 кг на рейс).
        var january = await service.GetAsync(2027, 1);
        var khorazmJan = january.Dealers.Single(d => d.Name == "Дилер Хоразм");
        Assert.Equal((ShipmentPlanSources.LastYear, 2000m, 9), (khorazmJan.PlanSource, khorazmJan.TripKg, khorazmJan.TripsLeft));

        // Окно плана — 8 дней с сегодня: Хоразм 5 и 9 декабря, «Мурод бозор» — Пн, Ср, Пт.
        Assert.Equal(new DateOnly(2026, 12, 4), december.Production.From);
        Assert.Equal(new DateOnly(2026, 12, 11), december.Production.To);
        Assert.Contains(december.Upcoming, d => d.Date == new DateOnly(2026, 12, 5) && d.Trips.Any(t => t.Dealer == "Дилер Хоразм" && t.Kg == 4050 && t.First));
        Assert.Contains(december.Upcoming, d => d.Date == new DateOnly(2026, 12, 9) && d.Trips.Any(t => t.Dealer == "Дилер Хоразм" && !t.First));
        var cake = december.Production.Items.Single(i => i.ProductId == Cake);
        Assert.Equal(3000m, cake.FactoryKg);
        Assert.True(cake.NeedKg >= 8100, $"нужно {cake.NeedKg}"); // два рейса Хоразма целиком — кекс у него единственный продающийся товар
        Assert.Equal(cake.NeedKg - 3000, cake.ShortKg);
        Assert.True(cake.LoadedKg <= 3000);

        // Состав рейса: прошедший день — факт; рейс в окне — с учётом завода; дальний — без него; в воскресенье рейса нет.
        var fact = await service.TripAsync(khorazm.Id, new DateOnly(2026, 12, 2));
        Assert.Equal((ShipmentCellKinds.Fact, 5362.4m, 0m), (fact!.Kind, fact.SaleKg, fact.ReturnKg));
        var back = await service.TripAsync(khorazm.Id, new DateOnly(2026, 12, 3));
        Assert.Equal(-34m, back!.ReturnKg);
        var next = await service.TripAsync(khorazm.Id, new DateOnly(2026, 12, 5));
        Assert.Equal((ShipmentCellKinds.Plan, true, 4050m), (next!.Kind, next.FactoryChecked, next.PlanKg));
        Assert.Equal(Cake, next.Lines.Single().ProductId);
        Assert.True(next.SaleKg is > 0 and <= 3000, $"в рейс {next.SaleKg}");
        Assert.NotNull(next.RegionId);
        var later = await service.TripAsync(khorazm.Id, new DateOnly(2026, 12, 16));
        Assert.Equal((false, ShipmentFillModes.Share, 4050m), (later!.FactoryChecked, later.Mode, later.SaleKg));
        Assert.Null(await service.TripAsync(khorazm.Id, new DateOnly(2026, 12, 6)));

        // Рейс не состоялся: после 28.11 отгрузка 02.12 была — состава нет; рейс субботы 05.12, если сегодня понедельник 07.12, — после него
        // отгрузок не было: состав, если машина поедет сейчас (как ближайший рейс, без учёта завода), и склад региона для акта.
        var gone = await service.TripAsync(khorazm.Id, new DateOnly(2026, 11, 28));
        Assert.Equal((ShipmentCellKinds.Missed, 0), (gone!.Kind, gone.Lines.Count));
        fixture.Clock.Now = Friday.AddDays(3);
        try
        {
            var missed = await service.TripAsync(khorazm.Id, new DateOnly(2026, 12, 5));
            Assert.Equal((ShipmentCellKinds.Missed, false, true, 4050m), (missed!.Kind, missed.FactoryChecked, missed.First, missed.PlanKg));
            Assert.Equal(Cake, missed.Lines.Single().ProductId);
            Assert.True(missed.SaleKg is > 0 and <= 4050, $"в рейс {missed.SaleKg}");
            Assert.Equal(next.RegionId, missed.RegionId);
        }
        finally
        {
            fixture.Clock.Now = Friday;
        }

        // Автозаказ «по графику»: ближайший рейс Хоразма; у Бухоро плана и истории нет — рейсов нет.
        var order = await service.AutoOrderAsync(fixture.KhorazmId.ToString());
        Assert.NotNull(order.Trip);
        Assert.Equal((new DateOnly(2026, 12, 5), 4050m, true), (order.Trip!.Date, order.Trip.PlanKg, order.Trip.FactoryChecked));
        Assert.Equal((int)next.SaleKg, order.Trip.Boxes[Cake]);
        Assert.Equal(35_230m, order.Trip.MonthPlanKg);
        Assert.Equal(8, order.Trip.TripsLeft);
        var bukhara = await service.AutoOrderAsync(fixture.BukharaId.ToString());
        Assert.Equal(AutoOrderTripMissing.NoTrips, bukhara.TripMissing);

        // План на декабрь у Бухоро не загружен, ноябрьский есть — берётся он, как в «Полевом контроле» (сверено 05.12.2026: «план мес. 12» там —
        // план ноября; 30 210 ÷ 4,33 = 6 950 кг на рейс). Это настоящий план: в итогах, без «≈».
        db.SalesRegionPlans.Add(new SalesRegionPlan { RegionId = fixture.BukharaId, Kind = PlanKind.Primary, Year = 2026, Month = 11, PlanKg = 30_210 });
        await db.SaveChangesAsync();
        var withNovember = await service.GetAsync(null, null);
        var mehriddin = withNovember.Dealers.Single(d => d.Name == "Дилер Бухоро");
        Assert.Equal((30_210m, ShipmentPlanSources.LastPlan, 11, false, 6950m),
            (mehriddin.PlanKg, mehriddin.PlanSource, mehriddin.PlanFromMonth, mehriddin.PlanIsAverage, mehriddin.TripKg));
        Assert.Equal(35_230m + 30_210m, withNovember.Totals.PlanKg);
        Assert.Equal((ShipmentPlanSources.Plan, (int?)null), (withNovember.Dealers.Single(d => d.Name == "Дилер Хоразм").PlanSource,
            withNovember.Dealers.Single(d => d.Name == "Дилер Хоразм").PlanFromMonth));
        var bukharaTrip = (await service.AutoOrderAsync(fixture.BukharaId.ToString())).Trip;
        Assert.NotNull(bukharaTrip);
        Assert.Equal((ShipmentPlanSources.LastPlan, 11, 30_210m, 6950m), (bukharaTrip!.PlanSource, bukharaTrip.PlanFromMonth, bukharaTrip.MonthPlanKg, bukharaTrip.PlanKg));

        // Настройка: контрагенты всех трёх видов; ошибки — понятным текстом, ничего не сохраняется; сохранение заменяет график.
        var setup = await service.SetupAsync();
        Assert.Contains(setup.Counterparties, c => c.Kind == ShipmentBindings.Region && c.Key == "Хоразм" && c.Name == "Дилер Хоразм");
        Assert.Contains(setup.Counterparties, c => c.Kind == ShipmentBindings.Client && c.Key == "Мурод бозор/Д63");
        Assert.Contains(setup.Counterparties, c => c.Kind == ShipmentBindings.Stock && c.Key == "AAA");
        var dup = await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(new ShipmentScheduleSave([
            new(null, "Один", "Хоразм", [2], null, null, null), new(null, "Два", "хоразм", [5], null, null, null)])));
        Assert.Contains("дважды", dup.Message);
        var slot = await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(new ShipmentScheduleSave([new(null, "Один", "Хоразм", [24], null, null, null)])));
        Assert.Contains("от 0 до 23", slot.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(new ShipmentScheduleSave([new(null, "Один", "Хоразм", [2], 9000, 5000, null)])));
        Assert.Equal(22, await db.SalesDealerSchedules.CountAsync());

        var keep = setup.Rows.Single(r => r.Counterparty == "Хоразм");
        var saved = await service.SaveAsync(new ShipmentScheduleSave([
            new(keep.Id, "Дилер Хоразм", "Хоразм", [0, 2, 2, 4], 3000, 9000, "Исузу 9 т")]));
        var row = Assert.Single(saved.Rows);
        Assert.Equal((keep.Id, 3000m, 9000m, ShipmentBindings.Region), (row.Id, row.TruckMinKg, row.TruckMaxKg, row.Binding));
        Assert.Equal([0, 2, 4], row.Slots.ToArray());
        Assert.Equal(AutoOrderTripMissing.NotInSchedule, (await service.AutoOrderAsync(fixture.BukharaId.ToString())).TripMissing);
    }
}
