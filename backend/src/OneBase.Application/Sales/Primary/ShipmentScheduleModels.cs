using OneBase.Application.Sales.Stock;

namespace OneBase.Application.Sales.Primary;

/// <summary>Клетка календаря отгрузок: день месяца, кг и вид — fact (факт первички), plan (рейс по графику впереди), missed (рейс не состоялся).</summary>
public sealed record ShipmentCell(int Day, decimal Kg, string Kind);

public static class ShipmentCellKinds
{
    public const string Fact = "fact";
    public const string Plan = "plan";
    public const string Missed = "missed";
}

/// <summary>
/// Откуда план месяца у дилера графика: plan — план месяца; lastPlan — плана на месяц нет, взят последний загруженный план этого года
/// (декабрь без плана — план ноября, как «Полевой контроль»); lastYear — плана нет ни на месяц, ни раньше в этом году, взят план того же месяца
/// прошлого года (январь — январь прошлого года); average — плана нет совсем, среднее за 6 месяцев; none — нет и отгрузок.
/// </summary>
public static class ShipmentPlanSources
{
    public const string Plan = "plan";
    public const string LastPlan = "lastPlan";
    public const string LastYear = "lastYear";
    public const string Average = "average";
    public const string None = "none";
}

/// <summary>Как строка графика найдена в первичке: регион дилера, прямой клиент, склад вне справочника регионов; none — не найдена.</summary>
public static class ShipmentBindings
{
    public const string Region = "region";
    public const string Client = "client";
    public const string Stock = "stock";
    public const string None = "none";
}

/// <summary>
/// Дилер графика за выбранный месяц. PlanKg — план первички месяца (PlanSource, см. <see cref="ShipmentPlanSources"/>; PlanFromMonth — месяц,
/// чей план взят при lastPlan; average — серым, в итоги и проценты не входит: PlanIsAverage); FactKg — первичка месяца нетто; Execution = факт ÷ план; RestKg = план − факт; TripsLeft — рейсов по графику с
/// сегодня до конца месяца (у будущего месяца — все); TripKg — вес рейса; ScheduledKg = рейсов × вес; Coverage = (факт + график) ÷ план;
/// ShortKg — остаток плана, который не влезает в макс. машины. Cells — календарь месяца, CalendarFactKg и CalendarPlanKg — его итоги.
/// Late — не брал товар дольше Sales:ShipmentLateDays; Small — самый крупный рейс месяца меньше Sales:ShipmentSmallTripKg.
/// </summary>
public sealed record ShipmentDealerRow(
    Guid Id,
    string Name,
    string Counterparty,
    string Binding,
    string? PartyName,
    bool HasStock,
    IReadOnlyList<int> Slots,
    IReadOnlyList<int> Weekdays,
    decimal? TruckMinKg,
    decimal? TruckMaxKg,
    string? Car,
    decimal? PlanKg,
    bool PlanIsAverage,
    string PlanSource,
    int? PlanFromMonth,
    decimal FactKg,
    decimal? Execution,
    decimal? RestKg,
    int TripsLeft,
    decimal TripKg,
    decimal ScheduledKg,
    decimal? Coverage,
    decimal ShortKg,
    DateOnly? NextTrip,
    DateOnly? LastShipment,
    int? DaysSinceLast,
    bool Late,
    bool Small,
    IReadOnlyList<ShipmentCell> Cells,
    decimal CalendarFactKg,
    decimal CalendarPlanKg);

/// <summary>
/// Колонка календаря: день, день недели (Пн — 0), сегодня ли и прошёл ли; итоги дня — факт и график, всех дилеров и без мелких (рейс меньше
/// Sales:ShipmentSmallTripKg — они по умолчанию скрыты); OverCap — факт + график дня больше дневного предела завода.
/// </summary>
public sealed record ShipmentDayColumn(
    DateOnly Date,
    int Day,
    int Weekday,
    bool IsToday,
    bool IsPast,
    decimal FactKg,
    decimal PlanKg,
    decimal FactKgLarge,
    decimal PlanKgLarge,
    bool OverCap);

