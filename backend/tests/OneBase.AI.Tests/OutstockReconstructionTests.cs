using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OneBase.Application.Sales;
using OneBase.Application.Sales.Stock;
using OneBase.Domain.Sales;
using OneBase.Infrastructure.Persistence;

namespace OneBase.AI.Tests;

/// <summary>
/// Остаток дилера по дням назад от снимка (аутсток и поправка скорости «Рек. остатка») на PostgreSQL. Как в сверке с «Полевым
/// контролем» (Хоразм, товар 039): возврат магазина после месяца и приход, принятый на день позже выдачи, скрывали дни без товара.
/// Учитываются: возвраты магазинов дилеру, приход в день приёмки, перемещения дилера другому дилеру.
/// </summary>
public class OutstockReconstructionTests(DataManagerDb fixture) : IClassFixture<DataManagerDb>
{
    private const long Base = 8_100_000;

    [PostgresFact]
    public async Task Store_returns_receipts_on_acceptance_and_dealer_transfers_reveal_days_without_stock()
    {
        await fixture.ResetAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        var saved = await SeedAsync(db);
        try
        {
            sp.GetRequiredService<SalesCacheSignal>().Invalidate();

            var outs = await sp.GetRequiredService<OutstockService>().BaseAsync(2026, 9);
            var pair = Assert.Single(outs.Pairs, p => p.ProductId == Base + 10);
            // Назад от 100 кг: 1.10 продали 20 и вернули 20 → 100; 21.09 приняли 100 → утром 0; 10.09 отдали соседу 30 → утром 30; 1.09 продали 50 → 80.
            // Без товара — с 11.09 по 21.09: 11 дней. Раньше (без возврата, с приходом в день выдачи и без перемещения) — ни одного.
            Assert.Equal(11, pair.ZeroDays);
            Assert.Equal("111111111100000000000111111111", pair.Days);
        }
        finally
        {
            await CleanupAsync(db, saved);
        }
    }

    /// <summary>
    /// Склад завода по своим утренним снимкам (StockMornings). На заводе сейчас 200 кг, из движений — только отгрузка дилеру 20.09:
    /// ходом назад завод «полон» весь сентябрь, и все 11 дней без товара у дилера — его недовоз. Снимки показали: утром 15 и 16.09 на
    /// заводе пусто, 18.09 — 200 кг (выпуск, которого в перемещениях нет). От пустого утра ход назад идёт от нуля — с 11 по 18.09 потеря
    /// завода (18.09 — ещё в окне двух дней после пустого 16.09), 19–21.09 — дилера.
    /// </summary>
    [PostgresFact]
    public async Task Morning_snapshots_of_the_factory_stock_move_days_without_stock_to_the_factory()
    {
        await fixture.ResetAsync();
        using var scope = fixture.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OneBaseDbContext>();
        var saved = await SeedAsync(db);
        try
        {
            db.LinkoProductBalances.Add(new LinkoProductBalance { ProductId = Base + 10, StockId = Base + 3, Balance = 400 });
            await db.SaveChangesAsync();
            sp.GetRequiredService<SalesCacheSignal>().Invalidate();
            var service = sp.GetRequiredService<OutstockService>();

            var before = Assert.Single((await service.BaseAsync(2026, 9)).Pairs, p => p.ProductId == Base + 10);
            Assert.Equal((11, 11, 0), (before.ZeroDays, before.DealerDays, before.FactoryDays));

            // Записанные утра: 15 и 16.09 — товара на заводе нет (в дне есть только строка склада дилера), 18.09 — 400 шт. на заводе.
            var at = new DateTimeOffset(2026, 9, 15, 0, 20, 0, StockSnapshotBuilder.CompanyOffset).ToUniversalTime();
            db.SalesStockMornings.AddRange(
                new SalesStockMorning { Date = new DateOnly(2026, 9, 15), StockId = Base + 1, ProductId = Base + 10, Pieces = 0.5m, TakenAt = at },
                new SalesStockMorning { Date = new DateOnly(2026, 9, 16), StockId = Base + 1, ProductId = Base + 10, Pieces = 0.5m, TakenAt = at.AddDays(1) },
                new SalesStockMorning { Date = new DateOnly(2026, 9, 18), StockId = Base + 3, ProductId = Base + 10, Pieces = 400, TakenAt = at.AddDays(3) });
            await db.SaveChangesAsync();
            sp.GetRequiredService<SalesCacheSignal>().Invalidate();

            var outs = await service.BaseAsync(2026, 9);
            var pair = Assert.Single(outs.Pairs, p => p.ProductId == Base + 10);
            Assert.Equal(3, outs.FactoryHistoryDays);
            Assert.Equal("111111111100000000000111111111", pair.Days); // дилер — тот же ход назад, снимки его не трогают
            Assert.Equal((11, 3, 8), (pair.ZeroDays, pair.DealerDays, pair.FactoryDays));
        }
        finally
        {
            await db.SalesStockMornings.Where(m => m.ProductId == Base + 10).ExecuteDeleteAsync();
            await CleanupAsync(db, saved);
        }
    }

