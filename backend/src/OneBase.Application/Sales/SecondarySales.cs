using OneBase.Application.Sales.Metrics;

namespace OneBase.Application.Sales;

// Правила вторичных продаж (дилер → торговая точка) в одном месте. Загрузчик делает только грубую выборку
// из копии Linko, а что считать продажей, возвратом и заказом для визита — решается здесь, чистыми функциями.

/// <summary>Строка заказа из копии Linko — до применения правил.</summary>
public sealed record RawOrderLine(
    long OrderId,
    string Status,
    DateOnly CreatedDate,
    DateOnly? DeliveryDate,
    DateOnly? AcceptedDate,
    long? BranchId,
    string? BranchName,
    long? AgentId,
    long? MarketId,
    long? ProductId,
    long? TypeId,
    decimal Kg,
    decimal Revenue,
    string? Currency = null,
    DateTime? AcceptedAt = null);

/// <summary>Строка возврата (returned_products) — до применения правил. Вес и сумма — по строке, не по шапке.</summary>
public sealed record RawReturnLine(
    long ReturnId,
    string Status,
    DateOnly CreatedDate,
    long? BranchId,
    string? BranchName,
    long? AgentId,
    long? MarketId,
    long? ProductId,
    long? TypeId,
    decimal Kg,
    decimal Revenue);

/// <summary>Шапка документа возврата — только для контроля качества: вес шапки против веса строк.</summary>
public sealed record RawReturnHeader(long ReturnId, string Status, DateOnly CreatedDate, string? BranchName, decimal HeaderKg, int Lines, decimal LinesKg);

/// <summary>
/// Качество данных месяца: чего не хватает и что учтено иначе, чем выглядит в Linko. Показывается пользователю,
/// чтобы «ноль» не путали с «нет данных».
/// </summary>
public sealed record SalesDataQuality(
    int DeliveredWithoutAcceptance,
    int ZeroHeaderReturns,
    decimal ZeroHeaderReturnsKg,
    int ReturnsWithoutLines,
    decimal ReturnsWithoutLinesHeaderKg,
    int AcceptedInFuture = 0,
    int InTransit = 0,
    decimal InTransitKg = 0)
{
    public static readonly SalesDataQuality Empty = new(0, 0, 0, 0, 0);
}

/// <summary>Выручка заказов в валюте, отличной от основной: курса нет, поэтому с сумами не складывается.</summary>
public sealed record CurrencyTotal(string Currency, decimal Amount, int Orders);

/// <summary>InTransit — строки «отдан» (у курьера) идущего месяца: в факт не вошли, для колонки «У курьера, кг» по регионам.</summary>
public sealed record SecondarySalesResult(
    IReadOnlyList<SaleLine> Lines,
    IReadOnlyList<SaleLine> Excluded,
    SalesDataQuality Quality,
    IReadOnlyList<CurrencyTotal>? OtherCurrency = null,
    IReadOnlyList<CurrencyTotal>? ExcludedOtherCurrency = null,
    IReadOnlyList<SaleLine>? InTransit = null);

public static class SecondarySales
{
    /// <summary>Узбекистан — UTC+5: отчётный день считается по местному времени.</summary>
    public static readonly TimeSpan CompanyOffset = TimeSpan.FromHours(5);

