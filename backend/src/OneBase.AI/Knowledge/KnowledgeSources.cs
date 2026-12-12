using OneBase.Application.Security;

namespace OneBase.AI.Knowledge;

/// <summary>Источник знаний: какие данные OneBase за ним стоят, в каких таблицах и отчётах, какое право нужно пользователю.</summary>
public sealed record KnowledgeSource(string Code, string Name, string Description, string Tables, string Reports, string? RequiredPermission);

/// <summary>Источники знаний AI-сотрудников — по карте данных OneBase (docs/ai-data-map.md).</summary>
public static class KnowledgeSources
{
    public const string SalesSecondary = "sales.secondary";
    public const string SalesVisits = "sales.visits";
    public const string SalesPlans = "sales.plans";
    public const string SalesTeam = "sales.team";
    public const string SalesPrimary = "sales.primary";
    public const string SalesStock = "sales.stock";

    /// <summary>Sales Base: полевая команда — маршруты, визиты, задачи, статусы агентов, рекомендации AI.</summary>
    public const string FinancePayments = "finance.payments";

    /// <summary>Бухгалтерия 1С (факт): P&L, деньги, расчёты, счета и проводки, запасы, себестоимость, отклонения — только чтение.</summary>
    public const string FinanceAccounting = "finance.accounting";

    /// <summary>Продажи по SKU за период: ABC, динамика, регионы и точки товара.</summary>
    public const string SalesSku = "sales.sku";

    /// <summary>
    /// Универсальный аналитический движок (срезы): любой показатель продаж, плана, оплат и остатков по любым совместимым измерениям и шагу
    /// времени — день × товарная группа × регион и т.д. Префикс «sales.»: ответы по нему сбрасываются с каждой загрузкой Linko.
    /// </summary>
    public const string SalesSlices = "sales.slices";

    /// <summary>
    /// Статистика и исследования (Statistics Engine): корреляции с проверкой значимости, регрессии, ряды, аномалии, разложение изменений и
    /// исследования одним серверным вызовом. Префикс «sales.»: ответы по нему сбрасываются с каждой загрузкой Linko.
    /// </summary>
    public const string SalesStats = "sales.stats";

    /// <summary>Экспорт: продажи экспортным точкам по странам и отгрузки завода на экспорт.</summary>
    public const string SalesExport = "sales.export";

    /// <summary>P&L дилеров: выручка, себестоимость, прочие расходы и прибыль — данные, загруженные через AI Data Manager.</summary>
    public const string DealerPnl = "finance.pnl";

    /// <summary>Задачи отделов OneBase: открытые, просроченные, выполненные, исполнители.</summary>
    public const string WorkTasks = "work.tasks";

    /// <summary>HR (Verifix): сотрудники, посещаемость, опоздания, отсутствия, рабочее время и табели.</summary>
    public const string HrAttendance = "hr.attendance";
    public const string SupplyProviders = "supply.providers";

    /// <summary>
    /// Снабжение OneBase: заявки на закупку, согласования, заказы поставщикам, приёмка, склад снабжения, поставщики, цены и KPI. Меняется при
    /// каждой операции, а не синхронизацией (не «supply.»): ответы по нему не берутся из кэша консультанта.
    /// </summary>
    public const string Procurement = "procurement.purchasing";
    public const string Documents = "knowledge.documents";

    /// <summary>Telegram: автоотчёты (расписание, получатели, отправки) и рассылки — права проверяет инструмент по разделу.</summary>
    public const string Telegram = "system.telegram";

    /// <summary>Находки проактивного анализа («Фокус дня»): риски, предупреждения и возможности по отделам — видны по правам каждой находки.</summary>
    public const string AiAlerts = "ai.alerts";

    /// <summary>
    /// CRM и журнал продаж компании: воронка сделок, долги клиентов, KPI менеджеров, поставки оборудования (ВЭД) и партии сырья. Меняется при
    /// каждой операции (не «sales.»): ответы по нему не берутся из кэша консультанта.
    /// </summary>
    public const string CrmSales = "crm.sales";

    /// <summary>Сервис: заявки клиентов по оборудованию, инженеры, плановое ТО.</summary>
    public const string ServiceDesk = "crm.service";

