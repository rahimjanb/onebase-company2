namespace OneBase.Application.Security;

/// <summary>
/// Роли OneBase: администратор, директор, рядовой сотрудник и по роли на каждый отдел. Создаются при запуске, если их нет.
/// Назначить роль может только тот, у кого есть все её права, — так директор не выдаст себе права администратора.
/// </summary>
public static class SystemRoles
{
    public const string Admin = "Администратор";

    /// <summary>Прежнее название роли администратора — переименовывается при запуске.</summary>
    public const string LegacyAdmin = "Admin";

    public const string Director = "Директор";

    /// <summary>
    /// Администратор данных продаж: файлы отдела продаж и AI Data Manager (отчёты → планы, цели, дилеры — с подтверждением).
    /// Без пользователей, интеграций, настроек AI и разделов аналитики.
    /// </summary>
    public const string DataAdmin = "Админ 2";

    /// <summary>
    /// Рядовой сотрудник: главная — «Мой день» (рабочее время из Verifix, свои задачи, календарь, документы, AI-план). Отдел у роли не задан —
    /// выбирается в карточке пользователя.
    /// </summary>
    public const string EmployeeRole = "Сотрудник";

    /// <summary>
    /// Кладовщик склада снабжения: каталог, остатки, приход, выдача, списание, инвентаризация; свои заявки. Отдел у роли не задан —
    /// выбирается в карточке пользователя. Утверждать закупки и менять утверждённые цены не может.
    /// </summary>
    public const string WarehouseRole = "Кладовщик";

    /// <summary>
    /// Лаборатория: контроль качества сырья — проверка документов и показателей партий, пробы, спецификации; видит склад и партии. Допускать
    /// и браковать партии может только назначенный в настройках качества. Отдел — в карточке пользователя.
    /// </summary>
    public const string LabRole = "Лаборатория";

    /// <summary>Технолог: рецептуры и их версии, просмотр заданий на выпуск и аналитики производства. Отдел — в карточке пользователя.</summary>
    public const string TechnologistRole = "Технолог";

    /// <summary>Оператор производства: ввод сменных отчётов (замесы, выпечка, брак, упаковка); рецептуры, нормы и задания не меняет. Отдел — в карточке пользователя.</summary>
    public const string OperatorRole = "Оператор производства";

    /// <summary>Роль отдела «Производство».</summary>
    public const string ProductionRole = "Производство";

    /// <summary>
    /// Аналитик закупок: создаёт заявки на закупку сырья и согласует их на шаге «аналитик» (маршрут сырья — «Настройки → Отделы → Снабжение»);
    /// видит все отправленные заявки, склад и производство — для оценки потребности. Отдел — в карточке пользователя.
    /// </summary>
    public const string AnalystRole = "Аналитик";

    /// <summary>
    /// Раздел «Продажи» OneBase по своим регионам: РМ и супервайзер продаж. Регионы выбираются в окне пользователя (обязательно) — охват
    /// продаж (Sales.Access): в разделе видны только данные этих регионов.
    /// </summary>
    public const string SalesRm = "РМ";

    public const string SalesSupervisor = "Супервайзер продаж";

    /// <summary>Руководитель продаж: CRM целиком — все клиенты и сделки, менеджеры, справочники CRM.</summary>
    public const string SalesHead = "Руководитель продаж";

    /// <summary>Сервисный инженер: свои заявки, выезды и запчасти; заявки без инженера может взять на себя; остатки товаров — просмотр.</summary>
    public const string ServiceEngineerRole = "Сервисный инженер";

    /// <summary>Руководитель сервиса: все заявки, назначение инженеров, интервалы планового ТО; сам тоже инженер.</summary>
    public const string ServiceHeadRole = "Руководитель сервиса";

    public sealed record Definition(string Name, string Description, string? DepartmentCode, IReadOnlyList<string> Permissions);

