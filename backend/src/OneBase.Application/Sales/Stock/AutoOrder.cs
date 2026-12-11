namespace OneBase.Application.Sales.Stock;

/// <summary>
/// Товар автозаказа региона: единица Linko («кг» или «шт»), сколько единиц в коробке, вес коробки, цена за единицу (прайс
/// Sales:StockPriceList — «Дилерга кириш нарх», по нему Linko печатает передачи) и рекомендация в коробках — рекомендуемый заказ
/// «Рек. остатка» (до запаса на 15 дней от доступного остатка, вверх до коробки; ТОП-товару без остатка и продаж — 10 коробок) минус бронь
/// дилера, вверх до коробки. StockKg — остаток склада региона, ReservedKg — его бронь (подтверждённые, ещё не отданные перемещения со склада),
/// FreeKg — доступно; FactoryKg и FactoryFreeKg — остаток завода и доступное на нём (без брони): больше заказывать нечего. DealerReservedKg —
/// бронь дилера: товар подтверждённых, ещё не отданных перемещений на склад региона (уже забронирован для него на заводе и придёт — второй
/// раз его не заказывают).
/// </summary>
public sealed record AutoOrderItem(
    long ProductId,
    string? Code,
    string Name,
    string Category,
    bool Top,
    string Unit,
    decimal UnitsPerBox,
    decimal? BoxKg,
    decimal? Price,
    int RecBoxes,
    decimal StockKg,
    decimal? KgPerDay,
    decimal ReservedKg = 0,
    decimal? FreeKg = null,
    decimal? FactoryKg = null,
    decimal? FactoryFreeKg = null,
    decimal DealerReservedKg = 0);

/// <summary>Документ брони дилера: подтверждённое, ещё не отданное перемещение на склад региона (номер Linko, дата, откуда, вес по строкам).</summary>
public sealed record AutoOrderTransfer(long Id, string? Number, DateOnly? Date, string From, decimal WeightKg);

/// <summary>
/// Автозаказ региона: склады дилеров для выбора, товары с известной коробкой; WithoutBox — сколько товаров без коробки (в автозаказ не попали);
/// ReservedAt — когда загружена бронь (null — не загружалась); DealerTransfers — бронь дилера: подтверждённые перемещения на склад региона.
/// Trip — ближайший рейс по графику отгрузок (режим «по графику»; null — TripMissing говорит почему: регион не в графике или рейсов нет).
/// </summary>
public sealed record AutoOrderView(
    string RegionId,
    string RegionName,
    IReadOnlyList<StockRegion> Regions,
    DateOnly SnapshotDate,
    string? PriceList,
    int CoverDays,
    IReadOnlyList<AutoOrderItem> Items,
    int WithoutBox,
    DateTimeOffset? ReservedAt = null,
    IReadOnlyList<AutoOrderTransfer>? DealerTransfers = null,
    AutoOrderTrip? Trip = null,
    string? TripMissing = null);

/// <summary>
/// Автозаказ «по графику»: ближайший рейс дилера региона — дата, вес по графику (PlanKg), нехватка до 15 дней (NeedKg) и что набрано (Kg,
/// Boxes по товарам); запас дилера в днях сейчас, после рейса и «если бы по продажам»; план, факт, остаток и рейсы месяца; как набран (Mode),
/// чего нет на заводе (LackKg), макс. машины. Недогруз к рейсу (ShortKg = рейс − набрано, от 50 кг и 2% рейса; иначе 0) разложен: нет на
/// заводе (ShortFactoryKg), урезано до макс. машины (CutByTruck), дилеру хватает запаса (ShortEnoughKg). TooMuch — после рейса запаса
/// больше 30 дней: объём уточнить с РМ. PlanSource — откуда план месяца (ShipmentPlanSources; PlanFromMonth — месяц взятого плана при lastPlan).
/// </summary>
public sealed record AutoOrderTrip(
    Guid DealerId,
    string Dealer,
    DateOnly Date,
    decimal PlanKg,
    decimal NeedKg,
    decimal Kg,
    decimal? CoverNow,
    decimal? CoverAfter,
    decimal? CoverAfterSale,
    decimal? MonthPlanKg,
    bool PlanIsAverage,
    decimal MonthFactKg,
    decimal? MonthRestKg,
    int TripsLeft,
    string Mode,
    decimal LackKg,
    decimal? TruckMaxKg,
    bool FactoryChecked,
    IReadOnlyDictionary<long, int> Boxes,
    decimal ShortKg = 0,
    decimal ShortFactoryKg = 0,
    decimal ShortEnoughKg = 0,
    bool CutByTruck = false,
    bool TooMuch = false,
    string? PlanSource = null,
    int? PlanFromMonth = null);

