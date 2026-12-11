using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OneBase.Application.Recruitment.Hh;

/// <summary>
/// Доказательство вывода (MatchingEvidence): откуда он — vacancy (текст вакансии), company (профиль компании в настройках), position (должность в
/// резюме), hh_industry (отрасль компании по данным HH), description (обязанности), skills, about, dates (даты мест работы), ai (вывод модели с
/// найденной в резюме цитатой); Text — цитата или факт; Verified — цитата найдена в резюме (или это структурное поле HH).
/// </summary>
public sealed record MatchingEvidence(string Source, string Text, bool Verified = true);

/// <summary>Найденный признак (товар, канал) с доказательствами.</summary>
public sealed record ProfileTag(string Code, string Label, IReadOnlyList<MatchingEvidence> Evidence);

/// <summary>Профиль компании (настройки поиска HH): что компания продаёт, по каким каналам и как — подставляется в вакансию продаж, где этого не написано.</summary>
public sealed record CompanyProfile(IReadOnlyList<string> Products, IReadOnlyList<string> Channels, string? Model)
{
    public static readonly CompanyProfile Empty = new([], [], null);

    public bool IsEmpty => Products.Count == 0 && Channels.Count == 0 && Model is null;
}

/// <summary>
/// VacancyCompetencyProfile — что нужно уметь на этой должности: роль, отрасль и категории товаров, целевая аудитория, тип и каналы продаж, модель
/// работы, география, обязанности, обязательные навыки, желательный опыт, нужно ли управление, сколько опыта, технические знания, критические
/// требования; веса семи критериев — под роль. Origin: rules (по тексту вакансии), ai (модель по тексту вакансии), hr (правка HR). Evidence —
/// откуда взяты товары и каналы (вакансия или профиль компании). RulesVersion — версия правил, которыми составлен (устарел профиль по правилам —
/// составляется заново, бесплатно).
/// </summary>
public sealed record VacancyCompetencyProfile(
    string Role,
    string Title,
    string? Department,
    IReadOnlyList<string> Products,
    IReadOnlyList<string> Channels,
    string? Model,
    string? SalesType,
    string? Audience,
    string? Geography,
    IReadOnlyList<string> Duties,
    IReadOnlyList<string> MustSkills,
    IReadOnlyList<string> SkillTerms,
    IReadOnlyList<string> PreferredExperience,
    bool ManagementRequired,
    int RequiredMonths,
    IReadOnlyList<string> Technical,
    IReadOnlyList<string> Critical,
    string Origin,
    IReadOnlyDictionary<string, int> Weights,
    IReadOnlyList<MatchingEvidence> Evidence,
    int RulesVersion = 0)
{
    /// <summary>Отрасль вакансии одной строкой: сектор товаров («Продукты питания (FMCG)») или null.</summary>
    public string? IndustryLabel => Products.Count == 0 ? null : string.Join(", ", Products.Take(3).Select(IndustryTaxonomy.Label));
}

/// <summary>Место работы кандидата глазами движка: роль, товары, каналы, модель, обязанности, размер команды, результаты, давность и длительность.</summary>
public sealed record CandidateJobProfile(
    int Index,
    string? Company,
    string? Position,
    string? Start,
    string? End,
    int? Months,
    string Role,
    IReadOnlyList<ProfileTag> Products,
    IReadOnlyList<ProfileTag> Channels,
    string? Model,
    IReadOnlyList<string> Duties,
    int? TeamSize,
    IReadOnlyList<MatchingEvidence> Management,
    IReadOnlyList<MatchingEvidence> Results,
    string? HhIndustry,
    string? Area,
    bool Recent,
    bool HasDescription);

