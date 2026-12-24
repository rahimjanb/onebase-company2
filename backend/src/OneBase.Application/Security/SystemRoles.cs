namespace OneBase.Application.Security;

/// <summary>
/// Роли OneBase: администратор, директор, рядовой сотрудник и роли отделов (продажи, сервис, снабжение и склад, финансы, маркетинг).
/// Создаются при запуске, если их нет. Назначить роль может только тот, у кого есть все её права, — так директор не выдаст себе права
/// администратора. У роли с отделом отдел сотрудника — по роли.
/// </summary>
public static class SystemRoles
{
    public const string Admin = "Администратор";

    /// <summary>Прежнее название роли администратора — переименовывается при запуске.</summary>
    public const string LegacyAdmin = "Admin";

    public const string Director = "Директор";

    /// <summary>
    /// Рядовой сотрудник: главная — «Мой день» (свои задачи, календарь, документы, AI-план). Отдел у роли не задан —
    /// выбирается в карточке пользователя.
    /// </summary>
    public const string EmployeeRole = "Сотрудник";

    /// <summary>Кладовщик: склад снабжения (остатки, приход, выдача, инвентаризация), пересчёт склада в «Товарах»; свои заявки.</summary>
    public const string WarehouseRole = "Кладовщик";

    /// <summary>
    /// Аналитик закупок сырья: шаг «аналитик» маршрута сырья (категории «Сырьё»). В этой компании роль не создаётся — категорий сырья нет;
    /// название нужно маршруту заявок, если роль заведут вручную.
    /// </summary>
    public const string AnalystRole = "Аналитик";

    /// <summary>
    /// Раздел «Продажи» (Linko) по своим регионам: РМ и супервайзер продаж. Модуль продаж Linko здесь выключен, роли не создаются;
    /// названия нужны охвату продаж (Sales.Access), если модуль включат.
    /// </summary>
    public const string SalesRm = "РМ";

    public const string SalesSupervisor = "Супервайзер продаж";

    /// <summary>Руководитель продаж (коммерческий директор): CRM целиком — все клиенты и сделки, менеджеры, справочники, KPI и планы.</summary>
    public const string SalesHead = "Руководитель продаж";

    /// <summary>Менеджер по оборудованию: свои клиенты и сделки по оборудованию, сервисные заявки клиентов.</summary>
    public const string EquipmentManager = "Менеджер по оборудованию";

    /// <summary>Менеджер по клипсам и петлям: свои клиенты, отгрузки расходников, оплаты и запросы.</summary>
    public const string ClipsManager = "Менеджер по клипсам и петлям";

    /// <summary>Менеджер по запчастям: свои клиенты и запросы, товары (цены, минимумы, план закупок), сервисные заявки.</summary>
    public const string PartsManager = "Менеджер по запчастям";

    /// <summary>Менеджер по сырью (курица): партии сырья и свои клиенты.</summary>
    public const string RawManager = "Менеджер по сырью";

    /// <summary>Финансист: факт 1С, план (бюджет, платёжный календарь, кредиты, наличные); финансист маршрута заявок по умолчанию.</summary>
    public const string FinanceRole = "Финансы";

    /// <summary>Бухгалтер и касса: факт 1С, план и наличные, остатки товаров.</summary>
    public const string AccountantRole = "Бухгалтер";

    /// <summary>Снабжение: заявки на закупку и их обработка, товары и план закупок.</summary>
    public const string SupplyRole = "Снабжение";

    /// <summary>Маркетинг и сайт: клиенты в CRM (свои лиды), консультант, файлы.</summary>
    public const string MarketingRole = "Маркетинг";

    /// <summary>Сервисный инженер: свои заявки, выезды и запчасти; заявки без инженера может взять на себя; остатки товаров — просмотр.</summary>
    public const string ServiceEngineerRole = "Сервисный инженер";

    /// <summary>Руководитель сервиса: все заявки, назначение инженеров, интервалы планового ТО; сам тоже инженер.</summary>
    public const string ServiceHeadRole = "Руководитель сервиса";

    public sealed record Definition(string Name, string Description, string? DepartmentCode, IReadOnlyList<string> Permissions);

    /// <summary>Общее для сотрудников отделов: консультант, файлы, задачи и свои заявки на закупку.</summary>
    private static readonly string[] Employee =
        [Permissions.AgentsRun, Permissions.FilesRead, Permissions.FilesWrite, Permissions.WorkTasks, Permissions.ProcurementRequest];

