namespace OneBase.Application.Crm;

/// <summary>Кто работает с товарами: Manages — ведёт цены, минимумы, поставщиков и пересчёт (goods.manage).</summary>
/// <summary>Кто работает с товарами: Manages — цены, минимумы, поставщики и пересчёт (goods.manage); Counts — пересчёт склада (goods.count или goods.manage).</summary>
public sealed record GoodsContext(Guid UserId, bool Manages, bool Counts = false);

/// <summary>
/// Отбор товаров: поиск (название, код, артикул), направление, состояние (order — заказать, soon — скоро, stale — залежалось, ok, none),
/// склад 1С, только износные детали; Months — за сколько месяцев считать расход (1–24).
/// </summary>
public sealed record GoodsSearch(
    string? Search = null,
    Guid? DirectionId = null,
    string? Status = null,
    string? WarehouseId = null,
    bool WearOnly = false,
    int Months = 6,
    string? Sort = null,
    bool Desc = false,
    int Page = 1,
    int PageSize = 100);

/// <summary>
/// Товар на складе: остаток и себестоимость по 1С, продано за Months месяцев и в среднем в месяц, на сколько месяцев хватит, минимум,
/// срок поставки (LeadTimeSet — задан, иначе 60 дней), когда закончится (до минимума) и когда заказать, последние продажа и закупка,
/// закупочная цена (PriceFrom1C — цена последней закупки в 1С), состояние.
/// </summary>
public sealed record GoodsRow(
    string ItemId,
    string Name,
    string? Code,
    string? Article,
    string? Unit,
    string? Group,
    CrmRef? Direction,
    string? Supplier,
    decimal Qty,
    decimal Value,
    decimal? UnitCost,
    decimal Sold,
    decimal PerMonth,
    decimal? CoverMonths,
    decimal? MinQty,
    int LeadTimeDays,
    bool LeadTimeSet,
    DateOnly? RunOut,
    DateOnly? OrderBy,
    DateOnly? LastSale,
    DateOnly? LastPurchase,
    decimal? PurchasePrice,
    string? Currency,
    bool PriceFrom1C,
    bool WearPart,
    string Status,
    bool HasSettings);

/// <summary>
/// Итоги по отбору (поиск, направление, склад, износные — без состояния): позиций, стоимость запаса, заказать сейчас, скоро, залежалось
/// (и на сколько), ниже минимума, в норме, без движения — счётчики вкладок состояний.
/// </summary>
public sealed record GoodsTotals(int Items, decimal Value, int ToOrder, int Soon, int Stale, decimal StaleValue, int BelowMin, int Ok = 0, int None = 0);

/// <summary>
/// Страница товаров; BalancesMonth — месяц остатков 1С, от которого посчитано; HasData — есть ли номенклатура 1С вообще; SyncedAt — когда
/// закончилась последняя успешная загрузка из 1С (свежесть данных); FileStock — остатки взяты из файла (1С не подключена); MovementKnown —
/// есть ли в 1С продажи и закупки (нет — «залежалось» и расход не определить); StockFrom1C — остатки приходят из 1С (файл остатков не нужен).
/// </summary>
public sealed record GoodsPage(
    IReadOnlyList<GoodsRow> Items,
    int Total,
    int Page,
    int PageSize,
    GoodsTotals Totals,
    DateOnly Date,
    DateOnly? BalancesMonth,
    bool HasData,
    int Months,
    int StaleDays,
    int DefaultLeadDays,
    DateTimeOffset? SyncedAt = null,
    GoodsFileStock? FileStock = null,
    bool MovementKnown = true,
    bool StockFrom1C = false);

public sealed record GoodsRefItem(string Id, string Name);

public sealed record GoodsItemOption(string Id, string Name, string? Code, string? Article, string? Unit);

/// <summary>Для форм и отборов: склады 1С, направления и поставщики (производители CRM), валюты.</summary>
public sealed record GoodsOptions(IReadOnlyList<GoodsRefItem> Warehouses, IReadOnlyList<CrmRef> Directions, IReadOnlyList<CrmRef> Suppliers, IReadOnlyList<string> Currencies);

public sealed record GoodsMonth(DateOnly Month, decimal Sold, decimal Revenue, decimal Purchased);

public sealed record GoodsWarehouseQty(string? WarehouseId, string Warehouse, decimal Qty, decimal Value);

public sealed record GoodsPurchase(DateOnly Date, string Number, string? Supplier, decimal Quantity, decimal? Price, string Currency);

public sealed record GoodsSettings(Guid? DirectionId, Guid? SupplierId, decimal? PurchasePrice, string Currency, int? LeadTimeDays, decimal? MinQty, bool WearPart, string? Notes,
    DateTimeOffset? UpdatedAt, CrmRef? UpdatedBy);

/// <summary>Карточка товара: строка списка, продажи и закупки по месяцам за год, остаток по складам, последние закупки, настройки.</summary>
public sealed record GoodsItemCard(GoodsRow Row, IReadOnlyList<GoodsMonth> Months, IReadOnlyList<GoodsWarehouseQty> Warehouses, IReadOnlyList<GoodsPurchase> Purchases,
    GoodsSettings? Settings, bool CanEdit);

public sealed record GoodsSettingsInput(
    Guid? DirectionId = null,
    Guid? SupplierId = null,
    decimal? PurchasePrice = null,
    string? Currency = null,
    int? LeadTimeDays = null,
    decimal? MinQty = null,
    bool WearPart = false,
    string? Notes = null);