/// <summary>
/// CandidateIndustryProfile — отраслевой профиль кандидата по резюме: места работы, последняя отрасль, товары, каналы, модели, тип продаж, стаж
/// управления и размер команды, найденные навыки и результаты. Full — по полному резюме (с обязанностями); Unknown — чего не удалось установить
/// (products, channels, duties, skills, management, results): «неизвестно», а не «нет».
/// </summary>
public sealed record CandidateIndustryProfile(
    IReadOnlyList<CandidateJobProfile> Jobs,
    string? LastIndustry,
    IReadOnlyList<string> Products,
    IReadOnlyList<string> Channels,
    IReadOnlyList<string> Models,
    string? SalesType,
    int ManagementMonths,
    int? MaxTeamSize,
    IReadOnlyList<string> Skills,
    IReadOnlyList<MatchingEvidence> SkillEvidence,
    IReadOnlyList<MatchingEvidence> Results,
    bool Full,
    IReadOnlyList<string> Unknown);

/// <summary>AI-профиль вакансии (по тексту вакансии OneBase): коды — только из справочников <see cref="IndustryTaxonomy"/>, остальное — текст.</summary>
public sealed record HhVacancyProfileDraft(
    string? Role,
    IReadOnlyList<string> Products,
    IReadOnlyList<string> Channels,
    string? Model,
    string? SalesType,
    string? Audience,
    string? Geography,
    IReadOnlyList<string> Duties,
    IReadOnlyList<string> Skills,
    IReadOnlyList<string> PreferredExperience,
    bool? ManagementRequired,
    int? RequiredMonths,
    IReadOnlyList<string> Technical,
    IReadOnlyList<string> Critical);

/// <summary>AI о месте работы [J{Job}]: товары, каналы, модель, роль, размер команды, результаты и дословные цитаты (без цитаты сервер вывод не берёт).</summary>
public sealed record HhJobProfileDraft(int Job, IReadOnlyList<string> Products, IReadOnlyList<string> Channels, string? Model, string? Role, int? TeamSize,
    IReadOnlyList<string> Results, IReadOnlyList<string> Quotes);

/// <summary>Правка профиля вакансии HR (null — не менять).</summary>
public sealed record VacancyProfileInput(string? Role = null, IReadOnlyList<string>? Products = null, IReadOnlyList<string>? Channels = null, string? Model = null,
    bool? ManagementRequired = null, int? RequiredMonths = null, IReadOnlyList<string>? Duties = null, IReadOnlyList<string>? MustSkills = null,
    IReadOnlyList<string>? Critical = null);

/// <summary>Построение профилей по правилам (без AI): VacancyCompetencyProfile по тексту вакансии и CandidateIndustryProfile по резюме HH.</summary>
public static partial class CompetencyProfiles
{
    public const string FromRules = "rules";
    public const string FromAi = "ai";
    public const string FromHr = "hr";

    /// <summary>По правилам, AI уже пробовали для этой версии описания (не дал профиль или ошибся) — без повторных платных вызовов.</summary>
    public const string FromAuto = "auto";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Опыт по умолчанию для роли, месяцев (если в вакансии срок не указан).</summary>
    public static int DefaultMonths(string role) => role switch
    {
        IndustryTaxonomy.SalesAgent or IndustryTaxonomy.Merchandiser or IndustryTaxonomy.RetailSeller => 6,
        IndustryTaxonomy.SalesSupervisor or IndustryTaxonomy.Accountant or IndustryTaxonomy.SysAdmin => 24,
        IndustryTaxonomy.SalesHead => 36,
        _ => 12,
    };

    // ---------- Вакансия ----------