    /// <summary>
    /// Утренний снимок пишется первой загрузкой остатков за день до Sales:StockMorningUntilHour по Ташкенту, один раз в день, только
    /// ненулевые остатки; снимки старше Sales:StockMorningKeepDays удаляются.
    /// </summary>
    [PostgresFact]
    public async Task Morning_snapshot_is_written_once_a_day_before_the_hour_and_old_days_are_pruned()
    {
        await fixture.ResetAsync();
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OneBaseDbContext>();
        try
        {
            db.LinkoProductBalances.AddRange(
                new LinkoProductBalance { ProductId = Base + 10, StockId = Base + 1, Balance = 120 },
                new LinkoProductBalance { ProductId = Base + 11, StockId = Base + 3, Balance = 7.5m },
                new LinkoProductBalance { ProductId = Base + 12, StockId = Base + 3, Balance = 0 });
            db.SalesStockMornings.Add(new SalesStockMorning { Date = new DateOnly(2025, 1, 1), StockId = Base + 1, ProductId = Base + 10, Pieces = 1, TakenAt = DateTimeOffset.UnixEpoch });
            await db.SaveChangesAsync();
            var nonZero = await db.LinkoProductBalances.CountAsync(b => b.Balance != 0);
            var options = new SalesOptions();

            // 10:00 по Ташкенту — уже не утро: не пишется.
            Assert.Equal(0, await StockMornings.RecordAsync(db, options, new DateTimeOffset(2026, 10, 3, 10, 0, 0, StockSnapshotBuilder.CompanyOffset), default));

            // 00:20 по Ташкенту (19:20 UTC накануне) — утро 3 октября: все ненулевые остатки; второй раз за день — ничего.
            var night = new DateTimeOffset(2026, 10, 2, 19, 20, 0, TimeSpan.Zero);
            Assert.Equal(nonZero, await StockMornings.RecordAsync(db, options, night, default));
            Assert.Equal(0, await StockMornings.RecordAsync(db, options, night.AddMinutes(30), default));

            var day = new DateOnly(2026, 10, 3);
            Assert.Equal(nonZero, await db.SalesStockMornings.CountAsync(m => m.Date == day));
            Assert.False(await db.SalesStockMornings.AnyAsync(m => m.ProductId == Base + 12));
            Assert.False(await db.SalesStockMornings.AnyAsync(m => m.Date == new DateOnly(2025, 1, 1))); // старше 400 дней

            var series = await StockMornings.LoadAsync(db, Base + 3, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 5), default);
            Assert.Equal(new[] { day }, series.Days);
            Assert.Equal(7.5m, series.PiecesOf(day, Base + 11));
            Assert.Equal(0m, series.PiecesOf(day, Base + 10)); // на заводе этого товара нет — ноль
            Assert.Null(series.PiecesOf(new DateOnly(2026, 10, 2), Base + 11)); // день не записан

            // Выключено (час меньше 0) — не пишется.
            Assert.Equal(0, await StockMornings.RecordAsync(db, new SalesOptions { StockMorningUntilHour = -1 }, night.AddDays(1), default));
        }
        finally
        {
            await db.SalesStockMornings.ExecuteDeleteAsync();
            await db.LinkoProductBalances.Where(b => b.ProductId >= Base + 10 && b.ProductId < Base + 20).ExecuteDeleteAsync();
            await fixture.ResetAsync();
        }
    }

    /// <summary>
    /// Сценарий сверки (Хоразм, товар 039): снимок 2 октября 10:00 по Ташкенту, у дилера 200 шт. (100 кг) товара по 0,5 кг (веса — выше
    /// порога «в нуле» 10 кг); продажи, возврат магазина, приход с завода с приёмкой на день позже и перемещение соседнему дилеру.
    /// Возвращает прежние даты синхронизации — их вернёт CleanupAsync.
    /// </summary>
    private static async Task<Dictionary<string, DateTimeOffset?>> SeedAsync(OneBaseDbContext db)
    {
        var states = await db.LinkoSyncStates.Where(s => s.Entity == "product_balances" || s.Entity == "orders").ToListAsync();
        var saved = states.ToDictionary(s => s.Entity, s => s.LastSuccessAt);
        var snapshot = new DateTimeOffset(2026, 10, 2, 5, 0, 0, TimeSpan.Zero);
        foreach (var entity in new[] { "product_balances", "orders" })
        {
            var state = states.FirstOrDefault(s => s.Entity == entity);
            if (state is null)
            {
                db.LinkoSyncStates.Add(new LinkoSyncState { Entity = entity, LastSuccessAt = snapshot });
            }
            else
            {
                state.LastSuccessAt = snapshot;
            }
        }

        db.SalesRegions.Add(new SalesRegion { Name = "Сверкаобод", LinkoBranchId = 7001 });
        db.SalesRegions.Add(new SalesRegion { Name = "Соседобод", LinkoBranchId = 7002 });
        db.LinkoStocks.AddRange(
            new LinkoStock { Id = Base + 1, Name = "Сверкаобод" },
            new LinkoStock { Id = Base + 2, Name = "Соседобод" },
            new LinkoStock { Id = Base + 3, Name = "Завод" });
        db.LinkoProducts.Add(new LinkoProduct { Id = Base + 10, Name = "039 Шоколад проверочный", Code = "T-039" });
        db.LinkoProductBalances.Add(new LinkoProductBalance { ProductId = Base + 10, StockId = Base + 1, Balance = 200 });

        // Продажи магазинам: 1.09 — 50 кг, 1.10 — 20 кг; 1.10 магазин вернул 20 кг.
        Order(db, DataManagerDb.FakeLinkoIds + 81, new DateTime(2026, 9, 1, 10, 0, 0), 100, 50);
        Order(db, DataManagerDb.FakeLinkoIds + 82, new DateTime(2026, 10, 1, 12, 0, 0), 40, 20);
        db.LinkoOrderReturns.Add(new LinkoOrderReturn
        {
            Id = Base + 20, CreatedDate = new DateOnly(2026, 10, 1), Status = "delivered", BranchId = 7001, BranchName = "Сверкаобод", TotalWeight = 20,
            Lines = [new LinkoOrderReturnLine { Id = Base + 21, ReturnId = Base + 20, ProductId = Base + 10, Amount = 40, TotalWeight = 20 }],
        });

        // Завод → дилер: выдано 20.09 в 15:00, принято 21.09 в 10:00 — 100 кг. Дилер → соседний дилер: 10.09 — 30 кг.
        Transfer(db, Base + 30, Base + 3, Base + 1, new DateTime(2026, 9, 20, 15, 0, 0), new DateTime(2026, 9, 21, 10, 0, 0), 200, 100);
        Transfer(db, Base + 31, Base + 1, Base + 2, new DateTime(2026, 9, 10, 9, 0, 0), new DateTime(2026, 9, 10, 18, 0, 0), 60, 30);
        await db.SaveChangesAsync();
        return saved;
    }

    private async Task CleanupAsync(OneBaseDbContext db, Dictionary<string, DateTimeOffset?> saved)
    {
        await db.LinkoStockTransferLines.Where(l => l.TransferId >= Base && l.TransferId < Base + 100).ExecuteDeleteAsync();
        await db.LinkoStockTransfers.Where(t => t.Id >= Base && t.Id < Base + 100).ExecuteDeleteAsync();
        await db.LinkoOrderReturnLines.Where(l => l.ReturnId >= Base && l.ReturnId < Base + 100).ExecuteDeleteAsync();
        await db.LinkoOrderReturns.Where(r => r.Id >= Base && r.Id < Base + 100).ExecuteDeleteAsync();
        await db.LinkoProductBalances.Where(b => b.ProductId == Base + 10).ExecuteDeleteAsync();
        await db.LinkoProducts.Where(p => p.Id == Base + 10).ExecuteDeleteAsync();
        await db.LinkoStocks.Where(s => s.Id >= Base && s.Id < Base + 100).ExecuteDeleteAsync();
        foreach (var (entity, at) in saved)
        {
            await db.LinkoSyncStates.Where(s => s.Entity == entity).ExecuteUpdateAsync(u => u.SetProperty(s => s.LastSuccessAt, at));
        }

        await fixture.ResetAsync();
    }

    private static void Order(OneBaseDbContext db, long id, DateTime accepted, decimal amount, decimal kg)
    {
        db.LinkoOrders.Add(new LinkoOrder
        {
            Id = id, CreatedAt = accepted.AddHours(-2), CreatedDate = DateOnly.FromDateTime(accepted), Status = "delivered", BranchId = 7001, BranchName = "Сверкаобод",
            AcceptedAt = accepted, AcceptedDate = DateOnly.FromDateTime(accepted), TotalWeight = kg, TotalPrice = kg * 10_000,
        });
        db.LinkoOrderLines.Add(new LinkoOrderLine { Id = id, OrderId = id, ProductId = Base + 10, Amount = amount, TotalWeight = kg, TotalPrice = kg * 10_000 });
    }

    private static void Transfer(OneBaseDbContext db, long id, long from, long to, DateTime given, DateTime accepted, decimal amount, decimal kg)
    {
        db.LinkoStockTransfers.Add(new LinkoStockTransfer
        {
            Id = id, Status = "accepted", FromStockId = from, ToStockId = to, CreatedAt = given.AddDays(-1), CreatedDate = DateOnly.FromDateTime(given.AddDays(-1)),
            GivenAt = given, AcceptedAt = accepted,
        });
        db.LinkoStockTransferLines.Add(new LinkoStockTransferLine { Id = id, TransferId = id, ProductId = Base + 10, Amount = amount, TotalWeight = kg });
    }
}
