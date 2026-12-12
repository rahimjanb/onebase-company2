namespace OneBase.Application.Security;

/// <summary>Коды разрешений RBAC. Выдаются ролям и попадают в JWT как claim "perm".</summary>
public static class Permissions
{
    public const string UsersManage = "users.manage";
    public const string FilesRead = "files.read";
    public const string FilesWrite = "files.write";
    /// <summary>«Файлы отделов»: все отделы и подключения к Windows (создать, сменить пароль, отозвать). Только у администратора.</summary>
    public const string FilesManage = "files.manage";
    /// <summary>«Файлы»: просмотр файлов всех отделов (папки отделов — только чтение). У администратора и директора.</summary>
    public const string FilesReadAll = "files.read.all";
    public const string AgentsRun = "ai.agents.run";
    public const string ApprovalsDecide = "ai.approvals.decide";
    public const string AuditRead = "audit.read";
    public const string SalesRead = "sales.read";
    public const string SalesManage = "sales.manage";

    /// <summary>
    /// «Продажи»: выгрузки Excel (остатки, акт автозаказа, обзор первички) — только вместе с разделом «Продажи» и в пределах охвата
    /// пользователя (SalesScope): выгрузки по всей стране — только с охватом «вся организация».
    /// </summary>
    public const string SalesExport = "sales.export";
    public const string IntegrationsManage = "integrations.manage";

    /// <summary>Финансовые данные (оплаты и др.) — в том числе в ответах AI.</summary>
    public const string FinanceRead = "finance.read";

    /// <summary>
    /// «Финансы: план» — менять бюджет, платёжный календарь (плановые платежи, курсы), кредиты и займы, наличные расходы, направления групп
    /// номенклатуры. Смотреть план — с finance.read.
    /// </summary>
    public const string FinancePlan = "finance.plan";

    /// <summary>Кадровые данные — в том числе в ответах AI.</summary>
    public const string HrRead = "hr.read";

    /// <summary>«Настройки → AI»: провайдеры, ключи API, модели, агенты.</summary>
    public const string AiSettingsManage = "ai.settings.manage";

    /// <summary>
    /// AI Data Manager: загрузка отчётов, анализ через Claude, чтение данных продаж внутри раздела и подтверждение изменений данных OneBase
    /// (планы регионов, цели, дилеры и СВР регионов, P&L дилеров). Других прав на продажи не требует — роль «Админ 2» работает только им.
    /// </summary>
    public const string DataManage = "ai.data.manage";

    /// <summary>«Настройки → Журнал ошибок»: ошибки Linko, синхронизации и сервера. Только у администратора.</summary>
    public const string LogsRead = "system.logs.read";

    /// <summary>Telegram: аккаунты, AI-агент, доступ пользователей Telegram, журнал агента.</summary>
    public const string TelegramManage = "telegram.manage";

    /// <summary>Рассылки в Telegram: создание, запуск, пауза, отмена.</summary>
    public const string TelegramCampaigns = "telegram.campaigns";

    /// <summary>«Задачи»: задачи отделов и проекты (что из них видно — решает WorkTaskService по отделу и руководству), и в ответах AI.</summary>
    public const string WorkTasks = "work.tasks";

    /// <summary>«Заявки»: создавать заявки на закупку и видеть свои (руководитель отдела — и заявки своего отдела). Не раздел пользователя — есть у всех ролей отделов.</summary>
    public const string ProcurementRequest = "procurement.request";

    /// <summary>«Заявки»: все отправленные заявки компании (снабжение, директор). Черновики видит только инициатор.</summary>
    public const string ProcurementRead = "procurement.read";

    /// <summary>Снабжение: обработка заявок — передать директору на согласование, вернуть на доработку.</summary>
    public const string ProcurementManage = "procurement.manage";

    /// <summary>Настройки снабжения: категории закупок, допуск без повторного согласования.</summary>
    public const string ProcurementSettings = "procurement.settings";

    /// <summary>
    /// Склад снабжения (кладовщик): каталог, приход, выдача отделам и по заявкам, списание, инвентаризация; видит заявки, в которых есть
    /// часть «со склада». Утверждать закупки и менять цены не может.
    /// </summary>
    public const string ProcurementWarehouse = "procurement.warehouse";

    /// <summary>
    /// Контроль качества сырья (лаборатория): очередь проверок, проверка документов, показатели и пробы, спецификации материалов; видит
    /// склад и партии. Решение «допустить / забраковать» — не право, а назначение в настройках качества.
    /// </summary>
    public const string QualityCheck = "quality.check";

    /// <summary>«Производство»: рецептуры, задания на выпуск, расход сырья и аналитика производства — просмотр.</summary>
    public const string ProductionRead = "production.read";

    /// <summary>Задания на выпуск (мастер, руководитель производства): создать, выпустить, закрыть с фактическим выходом, отменить.</summary>
    public const string ProductionManage = "production.manage";

    /// <summary>Рецептуры (технолог): создать, править черновик, ввести версию в действие, архивировать.</summary>
    public const string ProductionRecipes = "production.recipes";

