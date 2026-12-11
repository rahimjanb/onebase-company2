namespace OneBase.Application.Sales.Primary;

/// <summary>Как набран рейс (подсказка под составом рейса и в автозаказе).</summary>
public static class ShipmentFillModes
{
    /// <summary>Нехватка до запаса на 15 дней (ближайший рейс), остаток веса рейса — по доле скорости продаж; дальний рейс — только по доле.</summary>
    public const string Share = "share";

    /// <summary>Машина с мин–макс: нехватка до 15 дней сама заполняет машину, дозагрузка не нужна.</summary>
    public const string Need = "need";

    /// <summary>Нехватка больше макс. машины — урезана пропорционально до макс.</summary>
    public const string Cut = "cut";

    /// <summary>Нехватки не хватало до мин. машины — дозагружены ходовые товары до 20 дней запаса.</summary>
    public const string TopUp = "top";

    /// <summary>Дозагрузка ходовыми не дотянула до мин. машины — остаток веса разложен по доле продаж.</summary>
    public const string Short = "short";

    /// <summary>До мин. машины не хватило товара на заводе.</summary>
    public const string NoFactory = "nofac";

    /// <summary>Склада дилера в остатках нет — состав по его отгрузкам за прошлый и текущий месяц.</summary>
    public const string History = "history";

    /// <summary>Прошедший день: факт из первички.</summary>
    public const string Fact = "fact";
}

/// <summary>
/// Товар для набора рейса: вес коробки, сколько нужно (WantKg — нехватка до запаса на 15 дней, кратна коробке; у дальнего рейса не берётся),
/// вес для раскладки остатка рейса (Weight — скорость продаж региона с поправкой на аутсток, кг/день; у состава «по истории» — кг отгрузок)
/// и доступный остаток дилера (для дозагрузки до 20 дней).
/// </summary>
public sealed record ShipmentFillItem(long ProductId, decimal BoxKg, decimal WantKg, decimal Weight, decimal DealerFreeKg);

/// <summary>
/// Набранный рейс: коробки по товарам (в порядке входа), вес в коробках, как набран (ShipmentFillModes), нехватка до 15 дней (NeedKg — с учётом
/// завода), какие товары дозагружены и чего по нехватке не дали из-за завода (Lack, кг).
/// </summary>
public sealed record ShipmentFill(IReadOnlyList<int> Boxes, decimal Kg, string Mode, decimal NeedKg, IReadOnlySet<long> TopUp, IReadOnlyDictionary<long, decimal> Lack);

/// <summary>Рейс в окне плана: дилер, день, вес по графику и первый ли это рейс дилера в окне (он добивает нехватку до 15 дней).</summary>
public sealed record ShipmentPlannedTrip(Guid DealerId, DateOnly Date, decimal Kg, bool First);

/// <summary>
/// Расчёт графика отгрузок постоянным дилерам — как в «Полевом контроле» (вкладка «Первичка», build_dealer_schedule.py и «Автозаказ»):
/// дни машин в 4-недельном цикле, вес рейса из плана месяца, набор рейса по товарам и очередь рейсов за остатком завода.
/// </summary>
public static class ShipmentScheduleMath
{
    /// <summary>Рабочих дней в неделе цикла: Пн–Сб.</summary>
    public const int DaysPerWeek = 6;

    /// <summary>Недель в цикле графика.</summary>
    public const int Weeks = 4;

    /// <summary>Дней в цикле: 24.</summary>
    public const int CycleDays = DaysPerWeek * Weeks;

    /// <summary>Недель в месяце в среднем (52 ÷ 12): рейсов в месяц = рейсов за 4 недели × 13 ÷ 12.</summary>
    public const decimal WeeksPerMonth = 52m / 12m;

    private const decimal Eps = 0.000001m;

    /// <summary>Понедельник недели даты (начало цикла всегда понедельник, даже если в настройках другой день).</summary>
    public static DateOnly Monday(DateOnly date) => date.AddDays(-Weekday(date));

    /// <summary>День недели: Пн — 0 … Вс — 6.</summary>
    public static int Weekday(DateOnly date) => ((int)date.DayOfWeek + 6) % 7;

    /// <summary>День цикла (0..23) для даты; воскресенье — null (машины не ходят). Даты до начала цикла — по тому же циклу назад.</summary>
    public static int? SlotOf(DateOnly date, DateOnly anchor)
    {
        var weekday = Weekday(date);
        if (weekday == 6)
        {
            return null;
        }

        var days = date.DayNumber - Monday(anchor).DayNumber;
        var week = (int)Math.Floor(days / 7.0);
        return ((week % Weeks) + Weeks) % Weeks * DaysPerWeek + weekday;
    }

