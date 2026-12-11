using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OneBase.Domain.Recruitment;

namespace OneBase.Application.Recruitment.Hh;

/// <summary>
/// Смена статуса вакансии OneBase по смене состояния на HH: Status — новый статус (null — не менять), Archive/Unarchive — архив OneBase,
/// Message — строка журнала, Notify — сообщить HR (вакансия OneBase, а на HH её закрыли).
/// </summary>
public sealed record HhVacancyTransition(VacancyStatus? Status, bool Archive, bool Unarchive, string Message, bool Notify = false);

/// <summary>Новая вакансия HH и вакансии OneBase без связи с HH с тем же названием и городом: завести, связать с единственной или пропустить (неоднозначно).</summary>
public enum HhMatchDecision
{
    Import,
    Link,
    Skip,
}

/// <summary>
/// Правила синхронизации вакансий с HH (без запросов и базы — проверяются юнит-тестами): состояние на HH, что оно значит для статуса в OneBase,
/// какие поля HH переносятся (название, город, зарплата в сумах, описание текстом, занятость) и отпечаток этих полей.
/// </summary>
public static partial class HhVacancyRules
{
    /// <summary>Состояние вакансии из списка HH: опубликованная (или закрытая для откликов), в архиве, удалённая.</summary>
    public static string StateOf(HhEmployerVacancy v, string list) => list switch
    {
        HhVacancyLists.Archived => VacancyHhStates.Archived,
        HhVacancyLists.Hidden => VacancyHhStates.Hidden,
        _ => v.Archived ? VacancyHhStates.Archived : v.ClosedForApplicants ? VacancyHhStates.Closed : VacancyHhStates.Active,
    };

    public static string StateOf(HhVacancyDetail v) =>
        v.Archived ? VacancyHhStates.Archived : v.ClosedForApplicants ? VacancyHhStates.Closed : VacancyHhStates.Active;

    public static string StateLabel(string? state) => state switch
    {
        VacancyHhStates.Active => "опубликована",
        VacancyHhStates.Closed => "закрыта для откликов",
        VacancyHhStates.Archived => "в архиве",
        VacancyHhStates.Hidden => "удалена",
        VacancyHhStates.Missing => "не найдена",
        _ => "ещё не проверялась",
    };

    /// <summary>
    /// Что делать с вакансией OneBase, когда состояние на HH сменилось (before → after; одинаковые — ничего: ручные решения HR в OneBase не
    /// перебиваются). Вакансия из HH: закрыли или удалили на HH — «Закрыта» и в архив (кандидаты и история остаются, отклики не отклоняются);
    /// «закрыта для откликов» — пауза; снова опубликовали — активна (и из архива). Вакансия OneBase, связанная с HH, — статус не меняется,
    /// только отметка и сообщение HR, если на HH её закрыли.
    /// </summary>
    public static HhVacancyTransition? Decide(VacancySource source, VacancyStatus status, bool archived, string? before, string after)
    {
        if (before == after || after == VacancyHhStates.Missing)
        {
            return null;
        }

        var closedOnHh = after is VacancyHhStates.Archived or VacancyHhStates.Hidden;
        if (source == VacancySource.OneBase)
        {
            return new HhVacancyTransition(null, false, false, $"На HH вакансия {StateLabel(after)} — статус в OneBase не меняется (вакансия создана в OneBase).",
                closedOnHh && status is VacancyStatus.Open or VacancyStatus.Paused);
        }

        var wasClosedOnHh = before is VacancyHhStates.Archived or VacancyHhStates.Hidden;
        var stateOnly = new HhVacancyTransition(null, false, false, $"На HH вакансия {StateLabel(after)}.");
        if (closedOnHh)
        {
            return status == VacancyStatus.Closed && archived
                ? stateOnly
                : new HhVacancyTransition(status == VacancyStatus.Closed ? null : VacancyStatus.Closed, !archived, false,
                    after == VacancyHhStates.Hidden
                        ? "Вакансию удалили на HH — в OneBase закрыта и в архиве. Кандидаты, отклики и история сохранены."
                        : "Вакансию закрыли на HH (перенесли в архив) — в OneBase закрыта и в архиве. Кандидаты, отклики и история сохранены.");
        }

        var target = after == VacancyHhStates.Closed ? VacancyStatus.Paused : VacancyStatus.Open;
        if (wasClosedOnHh)
        {
            return new HhVacancyTransition(target, false, archived, after == VacancyHhStates.Closed
                ? "Вакансию снова опубликовали на HH (закрыта для откликов) — в OneBase вернули из архива и приостановили."
                : "Вакансию снова опубликовали на HH — в OneBase вернули из архива, активна.");
        }

        return (after, status) switch
        {
            (VacancyHhStates.Closed, VacancyStatus.Open) => new HhVacancyTransition(VacancyStatus.Paused, false, false,
                "На HH вакансию закрыли для откликов — в OneBase приостановлена."),
            (VacancyHhStates.Active, VacancyStatus.Paused) => new HhVacancyTransition(VacancyStatus.Open, false, false,
                "На HH вакансию снова открыли для откликов — в OneBase активна."),
            _ => stateOnly,
        };
    }

