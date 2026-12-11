namespace OneBase.Application.Sales;

/// <summary>
/// Выведенные из ассортимента SKU — коды товаров Linko из Sales:RetiredProducts (список «Полевого контроля», retire_skus.py: 57 кодов на
/// 21.11.2026). Код сравнивается как у эталона: без регистра, пробелов по краям и нулей в начале («043» = «43»). Выведенный SKU не считается
/// в каталоге ассортимента («продаётся N из M», «молчат», «пропало») и не попадает в «Рек. остаток» и автозаказ (рекомендовать его нечего);
/// продажи по нему в истории (итоги категорий, «Продажи по SKU», аутсток) остаются. Пустой список — выведенных нет.
/// </summary>
public sealed class RetiredProductSet
{
    private readonly HashSet<string> _codes;

    private RetiredProductSet(IEnumerable<string> codes) =>
        _codes = codes.Select(Key).Where(c => c.Length > 0).ToHashSet(StringComparer.Ordinal);

    public static readonly RetiredProductSet Empty = new([]);

    public static RetiredProductSet From(IEnumerable<string>? codes) => new(codes ?? []);

    public static RetiredProductSet Of(SalesOptions options) => From(options.RetiredProducts);

    public int Count => _codes.Count;

    /// <summary>Товар с этим кодом Linko выведен из ассортимента.</summary>
    public bool Contains(string? code) => code is not null && Key(code) is { Length: > 0 } key && _codes.Contains(key);

    /// <summary>Ключ кода: «043» → «43», « T118 » → «t118»; «0» остаётся «0».</summary>
    public static string Key(string code)
    {
        var c = code.Trim().ToLowerInvariant();
        var trimmed = c.TrimStart('0');
        return trimmed.Length == 0 && c.Length > 0 ? "0" : trimmed;
    }
}
