using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Application.Security;
using OneBase.Application.Work;
using OneBase.Domain.Crm;
using OneBase.Domain.Work;
using OneBase.Finance.Integration.Contracts;

namespace OneBase.Application.Crm;

/// <summary>Итог ежедневной проверки «Товаров»: заказов закрыто закупками 1С, товаров попало в «Заказать сейчас» (уведомлены), вышло из него.</summary>
public sealed record GoodsReminderResult(int Closed, int Alerts, int Recovered);

/// <summary>
/// Планирование «Товаров»: отметки «Заказано» (заказ поставщику уменьшает план, закупки 1С его гасят), недостача пересчёта, ещё не списанная
/// в 1С, продажи из файла, пока в 1С их нет, связь со складом OneBase по артикулу и ежедневные уведомления «пора заказать».
/// </summary>
public sealed partial class CrmService
{
    // ---------- Продажи из файла ----------

    /// <summary>Есть ли в 1С проведённые продажи: есть — продажи из файла не учитываются.</summary>
    private Task<bool> SalesFrom1CAsync(CancellationToken ct) =>
        db.OneCDocuments.AnyAsync(d => !d.IsDeleted && d.Posted && (d.Type == OneCDocumentTypes.Sale || d.Type == OneCDocumentTypes.SaleReturn), ct);

    /// <summary>Продажи для расхода берутся из файла: в 1С продаж нет, а из файла загружены — их период; иначе null.</summary>
    private async Task<GoodsFileSales?> FileSalesAsync(CancellationToken ct)
    {
        var file = db.CrmGoodsFileSales.AsNoTracking();
        if (!await file.AnyAsync(ct) || await SalesFrom1CAsync(ct))
        {
            return null;
        }

        return new GoodsFileSales(await file.MinAsync(x => x.Date, ct), await file.MaxAsync(x => x.Date, ct), await file.CountAsync(ct), await file.MaxAsync(x => x.LoadedAt, ct));
    }

    /// <summary>Продажи из файла как строки продаж (склада в файле нет — отбор по складу к ним не применяется; без выручки — не в средней цене).</summary>
    private IQueryable<SaleLine> FileSaleLines(DateOnly from, DateOnly to, string? only) =>
        db.CrmGoodsFileSales.AsNoTracking().Where(x => x.Date >= from && x.Date <= to && (only == null || x.ItemSourceId == only))
            .Select(x => new SaleLine { Item = x.ItemSourceId, Date = x.Date, Quantity = x.Quantity, Revenue = x.Revenue ?? 0, Priced = x.Revenue != null });

    private IQueryable<SaleLine> SalesQuery(bool fromFile, DateOnly from, DateOnly to, string? warehouse, string? only) =>
        fromFile ? FileSaleLines(from, to, only) : SaleLines(from, to, warehouse, only);

    /// <summary>
    /// На сколько месяцев делить продажи: из 1С — выбранный период; из файла — сколько месяцев периода файл покрывает (не меньше одного),
    /// иначе расход за неполный период занизился бы.
    /// </summary>
    private static decimal SalesMonths(GoodsFileSales? file, DateOnly today, int months)
    {
        if (file is null)
        {
            return months;
        }

        var from = file.From > today.AddMonths(-months).AddDays(1) ? file.From : today.AddMonths(-months).AddDays(1);
        var to = file.To < today ? file.To : today;
        var days = to.DayNumber - from.DayNumber + 1;
        return days <= 0 ? months : Math.Clamp(Math.Round(days / CrmGoodsMath.DaysPerMonth, 2), 1m, months);
    }

    // ---------- Заказано ----------

    private sealed record OpenOrder(Guid Id, string Item, decimal Quantity, decimal Outstanding, DateOnly OrderedOn, DateOnly? ExpectedOn);

