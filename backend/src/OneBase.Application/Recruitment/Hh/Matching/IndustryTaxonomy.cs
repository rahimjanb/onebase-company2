using System.Text.RegularExpressions;

namespace OneBase.Application.Recruitment.Hh;

/// <summary>
/// Пункт справочника: код, подпись, группа (сектор у товаров, семейство у ролей и обязанностей) и основы слов, по которым он узнаётся в тексте
/// (рус., узб. латиница, англ.). Основа совпадает с началом слова; «!» в конце — только целое слово («опт!» не найдёт «оптимизацию»).
/// </summary>
public sealed record TaxonomyItem(string Code, string Label, string Group, IReadOnlyList<string> Stems);

/// <summary>Найденный в тексте пункт справочника и фрагмент текста вокруг (цитата для доказательства).</summary>
public sealed record TaxonomyHit(TaxonomyItem Item, string Quote);

/// <summary>
/// IndustryTaxonomy и SalesChannelClassification: справочники товаров и услуг (по секторам), каналов продаж, моделей работы, ролей и
/// обязанностей; поиск по тексту и близость пунктов (переносимость опыта). Близость — не «та же отрасль или отказ»: кондитерка и напитки
/// близки, бытовая химия в рознице — средне, промышленная химия заводам — далеко. Без базы и сети, проверяется юнит-тестами.
/// </summary>
public static class IndustryTaxonomy
{
    // ---------- Сектора товаров и услуг ----------

    public const string Food = "food";
    public const string NonFood = "nonfood";
    public const string TobaccoAlcohol = "tobacco_alcohol";
    public const string Pharma = "pharma";
    public const string Industrial = "industrial";
    public const string Construction = "construction";
    public const string Durable = "durable";
    public const string Auto = "auto";
    public const string Services = "services";

    private static TaxonomyItem I(string code, string label, string group, params string[] stems) => new(code, label, group, stems);

