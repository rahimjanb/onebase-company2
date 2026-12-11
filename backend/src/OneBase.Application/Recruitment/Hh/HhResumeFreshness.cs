using OneBase.Application.Field;

namespace OneBase.Application.Recruitment.Hh;

/// <summary>
/// Итог проверки «резюме свежее и человек ищет работу»: State — fresh (можно открывать контакты), stale (резюме давно не обновлялось),
/// not_looking (на HH отметил, что не ищет работу или уже вышел на новое место), no_date (HH не сообщил дату обновления); Reason — текст для HR;
/// AgeDays — сколько дней назад обновлялось.
/// </summary>
public sealed record HhFreshness(string State, string? Reason, int? AgeDays)
{
    public bool Ok => State == HhResumeFreshness.Fresh;
}

/// <summary>Статус поиска работы из справочника HH (job_search_statuses_employer) для экрана: код, подпись, можно ли допускать.</summary>
public sealed record HhJobStatusOption(string Code, string Label, bool Selectable);

/// <summary>
/// Свежесть резюме и статус поиска работы (07.12.2026): платные контакты открываются только у тех, кто правда ищет работу — резюме обновлялось
/// не раньше заданного срока (по умолчанию 60 дней) и на HH не стоит «Не ищет работу» / «Вышел на новое место». Те же правила сужают поиск
/// по базе HH (date_from и job_search_status). Статусы — справочник HH job_search_statuses_employer (спецификация api.hh.ru, 07.12.2026); статус
/// приходит только с параметром with_job_search_status=true. Без запросов и базы — проверяется юнит-тестами.
/// </summary>
public static class HhResumeFreshness
{
    public const string Fresh = "fresh";
    public const string Stale = "stale";
    public const string NotLooking = "not_looking";
    public const string NoDate = "no_date";

    public const string ActiveSearch = "active_search";
    public const string LookingForOffers = "looking_for_offers";
    public const string NotLookingForJob = "not_looking_for_job";
    public const string HasJobOffer = "has_job_offer";
    public const string AcceptedJobOffer = "accepted_job_offer";

    /// <summary>Срок свежести по умолчанию: резюме обновлялось не раньше 60 дней назад.</summary>
    public const int DefaultMaxAgeDays = 60;

    /// <summary>Статусы, при которых открываем контакты по умолчанию; «не ищет» и «вышел на новое место» — никогда.</summary>
    public static readonly IReadOnlyList<string> DefaultAllowed = [ActiveSearch, LookingForOffers, HasJobOffer];

    /// <summary>Статусы для экрана: первые три HR может включать и выключать, «не ищет» и «вышел на новое место» не допускаются никогда.</summary>
    public static readonly IReadOnlyList<HhJobStatusOption> Options =
    [
        new(ActiveSearch, "Активно ищет работу", true),
        new(LookingForOffers, "Рассматривает предложения", true),
        new(HasJobOffer, "Предложили работу, решает", true),
        new(NotLookingForJob, "Не ищет работу", false),
        new(AcceptedJobOffer, "Вышел на новое место", false),
    ];

    public static string Label(string? status) =>
        Options.FirstOrDefault(o => o.Code == status)?.Label ?? (string.IsNullOrWhiteSpace(status) ? "статус не указан" : status);

    /// <summary>Настройка из строки базы («a,b,c») — только допустимые коды; пусто или мусор — по умолчанию.</summary>
    public static IReadOnlyList<string> Parse(string? value)
    {
        var codes = (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(c => Options.Any(o => o.Selectable && o.Code == c)).Distinct().ToList();
        return codes.Count > 0 ? codes : DefaultAllowed;
    }

    /// <summary>Ввод HR → строка для базы: только допускаемые коды, хотя бы один; иначе — понятная ошибка.</summary>
    public static string Normalize(IEnumerable<string> statuses)
    {
        var list = statuses.Select(s => s.Trim()).Distinct().ToList();
        if (list.FirstOrDefault(s => Options.Any(o => o.Code == s && !o.Selectable)) is { } never)
        {
            throw new FieldValidationException($"«{Label(never)}» не допускается: такому кандидату контакты не открываем.");
        }

        var codes = list.Where(s => Options.Any(o => o.Selectable && o.Code == s)).ToList();
        return codes.Count == 0
            ? throw new FieldValidationException("Выберите хотя бы один статус поиска работы, при котором можно открывать контакты.")
            : string.Join(',', Options.Where(o => codes.Contains(o.Code)).Select(o => o.Code));
    }

    /// <summary>
    /// Проверка резюме: статус на HH (если HH его сообщил) — среди допущенных; дата обновления — не старше maxAgeDays. Статус не указан — по
    /// дате; дата не указана — открывать нельзя (свежесть не проверить).
    /// </summary>
    public static HhFreshness Check(DateTimeOffset? updatedAt, string? status, DateTimeOffset now, int maxAgeDays, IReadOnlyCollection<string> allowed)
    {
        int? age = updatedAt is { } u ? Math.Max(0, (int)Math.Floor((now - u).TotalDays)) : null;
        if (!string.IsNullOrWhiteSpace(status) && !allowed.Contains(status))
        {
            return new HhFreshness(NotLooking, status is NotLookingForJob or AcceptedJobOffer
                ? $"На HH у кандидата стоит «{Label(status)}» — он не ищет работу. Контакты не открываем, ничего не списано."
                : $"На HH у кандидата стоит «{Label(status)}» — такой статус в настройках поиска не допущен. Контакты не открываем, ничего не списано.", age);
        }

        if (age is null)
        {
            return new HhFreshness(NoDate,
                "HH не сообщил, когда резюме обновлялось, — свежесть не проверить. Загрузите полное резюме (это не контакт), затем откройте контакты.", null);
        }

        return age > maxAgeDays
            ? new HhFreshness(Stale, $"Резюме последний раз обновлялось {updatedAt!.Value.ToOffset(TimeSpan.FromHours(5)):dd.MM.yyyy} — {age} дн. назад, а допускается "
                                     + $"не старше {maxAgeDays} дн.: кандидат, скорее всего, уже не ищет работу. Контакты не открываем, ничего не списано.", age)
            : new HhFreshness(Fresh, null, age);
    }
}