    /// <summary>
    /// Открытые заказы и сколько по каждому ещё едет: закупки 1С после даты заказа гасят заказы товара по порядку (самый ранний — первым).
    /// Полученные заказы тоже «забирают» свои закупки (год до самого раннего открытого), чтобы одна закупка не закрыла два заказа; отменённые — нет.
    /// purchases — уже загруженные закупки (без возвратов), иначе читаются.
    /// </summary>
    private async Task<List<OpenOrder>> OutstandingOrdersAsync(string? only, IReadOnlyCollection<PurchaseLine>? purchases, CancellationToken ct)
    {
        var open = await db.CrmGoodsOrders.AsNoTracking().Where(o => o.Status == CrmGoodsOrderStatus.Open && (only == null || o.ItemSourceId == only))
            .Select(o => new { o.ItemSourceId, o.OrderedOn }).ToListAsync(ct);
        if (open.Count == 0)
        {
            return [];
        }

        var items = open.Select(o => o.ItemSourceId).Distinct().ToList();
        var since = open.Min(o => o.OrderedOn).AddYears(-1);
        var orders = await db.CrmGoodsOrders.AsNoTracking()
            .Where(o => o.Status != CrmGoodsOrderStatus.Cancelled && items.Contains(o.ItemSourceId) && o.OrderedOn >= since)
            .Select(o => new { o.Id, o.ItemSourceId, o.Quantity, o.OrderedOn, o.ExpectedOn, o.Status, o.CreatedAt }).ToListAsync(ct);
        var buys = purchases is not null && since >= Today.AddYears(-3)
            ? purchases.Where(p => !p.Return && p.Date >= since && items.Contains(p.Item)).ToList()
            : await PurchaseLines(since, only).Where(p => !p.Return && items.Contains(p.Item)).ToListAsync(ct);
        var byItem = buys.ToLookup(p => p.Item);
        var result = new List<OpenOrder>();
        foreach (var g in orders.GroupBy(o => o.ItemSourceId))
        {
            var list = g.OrderBy(o => o.OrderedOn).ThenBy(o => o.CreatedAt).ToList();
            var left = CrmGoodsMath.Outstanding(list.Select(o => (o.OrderedOn, o.Quantity)).ToList(), byItem[g.Key].Select(p => (p.Date, p.Quantity)));
            result.AddRange(list.Select((o, i) => (o, i)).Where(x => x.o.Status == CrmGoodsOrderStatus.Open)
                .Select(x => new OpenOrder(x.o.Id, x.o.ItemSourceId, x.o.Quantity, left[x.i], x.o.OrderedOn, x.o.ExpectedOn)));
        }

        return result;
    }

    /// <summary>Заказы товара для карточки: открытые (сколько ещё едет) и последние закрытые.</summary>
    private async Task<List<GoodsOrderRow>> GoodsOrdersAsync(string itemId, CancellationToken ct)
    {
        var outstanding = (await OutstandingOrdersAsync(itemId, null, ct)).ToDictionary(o => o.Id, o => o.Outstanding);
        var orders = await db.CrmGoodsOrders.AsNoTracking().Where(o => o.ItemSourceId == itemId)
            .OrderBy(o => o.Status == CrmGoodsOrderStatus.Open ? 0 : 1).ThenByDescending(o => o.OrderedOn).ThenByDescending(o => o.CreatedAt).Take(20)
            .Select(o => new
            {
                o.Id, o.Quantity, o.OrderedOn, o.ExpectedOn, o.Supplier, o.Note, o.Status, o.CreatedAt, o.ClosedAt,
                CreatedBy = o.CreatedBy == null ? null : new CrmRef(o.CreatedBy.Id, o.CreatedBy.FullName),
            })
            .ToListAsync(ct);
        return orders.Select(o =>
        {
            var left = o.Status == CrmGoodsOrderStatus.Open ? outstanding.GetValueOrDefault(o.Id, o.Quantity) : 0;
            // Открытый, а закупки 1С его уже погасили — «пришло по 1С» (закроется ежедневной проверкой).
            var status = o.Status == CrmGoodsOrderStatus.Open && left <= 0 ? nameof(CrmGoodsOrderStatus.Received) : o.Status.ToString();
            return new GoodsOrderRow(o.Id, itemId, o.Quantity, left, o.OrderedOn, o.ExpectedOn, o.Supplier, o.Note, status, o.CreatedBy, o.CreatedAt, o.ClosedAt);
        }).ToList();
    }

