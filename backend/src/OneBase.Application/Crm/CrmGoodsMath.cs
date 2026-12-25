namespace OneBase.Application.Crm;

/// <summary>
/// Расчёты склада товаров — без базы, чтобы проверять тестами: расход в месяц, на сколько хватит, когда закончится и когда заказать,
/// состояние позиции и сколько заказать.
/// </summary>
public static class CrmGoodsMath
{
    /// <summary>Срок поставки, если не задан, дней.</summary>
    public const int DefaultLeadDays = 60;

    /// <summary>Нет продаж и закупок столько дней, а остаток есть — позиция залежалась.</summary>
    public const int StaleDays = 180;

    /// <summary>Заказать нужно в ближайшие столько дней — «скоро».</summary>
    public const int SoonDays = 30;

    /// <summary>Дней в среднем месяце.</summary>
    public const decimal DaysPerMonth = 30.4m;

    /// <summary>Страховой запас, если не задан, — месяцев расхода сверх срока поставки: «срочно» — запаса меньше, чем срок поставки плюс месяц.</summary>
    public const decimal DefaultSafetyMonths = 1m;

    /// <summary>Запас на столько месяцев расхода и больше — «лишний запас»: закупку придержать, остаток предлагать клиентам.</summary>
    public const decimal OverstockMonths = 6m;

    public const string Order = "order";
    public const string Soon = "soon";
    public const string Stale = "stale";
    public const string Ok = "ok";
    public const string None = "none";

    public static readonly string[] Statuses = [Order, Soon, Stale, Ok, None];

    /// <summary>Расход в месяц: продано (за вычетом возвратов) за months месяцев / months (может быть дробным — продажи из файла за неполный период); возвратов больше — 0.</summary>
    public static decimal PerMonth(decimal sold, decimal months) => months > 0 && sold > 0 ? Math.Round(sold / months, 3) : 0;

    /// <summary>На сколько месяцев хватит остатка; расхода нет — null (неизвестно).</summary>
    public static decimal? Cover(decimal qty, decimal perMonth) => perMonth > 0 ? Math.Round(Math.Max(qty, 0) / perMonth, 1) : null;

    /// <summary>Когда остаток дойдёт до минимума при нынешнем расходе: уже не выше минимума — сегодня; расхода нет — null.</summary>
    public static DateOnly? RunOut(DateOnly today, decimal qty, decimal min, decimal perMonth)
    {
        if (perMonth <= 0)
        {
            return null;
        }

        if (qty <= min)
        {
            return today;
        }

        var days = (qty - min) / perMonth * DaysPerMonth;
        return days >= 3650 ? today.AddDays(3650) : today.AddDays((int)Math.Floor(days));
    }

    /// <summary>Заказать не позже: когда закончится минус срок поставки.</summary>
    public static DateOnly? OrderBy(DateOnly? runOut, int leadDays) => runOut?.AddDays(-leadDays);

    /// <summary>
    /// Состояние: order — ниже минимума или пора заказывать; soon — заказать в ближайшие 30 дней; stale — остаток есть, а продаж и закупок не было
    /// 180 дней; none — нет ни остатка, ни расхода; иначе ok. movementKnown = false — продаж и закупок в 1С нет совсем (остатки из файла): тогда
    /// «залежалось» не определить, такой товар — ok. onOrder — уже заказано и едет: с ним остаток не ниже минимума — заказывать снова не нужно
    /// (orderBy считают по остатку вместе с заказанным).
    /// </summary>
    public static string Status(DateOnly today, decimal qty, decimal? min, decimal perMonth, DateOnly? orderBy, DateOnly? lastSale, DateOnly? lastPurchase,
        bool movementKnown = true, decimal onOrder = 0)
    {
        if ((min is > 0 && qty + onOrder <= min) || (orderBy is { } due && due <= today))
        {
            return Order;
        }

        if (orderBy is { } soon && soon <= today.AddDays(SoonDays))
        {
            return Soon;
        }

        var since = today.AddDays(-StaleDays);
        if (movementKnown && qty > 0 && (lastSale is null || lastSale < since) && (lastPurchase is null || lastPurchase < since))
        {
            return Stale;
        }

        return qty <= 0 && perMonth <= 0 && onOrder <= 0 ? None : Ok;
    }

