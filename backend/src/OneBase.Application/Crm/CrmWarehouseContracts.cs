namespace OneBase.Application.Crm;

/// <summary>
/// Права раздела «Склад»: Sees — список запчастей и остатков (CRM, сервис, «Товары», склад снабжения); SeesCost — последняя цена закупки и
/// запас по закупке (CRM: себестоимость, снабжение и директор) — те же, кому её уже показывают КП и склад снабжения.
/// </summary>
public sealed record WarehouseContext(bool Sees, bool SeesCost);

/// <summary>
/// Отборы списка: поиск (артикул, название, название по-русски), вкладка (stock — есть остаток, low — ниже минимума, out — закончились,
/// catalog — только в каталоге завода, пусто — всё), категория склада, производитель и модель оборудования (по применяемости каталога).
/// </summary>
public sealed record WarehouseSearch(string? Q, string? Status, Guid? Category, Guid? Maker, Guid? Model, int Page = 1, int PageSize = 50);

/// <summary>
/// Строка «Склада». Позиция склада (ItemId) — с остатком, резервом, доступно и минимумом (по всем складам вместе); деталь каталога завода,
/// которой на складе нет (PartId) — без остатка. Позиция склада и деталь каталога — одна строка, если ключи артикула совпали (без пробелов,
/// дефисов, точек и регистра). CatalogName — название детали по каталогу, если оно не то, что у позиции склада; Original — название завода у
/// детали без карточки склада. Models — на скольких моделях оборудования деталь стоит, ModelNames — первые из них.
/// </summary>
public sealed record WarehouseRow(
    Guid? ItemId,
    Guid? PartId,
    string Article,
    string Name,
    string? CatalogName,
    string? Original,
    string? Maker,
    string? PartType,
    string? Category,
    string? Unit,
    decimal? OnHand,
    decimal? Reserved,
    decimal? Available,
    decimal? MinQty,
    decimal? UnitCost,
    int Models,
    IReadOnlyList<string> ModelNames);

/// <summary>
/// Счётчики вкладок по тем же отборам (без вкладки): с остатком, ниже минимума, закончились, только в каталоге завода; Value — запас по
/// последней закупке, сум (только тому, кто видит закупку).
/// </summary>
public sealed record WarehouseTotals(int All, int InStock, int Low, int Out, int CatalogOnly, decimal? Value);

public sealed record WarehousePage(IReadOnlyList<WarehouseRow> Items, int Total, int Page, int PageSize, WarehouseTotals Totals, bool SeesCost);

public sealed record WarehouseOption(Guid Id, string Name);

/// <summary>Модель оборудования из каталога завода: «REX · RVF 327».</summary>
public sealed record WarehouseModelOption(Guid Id, string Name, Guid? MakerId);

/// <summary>Справочники отборов: категории склада, производители и модели, у которых в каталоге есть детали.</summary>
public sealed record WarehouseOptions(IReadOnlyList<WarehouseOption> Categories, IReadOnlyList<WarehouseOption> Makers, IReadOnlyList<WarehouseModelOption> Models);

public sealed record WarehouseBalance(string Warehouse, decimal OnHand, decimal Reserved);

/// <summary>Деталь каталога завода с этим артикулом (у разных заводов артикул бывает одинаковым).</summary>
public sealed record WarehouseCatalogPart(Guid Id, string? Maker, string Article, string? Name, string? NameRu, string? PartType, string? Comment);

/// <summary>Применяемость: модель, узел, позиция на схеме, сколько на машину, название в каталоге этой модели.</summary>
public sealed record WarehouseUsage(string Model, string? Maker, string Node, string Position, decimal? Quantity, string? Name);

/// <summary>
/// Карточка позиции: строка списка, остаток по складам, детали каталога с этим артикулом, где стоит (до MaxUsages строк) и всего мест;
/// GoodsItemId — товар 1С («Товары») с тем же артикулом: продажи, расход и план закупок по нему.
/// </summary>
public sealed record WarehouseCard(WarehouseRow Row, IReadOnlyList<WarehouseBalance> Warehouses, IReadOnlyList<WarehouseCatalogPart> Parts, IReadOnlyList<WarehouseUsage> Usages,
    int UsagesTotal, string? GoodsItemId = null);