    /// <summary>
    /// Отметить «Заказано» (одна позиция или все позиции поставщика из плана): товар 1С, сколько, когда ждём — пусто: сегодня + срок поставки
    /// товара. Заказанное уменьшает план и снимает «Заказать сейчас», пока закупки 1С его не погасят или его не отметят «Пришло».
    /// </summary>
    public async Task<List<Guid>> CreateGoodsOrdersAsync(GoodsContext ctx, GoodsOrdersInput input, CancellationToken ct)
    {
        RequireGoods(ctx);
        var lines = input.Lines ?? [];
        if (lines.Count == 0)
        {
            throw new FieldValidationException("Укажите, что заказано.");
        }

        if (lines.Count > 500)
        {
            throw new FieldValidationException("Не больше 500 позиций за раз.");
        }

        var ids = lines.Select(l => NullIfEmpty(l.ItemId) ?? throw new FieldValidationException("Укажите товар.")).Distinct().ToList();
        var known = (await db.OneCItems.AsNoTracking().Where(i => ids.Contains(i.SourceEntityId) && !i.IsGroup).Select(i => i.SourceEntityId).ToListAsync(ct)).ToHashSet();
        var leads = await db.CrmGoodsItems.AsNoTracking().Where(x => ids.Contains(x.ItemSourceId) && x.LeadTimeDays != null)
            .ToDictionaryAsync(x => x.ItemSourceId, x => x.LeadTimeDays!.Value, ct);
        var today = Today;
        var created = new List<Guid>();
        foreach (var l in lines)
        {
            var itemId = l.ItemId!.Trim();
            if (!known.Contains(itemId))
            {
                throw new FieldValidationException("Товар 1С не найден.");
            }

            if (l.Quantity is <= 0 or >= MaxValue)
            {
                throw new FieldValidationException("Заказано: количество больше нуля.");
            }

            var expected = l.ExpectedOn ?? today.AddDays(leads.GetValueOrDefault(itemId, CrmGoodsMath.DefaultLeadDays));
            CheckDate(expected, null, "Ожидаем");
            var order = new CrmGoodsOrder
            {
                ItemSourceId = itemId, Quantity = Math.Round(l.Quantity, 3), OrderedOn = today, ExpectedOn = expected, Supplier = Text(l.Supplier, 300, "Поставщик"),
                Note = Text(l.Note, 500, "Примечание"), CreatedById = ctx.UserId,
            };
            db.CrmGoodsOrders.Add(order);
            created.Add(order.Id);
        }

        Audit(new CrmContext(ctx.UserId, ctx.Manages), "goods.order.create", "goods.order", created[0],
            new { Lines = lines.Count, Items = ids.Count, Quantity = lines.Sum(l => l.Quantity) });
        await db.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>«Пришло»: заказ закрыт вручную (закупка в 1С ещё не проведена или пришло без неё).</summary>
    public Task ReceiveGoodsOrderAsync(GoodsContext ctx, Guid id, CancellationToken ct) => CloseGoodsOrderAsync(ctx, id, CrmGoodsOrderStatus.Received, ct);

    /// <summary>Отменить заказ: он больше не уменьшает план.</summary>
    public Task CancelGoodsOrderAsync(GoodsContext ctx, Guid id, CancellationToken ct) => CloseGoodsOrderAsync(ctx, id, CrmGoodsOrderStatus.Cancelled, ct);

    private async Task CloseGoodsOrderAsync(GoodsContext ctx, Guid id, CrmGoodsOrderStatus status, CancellationToken ct)
    {
        RequireGoods(ctx);
        var order = await db.CrmGoodsOrders.FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw new FieldNotFoundException("Заказ не найден.");
        if (order.Status != CrmGoodsOrderStatus.Open)
        {
            throw new FieldConflictException("Заказ уже закрыт.");
        }

        (order.Status, order.ClosedAt, order.ClosedById, order.UpdatedAt) = (status, clock.GetUtcNow(), ctx.UserId, clock.GetUtcNow());
        Audit(new CrmContext(ctx.UserId, ctx.Manages), status == CrmGoodsOrderStatus.Received ? "goods.order.receive" : "goods.order.cancel", "goods.order", order.Id,
            new { Item = order.ItemSourceId, order.Quantity, order.OrderedOn });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Открытые заказы, которые закупки 1С уже погасили полностью, — «Пришло» (без сотрудника: закрыла 1С).</summary>
    private async Task<int> CloseReceivedGoodsOrdersAsync(CancellationToken ct)
    {
        var done = (await OutstandingOrdersAsync(null, null, ct)).Where(o => o.Outstanding <= 0).Select(o => o.Id).ToList();
        if (done.Count == 0)
        {
            return 0;
        }

        var now = clock.GetUtcNow();
        return await db.CrmGoodsOrders.Where(o => done.Contains(o.Id) && o.Status == CrmGoodsOrderStatus.Open)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, CrmGoodsOrderStatus.Received).SetProperty(o => o.ClosedAt, now).SetProperty(o => o.UpdatedAt, now), ct);
    }