    /// <summary>Товары и услуги. Группа — сектор: внутри сектора опыт переносится легче, чем между секторами.</summary>
    public static readonly IReadOnlyList<TaxonomyItem> Products =
    [
        I("confectionery", "Кондитерские изделия и сладости", Food, "конфет", "шоколад", "кондитер", "сладост", "печень", "вафл", "кекс", "торт", "пирожн", "мармелад",
            "зефир", "халв", "карамел", "леденц", "жевательн", "shirinlik", "konfet", "shokolad", "pechenye", "candy", "chocolate", "confection", "sweets", "biscuit"),
        I("bakery", "Хлеб и выпечка", Food, "хлеб", "выпечк", "хлебобулоч", "лаваш", "сдоб", "bakery", "bread"),
        I("snacks", "Снеки", Food, "снек", "чипс", "сухарик", "семечк", "орешк", "попкорн", "snack"),
        I("beverages", "Напитки", Food, "напит", "газирован", "лимонад", "сок!", "соки!", "соков", "минеральн вод", "питьев вод", "энергетик", "чай!", "чая!", "кофе",
            "beverage", "drinks!", "ichimlik"),
        I("dairy", "Молочная продукция", Food, "молоч", "молок", "сыр!", "сыры", "сыров", "йогурт", "кефир", "творог", "морожен", "dairy", "sut mahsulot"),
        I("grocery", "Бакалея", Food, "бакале", "крупа", "крупы", "мука!", "муки!", "макарон", "консерв", "растительн масл", "сахар", "специ", "приправ", "соус",
            "майонез", "кетчуп", "grocery"),
        I("meat", "Мясо и колбасы", Food, "мясн", "мяса", "колбас", "птиц", "полуфабрикат", "сосиск", "meat"),
        I("food", "Продукты питания", Food, "продукт питан", "продукты питан", "продуктов питан", "продовольств", "пищев", "food", "oziq-ovqat", "oziq ovqat"),
        I("fmcg", "Товары повседневного спроса (FMCG)", Food, "fmcg", "тнп!", "товар повседневн", "товары повседневн", "товаров повседневн",
            "товары народного потреблен", "товаров народного потреблен"),
        I("household_chemicals", "Бытовая химия", NonFood, "бытов хими", "бытовая хими", "бытовой хими", "моющ", "стиральн", "чистящ", "household chem"),
        I("personal_care", "Косметика и гигиена", NonFood, "косметик", "парфюм", "гигиен", "шампун", "подгузник", "зубн паст", "cosmetic"),
        I("paper_goods", "Бумажная продукция", NonFood, "салфет", "туалетн бумаг", "бумажн полотен"),
        I("tobacco", "Табачная продукция", TobaccoAlcohol, "табак", "табачн", "сигарет", "tobacco"),
        I("alcohol", "Алкоголь", TobaccoAlcohol, "алкогол", "водк", "вино!", "вина!", "винн", "пиво", "пивн", "коньяк"),
        I("pharma", "Фармацевтика", Pharma, "фарма", "лекарств", "медикамент", "фармацевт", "бад!", "pharma"),
        I("industrial_chemicals", "Промышленная химия", Industrial, "промышленн хими", "промышленной хими", "химическ реагент", "реагент", "химическ сырь",
            "полимер", "удобрен", "техническ хими", "industrial chem"),
        I("equipment", "Оборудование и техника", Industrial, "оборудован", "станк", "спецтехник", "промышленн техник", "комплектующ", "equipment", "machinery"),
        I("energy", "Нефтепродукты и энергетика", Industrial, "нефт", "гсм!", "топлив", "газ!", "газа!", "газов"),
        I("metals", "Металлы", Industrial, "металл", "металлопрокат", "сталь", "стали!"),
        I("construction_materials", "Строительные материалы", Construction, "строительн материал", "стройматериал", "цемент", "кирпич", "сантехник",
            "отделочн", "гипсокартон", "лакокрас", "плитк"),
        I("electronics", "Электроника и бытовая техника", Durable, "бытов техник", "бытовой техник", "электроник", "смартфон", "телефоны", "гаджет",
            "компьютерн техник", "ноутбук", "electronics"),
        I("furniture", "Мебель", Durable, "мебел"),
        I("apparel", "Одежда, обувь, текстиль", Durable, "одежд", "обув", "текстил", "ткан"),
        I("auto", "Автомобили и автотовары", Auto, "автомобил", "автосалон", "автодилер", "шины!", "шин!", "шинн", "автозапчаст", "automotive", "car dealer"),
        I("banking", "Банки, страхование, финансы", Services, "банк", "кредит", "страхов", "лизинг", "микрофинанс", "insurance"),
        I("telecom", "Телеком", Services, "телеком", "мобильн оператор", "сотов связ", "интернет-провайдер"),
        I("it_services", "IT и программное обеспечение", Services, "программн обеспечен", "software", "saas", "it-компан", "ит-компан", "1с-франчайзи"),
        I("logistics", "Логистика и перевозки", Services, "логистик", "грузоперевоз", "транспортн компан", "экспедир", "logistics"),
        I("real_estate", "Недвижимость", Services, "недвижим"),
        I("restaurants", "Рестораны и общепит (как работодатель)", Services, "общепит", "ресторанн бизнес"),
    ];

    /// <summary>Каналы продаж (SalesChannelClassification) — с кем и через кого продавали.</summary>
    public static readonly IReadOnlyList<TaxonomyItem> Channels =
    [
        I("retail_outlets", "Розничные торговые точки, продуктовые магазины", "retail", "торгов точ", "торговыми точками", "торговых точ", "тт!", "магазин",
            "мини-маркет", "минимаркет", "продуктов магазин", "розничн точ", "традиционн розниц", "дукон", "do'kon", "dokon", "outlet", "точки продаж", "точек продаж"),
        I("wholesale_distribution", "Дистрибьюторы и оптовые клиенты", "retail", "дистрибьют", "дистрибуц", "оптов", "оптом", "опт!", "дилер", "wholesale",
            "distribut"),
        I("key_accounts", "Торговые сети (ключевые клиенты)", "retail", "торгов сет", "торговые сети", "торговыми сетями", "сетевых магазин", "сетевые магазин",
            "сетевыми клиент", "ключев клиент", "key account", "супермаркет", "гипермаркет", "ритейл", "retail chain"),
        I("horeca", "HoReCa: рестораны, кафе, отели", "retail", "horeca", "хорека", "рестораны", "ресторанам", "ресторанами", "кафе!", "отел", "гостиниц"),
        I("pharmacies", "Аптеки", "retail", "аптек"),
        I("b2b_enterprise", "Предприятия (B2B, заводы, тендеры)", "b2b", "предприятиям", "предприятиями", "предприятий", "с заводами", "заводам", "промышленн предприят",
            "корпоративн клиент", "юридическ лиц", "тендер", "госзакуп", "b2b"),
        I("b2c_end_customers", "Конечные покупатели (B2C)", "b2c", "физическ лиц", "розничн покупател", "консультирован покупател", "клиент салона", "шоурум",
            "в салоне", "b2c"),
        I("online", "Онлайн и маркетплейсы", "online", "маркетплейс", "интернет-магазин", "онлайн-продаж", "e-commerce", "онлайн продаж"),
    ];