    /// <summary>Подбор персонала — просмотр: заявки на сотрудников, вакансии, кандидаты (персональные данные — только с этим правом).</summary>
    public const string HrRecruitmentRead = "hr.recruitment.read";

    /// <summary>Подбор персонала — управление: вакансии, кандидаты, резюме, этапы, согласия, решения по заявкам, дубли, срок хранения.</summary>
    public const string HrRecruitmentManage = "hr.recruitment.manage";

    /// <summary>
    /// Подбор персонала — открытие платных контактов HeadHunter («HeadHunter AI Search»): каждое открытие списывает контакт из услуги HH, только с
    /// подтверждением. По умолчанию — только администратору; руководителю HR выдаётся отдельно (у роли «HR» его нет).
    /// </summary>
    public const string HrRecruitmentHhContacts = "hr.recruitment.hh_contacts";

    /// <summary>
    /// Подбор персонала — офферы: утвердить и отправить кандидату предложение (должность, зарплата, срок ответа), отметить ответ. HR и директору
    /// по умолчанию; руководителю отдела выдаётся отдельно. AI-рекрутер офферы не утверждает.
    /// </summary>
    public const string HrRecruitmentOffers = "hr.recruitment.offers";

    /// <summary>Ввод смены (оператор производства): замесы, выпечка, брак по этапам, упаковка, закрыть смену. Рецептуры и нормы не меняет.</summary>
    public const string ProductionOperate = "production.operate";

    /// <summary>
    /// Раздел «Аналитик»: панель компании, AI-аналитик, аналитика отделов, прогнозы, риски, отчёты. Данные — только в пределах остальных прав
    /// пользователя (таблицы и показатели отдела без его права не видны, продажи — в пределах области продаж).
    /// </summary>
    public const string AnalytikUse = "analytik.use";

    /// <summary>Управление Аналитиком: каталог базы и описания таблиц, журнал запросов всех пользователей, запуск фоновых задач.</summary>
    public const string AnalytikManage = "analytik.manage";

    /// <summary>
    /// «CRM»: клиенты, контакты, оборудование у клиентов, сделки, история и следующие шаги — видны все; менеджер ведёт своих клиентов и
    /// сделки и тех, у кого менеджера нет.
    /// </summary>
    public const string CrmUse = "crm.use";

    /// <summary>CRM руководителя продаж: ведёт всех клиентов и сделки, назначает менеджеров, ведёт справочники CRM, удаляет записи.</summary>
    public const string CrmManage = "crm.manage";

    /// <summary>
    /// «Товары»: остатки товаров по 1С, сколько месяцев хватит, когда заказать, залежавшиеся позиции, план закупок, пересчёты склада — смотреть.
    /// </summary>
    public const string GoodsRead = "goods.read";

    /// <summary>«Товары»: закупочные цены, сроки поставки, минимумы, поставщики товаров; пересчёт склада — вести и проводить.</summary>
    public const string GoodsManage = "goods.manage";

    /// <summary>«Сервис»: заявки клиентов по оборудованию, план ТО, загрузка инженеров — смотреть; создавать заявки (принять обращение).</summary>
    public const string ServiceUse = "service.use";

    /// <summary>Сервисный инженер: на него назначают заявки, он ведёт свои заявки, выезды и запчасти.</summary>
    public const string ServiceEngineer = "service.engineer";

    /// <summary>Руководитель сервиса: все заявки, назначение инженеров, интервалы планового ТО, удаление заявок.</summary>
    public const string ServiceManage = "service.manage";

    /// <summary>
    /// «Управление»: трекер вопросов руководства (видеть все, ставить, писать ход, вести свои — где автор или ответственный) и утренняя
    /// сводка по разделам (в OneBase и в Telegram).
    /// </summary>
    public const string IssuesUse = "issues.use";

    /// <summary>«Управление»: менять, закрывать и удалять любые вопросы, назначать ответственных.</summary>
    public const string IssuesManage = "issues.manage";

    public static readonly IReadOnlyList<string> All =
    [
        IntegrationsManage,
        AiSettingsManage,
        DataManage,
        LogsRead,
        UsersManage,
        FilesRead,
        FilesWrite,
        FilesManage,
        FilesReadAll,
        AgentsRun,
        ApprovalsDecide,
        AuditRead,
        SalesRead,
        SalesManage,
        SalesExport,
        CrmUse,
        CrmManage,
        GoodsRead,
        GoodsManage,
        ServiceUse,
        ServiceEngineer,
        ServiceManage,
        IssuesUse,
        IssuesManage,
        FinanceRead,
        FinancePlan,
        HrRead,
        TelegramManage,
        TelegramCampaigns,
        WorkTasks,
        ProcurementRequest,
        ProcurementRead,
        ProcurementManage,
        ProcurementSettings,
        ProcurementWarehouse,
        QualityCheck,
        ProductionRead,
        ProductionManage,
        ProductionRecipes,
        HrRecruitmentRead,
        HrRecruitmentManage,
        HrRecruitmentHhContacts,
        HrRecruitmentOffers,
        ProductionOperate,
        AnalytikUse,
        AnalytikManage,
    ];
}