    // ---------- Не списано в 1С ----------

    private sealed record CountShortage(Guid CountId, DateOnly Date, decimal Counted, decimal Book, decimal Shortage, decimal WrittenOff, bool Recorded, decimal? UnitCost);

    /// <summary>
    /// Последний проведённый пересчёт по каждому товару (по складу; пересчёт всех складов заменяет более ранние по отдельным складам) и
    /// сколько из его недостачи 1С уже списала: проводки списания и инвентаризации по счетам запасов после даты пересчёта (или в тот же день,
    /// но загруженные после проведения пересчёта — в сохранённом остатке 1С их ещё не было). warehouse — только пересчёты этого склада.
    /// </summary>
    private async Task<Dictionary<string, List<CountShortage>>> CountShortagesAsync(string? warehouse, string? only, CancellationToken ct)
    {
        var lines = await db.CrmStockCountLines.AsNoTracking()
            .Where(l => l.Count!.Status == CrmStockCountStatus.Done && l.Counted != null && l.BookQty != null && (only == null || l.ItemSourceId == only)
                        && (warehouse == null || l.Count.WarehouseSourceId == warehouse))
            .Select(l => new
            {
                l.ItemSourceId, l.CountId, l.Count!.Date, l.Count.CompletedAt, l.Count.WarehouseSourceId, Counted = l.Counted!.Value, Book = l.BookQty!.Value, l.UnitCost,
                Recorded = l.Count.RecordedAt != null,
            })
            .ToListAsync(ct);
        var latest = lines.GroupBy(l => l.ItemSourceId).SelectMany(g =>
        {
            var picked = new List<(string Item, Guid CountId, DateOnly Date, DateTimeOffset? CompletedAt, string? Warehouse, decimal Counted, decimal Book, decimal? UnitCost,
                bool Recorded)>();
            var seen = new HashSet<string>();
            foreach (var l in g.OrderByDescending(l => l.Date).ThenByDescending(l => l.CompletedAt))
            {
                if (l.WarehouseSourceId is null)
                {
                    if (seen.Count == 0)
                    {
                        picked.Add((l.ItemSourceId, l.CountId, l.Date, l.CompletedAt, null, l.Counted, l.Book, l.UnitCost, l.Recorded));
                    }

                    break;
                }

                if (seen.Add(l.WarehouseSourceId))
                {
                    picked.Add((l.ItemSourceId, l.CountId, l.Date, l.CompletedAt, l.WarehouseSourceId, l.Counted, l.Book, l.UnitCost, l.Recorded));
                }
            }

            return picked;
        }).ToList();

        var open = latest.Where(l => l.Book - l.Counted > 0 && !l.Recorded).ToList();
        var writeOffs = new List<(string Item, string? Warehouse, DateOnly Date, DateTimeOffset ImportedAt, decimal Qty)>();
        if (open.Count > 0)
        {
            var items = open.Select(l => l.Item).Distinct().ToList();
            var from = open.Min(l => l.Date);
            writeOffs = (await db.OneCEntries.AsNoTracking()
                    .Where(e => !e.IsDeleted && e.Active && (e.RegistrarType == OneCDocumentTypes.WriteOff || e.RegistrarType == OneCDocumentTypes.Inventory)
                                && e.CreditItemId != null && items.Contains(e.CreditItemId) && e.PeriodDate >= from
                                && (e.CreditAccount.StartsWith("29") || e.CreditAccount.StartsWith("10")))
                    .Select(e => new { e.CreditItemId, e.CreditWarehouseId, e.CreditAccount, e.PeriodDate, e.ImportedAt, e.CreditQuantity })
                    .ToListAsync(ct))
                .Where(e => IsStock(e.CreditAccount)).Select(e => (e.CreditItemId!, e.CreditWarehouseId, e.PeriodDate, e.ImportedAt, e.CreditQuantity ?? 0)).ToList();
        }

        return latest.GroupBy(l => l.Item).ToDictionary(g => g.Key, g => g.Select(l =>
        {
            var written = writeOffs.Where(w => w.Item == l.Item && (l.Warehouse == null || w.Warehouse == l.Warehouse)
                                               && (w.Date > l.Date || (w.Date == l.Date && l.CompletedAt is { } done && w.ImportedAt > done)))
                .Sum(w => w.Qty);
            return new CountShortage(l.CountId, l.Date, l.Counted, l.Book, Math.Max(l.Book - l.Counted, 0), written, l.Recorded, l.UnitCost);
        }).ToList());
    }

