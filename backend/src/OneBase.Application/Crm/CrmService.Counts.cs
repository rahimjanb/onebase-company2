using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Domain.Crm;
using OneBase.Finance.Integration.Contracts;

namespace OneBase.Application.Crm;

/// <summary>
/// Пересчёт склада: дата и склад 1С, фактические остатки по товарам, сравнение с остатком 1С на ту же дату. Черновик показывает остаток 1С
/// «как сейчас в 1С»; при проведении остаток и себестоимость сохраняются в строках. Ведёт сотрудник с правом goods.manage.
/// </summary>
public sealed partial class CrmService
{
    private sealed record CountBook(decimal Qty, decimal? UnitCost);

    /// <summary>Остаток 1С и себестоимость единицы на дату пересчёта: проведённый — сохранённые, черновик — посчитанные сейчас.</summary>
    private async Task<Dictionary<string, CountBook>> CountBookAsync(CrmStockCount count, IReadOnlyCollection<CrmStockCountLine> lines, CancellationToken ct)
    {
        if (count.Status == CrmStockCountStatus.Done)
        {
            return lines.ToDictionary(l => l.ItemSourceId, l => new CountBook(l.BookQty ?? 0, l.UnitCost));
        }

        var (stock, _) = await StockAtAsync(count.Date, count.WarehouseSourceId, null, ct);
        var byItem = ByItem(stock);
        return lines.ToDictionary(l => l.ItemSourceId, l =>
            byItem.TryGetValue(l.ItemSourceId, out var q) ? new CountBook(q.Qty, q.Qty > 0 ? Math.Round(q.Value / q.Qty, 4) : null) : new CountBook(0, null));
    }

    private static decimal? Diff(CrmStockCountLine line, CountBook book) => line.Counted is { } c ? c - book.Qty : null;

    private async Task<GoodsCountRow> CountRowAsync(CrmStockCount count, IReadOnlyCollection<CrmStockCountLine> lines, Dictionary<string, CountBook> book, CancellationToken ct)
    {
        var diffs = lines.Select(l => (Diff: Diff(l, book[l.ItemSourceId]), book[l.ItemSourceId].UnitCost)).Where(x => x.Diff is not null and not 0).ToList();
        var warehouse = count.WarehouseSourceId is { } w
            ? await db.OneCReferences.AsNoTracking().Where(r => r.SourceEntityId == w && r.SourceEntityType == OneCEntityTypes.Warehouse).Select(r => r.Name).FirstOrDefaultAsync(ct) ?? w
            : null;
        var users = new[] { count.CreatedById, count.CompletedById, count.RecordedById }.Where(x => x != null).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => users.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        CrmRef? User(Guid? id) => id is { } x && names.TryGetValue(x, out var n) ? new CrmRef(x, n) : null;
        return new GoodsCountRow(count.Id, count.Date, count.WarehouseSourceId, warehouse, count.Status.ToString(), lines.Count, lines.Count(l => l.Counted is not null),
            diffs.Count, Math.Round(diffs.Where(x => x.Diff < 0).Sum(x => -x.Diff!.Value * (x.UnitCost ?? 0)), 2),
            Math.Round(diffs.Where(x => x.Diff > 0).Sum(x => x.Diff!.Value * (x.UnitCost ?? 0)), 2),
            User(count.CreatedById), count.CreatedAt, count.CompletedAt, User(count.CompletedById), count.Comment, count.RecordedAt, User(count.RecordedById));
    }

    public async Task<PageResult<GoodsCountRow>> SearchCountsAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        var q = db.CrmStockCounts.AsNoTracking().Include(x => x.Lines).AsQueryable();
        if (Parse<CrmStockCountStatus>(status, "Статус") is { } st)
        {
            q = q.Where(x => x.Status == st);
        }

        var total = await q.CountAsync(ct);
        pageSize = Math.Clamp(pageSize, 5, 100);
        page = Math.Max(page, 1);
        var counts = await q.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var rows = new List<GoodsCountRow>();
        foreach (var count in counts)
        {
            var lines = count.Lines.ToList();
            rows.Add(await CountRowAsync(count, lines, await CountBookAsync(count, lines, ct), ct));
        }