    /// <summary>Сегодня по местному времени.</summary>
    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(CompanyOffset).DateTime);

    /// <summary>Последний полный день — вчера по местному времени (база скорости продаж: неполный сегодняшний день её бы занижал).</summary>
    public static DateOnly LastFullDay(DateTimeOffset now) => Today(now).AddDays(-1);

    /// <summary>
    /// Последний день, который входит в отчёт: сегодня (Sales:IncludeToday, по умолчанию) — приёмки идущего дня видны сразу, на время
    /// последней синхронизации Linko (каждые 30 минут); includeToday = false — вчера, как отчётный день N в «Полевом контроле» (приёмки
    /// сегодняшнего дня тогда войдут в отчёт завтра, до тех пор они в «Качестве данных»).
    /// </summary>
    public static DateOnly ReportCutoff(DateTimeOffset now, bool includeToday = true) => includeToday ? Today(now) : LastFullDay(now);

    /// <summary>Последний день последнего закрытого месяца (до идущего календарного месяца).</summary>
    public static DateOnly ClosedThrough(DateTimeOffset now)
    {
        var today = Today(now);
        return new DateOnly(today.Year, today.Month, 1).AddDays(-1);
    }

    /// <summary>
    /// Отчётный день месяца: последний день с продажами (не позже ReportCutoff), но не дальше конца месяца.
    /// Данных за месяц ещё нет — день перед его началом (отработано 0 дней).
    /// </summary>
    public static DateOnly DataThrough(DateOnly monthStart, DateOnly? lastData)
    {
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        return lastData is null || lastData < monthStart ? monthStart.AddDays(-1) : lastData > monthEnd ? monthEnd : lastData.Value;
    }

    /// <summary>
    /// Дни приёмки «после отчётного дня» в месяце — со следующего за отчётным днём по конец месяца: заказы, принятые сегодня или с приёмкой
    /// в будущем, войдут в отчёт позже («Качество данных»). Приёмки других месяцев сюда не относятся; у закрытого месяца таких дней нет — null.
    /// </summary>
    public static (DateOnly From, DateOnly To)? AcceptedAfterReport(DateOnly monthStart, DateOnly dataThrough)
    {
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        if (dataThrough >= monthEnd)
        {
            return null;
        }

        var from = dataThrough.AddDays(1);
        return (from < monthStart ? monthStart : from, monthEnd);
    }

    /// <summary>Дата реализации заказа по настройке (по умолчанию — приёмка, accepted_time).</summary>
    public static DateOnly? SaleDate(RawOrderLine l, SaleDateField field) => field switch
    {
        SaleDateField.Accepted => l.AcceptedDate,
        SaleDateField.Delivery => l.DeliveryDate ?? l.CreatedDate,
        _ => l.CreatedDate,
    };

    /// <summary>
    /// Факт месяца по [from; to] — отчётный день включительно:
    /// заказы — статус из SoldStatuses (delivered и given; «отдан» в идущем месяце — нет, см. openMonth), дата реализации в периоде, филиал не исключён;
    /// возвраты — статус из ReturnStatuses, дата создания возврата в периоде (другой даты у возврата нет), филиал не исключён,
    /// вес и сумма по строкам документа со знаком минус.
    /// Строки исключённых филиалов («Завод») собираются отдельно — это экспорт и опт, не вторичка;
    /// строки пропускаемых филиалов (IgnoredBranches, «К К Мерч») не попадают никуда.
    /// Исключение — точки-каналы (Sales:ChannelRegions: базар, сети) из филиалов первички: в закрытом месяце (to — последний день
    /// месяца from) их строки идут во вторичку с виртуальным филиалом своего региона-канала; в идущем месяце — как раньше.
    /// channels задаёт это явно: прошлый месяц для сравнения строится в том же режиме, что текущий (ChannelsOn текущего).
    /// openMonth — месяц идёт: заказы в статусах Sales:InTransitStatuses («отдан» — у курьера) в факт не входят, а считаются в качестве
    /// данных (InTransit); в закрытом месяце они продажа, как в «Полевом контроле». acceptedNotAfter — момент загрузки заказов Linko (местное
    /// время): приёмка позже него — плановая (Linko заранее ставит в accepted_time время доставки), заказ ещё не продан и в факт не входит
    /// (считается в AcceptedInFuture). Без этих параметров — как раньше.
    /// </summary>
    public static SecondarySalesResult Build(
        IEnumerable<RawOrderLine> orders,
        IEnumerable<RawReturnLine> returns,
        IEnumerable<RawReturnHeader> returnHeaders,
        DateOnly from,
        DateOnly to,
        SalesOptions options,
        int deliveredWithoutAcceptance = 0,
        bool? channels = null,
        bool openMonth = false,
        DateTime? acceptedNotAfter = null)
    {
        var sold = options.SoldStatuses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inTransit = openMonth ? options.InTransitStatuses.ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        var inTransitOrders = new HashSet<long>();
        decimal inTransitKg = 0;
        var inTransitLines = new List<SaleLine>();
        var plannedOrders = new HashSet<long>();
        var returned = options.ReturnStatuses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lines = new List<SaleLine>();
        var excluded = new List<SaleLine>();
        var otherCurrency = new List<(string Currency, decimal Amount, long OrderId, bool Excluded)>();
        var channelsOn = channels ?? ChannelsOn(from, to, options);

        foreach (var o in orders)
        {
            if (!sold.Contains(o.Status) || SaleDate(o, options.DateField) is not { } date || date < from || date > to)
            {
                continue;
            }

            var branch = channelsOn ? ChannelBranch(o.MarketId, o.BranchName, date, options) : null;
            if (branch is null && options.IsIgnoredBranch(o.BranchName))
            {
                continue;
            }

            var isExcluded = branch is null && options.IsExcludedBranch(o.BranchName);
            if (acceptedNotAfter is { } limit && options.DateField == SaleDateField.Accepted && o.AcceptedAt is { } acceptedAt && acceptedAt > limit)
            {
                if (!isExcluded)
                {
                    plannedOrders.Add(o.OrderId);
                }

                continue;
            }

            if (inTransit.Contains(o.Status))
            {
                if (!isExcluded)
                {
                    inTransitOrders.Add(o.OrderId);
                    inTransitKg += o.Kg;
                    inTransitLines.Add(new SaleLine(date, o.AgentId, o.MarketId, branch ?? o.BranchId, o.TypeId, o.ProductId, o.Kg,
                        options.IsBaseCurrency(o.Currency) ? o.Revenue : 0, o.OrderId, o.CreatedDate));
                }

                continue;
            }
            var revenue = o.Revenue;
            if (!options.IsBaseCurrency(o.Currency))
            {
                // Курса в данных нет — выручку в долларах и т.п. с сумами не складываем; вес заказа учитывается.
                otherCurrency.Add((o.Currency!.Trim(), o.Revenue, o.OrderId, isExcluded));
                revenue = 0;
            }

            var line = new SaleLine(date, o.AgentId, o.MarketId, branch ?? o.BranchId, o.TypeId, o.ProductId, o.Kg, revenue, o.OrderId, o.CreatedDate);
            (isExcluded ? excluded : lines).Add(line);
        }

        static List<CurrencyTotal> Totals(IEnumerable<(string Currency, decimal Amount, long OrderId, bool Excluded)> source) =>
            source.GroupBy(x => x.Currency, StringComparer.OrdinalIgnoreCase)
                .Select(g => new CurrencyTotal(g.Key, g.Sum(x => x.Amount), g.Select(x => x.OrderId).Distinct().Count()))
                .OrderBy(x => x.Currency)
                .ToList();

        foreach (var r in returns)
        {
            if (!returned.Contains(r.Status) || r.CreatedDate < from || r.CreatedDate > to)
            {
                continue;
            }

            var branch = channelsOn ? ChannelBranch(r.MarketId, r.BranchName, r.CreatedDate, options) : null;
            if (branch is null && options.IsIgnoredBranch(r.BranchName))
            {
                continue;
            }

            var line = new SaleLine(r.CreatedDate, r.AgentId, r.MarketId, branch ?? r.BranchId, r.TypeId, r.ProductId, -r.Kg, -r.Revenue, null);
            (branch is null && options.IsExcludedBranch(r.BranchName) ? excluded : lines).Add(line);
        }

        var headers = returnHeaders
            .Where(h => returned.Contains(h.Status) && h.CreatedDate >= from && h.CreatedDate <= to
                        && !options.IsExcludedBranch(h.BranchName) && !options.IsIgnoredBranch(h.BranchName))
            .ToList();
        var zeroHeader = headers.Where(h => h.HeaderKg == 0 && h.LinesKg > 0).ToList();
        var noLines = headers.Where(h => h.Lines == 0 && h.HeaderKg > 0).ToList();

        return new SecondarySalesResult(lines, excluded, new SalesDataQuality(
                deliveredWithoutAcceptance,
                zeroHeader.Count,
                zeroHeader.Sum(h => h.LinesKg),
                noLines.Count,
                noLines.Sum(h => h.HeaderKg),
                plannedOrders.Count,
                inTransitOrders.Count,
                inTransitKg),
            Totals(otherCurrency.Where(x => !x.Excluded)),
            Totals(otherCurrency.Where(x => x.Excluded)),
            inTransitLines);
    }

    /// <summary>
    /// Каналы считаются за закрытый месяц: период [from; to] доходит до последнего дня месяца from, и этот день уже прошёл (today —
    /// сегодня по местному времени: в последний день идущего месяца отчётный день — он сам, но месяц ещё не закрыт).
    /// </summary>
    public static bool ChannelsOn(DateOnly from, DateOnly to, SalesOptions options, DateOnly? today = null)
    {
        var monthEnd = new DateOnly(from.Year, from.Month, 1).AddMonths(1).AddDays(-1);
        return options.ChannelRegions.Count > 0 && to >= monthEnd && monthEnd < (today ?? DateOnly.MaxValue);
    }

    /// <summary>
    /// Виртуальный филиал региона-канала для строки точки-канала из филиала первички («Завод», «К К Мерч») не раньше первого месяца
    /// канала (SalesChannelRegion.Since), иначе null.
    /// </summary>
    public static long? ChannelBranch(long? marketId, string? branchName, DateOnly date, SalesOptions options) =>
        options.IsPrimaryOrderBranch(branchName) && options.ChannelOf(marketId) is { } channel && (channel.Since is not { } since || date >= since)
            ? channel.BranchId
            : null;

    /// <summary>
    /// Заказы для сшивки с визитами (календарь визитов): визит совпадает с днём ВВОДА заказа (created_date), а приёмка обычно
    /// на сутки позже. Берутся проданные заказы, созданные в [from; to], без исключённых и пропускаемых филиалов; дата строки — дата создания.
    /// </summary>
    public static IReadOnlyList<SaleLine> VisitOrders(IEnumerable<RawOrderLine> orders, DateOnly from, DateOnly to, SalesOptions options)
    {
        var sold = options.SoldStatuses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return orders
            .Where(o => sold.Contains(o.Status) && o.CreatedDate >= from && o.CreatedDate <= to
                        && !options.IsExcludedBranch(o.BranchName) && !options.IsIgnoredBranch(o.BranchName))
            .Select(o => new SaleLine(o.CreatedDate, o.AgentId, o.MarketId, o.BranchId, o.TypeId, o.ProductId, o.Kg, o.Revenue, o.OrderId, o.CreatedDate))
            .ToList();
    }
}

