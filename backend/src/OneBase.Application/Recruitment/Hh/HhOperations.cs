namespace OneBase.Application.Recruitment.Hh;

/// <summary>
/// Операция API HH в каталоге Quota Guard: стоимость (free — услуги и лимиты не расходует; access — нужна купленная услуга доступа к базе
/// резюме, сам запрос ничего не списывает; limit — расходует пакет запросов API или дневной лимит просмотров HH; paid — списывает контакт;
/// unknown — бесплатность не подтверждена), разрешена ли автоматически и вручную (кнопкой HR), почему и источник.
/// </summary>
public sealed record HhOperation(string Code, string Method, string Path, string Cost, bool Auto, bool Manual, string Why, string Source);

/// <summary>
/// Разрешение OneBase на расход для одной операции не бесплатной категории: без него Quota Guard такую операцию не пропускает. DailyCap —
/// сколько раз за последние 24 часа операцию можно выполнить (считается по журналу HhApiCalls; 0 — нельзя); ConfirmationId — для платной
/// операции: запись подтверждения HR (без неё платная операция не выполняется).
/// </summary>
public sealed record HhSpendPermit(string Operation, int DailyCap, Guid? ConfirmationId = null);

/// <summary>
/// Каталог операций HH (аудиты 14.11.2026 и 02.12.2026 по спецификации https://api.hh.ru/openapi/specification/public, статьям hh.ru/article/31102 и
/// hh.ru/article/28570, соглашению https://dev.hh.ru/admin/developer_agreement). Правила (решение компании 02.12.2026): бесплатные — как раньше;
/// поиск по базе — только по разрешению поиска OneBase; полное резюме найденного — по разрешению с суточным числом, которое задаёт HR; контакты —
/// только кнопкой HR после подтверждения; резюме откликнувшихся через API по-прежнему не загружаются. Бесплатность не подтверждена — блок.
/// Новые методы добавляются сюда с источником — иначе вызвать нельзя.
/// </summary>
public static class HhOperations
{
    public const string Free = "free";
    public const string Access = "access";
    public const string Limit = "limit";
    public const string Paid = "paid";
    public const string Unknown = "unknown";

    public const string Token = "oauth.token";
    public const string Me = "me";
    public const string Vacancies = "vacancies.active";
    public const string VacanciesArchived = "vacancies.archived";
    public const string VacanciesHidden = "vacancies.hidden";
    public const string VacancyView = "vacancy.view";
    public const string Managers = "employer.managers";
    public const string VacancyArchive = "vacancy.archive";
    public const string Negotiations = "negotiations.list";
    public const string Action = "negotiations.action";
    public const string ActionMessage = "negotiations.action.message";
    public const string ResumeView = "resume.view";
    public const string ResumeSearch = "resume.search";
    public const string ResumeViewFound = "resume.view.found";
    public const string Contacts = "resume.contacts";
    public const string Messages = "negotiations.messages";
    public const string InviteWithoutResponse = "negotiations.invite.new";
    public const string ResumeHistory = "resume.negotiations_history";
    public const string MethodAccess = "employer.method_access";
    public const string PayableServices = "employer.payable_api_actions";
    public const string ManagerLimits = "manager.limits_resume";
    public const string Areas = "dictionary.areas";

    private const string Spec = "api.hh.ru/openapi/specification/public";