    /// <summary>
    /// Сколько заказать: расход в месяц × (горизонт + срок поставки в месяцах) + страховой запас − остаток − уже заказанное, вверх до целых, а
    /// если задана коробка — до целых коробок; не нужно — 0. Страховой запас — минимум или safetyMonths месяцев расхода, что больше.
    /// </summary>
    public static decimal Need(decimal qty, decimal? min, decimal perMonth, int leadDays, int horizonMonths, decimal safetyMonths = 0, decimal onOrder = 0,
        decimal? pack = null)
    {
        var need = perMonth * (horizonMonths + leadDays / DaysPerMonth) + Safety(min, perMonth, safetyMonths) - Math.Max(qty, 0) - Math.Max(onOrder, 0);
        if (need <= 0)
        {
            return 0;
        }

        return pack is > 0 ? Math.Ceiling(need / pack.Value) * pack.Value : Math.Ceiling(need);
    }

    /// <summary>Страховой запас: минимальный остаток или safetyMonths месяцев расхода — что больше.</summary>
    public static decimal Safety(decimal? min, decimal perMonth, decimal safetyMonths) => Math.Max(min ?? 0, Math.Round(perMonth * Math.Max(safetyMonths, 0), 3));

    /// <summary>Сколько коробок в заказе (коробка не задана — null).</summary>
    public static decimal? Boxes(decimal need, decimal? pack) => pack is > 0 && need > 0 ? Math.Ceiling(need / pack.Value) : null;

    /// <summary>Лишний запас: расход есть, а остатка хватит на OverstockMonths месяцев и больше — столько единиц сверх этого; иначе 0.</summary>
    public static decimal Excess(decimal qty, decimal perMonth, decimal months = OverstockMonths) =>
        perMonth > 0 && qty >= perMonth * months ? Math.Round(qty - perMonth * months, 3) : 0;

    /// <summary>Лишний ли запас: расход есть и остатка хватит на OverstockMonths месяцев и больше.</summary>
    public static bool Overstock(decimal qty, decimal perMonth, decimal months = OverstockMonths) => perMonth > 0 && qty >= perMonth * months;

    /// <summary>
    /// Не списано в 1С: недостача последнего проведённого пересчёта за вычетом списаний 1С после него, не больше остатка по 1С; пересчёт отмечен
    /// «учтено в 1С» — 0.
    /// </summary>
    public static decimal Unrecorded(decimal shortage, decimal writtenOff, decimal bookQty, bool recorded) =>
        recorded || shortage <= 0 ? 0 : Math.Min(Math.Max(shortage - Math.Max(writtenOff, 0), 0), Math.Max(bookQty, 0));

    /// <summary>Маржа, %: (цена продажи − себестоимость) / цена продажи; нет цены продажи или себестоимости — null.</summary>
    public static decimal? Margin(decimal? salePrice, decimal? unitCost) =>
        salePrice is > 0 && unitCost is { } cost ? Math.Round((salePrice.Value - cost) / salePrice.Value * 100, 1) : null;

    /// <summary>
    /// Сколько ещё едет по каждому открытому заказу: закупки (дата, количество) гасят заказы по порядку дат заказа — закупка засчитывается в
    /// самый ранний заказ, сделанный не позже её даты и ещё не погашенный. Возвращает остаток по заказам в том же порядке.
    /// </summary>
    public static decimal[] Outstanding(IReadOnlyList<(DateOnly OrderedOn, decimal Quantity)> orders, IEnumerable<(DateOnly Date, decimal Quantity)> purchases)
    {
        var left = orders.Select(o => Math.Max(o.Quantity, 0)).ToArray();
        var order = Enumerable.Range(0, orders.Count).OrderBy(i => orders[i].OrderedOn).ToArray();
        foreach (var (date, quantity) in purchases.Where(p => p.Quantity > 0).OrderBy(p => p.Date))
        {
            var rest = quantity;
            foreach (var i in order)
            {
                if (rest <= 0)
                {
                    break;
                }

                if (orders[i].OrderedOn > date || left[i] <= 0)
                {
                    continue;
                }

                var take = Math.Min(left[i], rest);
                left[i] -= take;
                rest -= take;
            }
        }

        return left;
    }
}