/// <summary>
/// Категории отчёта поверх типов товаров Linko. У категорий из настройки — отрицательные id (−1, −2, … в порядке
/// настройки), у типов вне настройки — их собственный id: такие показываются отдельно и попадают в диагностику.
/// </summary>
public sealed class SalesCategories
{
    private readonly Dictionary<long, long> _groupOfType;
    private readonly Dictionary<long, string> _names;

    private SalesCategories(Dictionary<long, long> groupOfType, Dictionary<long, string> names)
    {
        _groupOfType = groupOfType;
        _names = names;
    }

    public static readonly SalesCategories None = new([], []);

    /// <summary>
    /// Карта по справочнику типов Linko с родителями: подтип без своей строки в настройке («Кекс 1,5 кг» → «Кекс») относится к категории
    /// ближайшего родителя из настройки — 27.10.2026 Linko разложил товары по подтипам, и категории не должны от этого пропадать.
    /// </summary>
    public static SalesCategories Build(IReadOnlyDictionary<string, string> configured, LinkoTypeTree types) => Build(configured, types.Names, types.Parents);

    public static SalesCategories Build(IReadOnlyDictionary<string, string> configured, IReadOnlyDictionary<long, string> linkoTypes,
        IReadOnlyDictionary<long, long?>? parents = null)
    {
        var groupOfType = new Dictionary<long, long>();
        var names = new Dictionary<long, string>();
        var index = 0;
        foreach (var (name, types) in configured)
        {
            var group = -(++index);
            names[group] = name;
            foreach (var part in types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (long.TryParse(part, out var type))
                {
                    groupOfType.TryAdd(type, group);
                }
            }
        }

        // Подтипы — в категорию ближайшего настроенного родителя (родители считаются по исходной настройке, а не по уже разнесённым подтипам).
        var configuredTypes = groupOfType.Keys.ToHashSet();
        foreach (var type in linkoTypes.Keys)
        {
            if (!groupOfType.ContainsKey(type) && ConfiguredAncestor(type, configuredTypes, parents) is { } ancestor)
            {
                groupOfType[type] = groupOfType[ancestor];
            }
        }

        foreach (var (type, name) in linkoTypes)
        {
            if (!groupOfType.ContainsKey(type))
            {
                groupOfType[type] = type;
                names[type] = name;
            }
        }

        return new SalesCategories(groupOfType, names);
    }