    /// <summary>
    /// Профиль вакансии по тексту: роль — по названию (иначе по описанию), товары, каналы, модель, обязанности, навыки — по словарю; срок опыта —
    /// «опыт от N лет» в тексте или по роли; управление — у супервайзера и руководителя или если в обязанностях есть управление командой. У вакансии
    /// продаж без товаров и каналов в тексте — из профиля компании (с пометкой источника).
    /// </summary>
    public static VacancyCompetencyProfile Vacancy(HhVacancyBrief v, CompanyProfile? company = null)
    {
        var text = string.Join("\n", new[] { v.Title, v.Description, v.Requirements, v.Conditions }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var role = IndustryTaxonomy.First(IndustryTaxonomy.Roles, v.Title)?.Item.Code
                   ?? IndustryTaxonomy.First(IndustryTaxonomy.Roles, v.Department)?.Item.Code
                   ?? IndustryTaxonomy.First(IndustryTaxonomy.Roles, text)?.Item.Code
                   ?? IndustryTaxonomy.Other;
        var evidence = new List<MatchingEvidence>();
        var products = IndustryTaxonomy.Find(IndustryTaxonomy.Products, text);
        var channels = IndustryTaxonomy.Find(IndustryTaxonomy.Channels, text);
        evidence.AddRange(products.Select(h => new MatchingEvidence("vacancy", h.Quote)));
        evidence.AddRange(channels.Select(h => new MatchingEvidence("vacancy", h.Quote)));
        var productCodes = products.Select(h => h.Item.Code).ToList();
        var channelCodes = channels.Select(h => h.Item.Code).ToList();
        var model = IndustryTaxonomy.First(IndustryTaxonomy.Models, text)?.Item.Code;
        if (IndustryTaxonomy.IsSales(role) && company is { IsEmpty: false })
        {
            if (productCodes.Count == 0 && company.Products.Count > 0)
            {
                productCodes = [.. company.Products];
                evidence.Add(new MatchingEvidence("company", "Товары компании: " + string.Join(", ", company.Products.Select(IndustryTaxonomy.Label))));
            }

            if (channelCodes.Count == 0 && company.Channels.Count > 0)
            {
                channelCodes = [.. company.Channels];
                evidence.Add(new MatchingEvidence("company", "Каналы компании: " + string.Join(", ", company.Channels.Select(IndustryTaxonomy.Label))));
            }

            model ??= company.Model;
        }

        if (model is null && role is IndustryTaxonomy.SalesAgent or IndustryTaxonomy.SalesSupervisor or IndustryTaxonomy.Merchandiser
            && channelCodes.Contains("retail_outlets"))
        {
            model = "field_route";
        }

        var duties = IndustryTaxonomy.Find(IndustryTaxonomy.Duties, text).Select(h => h.Item.Code).ToList();
        // Обязательные навыки — только из требований: в описании «работа с дистрибьюторами» — канал продаж, а не требование к навыку.
        var skills = IndustryTaxonomy.Find(IndustryTaxonomy.Skills, v.Requirements).Select(h => h.Item.Code).ToList();
        var management = IndustryTaxonomy.Manages(role) || duties.Contains("manage_agents");
        var months = RequiredMonths(text) ?? DefaultMonths(role);
        return Finish(new VacancyCompetencyProfile(role, v.Title, v.Department, productCodes, channelCodes, model, SalesType(channelCodes), null, v.City, duties,
            skills, [], [], management, months, [], Critical(v.Requirements), FromRules, new Dictionary<string, int>(), evidence));
    }

    /// <summary>
    /// Профиль от AI поверх профиля по правилам: коды — только из справочников (чужие отбрасываются), пустое у AI — берётся из правил; веса — по
    /// итоговой роли.
    /// </summary>
    public static VacancyCompetencyProfile WithAi(VacancyCompetencyProfile rules, HhVacancyProfileDraft ai)
    {
        var role = ai.Role is { } r && IndustryTaxonomy.Known(IndustryTaxonomy.Roles, r) || ai.Role == IndustryTaxonomy.Other ? ai.Role! : rules.Role;
        var products = Codes(ai.Products, IndustryTaxonomy.Products);
        var channels = Codes(ai.Channels, IndustryTaxonomy.Channels);
        var duties = Codes(ai.Duties, IndustryTaxonomy.Duties);
        var skills = Codes(ai.Skills, IndustryTaxonomy.Skills);
        var terms = ai.Skills.Where(s => !IndustryTaxonomy.Known(IndustryTaxonomy.Skills, s)).Select(s => Cut(s, 60)!).Take(10).ToList();
        var evidence = rules.Evidence.Where(e => e.Source == "company" && products.Count == 0).ToList();
        evidence.Add(new MatchingEvidence("ai", "Профиль составлен AI по тексту вакансии."));
        return Finish(rules with
        {
            Role = role,
            Products = products.Count > 0 ? products : rules.Products,
            Channels = channels.Count > 0 ? channels : rules.Channels,
            Model = ai.Model is { } m && IndustryTaxonomy.Known(IndustryTaxonomy.Models, m) ? m : rules.Model,
            SalesType = ai.SalesType is "b2b" or "b2c" or "b2b2c" ? ai.SalesType : rules.SalesType,
            Audience = Cut(ai.Audience, 300) ?? rules.Audience,
            Geography = Cut(ai.Geography, 200) ?? rules.Geography,
            Duties = duties.Count > 0 ? duties : rules.Duties,
            MustSkills = skills.Count > 0 ? skills : rules.MustSkills,
            SkillTerms = terms,
            PreferredExperience = Texts(ai.PreferredExperience),
            ManagementRequired = ai.ManagementRequired ?? (IndustryTaxonomy.Manages(role) || rules.ManagementRequired),
            RequiredMonths = ai.RequiredMonths is > 0 and <= 240 ? ai.RequiredMonths.Value : rules.RequiredMonths,
            Technical = Texts(ai.Technical),
            Critical = ai.Critical.Count > 0 ? Texts(ai.Critical) : rules.Critical,
            Origin = FromAi,
            Evidence = evidence,
        });
    }

    /// <summary>Правка HR: меняет только указанные поля, коды проверяются по справочникам; источник — hr.</summary>
    public static VacancyCompetencyProfile WithHr(VacancyCompetencyProfile p, VacancyProfileInput input)
    {
        string? Check(string? code, IReadOnlyList<TaxonomyItem> items, string what) =>
            code is null || code.Length == 0 || IndustryTaxonomy.Known(items, code) || (items == IndustryTaxonomy.Roles && code == IndustryTaxonomy.Other) ? code
                : throw new OneBase.Application.Field.FieldValidationException($"Неизвестное значение «{code}» ({what}).");
        IReadOnlyList<string>? List(IReadOnlyList<string>? codes, IReadOnlyList<TaxonomyItem> items, string what) =>
            codes?.Select(c => Check(c, items, what)!).Distinct().Take(15).ToList();

        var role = Check(input.Role, IndustryTaxonomy.Roles, "роль") ?? p.Role;
        if (input.RequiredMonths is < 0 or > 240)
        {
            throw new OneBase.Application.Field.FieldValidationException("Требуемый опыт — от 0 до 240 месяцев.");
        }

        var products = List(input.Products, IndustryTaxonomy.Products, "товары") ?? p.Products;
        var channels = List(input.Channels, IndustryTaxonomy.Channels, "каналы") ?? p.Channels;
        var evidence = p.Evidence.ToList();
        evidence.Add(new MatchingEvidence("hr", "Профиль уточнён HR."));
        return Finish(p with
        {
            Role = role,
            Products = products,
            Channels = channels,
            Model = input.Model is null ? p.Model : input.Model.Length == 0 ? null : Check(input.Model, IndustryTaxonomy.Models, "модель продаж"),
            SalesType = SalesType(channels) ?? p.SalesType,
            ManagementRequired = input.ManagementRequired ?? (input.Role is not null ? IndustryTaxonomy.Manages(role) || p.ManagementRequired : p.ManagementRequired),
            RequiredMonths = input.RequiredMonths ?? p.RequiredMonths,
            Duties = List(input.Duties, IndustryTaxonomy.Duties, "обязанности") ?? p.Duties,
            MustSkills = List(input.MustSkills, IndustryTaxonomy.Skills, "навыки") ?? p.MustSkills,
            Critical = input.Critical is { } critical ? Texts(critical) : p.Critical,
            Origin = FromHr,
            Evidence = evidence,
        });
    }

    private static VacancyCompetencyProfile Finish(VacancyCompetencyProfile p) =>
        p with { Weights = AdvancedMatching.RoleWeights(p.Role, p.ManagementRequired), RulesVersion = AdvancedMatching.EngineVersion };

    /// <summary>«Опыт от 2 лет», «опыт работы не менее 1 года», «стаж от 3-х лет» → месяцы; не указан — null.</summary>
    public static int? RequiredMonths(string text)
    {
        var m = RequiredRx().Match(IndustryTaxonomy.Normalize(text));
        return m.Success && int.TryParse(m.Groups["n"].Value, out var n) && n is > 0 and <= 20 ? n * 12 : null;
    }

    [GeneratedRegex(@"(?:опыт|стаж)[\p{L}\s]{0,30}?(?:от|не менее|более|свыше)\s*(?<n>\d{1,2})(?:-?х)?\s*(?:год|лет)")]
    private static partial Regex RequiredRx();

    /// <summary>Строки требований со словами «обязательно», «обязателен», «только с опытом» — критические требования.</summary>
    private static List<string> Critical(string? requirements) =>
        (requirements ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(l => IndustryTaxonomy.Normalize(l) is var n && (n.Contains("обязательн") || n.Contains("только с опыт") || n.Contains("строго")))
        .Select(l => Cut(l.Trim('-', '•', '*', ' '), 200)!).Where(l => l.Length > 0).Take(5).ToList();

    private static string? SalesType(IReadOnlyList<string> channels)
    {
        var b2b = channels.Any(c => c is "retail_outlets" or "wholesale_distribution" or "key_accounts" or "horeca" or "pharmacies" or "b2b_enterprise");
        var b2c = channels.Any(c => c is "b2c_end_customers" or "online");
        return b2b && b2c ? "b2b2c" : b2b ? "b2b" : b2c ? "b2c" : null;
    }

    // ---------- Кандидат ----------

    /// <summary>
    /// Отраслевой профиль кандидата по резюме HH. По каждому месту работы: роль — по должности; товары и каналы — по должности, отрасли компании
    /// по данным HH и обязанностям (не по названию компании: из «ООО Альфа» отрасль не выводится); модель, обязанности, размер команды,
    /// результаты — по обязанностям. Выводы AI — только с цитатой, найденной в тексте резюме, и кодами из справочников.
    /// </summary>
    public static CandidateIndustryProfile Candidate(HhResumeData r, IReadOnlyList<HhJobProfileDraft>? ai, string normalizedResume, DateTimeOffset now)
    {
        var jobs = new List<CandidateJobProfile>();
        for (var i = 0; i < r.Jobs.Count; i++)
        {
            var j = r.Jobs[i];
            var draft = ai?.FirstOrDefault(a => a.Job == i + 1);
            jobs.Add(Job(i + 1, j, draft, normalizedResume, now));
        }

        // Навыки: список навыков резюме, обязанности, «о себе».
        var skillText = string.Join("\n", r.Skills.Concat(r.Jobs.Select(j => j.Description ?? string.Empty)).Append(r.About ?? string.Empty));
        var skillHits = IndustryTaxonomy.Find(IndustryTaxonomy.Skills, skillText);
        var products = jobs.SelectMany(j => j.Products.Select(p => p.Code)).Distinct().ToList();
        var channels = jobs.SelectMany(j => j.Channels.Select(c => c.Code)).Distinct().ToList();
        var models = jobs.Select(j => j.Model).OfType<string>().Distinct().ToList();
        var last = jobs.FirstOrDefault(j => j.Products.Count > 0 || j.HhIndustry is not null);
        var managementMonths = jobs.Where(j => IndustryTaxonomy.Manages(j.Role) || j.TeamSize is > 1).Sum(j => j.Months ?? 0);
        var unknown = new List<string>();
        if (products.Count == 0)
        {
            unknown.Add("products");
        }

        if (channels.Count == 0)
        {
            unknown.Add("channels");
        }

        if (!r.Full || jobs.All(j => !j.HasDescription))
        {
            unknown.Add("duties");
        }

        if (skillHits.Count == 0 && r.Skills.Count == 0)
        {
            unknown.Add("skills");
        }

        if (jobs.All(j => j.Results.Count == 0))
        {
            unknown.Add("results");
        }

        return new CandidateIndustryProfile(jobs,
            last is null ? null : last.Products.Count > 0 ? string.Join(", ", last.Products.Take(2).Select(p => p.Label)) : last.HhIndustry,
            products, channels, models, SalesType(channels), managementMonths, jobs.Max(j => j.TeamSize),
            skillHits.Select(h => h.Item.Code).ToList(), skillHits.Select(h => new MatchingEvidence(r.Skills.Any(s => h.Quote.Contains(s, StringComparison.OrdinalIgnoreCase))
                ? "skills" : "description", h.Quote)).Take(15).ToList(),
            jobs.SelectMany(j => j.Results).Take(5).ToList(), r.Full, unknown);
    }

    private static CandidateJobProfile Job(int index, HhJob j, HhJobProfileDraft? ai, string normalizedResume, DateTimeOffset now)
    {
        var positionHits = IndustryTaxonomy.Find(IndustryTaxonomy.Products, j.Position);
        var industryHits = IndustryTaxonomy.Find(IndustryTaxonomy.Products, j.Industry);
        var descriptionHits = IndustryTaxonomy.Find(IndustryTaxonomy.Products, j.Description);
        var products = new Dictionary<string, List<MatchingEvidence>>();
        void Add(Dictionary<string, List<MatchingEvidence>> map, string code, MatchingEvidence e)
        {
            if (!map.TryGetValue(code, out var list))
            {
                map[code] = list = [];
            }

            if (list.Count < 3)
            {
                list.Add(e);
            }
        }

        foreach (var h in positionHits)
        {
            Add(products, h.Item.Code, new MatchingEvidence("position", h.Quote));
        }

        foreach (var h in industryHits)
        {
            Add(products, h.Item.Code, new MatchingEvidence("hh_industry", $"Отрасль компании по данным HH: {j.Industry}"));
        }

        foreach (var h in descriptionHits)
        {
            Add(products, h.Item.Code, new MatchingEvidence("description", h.Quote));
        }

        var channels = new Dictionary<string, List<MatchingEvidence>>();
        foreach (var h in IndustryTaxonomy.Find(IndustryTaxonomy.Channels, j.Position))
        {
            Add(channels, h.Item.Code, new MatchingEvidence("position", h.Quote));
        }

        foreach (var h in IndustryTaxonomy.Find(IndustryTaxonomy.Channels, j.Description))
        {
            Add(channels, h.Item.Code, new MatchingEvidence("description", h.Quote));
        }

        var role = IndustryTaxonomy.First(IndustryTaxonomy.Roles, j.Position)?.Item.Code ?? IndustryTaxonomy.Other;
        // Продавец в магазине: «магазин» — место работы, а не канал (продавал конечным покупателям).
        if (role == IndustryTaxonomy.RetailSeller && channels.Remove("retail_outlets"))
        {
            Add(channels, "b2c_end_customers", new MatchingEvidence("position", j.Position ?? string.Empty));
        }

        var model = IndustryTaxonomy.First(IndustryTaxonomy.Models, j.Description)?.Item.Code
                    ?? (role is IndustryTaxonomy.SalesAgent or IndustryTaxonomy.Merchandiser && channels.ContainsKey("retail_outlets") ? "field_route"
                        : role == IndustryTaxonomy.RetailSeller ? "counter_retail" : null);
        var duties = IndustryTaxonomy.Find(IndustryTaxonomy.Duties, j.Description).Select(h => h.Item.Code).ToList();
        var management = new List<MatchingEvidence>();
        if (IndustryTaxonomy.Manages(role))
        {
            management.Add(new MatchingEvidence("position", j.Position!));
        }

        var team = TeamSize(j.Description, out var teamQuote);
        if (teamQuote is not null)
        {
            management.Add(new MatchingEvidence("description", teamQuote));
        }
        else if (IndustryTaxonomy.First(IndustryTaxonomy.Duties, j.Description) is { Item.Code: "manage_agents" } mh)
        {
            management.Add(new MatchingEvidence("description", mh.Quote));
        }

        var results = Results(j.Description).Select(q => new MatchingEvidence("description", q)).ToList();

        // Выводы AI — только с найденной в резюме цитатой; коды — из справочников.
        if (ai is not null)
        {
            var quote = ai.Quotes.FirstOrDefault(q => ScreeningFound(normalizedResume, q));
            if (quote is not null)
            {
                foreach (var code in Codes(ai.Products, IndustryTaxonomy.Products))
                {
                    Add(products, code, new MatchingEvidence("ai", quote));
                }

                foreach (var code in Codes(ai.Channels, IndustryTaxonomy.Channels))
                {
                    Add(channels, code, new MatchingEvidence("ai", quote));
                }

                if (ai.Model is { } m && IndustryTaxonomy.Known(IndustryTaxonomy.Models, m))
                {
                    model ??= m;
                }

                if (role == IndustryTaxonomy.Other && ai.Role is { } ar && IndustryTaxonomy.Known(IndustryTaxonomy.Roles, ar))
                {
                    role = ar;
                }
            }

            var teamQuoteAi = ai.TeamSize is > 1 and <= 500 ? ai.Quotes.FirstOrDefault(q => ScreeningFound(normalizedResume, q)
                && q.Contains(ai.TeamSize.Value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)) : null;
            if (team is null && teamQuoteAi is not null)
            {
                team = ai.TeamSize;
                management.Add(new MatchingEvidence("ai", teamQuoteAi));
            }

            foreach (var res in ai.Results.Where(q => ScreeningFound(normalizedResume, q)).Take(3))
            {
                if (results.All(x => x.Text != res))
                {
                    results.Add(new MatchingEvidence("ai", Cut(res, 200)!));
                }
            }
        }

        var months = Months(j.Start, j.End, now);
        var end = Month(j.End) ?? (now.Year * 12) + now.Month - 1;
        var recent = (now.Year * 12) + now.Month - 1 - end <= 36;
        return new CandidateJobProfile(index, j.Company, j.Position, j.Start, j.End, months, role,
            products.Select(p => new ProfileTag(p.Key, IndustryTaxonomy.Label(p.Key), p.Value)).ToList(),
            channels.Select(c => new ProfileTag(c.Key, IndustryTaxonomy.Label(c.Key), c.Value)).ToList(),
            model, duties, team, management, results.Take(3).ToList(), j.Industry, j.Area, recent, !string.IsNullOrWhiteSpace(j.Description));
    }

    private static bool ScreeningFound(string normalizedResume, string? quote) => OneBase.Application.Recruitment.Screening.ScreeningRules.Found(normalizedResume, quote);

    /// <summary>Размер команды из обязанностей: «команда из 8 человек», «в подчинении 12 торговых агентов», «руководил 5 супервайзерами».</summary>
    public static int? TeamSize(string? text, out string? quote)
    {
        quote = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var source = IndustryTaxonomy.Normalize(text);
        foreach (var rx in new[] { TeamRx(), TeamRx2() })
        {
            var m = rx.Match(source);
            if (m.Success && int.TryParse(m.Groups["n"].Value, out var n) && n is > 1 and <= 500)
            {
                quote = IndustryTaxonomy.Quote(text, m.Index, m.Length);
                return n;
            }
        }

        return null;
    }

    [GeneratedRegex(@"(?:команд\p{L}*|подчинени\p{L}*|руковод\p{L}*|управлял\p{L}*|группой|группа)\s*(?:из\s*)?(?<n>\d{1,3})\s*(?:человек|чел|сотрудник|торгов|агент|представител|супервайз|менеджер|мерчендайз)")]
    private static partial Regex TeamRx();

    [GeneratedRegex(@"(?<n>\d{1,3})\s*(?:торгов\p{L}*\s+)?(?:агент\p{L}*|представител\p{L}*|супервайзер\p{L}*|сотрудник\p{L}*|человек)\s*(?:в\s+подчинении|в\s+команде|под\s+руководством)")]
    private static partial Regex TeamRx2();

    /// <summary>Результаты с числами: «выполнение плана 112%», «рост продаж на 25%», «увеличил клиентскую базу на 40%», «открыл 120 новых точек».</summary>
    public static IReadOnlyList<string> Results(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var source = IndustryTaxonomy.Normalize(text);
        return ResultRx().Matches(source).Select(m => IndustryTaxonomy.Quote(text, m.Index, m.Length)).Distinct().Take(3).ToList();
    }

    [GeneratedRegex(@"(?:(?:пере)?выполн\p{L}*|рост\p{L}*|увелич\p{L}*|прирост\p{L}*|достиг\p{L}*)[^.\n;]{0,50}?\d{1,4}\s?%|(?:открыл\p{L}*|привлек\p{L}*|подключил\p{L}*)[^.\n;]{0,20}?\d{1,4}\s+(?:нов\p{L}*\s+)?(?:торгов\p{L}*\s+)?(?:точ\p{L}*|клиент\p{L}*|магазин\p{L}*)")]
    private static partial Regex ResultRx();

    /// <summary>Месяцы работы (даты HH «2021-03-01»; конец пуст — по сейчас; включительно).</summary>
    public static int? Months(string? start, string? end, DateTimeOffset now)
    {
        var s = Month(start);
        if (s is null)
        {
            return null;
        }

        var e = Month(end) ?? (now.Year * 12) + now.Month - 1;
        return e >= s ? e - s.Value + 1 : null;
    }

    private static int? Month(string? date) =>
        DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? (d.Year * 12) + d.Month - 1 : null;

    // ---------- JSON ----------

    public static string Json(VacancyCompetencyProfile p) => JsonSerializer.Serialize(p, Options);

    public static VacancyCompetencyProfile? VacancyFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<VacancyCompetencyProfile>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Json(CompanyProfile p) => JsonSerializer.Serialize(p, Options);

    public static CompanyProfile CompanyFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return CompanyProfile.Empty;
        }

        try
        {
            var p = JsonSerializer.Deserialize<CompanyProfile>(json, Options);
            return p is null ? CompanyProfile.Empty
                : new CompanyProfile(Codes(p.Products ?? [], IndustryTaxonomy.Products), Codes(p.Channels ?? [], IndustryTaxonomy.Channels),
                    p.Model is { } m && IndustryTaxonomy.Known(IndustryTaxonomy.Models, m) ? m : null);
        }
        catch (JsonException)
        {
            return CompanyProfile.Empty;
        }
    }

