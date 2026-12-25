using Microsoft.EntityFrameworkCore;
using OneBase.Application.Field;
using OneBase.Application.Security;
using OneBase.Domain.Crm;
using OneBase.Domain.Procurement;

namespace OneBase.Application.Crm;

/// <summary>
/// «Склад»: всё, что есть на складе OneBase (позиции склада снабжения, остаток — по всем складам вместе), и все детали каталога завода,
/// которых на складе нет, — одним списком. Позиция склада и деталь каталога — одна строка, если совпал ключ артикула (как при подборе
/// запчастей в сервисе). Порядок: позиции с остатком, закончившиеся (обе — по названию), потом детали только из каталога (по артикулу).
/// Только просмотр: приход, выдача, списание и карточки склада — в «Остатках» склада снабжения.
/// </summary>
public sealed partial class CrmService
{
    /// <summary>Сколько мест применяемости показывает карточка (у ходовой детали их бывают сотни).</summary>
    public const int MaxWarehouseUsages = 300;

    private const int WarehouseModelNames = 3;

    public static WarehouseContext WarehouseContextOf(IReadOnlySet<string> p) => new(
        p.Contains(Permissions.CrmUse) || p.Contains(Permissions.ServiceUse) || p.Contains(Permissions.GoodsRead) || p.Contains(Permissions.ProcurementWarehouse)
        || p.Contains(Permissions.ProcurementRead) || p.Contains(Permissions.ProcurementManage) || p.Contains(Permissions.QualityCheck),
        p.Contains(Permissions.CrmCost) || p.Contains(Permissions.ProcurementRead) || p.Contains(Permissions.ProcurementManage));

    private static void RequireWarehouseView(WarehouseContext ctx)
    {
        if (!ctx.Sees)
        {
            throw new FieldForbiddenException("Склад видят продажи, сервис, снабжение, склад и директор.");
        }
    }

    /// <summary>Позиция склада: ключ артикула, остаток и резерв по всем складам, доступно — без резерва и непригодных партий.</summary>
    private sealed record WarehouseStockLine(Guid Id, string Sku, string Key, string Name, Guid CategoryId, string Category, string Unit, decimal MinQty, decimal OnHand,
        decimal Reserved, decimal Available)
    {
        public bool Low => MinQty > 0 && Available < MinQty;
    }

    private sealed record WarehousePartLine(Guid Id, string Article, string Key, Guid? MakerId, string? Maker, string? Name, string? NameRu, string? PartType);

    private static IQueryable<WarehousePartLine> WarehouseParts(IQueryable<CrmCatalogPart> q) =>
        q.Select(p => new WarehousePartLine(p.Id, p.Article, p.ArticleKey, p.ManufacturerId, p.Manufacturer == null ? null : p.Manufacturer.Name, p.Name, p.NameRu, p.PartType));

    // ---------- Список ----------