    /// <summary>Ближайший предок типа, указанный в настройке категорий; цепочка обрывается на 10 шагах (защита от петли в справочнике).</summary>
    private static long? ConfiguredAncestor(long type, IReadOnlySet<long> configured, IReadOnlyDictionary<long, long?>? parents)
    {
        if (parents is null)
        {
            return null;
        }

        var current = type;
        for (var depth = 0; depth < 10 && parents.TryGetValue(current, out var parent) && parent is { } p && p != current; depth++)
        {
            if (configured.Contains(p))
            {
                return p;
            }

            current = p;
        }

        return null;
    }

    /// <summary>
    /// Типы и все их подтипы (для правил по типам товаров, например «Поле боя»: Твизос — «Снек» и «Снек 140 г»). categories задан — подтип,
    /// который в «Настройках продаж» своя категория, не та, что у родителя (Cripzel — «Снек кг» внутри «Снек», 24.11.2026), не входит вместе со
    /// своими подтипами: такой товар считается отдельно; явно выбранный тип входит всегда.
    /// </summary>
    public static HashSet<long> WithDescendants(IEnumerable<long> roots, IReadOnlyDictionary<long, long?> parents, SalesCategories? categories = null)
    {
        var result = roots.ToHashSet();
        bool added;
        do
        {
            added = false;
            foreach (var (type, parent) in parents)
            {
                if (parent is { } p && result.Contains(p) && !result.Contains(type) && categories?.SplitsFrom(type, p) != true)
                {
                    result.Add(type);
                    added = true;
                }
            }
        }
        while (added);

        return result;
    }