    public static readonly IReadOnlyList<HhOperation> All =
    [
        new(Token, "POST", "/token", Free, true, true, "Вход и обновление токена OAuth — не платный метод.", Spec),
        new(Me, "GET", "/me", Free, true, true, "Кто вошёл: работодатель и менеджер. В группы платных методов не входит.", Spec),
        new(Vacancies, "GET", "/employers/{id}/vacancies/active", Free, true, true,
            "Опубликованные вакансии: свои и менеджеров, к которым выдан доступ (all_accessible). В группы платных методов не входит.", Spec),
        new(VacanciesArchived, "GET", "/employers/{id}/vacancies/archived", Free, true, true,
            "Вакансии в архиве (закрытые): синхронизация статусов и импорт кнопкой «Обновить из HH» — по каждому доступному менеджеру (manager_id). "
            + "В группы платных методов не входит.", Spec),
        new(Managers, "GET", "/employers/{id}/managers", Free, true, true,
            "Список менеджеров компании — чьи вакансии видны подключённому аккаунту (vacancies_count = null — прав нет). Справочный метод, в группы "
            + "платных методов не входит.", Spec),
        new(VacanciesHidden, "GET", "/employers/{id}/vacancies/hidden", Free, true, true,
            "Свои удалённые вакансии: синхронизация статусов. В группы платных методов не входит.", Spec),
        new(VacancyView, "GET", "/vacancies/{id}", Free, true, true,
            "Вакансия целиком (описание, навыки, занятость) — для импорта в OneBase и проверки статуса. Просмотр вакансий не платный.", Spec),
        new(VacancyArchive, "PUT", "/employers/{id}/vacancies/archived/{id}", Free, false, true,
            "Закрыть вакансию на HH (перенести в архив) — без списания; только кнопкой HR при закрытии вакансии в OneBase. Вернуть из архива можно "
            + "только повторной публикацией (платно) — OneBase этого не делает.", Spec),
        new(Negotiations, "GET", "/negotiations/response", Free, true, true,
            "Отклики на свои вакансии: с декабря 2022 работа с откликами не требует покупки услуг, «для работы с существующим откликом доступ не требуется». "
            + "Если HH всё же ответит, что нужна оплата (api_access_payment), — предохранитель останавливает синхронизацию.",
            "hh.ru/article/31102; " + Spec),
        new(Action, "PUT/POST", "url из actions[] отклика", Free, false, true,
            "Пригласить или отказать по существующему отклику — без списания. Только кнопкой HR и без текста сообщения.", Spec),
        new(MethodAccess, "GET", "/employers/{id}/managers/{id}/method_access", Free, true, true,
            "Справочный метод «Проверка доступа к платным методам» (раздел «Услуги работодателя»): сам в перечень платных групп не входит.", Spec),
        new(PayableServices, "GET", "/employers/{id}/services/payable_api_actions/active", Free, true, true,
            "Справочный метод «Информация по активным услугам API для платных методов»: остаток пакета запросов (API_LIMITED). В платные группы не входит.", Spec),
        new(ManagerLimits, "GET", "/employers/{id}/managers/{id}/limits/resume", Free, true, true,
            "Справочный метод «Дневной лимит просмотра резюме для текущего менеджера». В платные группы не входит.", Spec),
        new(Areas, "GET", "/areas/countries, /areas/{id}", Free, true, true,
            "Общий справочник регионов (страны и города) — без авторизации, не платный: город вакансии → регион поиска.", Spec),
        new(ResumeSearch, "GET", "/resumes", Access, true, true,
            "Поиск по базе резюме: группа платных методов №2 — нужна купленная услуга доступа к базе резюме; запрос контакт не списывает, но есть дневной "
            + "лимит поиска (429 daily_resume_search_limit_exceeded). Выдача — краткие резюме без контактов. Только по разрешению поиска OneBase.",
            "hh.ru/article/31102; " + Spec),
        new(ResumeViewFound, "GET", "/resumes/{id} (найдено поиском)", Limit, true, true,
            "Полное резюме найденного поиском (без контактов): «существует ограничение на кол-во запросов к методу просмотра резюме, для резюме полученных при "
            + "использовании поиска по базе резюме» — расходует пакет запросов к API (API_LIMITED) и дневной лимит просмотров. Только в пределах суточного "
            + "числа, которое задаёт HR, или кнопкой HR.", Spec),
        new(Contacts, "GET", "ссылка get_with_contact из resume.actions", Paid, false, true,
            "«При использовании этих ссылок будет списание контакта у клиента» — один раз на резюме для всей компании. Только кнопкой HR после подтверждения; "
            + "контакты скрыты соискателем — не выполняется.", Spec),
        new(ResumeView, "GET", "/resumes/{id} (отклик)", Limit, false, false,
            "Резюме откликнувшегося открывается без списания контакта, но расходует дневной лимит просмотров резюме (500 в сутки). Правило — лимиты не "
            + "расходовать: резюме HR открывает на hh.uz сам и загружает файлом. По вакансиям с оплатой за отклик (HH_PAY_FOR_PERFORMANCE) стоимость не подтверждена.",
            "hh.ru/article/31102; hh.ru/article/28570; " + Spec),
        new(Messages, "GET/POST", "/negotiations/{id}/messages", Unknown, false, false, "Методы устарели и не поддерживаются; сообщения через HH правилом запрещены.", Spec),
        new(ActionMessage, "PUT/POST", "url из actions[] + message", Unknown, false, false,
            "Сообщение кандидату через HH — запрещено правилом (сообщения через HH не отправляем); методы переписки в откликах устарели.", Spec),
        new(InviteWithoutResponse, "POST", "/negotiations/phone_interview", Paid, false, false,
            "Приглашение кандидата без отклика списывает контакт и требует доступа к базе резюме — кандидатам из поиска OneBase сам не пишет.", "hh.ru/article/28570; " + Spec),
        new(ResumeHistory, "GET", "/resumes/{id}/negotiations_history", Paid, false, false, "Помечен в спецификации как требующий платного доступа.", Spec),
    ];