    /// <summary>Модели работы в продажах.</summary>
    public static readonly IReadOnlyList<TaxonomyItem> Models =
    [
        I("field_route", "Полевые продажи по маршруту (визиты в торговые точки)", "sales", "маршрут", "визит", "объезд", "полев", "выкладк", "мерчендайз",
            "планограм", "сбор заказ", "сбор заявок", "автопродаж", "van sales"),
        I("long_cycle_b2b", "Длинный цикл B2B (проекты, тендеры)", "sales", "тендер", "длинн цикл", "коммерческ предложен", "кп!", "проектн продаж",
            "технико-коммерческ"),
        I("counter_retail", "Продажи в салоне или зале (B2C)", "sales", "в салоне", "торгов зал", "торговом зале", "шоурум", "консультирован покупател", "касс"),
        I("telesales", "Продажи по телефону", "sales", "холодн звонк", "входящ звонк", "телемаркетинг", "call-центр", "колл-центр", "телефонн продаж"),
    ];

    // ---------- Роли ----------

    public const string SalesAgent = "sales_agent";
    public const string SalesSupervisor = "sales_supervisor";
    public const string SalesManager = "sales_manager";
    public const string SalesHead = "sales_head";
    public const string Merchandiser = "merchandiser";
    public const string RetailSeller = "retail_seller";
    public const string Accountant = "accountant";
    public const string SysAdmin = "sysadmin";
    public const string Hr = "hr";
    public const string Marketer = "marketer";
    public const string Other = "other";

    /// <summary>Роли по названию должности — в порядке проверки (руководитель продаж раньше менеджера, супервайзер раньше агента).</summary>
    public static readonly IReadOnlyList<TaxonomyItem> Roles =
    [
        I(SalesHead, "Руководитель продаж", "sales", "руководитель отдела продаж", "руководителя отдела продаж", "руководитель продаж", "начальник отдела продаж",
            "директор по продаж", "коммерческ директор", "head of sales", "sales director", "роп!", "региональн менеджер", "региональн директор",
            "national sales"),
        I(SalesSupervisor, "Супервайзер", "sales", "супервайз", "супервизор", "supervisor", "старший торгов", "руководитель группы продаж", "тимлид продаж",
            "team leader продаж"),
        I(SalesAgent, "Торговый агент", "sales", "торгов агент", "торговый агент", "торгового агента", "торгов представит", "торговый представит",
            "торгового представит", "sales representative", "sales rep", "savdo agent", "savdo vakil", "агент по продаж", "тп!"),
        I(Merchandiser, "Мерчендайзер", "sales", "мерчендайз", "merchandis"),
        I(SalesManager, "Менеджер по продажам", "sales", "менеджер по продаж", "менеджера по продаж", "менеджер по работе с клиент", "менеджер по сбыт",
            "менеджер по ключев клиент", "менеджер отдела продаж", "специалист по продаж", "sales manager", "account manager", "kam!"),
        I(RetailSeller, "Продавец-консультант", "retail", "продавец", "продавца", "консультант", "кассир", "sotuvchi"),
        I(Accountant, "Бухгалтер", "finance", "бухгалтер", "accountant", "buxgalter"),
        I(SysAdmin, "Системный администратор", "it", "системн администратор", "системного администратор", "сисадмин", "system admin", "sysadmin",
            "it-специалист", "ит-специалист", "инженер по ит", "it engineer", "network engineer", "сетевой инженер"),
        I(Hr, "HR-специалист", "hr", "hr!", "hr-", "менеджер по персонал", "рекрутер", "recruiter", "специалист по подбор", "менеджер по подбор", "кадров"),
        I(Marketer, "Маркетолог", "marketing", "маркетолог", "маркетинг", "marketing", "бренд-менеджер", "brand manager", "smm", "таргетолог"),
    ];

