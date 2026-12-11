using OneBase.Application.Sales.Primary;

namespace OneBase.Sales.Tests;

/// <summary>
/// График отгрузок постоянным дилерам: дни цикла, дни машин и вес рейса сверены с «Полевым контролем» (график от 25.11.2026, данные по
/// 03.12.2026); набор рейса по товарам (нехватка, доля продаж, мин–макс машины, завод) и очередь рейсов за остатком завода.
/// </summary>
public class ShipmentScheduleTests
{
    private static readonly DateOnly Anchor = new(2026, 11, 23); // понедельник, начало цикла «Полевого контроля»

    private static string[] Days(IReadOnlyCollection<int> slots, DateOnly from, DateOnly to) =>
        ShipmentScheduleMath.TripDays(slots, from, to, Anchor).Select(d => d.ToString("MM-dd")).ToArray();

    [Fact]
    public void Cycle_day_counts_monday_to_saturday_over_four_weeks_and_skips_sunday()
    {
        Assert.Equal(0, ShipmentScheduleMath.SlotOf(new DateOnly(2026, 11, 23), Anchor)); // Пн 1-й недели
        Assert.Equal(2, ShipmentScheduleMath.SlotOf(new DateOnly(2026, 11, 25), Anchor)); // Ср
        Assert.Equal(5, ShipmentScheduleMath.SlotOf(new DateOnly(2026, 11, 28), Anchor)); // Сб
        Assert.Null(ShipmentScheduleMath.SlotOf(new DateOnly(2026, 11, 29), Anchor)); // Вс — машин нет
        Assert.Equal(6, ShipmentScheduleMath.SlotOf(new DateOnly(2026, 11, 30), Anchor)); // Пн 2-й недели
        Assert.Equal(23, ShipmentScheduleMath.SlotOf(new DateOnly(2026, 12, 19), Anchor)); // Сб 4-й недели
        Assert.Equal(0, ShipmentScheduleMath.SlotOf(new DateOnly(2026, 12, 21), Anchor)); // новый цикл
        Assert.Equal(23, ShipmentScheduleMath.SlotOf(new DateOnly(2026, 11, 21), Anchor)); // до начала — тот же цикл назад
        // Начало не в понедельник — цикл всё равно с понедельника той недели.
        Assert.Equal(2, ShipmentScheduleMath.SlotOf(new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 26)));
    }

    [Fact]
    public void Trip_days_match_the_field_control_schedule()
    {
        // Дилер Хоразм: Ср и Сб каждую неделю.
        int[] azizbek = [2, 5, 8, 11, 14, 17, 20, 23];
        Assert.Equal(["12-02", "12-05", "12-09", "12-12", "12-16", "12-19", "12-23", "12-26", "12-30"], Days(azizbek, new(2026, 12, 1), new(2026, 12, 31)));
        Assert.Equal(["01-02", "01-06", "01-09", "01-13", "01-16", "01-20", "01-23", "01-27", "01-30"], Days(azizbek, new(2027, 1, 1), new(2027, 1, 31)));
        // Муса Нукус: Чт через неделю (1-я и 3-я недели цикла).
        Assert.Equal(["12-10", "12-24", "01-07", "01-21"], Days([3, 15], new(2026, 12, 4), new(2027, 1, 31)));
        // Дилер Денов: Сб.
        Assert.Equal(["12-05", "12-12", "12-19", "12-26", "01-02", "01-09", "01-16", "01-23", "01-30"], Days([5, 11, 17, 23], new(2026, 12, 4), new(2027, 1, 31)));
        Assert.Equal([2, 5], ShipmentScheduleMath.Weekdays(azizbek).ToArray());
        Assert.Equal([0, 5, 23], ShipmentScheduleMath.CleanSlots([23, 5, 0, 5, 24, -1]).ToArray());
    }

    [Theory]
    [InlineData(35230, 8, 4050)] // Дилер Хоразм: план 12.2026 ÷ 8,67 рейса
    [InlineData(27400, 8, 3150)] // Дилер Шахрисабз
    [InlineData(89940, 12, 6900)] // Дилер Самарканд
    [InlineData(16080, 2, 7400)] // Муса Нукус
    [InlineData(48830, 4, 11250)] // Дилер Термиз
    [InlineData(58850, 12, 4550)] // Бобур, январь: план 01.2026
    [InlineData(3330, 4, 750)] // Дилер ААА
    public void Trip_weight_is_month_plan_over_trips_per_month_to_50_kg(int plan, int tripsPerCycle, int expected) =>
        Assert.Equal(expected, ShipmentScheduleMath.TripKg(plan, tripsPerCycle, null, null, 50));

    [Fact]
    public void Trip_weight_stays_within_the_truck_and_is_zero_without_plan_or_trips()
    {
        Assert.Equal(5000, ShipmentScheduleMath.TripKg(35230, 8, 5000, 9000, 50)); // 4050 < мин. машины
        Assert.Equal(3000, ShipmentScheduleMath.TripKg(35230, 8, null, 3000, 50)); // больше макс.
        Assert.Equal(50, ShipmentScheduleMath.TripKg(100, 8, null, null, 50)); // меньше 50 — но рейс есть
        Assert.Equal(0, ShipmentScheduleMath.TripKg(null, 8, null, null, 50));
        Assert.Equal(0, ShipmentScheduleMath.TripKg(1000, 0, null, null, 50));
    }

    private static ShipmentFillItem Item(long id, decimal box, decimal want, decimal speed, decimal free = 0) => new(id, box, want, speed, free);

    [Fact]
    public void Next_trip_takes_the_shortage_and_spreads_the_rest_by_sales_speed()
    {
        // Нехватка 100 + 0 кг, рейс 400: остаток 300 — по скорости 2 : 1.
        var fill = ShipmentScheduleMath.Fill([Item(1, 10, 100, 20), Item(2, 5, 0, 10)], 400, first: true, null, null, null, 20)!;
        Assert.Equal(ShipmentFillModes.Share, fill.Mode);
        Assert.Equal(100, fill.NeedKg);
        Assert.Equal([30, 20], fill.Boxes.ToArray()); // 100 + 200 = 300 кг (30 кор.), 100 кг (20 кор.)
        Assert.Equal(400, fill.Kg);

        // Нехватка больше рейса — урезана пропорционально.
        var cut = ShipmentScheduleMath.Fill([Item(1, 10, 300, 20), Item(2, 10, 100, 10)], 200, first: true, null, null, null, 20)!;
        Assert.Equal([15, 5], cut.Boxes.ToArray());

        // Дальний рейс нехватку не берёт: только доля скорости.
        var later = ShipmentScheduleMath.Fill([Item(1, 10, 100, 30), Item(2, 10, 0, 10)], 400, first: false, null, null, null, 20)!;
        Assert.Equal(0, later.NeedKg);
        Assert.Equal([30, 10], later.Boxes.ToArray());

        Assert.Null(ShipmentScheduleMath.Fill([Item(1, 10, 0, 0)], 400, true, null, null, null, 20)); // ни нехватки, ни продаж
    }

    [Fact]
    public void Factory_stock_limits_the_trip_and_records_what_is_missing()
    {
        var cap = new Dictionary<long, decimal> { [1] = 55, [2] = 1000 };
        var fill = ShipmentScheduleMath.Fill([Item(1, 10, 100, 20), Item(2, 10, 0, 10)], 400, true, null, null, cap, 20)!;
        // Товара 1 на заводе 5 коробок: нехватка 100 → 50, недобор веса уходит товару 2.
        Assert.Equal(5, fill.Boxes[0]);
        Assert.Equal(35, fill.Boxes[1]);
        Assert.Equal(50, fill.Lack[1]);
        Assert.Equal(400, fill.Kg);
    }

    [Fact]
    public void Truck_minimum_tops_up_fast_sellers_to_twenty_days_and_maximum_cuts_the_shortage()
    {
        // Нехватка 200 кг, мин. машины 500: ходовые товары по убыванию скорости доводятся до 20 дней запаса — товар 1 (20 кг/день) до 400 кг,
        // товар 2 (5 кг/день) на оставшиеся 100 кг.
        var top = ShipmentScheduleMath.Fill([Item(1, 10, 200, 20), Item(2, 10, 0, 5)], 300, true, 500, 2000, null, 20)!;
        Assert.Equal(ShipmentFillModes.TopUp, top.Mode);
        Assert.Equal([1L, 2L], top.TopUp.Order().ToArray());
        Assert.Equal([40, 10], top.Boxes.ToArray());
        Assert.Equal(500, top.Kg);

        // На складе дилера уже 100 кг товара 1: до 20 дней ему можно только +100, товару 2 — +100; недостающие 100 кг — по доле скорости.
        var shortFill = ShipmentScheduleMath.Fill([Item(1, 10, 200, 20, 100), Item(2, 10, 0, 5)], 300, true, 500, 2000, null, 20)!;
        Assert.Equal(ShipmentFillModes.Short, shortFill.Mode);
        Assert.Equal([38, 12], shortFill.Boxes.ToArray());
        Assert.Equal(500, shortFill.Kg);

        // Нехватка 3000 кг больше макс. 2000 — урезана пропорционально.
        var cut = ShipmentScheduleMath.Fill([Item(1, 10, 2000, 20), Item(2, 10, 1000, 10)], 300, true, 500, 2000, null, 20)!;
        Assert.Equal(ShipmentFillModes.Cut, cut.Mode);
        Assert.Equal(2000, cut.Kg);

        // Нехватка сама заполняет машину.
        var need = ShipmentScheduleMath.Fill([Item(1, 10, 800, 20)], 300, true, 500, 2000, null, 20)!;
        Assert.Equal(ShipmentFillModes.Need, need.Mode);
        Assert.Equal(800, need.Kg);

        // На заводе ничего нет — до мин. машины не дотянуть.
        var none = ShipmentScheduleMath.Fill([Item(1, 10, 200, 20)], 300, true, 500, 2000, new Dictionary<long, decimal>(), 20)!;
        Assert.Equal(ShipmentFillModes.NoFactory, none.Mode);
        Assert.Equal(0, none.Kg);
    }

    [Fact]
    public void First_trips_of_each_dealer_take_factory_stock_before_repeat_trips()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        var queue = ShipmentScheduleMath.Queue([
            (a, new DateOnly(2026, 12, 5), 4050m),
            (a, new DateOnly(2026, 12, 9), 4050m),
            (b, new DateOnly(2026, 12, 7), 6000m),
            (b, new DateOnly(2026, 12, 5), 6900m),
        ]);
        Assert.Equal(new[] { (b, 5, true), (a, 5, true), (b, 7, false), (a, 9, false) }, queue.Select(t => (t.DealerId, t.Date.Day, t.First)).ToArray());
    }
}