    /// <summary>Подтип — своя категория из настройки, отличная от категории родителя (Cripzel — «Снек кг» внутри «Снек» — Придзел).</summary>
    public bool SplitsFrom(long type, long parent) => GroupOf(type) is { } g && IsConfigured(g) && g != GroupOf(parent);

    /// <summary>Категория отчёта для типа товара; null — у товара нет типа.</summary>
    public long? GroupOf(long? type) => type is { } t ? _groupOfType.GetValueOrDefault(t, t) : null;

    public string NameOf(long? group) =>
        group is { } g ? _names.TryGetValue(g, out var n) ? n : $"Тип {g}" : "Без категории";

    /// <summary>Группа категории отчёта по её названию из настройки; null — такой категории нет.</summary>
    public long? GroupByName(string name) =>
        _names.Where(n => n.Key < 0 && string.Equals(n.Value, name, StringComparison.OrdinalIgnoreCase)).Select(n => (long?)n.Key).FirstOrDefault();

    /// <summary>Категория из настройки отчёта (а не тип Linko вне её).</summary>
    public static bool IsConfigured(long? group) => group is < 0;

    /// <summary>Пары «тип → категория» для SQL-агрегатов.</summary>
    public IReadOnlyDictionary<long, long> Mapping => _groupOfType;
}