    /// <summary>Профиль компании из ввода HR: коды проверяются по справочникам.</summary>
    public static CompanyProfile Company(IReadOnlyList<string>? products, IReadOnlyList<string>? channels, string? model)
    {
        foreach (var code in products ?? [])
        {
            if (!IndustryTaxonomy.Known(IndustryTaxonomy.Products, code))
            {
                throw new OneBase.Application.Field.FieldValidationException($"Неизвестная категория товаров «{code}».");
            }
        }

        foreach (var code in channels ?? [])
        {
            if (!IndustryTaxonomy.Known(IndustryTaxonomy.Channels, code))
            {
                throw new OneBase.Application.Field.FieldValidationException($"Неизвестный канал продаж «{code}».");
            }
        }

        if (model is { Length: > 0 } && !IndustryTaxonomy.Known(IndustryTaxonomy.Models, model))
        {
            throw new OneBase.Application.Field.FieldValidationException($"Неизвестная модель продаж «{model}».");
        }

        return new CompanyProfile((products ?? []).Distinct().Take(15).ToList(), (channels ?? []).Distinct().Take(10).ToList(), model is { Length: > 0 } ? model : null);
    }

    private static List<string> Codes(IReadOnlyList<string> codes, IReadOnlyList<TaxonomyItem> items) =>
        codes.Select(c => c.Trim()).Where(c => IndustryTaxonomy.Known(items, c)).Distinct().Take(10).ToList();

    private static List<string> Texts(IReadOnlyList<string> items) =>
        items.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => Cut(s.Trim(), 200)!).Distinct().Take(8).ToList();

    private static string? Cut(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Length <= max ? s.Trim() : s[..max].Trim();
}