    /// <summary>Роли, у которых есть свои заявки на закупку (Employee) — для прав существующих баз.</summary>
    private static readonly string[] RequestRoles =
    [
        EmployeeRole, SalesHead, EquipmentManager, ClipsManager, PartsManager, RawManager, FinanceRole, AccountantRole, SupplyRole, WarehouseRole,
        MarketingRole, ServiceHeadRole, ServiceEngineerRole,
    ];

    /// <summary>Продавцы: свои клиенты и сделки, вопросы руководства, консультант, файлы, задачи, свои заявки.</summary>
    private static readonly string[] Seller = [Permissions.CrmUse, Permissions.CrmCost, Permissions.GoodsRead, Permissions.IssuesUse, .. Employee];

    public static readonly IReadOnlyList<Definition> All =
    [
        new(Admin, "Полный доступ: все данные, пользователи и роли, интеграции и настройки AI.", null, Permissions.All),
        new(Director, "Руководитель компании: все данные отделов, CRM и справочники, товары, сервис, финансы и план, заявки и их согласование, "
                      + "вопросы руководства, аналитик, журнал аудита, пользователи и роли. Интеграции и настройки AI — у администратора.", null,
        [
            Permissions.UsersManage, Permissions.FinanceRead, Permissions.FinancePlan, Permissions.FilesRead, Permissions.FilesWrite, Permissions.FilesReadAll,
            Permissions.AgentsRun, Permissions.ApprovalsDecide, Permissions.AuditRead, Permissions.WorkTasks,
            Permissions.ProcurementRequest, Permissions.ProcurementRead, Permissions.ProcurementSettings,
            Permissions.ProcurementWorkflow, Permissions.ProcurementTerms, Permissions.ProcurementAssign, Permissions.ProcurementFinance,
            Permissions.CrmUse, Permissions.CrmManage, Permissions.CrmCost, Permissions.GoodsRead, Permissions.GoodsManage, Permissions.ServiceUse,
            Permissions.ServiceManage,
            Permissions.ServiceCash, Permissions.IssuesUse, Permissions.IssuesManage, Permissions.AnalytikUse, Permissions.AnalytikManage,
            Permissions.FinAgentUse, Permissions.FinAgentApprove, Permissions.FinAgentManage,
        ]),
        new(SalesHead, "Коммерческий директор: CRM целиком — все клиенты и сделки, назначение менеджеров, справочники, KPI и планы менеджеров; "
                       + "товары и план закупок; сервисные заявки клиентов; вопросы руководства; консультант, файлы.", "sales",
            [Permissions.CrmManage, Permissions.GoodsManage, Permissions.ServiceUse, .. Seller]),
        new(EquipmentManager, "Продажа оборудования: свои клиенты, сделки и установленное оборудование, сервисные заявки клиентов, остатки товаров, "
                              + "вопросы руководства; консультант, файлы.", "sales",
            [Permissions.ServiceUse, .. Seller]),
        new(ClipsManager, "Продажа клипс и петель: свои клиенты, отгрузки, оплаты и долги, запросы на расходники, остатки товаров, вопросы руководства; "
                          + "консультант, файлы.", "sales",
            Seller),
        new(PartsManager, "Продажа запчастей: свои клиенты и запросы, товары (цены, минимумы, план закупок), сервисные заявки клиентов, "
                          + "вопросы руководства; консультант, файлы.", "sales",
            [Permissions.GoodsManage, Permissions.ServiceUse, .. Seller]),
        new(RawManager, "Продажа сырья (курица): свои клиенты, партии сырья, отгрузки и оплаты, вопросы руководства; консультант, файлы.", "sales",
            Seller),
        new(ServiceHeadRole, "Руководитель сервиса: все сервисные заявки, назначение инженеров, выезды и запчасти, плановое ТО оборудования; "
                             + "клиенты и оборудование в CRM, остатки товаров, вопросы руководства; консультант, файлы.", "service",
            [Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.ServiceManage, Permissions.CrmUse, Permissions.CrmCost, Permissions.GoodsRead,
                Permissions.IssuesUse, .. Employee]),
        new(ServiceEngineerRole, "Сервисный инженер: свои заявки, выезды и запчасти, заявки без инженера; план ТО, остатки товаров, вопросы руководства; "
                                 + "консультант, файлы.", "service",
            [Permissions.ServiceUse, Permissions.ServiceEngineer, Permissions.GoodsRead, Permissions.IssuesUse, .. Employee]),
        new(SupplyRole, "Снабжение: все заявки на закупку и их обработка, назначение ответственных, товары (остатки, закупочные цены, минимумы, "
                        + "план закупок, пересчёт склада), вопросы руководства; консультант, файлы.", "supply",
            [Permissions.ProcurementRead, Permissions.ProcurementManage, Permissions.ProcurementAssign, Permissions.GoodsRead, Permissions.GoodsManage,
                Permissions.IssuesUse, .. Employee]),
        new(WarehouseRole, "Склад: остатки, приход, выдача отделам и по заявкам, списание, инвентаризация; пересчёт склада в «Товарах»; "
                           + "вопросы руководства; консультант, файлы.", "supply",
            [Permissions.ProcurementWarehouse, Permissions.GoodsRead, Permissions.GoodsCount, Permissions.IssuesUse, .. Employee]),
        new(FinanceRole, "Финансы: оплаты и расходы по 1С, план (бюджет, платёжный календарь, кредиты, наличные), согласование заявок на шаге "
                         + "финансиста, финансы закупок, AI-финансист (документы через Telegram, подтверждение операций), вопросы руководства; "
                         + "консультант, файлы.", "finance",
            [Permissions.FinanceRead, Permissions.FinancePlan, Permissions.ProcurementFinance, Permissions.FinAgentUse, Permissions.FinAgentApprove,
                Permissions.IssuesUse, .. Employee]),
        new(AccountantRole, "Бухгалтерия и касса: оплаты и расходы по 1С, наличные и план, касса сервиса (оплаты по сервисным заявкам, возвраты), "
                            + "остатки товаров, вопросы руководства; консультант, файлы.",
            "finance",
            [Permissions.FinanceRead, Permissions.FinancePlan, Permissions.ServiceUse, Permissions.ServiceCash, Permissions.GoodsRead, Permissions.FinAgentUse,
                Permissions.IssuesUse, .. Employee]),
        new(MarketingRole, "Маркетинг и сайт: клиенты и лиды в CRM, вопросы руководства; консультант, файлы.", "marketing",
            [Permissions.CrmUse, Permissions.CrmCost, Permissions.IssuesUse, .. Employee]),
        new(EmployeeRole, "Рядовой сотрудник: «Мой день», свои задачи, календарь, файлы своего отдела, консультант. Отдел — в карточке пользователя.", null,
            Employee),
    ];