    /// <summary>
    /// «Учтено в 1С»: недостача проведённого пересчёта списана в 1С (или решили её не списывать) — «Не списано в 1С» её больше не показывает.
    /// recorded = false — снять отметку.
    /// </summary>
    public async Task MarkCountRecordedAsync(GoodsContext ctx, Guid id, bool recorded, CancellationToken ct)
    {
        RequireGoods(ctx);
        var count = await db.CrmStockCounts.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new FieldNotFoundException("Пересчёт не найден.");
        if (count.Status != CrmStockCountStatus.Done)
        {
            throw new FieldConflictException("Сначала проведите пересчёт.");
        }

        if ((count.RecordedAt is not null) == recorded)
        {
            return;
        }

        var now = clock.GetUtcNow();
        (count.RecordedAt, count.RecordedById, count.UpdatedAt) = recorded ? ((DateTimeOffset?)now, (Guid?)ctx.UserId, now) : (null, null, now);
        Audit(new CrmContext(ctx.UserId, ctx.Manages), recorded ? "goods.count.recorded" : "goods.count.unrecorded", "goods.count", count.Id, new { count.Date });
        await db.SaveChangesAsync(ct);
    }

    // ---------- Склад OneBase ----------

    /// <summary>Позиции склада OneBase с тем же артикулом (без регистра и знаков), что у товара 1С: остаток, резерв, доступно.</summary>
    private async Task<List<GoodsStoreItem>> StoreItemsAsync(string? article, CancellationToken ct)
    {
        var key = ArticleKeyOf(article);
        if (key.Length == 0)
        {
            return [];
        }

        var candidates = await db.ProcurementItems.AsNoTracking().Where(i => i.IsActive && i.Sku != "").Select(i => new { i.Id, i.Sku }).ToListAsync(ct);
        var ids = candidates.Where(i => ArticleKeyOf(i.Sku) == key).Select(i => i.Id).ToList();
        var result = new List<GoodsStoreItem>();
        foreach (var id in ids)
        {
            foreach (var l in await WarehouseStockAsync(id, ct))
            {
                result.Add(new GoodsStoreItem(l.Id, l.Sku, l.Name, l.Unit, l.OnHand, l.Reserved, l.Available));
            }
        }

        return result;
    }

