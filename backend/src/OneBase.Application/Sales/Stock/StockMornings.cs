using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Domain.Sales;

namespace OneBase.Application.Sales.Stock;

/// <summary>Утренние остатки одного склада за период: Days — записанные дни (по любому складу), Pieces — штуки товара по дням; товара нет в дне — ноль.</summary>
public sealed record StockMorningSeries(IReadOnlySet<DateOnly> Days, IReadOnlyDictionary<(DateOnly Date, long ProductId), decimal> Pieces)
{
    public static readonly StockMorningSeries Empty = new(new HashSet<DateOnly>(), new Dictionary<(DateOnly, long), decimal>());

    /// <summary>Штуки товара утром дня; null — день не записан.</summary>
    public decimal? PiecesOf(DateOnly date, long productId) => Days.Contains(date) ? Pieces.GetValueOrDefault((date, productId)) : null;
}

/// <summary>
/// Своя история остатков (sales.StockMornings): Linko помнит остаток только «на сейчас», поэтому утром каждого дня OneBase копирует
/// остатки себе. Аутсток по этим утрам восстанавливает склад завода по дням точнее, чем ходом назад от снимка: выпуск продукции
/// в перемещения не попадает, и без опор завод в прошлые дни выходил полнее, чем был.
/// </summary>
public static class StockMornings
{
    /// <summary>
    /// Записывает утро: остатки Linko (ненулевые) с датой по Ташкенту, если сейчас раньше Sales:StockMorningUntilHour и за этот день снимка
    /// ещё нет; заодно удаляет снимки старше Sales:StockMorningKeepDays. Пустые остатки не пишутся — пустой день значил бы «везде ноль».
    /// Возвращает число записанных строк (0 — не время, уже записано или нечего писать).
    /// </summary>
    public static async Task<int> RecordAsync(IAppDbContext db, SalesOptions options, DateTimeOffset now, CancellationToken ct)
    {
        if (options.StockMorningUntilHour < 0)
        {
            return 0;
        }

        var local = now.ToOffset(StockSnapshotBuilder.CompanyOffset);
        if (local.Hour >= options.StockMorningUntilHour)
        {
            return 0;
        }

        var date = DateOnly.FromDateTime(local.DateTime);
        if (await db.SalesStockMornings.AnyAsync(m => m.Date == date, ct))
        {
            return 0;
        }

        var rows = await db.LinkoProductBalances.AsNoTracking()
            .Where(b => b.Balance != 0)
            .Select(b => new { b.StockId, b.ProductId, b.Balance })
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return 0;
        }

        db.SalesStockMornings.AddRange(rows.Select(r => new SalesStockMorning
        {
            Date = date,
            StockId = r.StockId,
            ProductId = r.ProductId,
            Pieces = r.Balance,
            TakenAt = now.ToUniversalTime(),
        }));
        await db.SaveChangesAsync(ct);

        var keepFrom = date.AddDays(-Math.Max(1, options.StockMorningKeepDays));
        await db.SalesStockMornings.Where(m => m.Date < keepFrom).ExecuteDeleteAsync(ct);
        return rows.Count;
    }

    /// <summary>Утра склада stockId с from по to включительно.</summary>
    public static async Task<StockMorningSeries> LoadAsync(IAppDbContext db, long stockId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var days = await db.SalesStockMornings.AsNoTracking()
            .Where(m => m.Date >= from && m.Date <= to)
            .Select(m => m.Date)
            .Distinct()
            .ToListAsync(ct);
        if (days.Count == 0)
        {
            return StockMorningSeries.Empty;
        }

        var pieces = await db.SalesStockMornings.AsNoTracking()
            .Where(m => m.StockId == stockId && m.Date >= from && m.Date <= to)
            .Select(m => new { m.Date, m.ProductId, m.Pieces })
            .ToListAsync(ct);
        return new StockMorningSeries(days.ToHashSet(), pieces.ToDictionary(p => (p.Date, p.ProductId), p => p.Pieces));
    }
}
