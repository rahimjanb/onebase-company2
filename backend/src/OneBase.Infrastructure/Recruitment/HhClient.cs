using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using OneBase.Application.Recruitment.Hh;

namespace OneBase.Infrastructure.Recruitment;

/// <summary>
/// Клиент официального API HeadHunter (https://api.hh.ru/, сайт — host=hh.uz). Каждый запрос — с HH-User-Agent «OneBase/1.0 (почта)»
/// (обязателен по спецификации). Адреса резюме и действий берутся из ответов HH и принимаются только с хоста api.hh.ru. В копии для проверки
/// HttpClient закрыт обработчиком изоляции.
/// </summary>
internal sealed class HhClient(HttpClient http) : IHhApi
{
    public const string ApiHost = "api.hh.ru";
    public const string Site = "hh.uz";
    private static readonly Uri Api = new($"https://{ApiHost}/");

    public string AuthorizeUrl(string clientId, string redirectUri, string state) =>
        $"https://hh.ru/oauth/authorize?response_type=code&client_id={Uri.EscapeDataString(clientId)}&state={Uri.EscapeDataString(state)}"
        + $"&redirect_uri={Uri.EscapeDataString(redirectUri)}";

    public Task<HhTokens> ExchangeCodeAsync(HhApp app, string code, CancellationToken ct) =>
        TokenAsync(app, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = app.ClientId,
            ["client_secret"] = app.ClientSecret,
            ["redirect_uri"] = app.RedirectUri,
            ["code"] = code,
        }, ct);

    public Task<HhTokens> RefreshAsync(HhApp app, string refreshToken, CancellationToken ct) =>
        TokenAsync(app, new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken }, ct);

    private async Task<HhTokens> TokenAsync(HhApp app, Dictionary<string, string> form, CancellationToken ct)
    {
        using var request = Request(app, HttpMethod.Post, new Uri(Api, $"token?host={Site}"), null);
        request.Content = new FormUrlEncodedContent(form);
        using var doc = await SendAsync(request, ct);
        var root = doc.RootElement;
        var expires = root.TryGetProperty("expires_in", out var e) && e.TryGetInt64(out var seconds) ? seconds : 1209600;
        return new HhTokens(Str(root, "access_token") ?? throw new HhApiException("HH не вернул access_token.", 200),
            Str(root, "refresh_token") ?? string.Empty, DateTimeOffset.UtcNow.AddSeconds(expires));
    }

    public async Task<HhMe> MeAsync(HhApp app, string token, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url("me"), token), ct);
        var employer = doc.RootElement.TryGetProperty("employer", out var e) && e.ValueKind == JsonValueKind.Object ? e : default;
        var manager = doc.RootElement.TryGetProperty("manager", out var m) && m.ValueKind == JsonValueKind.Object ? Str(m, "id") : null;
        return employer.ValueKind == JsonValueKind.Object ? new HhMe(Str(employer, "id"), Str(employer, "name"), manager) : new HhMe(null, null, manager);
    }

    public async Task<HhPage<HhVacancyRef>> ActiveVacanciesAsync(HhApp app, string token, string employerId, int page, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get,
            Url($"employers/{Uri.EscapeDataString(employerId)}/vacancies/active", $"page={page}&per_page=50&all_accessible=true"), token), ct);
        return Page(doc.RootElement, item => new HhVacancyRef(Str(item, "id") ?? string.Empty, Str(item, "name") ?? "—",
            item.TryGetProperty("area", out var area) && area.ValueKind == JsonValueKind.Object ? Str(area, "name") : null));
    }

    public async Task<HhPage<HhEmployerVacancy>> EmployerVacanciesAsync(HhApp app, string token, string employerId, string list, int page, string? managerId,
        bool allAccessible, CancellationToken ct)
    {
        if (list is not (HhVacancyLists.Active or HhVacancyLists.Archived or HhVacancyLists.Hidden))
        {
            throw new ArgumentOutOfRangeException(nameof(list), list, "Список вакансий HH: active, archived или hidden.");
        }

        // all_accessible есть только у опубликованных и не сочетается с manager_id (спецификация); архив и удалённые — по одному менеджеру.
        var query = $"page={page}&per_page={(list == HhVacancyLists.Active ? 50 : 100)}"
                    + (allAccessible && list == HhVacancyLists.Active ? "&all_accessible=true"
                        : managerId is { Length: > 0 } m ? $"&manager_id={Uri.EscapeDataString(m)}" : string.Empty);
        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url($"employers/{Uri.EscapeDataString(employerId)}/vacancies/{list}", query), token), ct);
        return Page(doc.RootElement, item =>
        {
            var (from, to, currency) = Salary(item);
            return new HhEmployerVacancy(Str(item, "id") ?? string.Empty, Str(item, "name") ?? "—", Str(Obj(item, "area"), "name"), from, to, currency,
                Date(Str(item, "created_at")), Date(Str(item, "archived_at")), Bool(item, "closed_for_applicants"),
                list != HhVacancyLists.Active || Bool(item, "archived"));
        });
    }

    public async Task<HhPage<HhManager>> ManagersAsync(HhApp app, string token, string employerId, int page, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url($"employers/{Uri.EscapeDataString(employerId)}/managers", $"page={page}&per_page=200"), token), ct);
        return Page(doc.RootElement, item => new HhManager(Str(item, "id") ?? string.Empty, Str(item, "full_name") ?? Str(item, "name"),
            item.TryGetProperty("vacancies_count", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetDecimal(out var n) ? (int)n : null));
    }

    public async Task<HhVacancyDetail> VacancyAsync(HhApp app, string token, string vacancyId, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url($"vacancies/{Uri.EscapeDataString(vacancyId)}"), token), ct);
        var v = doc.RootElement;
        var (from, to, currency) = Salary(v);
        var employment = Str(Obj(v, "employment_form"), "id") ?? Str(Obj(v, "employment"), "id");
        var schedule = Array(v, "work_format").Select(x => Str(x, "id")).OfType<string>().FirstOrDefault() ?? Str(Obj(v, "schedule"), "id");
        return new HhVacancyDetail(Str(v, "id") ?? vacancyId, Str(v, "name") ?? "—", Str(Obj(v, "area"), "name"), from, to, currency,
            Str(v, "description") is { } html ? HhVacancyRules.TextFromHtml(html) : null, Names(v, "key_skills"), employment, schedule, Bool(v, "archived"),
            Bool(v, "closed_for_applicants"), Date(Str(v, "created_at")));
    }

    public async Task ArchiveVacancyAsync(HhApp app, string token, string employerId, string vacancyId, CancellationToken ct)
    {
        using var request = Request(app, HttpMethod.Put,
            Url($"employers/{Uri.EscapeDataString(employerId)}/vacancies/archived/{Uri.EscapeDataString(vacancyId)}"), token);
        using var _ = await SendAsync(request, ct);
    }

    /// <summary>Зарплата вакансии: salary_range (новое поле), иначе salary.</summary>
    private static (decimal? From, decimal? To, string? Currency) Salary(JsonElement v)
    {
        var s = Obj(v, "salary_range");
        if (s.ValueKind != JsonValueKind.Object)
        {
            s = Obj(v, "salary");
        }

        return s.ValueKind != JsonValueKind.Object ? (null, null, null) : (Dec(s, "from"), Dec(s, "to"), Str(s, "currency"));
    }

    private static decimal? Dec(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d : null;

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public async Task<HhPage<HhNegotiationItem>> ResponsesAsync(HhApp app, string token, string vacancyId, int page, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url("negotiations/response", $"vacancy_id={Uri.EscapeDataString(vacancyId)}&page={page}&per_page=50"), token), ct);
        return Page(doc.RootElement, item =>
        {
            var resume = item.TryGetProperty("resume", out var r) && r.ValueKind == JsonValueKind.Object ? r : default;
            var actions = new List<HhAction>();
            if (item.TryGetProperty("actions", out var a) && a.ValueKind == JsonValueKind.Array)
            {
                foreach (var action in a.EnumerateArray())
                {
                    if (Str(action, "id") is { } id && Str(action, "url") is { } url && Str(action, "method") is { } method && Trusted(url))
                    {
                        actions.Add(new HhAction(id, Str(action, "name") ?? id, method.ToUpperInvariant(), url));
                    }
                }
            }

            var has = resume.ValueKind == JsonValueKind.Object;
            string? salary = null;
            if (has && resume.TryGetProperty("salary", out var sal) && sal.ValueKind == JsonValueKind.Object && Str(sal, "amount") is { } amount)
            {
                salary = $"{amount} {Str(sal, "currency")}".Trim();
            }

            int? months = has && resume.TryGetProperty("total_experience", out var total) && total.ValueKind == JsonValueKind.Object && Int(total, "months") is > 0 and var m
                ? m
                : null;
            var site = has ? Str(resume, "alternate_url") : null;
            return new HhNegotiationItem(Str(item, "id") ?? string.Empty,
                item.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.Object ? Str(s, "id") : null,
                Date(Str(item, "updated_at")),
                has ? Str(resume, "id") ?? string.Empty : string.Empty,
                has ? Str(resume, "url") : null,
                has ? Str(resume, "first_name") : null,
                has ? Str(resume, "last_name") : null,
                has ? Str(resume, "middle_name") : null,
                has ? Str(resume, "title") : null,
                actions,
                has && resume.TryGetProperty("area", out var area) && area.ValueKind == JsonValueKind.Object ? Str(area, "name") : null,
                salary,
                months,
                HhLinks.IsSite(site) ? site : null);
        });
    }

    public async Task<HhResume> ResumeAsync(HhApp app, string token, string resumeUrl, CancellationToken ct)
    {
        var uri = new Uri(resumeUrl);
        if (!Trusted(resumeUrl))
        {
            throw new HhApiException("Адрес резюме не с api.hh.ru — не запрашиваем.", 0);
        }

        var query = string.IsNullOrEmpty(uri.Query) ? $"?host={Site}" : $"{uri.Query}&host={Site}";
        using var doc = await SendAsync(Request(app, HttpMethod.Get, new Uri($"{uri.GetLeftPart(UriPartial.Path)}{query}"), token), ct);
        var root = doc.RootElement;
        var contacts = new List<HhContactItem>();
        if (root.TryGetProperty("contact", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in list.EnumerateArray())
            {
                var kind = Str(c, "kind") ?? (c.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Object ? Str(t, "id") : null) ?? "other";
                var value = Str(c, "contact_value");
                if (value is null && c.TryGetProperty("value", out var v))
                {
                    value = v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Object ? Str(v, "formatted") ?? Str(v, "number") : null;
                }

                contacts.Add(new HhContactItem(kind, value, c.TryGetProperty("verified", out var ver) && ver.ValueKind == JsonValueKind.True));
            }
        }

        return new HhResume(Str(root, "id") ?? string.Empty, Str(root, "first_name"), Str(root, "last_name"), Str(root, "middle_name"), Str(root, "title"),
            root.TryGetProperty("area", out var area) && area.ValueKind == JsonValueKind.Object ? Str(area, "name") : null, contacts, ResumeText(root));
    }

    public async Task ExecuteActionAsync(HhApp app, string token, HhAction action, string? message, CancellationToken ct)
    {
        if (!Trusted(action.Url))
        {
            throw new HhApiException("Адрес действия не с api.hh.ru — не выполняем.", 0);
        }

        var uri = new Uri(action.Url);
        var url = new Uri($"{uri.GetLeftPart(UriPartial.Path)}{(string.IsNullOrEmpty(uri.Query) ? "?" : uri.Query + "&")}host={Site}");
        using var request = Request(app, new HttpMethod(action.Method), url, token);
        request.Content = new FormUrlEncodedContent(string.IsNullOrWhiteSpace(message) ? [] : new Dictionary<string, string> { ["message"] = message });
        using var _ = await SendAsync(request, ct);
    }

    // ---------- Поиск по базе резюме и резюме найденных ----------

    /// <summary>Глубина выдачи поиска по спецификации: не больше 2000 резюме (page × per_page).</summary>
    public const int SearchDepth = 2000;

    public async Task<HhPage<HhResumeData>> SearchResumesAsync(HhApp app, string token, HhResumeQuery query, int page, int perPage, CancellationToken ct)
    {
        perPage = Math.Clamp(perPage, 1, 100);
        if (page < 0 || (page + 1) * perPage > SearchDepth)
        {
            return new HhPage<HhResumeData>([], page, page, 0); // глубже 2000 HH ответит ошибкой — не спрашиваем
        }

        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url("resumes", SearchQuery(query, page, perPage)), token), ct);
        var root = doc.RootElement;
        var result = Page(root, item => Resume(item, false));
        return result with { Found = Int(root, "found") };
    }

    /// <summary>Строка запроса GET /resumes — только параметры спецификации; возраст и пол не передаются.</summary>
    internal static string SearchQuery(HhResumeQuery q, int page, int perPage)
    {
        var parts = new List<string>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                parts.Add($"{key}={Uri.EscapeDataString(value.Trim())}");
            }
        }

        foreach (var t in q.Texts.Where(t => !string.IsNullOrWhiteSpace(t.Text)))
        {
            Add("text", t.Text);
            Add("text.logic", t.Logic);
            Add("text.field", t.Field);
            Add("text.period", t.Period);
        }

        foreach (var area in q.Areas ?? [])
        {
            Add("area", area);
        }

        if (q.Areas is { Count: > 0 })
        {
            Add("relocation", q.Relocation);
        }

        foreach (var x in q.Experience ?? [])
        {
            Add("experience", x);
        }

        if (q.SalaryFrom is > 0 || q.SalaryTo is > 0)
        {
            Add("salary_from", q.SalaryFrom?.ToString(CultureInfo.InvariantCulture));
            Add("salary_to", q.SalaryTo?.ToString(CultureInfo.InvariantCulture));
            Add("currency", q.Currency);
        }

        foreach (var role in q.ProfessionalRoles ?? [])
        {
            Add("professional_role", role);
        }

        foreach (var status in q.JobSearchStatuses ?? [])
        {
            Add("job_search_status", status);
        }

        // Статус поиска работы в выдаче приходит только с этим параметром (спецификация GET /resumes).
        Add("with_job_search_status", "true");
        Add("vacancy_id", q.HhVacancyId);
        Add("order_by", q.OrderBy);
        Add("date_from", q.DateFrom?.ToOffset(TimeSpan.FromHours(5)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture).Remove(22, 1));
        Add("page", page.ToString(CultureInfo.InvariantCulture));
        Add("per_page", perPage.ToString(CultureInfo.InvariantCulture));
        return string.Join('&', parts);
    }

    public async Task<HhResumeData> ResumeDetailAsync(HhApp app, string token, string resumeIdOrUrl, CancellationToken ct)
    {
        Uri uri;
        if (Uri.TryCreate(resumeIdOrUrl, UriKind.Absolute, out var given))
        {
            if (!Trusted(resumeIdOrUrl) || !given.AbsolutePath.StartsWith("/resumes/", StringComparison.Ordinal))
            {
                throw new HhApiException("Адрес резюме не с api.hh.ru — не запрашиваем.", 0);
            }

            if (HasContactParam(given))
            {
                throw new HhApiException("Это ссылка со списанием контакта (with_contact) — для просмотра резюме не используется.", 0);
            }

            var query = string.IsNullOrEmpty(given.Query) ? string.Empty : given.Query[1..] + "&";
            if (!query.Contains("with_job_search_status=", StringComparison.Ordinal))
            {
                query += "with_job_search_status=true&";
            }

            uri = new Uri($"{given.GetLeftPart(UriPartial.Path)}?{query}host={Site}");
        }
        else
        {
            uri = Url($"resumes/{Uri.EscapeDataString(resumeIdOrUrl)}", "with_job_search_status=true");
        }

        using var doc = await SendAsync(Request(app, HttpMethod.Get, uri, token), ct);
        return Resume(doc.RootElement, true);
    }

    public async Task<HhResumeData> ResumeWithContactsAsync(HhApp app, string token, string getWithContactUrl, CancellationToken ct)
    {
        if (!Trusted(getWithContactUrl) || !Uri.TryCreate(getWithContactUrl, UriKind.Absolute, out var u) || !u.AbsolutePath.StartsWith("/resumes/", StringComparison.Ordinal)
            || !HasContactParam(u))
        {
            throw new HhApiException("Открыть контакты можно только по ссылке get_with_contact из ответа HH.", 0);
        }

        using var doc = await SendAsync(Request(app, HttpMethod.Get, new Uri($"{u.GetLeftPart(UriPartial.Path)}{u.Query}&host={Site}"), token), ct);
        return Resume(doc.RootElement, true);
    }

    private static bool HasContactParam(Uri u) => u.Query.Contains("with_contact=", StringComparison.OrdinalIgnoreCase);

    // ---------- Доступ, услуги, лимиты ----------

    public async Task<IReadOnlyList<HhMethodAccess>> MethodAccessAsync(HhApp app, string token, string employerId, string managerId, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get,
            Url($"employers/{Uri.EscapeDataString(employerId)}/managers/{Uri.EscapeDataString(managerId)}/method_access"), token), ct);
        return Items(doc.RootElement).Select(i => new HhMethodAccess(Str(i, "id") ?? "?", Str(i, "description") ?? string.Empty,
            i.TryGetProperty("access", out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("has_access", out var h) && h.ValueKind == JsonValueKind.True)).ToList();
    }

    public async Task<IReadOnlyList<HhPayableService>> PayableServicesAsync(HhApp app, string token, string employerId, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url($"employers/{Uri.EscapeDataString(employerId)}/services/payable_api_actions/active"), token), ct);
        return Items(doc.RootElement).Select(i =>
        {
            var type = Obj(i, "service_type");
            var balance = Obj(i, "balance");
            return new HhPayableService(Str(i, "id") ?? "?", Str(type, "id") ?? "?", Str(type, "name"), IntOrNull(balance, "actual"), IntOrNull(balance, "initial"),
                Date(Str(i, "activated_at")), Date(Str(i, "expires_at")));
        }).ToList();
    }

    public async Task<HhManagerLimits> ManagerLimitsAsync(HhApp app, string token, string employerId, string managerId, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get,
            Url($"employers/{Uri.EscapeDataString(employerId)}/managers/{Uri.EscapeDataString(managerId)}/limits/resume"), token), ct);
        var r = doc.RootElement;
        JsonElement limits = Obj(r, "limits"), spend = Obj(r, "spend"), left = Obj(r, "left");
        return new HhManagerLimits(IntOrNull(limits, "resume_view"), IntOrNull(limits, "resume_view_from_api"), IntOrNull(spend, "resume_view"),
            IntOrNull(spend, "resume_view_from_api"), IntOrNull(left, "resume_view"), IntOrNull(left, "resume_view_from_api"));
    }

    // ---------- Справочник регионов ----------

    public async Task<IReadOnlyList<HhArea>> CountriesAsync(HhApp app, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url("areas/countries"), null), ct);
        return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().Select(Area).ToList() : [];
    }

    public async Task<HhArea> AreaAsync(HhApp app, string areaId, CancellationToken ct)
    {
        using var doc = await SendAsync(Request(app, HttpMethod.Get, Url($"areas/{Uri.EscapeDataString(areaId)}"), null), ct);
        return Area(doc.RootElement);
    }

    private static HhArea Area(JsonElement e) => new(Str(e, "id") ?? string.Empty, Str(e, "name") ?? string.Empty, Array(e, "areas").Select(Area).ToList());

    // ---------- Разбор резюме ----------

    /// <summary>Поля, которые OneBase не берёт вовсе (защищённые признаки), и ссылки/контакты — в RawJson их нет (контакты — отдельным полем).</summary>
    private static readonly HashSet<string> Dropped =
    [
        "age", "birth_date", "gender", "photo", "portfolio", "citizenship", "work_ticket", "metro",
        "actions", "download", "contact", "site", "first_name", "last_name", "middle_name", "favorited", "paid_services", "negotiations_history",
        "complaint_status", "marked", "viewed",
    ];

    internal static HhResumeData Resume(JsonElement r, bool full)
    {
        var id = Str(r, "id") ?? string.Empty;
        var salary = Obj(r, "salary");
        var education = Obj(r, "education");
        var actions = Obj(r, "actions");
        var site = Str(r, "alternate_url");
        var apiUrl = Str(r, "url");
        if (apiUrl is null || !Trusted(apiUrl) || HasContactParam(new Uri(apiUrl)))
        {
            apiUrl = id.Length > 0 ? $"https://{ApiHost}/resumes/{Uri.EscapeDataString(id)}" : null;
        }

        var relocation = Obj(r, "relocation");
        var contacts = new List<HhContactItem>();
        foreach (var c in Array(r, "contact"))
        {
            var kind = Str(c, "kind") ?? Str(Obj(c, "type"), "id") ?? "other";
            var value = Str(c, "contact_value");
            if (value is null && c.TryGetProperty("value", out var v))
            {
                value = v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Object ? Str(v, "formatted") ?? Str(v, "number") : null;
            }

            if (value is not null)
            {
                contacts.Add(new HhContactItem(kind, value, c.TryGetProperty("verified", out var ver) && ver.ValueKind == JsonValueKind.True));
            }
        }

        var getWithContact = Str(Obj(actions, "get_with_contact"), "url");
        var pdfWithContact = Str(Obj(Obj(actions, "download_with_contact"), "pdf"), "url");
        var pdf = Str(Obj(Obj(actions, "download"), "pdf"), "url") ?? Str(Obj(Obj(r, "download"), "pdf"), "url");
        return new HhResumeData(
            id,
            full,
            Str(r, "title"),
            Str(Obj(r, "area"), "name"),
            IntOrNull(salary, "amount"),
            Str(salary, "currency"),
            IntOrNull(Obj(r, "total_experience"), "months") is > 0 and var months ? months : null,
            Array(r, "experience").Select(x => new HhJob(Str(x, "company"), Str(x, "position"), Str(x, "start"), Str(x, "end"), Str(x, "description"),
                Str(Obj(x, "industry"), "name") ?? Names(x, "industries").FirstOrDefault(), Str(Obj(x, "area"), "name"))).ToList(),
            Str(Obj(education, "level"), "name"),
            new[] { "primary", "additional", "attestation", "elementary" }.SelectMany(kind => Array(education, kind).Select(x => new HhEducation(kind, Str(x, "name"),
                Str(x, "organization"), Str(x, "result"), IntOrNull(x, "year")))).ToList(),
            Strings(r, "skill_set"),
            Str(r, "skills"),
            Array(r, "language").Select(x => string.Join(" — ", new[] { Str(x, "name"), Str(Obj(x, "level"), "name") }.Where(s => s is not null))).Where(s => s.Length > 0).ToList(),
            Names(r, "employments") is { Count: > 0 } employments ? employments : Str(Obj(r, "employment"), "name") is { } e1 ? [e1] : [],
            Names(r, "schedules") is { Count: > 0 } schedules ? schedules : Str(Obj(r, "schedule"), "name") is { } s1 ? [s1] : [],
            Names(r, "work_formats"),
            Str(Obj(relocation, "type"), "name"),
            Names(relocation, "area"),
            Str(Obj(r, "business_trip_readiness"), "name"),
            Names(r, "professional_roles"),
            Array(r, "driver_license_types").Select(x => Str(x, "id")).OfType<string>().ToList(),
            Array(r, "certificate").Select(x => Str(x, "title")).OfType<string>().ToList(),
            Date(Str(r, "created_at")),
            Date(Str(r, "updated_at")),
            HhLinks.IsSite(site) ? site : id.Length > 0 ? HhLinks.Resume(id) : null,
            apiUrl,
            Str(Obj(r, "owner"), "id"),
            r.TryGetProperty("can_view_full_info", out var cv) && cv.ValueKind == JsonValueKind.True,
            Str(r, "contact_view_status") ?? Str(Obj(r, "contact_view_status"), "id"),
            Array(r, "hidden_fields").Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : Str(x, "id")).OfType<string>().ToList(),
            Str(r, "first_name"),
            Str(r, "last_name"),
            Str(r, "middle_name"),
            contacts,
            Array(r, "site").Select(x => Str(x, "url") is { } url ? $"{Str(Obj(x, "type"), "name") ?? "сайт"}: {url}" : null).OfType<string>().ToList(),
            new HhContactLinks(getWithContact is not null && Trusted(getWithContact) ? getWithContact : null,
                pdfWithContact is not null && Trusted(pdfWithContact) ? pdfWithContact : null),
            pdf is not null && Trusted(pdf) && !HasContactParam(new Uri(pdf)) ? pdf : null,
            Clean(r),
            Str(Obj(r, "job_search_status"), "id"),
            Str(Obj(r, "job_search_status"), "name"),
            Date(Str(Obj(r, "job_search_status"), "last_change_time")));
    }

    /// <summary>Ответ HH без защищённых признаков, контактов и ссылок со списанием — для раздела «Ответ API HH» в карточке кандидата.</summary>
    internal static string Clean(JsonElement r)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            foreach (var p in r.EnumerateObject().Where(p => !Dropped.Contains(p.Name)))
            {
                if (p.Name == "recommendation" && p.Value.ValueKind == JsonValueKind.Array)
                {
                    // рекомендатели — третьи лица: их контакты не храним
                    w.WriteStartArray(p.Name);
                    foreach (var x in p.Value.EnumerateArray())
                    {
                        w.WriteStartObject();
                        foreach (var f in x.EnumerateObject().Where(f => f.Name != "contact"))
                        {
                            f.WriteTo(w);
                        }

                        w.WriteEndObject();
                    }

                    w.WriteEndArray();
                    continue;
                }

                p.WriteTo(w);
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static JsonElement Obj(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    private static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static IEnumerable<JsonElement> Items(JsonElement root) => Array(root, "items");

    private static List<string> Names(JsonElement e, string name) => Array(e, name).Select(x => Str(x, "name")).OfType<string>().ToList();

    private static List<string> Strings(JsonElement e, string name) =>
        Array(e, name).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => x.Length > 0).ToList();

    private static int? IntOrNull(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    // ---------- Общее ----------

    private static bool Trusted(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == ApiHost;

    private static Uri Url(string path, string? query = null) => new(Api, $"{path}?{(query is null ? string.Empty : query + "&")}host={Site}");

    private static HttpRequestMessage Request(HhApp app, HttpMethod method, Uri uri, string? token)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation("HH-User-Agent", $"OneBase/1.0 ({app.ContactEmail})");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var _ = request;
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode)
        {
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        }

        string? type = null, value = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
            {
                type = Str(errors[0], "type");
                value = Str(errors[0], "value");
            }
            else
            {
                type = Str(doc.RootElement, "error");
                value = Str(doc.RootElement, "error_description");
            }
        }
        catch (JsonException)
        {
            // не JSON
        }

        var status = (int)response.StatusCode;
        var retry = response.Headers.RetryAfter is { } ra ? ra.Delta ?? (ra.Date is { } at ? at - DateTimeOffset.UtcNow : null) : null;
        throw new HhApiException(Explain(status, type, value), status, type, value, retry);
    }

    private static string Explain(int status, string? type, string? value) => (type, value) switch
    {
        ("api_access_payment", _) => "HH: нужен платный доступ работодателя к откликам и резюме (api_access_payment).",
        ("resumes", "view_limit_exceeded") => "HH: исчерпан суточный лимит просмотров резюме.",
        ("resumes", "quota_exceeded") => "HH: у менеджера исчерпана квота просмотра резюме.",
        ("resumes", "no_available_service") => "HH: не хватает услуг для просмотра резюме.",
        ("resumes", "cant_view_contacts") => "HH: нет права смотреть контакты в резюме.",
        ("resumes", "daily_resume_search_limit_exceeded") => "HH: исчерпан дневной лимит поиска резюме через API (на сайте поиск доступен).",
        ("resumes", "daily_resume_search_limit_without_services_exceeded") => "HH: исчерпан дневной лимит поиска резюме без купленного доступа к базе.",
        (_, "action_must_be_payed") => "HH: метод платный — нет оплаченного доступа (api_access_payment).",
        ("oauth", "token_expired") => "HH: срок токена истёк — обновляем.",
        ("oauth", "token_revoked") => "HH: доступ отозван — подключите HH заново.",
        ("oauth", _) => $"HH: ошибка авторизации ({value}) — подключите HH заново.",
        ("bad_user_agent", _) => "HH: не принят заголовок HH-User-Agent — укажите почту разработчика в настройках HH.",
        ("invalid_grant", _) or ("invalid_request", _) => $"HH: вход не выполнен ({value}).",
        ("captcha_required", _) => "HH просит пройти капчу — откройте HH в браузере под этим аккаунтом.",
        _ when status == 429 => "HH: слишком много запросов — повторим позже.",
        _ when status >= 500 => "HH временно недоступен — повторим позже.",
        _ => $"HH ответил ошибкой {status}{(type is null ? string.Empty : $" ({type}{(value is null ? string.Empty : $": {value}")})")}.",
    };

    private static HhPage<T> Page<T>(JsonElement root, Func<JsonElement, T> map)
    {
        var items = new List<T>();
        if (root.TryGetProperty("items", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            items.AddRange(list.EnumerateArray().Select(map));
        }

        return new HhPage<T>(items, Int(root, "page"), Math.Max(1, Int(root, "pages")));
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : 0;

    private static DateTimeOffset? Date(string? s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d.ToUniversalTime() : null; // HH присылает +0500, в базе — UTC

    /// <summary>Текст резюме для поиска и оценки: должность, опыт (компания, должность, период, описание), навыки, образование, языки.</summary>
    private static string ResumeText(JsonElement r)
    {
        var sb = new StringBuilder();
        if (Str(r, "title") is { } title)
        {
            sb.AppendLine($"Должность: {title}");
        }

        if (r.TryGetProperty("salary", out var salary) && salary.ValueKind == JsonValueKind.Object && Str(salary, "amount") is { } amount)
        {
            sb.AppendLine($"Желаемая зарплата: {amount} {Str(salary, "currency")}");
        }

        if (r.TryGetProperty("total_experience", out var total) && total.ValueKind == JsonValueKind.Object && Int(total, "months") is > 0 and var months)
        {
            sb.AppendLine($"Общий опыт: {months / 12} г. {months % 12} мес.");
        }

        if (r.TryGetProperty("experience", out var experience) && experience.ValueKind == JsonValueKind.Array)
        {
            sb.AppendLine("Опыт работы:");
            foreach (var x in experience.EnumerateArray())
            {
                sb.AppendLine($"- {Str(x, "position")} — {Str(x, "company")} ({Str(x, "start")} – {Str(x, "end") ?? "по настоящее время"})");
                if (Str(x, "description") is { } d)
                {
                    sb.AppendLine($"  {d}");
                }
            }
        }

        if (r.TryGetProperty("skill_set", out var skills) && skills.ValueKind == JsonValueKind.Array && skills.GetArrayLength() > 0)
        {
            sb.AppendLine($"Навыки: {string.Join(", ", skills.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()))}");
        }

        if (Str(r, "skills") is { } about)
        {
            sb.AppendLine($"О себе: {about}");
        }

        if (r.TryGetProperty("education", out var education) && education.ValueKind == JsonValueKind.Object
            && education.TryGetProperty("primary", out var primary) && primary.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in primary.EnumerateArray())
            {
                sb.AppendLine($"Образование: {Str(x, "name")} {Str(x, "result")} {Str(x, "year")}".TrimEnd());
            }
        }

        return sb.ToString().Trim();
    }
}