    /// <summary>Общее для сотрудников отделов: консультант, файлы, задачи и свои заявки на закупку.</summary>
    private static readonly string[] Employee =
        [Permissions.AgentsRun, Permissions.FilesRead, Permissions.FilesWrite, Permissions.WorkTasks, Permissions.ProcurementRequest];

    /// <summary>Роли, у которых есть свои заявки на закупку (Employee) — для прав существующих баз.</summary>
    private static readonly string[] RequestRoles = [EmployeeRole, "Продажи", "Финансы", "HR", "Производство", "Снабжение", "Маркетинг"];

    public static readonly IReadOnlyList<Definition> All =
    [
        new(Admin, "Полный доступ: все данные, пользователи и роли, интеграции и настройки AI.", null, Permissions.All),
        new(Director, "Все данные отделов, консультант, журнал аудита, пользователи и роли. Интеграции и настройки AI — у администратора.", null,
        [
            Permissions.UsersManage, Permissions.SalesRead, Permissions.SalesExport, Permissions.FinanceRead, Permissions.HrRead, Permissions.FilesRead,
            Permissions.FilesWrite, Permissions.FilesReadAll,
            Permissions.AgentsRun, Permissions.ApprovalsDecide, Permissions.AuditRead, Permissions.WorkTasks,
            Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementSettings, Permissions.HrRecruitmentRead,
            Permissions.CrmUse, Permissions.CrmManage, Permissions.GoodsRead, Permissions.GoodsManage, Permissions.ServiceUse, Permissions.ServiceManage,
            Permissions.FinancePlan, Permissions.IssuesUse, Permissions.IssuesManage,
        ]),
        new(DataAdmin, "Файлы отдела продаж и AI Data Manager: загрузка отчётов, изменение планов, целей и дилеров регионов с подтверждением. "
                       + "В «Настройках» — только AI Data Manager.", "sales",
            [Permissions.FilesRead, Permissions.FilesWrite, Permissions.DataManage]),
        new(EmployeeRole, "Рядовой сотрудник: «Мой день», свои задачи, календарь, файлы своего отдела, консультант. Отдел — в карточке пользователя.", null,
            Employee),
        new("Продажи", "Сотрудник отдела продаж: CRM (свои клиенты и сделки), остатки товаров, сервисные заявки клиентов, раздел «Продажи», консультант, файлы.", "sales",
            [Permissions.CrmUse, Permissions.GoodsRead, Permissions.ServiceUse, Permissions.SalesRead, Permissions.SalesExport, .. Employee]),
        new("Финансы", "Сотрудник финансового отдела: оплаты и продажи, план (бюджет, платёжный календарь, кредиты, наличные), вопросы руководства, консультант, файлы.", "finance",
            [Permissions.FinanceRead, Permissions.FinancePlan, Permissions.IssuesUse, Permissions.SalesRead, Permissions.SalesExport, .. Employee]),
        new("HR", "Сотрудник HR: кадровые данные, подбор персонала (заявки, вакансии, кандидаты), консультант, файлы.", "hr",
            [Permissions.HrRead, Permissions.HrRecruitmentRead, Permissions.HrRecruitmentManage, .. Employee]),
        new(ProductionRole, "Сотрудник производства: задания на выпуск (создать, выпустить, закрыть), рецептуры и расход сырья — просмотр; остатки и продажи товаров (раздел «Продажи»), консультант, файлы.", "production",
            [Permissions.SalesRead, Permissions.SalesExport, Permissions.ProductionRead, Permissions.ProductionManage, .. Employee]),
        new("Снабжение", "Сотрудник снабжения: все заявки на закупку и их обработка, товары (остатки, закупочные цены, минимумы, план закупок, пересчёт склада), консультант, файлы.", "supply",
            [Permissions.SalesRead, Permissions.SalesExport, Permissions.ProcurementRead, Permissions.ProcurementManage, Permissions.GoodsRead, Permissions.GoodsManage, .. Employee]),
        new("Маркетинг", "Сотрудник маркетинга: продажи, ассортимент и клиенты (раздел «Продажи»), консультант, файлы.", "marketing", [Permissions.SalesRead, Permissions.SalesExport, .. Employee]),
        new(WarehouseRole, "Склад снабжения: каталог, остатки, приход, выдача отделам и по заявкам, списание, инвентаризация; консультант, файлы.", null,
            [Permissions.ProcurementWarehouse, .. Employee]),
        new(LabRole, "Контроль качества сырья: проверка документов и показателей партий, пробы, спецификации материалов; склад и партии — просмотр; консультант, файлы.", null,
            [Permissions.QualityCheck, .. Employee]),
        new(AnalystRole, "Закупка сырья: заявки на сырьё и их согласование на шаге «аналитик»; все заявки, склад и производство — просмотр; консультант, файлы.", null,
            [Permissions.ProcurementRead, Permissions.ProductionRead, .. Employee]),
        new(TechnologistRole, "Рецептуры: состав продукции, нормы и потери, версии; задания на выпуск и расход сырья — просмотр; консультант, файлы.", null,
            [Permissions.ProductionRecipes, Permissions.ProductionRead, .. Employee]),
        new(OperatorRole, "Ввод сменных отчётов производства: фактические замесы, выпечка, брак по этапам, упаковка, закрытие смены; рецептуры и задания — просмотр; консультант, файлы.", null,
            [Permissions.ProductionOperate, Permissions.ProductionRead, .. Employee]),
        new(SalesRm, "Региональный менеджер: раздел «Продажи» по своим регионам (выбираются в окне пользователя) — СВР, ТП, магазины, продажи, планы и KPI; консультант, файлы.",
            "sales", [Permissions.SalesRead, .. Employee]),
        new(SalesSupervisor, "Супервайзер продаж: раздел «Продажи» по своим регионам (выбираются в окне пользователя) — ТП региона, магазины, продажи, планы и KPI; консультант, файлы.",
            "sales", [Permissions.SalesRead, .. Employee]),
        new(SalesHead, "Руководитель продаж: CRM целиком — все клиенты и сделки, назначение менеджеров, справочники CRM, KPI и планы менеджеров; товары и план закупок; сервисные заявки; вопросы руководства; раздел «Продажи», консультант, файлы.",
            "sales", [Permissions.CrmUse, Permissions.CrmManage, Permissions.GoodsRead, Permissions.GoodsManage, Permissions.ServiceUse, Permissions.IssuesUse, Permissions.SalesRead,
                Permissions.SalesExport, .. Employee]),
        new(ServiceHeadRole, "Руководитель сервиса: все сервисные заявки, назначение инженеров, выезды и запчасти, плановое ТО оборудования; CRM (клиенты и оборудование), остатки товаров, вопросы руководства, консультант, файлы.", null,
            [Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage, Permissions.CrmUse, Permissions.GoodsRead, Permissions.IssuesUse, .. Employee]),
        new(ServiceEngineerRole, "Сервисный инженер: свои заявки, выезды и запчасти, заявки без инженера; план ТО, остатки товаров, консультант, файлы.", null,
            [Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.GoodsRead, .. Employee]),
    ];