    public static bool IsSales(string role) => role is SalesAgent or SalesSupervisor or SalesManager or SalesHead or Merchandiser;

    /// <summary>Роль, которой нужна управленческая часть (команда, планы команды).</summary>
    public static bool Manages(string role) => role is SalesSupervisor or SalesHead;

    // ---------- Обязанности ----------

    /// <summary>Обязанности (что человек делал), узнаются в описании вакансии и в обязанностях резюме. Группа — sales, finance, it, hr, marketing.</summary>
    public static readonly IReadOnlyList<TaxonomyItem> Duties =
    [
        I("manage_agents", "Управление торговыми агентами и командой", "sales", "управлен команд", "управление командой", "руководство команд",
            "руководство торгов", "руководил", "в подчинении", "контроль работы агент", "контроль работы торгов", "контроль торговых агент", "обучение агент",
            "обучение торгов", "наставнич", "совместн выезд"),
        I("plan_control", "Контроль выполнения планов продаж", "sales", "выполнен план", "план продаж", "плана продаж", "контроль план", "kpi"),
        I("territory", "Развитие территории", "sales", "территори", "зона ответственност", "развитие район"),
        I("routes", "Контроль маршрутов", "sales", "маршрут"),
        I("receivables", "Дебиторская задолженность", "sales", "дебитор", "задолженност", "инкассац", "сбор оплат", "сбор денег"),
        I("merchandising", "Представленность и выкладка товара", "sales", "выкладк", "мерчендайз", "представленност", "планограм", "полочн"),
        I("assortment_stock", "Ассортимент и остатки", "sales", "ассортимент", "остатк", "товарн запас"),
        I("outlet_negotiation", "Переговоры с торговыми точками", "sales", "переговор"),
        I("distribution", "Работа с дистрибуцией", "sales", "дистрибуц", "дистрибьют"),
        I("order_collection", "Сбор заказов", "sales", "сбор заказ", "прием заказ", "приём заказ", "оформлен заказ", "сбор заявок"),
        I("new_clients", "Поиск и привлечение новых клиентов", "sales", "поиск нов", "привлечен", "новых клиент", "новые точки", "открытие точек",
            "расширение клиентск"),
        I("sales_analysis", "Анализ продаж и отчётность", "sales", "анализ продаж", "анализ показател", "отчетност", "отчётност"),
        I("tax_accounting", "Налоговый учёт и отчётность", "finance", "налог", "ндс", "отчетност", "отчётност", "декларац"),
        I("primary_docs", "Первичная документация", "finance", "первичн", "счет-фактур", "счёт-фактур", "накладн", "акт сверк"),
        I("payroll", "Расчёт зарплаты", "finance", "расчет зарплат", "расчёт зарплат", "заработн плат"),
        I("servers", "Обслуживание серверов", "it", "сервер", "серверн"),
        I("networks", "Сети и доступ", "it", "сетев", "локальн сет", "vpn", "маршрутизатор"),
        I("backup", "Резервное копирование", "it", "резервн копир", "backup", "бэкап"),
        I("user_support", "Поддержка пользователей", "it", "поддержк пользовател", "helpdesk", "техподдержк"),
        I("mass_hiring", "Массовый подбор", "hr", "массов подбор", "массового подбор", "массовый подбор"),
        I("interviews", "Интервью и оценка кандидатов", "hr", "собеседован", "интервью", "оценк кандидат", "оценка кандидат"),
        I("onboarding", "Адаптация персонала", "hr", "адаптац"),
        I("campaigns", "Рекламные кампании", "marketing", "кампани", "реклам"),
        I("market_research", "Анализ рынка", "marketing", "исследован рынк", "анализ рынк", "конкурент"),
    ];