        return new PageResult<GoodsCountRow>(rows, total, page, pageSize);
    }

    public async Task<GoodsCountCard> GetCountAsync(GoodsContext ctx, Guid id, CancellationToken ct)
    {
        var count = await db.CrmStockCounts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Пересчёт не найден.");
        var lines = count.Lines.ToList();
        var book = await CountBookAsync(count, lines, ct);
        var ids = lines.Select(l => l.ItemSourceId).ToList();
        var items = (await db.OneCItems.AsNoTracking().Where(i => ids.Contains(i.SourceEntityId)).Select(i => new { i.SourceEntityId, i.Name, i.Code, i.Article, i.Unit, i.IsDeleted })
            .ToListAsync(ct)).GroupBy(i => i.SourceEntityId).ToDictionary(g => g.Key, g => g.OrderBy(i => i.IsDeleted).First());
        var result = lines.Select(l =>
            {
                var item = items.GetValueOrDefault(l.ItemSourceId);
                var b = book[l.ItemSourceId];
                var diff = Diff(l, b);
                return new GoodsCountLine(l.Id, l.ItemSourceId, item?.Name ?? l.ItemSourceId, item?.Code, item?.Article, item?.Unit, l.Counted, b.Qty, diff, b.UnitCost,
                    diff is { } d && b.UnitCost is { } c ? Math.Round(d * c, 2) : null, l.Note);
            })
            .OrderBy(l => l.Name).ThenBy(l => l.ItemId).ToList();
        return new GoodsCountCard(await CountRowAsync(count, lines, book, ct), result, ctx.Counts || ctx.Manages);
    }

    public async Task<Guid> CreateCountAsync(GoodsContext ctx, GoodsCountInput input, CancellationToken ct)
    {
        RequireCount(ctx);
        var date = input.Date ?? Today;
        if (date > Today)
        {
            throw new FieldValidationException("Дата пересчёта — не позже сегодняшнего дня.");
        }

        CheckDate(date, null, "Дата пересчёта");
        var warehouse = NullIfEmpty(input.WarehouseId);
        if (warehouse is not null && !await db.OneCReferences.AnyAsync(r => r.SourceEntityId == warehouse && r.SourceEntityType == OneCEntityTypes.Warehouse, ct))
        {
            throw new FieldValidationException("Склад 1С не найден.");
        }

        var count = new CrmStockCount { Date = date, WarehouseSourceId = warehouse, Comment = Text(input.Comment, 2000, "Комментарий"), CreatedById = ctx.UserId };
        if (input.Fill)
        {
            var (stock, _) = await StockAtAsync(date, warehouse, null, ct);
            var ids = ByItem(stock).Where(x => x.Value.Qty > 0).Select(x => x.Key).ToList();
            var existing = await db.OneCItems.AsNoTracking().Where(i => ids.Contains(i.SourceEntityId) && !i.IsGroup).Select(i => i.SourceEntityId).Distinct().ToListAsync(ct);
            foreach (var item in existing)
            {
                count.Lines.Add(new CrmStockCountLine { ItemSourceId = item });
            }
        }

        db.CrmStockCounts.Add(count);
        Audit(new CrmContext(ctx.UserId, ctx.Manages), "goods.count.create", "goods.count", count.Id, new { count.Date, Warehouse = warehouse, Lines = count.Lines.Count });
        await db.SaveChangesAsync(ct);
        return count.Id;
    }

    private async Task<CrmStockCount> DraftAsync(GoodsContext ctx, Guid id, CancellationToken ct)
    {
        RequireCount(ctx);
        var count = await db.CrmStockCounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Пересчёт не найден.");
        return count.Status == CrmStockCountStatus.Draft ? count : throw new FieldConflictException("Пересчёт проведён — сначала верните его в черновик.");
    }

    /// <summary>Строки пересчёта: посчитано и примечание (товар есть — меняются, нет — добавляется), убрать товары, комментарий.</summary>
    public async Task UpdateCountAsync(GoodsContext ctx, Guid id, GoodsCountLinesInput input, CancellationToken ct)
    {
        var count = await DraftAsync(ctx, id, ct);
        var lines = input.Lines ?? [];
        var ids = lines.Select(l => l.ItemId?.Trim() ?? throw new FieldValidationException("Укажите товар.")).ToList();
        if (ids.Count != ids.Distinct().Count())
        {
            throw new FieldValidationException("Товар указан дважды.");
        }

        var known = (await db.OneCItems.AsNoTracking().Where(i => ids.Contains(i.SourceEntityId) && !i.IsGroup).Select(i => i.SourceEntityId).ToListAsync(ct)).ToHashSet();
        foreach (var l in lines)
        {
            var itemId = l.ItemId!.Trim();
            if (l.Counted is < 0 or >= MaxValue)
            {
                throw new FieldValidationException("Посчитано: число от нуля.");
            }

            var line = count.Lines.FirstOrDefault(x => x.ItemSourceId == itemId);
            if (line is null)
            {
                if (!known.Contains(itemId))
                {
                    throw new FieldValidationException("Товар 1С не найден.");
                }

                line = new CrmStockCountLine { ItemSourceId = itemId, CountId = count.Id };
                db.CrmStockCountLines.Add(line);
            }

            line.Counted = l.Counted is { } c ? Math.Round(c, 3) : null;
            line.Note = Text(l.Note, 500, "Примечание");
        }

        foreach (var itemId in input.Remove ?? [])
        {
            if (count.Lines.FirstOrDefault(x => x.ItemSourceId == itemId) is { } line)
            {
                db.CrmStockCountLines.Remove(line);
            }
        }

        if (input.Comment is not null)
        {
            count.Comment = Text(input.Comment, 2000, "Комментарий");
        }

        count.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Провести: остаток 1С и себестоимость на дату сохраняются в строках; нужен хотя бы один посчитанный товар.</summary>
    public async Task CompleteCountAsync(GoodsContext ctx, Guid id, CancellationToken ct)
    {
        var count = await DraftAsync(ctx, id, ct);
        if (!count.Lines.Any(l => l.Counted is not null))
        {
            throw new FieldValidationException("Ничего не посчитано — введите фактический остаток хотя бы по одному товару.");
        }

        var book = await CountBookAsync(count, count.Lines.ToList(), ct);
        foreach (var line in count.Lines)
        {
            (line.BookQty, line.UnitCost) = (book[line.ItemSourceId].Qty, book[line.ItemSourceId].UnitCost);
        }

        count.Status = CrmStockCountStatus.Done;
        count.CompletedAt = clock.GetUtcNow();
        count.CompletedById = ctx.UserId;
        count.UpdatedAt = count.CompletedAt;
        var diffs = count.Lines.Count(l => l.Counted is { } c && c != l.BookQty);
        Audit(new CrmContext(ctx.UserId, ctx.Manages), "goods.count.complete", "goods.count", count.Id, new { count.Date, Lines = count.Lines.Count, Diffs = diffs });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Вернуть проведённый пересчёт в черновик: сохранённые остатки 1С сбрасываются, при показе снова считаются по 1С; отметка «Учтено в 1С»
    /// снимается (после нового проведения недостача будет другой).
    /// </summary>
    public async Task ReopenCountAsync(GoodsContext ctx, Guid id, CancellationToken ct)
    {
        RequireCount(ctx);
        var count = await db.CrmStockCounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Пересчёт не найден.");
        if (count.Status == CrmStockCountStatus.Draft)
        {
            return;
        }

        foreach (var line in count.Lines)
        {
            (line.BookQty, line.UnitCost) = (null, null);
        }

        (count.Status, count.CompletedAt, count.CompletedById, count.UpdatedAt) = (CrmStockCountStatus.Draft, null, null, clock.GetUtcNow());
        (count.RecordedAt, count.RecordedById) = (null, null);
        Audit(new CrmContext(ctx.UserId, ctx.Manages), "goods.count.reopen", "goods.count", count.Id, new { count.Date });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteCountAsync(GoodsContext ctx, Guid id, CancellationToken ct)
    {
        RequireCount(ctx);
        var count = await db.CrmStockCounts.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Пересчёт не найден.");
        db.CrmStockCounts.Remove(count);
        Audit(new CrmContext(ctx.UserId, ctx.Manages), "goods.count.delete", "goods.count", count.Id, new { count.Date, Status = count.Status.ToString() });
        await db.SaveChangesAsync(ct);
    }
}