    public async Task<WarehousePage> WarehouseAsync(WarehouseContext ctx, WarehouseSearch s, CancellationToken ct)
    {
        RequireWarehouseView(ctx);
        var lines = await WarehouseStockAsync(null, ct);
        var keys = lines.Select(l => l.Key).Where(k => k.Length > 0).Distinct().ToList();
        var matched = keys.Count == 0 ? [] : await WarehouseParts(db.CrmCatalogParts.AsNoTracking().Where(p => keys.Contains(p.ArticleKey))).ToListAsync(ct);
        var byKey = matched.ToLookup(p => p.Key);
        var modelKeys = s.Model is { } model
            ? (await db.CrmCatalogUsages.AsNoTracking().Where(u => u.ModelId == model).Select(u => u.Part!.ArticleKey).Distinct().ToListAsync(ct)).ToHashSet()
            : null;

        var text = s.Q?.Trim() ?? "";
        var lower = text.ToLowerInvariant();
        var key = ArticleKeyOf(text);
        bool Has(string? value) => value is not null && value.Contains(text, StringComparison.OrdinalIgnoreCase);
        bool Fits(WarehouseStockLine l)
        {
            var parts = byKey[l.Key];
            if (s.Category is { } category && l.CategoryId != category)
            {
                return false;
            }

            if (s.Maker is { } maker && !parts.Any(p => p.MakerId == maker))
            {
                return false;
            }

            if (modelKeys is not null && !modelKeys.Contains(l.Key))
            {
                return false;
            }

            return text.Length == 0 || Has(l.Sku) || Has(l.Name) || (key.Length > 0 && l.Key.Contains(key, StringComparison.Ordinal))
                   || parts.Any(p => Has(p.NameRu) || Has(p.Name));
        }

        var filtered = lines.Where(Fits).ToList();

        // Детали каталога без карточки склада: отбор — в базе (их десятки тысяч); по категории склада их нет.
        var catalog = db.CrmCatalogParts.AsNoTracking().Where(p => !keys.Contains(p.ArticleKey));
        if (s.Category is not null)
        {
            catalog = catalog.Where(_ => false);
        }

        if (text.Length > 0)
        {
            catalog = key.Length > 0
                ? catalog.Where(p => p.Article.ToLower().Contains(lower) || (p.Name != null && p.Name.ToLower().Contains(lower)) || (p.NameRu != null && p.NameRu.ToLower().Contains(lower))
                                     || p.ArticleKey.Contains(key))
                : catalog.Where(p => p.Article.ToLower().Contains(lower) || (p.Name != null && p.Name.ToLower().Contains(lower)) || (p.NameRu != null && p.NameRu.ToLower().Contains(lower)));
        }

        if (s.Maker is { } m)
        {
            catalog = catalog.Where(p => p.ManufacturerId == m);
        }

        if (s.Model is { } mid)
        {
            catalog = catalog.Where(p => db.CrmCatalogUsages.Any(u => u.PartId == p.Id && u.ModelId == mid));
        }

        var catalogCount = await catalog.CountAsync(ct);
        var costs = ctx.SeesCost ? await LastCostsAsync(filtered.Select(l => l.Id).ToList(), ct) : [];
        var value = ctx.SeesCost ? filtered.Where(l => l.OnHand > 0).Sum(l => l.OnHand * (costs.GetValueOrDefault(l.Id) ?? 0m)) : (decimal?)null;
        var totals = new WarehouseTotals(filtered.Count + catalogCount, filtered.Count(l => l.OnHand > 0), filtered.Count(l => l.Low), filtered.Count(l => l.OnHand <= 0),
            catalogCount, value);

        IEnumerable<WarehouseStockLine> chosen = s.Status switch
        {
            "stock" => filtered.Where(l => l.OnHand > 0),
            "low" => filtered.Where(l => l.Low),
            "out" => filtered.Where(l => l.OnHand <= 0),
            "catalog" => [],
            _ => filtered,
        };
        var withCatalog = s.Status is not ("stock" or "low" or "out");
        var ordered = chosen.OrderByDescending(l => l.OnHand > 0).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Sku, StringComparer.Ordinal)
            .ThenBy(l => l.Id).ToList();
        var total = ordered.Count + (withCatalog ? catalogCount : 0);
        var pageSize = Math.Clamp(s.PageSize, 10, 200);
        var page = Math.Max(1, s.Page);
        var skip = (page - 1) * pageSize;
        var stockPage = ordered.Skip(skip).Take(pageSize).ToList();
        var catalogPage = withCatalog && stockPage.Count < pageSize
            ? await WarehouseParts(catalog.OrderBy(p => p.Article).ThenBy(p => p.Id).Skip(Math.Max(0, skip - ordered.Count)).Take(pageSize - stockPage.Count)).ToListAsync(ct)
            : [];

