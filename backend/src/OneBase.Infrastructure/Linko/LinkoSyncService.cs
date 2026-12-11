using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OneBase.Application.Sales;
using OneBase.Domain.Integrations;
using OneBase.Domain.Sales;
using OneBase.Infrastructure.Persistence;

namespace OneBase.Infrastructure.Linko;

public sealed record LinkoEntityResult(string Entity, int Rows, string? Error);

public sealed record LinkoSyncReport(DateTimeOffset StartedAt, DateTimeOffset FinishedAt, IReadOnlyList<LinkoEntityResult> Entities)
{
    public bool Success => Entities.All(e => e.Error is null);
}

/// <summary>
/// Загружает данные Linko в нашу БД. Только чтение из Linko: POST sync/synced не вызываются.
/// Полная загрузка идёт в два этапа — сначала текущий и прошлый месяц (дашборды работают сразу), потом история.
/// Обычное обновление — изменения по last_tm; визиты (без tm) — за последние дни, раз в 6 часов — за весь месяц.
/// Данные разных серверов Linko не смешиваются: при смене сервера нужно очистить данные.
/// Ежедневная сверка (Reconcile) — полная загрузка без истории. EarliestChanged — самая ранняя дата среди изменённых заказов и возвратов:
/// по ней координатор решает, сбрасывать ли кэш давних месяцев.
/// </summary>
public sealed class LinkoSyncService(
    LinkoClient client,
    OneBaseDbContext db,
    SalesOptions options,
    LinkoSettingsStore settings,
    LinkoSyncProgress progress,
    SalesCacheSignal cacheSignal,
    TimeProvider time,
    ILogger<LinkoSyncService> logger)
{
    public const string SourceState = "source";

    /// <summary>Шаг и состояние синхронизации брони складов (снимок «Забронировано»).</summary>
    public const string ReservationsState = OneBase.Application.Sales.Stock.StockSnapshotBuilder.ReservationsState;
    private const string VisitsMonthState = "visits_month";
    private static readonly TimeSpan VisitsMonthInterval = TimeSpan.FromHours(6);

    private static readonly string[] Dictionaries =
    [
        "users", "product_types", "products", "borders", "markets", "market_users",
        "stocks", "price_lists", "price_list_items", "providers", "currencies", "contracts", "promotions",
    ];

    /// <summary>
    /// Отметка разовой дозагрузки скидок по строкам заказов (раздел «Акции»): строки, загруженные раньше, скидок не имеют — один раз
    /// перечитываются заказы свежего окна и истории, дальше — обычное обновление.
    /// </summary>
    public const string OrderDiscountsState = "order_discounts";

    /// <summary>Самая ранняя дата (создания или приёмки, было и стало) среди заказов и возвратов, которые пришли в этой синхронизации.</summary>
    public DateOnly? EarliestChanged { get; private set; }

    private void Changed(DateOnly? date)
    {
        if (date is { } d && (EarliestChanged is null || d < EarliestChanged))
        {
            EarliestChanged = d;
        }
    }

    public async Task<LinkoSyncReport> SyncAsync(LinkoSyncMode mode, CancellationToken ct = default)
    {
        var started = time.GetUtcNow();
        var results = new List<LinkoEntityResult>();
        var connection = await settings.GetAsync(ct);

        if (mode == LinkoSyncMode.Reset)
        {
            progress.Step("Очистка старых данных", null);
            await PurgeAsync(ct);
        }
        else if (await SourceChangedAsync(connection.BaseUrl, ct) is { } message)
        {
            logger.LogWarning("Linko: синхронизация не запущена — {Message}", message);
            await SetErrorAsync(SourceState, message, ct);
            return new LinkoSyncReport(started, time.GetUtcNow(), [new LinkoEntityResult(SourceState, 0, message)]);
        }

        await MarkSourceAsync(connection.BaseUrl, ct);

        // Первая загрузка (или после очистки) — всегда полная.
        var full = mode != LinkoSyncMode.Incremental
            || !await db.LinkoSyncStates.AnyAsync(s => s.Entity == "orders" && s.LastSuccessAt != null, ct);
        // Ежедневная сверка — полная загрузка свежего окна, но без истории (её хватает раз при подключении и по кнопке).
        var history = full && mode != LinkoSyncMode.Reconcile;
        var backfillDiscounts = (await db.LinkoSyncStates.AsNoTracking().FirstOrDefaultAsync(s => s.Entity == OrderDiscountsState, ct))?.LastSuccessAt is null;
        progress.Plan(PlanOf(full, connection.HasPlanCredentials, history, backfillDiscounts && !history));

        // 1. Справочники.
        foreach (var entity in Dictionaries)
        {
            results.Add(await RunStepAsync(entity, "Справочники", accumulate: false, state => entity switch
            {
                "users" => SyncUsersAsync(ct),
                "product_types" => SyncProductTypesAsync(full ? null : state.LastTm, ct),
                // Единицы товаров появились позже: пока хоть у одного её нет — справочник товаров читается целиком (315 строк).
                "products" => SyncProductsAsync(full || db.LinkoProducts.Any(p => p.Measurement == null) ? null : state.LastTm, ct),
                "borders" => SyncBordersAsync(full ? null : state.LastTm, ct),
                "markets" => SyncMarketsAsync(full ? null : state.LastTm, ct),
                "market_users" => SyncMarketUsersAsync(ct),
                "stocks" => SyncStocksAsync(full ? null : state.LastTm, ct),
                "price_lists" => SyncPriceListsAsync(full ? null : state.LastTm, ct),
                "price_list_items" => SyncPriceListItemsAsync(full ? null : state.LastTm, ct),
                "providers" => SyncProvidersAsync(ct),
                "currencies" => SyncCurrenciesAsync(ct),
                "contracts" => SyncContractsAsync(full ? null : state.LastTm, ct),
                "promotions" => SyncPromotionsAsync(full ? null : state.LastTm, ct),
                _ => throw new InvalidOperationException($"Неизвестный справочник Linko: {entity}"),
            }, ct));
        }

        // 2. Документы: текущий и прошлый месяц (при полной загрузке) или изменения.
        var (recentFrom, recentTo) = RecentWindow();
        var phase = full ? "Текущий и прошлый месяц" : "Обновление";
        results.Add(await RunStepAsync("orders", phase, accumulate: false, state =>
            SyncOrdersAsync(full || backfillDiscounts || state.LastTm is null ? Window(recentFrom, recentTo) : Since(state.LastTm), ct), ct));
        results.Add(await RunStepAsync("order_returns", phase, accumulate: false, state =>
            SyncReturnsAsync(full || state.LastTm is null ? Window(recentFrom, recentTo) : Since(state.LastTm), ct), ct));
        results.Add(await RunStepAsync("visits", phase, accumulate: false, _ => SyncVisitsAsync(full, recentFrom, recentTo, ct), ct));

        // Склад и деньги: остатки (штуки), перемещения (завод → склады регионов — первичка), платежи.
        results.Add(await RunStepAsync("product_balances", phase, accumulate: false, state =>
            SyncProductBalancesAsync(full || state.LastTm is null, state.LastTm, ct), ct));
        if (results[^1].Error is null)
        {
            await RecordStockMorningAsync(ct);
        }
        results.Add(await RunStepAsync("stock_transfers", phase, accumulate: false, state =>
            SyncStockTransfersAsync(full || state.LastTm is null, state.LastTm, ct), ct));
        // Бронь — снимок целиком при каждой загрузке, рядом с остатками: только подтверждённые (ещё не отданные) перемещения.
        results.Add(await RunStepAsync(ReservationsState, phase, accumulate: false, _ => SyncReservationsAsync(ct), ct));
        results.Add(await RunStepAsync("payments", phase, accumulate: false, state =>
            SyncPaymentsAsync(full || state.LastTm is null ? Window(recentFrom, recentTo) : Since(state.LastTm), ct), ct));

        await EnsureRegionsAsync(ct);

        // Планы агентов из API планов Linko (staff_balance) — если задан его токен.
        if (connection.HasPlanCredentials)
        {
            results.Add(await RunStepAsync("staff_balance", "Планы агентов", accumulate: false, state => SyncStaffPlansAsync(full || state.LastTm is null, state.LastTm, ct), ct));
        }

        cacheSignal.Invalidate(); // свежие месяцы и планы уже видны в дашбордах

        // 3. История — после того как свежие данные уже доступны.
        if (history)
        {
            var (historyFrom, _) = BackfillWindow();
            var historyTo = recentFrom.AddDays(-1);
            if (historyFrom <= historyTo)
            {
                results.Add(await RunStepAsync("orders", "История", accumulate: true, _ => SyncOrdersAsync(Window(historyFrom, historyTo), ct), ct));
                results.Add(await RunStepAsync("order_returns", "История", accumulate: true, _ => SyncReturnsAsync(Window(historyFrom, historyTo), ct), ct));
                results.Add(await RunStepAsync("visits", "История", accumulate: true, _ => SyncVisitRangeAsync(historyFrom, historyTo, ct), ct));
                await EnsureRegionsAsync(ct);
            }
        }
        else if (backfillDiscounts)
        {
            // Разовая дозагрузка скидок по строкам: только заказы истории (возвраты и визиты от этого не меняются).
            var (historyFrom, _) = BackfillWindow();
            var historyTo = recentFrom.AddDays(-1);
            if (historyFrom <= historyTo)
            {
                results.Add(await RunStepAsync("orders", "История", accumulate: true, _ => SyncOrdersAsync(Window(historyFrom, historyTo), ct), ct));
            }
        }

        if (backfillDiscounts && results.Where(r => r.Entity == "orders").All(r => r.Error is null))
        {
            var state = await ReloadStateAsync(OrderDiscountsState, ct);
            state.LastRunAt = time.GetUtcNow();
            state.LastSuccessAt = state.LastRunAt;
            state.LastRows = results.Where(r => r.Entity == "orders").Sum(r => r.Rows);
            state.LastError = null;
            await db.SaveChangesAsync(ct);
        }

        results.Add(await RunStepAsync("kpi_plans", "Планы Linko", accumulate: false, _ => SyncKpiPlansAsync(ct), ct));
        if (mode == LinkoSyncMode.Reconcile)
        {
            var state = await ReloadStateAsync(LinkoSyncSchedule.ReconcileState, ct);
            state.LastRunAt = time.GetUtcNow();
            state.LastSuccessAt = state.LastRunAt;
            state.LastRows = results.Sum(r => r.Rows);
            state.LastError = results.FirstOrDefault(r => r.Error is not null) is { } failed ? $"{failed.Entity}: {failed.Error}" : null;
            await db.SaveChangesAsync(ct);
        }

        return new LinkoSyncReport(started, time.GetUtcNow(), results);
    }

    /// <summary>
    /// План шагов для индикатора «сколько выполнено»: те же entity и phase, что у шагов ниже. Вес — примерная доля времени:
    /// при полной загрузке основное время уходит на историю заказов и визитов, справочники — быстрые.
    /// </summary>
    private IReadOnlyList<LinkoSyncPlanStep> PlanOf(bool full, bool staffPlans, bool history, bool backfillDiscounts = false)
    {
        var phase = full ? "Текущий и прошлый месяц" : "Обновление";
        var steps = Dictionaries
            .Select(d => new LinkoSyncPlanStep(d, "Справочники", d is "markets" or "market_users" or "price_list_items" ? 2 : 1))
            .ToList();
        steps.AddRange(
        [
            new("orders", phase, 6), new("order_returns", phase, 2), new("visits", phase, 6),
            new("product_balances", phase, 2), new("stock_transfers", phase, 2), new(ReservationsState, phase, 1), new("payments", phase, 2),
        ]);
        if (staffPlans)
        {
            steps.Add(new("staff_balance", "Планы агентов", 2));
        }

        if (history && BackfillWindow().From <= RecentWindow().From.AddDays(-1))
        {
            steps.AddRange([new("orders", "История", 30), new("order_returns", "История", 6), new("visits", "История", 30)]);
        }
        else if (backfillDiscounts && BackfillWindow().From <= RecentWindow().From.AddDays(-1))
        {
            steps.Add(new("orders", "История", 30));
        }

        steps.Add(new("kpi_plans", "Планы Linko", 3));
        steps.Add(new(null, "Пересчёт отчётов", 2)); // прогрев отчётов в LinkoSyncCoordinator
        return steps;
    }

    /// <summary>Окно полной загрузки документов: с 1-го числа (BackfillMonths назад) по конец текущего месяца.</summary>
    public (DateOnly From, DateOnly To) BackfillWindow()
    {
        var first = MonthStart(Today());
        return (first.AddMonths(-options.Sync.BackfillMonths), first.AddMonths(1).AddDays(-1));
    }

    /// <summary>Свежее окно: с 1-го числа прошлого месяца по конец текущего.</summary>
    private (DateOnly From, DateOnly To) RecentWindow()
    {
        var first = MonthStart(Today());
        return (first.AddMonths(-1), first.AddMonths(1).AddDays(-1));
    }

    private DateOnly Today() => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    private static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);

    // ---------- Очистка и источник данных ----------

    /// <summary>
    /// Что удаляет «Очистить данные и загрузить заново»: копию Linko (схема linko) и планы ТП из API планов Linko (sales."StaffPlans").
    /// Данные OneBase остаются: направления, регионы с направлением, СВР и дилером, планы РОП и «Завод» (sales."RegionPlans"),
    /// планы и профили агентов, цели. Регион — строка на филиал Linko: после загрузки филиал находит свой регион по LinkoBranchId
    /// (EnsureRegionsAsync добавляет новые филиалы и обновляет название известных по последнему заказу). Удалять регионы нельзя ещё и потому,
    /// что планы регионов ушли бы с ними каскадом. TRUNCATE без CASCADE: на эти таблицы не ссылается ничего, что остаётся.
    /// </summary>
    public static readonly IReadOnlyList<string> PurgedTables =
    [
        "linko.\"OrderLines\"", "linko.\"Orders\"", "linko.\"OrderReturnLines\"", "linko.\"OrderReturns\"",
        "linko.\"Visits\"", "linko.\"Markets\"", "linko.\"MarketUsers\"", "linko.\"Users\"", "linko.\"Products\"",
        "linko.\"ProductTypes\"", "linko.\"Borders\"", "linko.\"KpiPlans\"", "linko.\"SyncState\"",
        "linko.\"Stocks\"", "linko.\"ProductBalances\"", "linko.\"Reservations\"", "linko.\"StockTransferLines\"", "linko.\"StockTransfers\"",
        "linko.\"Payments\"", "linko.\"PriceLists\"", "linko.\"PriceListItems\"", "linko.\"Providers\"",
        "linko.\"Currencies\"", "linko.\"Contracts\"", "linko.\"Promotions\"", "linko.\"PromotionProducts\"",
        "sales.\"StaffPlans\"", "sales.\"StaffIndicators\"",
    ];

    private static readonly string PurgeSql = "TRUNCATE " + string.Join(", ", PurgedTables);

    /// <summary>Очистка перед загрузкой заново — только то, что пришло из Linko (<see cref="PurgedTables"/>).</summary>
    private async Task PurgeAsync(CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(PurgeSql, ct);
        cacheSignal.InvalidateHistory();
        logger.LogWarning("Данные Linko очищены перед полной загрузкой; оргструктура и планы OneBase сохранены");
    }

    private async Task<string?> SourceChangedAsync(string baseUrl, CancellationToken ct)
    {
        var row = await db.Integrations.AsNoTracking().FirstOrDefaultAsync(i => i.Code == LinkoSettingsStore.Code, ct);
        if (row?.DataSourceUrl is not { Length: > 0 } source || SameHost(source, baseUrl))
        {
            return null;
        }

        return $"Сервер Linko изменён: данные в OneBase загружены с {Host(source)}, а подключение настроено на {Host(baseUrl)}. " +
               "Чтобы не смешивать данные, нажмите «Очистить данные и загрузить заново».";
    }

    private async Task MarkSourceAsync(string baseUrl, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var row = await db.Integrations.FirstOrDefaultAsync(i => i.Code == LinkoSettingsStore.Code, ct);
        if (row is null)
        {
            row = new IntegrationConnection { Code = LinkoSettingsStore.Code, DepartmentCode = LinkoSettingsStore.Department };
            db.Integrations.Add(row);
        }

        row.DataSourceUrl = baseUrl;
        await db.LinkoSyncStates.Where(s => s.Entity == SourceState).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    private static bool SameHost(string a, string b) => string.Equals(Host(a), Host(b), StringComparison.OrdinalIgnoreCase);

    private static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;

    /// <summary>
    /// Каждый филиал (branch) из заказов — регион OneBase: новый добавляется без направления, пока его не назначат; у известного название
    /// обновляется по последнему заказу филиала (регионы при перезагрузке не удаляются, а филиал в Linko могли переименовать).
    /// </summary>
    private async Task EnsureRegionsAsync(CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        // Последний заказ филиала — номер заказа Linko растёт со временем.
        var branches = await db.LinkoOrders
            .Where(o => o.BranchId != null)
            .GroupBy(o => o.BranchId!.Value)
            .Select(g => new { Id = g.Key, LastOrder = g.Max(o => o.Id), AnyName = g.Max(o => o.BranchName) })
            .ToListAsync(ct);
        var lastOrders = branches.Select(b => b.LastOrder).ToList();
        var latest = await db.LinkoOrders
            .Where(o => lastOrders.Contains(o.Id))
            .Select(o => new { Branch = o.BranchId!.Value, o.BranchName })
            .ToDictionaryAsync(o => o.Branch, o => o.BranchName, ct);

        var regions = await db.SalesRegions.ToListAsync(ct);
        db.SalesRegions.AddRange(SyncRegions(regions, branches.Select(b => new LinkoBranch(b.Id, latest.GetValueOrDefault(b.Id), b.AnyName)), time.GetUtcNow()));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    /// <summary>Филиал Linko из заказов: название в его последнем заказе и любое название из его заказов (если в последнем пусто).</summary>
    public sealed record LinkoBranch(long Id, string? LatestName, string? AnyName);

    /// <summary>
    /// Регионы по филиалам заказов. У известного региона название меняется на название из последнего заказа филиала (UpdatedAt — когда),
    /// направление, СВР и дилер — данные OneBase — остаются; пустое название в последнем заказе ничего не меняет. Возвращает регионы новых
    /// филиалов: название — из последнего заказа, иначе любое из заказов, иначе «Филиал {id}».
    /// </summary>
    public static List<SalesRegion> SyncRegions(IEnumerable<SalesRegion> regions, IEnumerable<LinkoBranch> branches, DateTimeOffset now)
    {
        static string? Name(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

        var known = regions.ToDictionary(r => r.LinkoBranchId);
        var added = new List<SalesRegion>();
        foreach (var branch in branches)
        {
            var latest = Name(branch.LatestName);
            if (!known.TryGetValue(branch.Id, out var region))
            {
                added.Add(new SalesRegion { LinkoBranchId = branch.Id, Name = latest ?? Name(branch.AnyName) ?? $"Филиал {branch.Id}" });
            }
            else if (latest is not null && region.Name != latest)
            {
                region.Name = latest;
                region.UpdatedAt = now;
            }
        }

        return added;
    }

    // ---------- Шаги ----------

    private async Task<LinkoEntityResult> RunStepAsync(
        string entity,
        string phase,
        bool accumulate,
        Func<LinkoSyncState, Task<(int Rows, decimal? MaxTm)>> work,
        CancellationToken ct)
    {
        progress.Step(phase, entity);
        var state = await ReloadStateAsync(entity, ct);
        state.LastRunAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        var snapshot = new LinkoSyncState { Entity = entity, LastTm = state.LastTm, LastRows = state.LastRows };

        try
        {
            var (rows, maxTm) = await work(snapshot);

            state = await ReloadStateAsync(entity, ct);
            state.LastTm = Max(state.LastTm, maxTm);
            state.LastSuccessAt = time.GetUtcNow();
            state.LastError = null;
            state.LastRows = accumulate ? state.LastRows + rows : rows;
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Linko {Entity} ({Phase}): {Rows} записей", entity, phase, rows);
            return new LinkoEntityResult(entity, rows, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Linko {Entity}: ошибка синхронизации", entity);
            await SetErrorAsync(entity, ex.Message, ct);
            return new LinkoEntityResult(entity, 0, ex.Message);
        }
    }

    /// <summary>
    /// Утренний снимок остатков для своей истории (StockMornings): первая удачная загрузка остатков за день до Sales:StockMorningUntilHour.
    /// Ошибка снимка загрузку не останавливает — день просто останется без опоры, и аутсток восстановит его, как раньше.
    /// </summary>
    private async Task RecordStockMorningAsync(CancellationToken ct)
    {
        try
        {
            db.ChangeTracker.Clear();
            var rows = await OneBase.Application.Sales.Stock.StockMornings.RecordAsync(db, options, time.GetUtcNow(), ct);
            if (rows > 0)
            {
                logger.LogInformation("Утренний снимок остатков: {Rows} строк", rows);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            logger.LogWarning(ex, "Утренний снимок остатков не записан");
        }
    }

    private async Task SetErrorAsync(string entity, string message, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var state = await ReloadStateAsync(entity, ct);
        state.LastRunAt = time.GetUtcNow();
        state.LastError = message.Length > 1000 ? message[..1000] : message;
        await db.SaveChangesAsync(ct);
    }

    private async Task<LinkoSyncState> ReloadStateAsync(string entity, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var state = await db.LinkoSyncStates.FirstOrDefaultAsync(s => s.Entity == entity, ct);
        if (state is null)
        {
            state = new LinkoSyncState { Entity = entity };
            db.LinkoSyncStates.Add(state);
        }

        return state;
    }

    // ---------- Справочники ----------

    private async Task<(int, decimal?)> SyncUsersAsync(CancellationToken ct)
    {
        var rows = await client.ReadAllAsync<LinkoUserDto>("users", null, page => UpsertAsync(
            page, d => d.Id, db.LinkoUsers,
            d => new LinkoUser { Id = d.Id },
            (d, e) =>
            {
                e.Username = d.Username;
                e.FirstName = d.FirstName;
                e.SecondName = d.SecondName;
                e.IsActive = d.IsActive ?? false;
                e.JobId = d.Job?.Id;
                e.JobName = d.Job?.Name;
                e.PositionId = d.Position?.Id;
                e.PositionName = d.Position?.Name;
            }, ct), ct);
        return (rows, null);
    }

    private async Task<(int, decimal?)> SyncProductTypesAsync(decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoProductTypeDto>("product_types", Since(cursor), page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoProductTypes,
                d => new LinkoProductType { Id = d.Id, Name = d.Name ?? "" },
                (d, e) =>
                {
                    e.Name = d.Name ?? "";
                    e.ParentId = d.Parent?.Id;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncProductsAsync(decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoProductDto>("products", Since(cursor), page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoProducts,
                d => new LinkoProduct { Id = d.Id, Name = d.Name ?? "" },
                (d, e) =>
                {
                    e.Name = d.Name ?? "";
                    e.Code = d.Code;
                    e.TypeId = d.Type?.Id;
                    e.IsWeighted = d.Measurement?.IsWeighted ?? false;
                    e.Measurement = d.Measurement?.Name?.Trim() is { Length: > 0 } unit ? unit[..Math.Min(unit.Length, 16)] : null;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncBordersAsync(decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoBorderDto>("borders", Since(cursor), page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoBorders,
                d => new LinkoBorder { Id = d.Id, Name = d.Name ?? "" },
                (d, e) =>
                {
                    e.Name = d.Name ?? "";
                    e.ParentId = d.ParentId;
                    e.IsDelete = d.IsDelete ?? false;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncMarketsAsync(decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoMarketDto>("markets", Since(cursor), page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoMarkets,
                d => new LinkoMarket { Id = d.Id, Name = d.Name ?? "" },
                (d, e) =>
                {
                    e.Name = d.Name ?? "";
                    e.MarketTypeId = d.MarketType?.Id;
                    e.MarketTypeName = d.MarketType?.Name;
                    e.ResponsibleAgentId = d.ResponsibleAgent?.Id;
                    e.BranchId = d.Branch?.Id;
                    e.BranchName = d.Branch?.Name;
                    e.Address = d.Address;
                    e.Lat = d.Location?.Lat;
                    e.Lon = d.Location?.Lon;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncMarketUsersAsync(CancellationToken ct)
    {
        var rows = await client.ReadAllAsync<LinkoMarketUserDto>("market_users", null, page => UpsertAsync(
            page, d => d.Id, db.LinkoMarketUsers,
            d => new LinkoMarketUser { Id = d.Id },
            (d, e) =>
            {
                e.UserId = d.UserId;
                e.MarketId = d.MarketId;
                e.IsDelete = d.IsDelete ?? false;
            }, ct), ct);
        return (rows, null);
    }

    private async Task<(int, decimal?)> SyncStocksAsync(decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoStockDto>("stocks", Since(cursor), page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoStocks,
                d => new LinkoStock { Id = d.Id, Name = d.Name ?? "" },
                (d, e) =>
                {
                    e.Name = d.Name ?? "";
                    e.Code = d.Code;
                    e.Address = d.Address;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncPriceListsAsync(decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoPriceListDto>("price_lists", Since(cursor), page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoPriceLists,
                d => new LinkoPriceList { Id = d.Id, Name = d.Name ?? "" },
                (d, e) =>
                {
                    e.Name = d.Name ?? "";
                    e.CurrencyId = d.CurrencyId;
                    e.Code = d.Code;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncPriceListItemsAsync(decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoPriceListItemDto>("price_list_items", Since(cursor), page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoPriceListItems,
                d => new LinkoPriceListItem { Id = d.Id },
                (d, e) =>
                {
                    e.ProductId = d.ProductId;
                    e.PriceListId = d.PriceListId;
                    e.Price = d.Price ?? 0;
                    e.CurrencyId = d.CurrencyId;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncProvidersAsync(CancellationToken ct)
    {
        var rows = await client.ReadAllAsync<LinkoProviderDto>("providers", null, page => UpsertAsync(
            page, d => d.Id, db.LinkoProviders,
            d => new LinkoProvider { Id = d.Id, Name = d.Name ?? "" },
            (d, e) =>
            {
                e.Name = d.Name ?? "";
                e.Tm = d.Tm ?? 0;
            }, ct), ct);
        return (rows, null);
    }

    /// <summary>Валюты Linko отдаёт простым массивом, без results и без пагинации.</summary>
    private async Task<(int, decimal?)> SyncCurrenciesAsync(CancellationToken ct)
    {
        var list = await client.ListAsync<LinkoCurrencyDto>("currencies/", ct);
        await UpsertAsync(list, d => d.Id, db.LinkoCurrencies,
            d => new LinkoCurrency { Id = d.Id, Name = d.Name ?? "" },
            (d, e) => e.Name = d.Name ?? "", ct);
        return (list.Count, null);
    }

    private async Task<(int, decimal?)> SyncContractsAsync(decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoContractDto>("contracts", Since(cursor), page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoContracts,
                d => new LinkoContract { Id = d.Id },
                (d, e) =>
                {
                    e.Date = d.Date is { } date ? DateOnly.FromDateTime(date) : null;
                    e.Number = d.Number;
                    e.Status = d.Status;
                    e.IsDelete = d.IsDelete ?? false;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    /// <summary>
    /// Остатки (в штуках). Полная загрузка — снимок целиком: строки, которых в Linko больше нет, удаляются из копии.
    /// Обновление — только изменённые (tm ≥ last_tm).
    /// </summary>
    private async Task<(int, decimal?)> SyncProductBalancesAsync(bool full, decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var seen = new HashSet<(long, long)>();
        var rows = await client.ReadAllAsync<LinkoProductBalanceDto>("product_balances", full ? null : Since(cursor), async page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            progress.AddRows(page.Count);
            var items = page.Where(p => p.Product is not null && p.Stock is not null)
                .GroupBy(p => (Product: p.Product!.Id, Stock: p.Stock!.Id))
                .Select(g => g.Last())
                .ToList();
            var products = items.Select(i => i.Product!.Id).Distinct().ToList();
            var existing = await db.LinkoProductBalances.Where(b => products.Contains(b.ProductId)).ToListAsync(ct);
            var byKey = existing.ToDictionary(b => (b.ProductId, b.StockId));

            foreach (var item in items)
            {
                var k = (item.Product!.Id, item.Stock!.Id);
                seen.Add(k);
                if (!byKey.TryGetValue(k, out var entity))
                {
                    entity = new LinkoProductBalance { ProductId = k.Item1, StockId = k.Item2 };
                    db.LinkoProductBalances.Add(entity);
                    byKey[k] = entity;
                }

                entity.Balance = item.Balance ?? 0;
                entity.Tm = item.Tm ?? 0;
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }, ct);

        if (full && rows > 0)
        {
            var stale = (await db.LinkoProductBalances.Select(b => new { b.ProductId, b.StockId }).ToListAsync(ct))
                .Where(b => !seen.Contains((b.ProductId, b.StockId)))
                .GroupBy(b => b.StockId);
            foreach (var group in stale)
            {
                var products = group.Select(b => b.ProductId).ToList();
                await db.LinkoProductBalances.Where(b => b.StockId == group.Key && products.Contains(b.ProductId)).ExecuteDeleteAsync(ct);
            }
        }

        return (rows, maxTm);
    }

    /// <summary>Перемещения между складами: при полной загрузке — все (их немного), при обновлении — изменённые по last_tm.</summary>
    private async Task<(int, decimal?)> SyncStockTransfersAsync(bool full, decimal? cursor, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoStockTransferDto>("stock_transfers", full ? null : Since(cursor), async page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            var ids = page.Select(p => p.Id).ToList();

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.LinkoStockTransferLines.Where(l => ids.Contains(l.TransferId)).ExecuteDeleteAsync(ct);
            await UpsertAsync(page, d => d.Id, db.LinkoStockTransfers,
                d => new LinkoStockTransfer { Id = d.Id, Status = "" },
                (d, e) =>
                {
                    e.Status = d.Status ?? "";
                    e.FromStockId = d.FromStock?.Id;
                    e.ToStockId = d.ToStock?.Id;
                    e.CreatedAt = d.CreatedDate;
                    e.CreatedDate = d.CreatedDate is { } c ? DateOnly.FromDateTime(c) : null;
                    e.DeliveryDate = d.DateDelivery is { } dd ? DateOnly.FromDateTime(dd) : null;
                    e.GivenAt = d.GivenTime;
                    e.AcceptedAt = d.AcceptedTime;
                    e.AcceptedDate = d.AcceptedTime is { } a ? DateOnly.FromDateTime(a) : null;
                    e.TotalWeight = d.TotalWeight ?? 0;
                    e.TotalPrice = d.TotalPrice ?? 0;
                    e.PriceListId = d.PriceListId;
                    e.CurrencyId = d.CurrencyId;
                    e.InvoiceNumber = d.InvoiceNumber;
                    e.Tm = d.Tm ?? 0;
                }, ct);

            db.LinkoStockTransferLines.AddRange(page.SelectMany(t => (t.Products ?? []).Select(l => new LinkoStockTransferLine
            {
                Id = l.Id,
                TransferId = t.Id,
                ProductId = l.Product?.Id,
                Amount = l.Amount ?? 0,
                TotalWeight = l.TotalWeight ?? 0,
                TotalWeightNetto = l.TotalWeightNetto ?? 0,
                Price = l.Price ?? 0,
                TotalPrice = l.TotalPrice ?? 0,
            })));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }, ct);
        return (rows, maxTm);
    }

    /// <summary>
    /// Бронь складов — снимок целиком на каждой синхронизации: строки перемещений в Sales:ReservedTransferStatuses (по умолчанию только
    /// подтверждённые, approved; по складу-отправителю) и заказов в Sales:ReservedOrderStatuses (по умолчанию ни одного; по складу заказа), сумма
    /// по складу и товару. Сервер вернул документ другого статуса — фильтр не применён: шаг падает (читать все документы нельзя), прежний
    /// снимок остаётся.
    /// </summary>
    private async Task<(int, decimal?)> SyncReservationsAsync(CancellationToken ct)
    {
        var sums = new Dictionary<(long Stock, long Product), LinkoReservation>();
        void Add(long? stock, IEnumerable<(long? Product, decimal? Amount, decimal? Weight)> lines)
        {
            if (stock is not { } s)
            {
                return;
            }

            foreach (var g in lines.Where(l => l.Product is not null).GroupBy(l => l.Product!.Value))
            {
                if (!sums.TryGetValue((s, g.Key), out var r))
                {
                    sums[(s, g.Key)] = r = new LinkoReservation { StockId = s, ProductId = g.Key };
                }

                r.Amount += g.Sum(l => l.Amount ?? 0);
                r.Weight += g.Sum(l => l.Weight ?? 0);
                r.Documents++;
            }
        }

        static void Filtered(string entity, string status, string? actual)
        {
            if (!string.Equals(actual, status, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Linko {entity}: фильтр status={status} не применён (пришёл документ «{actual}») — бронь не обновлена.");
            }
        }

        var documents = 0;
        foreach (var status in options.ReservedOrderStatuses)
        {
            documents += await client.ReadAllAsync<LinkoOrderDto>("orders", new Dictionary<string, string?> { ["status"] = status }, page =>
            {
                foreach (var o in page)
                {
                    Filtered("orders", status, o.Status);
                    Add(o.Stock?.Id, (o.Products ?? []).Select(l => (l.Product?.Id, l.Amount, l.TotalWeight)));
                }

                progress.AddRows(page.Count);
                return Task.CompletedTask;
            }, ct);
        }

        foreach (var status in options.ReservedTransferStatuses)
        {
            documents += await client.ReadAllAsync<LinkoStockTransferDto>("stock_transfers", new Dictionary<string, string?> { ["status"] = status }, page =>
            {
                foreach (var t in page)
                {
                    Filtered("stock_transfers", status, t.Status);
                    Add(t.FromStock?.Id, (t.Products ?? []).Select(l => (l.Product?.Id, l.Amount, l.TotalWeight)));
                }

                progress.AddRows(page.Count);
                return Task.CompletedTask;
            }, ct);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LinkoReservations.ExecuteDeleteAsync(ct);
        db.LinkoReservations.AddRange(sums.Values);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return (documents, null);
    }

    /// <summary>Платежи: при полной загрузке — свежее окно (по дате создания), при обновлении — изменённые по last_tm.</summary>
    private async Task<(int, decimal?)> SyncPaymentsAsync(Dictionary<string, string?> filters, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoPaymentDto>("payments", filters, page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            return UpsertAsync(page, d => d.Id, db.LinkoPayments,
                d => new LinkoPayment { Id = d.Id },
                (d, e) =>
                {
                    e.Amount = d.Amount ?? 0;
                    e.CurrencyId = d.Currency?.Id is > 0 ? d.Currency.Id : null;
                    e.CurrencyName = d.Currency?.Name;
                    e.MarketId = d.Market?.Id is > 0 ? d.Market.Id : null;
                    e.PaymentType = d.PaymentType;
                    e.Type = d.Type;
                    e.Status = d.Status;
                    e.UserId = d.User?.Id is > 0 ? d.User.Id : null; // пустой объект {} — нет агента
                    e.CreatedDate = d.CreatedDate is { } c ? DateOnly.FromDateTime(c) : null;
                    e.AcceptedAt = d.AcceptedTime;
                    e.OrderId = d.OrderId;
                    e.IsDelete = d.IsDelete ?? false;
                    e.Tm = d.Tm ?? 0;
                }, ct);
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncKpiPlansAsync(CancellationToken ct)
    {
        var (from, to) = BackfillWindow();
        var rows = await client.ReadAllAsync<LinkoKpiPlanDto>("kpi_plans", Window(from, to.AddMonths(12)), page => UpsertAsync(
            page, d => d.Id, db.LinkoKpiPlans,
            d => new LinkoKpiPlan { Id = d.Id },
            (d, e) =>
            {
                e.UserId = d.User?.Id;
                e.Year = d.Year;
                e.Month = d.Month;
                e.Plan = d.Plan ?? 0;
                e.IndicatorId = d.PerformanceIndicator?.Id;
                e.IndicatorName = d.PerformanceIndicator?.Name;
            }, ct), ct);
        return (rows, null);
    }

    // ---------- Документы ----------

    private async Task<(int, decimal?)> SyncOrdersAsync(Dictionary<string, string?> filters, CancellationToken ct)
    {
        decimal? maxTm = null;

        var rows = await client.ReadAllAsync<LinkoOrderDto>("orders", filters, async page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            var ids = page.Select(p => p.Id).ToList();
            // Даты изменённых заказов — и прежние (у нас), и новые: изменение давнего месяца сбрасывает его кэш.
            Changed(await db.LinkoOrders.Where(o => ids.Contains(o.Id)).MinAsync(o => (DateOnly?)o.CreatedDate, ct));
            Changed(await db.LinkoOrders.Where(o => ids.Contains(o.Id)).MinAsync(o => o.AcceptedDate, ct));
            Changed(page.Min(p => (DateOnly?)DateOnly.FromDateTime(p.CreatedDate)));
            Changed(page.Where(p => p.AcceptedTime is not null).Select(p => (DateOnly?)DateOnly.FromDateTime(p.AcceptedTime!.Value)).Min());

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.LinkoOrderLines.Where(l => ids.Contains(l.OrderId)).ExecuteDeleteAsync(ct);
            await UpsertAsync(page, d => d.Id, db.LinkoOrders,
                d => new LinkoOrder { Id = d.Id, Status = "" },
                (d, e) =>
                {
                    e.CreatedAt = d.CreatedDate;
                    e.CreatedDate = DateOnly.FromDateTime(d.CreatedDate);
                    e.DeliveryDate = d.DateDelivery is { } dd ? DateOnly.FromDateTime(dd) : null;
                    e.AcceptedAt = d.AcceptedTime;
                    e.AcceptedDate = d.AcceptedTime is { } at ? DateOnly.FromDateTime(at) : null;
                    e.Status = d.Status ?? "";
                    e.MarketId = d.Market?.Id;
                    e.BranchId = d.Branch?.Id;
                    e.BranchName = d.Branch?.Name;
                    e.AgentId = d.Agent?.Id;
                    e.TotalPrice = d.TotalPrice ?? 0;
                    e.TotalWeight = d.TotalWeight ?? 0;
                    e.DiscountPrice = d.DiscountPrice ?? 0;
                    e.IsFullReturn = d.IsFullReturn ?? false;
                    e.Currency = d.Currency?.Name;
                    e.Tm = d.Tm ?? 0;
                }, ct);

            db.LinkoOrderLines.AddRange(page.SelectMany(o => (o.Products ?? []).Select(l => new LinkoOrderLine
            {
                Id = l.Id,
                OrderId = o.Id,
                ProductId = l.Product?.Id,
                Amount = l.Amount ?? 0,
                ReturnAmount = l.ReturnAmount ?? 0,
                Price = l.Price ?? 0,
                TotalPrice = l.TotalPrice ?? 0,
                TotalWeight = l.TotalWeight ?? 0,
                OriginPrice = l.OriginPrice ?? l.Price ?? 0,
                TotalDiscount = l.TotalDiscount ?? 0,
                DiscountPercent = l.DiscountPercent ?? 0,
            })));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }, ct);

        return (rows, maxTm);
    }

    /// <summary>Акции Linko: справочник (173 на 21.10.2026), товары акции заменяются вместе с акцией.</summary>
    private async Task<(int, decimal?)> SyncPromotionsAsync(decimal? lastTm, CancellationToken ct)
    {
        decimal? maxTm = null;
        var rows = await client.ReadAllAsync<LinkoPromotionDto>("promotions", Since(lastTm), async page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            var ids = page.Select(p => p.Id).ToList();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.LinkoPromotionProducts.Where(p => ids.Contains(p.PromotionId)).ExecuteDeleteAsync(ct);
            await UpsertAsync(page, d => d.Id, db.LinkoPromotions,
                d => new LinkoPromotion { Id = d.Id, Name = "", Type = "" },
                (d, e) =>
                {
                    e.Name = Clip((d.Name ?? $"Акция {d.Id}").Trim(), 300);
                    e.Type = d.Type ?? "";
                    e.PromotionType = d.PromotionType;
                    e.DiscountType = d.DiscountType;
                    e.Discount = d.Discount;
                    e.BeginDate = d.BeginDate is { } b ? DateOnly.FromDateTime(b) : null;
                    e.TillDate = d.TillDate is { } t ? DateOnly.FromDateTime(t) : null;
                    e.IsApplyAll = d.IsApplyAll ?? false;
                    e.Tm = d.Tm ?? 0;
                }, ct);
            db.LinkoPromotionProducts.AddRange(page
                .SelectMany(p => (p.Products ?? [])
                    .Where(x => x.Product?.Id is > 0)
                    .Select(x => new LinkoPromotionProduct { PromotionId = p.Id, ProductId = x.Product!.Id, Type = x.Type ?? "conditional", Amount = x.Amount }))
                .DistinctBy(x => (x.PromotionId, x.ProductId, x.Type)));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }, ct);
        return (rows, maxTm);
    }

    private async Task<(int, decimal?)> SyncReturnsAsync(Dictionary<string, string?> filters, CancellationToken ct)
    {
        decimal? maxTm = null;

        var rows = await client.ReadAllAsync<LinkoReturnDto>("order_returns", filters, async page =>
        {
            maxTm = Max(maxTm, page.Max(p => p.Tm));
            var ids = page.Select(p => p.Id).ToList();
            Changed(await db.LinkoOrderReturns.Where(r => ids.Contains(r.Id)).MinAsync(r => (DateOnly?)r.CreatedDate, ct));
            Changed(page.Min(p => (DateOnly?)DateOnly.FromDateTime(p.CreatedDate)));

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.LinkoOrderReturnLines.Where(l => ids.Contains(l.ReturnId)).ExecuteDeleteAsync(ct);
            await UpsertAsync(page, d => d.Id, db.LinkoOrderReturns,
                d => new LinkoOrderReturn { Id = d.Id, Status = "" },
                (d, e) =>
                {
                    e.CreatedDate = DateOnly.FromDateTime(d.CreatedDate);
                    e.Status = d.Status ?? "";
                    e.MarketId = d.Market?.Id;
                    e.AgentId = d.Agent?.Id;
                    e.BranchId = d.Branch?.Id;
                    e.BranchName = d.Branch?.Name;
                    e.TotalPrice = d.TotalPrice ?? 0;
                    e.TotalWeight = d.TotalWeight ?? 0;
                    e.Tm = d.Tm ?? 0;
                }, ct);

            db.LinkoOrderReturnLines.AddRange(page.SelectMany(r => (r.ReturnedProducts ?? []).Select(l => new LinkoOrderReturnLine
            {
                Id = l.Id,
                ReturnId = r.Id,
                OrderId = l.OrderId,
                ProductId = l.Product?.Id,
                Amount = l.Amount ?? 0,
                Price = l.Price ?? 0,
                TotalWeight = l.TotalWeight ?? 0,
            })));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }, ct);

        return (rows, maxTm);
    }

    /// <summary>
    /// Визиты (у них нет tm): при полной загрузке — свежее окно; при обновлении — за последние 3 дня,
    /// а раз в 6 часов — за весь текущий месяц (в первые дни месяца — и прошлый): статусы доезжают с опозданием.
    /// </summary>
    private async Task<(int, decimal?)> SyncVisitsAsync(bool full, DateOnly recentFrom, DateOnly recentTo, CancellationToken ct)
    {
        if (full)
        {
            var result = await SyncVisitRangeAsync(recentFrom, recentTo, ct);
            await MarkVisitsMonthAsync(ct);
            return result;
        }

        var today = Today();
        var monthState = await db.LinkoSyncStates.AsNoTracking().FirstOrDefaultAsync(s => s.Entity == VisitsMonthState, ct);
        if (monthState?.LastSuccessAt is { } last && time.GetUtcNow() - last < VisitsMonthInterval)
        {
            return await SyncVisitRangeAsync(today.AddDays(-2), today, ct);
        }

        var from = MonthStart(today);
        if (today.Day <= 3)
        {
            from = from.AddMonths(-1);
        }

        var monthResult = await SyncVisitRangeAsync(from, today, ct);
        await MarkVisitsMonthAsync(ct);
        return monthResult;
    }

    private async Task MarkVisitsMonthAsync(CancellationToken ct)
    {
        var state = await ReloadStateAsync(VisitsMonthState, ct);
        state.LastRunAt = state.LastSuccessAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    private async Task<(int, decimal?)> SyncVisitRangeAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var rows = await client.ReadAllAsync<LinkoVisitDto>("visits", Window(from, to), async page =>
        {
            await UpsertAsync(
                page, d => d.Id, db.LinkoVisits,
                d => new LinkoVisit { Id = d.Id, Status = "" },
                (d, e) =>
                {
                    e.Date = d.Date;
                    e.Day = DateOnly.FromDateTime(d.Date);
                    e.Status = d.Status ?? "";
                    e.IsInPlan = d.IsInPlan ?? false;
                    e.MarketId = d.Market?.Id;
                    e.UserId = d.User?.Id;
                }, ct);
            await AddVisitUsersAsync(page, ct);
        }, ct);
        return (rows, null);
    }

    /// <summary>
    /// Агенты, которых API пользователей Linko не отдаёт (на 05.12.2026: 595 «Кибрай 1», 477, 496 — у них тысячи визитов и заказов, а в
    /// users их нет; «Полевой контроль» считает их ТП), заводятся в справочник по визиту: id и имя, без должности — JobName = null и есть
    /// признак «известен только по визитам» (у пользователей из API должность есть всегда). Уже известных не трогаем: API пользователей главнее.
    /// </summary>
    private async Task AddVisitUsersAsync(IReadOnlyList<LinkoVisitDto> page, CancellationToken ct)
    {
        var users = page.Where(v => v.User is { Id: > 0 }).Select(v => v.User!).DistinctBy(u => u.Id).ToList();
        if (users.Count == 0)
        {
            return;
        }

        var ids = users.Select(u => u.Id).ToList();
        var known = (await db.LinkoUsers.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        var missing = users.Where(u => !known.Contains(u.Id)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        db.LinkoUsers.AddRange(missing.Select(u => new LinkoUser { Id = u.Id, Username = u.Username, FirstName = u.FirstName, SecondName = u.SecondName, IsActive = true }));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }
    // ---------- Планы агентов (staff_balance) ----------

    /// <summary>
    /// Полная загрузка — все месяцы окна истории. Обычное обновление — только если Linko сделал новый пересчёт
    /// (last_date изменился): текущий, следующий и прошлый месяц. Прошлый — при каждом пересчёте, а не только в первые 5 дней месяца:
    /// поправки закрытого месяца в Linko (премии, факт) приходят и позже, а KPI закрытого месяца иначе застывал до полной загрузки
    /// (сверка с «Полевым контролем» 05.12.2026: октябрь не перечитывался с 29.10).
    /// </summary>
    private async Task<(int, decimal?)> SyncStaffPlansAsync(bool full, decimal? lastStamp, CancellationToken ct)
    {
        var lastDate = await client.StaffLastDateAsync(ct);
        decimal? stamp = lastDate is { } d ? d.Ticks / TimeSpan.TicksPerSecond : null;

        // Справочника уровней ещё нет (первая синхронизация после появления раздела «KPI») — месяцы перечитываются и без нового пересчёта:
        // иначе оклад и премии появились бы только после следующего пересчёта Linko.
        var noIndicators = !await db.SalesStaffIndicators.AnyAsync(ct);
        if (!full && !noIndicators && stamp is not null && lastStamp is not null && stamp <= lastStamp)
        {
            return (0, lastStamp); // пересчёта не было — нечего обновлять
        }

        var today = Today();
        var current = MonthStart(today);
        // Следующий месяц — для карточки «План на следующий месяц»: планы на него появляются в Linko заранее.
        var months = new List<DateOnly> { current, current.AddMonths(1) };
        if (full)
        {
            var (from, _) = BackfillWindow();
            for (var m = current.AddMonths(-1); m >= from; m = m.AddMonths(-1))
            {
                months.Add(m);
            }
        }
        else
        {
            months.Add(current.AddMonths(-1));
        }

        var total = 0;
        var indicators = new HashSet<long>();
        foreach (var month in months)
        {
            var rows = await client.StaffBalanceAsync(month.Year, month.Month, ct);
            indicators.UnionWith(rows.Where(r => r.PerformanceIndicator is not null).Select(r => r.PerformanceIndicator!.Id));
            total += await ReplaceStaffMonthAsync(month.Year, month.Month, rows, ct);
        }

        await SyncStaffIndicatorsAsync(full, indicators, ct);
        return (total, stamp);
    }

    private static string Clip(string text, int max) => text.Length > max ? text[..max] : text;

    /// <summary>
    /// Уровни премии KPI-показателей (performance_indicator/): при полной загрузке, когда в планах появился неизвестный показатель, и не
    /// реже раза в 6 часов — уровни правят в Linko в течение месяца. Справочник заменяется целиком.
    /// </summary>
    private async Task SyncStaffIndicatorsAsync(bool full, IReadOnlySet<long> used, CancellationToken ct)
    {
        var known = await db.SalesStaffIndicators.AsNoTracking().Select(i => new { i.Id, i.LoadedAt }).ToListAsync(ct);
        var fresh = known.Count > 0 && known.Min(i => i.LoadedAt) > time.GetUtcNow().AddHours(-6);
        if (!full && fresh && used.All(id => known.Any(k => k.Id == id)))
        {
            return;
        }

        var now = time.GetUtcNow();
        var entities = (await client.PerformanceIndicatorsAsync(ct))
            .DistinctBy(i => i.Id)
            .Select(i => new SalesStaffIndicator
            {
                Id = i.Id,
                Name = Clip((i.Name ?? $"Показатель {i.Id}").Trim(), 300),
                PlanType = i.PlanType ?? "unknown",
                ForSupervisor = i.ForSupervisor ?? false,
                IsActive = i.IsActive ?? true,
                Levels = JsonSerializer.Serialize((i.Levels ?? [])
                    .OrderBy(l => l.FromAmount ?? 0)
                    .Select(l => new { from = l.FromAmount ?? 0, to = l.ToAmount, bonus = l.BonusAmount ?? 0, type = l.CalculationType ?? "" })),
                LoadedAt = now,
            })
            .ToList();
        if (entities.Count == 0)
        {
            return; // пустой ответ не стирает справочник
        }

        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SalesStaffIndicators.ExecuteDeleteAsync(ct);
        db.SalesStaffIndicators.AddRange(entities);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
    }

    private async Task<int> ReplaceStaffMonthAsync(int year, int month, IReadOnlyList<LinkoStaffBalanceDto> rows, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var entities = rows
            .Where(r => r.User is not null && r.PerformanceIndicator is not null)
            .DistinctBy(r => (r.User!.Id, r.PerformanceIndicator!.Id))
            .Select(r => new SalesStaffPlan
            {
                Year = year,
                Month = month,
                LinkoUserId = r.User!.Id,
                IndicatorId = r.PerformanceIndicator!.Id,
                IndicatorName = r.PerformanceIndicator.Name ?? $"Показатель {r.PerformanceIndicator.Id}",
                PlanType = r.PerformanceIndicator.PlanType ?? "unknown",
                Level = r.Level ?? 0,
                PlanAmount = r.PlanAmount ?? 0,
                SalesAmount = r.SalesAmount ?? 0,
                ReturnAmount = r.ReturnAmount ?? 0,
                FactAmount = r.FactAmount ?? 0,
                PlanForecast = r.PlanForecast ?? 0,
                FactPercent = r.FactPercent,
                ForecastPercent = r.ForecastPercent,
                SalaryAmount = r.SalaryAmount ?? 0,
                BonusAmount = r.BonusAmount ?? 0,
                LoadedAt = now,
            })
            .ToList();

        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SalesStaffPlans.Where(p => p.Year == year && p.Month == month).ExecuteDeleteAsync(ct);
        db.SalesStaffPlans.AddRange(entities);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        db.ChangeTracker.Clear();

        progress.AddRows(entities.Count);
        return entities.Count;
    }

    // ---------- Общее ----------

    private async Task UpsertAsync<TDto, TEntity>(
        IReadOnlyList<TDto> page,
        Func<TDto, long> key,
        DbSet<TEntity> set,
        Func<TDto, TEntity> create,
        Action<TDto, TEntity> apply,
        CancellationToken ct)
        where TEntity : class
    {
        progress.AddRows(page.Count);
        var ids = page.Select(key).Distinct().ToList();
        var existing = await set
            .Where(e => ids.Contains(EF.Property<long>(e, "Id")))
            .ToDictionaryAsync(e => (long)db.Entry(e).Property("Id").CurrentValue!, ct);

        foreach (var dto in page.DistinctBy(key))
        {
            if (!existing.TryGetValue(key(dto), out var entity))
            {
                entity = create(dto);
                set.Add(entity);
            }

            apply(dto, entity);
        }

        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    private static Dictionary<string, string?> Since(decimal? cursor) =>
        cursor is null ? [] : new() { ["last_tm"] = cursor.Value.ToString(CultureInfo.InvariantCulture) };

    private static Dictionary<string, string?> Window((DateOnly From, DateOnly To) window) => Window(window.From, window.To);

    private static Dictionary<string, string?> Window(DateOnly from, DateOnly to) => new()
    {
        ["begin_date"] = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["end_date"] = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    };

    private static decimal? Max(decimal? a, decimal? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);
}