/// <summary>
/// План закупок: Horizon — на сколько месяцев вперёд закупаем (после прихода), Months — за сколько месяцев считать расход; Supplier — только
/// этот поставщик (название группы плана, «Поставщик не указан» — товары без поставщика).
/// </summary>
public sealed record GoodsPlanSearch(int Horizon = 3, int Months = 12, Guid? DirectionId = null, string? Search = null, bool WearOnly = false, string? Supplier = null);

/// <summary>
/// Строка плана: сколько заказать = расход в месяц × (горизонт + срок поставки) + минимум − остаток (вверх до целых); цена и сумма — в валюте
/// закупки; Reason — почему (ниже минимума, пора заказывать, закончится до прихода).
/// </summary>
public sealed record GoodsPlanRow(
    string ItemId,
    string Name,
    string? Code,
    string? Article,
    string? Unit,
    decimal Qty,
    decimal? MinQty,
    decimal PerMonth,
    int LeadTimeDays,
    decimal Need,
    decimal? Price,
    string? Currency,
    decimal? Amount,
    DateOnly? OrderBy,
    bool WearPart,
    string Status);

public sealed record GoodsPlanGroup(string Supplier, IReadOnlyList<GoodsPlanRow> Rows, IReadOnlyList<CrmMoney> Totals);

/// <summary>
/// План закупок по поставщикам: строки, суммы по валютам, сколько позиций без цены. Группы — по сумме заказа в сумах (по курсам плана) по
/// убыванию, «Поставщик не указан» — последней. Suppliers — все поставщики плана без отбора по поставщику (для выбора); HasData — есть ли
/// номенклатура 1С; SyncedAt — последняя успешная загрузка из 1С.
/// </summary>
public sealed record GoodsPlan(DateOnly Date, int Horizon, int Months, IReadOnlyList<GoodsPlanGroup> Groups, IReadOnlyList<CrmMoney> Totals, int Rows, int NoPrice,
    IReadOnlyList<string>? Suppliers = null, bool HasData = true, DateTimeOffset? SyncedAt = null, GoodsFileStock? FileStock = null, bool MovementKnown = true);

/// <summary>Пересчёт в списке: позиций, посчитано, с расхождением, недостача и излишек по себестоимости.</summary>
public sealed record GoodsCountRow(
    Guid Id,
    DateOnly Date,
    string? WarehouseId,
    string? Warehouse,
    string Status,
    int Lines,
    int Counted,
    int Diffs,
    decimal Shortage,
    decimal Surplus,
    CrmRef? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    CrmRef? CompletedBy,
    string? Comment);

/// <summary>Строка пересчёта: посчитано, по 1С на дату, разница (+ излишек, − недостача) и её себестоимость.</summary>
public sealed record GoodsCountLine(
    Guid Id,
    string ItemId,
    string Name,
    string? Code,
    string? Article,
    string? Unit,
    decimal? Counted,
    decimal Book,
    decimal? Diff,
    decimal? UnitCost,
    decimal? DiffValue,
    string? Note);

public sealed record GoodsCountCard(GoodsCountRow Count, IReadOnlyList<GoodsCountLine> Lines, bool CanEdit);

/// <summary>Новый пересчёт: дата (пусто — сегодня), склад 1С (пусто — все), Fill — сразу добавить товары с остатком по 1С.</summary>
public sealed record GoodsCountInput(DateOnly? Date = null, string? WarehouseId = null, string? Comment = null, bool Fill = true);

public sealed record GoodsCountLineInput(string? ItemId, decimal? Counted, string? Note = null);

/// <summary>Строки пересчёта: товар есть — посчитано и примечание меняются, нет — добавляется; Remove — убрать эти товары.</summary>
public sealed record GoodsCountLinesInput(IReadOnlyList<GoodsCountLineInput>? Lines = null, IReadOnlyList<string>? Remove = null, string? Comment = null);

/// <summary>Загрузка настроек товаров из таблицы: строк, найдено в 1С, изменено, без изменений; не найденные и ошибки.</summary>
public sealed record GoodsImportResult(bool DryRun, string Sheet, IReadOnlyList<string> Columns, int Rows, int Matched, int Updated, int Unchanged,
    IReadOnlyList<string> NotFound, IReadOnlyList<string> Errors);

/// <summary>
/// Загрузка остатков из файла: дата остатков (из заголовка файла), строк, позиций с остатком (повторы сложены — Merged), строк с нулём,
/// итого количество и сумма; новых товаров, остатков создано, изменено, без изменений, убрано (нет в новом файле того же месяца); Replaces —
/// дата прежних остатков этого месяца, которые заменятся; ошибки (есть — файл не загружается).
/// </summary>
public sealed record GoodsStockImportResult(bool DryRun, string Sheet, IReadOnlyList<string> Columns, DateOnly Date, int Rows, int Positions, int Zero, int Merged,
    decimal Quantity, decimal Amount, int NewItems, int Created, int Updated, int Unchanged, int Removed, DateOnly? Replaces, IReadOnlyList<string> Errors);

/// <summary>Остатки «Товаров» взяты из файла (1С не подключена): на какую дату и когда файл загружен; позиций с остатком.</summary>
public sealed record GoodsFileStock(DateOnly Date, DateTimeOffset LoadedAt, int Positions);