/// <summary>
/// Итоги таблицы дилеров: план, остаток, выполнение и (факт + график) ÷ план — только дилеры с планом (среднее вместо плана не входит);
/// факт, график и рейсы — все дилеры. Итоги календаря — всех и без мелких.
/// </summary>
public sealed record ShipmentTotals(
    decimal PlanKg,
    decimal FactKg,
    decimal? Execution,
    decimal RestKg,
    decimal ScheduledKg,
    int TripsLeft,
    decimal? Coverage,
    int AverageDealers,
    decimal CalendarFactKg,
    decimal CalendarPlanKg,
    decimal CalendarFactKgLarge,
    decimal CalendarPlanKgLarge,
    int SmallDealers,
    decimal SmallKg);

/// <summary>Рейс ближайших дней: дилер и вес по графику; First — первый рейс дилера в окне (добивает нехватку до 15 дней).</summary>
public sealed record ShipmentUpcomingTrip(Guid DealerId, string Dealer, decimal Kg, bool First);

public sealed record ShipmentUpcomingDay(DateOnly Date, int Weekday, IReadOnlyList<ShipmentUpcomingTrip> Trips, decimal TotalKg, bool OverCap);

/// <summary>
/// Товар «Производству»: сколько нужно на рейсы окна (NeedKg — состав рейсов без учёта завода), сколько доступно на заводе (остаток − бронь),
/// сколько из этого уходит в рейсы (LoadedKg — состав рейсов с учётом завода) и сколько произвести (ShortKg = нужно − доступно, не меньше 0);
/// коробки — по весу коробки (null — коробка неизвестна). Trips — в скольких рейсах товар есть.
/// </summary>
public sealed record ShipmentNeedItem(
    long ProductId,
    string? Code,
    string Name,
    string Category,
    decimal? BoxKg,
    decimal NeedKg,
    decimal? NeedBoxes,
    decimal FactoryKg,
    decimal LoadedKg,
    decimal ShortKg,
    decimal? ShortBoxes,
    int Trips);

public sealed record ShipmentNeedCategory(string Category, decimal NeedKg, decimal FactoryKg, decimal LoadedKg, decimal ShortKg, int Items);

/// <summary>
/// «Производству»: рейсы по графику с From по To (окно Sales:ShipmentPlanDays) — их вес, что нужно по товарам, что есть на заводе и что
/// произвести. WithoutStock — дилеры окна без склада в остатках (их состав — по истории отгрузок). StockDate — дата снимка остатков.
/// </summary>
public sealed record ShipmentProduction(
    DateOnly From,
    DateOnly To,
    int Trips,
    decimal PlanKg,
    decimal NeedKg,
    decimal LoadedKg,
    decimal ShortKg,
    int ShortItems,
    IReadOnlyList<ShipmentNeedCategory> Categories,
    IReadOnlyList<ShipmentNeedItem> Items,
    DateOnly? StockDate,
    IReadOnlyList<string> WithoutStock);

public sealed record ShipmentMonthOption(int Year, int Month);

/// <summary>
/// График отгрузок постоянным дилерам за месяц: дни (колонки календаря), дилеры (календарь и таблица), итоги, ближайшие дни по графику и
/// «Производству» (окно с сегодня). Today — сегодня по Ташкенту, AsOf — дата данных первички. Configured — график заполнен.
/// </summary>
public sealed record ShipmentScheduleView(
    DateOnly Today,
    DateOnly? AsOf,
    DateTimeOffset? SyncedAt,
    DateOnly Anchor,
    decimal DayCapKg,
    int PlanDays,
    int CoverDays,
    int TopUpDays,
    decimal SmallTripKg,
    int LateDays,
    int Year,
    int Month,
    bool IsCurrentMonth,
    IReadOnlyList<ShipmentMonthOption> Months,
    IReadOnlyList<ShipmentDayColumn> Days,
    IReadOnlyList<ShipmentDealerRow> Dealers,
    ShipmentTotals Totals,
    IReadOnlyList<ShipmentUpcomingDay> Upcoming,
    ShipmentProduction Production,
    bool Configured,
    IReadOnlyList<string> Notes);

