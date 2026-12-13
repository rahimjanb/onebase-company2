using System.Text.RegularExpressions;

namespace OneBase.Application.Telegram.Weekly;

/// <summary>
/// Имя человека в еженедельном PDF — как в образцах «Полевого контроля», без служебных пометок Linko: должность в начале или в конце
/// («Супер Иван Иванов», «super Петров Пётр», «Supervayzer Ali .», «Иван (Азам) Супер») и метка компании латиницей после
/// кириллического имени («Анна Смирнова  ОПТ», «Иван (Алам) Маркет»). Имя целиком латиницей («ANNA SMIRNOVA») и обычная фамилия
/// латиницей («… Karimov») не трогаются; должность в скобках («( agent )») убирается; от имени ничего не осталось — исходное.
/// </summary>
public static partial class WeeklyNames
{
    public static string Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return name?.Trim() ?? "";
        }

        var original = Spaces().Replace(name, " ").Trim();
        var s = Spaces().Replace(RoleInBrackets().Replace(original, " "), " ").Trim();
        s = RoleHead().Replace(s, "");
        s = RoleTail().Replace(s, "");
        if (s.Any(IsCyrillic))
        {
            s = TagTail().Replace(s, "");
        }

        s = s.Trim(' ', '.', ',', '-', ':');
        return s.Length > 0 ? s : original;
    }

    private static bool IsCyrillic(char ch) => ch is >= 'Ѐ' and <= 'ӿ';

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^(?:супер(?:вайзер)?|super(?:vayzer|visor|wayzer)?|свр|svr)(?![\p{L}\d])[\s.:\-]*", RegexOptions.IgnoreCase)]
    private static partial Regex RoleHead();

    [GeneratedRegex(@"[\s.:\-]+(?:супер(?:вайзер)?|super(?:vayzer|visor|wayzer)?|свр|svr)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex RoleTail();

    /// <summary>
    /// Метка в конце после кириллического имени: слова заглавными латиницей («GOOD FOOD»), слитное название с заглавной внутри («BestTrade»), короткое
    /// слово заглавными кириллицей («ЗАР»), номер ТП («ТП 3»).
    /// </summary>
    [GeneratedRegex(@"(?:\s+(?:[A-Z]{2,}|[A-Z][a-z]+[A-Z][A-Za-z]*|[А-ЯЁ]{2,4}|ТП\s*\d+))+\s*\.?$")]
    private static partial Regex TagTail();

    /// <summary>Должность в скобках: «Lochinbek ( agent ) Xusanov».</summary>
    [GeneratedRegex(@"\(\s*(?:agent|агент|тп|tp)\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex RoleInBrackets();
}