    /// <summary>Товары по 1С: остатки, когда заказать, ниже минимума, залежавшиеся (не «finance.»: настройки товаров меняются людьми).</summary>
    public const string CrmGoods = "crm.goods";

    /// <summary>Финансы: план — платёжный календарь, кредиты (не «finance.»: плановые платежи меняются людьми, кэш консультанта их не держит).</summary>
    public const string CompanyPlan = "company.plan";

    /// <summary>Вопросы руководства и утренняя сводка по разделам.</summary>
    public const string ManageIssues = "manage.issues";

    public static readonly IReadOnlyList<KnowledgeSource> All =
    [
        new(SalesSecondary, "Продажи (вторичка)",
            "Факт продаж в кг и сумах, возвраты, АКБ, категории и SKU — по республике, регионам, агентам, торговым точкам.",
            "linko.Orders, OrderLines, OrderReturns, OrderReturnLines, Markets, Products",
            "Продажи: обзор, республика, регионы, агенты, ассортимент, проблемные агенты",
            Permissions.SalesRead),
        new(SalesVisits, "Визиты и страйк", "Визиты торговых представителей, визиты с заказом и без, конверсия (страйк).",
            "linko.Visits", "Продажи: агенты, проблемные агенты", Permissions.SalesRead),
        new(SalesPlans, "Планы продаж", "План РОП регионов по категориям (без него на месяц — сумма планов ТП), планы ТП из API планов Linko (вес, АКБ, сумма), выполнение и прогноз.",
            "linko.KpiPlans, sales.StaffPlans, sales.RegionPlans", "Продажи: планы, регионы", Permissions.SalesRead),
        new(SalesTeam, "Команда продаж", "Торговые представители и их должности, регионы, вакансии оргструктуры продаж.",
            "linko.Users, sales.Regions, sales.AgentProfiles", "Продажи: регионы, команда", Permissions.SalesRead),
        new(SalesPrimary, "Первичка", "Отгрузки завода дилерам и точкам завода (базары, сети) в кг, коробках и сумах, нетто возвратов, план первички.",
            "linko.StockTransfers, StockTransferLines, Orders, OrderReturns, PriceLists, sales.RegionPlans", "Продажи: первичка", Permissions.SalesRead),
        new(SalesStock, "Остатки на складах", "Остатки на складах регионов и завода, дни покрытия, дефицит и затоварка.",
            "linko.Stocks, ProductBalances", "Продажи: остатки", Permissions.SalesRead),
        new(FinancePayments, "Оплаты",
            "Оплаты торговых точек из Linko: наличные и банк, принятые и нет. Расходов, прибыли и бюджетов в OneBase нет.",
            "linko.Payments", "—", Permissions.FinanceRead),
        new(FinanceAccounting, "Бухгалтерия 1С",
            "Факт из 1С:Бухгалтерии: доходы, расходы и прибыль (P&L), движение и остатки денег, дебиторская и кредиторская задолженность с просрочкой, " +
            "оборотно-сальдовая ведомость, проводки и документы, продажи, закупки, себестоимость, запасы по складам, выпуск, курсы валют, отклонения. " +
            "Суммы — в валюте учёта 1С, без пересчёта. Бюджетов и планов OneBase здесь нет. Доступ AI включает администратор в настройках интеграции 1С.",
            "onec.Entries, Documents, DocumentLines, Balances, Accounts, Counterparties, Contracts, ExchangeRates", "Финансы: обзор, доходы и расходы, деньги, расчёты, счета", Permissions.FinanceRead),
        new(SupplyProviders, "Поставщики Linko", "Справочник поставщиков Linko (только названия). Поставщики снабжения с заказами и ценами — источник «Снабжение».",
            "linko.Providers", "—", Permissions.SalesRead),
        new(Procurement, "Снабжение: закупки и склад",
            "Заявки на закупку и их согласование, заказы поставщикам, сроки и просрочки поставок, приёмка и претензии, склад снабжения (остатки, " +
            "минимальный остаток), поставщики и их рейтинг, коммерческие предложения, закупочные цены и их история, расходы на закупки, KPI сотрудников " +
            "снабжения. Оплаты поставщикам появятся с модулем «Финансы».",
            "procurement.Requests, RequestItems, Approvals, PurchaseOrders, PurchaseOrderItems, Offers, Suppliers, StockBalances, StockDocuments, ReceiptLines",
            "Заявки; Снабжение: обзор, заказы, поставщики, приёмка, склад, отчёты", Permissions.ProcurementRequest),
        new(SalesSlices, "Срезы данных (универсальный движок)",
            "Любой срез продаж, плана, оплат, визитов и остатков: показатели (выручка, кг, заказы, АКБ, средний чек, доля, план и выполнение, оплаты, " +
            "визиты — план маршрута, выполнено, вне маршрута, не посещено, с заказом, страйк, выполнение маршрута — остаток и дни запаса) × измерения (день/неделя/месяц, регион, филиал, направление, РМ, СВР, дилер, канал, агент, точка, товар, товарная группа) " +
            "с фильтрами и сравнением периодов; с проверкой полноты и источником каждой цифры.",
            "linko.Orders, OrderLines, OrderReturns, OrderReturnLines, Products, ProductTypes, Payments, Visits, Markets, ProductBalances; sales.Regions, RegionPlans, StaffPlans",
            "Аналитик → Срезы", Permissions.SalesRead),
        new(SalesStats, "Статистика и исследования",
            "Расчёты кодом по срезам данных: корреляции (Пирсон, Спирмен, Кендалл, частная, скользящая) с p, интервалом и поправкой на множественные " +
            "сравнения, регрессии с диагностикой, тренды, сезонность, сглаживание, точки перелома, аномалии, вклад в изменение, цена — объём — " +
            "ассортимент, сегменты; исследования одним вызовом (корреляции, причины снижения, эффективность ТП по визитам, визиты и продажи регионов, " +
            "влияние товарных групп, аномалии всех показателей, эффект акций, состояние компании) — с уровнем доказательности каждого вывода; на какой по " +
            "счёту визит ТП в точку приходится заказ (распределение и конверсия по номеру визита), что бывает после крупного заказа; день ТП — куда ходил, " +
            "что продал и что нет, минуты между отметками; свободный запрос на чтение к таблицам OneBase (цепочки, интервалы, связи, которых нет в " +
            "готовых отчётах) — по правам пользователя, без секретов и персональных данных.",
            "linko.Orders, OrderLines, OrderReturns, OrderReturnLines, Visits, Payments, ProductBalances, Promotions; sales.RegionPlans, StaffPlans; analytik.Computations, Investigations",
            "Аналитик → Исследования", Permissions.SalesRead),
        new(SalesSku, "Продажи по SKU", "Продажи товаров за любой период: кг и выручка, ABC, динамика, сколько регионов и точек берут товар.",
            "linko.Orders, OrderLines, OrderReturns, OrderReturnLines, Products, ProductTypes, sales.Regions", "Продажи: продажи по SKU", Permissions.SalesRead),
        new(SalesExport, "Экспорт", "Экспорт по странам (кг, сумма, точки, динамика, с начала года) и продажи филиала «Завод» (экспорт и опт) по покупателям, агентам и товарам. Плана экспорта в OneBase нет.",
            "linko.Orders, OrderLines, OrderReturns, OrderReturnLines, Markets, Products, ProductTypes", "Продажи: экспорт, первичка → экспорт", Permissions.SalesRead),
        new(DealerPnl, "P&L дилеров", "Прибыль завода на дилерах по месяцам: продажи, себестоимость, валовая прибыль и маржа, расходы, EBIT, ROS, EAT; загружается через AI Data Manager.",
            "sales.PnlValues, Regions, Directions, ai.DataChangeSets, DataFiles", "Продажи: P&L", Permissions.FinanceRead),
        new(WorkTasks, "Задачи отделов", "Задачи отделов OneBase: открытые, просроченные и выполненные, исполнители, сроки — только отделы, доступные пользователю.",
            "work.Tasks", "Задачи", Permissions.WorkTasks),
        new(HrAttendance, "HR: сотрудники и посещаемость",
            "Сотрудники из Verifix (подразделение, должность, график, статус, приём и увольнение), приходы и уходы, опоздания, ранние уходы, " +
            "отсутствия, отпуска и больничные по документам Verifix, отработанные часы, табели и отчёты по подразделениям. ФОТ, кандидатов и оценок нет.",
            "hr.Employees, References, AttendanceEvents, TimesheetDays, SyncRuns",
            "HR: обзор, сотрудники, посещаемость, опоздания и отсутствия, рабочее время и табели, отчёты", Permissions.HrRead),
        new(Telegram, "Telegram: автоотчёты и рассылки",
            "Автоматические отчёты в Telegram (расписание 13 запусков, получатели РМ/СВ/ТП, отправки и ошибки) и рассылки (статусы, доставка).",
            "telegram.ReportJobs, ReportRuns, ReportSubscriptions, ReportDeliveries, Campaigns, CampaignRecipients",
            "Настройки → Telegram → Автоматические отчёты; Рассылки", null),
        new(AiAlerts, "Находки AI («Фокус дня»)",
            "Что проактивный анализ OneBase нашёл в данных отделов: критичные риски, предупреждения и возможности с рекомендациями, когда найдено и закрыто.",
            "ai.Alerts", "Обзор → Фокус дня; AI → Находки", Permissions.AgentsRun),
        new(Analytik.AnalytikTools.Source, "OneBase Intelligence (Аналитик)",
            "Каталог всей базы OneBase и запросы к ней по типизированному плану (только чтение, по правам пользователя), панель компании, план закупок, " +
            "склад сырья, производство, финансы, персонал, прогнозы, риски, качество данных, управленческие отчёты. Только у команды «Аналитик».",
            "Все доступные таблицы (каталог analytik.*), analytik.Insights, Forecasts, Reports", "Аналитик", Permissions.AnalytikUse),
        new(CrmSales, "CRM и продажи компании",
            "Сделки и воронка (этапы, вероятность, суммы и валюты, ожидаемое закрытие, следующий шаг), журнал продаж и долги клиентов с просрочкой, " +
            "KPI менеджеров продаж за месяц и их план, поставки оборудования по сделкам (завод, путь, таможня, доставка, затраты) и партии сырья " +
            "(фуры, остаток в кг, себестоимость, продажи, долги покупателей).",
            "crm.Deals, DealPayments, Activities, Clients, Sales, Receipts, ManagerTargets, Shipments, ShipmentCosts, Lots, LotTrucks",
            "CRM: обзор, сделки, продажи, долги, KPI, ВЭД, партии сырья", Permissions.CrmUse),
        new(ServiceDesk, "Сервис", "Сервисные заявки клиентов (вид, срочность, инженер, срок, просрочка, часы и стоимость) и плановое ТО оборудования.",
            "crm.ServiceTickets, ServiceVisits, ServiceParts, Equipment", "Сервис: заявки, плановое ТО, инженеры", Permissions.ServiceUse),
        new(CrmGoods, "Товары по 1С",
            "Остатки товаров по 1С, продажи в месяц, на сколько хватит, когда заказать с учётом срока поставки, ниже минимума, залежавшиеся позиции.",
            "onec.Balances, Documents, DocumentLines; crm.GoodsItems", "Товары: остатки, план закупок", Permissions.GoodsRead),
        new(CompanyPlan, "Финансы: план",
            "Платёжный календарь по неделям (деньги на счетах по 1С, поступления по срокам оплат, плановые выплаты, кредиты, кассовый разрыв) и " +
            "кредиты и займы (остаток, ближайший платёж, просрочка).",
            "finance.PlannedPayments, Loans, LoanPayments, Rates; onec.Entries; crm.Sales, Receipts, DealPayments", "Финансы: календарь, кредиты", Permissions.FinanceRead),
        new(ManageIssues, "Вопросы руководства и сводка",
            "Вопросы и решения руководства (срочность, сфера, ответственный, срок, просрочка, решение) и утренняя сводка по всем доступным разделам.",
            "manage.Issues, IssueNotes", "Управление: вопросы, сводка", Permissions.IssuesUse),
        new(Documents, "База знаний", "Документы, загруженные в базу знаний AI: регламенты, отчёты, выгрузки Excel и CSV.",
            "ai.KnowledgeDocuments, ai.KnowledgeChunks", "Настройки → AI → База знаний", Permissions.FilesRead),
    ];

    public static KnowledgeSource? Find(string code) => All.FirstOrDefault(s => s.Code == code);
}
