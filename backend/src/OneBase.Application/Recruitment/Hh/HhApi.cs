namespace OneBase.Application.Recruitment.Hh;

/// <summary>Приложение HH (dev.hh.ru): client_id, client_secret, redirect_uri и почта разработчика для HH-User-Agent.</summary>
public sealed record HhApp(string ClientId, string ClientSecret, string RedirectUri, string ContactEmail);

public sealed record HhTokens(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt);

/// <summary>Кто вошёл: компания-работодатель и менеджер (manager.id из /me — для лимитов и проверки доступа к платным методам).</summary>
public sealed record HhMe(string? EmployerId, string? EmployerName, string? ManagerId = null);

public sealed record HhVacancyRef(string Id, string Name, string? Area);

/// <summary>Списки вакансий работодателя на HH (бесплатно): опубликованные, архив, удалённые (скрытые).</summary>
public static class HhVacancyLists
{
    public const string Active = "active";
    public const string Archived = "archived";
    public const string Hidden = "hidden";
}

/// <summary>Вакансия работодателя из списка HH (опубликованные, архив, удалённые): поля для импорта и статуса.</summary>
public sealed record HhEmployerVacancy(string Id, string Name, string? Area, decimal? SalaryFrom, decimal? SalaryTo, string? Currency,
    DateTimeOffset? CreatedAt, DateTimeOffset? ArchivedAt, bool ClosedForApplicants, bool Archived);

/// <summary>
/// Менеджер компании на HH (GET /employers/{id}/managers): VacanciesCount — его опубликованные вакансии; null — у подключённого аккаунта нет прав
/// на просмотр вакансий этого менеджера (по спецификации).
/// </summary>
public sealed record HhManager(string Id, string? Name, int? VacanciesCount);

/// <summary>
/// Вакансия HH целиком (GET /vacancies/{id}, свои вакансии — бесплатно): описание — текстом без разметки, ключевые навыки, занятость и график,
/// признаки архива и «закрыта для откликов». Контактов и данных соискателей здесь нет.
/// </summary>
public sealed record HhVacancyDetail(string Id, string Name, string? Area, decimal? SalaryFrom, decimal? SalaryTo, string? Currency, string? Description,
    IReadOnlyList<string> Skills, string? Employment, string? Schedule, bool Archived, bool ClosedForApplicants, DateTimeOffset? CreatedAt);

/// <summary>Действие по отклику из ответа HH (actions[]): выполняется запросом по url и method, которые отдал HH.</summary>
public sealed record HhAction(string Id, string Name, string Method, string Url);

/// <summary>
/// Отклик из списка (GET /negotiations/response — бесплатно): краткое резюме из ответа — имя, должность, город, зарплата, стаж, ссылка на сайт.
/// Пол, возраст и фото не берутся: на оценку они влиять не должны. Полное резюме (просмотр расходует лимит HH) — не загружается.
/// </summary>
public sealed record HhNegotiationItem(string Id, string? State, DateTimeOffset? UpdatedAt, string ResumeId, string? ResumeUrl, string? FirstName, string? LastName,
    string? MiddleName, string? Title, IReadOnlyList<HhAction> Actions, string? Area = null, string? Salary = null, int? ExperienceMonths = null,
    string? AlternateUrl = null);

public sealed record HhContactItem(string Kind, string? Value, bool Verified);

public sealed record HhResume(string Id, string? FirstName, string? LastName, string? MiddleName, string? Title, string? Area, IReadOnlyList<HhContactItem> Contacts,
    string Text);

public sealed record HhPage<T>(IReadOnlyList<T> Items, int Page, int Pages, int Found = 0);

// ---------- Поиск по базе резюме (GET /resumes) ----------

/// <summary>
/// Условие поиска по тексту (триада text + text.logic + text.field + text.period — по спецификации указывается вся триада). Значения — из
/// справочника HH: logic — all / any / phrase / except; field — everywhere / title / skills / experience / experience_position /
/// experience_description / education; period — all_time / last_year / last_three_years / last_six_years.
/// </summary>
public sealed record HhSearchText(string Text, string Logic = "all", string Field = "everywhere", string Period = "all_time");