    /// <summary>
    /// Права, которые добавляются уже созданным ролям при запуске (права ролей иначе задаются только при создании):
    /// так новые возможности доходят до существующих баз. Только добавление — снятые вручную права вернутся.
    /// </summary>
    public static readonly IReadOnlyList<(string Role, string Permission)> Upgrades =
    [
        // Выгрузки Excel «Продаж» стали отдельным правом — у кого был раздел «Продажи», у того выгрузки остаются.
        (Director, Permissions.SalesExport),
        ("Продажи", Permissions.SalesExport),
        ("Финансы", Permissions.SalesExport),
        (ProductionRole, Permissions.SalesExport),
        ("Снабжение", Permissions.SalesExport),
        ("Маркетинг", Permissions.SalesExport),
        (Director, Permissions.FilesReadAll),
        // «Задачи» стали отдельным правом (раньше их видели все с общими разделами) — у кого раздел был, у того и остаётся.
        (Director, Permissions.WorkTasks),
        ("Продажи", Permissions.WorkTasks),
        ("Финансы", Permissions.WorkTasks),
        ("HR", Permissions.WorkTasks),
        ("Производство", Permissions.WorkTasks),
        ("Снабжение", Permissions.WorkTasks),
        ("Маркетинг", Permissions.WorkTasks),
        // «Заявки» (снабжение): свои заявки — всем ролям отделов, все заявки и обработка — снабжению, категории — директору.
        .. RequestRoles.Select(r => (r, Permissions.ProcurementRequest)),
        (Director, Permissions.ProcurementRequest),
        (Director, Permissions.ProcurementRead),
        (Director, Permissions.ProcurementSettings),
        ("Снабжение", Permissions.ProcurementRead),
        ("Снабжение", Permissions.ProcurementManage),
        // «Производство» (этапы 5–6): задания на выпуск — отделу производства; рецептуры и расход — смотрят директор и снабжение.
        (ProductionRole, Permissions.ProductionRead),
        (ProductionRole, Permissions.ProductionManage),
        (Director, Permissions.ProductionRead),
        ("Снабжение", Permissions.ProductionRead),
        // Подбор персонала (HR Recruitment, этап 2): HR ведёт подбор, директор видит.
        ("HR", Permissions.HrRecruitmentRead),
        ("HR", Permissions.HrRecruitmentManage),
        (Director, Permissions.HrRecruitmentRead),
        // Офферы (доска подбора): утверждает HR или директор; руководителю отдела право выдают отдельно.
        ("HR", Permissions.HrRecruitmentOffers),
        (Director, Permissions.HrRecruitmentOffers),
        // «Аналитик» (OneBase Intelligence) по умолчанию — только директору (раздел и управление каталогом). Остальным его открывают в окне
        // пользователя: раздел «Аналитик» (UserSections). Данные в нём — по остальным правам и области продаж пользователя.
        (Director, Permissions.AnalytikUse),
        (Director, Permissions.AnalytikManage),
        // CRM: менеджеры продаж ведут своих клиентов и сделки, директор — все и справочники.
        ("Продажи", Permissions.CrmUse),
        (Director, Permissions.CrmUse),
        (Director, Permissions.CrmManage),
        // «Товары» (склад и закупки по 1С): продажи смотрят, снабжение, руководитель продаж и директор ведут.
        ("Продажи", Permissions.GoodsRead),
        ("Снабжение", Permissions.GoodsRead),
        ("Снабжение", Permissions.GoodsManage),
        (SalesHead, Permissions.GoodsRead),
        (SalesHead, Permissions.GoodsManage),
        (Director, Permissions.GoodsRead),
        (Director, Permissions.GoodsManage),
        // «Сервис»: продажи принимают обращения клиентов, директор ведёт всё. Инженеры и руководитель сервиса — свои роли.
        ("Продажи", Permissions.ServiceUse),
        (SalesHead, Permissions.ServiceUse),
        (Director, Permissions.ServiceUse),
        (Director, Permissions.ServiceManage),
        // «Финансы: план»: бюджет, платёжный календарь, кредиты, наличные расходы — финансы и директор.
        ("Финансы", Permissions.FinancePlan),
        (Director, Permissions.FinancePlan),
        // «Управление» (вопросы руководства и утренняя сводка): директор ведёт все вопросы, руководители продаж и сервиса и финансы — участвуют.
        (Director, Permissions.IssuesUse),
        (Director, Permissions.IssuesManage),
        (SalesHead, Permissions.IssuesUse),
        (ServiceHeadRole, Permissions.IssuesUse),
        ("Финансы", Permissions.IssuesUse),
    ];