    /// <summary>Дни машин дилера в периоде [from; to] по дням цикла.</summary>
    public static List<DateOnly> TripDays(IReadOnlyCollection<int> slots, DateOnly from, DateOnly to, DateOnly anchor)
    {
        var set = slots.ToHashSet();
        var days = new List<DateOnly>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (SlotOf(d, anchor) is { } slot && set.Contains(slot))
            {
                days.Add(d);
            }
        }

        return days;
    }

    /// <summary>Только допустимые дни цикла (0..23), без повторов, по порядку.</summary>
    public static List<int> CleanSlots(IEnumerable<int>? slots) =>
        (slots ?? []).Where(s => s is >= 0 and < CycleDays).Distinct().Order().ToList();

    /// <summary>Дни недели машин (Пн — 0 … Сб — 5) по дням цикла — «Ср, Сб».</summary>
    public static List<int> Weekdays(IEnumerable<int> slots) => slots.Select(s => s % DaysPerWeek).Distinct().Order().ToList();

    /// <summary>Рейсов в месяц в среднем: рейсов за 4 недели × 13 ÷ 12.</summary>
    public static decimal TripsPerMonth(int tripsPerCycle) => tripsPerCycle * WeeksPerMonth / Weeks;

    /// <summary>
    /// Вес рейса: план месяца ÷ рейсов в месяц (рейсов за 4 недели × 13 ÷ 12), до roundKg; не меньше мин. и не больше макс. машины.
    /// Плана или рейсов нет — 0.
    /// </summary>
    public static decimal TripKg(decimal? monthPlanKg, int tripsPerCycle, decimal? truckMinKg, decimal? truckMaxKg, decimal roundKg)
    {
        if (monthPlanKg is not > 0 || tripsPerCycle <= 0)
        {
            return 0;
        }

        var raw = monthPlanKg.Value / TripsPerMonth(tripsPerCycle);
        var kg = roundKg > 0 ? Math.Round(raw / roundKg, MidpointRounding.AwayFromZero) * roundKg : raw;
        if (kg <= 0)
        {
            kg = roundKg > 0 ? roundKg : raw;
        }

        if (truckMinKg is > 0 && kg < truckMinKg)
        {
            kg = truckMinKg.Value;
        }

        if (truckMaxKg is > 0 && kg > truckMaxKg)
        {
            kg = truckMaxKg.Value;
        }

        return kg;
    }

    /// <summary>
    /// Набор рейса по товарам (schFill «Полевого контроля»). Ближайший рейс (first) берёт нехватку до запаса на 15 дней (WantKg), но не больше,
    /// чем есть на заводе (cap; null — завод не учитывается); дальний — нехватки не берёт (её закрывает ближайший). Без мин. машины или для
    /// дальнего рейса: рейс tripKg — нехватка, остаток веса — по доле Weight; нехватка больше рейса — урезается пропорционально. С мин.
    /// машиной у ближайшего рейса: нехватка целиком (не больше макс. — иначе урезана пропорционально), не дотягивает до мин. — ходовые товары
    /// по убыванию скорости доводятся до topUpDays дней запаса, затем остаток веса — по доле. Коробки — по весу вверх-вниз до целой, не больше
    /// завода. null — набирать нечего (ни нехватки, ни продаж).
    /// </summary>
    public static ShipmentFill? Fill(
        IReadOnlyList<ShipmentFillItem> items,
        decimal tripKg,
        bool first,
        decimal? truckMinKg,
        decimal? truckMaxKg,
        IReadOnlyDictionary<long, decimal>? cap,
        int topUpDays)
    {
        var n = items.Count;
        var lim = new decimal[n];
        for (var k = 0; k < n; k++)
        {
            var bw = items[k].BoxKg;
            lim[k] = cap is null ? decimal.MaxValue / 4 : Math.Max(0, Math.Floor(cap.GetValueOrDefault(items[k].ProductId) / bw + Eps) * bw);
        }

        var want = items.Select(i => first ? Math.Max(0, i.WantKg) : 0).ToArray();
        var need = want.Select((v, k) => Math.Min(v, lim[k])).ToArray();
        var lack = new Dictionary<long, decimal>();
        for (var k = 0; k < n; k++)
        {
            if (want[k] - need[k] > 0.5m)
            {
                lack[items[k].ProductId] = want[k] - need[k];
            }
        }

        var needKg = need.Sum();
        var w = items.Select(i => Math.Max(0, i.Weight)).ToArray();
        if (!want.Any(v => v > 0) && w.Sum() <= 0)
        {
            return null;
        }

        // Раздать amount по доле веса среди товаров, у которых есть место (под заводом), до 4 проходов; вернуть, что не разошлось.
        decimal Spread(decimal[] kg, decimal amount)
        {
            for (var pass = 0; pass < 4 && amount > 1; pass++)
            {
                var ks = Enumerable.Range(0, n).Where(k => w[k] > 0 && lim[k] - kg[k] > 0.5m).ToList();
                var ws = ks.Sum(k => w[k]);
                if (ws <= 0)
                {
                    break;
                }

                decimal used = 0;
                foreach (var k in ks)
                {
                    var add = Math.Min(amount * w[k] / ws, lim[k] - kg[k]);
                    kg[k] += add;
                    used += add;
                }

                amount -= used;
            }

            return amount;
        }

        decimal[] kgs;
        string mode;
        var top = new HashSet<long>();
        if (truckMinKg is not > 0 || !first)
        {
            kgs = need.Select(v => tripKg <= needKg ? (needKg > 0 ? v * tripKg / needKg : 0) : v).ToArray();
            if (tripKg > needKg)
            {
                Spread(kgs, tripKg - needKg);
            }

            mode = ShipmentFillModes.Share;
        }
        else
        {
            var min = truckMinKg.Value;
            var max = truckMaxKg is > 0 ? truckMaxKg.Value : (decimal?)null;
            kgs = need.ToArray();
            var total = needKg;
            mode = ShipmentFillModes.Need;
            if (max is { } mx && total > mx)
            {
                kgs = kgs.Select(v => v * mx / total).ToArray();
                total = mx;
                mode = ShipmentFillModes.Cut;
            }

            if (total < min)
            {
                mode = ShipmentFillModes.TopUp;
                foreach (var k in Enumerable.Range(0, n).Where(k => w[k] > 0).OrderByDescending(k => w[k]))
                {
                    if (total >= min - Eps)
                    {
                        break;
                    }

                    var bw = items[k].BoxKg;
                    var room = Math.Min(w[k] * topUpDays - items[k].DealerFreeKg - kgs[k], lim[k] - kgs[k]);
                    if (room < bw * 0.5m)
                    {
                        continue;
                    }

                    var add = Math.Ceiling(Math.Min(room, min - total) / bw - Eps) * bw;
                    if (max is { } top2)
                    {
                        add = Math.Min(add, Math.Floor((top2 - total) / bw + Eps) * bw);
                    }

                    add = Math.Min(add, Math.Floor((lim[k] - kgs[k]) / bw + Eps) * bw);
                    if (add <= 0)
                    {
                        continue;
                    }

                    kgs[k] += add;
                    total += add;
                    top.Add(items[k].ProductId);
                }

                if (total < min - Eps)
                {
                    var left = Spread(kgs, min - total);
                    mode = left > 1 ? ShipmentFillModes.NoFactory : ShipmentFillModes.Short;
                }
            }
        }

        var boxes = new int[n];
        for (var k = 0; k < n; k++)
        {
            var bw = items[k].BoxKg;
            var b = Math.Round(kgs[k] / bw, MidpointRounding.AwayFromZero);
            if (cap is not null)
            {
                b = Math.Min(b, Math.Floor(lim[k] / bw + Eps));
            }

            boxes[k] = (int)Math.Max(0, b);
        }

        return new ShipmentFill(boxes, boxes.Select((b, k) => b * items[k].BoxKg).Sum(), mode, needKg, top, lack);
    }

    /// <summary>
    /// Очередь рейсов окна за остатком завода (schWeek «Полевого контроля»): сначала первые рейсы дилеров (их нехватка до 15 дней), по дате,
    /// внутри дня крупные первыми; потом повторные — тем же порядком. First — первый рейс дилера в окне.
    /// </summary>
    public static List<ShipmentPlannedTrip> Queue(IEnumerable<(Guid DealerId, DateOnly Date, decimal Kg)> trips)
    {
        var seen = new HashSet<Guid>();
        return trips
            .OrderBy(t => t.Date)
            .ThenByDescending(t => t.Kg)
            .Select(t => new ShipmentPlannedTrip(t.DealerId, t.Date, t.Kg, seen.Add(t.DealerId)))
            .OrderByDescending(t => t.First)
            .ThenBy(t => t.Date)
            .ThenByDescending(t => t.Kg)
            .ToList();
    }
}