/// <summary>
/// Запрос поиска резюме — только параметры из спецификации GET /resumes. Возраст и пол в запрос не попадают никогда (защищённые признаки).
/// Areas — регионы HH (id); Relocation — living / living_or_relocation / relocation; Experience — noExperience / between1And3 / between3And6 /
/// moreThan6; OrderBy — relevance / publication_time / salary_desc / salary_asc; DateFrom — резюме, обновлённые с этого момента; HhVacancyId —
/// «похожие резюме» на вакансию HH (параметр vacancy_id); JobSearchStatuses — только с этими статусами поиска работы (job_search_status; задаётся
/// при запуске из настроек свежести, в запросе вакансии не хранится).
/// </summary>
public sealed record HhResumeQuery(
    IReadOnlyList<HhSearchText> Texts,
    IReadOnlyList<string>? Areas = null,
    string? Relocation = null,
    IReadOnlyList<string>? Experience = null,
    int? SalaryFrom = null,
    int? SalaryTo = null,
    string? Currency = null,
    string OrderBy = "relevance",
    DateTimeOffset? DateFrom = null,
    string? HhVacancyId = null,
    IReadOnlyList<string>? ProfessionalRoles = null,
    IReadOnlyList<string>? JobSearchStatuses = null);

/// <summary>Место работы из резюме HH. Description — обязанности и достижения (в выдаче поиска их нет, только в полном резюме).</summary>
public sealed record HhJob(string? Company, string? Position, string? Start, string? End, string? Description, string? Industry, string? Area);

/// <summary>Образование: kind — primary (основное), additional (курсы), attestation (тесты, экзамены), elementary (среднее).</summary>
public sealed record HhEducation(string Kind, string? Name, string? Organization, string? Result, int? Year);

/// <summary>Платная ссылка из resume.actions: get_with_contact / download_with_contact — использование списывает контакт.</summary>
public sealed record HhContactLinks(string? GetWithContact, string? PdfWithContact);

/// <summary>
/// Резюме HH так, как его хранит и показывает OneBase. Из выдачи поиска (Full = false) — должность, город, зарплата, стаж, места работы без
/// обязанностей, уровень образования, дата обновления; из полного резюме (Full = true) — ещё обязанности, навыки, «о себе», языки, курсы,
/// условия работы. Контакты и ФИО — только если компания их уже открыла (иначе null). Возраст, дата рождения, пол, фото, гражданство и
/// разрешение на работу не берутся вовсе (защищённые признаки) — их нет и в RawJson. ApiUrl — адрес просмотра без контактов (не списывает
/// контакт); ссылки со списанием — отдельно в ContactLinks. JobSearchStatus — статус поиска работы на HH (job_search_status, справочник
/// job_search_statuses_employer: active_search, looking_for_offers, not_looking_for_job, has_job_offer, accepted_job_offer); null — HH не сообщил.
/// </summary>
public sealed record HhResumeData(
    string Id,
    bool Full,
    string? Title,
    string? Area,
    int? SalaryAmount,
    string? SalaryCurrency,
    int? ExperienceMonths,
    IReadOnlyList<HhJob> Jobs,
    string? EducationLevel,
    IReadOnlyList<HhEducation> Education,
    IReadOnlyList<string> Skills,
    string? About,
    IReadOnlyList<string> Languages,
    IReadOnlyList<string> Employments,
    IReadOnlyList<string> Schedules,
    IReadOnlyList<string> WorkFormats,
    string? Relocation,
    IReadOnlyList<string> RelocationAreas,
    string? BusinessTrips,
    IReadOnlyList<string> ProfessionalRoles,
    IReadOnlyList<string> DriverLicenses,
    IReadOnlyList<string> Certificates,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt,
    string? SiteUrl,
    string? ApiUrl,
    string? OwnerId,
    bool CanViewFullInfo,
    string? ContactViewStatus,
    IReadOnlyList<string> HiddenFields,
    string? FirstName,
    string? LastName,
    string? MiddleName,
    IReadOnlyList<HhContactItem> Contacts,
    IReadOnlyList<string> Sites,
    HhContactLinks ContactLinks,
    string? PdfUrl,
    string RawJson,
    string? JobSearchStatus = null,
    string? JobSearchStatusName = null,
    DateTimeOffset? JobSearchStatusChangedAt = null)
{
    /// <summary>
    /// Соискатель скрыл и телефоны, и почту (hidden_fields: phones, email): открытие всё равно спишет контакт, а связаться будет не по чему
    /// (спецификация, «Просмотр резюме с контактами»). Такое открытие OneBase не выполняет.
    /// </summary>
    public bool ContactsHidden => HiddenFields.Contains("phones") && HiddenFields.Contains("email");

    /// <summary>Скрыта часть контактных данных (ФИО и фото, телефоны, почта или прочие контакты) — HR предупреждается до подтверждения.</summary>
    public bool ContactsPartlyHidden => HiddenFields.Any(f => f is "names_and_photo" or "phones" or "email" or "other_contacts");
}