        var models = await WarehouseModelsAsync(stockPage.SelectMany(l => byKey[l.Key]).Select(p => p.Id).Concat(catalogPage.Select(p => p.Id)).ToList(), ct);
        var rows = stockPage.Select(l => StockRowOf(l, byKey[l.Key].ToList(), models, costs.GetValueOrDefault(l.Id)))
            .Concat(catalogPage.Select(p => PartRowOf(p, models))).ToList();
        return new WarehousePage(rows, total, page, pageSize, totals, ctx.SeesCost);
    }

    public async Task<WarehouseOptions> WarehouseOptionsAsync(WarehouseContext ctx, CancellationToken ct)
    {
        RequireWarehouseView(ctx);
        var categories = await db.ProcurementCategories.AsNoTracking().Where(c => db.ProcurementItems.Any(i => i.CategoryId == c.Id && i.IsActive))
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => new WarehouseOption(c.Id, c.Name)).ToListAsync(ct);
        var makers = await db.CrmDictionary.AsNoTracking().Where(d => d.Kind == CrmDictionaryKind.Manufacturer && db.CrmCatalogParts.Any(p => p.ManufacturerId == d.Id))
            .OrderBy(d => d.Name).Select(d => new WarehouseOption(d.Id, d.Name)).ToListAsync(ct);
        var models = await db.CrmCatalogModels.AsNoTracking().Where(x => db.CrmCatalogUsages.Any(u => u.ModelId == x.Id))
            .OrderBy(x => x.Manufacturer == null ? "" : x.Manufacturer.Name).ThenBy(x => x.Model)
            .Select(x => new WarehouseModelOption(x.Id, x.Manufacturer == null ? x.Model : x.Manufacturer.Name + " · " + x.Model, x.ManufacturerId)).ToListAsync(ct);
        return new WarehouseOptions(categories, makers, models);
    }

    // ---------- Карточка ----------

    /// <summary>Карточка позиции склада (item) или детали каталога без карточки склада (part): остаток по складам, детали каталога, где стоит.</summary>
    public async Task<WarehouseCard> WarehouseCardAsync(WarehouseContext ctx, Guid? itemId, Guid? partId, CancellationToken ct)
    {
        RequireWarehouseView(ctx);
        if (itemId is { } id)
        {
            var line = (await WarehouseStockAsync(id, ct)).FirstOrDefault() ?? throw new FieldNotFoundException("Позиция склада не найдена.");
            var parts = line.Key.Length == 0 ? [] : await WarehouseParts(db.CrmCatalogParts.AsNoTracking().Where(p => p.ArticleKey == line.Key)).ToListAsync(ct);
            var models = await WarehouseModelsAsync(parts.Select(p => p.Id).ToList(), ct);
            var cost = ctx.SeesCost ? (await LastCostsAsync([id], ct)).GetValueOrDefault(id) : null;
            var balances = await (from b in db.ProcurementStockBalances.AsNoTracking()
                    join w in db.ProcurementWarehouses.AsNoTracking() on b.WarehouseId equals w.Id
                    where b.ItemId == id && (b.OnHand != 0 || b.Reserved != 0)
                    orderby w.IsDefault descending, w.Name
                    select new WarehouseBalance(w.Name, b.OnHand, b.Reserved))
                .ToListAsync(ct);
            var (usages, count) = await WarehouseUsagesAsync(parts.Select(p => p.Id).ToList(), ct);
            return new WarehouseCard(StockRowOf(line, parts, models, cost), balances, await CatalogPartsAsync(parts.Select(p => p.Id).ToList(), ct), usages, count,
                await GoodsItemIdForArticleAsync(line.Sku, ct));
        }

        if (partId is { } pid)
        {
            var part = await WarehouseParts(db.CrmCatalogParts.AsNoTracking().Where(p => p.Id == pid)).FirstOrDefaultAsync(ct)
                       ?? throw new FieldNotFoundException("Деталь каталога не найдена.");
            var models = await WarehouseModelsAsync([pid], ct);
            var (usages, count) = await WarehouseUsagesAsync([pid], ct);
            return new WarehouseCard(PartRowOf(part, models), [], await CatalogPartsAsync([pid], ct), usages, count);
        }

        throw new FieldValidationException("Укажите позицию склада или деталь каталога.");
    }

    // ---------- Части ----------

    /// <summary>Позиции склада (включённые; одна — и отключённая) с остатком, резервом и доступно по всем складам.</summary>
    private async Task<List<WarehouseStockLine>> WarehouseStockAsync(Guid? itemId, CancellationToken ct)
    {
        var today = stock.Today;
        var items = itemId is { } one ? db.ProcurementItems.AsNoTracking().Where(i => i.Id == one) : db.ProcurementItems.AsNoTracking().Where(i => i.IsActive);
        var list = await items.Select(i => new { i.Id, i.Sku, i.Name, i.CategoryId, Category = i.Category!.Name, i.UnitCode, i.MinQty }).ToListAsync(ct);
        var balances = db.ProcurementStockBalances.AsNoTracking();
        var batches = db.ProcurementBatchBalances.AsNoTracking();
        if (itemId is { } only)
        {
            balances = balances.Where(b => b.ItemId == only);
            batches = batches.Where(b => b.ItemId == only);
        }

        var sums = await balances.GroupBy(b => b.ItemId).Select(g => new { g.Key, OnHand = g.Sum(b => b.OnHand), Reserved = g.Sum(b => b.Reserved) })
            .ToDictionaryAsync(x => x.Key, ct);
        // Не выдаются (как в «Остатках» снабжения): просроченные и без срока, на контроле, забракованные и заблокированные партии.
        var unusable = await batches.Where(b => b.OnHand > 0 && (b.Batch!.QualityStatus != ProcurementBatchQuality.Approved || b.Batch.ExpiresOn == null || b.Batch.ExpiresOn < today))
            .GroupBy(b => b.ItemId).Select(g => new { g.Key, Qty = g.Sum(b => b.OnHand) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        return list.Select(i =>
        {
            var sum = sums.GetValueOrDefault(i.Id);
            var onHand = sum?.OnHand ?? 0m;
            var reserved = sum?.Reserved ?? 0m;
            return new WarehouseStockLine(i.Id, i.Sku, ArticleKeyOf(i.Sku), i.Name, i.CategoryId, i.Category, i.UnitCode, i.MinQty, onHand, reserved,
                onHand - reserved - unusable.GetValueOrDefault(i.Id));
        }).ToList();
    }

    /// <summary>Модели оборудования, на которых стоят детали: деталь → (модель, название модели).</summary>
    private async Task<Dictionary<Guid, List<(Guid Id, string Model)>>> WarehouseModelsAsync(IReadOnlyCollection<Guid> partIds, CancellationToken ct)
    {
        if (partIds.Count == 0)
        {
            return [];
        }

        var ids = partIds.Distinct().ToList();
        var rows = await db.CrmCatalogUsages.AsNoTracking().Where(u => ids.Contains(u.PartId))
            .Select(u => new { u.PartId, u.ModelId, u.CatalogModel!.Model }).Distinct().ToListAsync(ct);
        return rows.GroupBy(r => r.PartId).ToDictionary(g => g.Key, g => g.Select(r => (Id: r.ModelId, r.Model)).ToList());
    }

    private async Task<(List<WarehouseUsage> Usages, int Total)> WarehouseUsagesAsync(IReadOnlyCollection<Guid> partIds, CancellationToken ct)
    {
        if (partIds.Count == 0)
        {
            return ([], 0);
        }

        var ids = partIds.ToList();
        var q = db.CrmCatalogUsages.AsNoTracking().Where(u => ids.Contains(u.PartId));
        var total = await q.CountAsync(ct);
        var usages = await q.OrderBy(u => u.CatalogModel!.Model).ThenBy(u => u.Node).ThenBy(u => u.Position).ThenBy(u => u.Seq).Take(MaxWarehouseUsages)
            .Select(u => new WarehouseUsage(u.CatalogModel!.Model, u.CatalogModel.Manufacturer == null ? null : u.CatalogModel.Manufacturer.Name, u.Node, u.Position, u.Quantity,
                u.NameRu ?? u.Name))
            .ToListAsync(ct);
        return (usages, total);
    }

    private async Task<List<WarehouseCatalogPart>> CatalogPartsAsync(IReadOnlyCollection<Guid> partIds, CancellationToken ct)
    {
        if (partIds.Count == 0)
        {
            return [];
        }

        var ids = partIds.ToList();
        return await db.CrmCatalogParts.AsNoTracking().Where(p => ids.Contains(p.Id)).OrderBy(p => p.Manufacturer == null ? "" : p.Manufacturer.Name)
            .Select(p => new WarehouseCatalogPart(p.Id, p.Manufacturer == null ? null : p.Manufacturer.Name, p.Article, p.Name, p.NameRu, p.PartType, p.Comment))
            .ToListAsync(ct);
    }

    /// <summary>На скольких моделях стоят детали (разные модели — по id) и первые названия по алфавиту.</summary>
    private static (int Count, List<string> Names) ModelsOf(IEnumerable<Guid> partIds, IReadOnlyDictionary<Guid, List<(Guid Id, string Model)>> models)
    {
        var all = partIds.SelectMany(p => models.GetValueOrDefault(p) ?? []).DistinctBy(m => m.Id).ToList();
        var names = all.Select(m => m.Model).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Take(WarehouseModelNames).ToList();
        return (all.Count, names);
    }

    private static string? JoinDistinct(IEnumerable<string?> values)
    {
        var list = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return list.Count == 0 ? null : string.Join(", ", list);
    }

    private static WarehouseRow StockRowOf(WarehouseStockLine l, IReadOnlyList<WarehousePartLine> parts, IReadOnlyDictionary<Guid, List<(Guid Id, string Model)>> models, decimal? cost)
    {
        var ordered = parts.OrderBy(p => p.Maker ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        var catalogName = ordered.Select(p => p.NameRu ?? p.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim();
        var (count, names) = ModelsOf(ordered.Select(p => p.Id), models);
        return new WarehouseRow(l.Id, null, l.Sku, l.Name,
            catalogName is not null && !l.Name.Contains(catalogName, StringComparison.OrdinalIgnoreCase) ? catalogName : null, null,
            JoinDistinct(ordered.Select(p => p.Maker)), ordered.Select(p => p.PartType).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)), l.Category, l.Unit,
            l.OnHand, l.Reserved, l.Available, l.MinQty > 0 ? l.MinQty : null, cost, count, names);
    }

    private static WarehouseRow PartRowOf(WarehousePartLine p, IReadOnlyDictionary<Guid, List<(Guid Id, string Model)>> models)
    {
        var (count, names) = ModelsOf([p.Id], models);
        var name = !string.IsNullOrWhiteSpace(p.NameRu) ? p.NameRu.Trim() : !string.IsNullOrWhiteSpace(p.Name) ? p.Name.Trim() : p.Article;
        var original = !string.IsNullOrWhiteSpace(p.NameRu) && !string.IsNullOrWhiteSpace(p.Name) && !string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)
            ? p.Name.Trim()
            : null;
        return new WarehouseRow(null, p.Id, p.Article, name, null, original, p.Maker, p.PartType, null, null, null, null, null, null, null, count, names);
    }
}