    /// <summary>Права, с которыми виден раздел «Настройки»; без них раздел скрыт.</summary>
    public static readonly IReadOnlyList<string> SettingsPermissions =
        [Permissions.UsersManage, Permissions.IntegrationsManage, Permissions.AiSettingsManage, Permissions.DataManage, Permissions.SalesManage, Permissions.LogsRead,
            Permissions.TelegramManage, Permissions.ProcurementSettings];

    /// <summary>Порядок ролей в списках: администратор, директор, отделы.</summary>
    public static int OrderOf(string name)
    {
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i].Name == name)
            {
                return i;
            }
        }

        return All.Count;
    }

    /// <summary>Подписи прав для интерфейса.</summary>
    public static readonly IReadOnlyDictionary<string, string> PermissionLabels = new Dictionary<string, string>
    {
        [Permissions.UsersManage] = "Пользователи и роли",
        [Permissions.IntegrationsManage] = "Интеграции",
        [Permissions.AiSettingsManage] = "Настройки AI",
        [Permissions.DataManage] = "AI Data Manager: изменение данных по отчётам",
        [Permissions.LogsRead] = "Журнал ошибок",
        [Permissions.SalesRead] = "Продажи",
        [Permissions.SalesManage] = "Продажи: настройки и синхронизация",
        [Permissions.SalesExport] = "Продажи: выгрузки Excel",
        [Permissions.CrmUse] = "CRM",
        [Permissions.CrmManage] = "CRM: все клиенты, менеджеры и справочники",
        [Permissions.GoodsRead] = "Товары: остатки и план закупок",
        [Permissions.GoodsManage] = "Товары: цены, минимумы, пересчёт склада",
        [Permissions.ServiceUse] = "Сервис: заявки и план ТО",
        [Permissions.ServiceEngineer] = "Сервис: инженер (свои заявки и выезды)",
        [Permissions.ServiceManage] = "Сервис: все заявки, инженеры, интервалы ТО",
        [Permissions.IssuesUse] = "Управление: вопросы и утренняя сводка",
        [Permissions.IssuesManage] = "Управление: все вопросы, ответственные, закрытие",
        [Permissions.FinanceRead] = "Финансы",
        [Permissions.FinancePlan] = "Финансы: план (бюджет, календарь платежей, кредиты, наличные)",
        [Permissions.HrRead] = "HR",
        [Permissions.FilesRead] = "Файлы: просмотр",
        [Permissions.FilesWrite] = "Файлы: загрузка",
        [Permissions.AgentsRun] = "AI-консультант",
        [Permissions.ApprovalsDecide] = "Подтверждение действий AI",
        [Permissions.AuditRead] = "Журнал аудита",
        [Permissions.TelegramManage] = "Telegram: аккаунты и AI-агент",
        [Permissions.TelegramCampaigns] = "Рассылки в Telegram",
        [Permissions.WorkTasks] = "Задачи отделов",
        [Permissions.ProcurementRequest] = "Заявки: свои заявки на закупку",
        [Permissions.ProcurementRead] = "Заявки: все заявки компании",
        [Permissions.ProcurementManage] = "Снабжение: обработка заявок",
        [Permissions.ProcurementSettings] = "Заявки: категории и правила закупок",
        [Permissions.ProcurementWarehouse] = "Склад снабжения: остатки, приход, выдача, списание",
        [Permissions.QualityCheck] = "Качество сырья: проверки партий и спецификации",
        [Permissions.ProductionRead] = "Производство: рецептуры, задания и расход — просмотр",
        [Permissions.ProductionManage] = "Производство: задания на выпуск",
        [Permissions.ProductionRecipes] = "Производство: рецептуры",
        [Permissions.HrRecruitmentRead] = "Подбор персонала: просмотр",
        [Permissions.HrRecruitmentManage] = "Подбор персонала: управление",
        [Permissions.HrRecruitmentHhContacts] = "Подбор персонала: открытие платных контактов HH",
        [Permissions.HrRecruitmentOffers] = "Подбор персонала: офферы — утвердить и отправить",
        [Permissions.ProductionOperate] = "Производство: ввод смены",
        [Permissions.AnalytikUse] = "Аналитик: панель, AI-аналитик, прогнозы и отчёты",
        [Permissions.AnalytikManage] = "Аналитик: каталог базы и журнал запросов",
    };
}