// ---------- Доступ, услуги, лимиты (справочные методы «Услуги работодателя») ----------

/// <summary>Группа платных методов из GET /employers/{id}/managers/{id}/method_access: 1 — резюме и отклики, 2 — поиск резюме, 3 — просмотр резюме с откликом, 4 — просмотр найденных поиском.</summary>
public sealed record HhMethodAccess(string Id, string Description, bool HasAccess);

/// <summary>Активная услуга API из GET /employers/{id}/services/payable_api_actions/active: API_LIMITED — пакет запросов (Actual из Initial), API_UNLIMITED — без пакета.</summary>
public sealed record HhPayableService(string Id, string TypeId, string? TypeName, int? Actual, int? Initial, DateTimeOffset? ActivatedAt, DateTimeOffset? ExpiresAt);

/// <summary>Дневной лимит просмотра резюме менеджера (GET /employers/{id}/managers/{id}/limits/resume): всего, из API; лимит, потрачено, осталось.</summary>
public sealed record HhManagerLimits(int? Limit, int? LimitApi, int? Spend, int? SpendApi, int? Left, int? LeftApi);

/// <summary>Регион HH (общий справочник /areas): ID, название, вложенные регионы.</summary>
public sealed record HhArea(string Id, string Name, IReadOnlyList<HhArea> Areas);

/// <summary>Ошибка API HH: статус и тип из ответа (errors[].type / value или error / error_description), текст — для HR.</summary>
public sealed class HhApiException(string message, int status, string? type = null, string? value = null, TimeSpan? retryAfter = null) : Exception(message)
{
    public int Status { get; } = status;
    public string? Type { get; } = type;
    public string? Value { get; } = value;

    /// <summary>Заголовок Retry-After ответа (если HH его прислал).</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;

    public bool TokenExpired => Type == "oauth" && Value == "token_expired";
}

/// <summary>
/// Официальный API HeadHunter (api.hh.ru, сайт hh.uz — параметр host). Только методы из спецификации
/// https://api.hh.ru/openapi/specification/public: вход OAuth (hh.ru/oauth/authorize, POST /token), /me, опубликованные вакансии
/// работодателя, отклики коллекции «response», просмотр резюме, действие по отклику из actions[]. Переписка в откликах в API устарела — не
/// используется. Каждый вызов идёт через Quota Guard (<see cref="HhOperations"/>): просмотр резюме расходует лимит HH и заблокирован.
/// </summary>
public interface IHhApi
{
    string AuthorizeUrl(string clientId, string redirectUri, string state);

    Task<HhTokens> ExchangeCodeAsync(HhApp app, string code, CancellationToken ct);

    Task<HhTokens> RefreshAsync(HhApp app, string refreshToken, CancellationToken ct);

    Task<HhMe> MeAsync(HhApp app, string token, CancellationToken ct);

    Task<HhPage<HhVacancyRef>> ActiveVacanciesAsync(HhApp app, string token, string employerId, int page, CancellationToken ct);

    /// <summary>
    /// Вакансии работодателя из списка <see cref="HhVacancyLists"/>: active, archived или hidden. По умолчанию HH отдаёт вакансии текущего менеджера;
    /// managerId — вакансии другого менеджера (manager_id), allAccessible — опубликованные текущего и всех менеджеров, к которым выдан доступ
    /// (all_accessible, только для active).
    /// </summary>
    Task<HhPage<HhEmployerVacancy>> EmployerVacanciesAsync(HhApp app, string token, string employerId, string list, int page, string? managerId, bool allAccessible,
        CancellationToken ct);

