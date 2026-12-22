using System.Globalization;

namespace OneBase.Application.Crm;

/// <summary>Сторона накладной: название, адрес, ИНН, расчётный счёт, МФО. Пусто — строка бланка остаётся пустой и заполняется от руки.</summary>
public sealed record CrmWaybillParty(string? Name, string? Address, string? Inn, string? BankAccount, string? Mfo);

/// <summary>
/// Позиция накладной: № по порядку, наименование, единица, количество, цена с НДС (пусто — сумма позиции введена вручную), сумма с НДС и
/// стоимость поставки — та же сумма без НДС.
/// </summary>
public sealed record CrmWaybillLine(int No, string Name, string Unit, decimal Quantity, decimal? Price, decimal Amount, decimal Supply);

/// <summary>
/// Накладная по продаже (отгрузке) — бланк «Накладной лист»: номер и дата продажи; поставщик — реквизиты из «CRM → Настройки КП»;
/// покупатель — клиент (название, ИНН, адрес из карточки; расчётный счёт и МФО — из контрагента 1С с тем же ИНН); позиции; ставка НДС из
/// настроек КП; кто продал. Цены и суммы продажи — с НДС, как их вводят при отгрузке.
/// </summary>
public sealed record CrmWaybill(
    string Number,
    DateOnly Date,
    CrmWaybillParty Supplier,
    CrmWaybillParty Buyer,
    IReadOnlyList<CrmWaybillLine> Lines,
    decimal VatPercent,
    string? Seller)
{
    /// <summary>Итого штук — если у всех позиций одна единица; иначе пусто (штуки и коробки не складываются).</summary>
    public decimal? Quantity => Lines.Select(l => l.Unit).Distinct().Count() == 1 ? Lines.Sum(l => l.Quantity) : null;

    /// <summary>Итого с НДС — всего к оплате.</summary>
    public decimal Amount => Lines.Sum(l => l.Amount);

    /// <summary>Итого стоимость поставки (без НДС): сумма строк, как они напечатаны.</summary>
    public decimal Supply => Lines.Sum(l => l.Supply);
}

/// <summary>Расчёты и подписи накладной: сумма без НДС, сумма прописью (как в КП: «… сумов»), числа с пробелом между разрядами.</summary>
public static class CrmWaybillMath
{
    /// <summary>Единица, если у позиции её нет.</summary>
    public const string DefaultUnit = "шт";

    /// <summary>Стоимость поставки без НДС: сумма с НДС ÷ (1 + ставка), до тийина. Ставка 0 или меньше — сумма как есть.</summary>
    public static decimal WithoutVat(decimal amount, decimal vatPercent) =>
        vatPercent <= 0 ? amount : Math.Round(amount * 100m / (100m + vatPercent), 2, MidpointRounding.AwayFromZero);

    private static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = " ", NumberDecimalSeparator = ",", NumberGroupSizes = [3] };

    /// <summary>Сумма для текста: «1 234 500» или «1 234 500,50» — тийины, только если они есть.</summary>
    public static string Money(decimal value) => value == decimal.Truncate(value) ? value.ToString("#,##0", Numbers) : value.ToString("#,##0.00", Numbers);

    /// <summary>«Всего к оплате»: «1 234 500 сум (Один миллион двести тридцать четыре тысячи пятьсот сумов)»; тийины — цифрами после слов.</summary>
    public static string ToPay(decimal amount)
    {
        var whole = decimal.Truncate(Math.Abs(amount));
        var tiyin = (int)Math.Round((Math.Abs(amount) - whole) * 100m, MidpointRounding.AwayFromZero);
        var words = SumInWords(whole) + (tiyin > 0 ? $" {tiyin:00} тийин" : "");
        return $"{Money(amount)} сум ({words})";
    }

    private static readonly string[] Ones = ["", "один", "два", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять"];
    private static readonly string[] OnesFemale = ["", "одна", "две", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять"];
    private static readonly string[] Teens =
        ["десять", "одиннадцать", "двенадцать", "тринадцать", "четырнадцать", "пятнадцать", "шестнадцать", "семнадцать", "восемнадцать", "девятнадцать"];
    private static readonly string[] Tens = ["", "", "двадцать", "тридцать", "сорок", "пятьдесят", "шестьдесят", "семьдесят", "восемьдесят", "девяносто"];
    private static readonly string[] Hundreds = ["", "сто", "двести", "триста", "четыреста", "пятьсот", "шестьсот", "семьсот", "восемьсот", "девятьсот"];

    private static readonly (string One, string Few, string Many, bool Female)[] Scales =
    [
        ("тысяча", "тысячи", "тысяч", true),
        ("миллион", "миллиона", "миллионов", false),
        ("миллиард", "миллиарда", "миллиардов", false),
        ("триллион", "триллиона", "триллионов", false),
    ];

    /// <summary>Форма слова по числу: 1 сум, 2 сума, 5 сумов.</summary>
    public static string Plural(decimal n, string one, string few, string many)
    {
        var n100 = (int)(n % 100);
        var n10 = n100 % 10;
        if (n100 is >= 11 and <= 14)
        {
            return many;
        }

        return n10 == 1 ? one : n10 is >= 2 and <= 4 ? few : many;
    }

    /// <summary>Целая сумма прописью с «сум» (как в КП): 93 766 400 → «Девяносто три миллиона семьсот шестьдесят шесть тысяч четыреста сумов».</summary>
    public static string SumInWords(decimal value)
    {
        var n = decimal.Truncate(Math.Abs(Math.Round(value, MidpointRounding.AwayFromZero)));
        if (n == 0)
        {
            return "Ноль сумов";
        }

        var groups = new List<int>();
        for (var rest = n; rest > 0; rest = decimal.Truncate(rest / 1000))
        {
            groups.Add((int)(rest % 1000));
        }

        var words = new List<string>();
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            var g = groups[i];
            if (g == 0)
            {
                continue;
            }

            if (i == 0)
            {
                words.AddRange(Triple(g, false));
            }
            else
            {
                var (one, few, many, female) = Scales[i - 1];
                words.AddRange(Triple(g, female));
                words.Add(Plural(g, one, few, many));
            }
        }

        words.Add(Plural(n, "сум", "сума", "сумов"));
        var text = string.Join(' ', words);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static IEnumerable<string> Triple(int n, bool female)
    {
        if (n >= 100)
        {
            yield return Hundreds[n / 100];
        }

        var rest = n % 100;
        if (rest is >= 10 and < 20)
        {
            yield return Teens[rest - 10];
            yield break;
        }

        if (rest >= 20)
        {
            yield return Tens[rest / 10];
        }

        if (rest % 10 != 0)
        {
            yield return (female ? OnesFemale : Ones)[rest % 10];
        }
    }
}
