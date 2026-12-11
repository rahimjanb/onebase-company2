using System.Globalization;

namespace OneBase.AI.Analytik.Pulse;

/// <summary>
/// Числа и даты «Пульса» по-русски: деньги — «8,77 млрд», «186 млн», «950 тыс.»; вес — «41,2 т», «860 кг»; изменение — «−41%», «+4,5%»;
/// пункты — «+9 п.п.». Разряды — неразрывным пробелом, минус — типографский «−». Модель потом может писать только эти же числа.
/// </summary>
public static class PulseFormat
{
    public static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private const char Nbsp = ' ';

    private static string Num(decimal value, int decimals)
    {
        var text = Math.Round(value, decimals, MidpointRounding.AwayFromZero).ToString("N" + decimals, Ru);
        // ru-RU группирует разряды узким неразрывным пробелом (U+202F) — приводим к обычному неразрывному.
        text = text.Replace(' ', Nbsp).Replace(' ', Nbsp);
        if (decimals > 0)
        {
            text = text.TrimEnd('0').TrimEnd(',');
        }

        return text.Replace("-", "−");
    }

    private static int Decimals(decimal abs) => abs >= 100 ? 0 : abs >= 10 ? 1 : 2;

    /// <summary>Сумма в сумах: «8,77 млрд сум», «186 млн сум», «950 тыс. сум», «720 сум» (unit = false — без «сум»).</summary>
    public static string Money(decimal sum, bool unit = true)
    {
        var abs = Math.Abs(sum);
        var text = abs >= 1_000_000_000m ? $"{Num(sum / 1_000_000_000m, Decimals(abs / 1_000_000_000m))}{Nbsp}млрд"
            : abs >= 1_000_000m ? $"{Num(sum / 1_000_000m, Decimals(abs / 1_000_000m))}{Nbsp}млн"
            : abs >= 1_000m ? $"{Num(sum / 1_000m, 0)}{Nbsp}тыс."
            : Num(sum, 0);
        return unit ? $"{text}{Nbsp}сум" : text;
    }

    /// <summary>Вес: от тонны — «41,2 т», «186 т»; меньше — «860 кг».</summary>
    public static string Kg(decimal kg)
    {
        var abs = Math.Abs(kg);
        return abs >= 1000m ? $"{Num(kg / 1000m, abs >= 100_000m ? 0 : 1)}{Nbsp}т" : $"{Num(kg, 0)}{Nbsp}кг";
    }

    /// <summary>Изменение в процентах со знаком: «−41%», «+18%», «+4,5%».</summary>
    public static string Change(decimal percent)
    {
        var abs = Math.Abs(percent);
        var text = Num(abs, abs >= 10 ? 0 : 1);
        return percent < 0 ? $"−{text}%" : $"+{text}%";
    }

    /// <summary>Доля в процентах без знака: «82%», «4,5%».</summary>
    public static string Percent(decimal percent) => $"{Num(percent, Math.Abs(percent) >= 10 ? 0 : 1)}%";

    /// <summary>Разница в процентных пунктах: «+9 п.п.», «−3,5 п.п.».</summary>
    public static string Points(decimal points)
    {
        var abs = Math.Abs(points);
        var text = Num(abs, abs >= 10 ? 0 : 1);
        return $"{(points < 0 ? "−" : "+")}{text}{Nbsp}п.п.";
    }

    /// <summary>Целое с разрядами: «1 240».</summary>
    public static string Int(decimal value) => Num(value, 0);

    /// <summary>«5 декабря».</summary>
    public static string Day(DateOnly day) => day.ToString("d MMMM", Ru);

    /// <summary>«пятница, 5 декабря».</summary>
    public static string WeekdayDay(DateOnly day) => day.ToString("dddd, d MMMM", Ru);

    /// <summary>«05.12».</summary>
    public static string Short(DateOnly day) => day.ToString("dd.MM", Ru);

    /// <summary>Короткий день недели: «Пн».</summary>
    public static string Weekday(DateOnly day) => day.DayOfWeek switch
    {
        DayOfWeek.Monday => "Пн",
        DayOfWeek.Tuesday => "Вт",
        DayOfWeek.Wednesday => "Ср",
        DayOfWeek.Thursday => "Чт",
        DayOfWeek.Friday => "Пт",
        DayOfWeek.Saturday => "Сб",
        _ => "Вс",
    };

    /// <summary>Родительный падеж дня недели для «обычной пятницы»: «понедельника», «пятницы».</summary>
    public static string WeekdayGenitive(DateOnly day) => day.DayOfWeek switch
    {
        DayOfWeek.Monday => "понедельника",
        DayOfWeek.Tuesday => "вторника",
        DayOfWeek.Wednesday => "среды",
        DayOfWeek.Thursday => "четверга",
        DayOfWeek.Friday => "пятницы",
        DayOfWeek.Saturday => "субботы",
        _ => "воскресенья",
    };

    /// <summary>1 заказ, 2 заказа, 5 заказов.</summary>
    public static string Plural(decimal n, string one, string few, string many)
    {
        var abs = (long)Math.Abs(Math.Truncate(n));
        var mod100 = abs % 100;
        var mod10 = abs % 10;
        return mod100 is >= 11 and <= 14 ? many : mod10 == 1 ? one : mod10 is >= 2 and <= 4 ? few : many;
    }

    /// <summary>Изменение в процентах (null — прошлого значения нет или оно ноль).</summary>
    public static decimal? ChangeOf(decimal current, decimal previous) =>
        previous == 0 ? null : Math.Round((current - previous) / Math.Abs(previous) * 100, 1);

    /// <summary>Обрезать строку до max символов с многоточием.</summary>
    public static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";

    /// <summary>Первая буква — заглавная.</summary>
    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Ru) + text[1..];
}