    /// <summary>Профессиональные навыки и инструменты по семействам ролей — для оценки навыков без AI (только узнавание, не оценка уровня).</summary>
    public static readonly IReadOnlyList<TaxonomyItem> Skills =
    [
        I("1c", "1С", "", "1с", "1c"),
        I("excel", "Excel", "", "excel", "эксель"),
        I("crm", "CRM", "", "crm", "срм"),
        I("negotiation", "Переговоры", "sales", "переговор"),
        I("presentation", "Презентации", "sales", "презентац"),
        I("merch_skill", "Мерчендайзинг", "sales", "мерчендайз", "выкладк"),
        I("distribution_skill", "Дистрибуция", "sales", "дистрибуц", "дистрибьют"),
        I("tax", "Налоговый учёт", "finance", "налог", "ндс"),
        I("reporting", "Финансовая отчётность", "finance", "отчетност", "отчётност", "мсфо", "ifrs"),
        I("windows_server", "Windows Server", "it", "windows server"),
        I("linux", "Linux", "it", "linux", "ubuntu", "centos", "debian"),
        I("active_directory", "Active Directory", "it", "active directory", "ad!"),
        I("networking", "Сетевые технологии", "it", "сетев", "cisco", "mikrotik", "tcp/ip", "dns", "dhcp", "vlan"),
        I("kerio", "Kerio", "it", "kerio"),
        I("virtualization", "Виртуализация", "it", "виртуализ", "vmware", "hyper-v", "proxmox"),
        I("backup_skill", "Резервное копирование", "it", "резервн копир", "backup", "бэкап"),
        I("hh_skill", "Работа с HeadHunter", "hr", "headhunter", "hh!", "hh.uz"),
        I("interviewing", "Проведение интервью", "hr", "собеседован", "интервью"),
        I("seo", "SEO", "marketing", "seo"),
        I("smm", "SMM", "marketing", "smm"),
        I("performance", "Performance и контекстная реклама", "marketing", "performance", "контекстн", "таргет", "google ads", "яндекс директ"),
        I("analytics_skill", "Маркетинговая аналитика", "marketing", "google analytics", "аналитик"),
    ];

    /// <summary>Подпись кода из любого справочника (код, если не найден).</summary>
    public static string Label(string code) =>
        Products.Concat(Channels).Concat(Models).Concat(Roles).Concat(Duties).Concat(Skills).FirstOrDefault(i => i.Code == code)?.Label ?? code;

    public static TaxonomyItem? Product(string code) => Products.FirstOrDefault(p => p.Code == code);

    public static bool Known(IReadOnlyList<TaxonomyItem> items, string code) => items.Any(i => i.Code == code);

    // ---------- Поиск по тексту ----------

    private static readonly Dictionary<string, Regex> Patterns = new();
    private static readonly object PatternsLock = new();

    private static Regex Pattern(string stem)
    {
        lock (PatternsLock)
        {
            if (!Patterns.TryGetValue(stem, out var rx))
            {
                var whole = stem.EndsWith('!');
                // Основа из нескольких слов: «бытов хими» найдёт «бытовой химии» — каждое слово с начала слова, между словами — пробелы.
                var words = Normalize(whole ? stem[..^1] : stem).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
                var body = string.Join(@"[\p{L}\d'-]*\s+", words);
                var end = whole ? @"(?![\p{L}\d])" : string.Empty;
                rx = new Regex(@"(?<![\p{L}\d])" + body + end, RegexOptions.CultureInvariant | RegexOptions.Compiled);
                Patterns[stem] = rx;
            }

            return rx;
        }
    }

    /// <summary>Текст для поиска: нижний регистр, «ё» → «е», «‘’`» → «'».</summary>
    public static string Normalize(string? text) =>
        (text ?? string.Empty).ToLowerInvariant().Replace('ё', 'е').Replace('‘', '\'').Replace('’', '\'').Replace('`', '\'').Replace('ʻ', '\'');

