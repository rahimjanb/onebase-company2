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

    public const string Order = "order";
    public const string Soon = "soon";
    public const string Stale = "stale";
    public const string Ok = "ok";
    public const string None = "none";

    public static readonly string[] Statuses = [Order, Soon, Stale, Ok, None];

    /// <summary>Расход в месяц: продано (за вычетом возвратов) за months месяцев / months; возвратов больше — 0.</summary>
    public static decimal PerMonth(decimal sold, int months) => months > 0 && sold > 0 ? Math.Round(sold / months, 3) : 0;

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
    /// «залежалось» не определить, такой товар — ok.
    /// </summary>
    public static string Status(DateOnly today, decimal qty, decimal? min, decimal perMonth, DateOnly? orderBy, DateOnly? lastSale, DateOnly? lastPurchase,
        bool movementKnown = true)
    {
        if ((min is > 0 && qty <= min) || (orderBy is { } due && due <= today))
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

        return qty <= 0 && perMonth <= 0 ? None : Ok;
    }

    /// <summary>
    /// Сколько заказать: расход в месяц × (горизонт + срок поставки в месяцах) + минимум − остаток, вверх до целых; не нужно — 0.
    /// </summary>
    public static decimal Need(decimal qty, decimal? min, decimal perMonth, int leadDays, int horizonMonths)
    {
        var need = perMonth * (horizonMonths + leadDays / DaysPerMonth) + (min ?? 0) - Math.Max(qty, 0);
        return need > 0 ? Math.Ceiling(need) : 0;
    }
}