/// <summary>
/// Строка состава рейса: товар, коробки, количество в единицах Linko (коробки × в коробке), кг и сумма (у плана — по прайсу акта, у факта — сумма
/// перемещения), возврат ли (факт), дозагружен ли до мин. машины.
/// </summary>
public sealed record ShipmentTripLine(
    long? ProductId,
    string? Code,
    string Name,
    string Category,
    decimal? Boxes,
    decimal? Quantity,
    string? Unit,
    decimal Kg,
    decimal? Sum,
    bool IsReturn,
    bool TopUp);

/// <summary>Чего по нехватке до 15 дней не дали в рейс: на заводе нет (кг).</summary>
public sealed record ShipmentLack(long ProductId, string? Code, string Name, decimal Kg);

/// <summary>
/// Состав рейса по товарам: прошедший день — факт первички (продажа и возврат отдельно); рейс впереди — рекомендация тем же способом, что
/// автозаказ (Mode — как набран, FactoryChecked — с учётом остатка завода в окне плана); рейс не состоялся, и после него отгрузок не было —
/// рекомендация «если машина поедет сейчас». RegionId — склад региона дилера (для акта Excel — по рекомендации или по отгруженным коробкам; null —
/// акта нет). PlanKg — вес рейса по графику, NeedKg — нехватка до 15 дней; First — ближайший рейс дилера (он добивает нехватку до 15 дней).
/// </summary>
public sealed record ShipmentTripView(
    Guid DealerId,
    string Dealer,
    string Counterparty,
    DateOnly Date,
    string Kind,
    decimal? PlanKg,
    string Mode,
    string? RegionId,
    string? RegionName,
    bool FactoryChecked,
    DateOnly? WindowEnd,
    decimal NeedKg,
    decimal? TruckMinKg,
    decimal? TruckMaxKg,
    int CoverDays,
    int TopUpDays,
    IReadOnlyList<ShipmentTripLine> Lines,
    decimal SaleKg,
    decimal? SaleBoxes,
    decimal? SaleSum,
    decimal ReturnKg,
    decimal? ReturnSum,
    IReadOnlyList<ShipmentLack> Lack,
    string? PriceList,
    bool First = false);

/// <summary>Строка графика в настройке: Binding — как найдена в первичке (null — не найдена), PartyName — подпись контрагента в первичке.</summary>
public sealed record ShipmentScheduleSetupRow(
    Guid Id,
    string Name,
    string Counterparty,
    IReadOnlyList<int> Slots,
    decimal? TruckMinKg,
    decimal? TruckMaxKg,
    string? Car,
    bool IsActive,
    string Binding,
    string? PartyName);

/// <summary>Контрагент для выбора в графике: ключ (то, что пишется в Counterparty), подпись, вид и вторая строка.</summary>
public sealed record ShipmentCounterpartyOption(string Key, string Name, string Kind, string? Sub);

public sealed record ShipmentScheduleSetup(
    DateOnly Anchor,
    decimal DayCapKg,
    IReadOnlyList<ShipmentScheduleSetupRow> Rows,
    IReadOnlyList<ShipmentCounterpartyOption> Counterparties);

/// <summary>Строка графика на сохранение (Id null — новая).</summary>
public sealed record ShipmentScheduleRowInput(
    Guid? Id,
    string? Name,
    string? Counterparty,
    IReadOnlyList<int>? Slots,
    decimal? TruckMinKg,
    decimal? TruckMaxKg,
    string? Car,
    bool IsActive = true);

public sealed record ShipmentScheduleSave(IReadOnlyList<ShipmentScheduleRowInput>? Rows);