    /// <summary>Пункты справочника, найденные в тексте (каждый — один раз), с цитатой: предложение или до 120 символов вокруг найденного слова.</summary>
    public static IReadOnlyList<TaxonomyHit> Find(IReadOnlyList<TaxonomyItem> items, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var source = Normalize(text);
        var hits = new List<TaxonomyHit>();
        foreach (var item in items)
        {
            foreach (var stem in item.Stems)
            {
                var m = Pattern(stem).Match(source);
                if (m.Success)
                {
                    hits.Add(new TaxonomyHit(item, Quote(text, m.Index, m.Length)));
                    break;
                }
            }
        }

        return hits;
    }

    /// <summary>Первый найденный пункт (для ролей — по порядку справочника).</summary>
    public static TaxonomyHit? First(IReadOnlyList<TaxonomyItem> items, string? text) => Find(items, text).FirstOrDefault();

    /// <summary>Цитата из исходного текста: предложение (до точки или перевода строки), не длиннее 160 символов.</summary>
    public static string Quote(string text, int index, int length)
    {
        var start = index;
        while (start > 0 && text[start - 1] is not ('.' or '\n' or ';' or '!' or '?') && index - start < 80)
        {
            start--;
        }

        var end = Math.Min(text.Length, index + length);
        while (end < text.Length && text[end] is not ('.' or '\n' or ';' or '!' or '?') && end - start < 160)
        {
            end++;
        }

        // Обрезано посреди предложения — по границе слова, а не посреди слова.
        if (end < text.Length && text[end] is not ('.' or '\n' or ';' or '!' or '?') && text.LastIndexOf(' ', end - 1, end - index) is var space and > 0)
        {
            end = Math.Max(space, index + length);
        }

        return text[start..end].Trim(' ', ',', '-', '–', '•', '\t', '\r');
    }

    // ---------- Близость (переносимость опыта), 0–1 ----------

    /// <summary>
    /// Близость товаров: тот же — 1; FMCG «в целом» и продукты питания — к любой еде 0,9; внутри продуктов питания — 0,85 (напитки — 0,8);
    /// еда и непродовольственные FMCG (бытовая химия, косметика) — 0,6; табак и алкоголь к FMCG — 0,65; фармацевтика — 0,45; товары длительного
    /// пользования — 0,3; промышленность, стройка, авто, услуги — 0,15. Таблица симметрична.
    /// </summary>
    public static decimal ProductSimilarity(string a, string b)
    {
        if (a == b)
        {
            return 1m;
        }

        var pa = Product(a);
        var pb = Product(b);
        if (pa is null || pb is null)
        {
            return 0.3m;
        }

        if (pa.Group == pb.Group)
        {
            if (pa.Group == Food)
            {
                if (a is "food" or "fmcg" || b is "food" or "fmcg")
                {
                    return 0.9m;
                }

                return a == "beverages" || b == "beverages" ? 0.8m : 0.85m;
            }

            return pa.Group == Services ? 0.3m : 0.75m;
        }

        return (Sector(pa.Group), Sector(pb.Group)) switch
        {
            var (x, y) when Pair(x, y, "fmcg", NonFood) => a == "fmcg" || b == "fmcg" ? 0.8m : 0.6m,
            var (x, y) when Pair(x, y, "fmcg", TobaccoAlcohol) => 0.65m,
            var (x, y) when Pair(x, y, NonFood, TobaccoAlcohol) => 0.55m,
            var (x, y) when Pair(x, y, "fmcg", Pharma) || Pair(x, y, NonFood, Pharma) => 0.45m,
            var (x, y) when Pair(x, y, "fmcg", Durable) || Pair(x, y, NonFood, Durable) => 0.3m,
            var (x, y) when Pair(x, y, Industrial, Construction) => 0.5m,
            var (x, y) when Pair(x, y, Durable, Auto) => 0.4m,
            _ => 0.15m,
        };

        static string Sector(string group) => group == Food ? "fmcg" : group;
        static bool Pair(string x, string y, string p, string q) => (x == p && y == q) || (x == q && y == p);
    }