/// <summary>Почему у автозаказа нет режима «по графику»: регион не в графике или рейсов впереди нет.</summary>
public static class AutoOrderTripMissing
{
    public const string NotInSchedule = "notInSchedule";
    public const string NoTrips = "noTrips";
}

public sealed record AutoOrderActLine(long ProductId, int Boxes);

/// <summary>Акт из автозаказа: регион, дата акта и коробки по товарам (с клиента — только коробки; названия, единицы и цены — с сервера).</summary>
public sealed record AutoOrderActInput(string? RegionId, DateOnly? Date, IReadOnlyList<AutoOrderActLine>? Lines);

public sealed record TransferActRow(string Name, int Boxes, string Unit, decimal Quantity, decimal? Price, decimal? Sum);

/// <summary>Акт приёма-передачи (бланк Linko): откуда → куда, дата, кто передаёт, строки и итог.</summary>
public sealed record TransferAct(string From, string To, DateOnly Date, string Sender, IReadOnlyList<TransferActRow> Rows, decimal Total);

/// <summary>Файл Excel «Акт приёма-передачи» по бланку Linko.</summary>
public interface ITransferActWriter
{
    byte[] Write(TransferAct act);
}

public static class AutoOrderMath
{
    public const string Kg = "кг";
    public const string Pieces = "шт";

    /// <summary>
    /// Единиц учёта Linko в коробке: у весового («кг») — вес коробки; у штучного — штук в коробке из названия («35г / 28шт»), иначе
    /// вес коробки ÷ вес штуки. null — коробка неизвестна, товар в автозаказ не попадает.
    /// </summary>
    public static decimal? UnitsPerBox(string? unit, PackInfo? pack, decimal? unitKg, decimal? boxKg)
    {
        if (string.Equals(unit, Kg, StringComparison.OrdinalIgnoreCase))
        {
            return boxKg is > 0 ? boxKg : null;
        }

        if (pack?.PiecesPerBox is { } pieces && pieces > 0)
        {
            return pieces;
        }

        if (boxKg is > 0 && unitKg is > 0)
        {
            var n = Math.Round(boxKg.Value / unitKg.Value);
            return n > 0 ? n : null;
        }

        return null;
    }

    /// <summary>Единица Linko для акта: «кг» или «шт» (без единицы в справочнике — по весу штуки: 1 кг — «кг»).</summary>
    public static string UnitOf(string? measurement, decimal? unitKg)
    {
        var unit = measurement?.Trim().ToLowerInvariant();
        return unit is Kg or Pieces ? unit : unitKg is { } u && StockMath.IsByWeight(u) ? Kg : Pieces;
    }

    /// <summary>
    /// Рекомендация в коробках: заказ склада региона (orderKg, кратен коробке) минус бронь дилера (уже подтверждённые перемещения на этот
    /// склад), не меньше нуля, вверх до целой коробки.
    /// </summary>
    public static int RecBoxes(decimal orderKg, decimal dealerReservedKg, decimal boxKg)
    {
        var need = orderKg - Math.Max(0, dealerReservedKg);
        return need <= 0 || boxKg <= 0 ? 0 : (int)Math.Ceiling(need / boxKg - 0.0001m);
    }

    /// <summary>Строка акта: количество = коробки × единиц в коробке (до граммов), сумма = количество × цена за единицу, целыми сумами.</summary>
    public static TransferActRow Row(AutoOrderItem item, int boxes)
    {
        var quantity = Math.Round(boxes * item.UnitsPerBox, 3);
        // Как на странице (Math.round): половина — вверх, а не к чётному — иначе итог страницы и акта расходится на 1 сум.
        return new TransferActRow(item.Name, boxes, item.Unit, quantity, item.Price, item.Price is { } p ? Math.Round(quantity * p, MidpointRounding.AwayFromZero) : null);
    }
}