    /// <summary>Менеджеры компании (GET /employers/{id}/managers, до 200 на странице).</summary>
    Task<HhPage<HhManager>> ManagersAsync(HhApp app, string token, string employerId, int page, CancellationToken ct);

    /// <summary>Вакансия целиком (GET /vacancies/{id}). Нет такой или нет прав — HhApiException 404.</summary>
    Task<HhVacancyDetail> VacancyAsync(HhApp app, string token, string vacancyId, CancellationToken ct);

    /// <summary>Перенести вакансию в архив HH (PUT /employers/{id}/vacancies/archived/{id}); успех — только ответ 204.</summary>
    Task ArchiveVacancyAsync(HhApp app, string token, string employerId, string vacancyId, CancellationToken ct);

    Task<HhPage<HhNegotiationItem>> ResponsesAsync(HhApp app, string token, string vacancyId, int page, CancellationToken ct);

    Task<HhResume> ResumeAsync(HhApp app, string token, string resumeUrl, CancellationToken ct);

    Task ExecuteActionAsync(HhApp app, string token, HhAction action, string? message, CancellationToken ct);

    /// <summary>Поиск по базе резюме (GET /resumes): страница выдачи — краткие резюме. Требует услуги доступа к базе; контакт не списывает.</summary>
    Task<HhPage<HhResumeData>> SearchResumesAsync(HhApp app, string token, HhResumeQuery query, int page, int perPage, CancellationToken ct);

    /// <summary>
    /// Полное резюме без контактов: GET /resumes/{id} (адрес из выдачи или по ID). Адрес со списанием контакта (with_contact) — отклоняется
    /// до отправки. Для резюме из поиска расходует пакет запросов API и дневной лимит просмотров.
    /// </summary>
    Task<HhResumeData> ResumeDetailAsync(HhApp app, string token, string resumeIdOrUrl, CancellationToken ct);

    /// <summary>Резюме с контактами — только по ссылке get_with_contact из ответа HH (списывает контакт). Другой адрес — отклоняется до отправки.</summary>
    Task<HhResumeData> ResumeWithContactsAsync(HhApp app, string token, string getWithContactUrl, CancellationToken ct);

    Task<IReadOnlyList<HhMethodAccess>> MethodAccessAsync(HhApp app, string token, string employerId, string managerId, CancellationToken ct);

    Task<IReadOnlyList<HhPayableService>> PayableServicesAsync(HhApp app, string token, string employerId, CancellationToken ct);

    Task<HhManagerLimits> ManagerLimitsAsync(HhApp app, string token, string employerId, string managerId, CancellationToken ct);

    /// <summary>Справочник стран (GET /areas/countries) — общий справочник, без авторизации.</summary>
    Task<IReadOnlyList<HhArea>> CountriesAsync(HhApp app, CancellationToken ct);

    /// <summary>Регион с вложенными (GET /areas/{id}) — общий справочник, без авторизации.</summary>
    Task<HhArea> AreaAsync(HhApp app, string areaId, CancellationToken ct);
}

/// <summary>Ссылки на сайт HH: резюме кандидата открывает HR сам (в своём аккаунте), OneBase их не загружает.</summary>
public static partial class HhLinks
{
    /// <summary>Адрес сайта HH (https, hh.uz или hh.ru и их поддомены).</summary>
    public static bool IsSite(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host is "hh.uz" or "hh.ru" || u.Host.EndsWith(".hh.uz", StringComparison.Ordinal) || u.Host.EndsWith(".hh.ru", StringComparison.Ordinal));

    /// <summary>Резюме на hh.uz по его ID.</summary>
    public static string Resume(string resumeId) => $"https://hh.uz/resume/{Uri.EscapeDataString(resumeId)}";

    /// <summary>ID резюме из ссылки на профиль (hh.uz/resume/…, hh.ru/resume/…); не ссылка HH — null.</summary>
    public static string? ResumeId(string? url)
    {
        if (!IsSite(url?.Trim()))
        {
            return null;
        }

        var m = ResumePath().Match(new Uri(url!.Trim()).AbsolutePath);
        return m.Success ? m.Groups[1].Value : null;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^/resume/([0-9a-fA-F]{20,64})/?$")]
    private static partial System.Text.RegularExpressions.Regex ResumePath();
}