    /// <summary>
    /// Близость каналов: тот же — 1; внутри «розницы» (торговые точки, дистрибьюторы, сети, HoReCa, аптеки) — 0,7–0,85; розница и конечные
    /// покупатели — 0,45; розница и онлайн — 0,4; розница и предприятия (B2B) — 0,2.
    /// </summary>
    public static decimal ChannelSimilarity(string a, string b)
    {
        if (a == b)
        {
            return 1m;
        }

        static bool Pair(string x, string y, string p, string q) => (x == p && y == q) || (x == q && y == p);
        if (Pair(a, b, "retail_outlets", "wholesale_distribution") || Pair(a, b, "retail_outlets", "key_accounts") || Pair(a, b, "wholesale_distribution", "key_accounts"))
        {
            return 0.85m;
        }

        var ga = Channels.FirstOrDefault(c => c.Code == a)?.Group;
        var gb = Channels.FirstOrDefault(c => c.Code == b)?.Group;
        if (ga == "retail" && gb == "retail")
        {
            return 0.7m;
        }

        return (ga, gb) switch
        {
            ("retail", "b2c") or ("b2c", "retail") => 0.45m,
            ("retail", "online") or ("online", "retail") or ("b2c", "online") or ("online", "b2c") => 0.4m,
            ("b2b", "online") or ("online", "b2b") => 0.3m,
            ("b2c", "b2b") or ("b2b", "b2c") => 0.3m,
            _ => 0.2m,
        };
    }

    /// <summary>Близость моделей работы: та же — 1; маршрут и продажи по телефону — 0,45; маршрут и продажи в зале — 0,4; маршрут и длинный цикл B2B — 0,2.</summary>
    public static decimal ModelSimilarity(string a, string b)
    {
        if (a == b)
        {
            return 1m;
        }

        static bool Pair(string x, string y, string p, string q) => (x == p && y == q) || (x == q && y == p);
        return Pair(a, b, "field_route", "telesales") ? 0.45m
            : Pair(a, b, "field_route", "counter_retail") ? 0.4m
            : Pair(a, b, "telesales", "counter_retail") ? 0.5m
            : Pair(a, b, "long_cycle_b2b", "telesales") ? 0.4m
            : 0.2m;
    }

    /// <summary>
    /// Насколько опыт в роли кандидата засчитывается в опыт для роли вакансии (0–1). Внутри продаж опыт переносится частично (агент → супервайзер —
    /// 0,6: работу знает, а управление проверяется отдельно); вне семейства ролей — почти не засчитывается.
    /// </summary>
    public static decimal RoleRelevance(string vacancyRole, string candidateRole)
    {
        if (vacancyRole == candidateRole)
        {
            return 1m;
        }

        return (vacancyRole, candidateRole) switch
        {
            (SalesAgent, SalesSupervisor) or (SalesAgent, SalesHead) => 0.8m,
            (SalesAgent, SalesManager) => 0.7m,
            (SalesAgent, Merchandiser) => 0.6m,
            (SalesAgent, RetailSeller) => 0.3m,
            (SalesSupervisor, SalesHead) => 0.9m,
            (SalesSupervisor, SalesAgent) or (SalesSupervisor, SalesManager) => 0.6m,
            (SalesSupervisor, Merchandiser) => 0.4m,
            (SalesSupervisor, RetailSeller) => 0.2m,
            (SalesManager, SalesAgent) or (SalesManager, SalesSupervisor) or (SalesManager, SalesHead) => 0.7m,
            (SalesManager, RetailSeller) => 0.4m,
            (SalesManager, Merchandiser) => 0.3m,
            (SalesHead, SalesSupervisor) => 0.7m,
            (SalesHead, SalesManager) => 0.5m,
            (SalesHead, SalesAgent) => 0.3m,
            (Merchandiser, SalesAgent) => 0.7m,
            (Marketer, SalesManager) or (Marketer, SalesHead) => 0.3m,
            (Hr, _) or (Accountant, _) or (SysAdmin, _) or (Marketer, _) => 0.05m,
            _ when IsSales(vacancyRole) && IsSales(candidateRole) => 0.5m,
            _ when IsSales(vacancyRole) => 0.1m,
            _ => 0.1m,
        };
    }
}