    /// <summary>
    /// Права, которые добавляются уже созданным ролям при запуске (права ролей иначе задаются только при создании):
    /// так новые возможности доходят до существующих баз. Каждое добавление применяется к роли один раз (RoleUpgrade): право, снятое
    /// потом в редакторе ролей, не возвращается.
    /// </summary>
    public static readonly IReadOnlyList<(string Role, string Permission)> Upgrades =
    [
        (Director, Permissions.FilesReadAll),
        (Director, Permissions.WorkTasks),
        // «Заявки» (снабжение): свои заявки — всем ролям отделов, все заявки и обработка — снабжению, категории — директору.
        .. RequestRoles.Select(r => (r, Permissions.ProcurementRequest)),
        (Director, Permissions.ProcurementRequest),
        (Director, Permissions.ProcurementRead),
        (Director, Permissions.ProcurementSettings),
        (SupplyRole, Permissions.ProcurementRead),
        (SupplyRole, Permissions.ProcurementManage),
        // «Аналитик» (OneBase Intelligence) по умолчанию — только директору (раздел и управление каталогом). Остальным его открывают в окне
        // пользователя: раздел «Аналитик» (UserSections). Данные в нём — по остальным правам пользователя.
        (Director, Permissions.AnalytikUse),
        (Director, Permissions.AnalytikManage),
        (Director, Permissions.CrmUse),
        (Director, Permissions.CrmManage),
        // «Товары» (склад и закупки по 1С): снабжение, руководитель продаж и директор ведут; кладовщик пересчитывает склад.
        (SupplyRole, Permissions.GoodsRead),
        (SupplyRole, Permissions.GoodsManage),
        (SalesHead, Permissions.GoodsRead),
        (SalesHead, Permissions.GoodsManage),
        (Director, Permissions.GoodsRead),
        (Director, Permissions.GoodsManage),
        (WarehouseRole, Permissions.GoodsRead),
        (WarehouseRole, Permissions.GoodsCount),
        (SalesHead, Permissions.ServiceUse),
        (Director, Permissions.ServiceUse),
        (Director, Permissions.ServiceManage),
        // Касса сервиса (оплаты по заявкам, возвраты) — бухгалтеру; директору — по умолчанию.
        (Director, Permissions.ServiceCash),
        (AccountantRole, Permissions.ServiceUse),
        (AccountantRole, Permissions.ServiceCash),
        (FinanceRole, Permissions.FinancePlan),
        (Director, Permissions.FinancePlan),
        // «Управление» (вопросы руководства и утренняя сводка): директор ведёт все вопросы, отделы участвуют.
        (Director, Permissions.IssuesUse),
        (Director, Permissions.IssuesManage),
        (SalesHead, Permissions.IssuesUse),
        (ServiceHeadRole, Permissions.IssuesUse),
        (FinanceRole, Permissions.IssuesUse),
        // «AI-финансист» (документы через бота Telegram): финансы присылают и подтверждают, бухгалтерия присылает, директор ещё и управляет.
        (FinanceRole, Permissions.FinAgentUse),
        (FinanceRole, Permissions.FinAgentApprove),
        (AccountantRole, Permissions.FinAgentUse),
        (Director, Permissions.FinAgentUse),
        (Director, Permissions.FinAgentApprove),
        (Director, Permissions.FinAgentManage),
        // Настраиваемые закупки: директор настраивает процессы и условия оплаты, назначает ответственных, видит финансы закупок;
        // снабжение назначает ответственных; финансы видят финансы закупок.
        (Director, Permissions.ProcurementWorkflow),
        (Director, Permissions.ProcurementTerms),
        (Director, Permissions.ProcurementAssign),
        (Director, Permissions.ProcurementFinance),
        (SupplyRole, Permissions.ProcurementAssign),
        (FinanceRole, Permissions.ProcurementFinance),
    ];