    public static HhOperation Get(string code) => All.FirstOrDefault(o => o.Code == code) ?? new HhOperation(code, "?", "?", Unknown, false, false,
        "Операции нет в каталоге — стоимость не подтверждена.", "—");

    private static string CostText(string cost) => cost switch
    {
        Access => "нужна услуга доступа к базе резюме HH",
        Limit => "расходует пакет запросов или лимит просмотров HH",
        Paid => "платная операция HH (списание контакта)",
        _ => "бесплатность не подтверждена",
    };

    /// <summary>
    /// Решение Quota Guard по каталогу: разрешено ли и почему нет. Не бесплатная операция — только с разрешением OneBase на эту операцию
    /// (<see cref="HhSpendPermit"/>), платная — ещё и кнопкой HR с записью подтверждения. Перед отправкой проверяются ещё предохранитель,
    /// суточные пределы и пауза HH.
    /// </summary>
    public static (bool Allowed, string? Reason) Check(string code, bool manual, HhSpendPermit? permit = null)
    {
        var op = Get(code);
        if (op.Cost == Unknown || !(op.Auto || op.Manual))
        {
            return (false, $"Заблокировано: {(op.Cost == Free ? "операция запрещена правилом" : CostText(op.Cost))}. {op.Why}");
        }

        if (manual ? !op.Manual : !op.Auto)
        {
            return (false, $"Заблокировано: {(manual ? "операция только автоматическая" : "операция выполняется только кнопкой HR")}. {op.Why}");
        }

        if (op.Cost == Free)
        {
            return (true, null);
        }

        if (permit is null || permit.Operation != code)
        {
            return (false, $"Заблокировано: {CostText(op.Cost)} — нет разрешения OneBase на расход. {op.Why}");
        }

        if (permit.DailyCap <= 0)
        {
            return (false, $"Заблокировано: {CostText(op.Cost)} — суточное число для этой операции в настройках OneBase равно 0.");
        }

        return op.Cost == Paid && permit.ConfirmationId is null
            ? (false, "Заблокировано: платная операция HH выполняется только после подтверждения HR.")
            : (true, null);
    }

    /// <summary>
    /// Ответы HH о деньгах и лимитах: нужна оплата или услуга, исчерпан лимит. Запрос при этом ничего не списал. Для бесплатной операции —
    /// предохранитель останавливает синхронизацию до решения HR; для операции с услугой или лимитом — она сама приостанавливается на сутки
    /// (автоматически), отклики при этом продолжают загружаться.
    /// </summary>
    public static bool IsBillingError(string? type, string? value) =>
        type is "api_access_payment" or "action_must_be_payed" or "not_enough_purchased_services"
        || value is "view_limit_exceeded" or "daily_resume_search_limit_without_services_exceeded" or "daily_resume_search_limit_exceeded"
            or "no_available_service" or "quota_exceeded" or "not_enough_purchased_services" or "action_must_be_payed" or "cant_view_contacts";

    /// <summary>То же по записи журнала: ErrorType хранится как «type:value».</summary>
    public static bool IsBillingError(string? errorType)
    {
        if (string.IsNullOrEmpty(errorType))
        {
            return false;
        }

        var i = errorType.IndexOf(':');
        return i < 0 ? IsBillingError(errorType, null) : IsBillingError(errorType[..i], errorType[(i + 1)..]);
    }

    /// <summary>Суточный предел запросов OneBase к HH (HH числовых лимитов не публикует; не делаем лишних запросов).</summary>
    public const int DailyCap = 2000;

    /// <summary>Пауза между запросами к HH.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>HH ответил 429 без Retry-After — пауза перед следующим запросом этой операции.</summary>
    public static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromMinutes(1);

    /// <summary>Сколько операция с услугой или лимитом не вызывается автоматически после ответа HH «нет услуги» / «лимит исчерпан».</summary>
    public static readonly TimeSpan SpendStopPause = TimeSpan.FromHours(24);
}

/// <summary>Запрос к HH заблокирован Quota Guard до отправки (в HH ничего не ушло).</summary>
public sealed class HhBlockedException(string operation, string reason) : Exception(reason)
{
    public string Operation { get; } = operation;
}

/// <summary>
/// Кто вызывает HH: auto — синхронизация по расписанию, manual — действие HR (actorId). Задаётся на время вызова (AsyncLocal), Quota Guard
/// пишет его в журнал и проверяет по каталогу.
/// </summary>
public static class HhCallScope
{
    private static readonly AsyncLocal<(bool Manual, Guid? ActorId)?> Current = new();

    public static bool Manual => Current.Value?.Manual ?? false;

    public static Guid? ActorId => Current.Value?.ActorId;

    public static IDisposable Begin(bool manual, Guid? actorId)
    {
        var previous = Current.Value;
        Current.Value = (manual, actorId);
        return new Restore(() => Current.Value = previous);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