    /// <summary>Отпечаток полей HH из списка (название, город, зарплата): изменился — поля вакансии обновляются из HH.</summary>
    public static string Hash(string name, string? area, decimal? from, decimal? to, string? currency) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{name.Trim()}|{area?.Trim()}|{from}|{to}|{currency}")))[..32];

    public static string Hash(HhEmployerVacancy v) => Hash(v.Name, v.Area, v.SalaryFrom, v.SalaryTo, v.Currency);

    /// <summary>
    /// Ключ «то же название и город» — найти вакансию OneBase, которую HR завёл вручную, а потом разместил на HH без связи: регистр, «ё», знаки
    /// препинания и лишние пробелы не важны.
    /// </summary>
    public static string MatchKey(string? title, string? city) => $"{Normalize(title)}|{Normalize(city)}";

    private static string Normalize(string? value) =>
        string.Join(' ', new string((value ?? string.Empty).ToLowerInvariant().Replace('ё', 'е').Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Какую вакансию OneBase можно считать той же, что новая вакансия HH: опубликованной на HH — черновик, открытую или на паузе (не в архиве);
    /// архивной на HH — закрытую. Иначе старая закрытая вакансия OneBase «съела» бы новую публикацию на HH, и наоборот.
    /// </summary>
    public static bool CanLink(string hhState, VacancyStatus status, bool archived) =>
        hhState is VacancyHhStates.Archived or VacancyHhStates.Hidden
            ? status == VacancyStatus.Closed
            : !archived && status is VacancyStatus.Draft or VacancyStatus.Open or VacancyStatus.Paused;

    /// <summary>
    /// Решение по новой вакансии HH: подходящих вакансий OneBase нет — завести; ровно одна и на HH такая тоже одна — связать (дубль не создаётся);
    /// иначе неясно, какая с какой, — пропустить: HR связывает сам в карточке вакансии.
    /// </summary>
    public static HhMatchDecision Match(int sameOnHh, int sameInOneBase) =>
        sameInOneBase == 0 ? HhMatchDecision.Import : sameInOneBase == 1 && sameOnHh == 1 ? HhMatchDecision.Link : HhMatchDecision.Skip;

    /// <summary>Зарплата в OneBase — в сумах: из HH берётся только UZS; другая валюта — строкой в условиях (<see cref="SalaryNote"/>).</summary>
    public static (decimal? From, decimal? To) SalaryUzs(decimal? from, decimal? to, string? currency) =>
        currency is "UZS" or "UZ" ? (from, to) : (null, null);

    public static string? SalaryNote(decimal? from, decimal? to, string? currency)
    {
        if (currency is null or "UZS" or "UZ" || (from is null && to is null))
        {
            return null;
        }

        string N(decimal v) => v.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');
        var range = (from, to) switch
        {
            ({ } f, { } t) => $"{N(f)}–{N(t)}",
            ({ } f, null) => $"от {N(f)}",
            (null, { } t) => $"до {N(t)}",
            _ => string.Empty,
        };
        return $"Зарплата на HH: {range} {currency}";
    }

    /// <summary>Тип занятости OneBase (full, part, shift, remote, temporary) по занятости и графику HH; не распознали — null.</summary>
    public static string? Employment(string? employment, string? schedule)
    {
        var s = schedule?.ToLowerInvariant();
        if (s is "remote")
        {
            return "remote";
        }

        if (s is "shift" or "flyinflyout" or "fly_in_fly_out")
        {
            return "shift";
        }

        return employment?.ToLowerInvariant() switch
        {
            "full" => "full",
            "part" => "part",
            "project" or "probation" or "volunteer" or "side_job" => "temporary",
            "fly_in_fly_out" => "shift",
            _ => null,
        };
    }

    /// <summary>Описание вакансии HH (HTML) — обычным текстом: абзацы и пункты списков — с новой строки, остальная разметка убирается.</summary>
    public static string TextFromHtml(string html)
    {
        var text = ParagraphTags().Replace(html, "\n\n");
        text = BreakTags().Replace(text, "\n");
        text = ItemTags().Replace(text, "\n• ");
        text = AnyTag().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text).Replace(' ', ' ');
        var lines = text.Split('\n').Select(l => Spaces().Replace(l, " ").Trim()).ToList();
        var sb = new StringBuilder();
        var blank = false;
        foreach (var line in lines)
        {
            if (line.Length == 0 || line == "•")
            {
                blank = sb.Length > 0;
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append(blank && !line.StartsWith('•') ? "\n\n" : "\n");
            }

            sb.Append(line);
            blank = false;
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"<\s*(/p|/div|/h[1-6]|/ul|/ol)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex ParagraphTags();

    [GeneratedRegex(@"<\s*br\s*/?\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTags();

    [GeneratedRegex(@"<\s*li[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ItemTags();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"[ \t\r]+")]
    private static partial Regex Spaces();
}
