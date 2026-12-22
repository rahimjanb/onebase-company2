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
    /// Процессы закупок: типы закупок, этапы и схемы процессов (конструктор, публикация версий), ответственные, правила согласования,
    /// уведомления и автоматизация. Выполнять этап или согласовывать — не право, а назначение в процессе.
    /// </summary>
    public const string ProcurementWorkflow = "procurement.workflow";

    /// <summary>Условия оплаты закупок: шаблоны условий, правила клиентов и поставщиков (предоплата, отсрочка, график платежей).</summary>
    public const string ProcurementTerms = "procurement.terms";

    /// <summary>Назначать и менять ответственных по заявкам и этапам процесса, переназначать работу отключённых сотрудников.</summary>
    public const string ProcurementAssign = "procurement.assign";

    /// <summary>Финансы закупок: суммы, предоплаты клиентов и поставщикам, оплачено и долги, себестоимость и валовая прибыль по закупкам.</summary>
    public const string ProcurementFinance = "procurement.finance";

    /// <summary>
    /// Контроль качества сырья (лаборатория): очередь проверок, проверка документов, показатели и пробы, спецификации материалов; видит
    /// склад и партии. Решение «допустить / забраковать» — не право, а назначение в настройках качества.
    /// </summary>
    public const string QualityCheck = "quality.check";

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
    /// CRM: себестоимость, маржа, наценка и прибыль в КП (колонки спецификации, «Маржа по КП», закупочные цены в подсказках). Без него —
    /// только цены клиенту; цена вручную — не ниже цены с маржой КП. Действует только вместе с crm.use.
    /// </summary>
    public const string CrmCost = "crm.cost";

    /// <summary>
    /// «Товары»: остатки товаров по 1С, сколько месяцев хватит, когда заказать, залежавшиеся позиции, план закупок, пересчёты склада — смотреть.
    /// </summary>
    public const string GoodsRead = "goods.read";

    /// <summary>«Товары»: закупочные цены, сроки поставки, минимумы, поставщики товаров; пересчёт склада — вести и проводить.</summary>
    public const string GoodsManage = "goods.manage";

    /// <summary>«Товары»: пересчёт склада — создать, заполнить, провести и вернуть в работу (кладовщик). Цены и минимумы не меняет.</summary>
    public const string GoodsCount = "goods.count";

    /// <summary>«Сервис»: заявки клиентов по оборудованию, план ТО, загрузка инженеров — смотреть; создавать заявки (принять обращение).</summary>
    public const string ServiceUse = "service.use";

    /// <summary>Сервисный инженер: на него назначают заявки, он ведёт свои заявки, выезды и запчасти.</summary>
    public const string ServiceEngineer = "service.engineer";

    /// <summary>Руководитель сервиса: все заявки, назначение инженеров, интервалы планового ТО, удаление заявок.</summary>
    public const string ServiceManage = "service.manage";

    /// <summary>
    /// Касса сервиса (бухгалтер): принять наличные у инженеров и провести через кассу, отметить поступление по счёту, выставить счёт по КП,
    /// отменить ошибочную оплату, вернуть деньги клиенту.
    /// </summary>
    public const string ServiceCash = "service.cash";

    /// <summary>
    /// «Управление»: трекер вопросов руководства (видеть все, ставить, писать ход, вести свои — где автор или ответственный) и утренняя
    /// сводка по разделам (в OneBase и в Telegram).
    /// </summary>
    public const string IssuesUse = "issues.use";

    /// <summary>«Управление»: менять, закрывать и удалять любые вопросы, назначать ответственных.</summary>
    public const string IssuesManage = "issues.manage";

    /// <summary>
    /// «AI-финансист»: присылать боту Telegram финансовые документы (в личку и в группы юрлиц, к которым есть доступ), видеть свои
    /// документы. Без привязки Telegram и доступа к юрлицу бот документ не примет.
    /// </summary>
    public const string FinAgentUse = "finagent.use";

    /// <summary>«AI-финансист»: подтверждать и отклонять операции, предложенные по документам, — в юрлицах с доступом «подтверждать».</summary>
    public const string FinAgentApprove = "finagent.approve";

    /// <summary>«AI-финансист»: бот (токен, режим), группы Telegram, юрлица и доступ сотрудников к ним; все документы всех юрлиц.</summary>
    public const string FinAgentManage = "finagent.manage";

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
        CrmCost,
        GoodsRead,
        GoodsManage,
        GoodsCount,
        ServiceUse,
        ServiceEngineer,
        ServiceManage,
        ServiceCash,
        IssuesUse,
        IssuesManage,
        FinanceRead,
        FinancePlan,
        FinAgentUse,
        FinAgentApprove,
        FinAgentManage,
        TelegramManage,
        TelegramCampaigns,
        WorkTasks,
        ProcurementRequest,
        ProcurementRead,
        ProcurementManage,
        ProcurementSettings,
        ProcurementWarehouse,
        ProcurementWorkflow,
        ProcurementTerms,
        ProcurementAssign,
        ProcurementFinance,
        QualityCheck,
        AnalytikUse,
        AnalytikManage,
    ];
}