    /// <summary>Права, с которыми виден раздел «Настройки»; без них раздел скрыт.</summary>
    public static readonly IReadOnlyList<string> SettingsPermissions =
        [Permissions.UsersManage, Permissions.IntegrationsManage, Permissions.AiSettingsManage, Permissions.DataManage, Permissions.SalesManage, Permissions.LogsRead,
            Permissions.TelegramManage, Permissions.ProcurementSettings, Permissions.ProcurementWorkflow, Permissions.ProcurementTerms];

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
        [Permissions.CrmCost] = "CRM: себестоимость, маржа и закупка",
        [Permissions.GoodsRead] = "Товары: остатки и план закупок",
        [Permissions.GoodsManage] = "Товары: цены, минимумы, пересчёт склада",
        [Permissions.GoodsCount] = "Товары: пересчёт склада",
        [Permissions.ServiceUse] = "Сервис: заявки и план ТО",
        [Permissions.ServiceEngineer] = "Сервис: инженер (свои заявки и выезды)",
        [Permissions.ServiceManage] = "Сервис: все заявки, инженеры, интервалы ТО",
        [Permissions.ServiceCash] = "Сервис: касса (оплаты по заявкам, возвраты)",
        [Permissions.IssuesUse] = "Управление: вопросы и утренняя сводка",
        [Permissions.IssuesManage] = "Управление: все вопросы, ответственные, закрытие",
        [Permissions.FinanceRead] = "Финансы",
        [Permissions.FinancePlan] = "Финансы: план (бюджет, календарь платежей, кредиты, наличные)",
        [Permissions.FinAgentUse] = "AI-финансист: документы через Telegram",
        [Permissions.FinAgentApprove] = "AI-финансист: подтверждение операций",
        [Permissions.FinAgentManage] = "AI-финансист: бот, группы, юрлица и доступ",
        [Permissions.FilesRead] = "Файлы: просмотр",
        [Permissions.FilesWrite] = "Файлы: загрузка",
        [Permissions.FilesReadAll] = "Файлы: просмотр всех отделов",
        [Permissions.FilesManage] = "Файлы: все отделы и подключения Windows",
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
        [Permissions.ProcurementWorkflow] = "Закупки: типы, процессы, согласование, уведомления, автоматизация",
        [Permissions.ProcurementTerms] = "Закупки: условия оплаты, правила клиентов и поставщиков",
        [Permissions.ProcurementAssign] = "Закупки: назначение ответственных",
        [Permissions.ProcurementFinance] = "Закупки: финансы",
        [Permissions.QualityCheck] = "Качество сырья: проверки партий и спецификации",
        [Permissions.AnalytikUse] = "Аналитик: панель, AI-аналитик, прогнозы и отчёты",
        [Permissions.AnalytikManage] = "Аналитик: каталог базы и журнал запросов",
    };
}