    /// <summary>Товар 1С («Товары») с тем же артикулом, что у позиции склада OneBase; нет или артикула нет — null.</summary>
    private async Task<string?> GoodsItemIdForArticleAsync(string? sku, CancellationToken ct)
    {
        var key = ArticleKeyOf(sku);
        if (key.Length == 0)
        {
            return null;
        }

        var items = await (await CatalogAsync(ct)).Where(i => !i.IsGroup && i.Article != null && i.Article != "")
            .Select(i => new { i.SourceEntityId, i.Article, i.IsDeleted }).ToListAsync(ct);
        return items.Where(i => ArticleKeyOf(i.Article) == key).OrderBy(i => i.IsDeleted).Select(i => i.SourceEntityId).FirstOrDefault();
    }

    // ---------- Уведомления ----------

    /// <summary>
    /// Ежедневная проверка «Товаров» (WorkTaskReminderWorker, раз в день после 09:00): заказы, погашенные закупками 1С, закрываются; товары,
    /// которые попали в «Заказать сейчас» (пора заказывать или ниже минимума, с учётом заказанного), — одно push-уведомление тем, кто ведёт
    /// товары. Каждый товар — один раз, пока он не выйдет из «Заказать сейчас» (отметка в crm.GoodsAlerts); вышел — отметка снимается.
    /// </summary>
    public async Task<GoodsReminderResult> RemindGoodsAsync(CancellationToken ct)
    {
        var closed = await CloseReceivedGoodsOrdersAsync(ct);
        var data = await GoodsRowsAsync(6, null, null, ct);
        var due = data.Rows.Where(r => r.Status == CrmGoodsMath.Order).ToDictionary(r => r.ItemId);
        var alerted = await db.CrmGoodsAlerts.AsNoTracking().Select(a => a.ItemSourceId).ToListAsync(ct);
        var recovered = alerted.Where(id => !due.ContainsKey(id)).ToList();
        if (recovered.Count > 0)
        {
            await db.CrmGoodsAlerts.Where(a => recovered.Contains(a.ItemSourceId)).ExecuteDeleteAsync(ct);
        }

        var known = alerted.ToHashSet();
        var fresh = due.Values.Where(r => !known.Contains(r.ItemId)).OrderBy(r => r.OrderBy ?? DateOnly.MinValue).ThenBy(r => r.Name).ToList();
        if (fresh.Count == 0)
        {
            return new GoodsReminderResult(closed, 0, recovered.Count);
        }

        var now = clock.GetUtcNow();
        foreach (var r in fresh)
        {
            db.CrmGoodsAlerts.Add(new CrmGoodsAlert { ItemSourceId = r.ItemId, NotifiedAt = now });
        }

        var people = await ProcurementPeople.WithPermissionAsync(db, Permissions.GoodsManage, ct);
        var below = fresh.Count(BelowMin);
        var title = below > 0
            ? $"Товары: пора заказать — {fresh.Count} поз., из них ниже минимума — {below}"
            : $"Товары: пора заказать — {fresh.Count} поз.";
        var body = string.Join("; ", fresh.Take(5).Select(r => BelowMin(r) ? $"{r.Name} (ниже минимума)" : r.Name)) + (fresh.Count > 5 ? $" и ещё {fresh.Count - 5}" : "");
        var notifier = new UserNotifier(db);
        foreach (var user in people)
        {
            notifier.Notify(user, UserNotificationKind.ProcurementStatus, title, body, "/goods?status=order");
        }

        await db.SaveChangesAsync(ct);
        return new GoodsReminderResult(closed, fresh.Count, recovered.Count);
    }
}
