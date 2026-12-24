using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Minio;
using OneBase.Application.Abstractions;
using OneBase.Application.Recovery;
using OneBase.Application.Sales;
using OneBase.Infrastructure.Linko;
using OneBase.Domain.Identity;
using OneBase.Infrastructure.Audit;
using OneBase.Infrastructure.Persistence;
using OneBase.Infrastructure.Sales;
using OneBase.Infrastructure.Storage;
using OneBase.Infrastructure.Vector;
using Qdrant.Client;
using StackExchange.Redis;

namespace OneBase.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Копия для проверки (Recovery:Isolated): службы, которые пишут людям или ходят во внешние системы, не регистрируются (ниже —
        // isolation.AllowOutbound), а каждый HttpClient из фабрики отклоняет запрос — даже тот, что человек запустит кнопкой.
        var isolation = RecoveryIsolation.Register(services, config[RecoveryIsolation.ConfigKey]);

        // Выключенные модули (Modules:Disabled): их права не действуют, API отвечает 404, фоновые службы ниже не регистрируются.
        var salesModule = OneBase.Application.Security.AppModules.Configure(config[OneBase.Application.Security.AppModules.ConfigKey])
            .All(m => m.Key != OneBase.Application.Security.AppModules.Sales);
        if (isolation.Isolated)
        {
            services.ConfigureHttpClientDefaults(http => http.AddHttpMessageHandler(() => new Recovery.IsolationHttpHandler()));
        }

        // PostgreSQL — бизнес-данные и метаданные
        // Перехватчик сохранения ставит push-уведомления в очередь после успешного сохранения.
        services.AddSingleton<Push.PushQueue>();
        services.AddSingleton<Push.PushNotificationInterceptor>();
        services.AddDbContext<OneBaseDbContext>((sp, o) =>
            o.UseNpgsql(config.GetConnectionString("Postgres")).AddInterceptors(sp.GetRequiredService<Push.PushNotificationInterceptor>()));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<OneBaseDbContext>());

        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();

        // Redis — оперативное состояние, кэш, очереди. Подключение ленивое и не падает, если Redis недоступен.
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            // Запасной адрес — Redis company2 (56379), не 6379 OneBase №1 на той же машине.
            var options = ConfigurationOptions.Parse(config.GetConnectionString("Redis") ?? "127.0.0.1:56379");
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });
        services.AddSingleton<ISharedCache, Caching.SharedCache>();

        // MinIO — содержимое файлов
        var minio = config.GetSection(MinioOptions.Section).Get<MinioOptions>() ?? new MinioOptions();
        services.AddSingleton(minio);
        services.AddSingleton<IMinioClient>(_ => new MinioClient()
            .WithEndpoint(minio.Endpoint)
            .WithCredentials(minio.AccessKey, minio.SecretKey)
            .WithSSL(minio.UseSsl)
            .Build());
        services.AddSingleton<IFileStorage, MinioFileStorage>();
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();

        // «Файлы отделов»: сайт и подключение Windows (WebDAV) работают через одни и те же сервисы.
        services.AddSingleton(config.GetSection(OneBase.Application.Files.FilesOptions.Section).Get<OneBase.Application.Files.FilesOptions>()
                              ?? new OneBase.Application.Files.FilesOptions());
        services.AddScoped<Files.DepartmentFilesService>();
        services.AddScoped<Files.FileConnectionsService>();
        services.AddScoped<Files.FilePreviewService>();

        // Qdrant — векторы для RAG и семантической памяти
        var qdrant = config.GetSection(QdrantOptions.Section).Get<QdrantOptions>() ?? new QdrantOptions();
        services.AddSingleton(_ => new QdrantClient(qdrant.Host, qdrant.Port, qdrant.UseHttps, qdrant.ApiKey));
        services.AddSingleton<IVectorStore, QdrantVectorStore>();

        // База знаний AI: текст из документов и полнотекстовый поиск PostgreSQL.
        services.AddSingleton<IDocumentTextExtractor, Knowledge.DocumentTextExtractor>();
        services.AddScoped<IKnowledgeFullTextSearch, Knowledge.KnowledgeFullTextSearch>();

        // Слова PDF с координатами — разбор инвойсов поставщиков для КП.
        services.AddSingleton<IPdfWordReader, Documents.PdfWordReader>();

        // Продажи: настройки и синхронизация с Linko SFA. Списки из настроек заменяют значения по умолчанию, а не дописываются к ним.
        var sales = SalesOptionsBinding.Load(config);
        services.AddSingleton(sales);
        services.TryAddSingleton(TimeProvider.System);

        // Секреты интеграций шифруются Data Protection; ключи хранятся в БД, чтобы переживать перезапуск контейнера.
        services.AddDataProtection()
            .SetApplicationName("OneBase")
            .PersistKeysToDbContext<OneBaseDbContext>();

        // Адрес и токен Linko задаются в «Настройки → Интеграции»; LINKO_BASE_URL / LINKO_TOKEN из .env — запасной вариант.
        var linko = config.GetSection(LinkoOptions.Section).Get<LinkoOptions>() ?? new LinkoOptions();
        linko.BaseUrl = config["LINKO_BASE_URL"] ?? string.Empty;
        linko.Token = config["LINKO_TOKEN"] ?? string.Empty;
        linko.PlanToken = config["LINKO_PLAN_TOKEN"] ?? string.Empty;
        services.AddSingleton(linko);
        services.AddSingleton(new LinkoThrottle(linko.Parallelism));
        services.AddSingleton<LinkoSettingsStore>();
        services.AddSingleton<LinkoSyncProgress>();
        services.AddHttpClient<LinkoClient>(http => http.Timeout = TimeSpan.FromSeconds(linko.TimeoutSeconds));
        services.AddScoped<LinkoSyncService>();
        services.AddScoped<LinkoSyncHealth>();
        services.AddScoped<LinkoVerifier>();
        services.AddScoped<ISalesHistoryReader, SalesHistoryReader>();
        services.AddMemoryCache();
        services.AddSingleton<SalesCacheSignal>();
        services.AddSingleton<SalesBuilds>();
        services.AddSingleton<Sales.SalesCacheWarmer>();
        if (salesModule)
        {
            services.AddHostedService(sp => sp.GetRequiredService<Sales.SalesCacheWarmer>());
        }

        services.AddScoped<SalesDataLoader>();
        // Визиты ТП: «на какой по счёту визит приходится заказ» и «День ТП» (куда ходил, что продал и что нет) — зеркало Linko, только чтение.
        services.AddScoped<OneBase.Application.Sales.Visits.VisitSequenceService>();
        services.AddScoped<OneBase.Application.Sales.Visits.AgentDayService>();
        // Охват пользователя в «Продажах» (РМ / СВР / ТП) и его назначение.
        services.AddScoped<OneBase.Application.Sales.Access.SalesAccess>();
        services.AddScoped<OneBase.Application.Sales.Access.SalesScopeAdmin>();
        services.AddScoped<OneBase.Application.Sales.Stock.StockService>();
        services.AddScoped<OneBase.Application.Sales.Stock.OutstockService>();
        services.AddScoped<OneBase.Application.Sales.Primary.PrimaryService>();
        // График отгрузок постоянным дилерам: дни машин, рейсы, состав по товарам и «Производству» (первичка + остатки).
        services.AddScoped<OneBase.Application.Sales.Primary.ShipmentScheduleService>();
        services.AddScoped<OneBase.Application.Sales.SkuSales.SkuSalesService>();
        services.AddScoped<OneBase.Application.Sales.Promo.PromoService>();
        services.AddScoped<OneBase.Application.Sales.Dmp.DmpService>();
        services.AddScoped<OneBase.Application.Sales.Health.SystemService>();
        services.AddScoped<OneBase.Application.Sales.Settlements.SettlementsService>();
        services.AddScoped<OneBase.Application.Sales.Pnl.PnlService>();
        services.AddSingleton<LinkoSyncCoordinator>();

        // AI Data Manager: отчёты администратора → планы изменений данных OneBase (копия Linko не меняется).
        var dataManager = config.GetSection(OneBase.Application.DataManager.DataManagerOptions.Section)
                              .Get<OneBase.Application.DataManager.DataManagerOptions>()
                          ?? new OneBase.Application.DataManager.DataManagerOptions();
        if (config["DATA_MANAGER_MODEL"] is { Length: > 0 } dataManagerModel)
        {
            dataManager.Model = dataManagerModel;
        }

        services.AddSingleton(dataManager);
        services.AddSingleton<IReportReader, DataManager.ReportReader>();
        services.AddSingleton<IWorkbookReader, DataManager.WorkbookReader>();
        // Источники данных: таблицы Google Sheets → поля разделов продаж (через план изменений AI Data Manager), синхронизация по расписанию.
        // Строки таблиц Google — все: свой разбор xlsx без предела строк загрузок AI Data Manager (память бережёт предел размера книги в клиенте).
        var sheetReader = new DataManager.ReportReader(new OneBase.Application.DataManager.DataManagerOptions { MaxRowsPerSheet = int.MaxValue, MaxColumns = dataManager.MaxColumns });
        services.AddHttpClient(nameof(DataSources.GoogleSheetsClient), http => http.Timeout = TimeSpan.FromSeconds(60))
            .AddTypedClient<OneBase.Application.DataSources.IGoogleSheetsClient>((http, _) => new DataSources.GoogleSheetsClient(http, sheetReader, dataManager));
        services.AddSingleton<DataSources.DataSourceRunLocks>();
        services.AddScoped<DataSources.DataSourceOwnershipService>();
        // ИИ-сопоставление столбцов: пороги уверенности — DataSources:AutoMap (модель ИИ — ISheetMappingAdvisor из AddAi).
        services.AddSingleton(config.GetSection(OneBase.Application.DataSources.SheetMappingOptions.Section).Get<OneBase.Application.DataSources.SheetMappingOptions>()
                              ?? new OneBase.Application.DataSources.SheetMappingOptions());
        services.AddScoped<DataSources.DataSourceAutoMapService>();
        // AI Data Manager: подключённые таблицы Google Sheets — список, свежий лист, синхронизация привязки.
        services.AddScoped<OneBase.Application.DataSources.IDataSourceGateway, DataSources.DataSourceGateway>();
        services.AddScoped<DataSources.DataSourceService>();
        services.AddScoped<DataSources.DataSourceTransfer>();
        if (isolation.AllowOutbound<DataSources.DataSourceSyncWorker>("Google-таблицы: синхронизация источников данных"))
        {
            services.AddHostedService<DataSources.DataSourceSyncWorker>();
        }

        services.AddScoped<OneBase.Application.Procurement.IStockSheetSource, DataSources.StockSheetSource>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementSheetImportService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementCatalogImportService>();
        if (isolation.AllowOutbound<DataSources.StockSheetImportWorker>("Google-таблицы: журнал склада"))
        {
            services.AddHostedService<DataSources.StockSheetImportWorker>();
        }

        // Отчёты AI-консультанта: файл Excel из листов отчёта; документы Telegram-агента (письма, планы, разборы) — Word из Markdown.
        services.AddSingleton<OneBase.Application.Reports.IReportWorkbookWriter, Reports.ReportWorkbookWriter>();
        services.AddSingleton<OneBase.Application.Reports.IDocumentWriter, Reports.DocumentWriter>();
        services.AddSingleton<OneBase.Application.Reports.IReportPdfWriter, Reports.ReportPdfWriter>();
        services.AddSingleton<OneBase.Application.Sales.Stock.ITransferActWriter, Reports.TransferActWorkbookWriter>();
        services.AddScoped<OneBase.Application.DataManager.DataFileService>();
        services.AddScoped<OneBase.Application.DataSources.FieldOwnership>();
        services.AddScoped<OneBase.Application.DataSources.SourceOfTruthService>();
        services.AddScoped<OneBase.Application.DataManager.DataChangeService>();
        services.AddScoped<OneBase.Application.DataManager.IDataChangeApplier, DataManager.DataChangeApplier>();

        // Журнал ошибок («Настройки → Журнал ошибок»): логгер кладёт в очередь, фоновая служба пишет в БД.
        services.AddSingleton<Logging.SystemLogQueue>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, Logging.SystemLoggerProvider>());
        services.AddHostedService<Logging.SystemLogWriter>();
        if (salesModule && isolation.AllowOutbound<LinkoSyncWorker>("Linko: синхронизация продаж"))
        {
            services.AddHostedService<LinkoSyncWorker>();
        }

        // Продажи агентов по зеркалу Linko (Telegram-отчёты, акции, батлы, AI).
        services.AddScoped<OneBase.Application.Field.ILinkoSalesProvider, OneBase.Application.Field.LinkoMirrorSalesProvider>();

        // Telegram: пользовательские аккаунты (MTProto, WTelegramClient) — один клиент на аккаунт на весь процесс; входящие → очередь агента.
        services.AddSingleton<OneBase.Application.Telegram.TelegramInbox>();
        services.AddSingleton<Telegram.TelegramCredentialsStore>();
        services.TryAddSingleton<OneBase.Application.Telegram.ITelegramGateway, Telegram.WTelegramGateway>();
        services.AddScoped<Telegram.TelegramAccountService>();
        services.AddScoped<OneBase.Application.Telegram.TelegramLinkService>();
        services.AddScoped<OneBase.Application.Telegram.TelegramMaterialService>();
        // Маршрутизация входящих по подразделениям: хозяин диалога, подразделения аккаунта (обработчики подразделений — в AI).
        services.AddScoped<OneBase.Application.Telegram.Routing.TelegramMessageRouter>();
        services.AddScoped<OneBase.Application.Telegram.Routing.TelegramDepartmentService>();
        services.AddScoped<OneBase.Application.Telegram.Routing.TelegramConversationService>();
        if (isolation.AllowOutbound<Telegram.TelegramConnectionWorker>("Telegram: подключение аккаунтов"))
        {
            services.AddHostedService<Telegram.TelegramConnectionWorker>();
        }

        // Автоотчёты в Telegram: шесть отчётов для РМ, СВ и ТП, картинки PNG 16:9 на сервере (SkiaSharp), 13 запусков по расписанию,
        // очередь и журнал в PostgreSQL.
        services.AddSingleton<OneBase.Application.Telegram.Reports.IReportRenderer, Telegram.Reports.SkiaReportRenderer>();
        services.AddScoped<OneBase.Application.Telegram.Reports.DailyPlanService>();
        services.AddScoped<OneBase.Application.Telegram.Reports.ReportDataService>();
        services.AddScoped<OneBase.Application.Telegram.Reports.ReportEngine>();
        // «Поле боя»: правила (раздел Battle, по умолчанию — ТЗ v2) и цели ТП.
        services.AddSingleton(config.GetSection("Battle").Get<OneBase.Application.Telegram.Battle.BattleOptions>() ?? new OneBase.Application.Telegram.Battle.BattleOptions());
        services.AddScoped<OneBase.Application.Telegram.Battle.BattleGoalService>();
        // Накопительная акция для ТП (Twizos): накопление кг, место, норма, цели магазинов маршрута; настройки акции — в базе (incentive.Programs).
        services.AddScoped<OneBase.Application.Telegram.Incentive.IncentiveService>();
        services.AddScoped<OneBase.Application.Telegram.Incentive.IncentivePromoService>();
        services.AddScoped<OneBase.Application.Telegram.Incentive.IncentiveRouteService>();
        services.AddScoped<OneBase.Application.Telegram.Incentive.IncentiveGoalService>();
        services.AddScoped<OneBase.Application.Telegram.Incentive.IncentiveCashbackLedger>();
        services.AddScoped<OneBase.Application.Telegram.Incentive.IncentiveGoalCardBuilder>();
        services.AddScoped<OneBase.Application.Telegram.Incentive.IncentiveCardBuilder>();
        // Итоги дня по категориям (отчёт 11): продажи дня категории в области получателя; выбор категорий — CategoryCardService.
        services.AddScoped<OneBase.Application.Telegram.Reports.CategoryDayBuilder>();
        services.AddScoped<Telegram.Reports.CategoryCardService>();
        // Еженедельный отчёт (PDF РОП / РМ / СВ / ТП): модель из расчётов «Продаж», KPI, «Акций», «Остатков», DSO; формулы целей — раздел WeeklyReport.
        services.AddSingleton(config.GetSection("WeeklyReport").Get<OneBase.Application.Telegram.Weekly.WeeklyReportOptions>()
                              ?? new OneBase.Application.Telegram.Weekly.WeeklyReportOptions());
        services.AddScoped<OneBase.Application.Telegram.Weekly.WeeklyReportBuilder>();
        services.AddSingleton<OneBase.Application.Telegram.Weekly.IWeeklyPdfRenderer, OneBase.Infrastructure.Telegram.Reports.WeeklyPdfRenderer>();
        services.AddScoped<Telegram.Reports.TelegramReportSender>();
        services.AddScoped<Telegram.Reports.WeeklyPdfService>();
        services.AddScoped<Telegram.Reports.TelegramReportService>();
        services.AddScoped<Telegram.Reports.IncentiveSettingsService>();
        services.AddScoped<Telegram.Reports.IncentiveSleepingService>();
        services.AddScoped<Telegram.Reports.IncentivePayoutsService>();
        services.AddScoped<Telegram.Reports.IncentiveWebService>();
        services.AddScoped<OneBase.Application.Telegram.Incentive.IncentiveResultsService>();
        services.AddSingleton<Telegram.Reports.TelegramReportRunner>();
        // Автоотчёты Telegram (утро, день, вечер, дневные планы ТП, акции) строятся по данным «Продаж» Linko — без модуля sales не запускаются.
        if (salesModule && isolation.AllowOutbound<Telegram.Reports.TelegramReportWorker>("Telegram: автоотчёты по расписанию"))
        {
            services.AddHostedService<Telegram.Reports.TelegramReportWorker>();
        }

        // Раздел «Задачи» OneBase: задачи отделов и проектов, уведомления пользователей, напоминания о сроках.
        services.AddScoped<OneBase.Application.Work.UserNotifier>();
        services.AddScoped<OneBase.Application.Work.WorkTaskService>();
        // CRM: клиенты, сделки, оборудование у клиентов, история и шаги, справочники.
        services.AddScoped<OneBase.Application.Crm.CrmService>();
        services.AddScoped<OneBase.Application.Crm.ServiceTicketSync>();
        services.AddScoped<OneBase.Application.Crm.CrmImportService>();
        services.AddScoped<OneBase.Application.Crm.CrmSheetsImportService>();
        services.AddScoped<OneBase.Application.Crm.GoodsImportService>();
        services.AddScoped<OneBase.Application.Work.DepartmentSettingsService>();
        services.AddScoped<OneBase.Application.Work.CalendarService>();
        services.AddScoped<OneBase.Application.Work.NotificationCenter>();

        // Telegram отделов: общая очередь исходящих (ответы ИИ-агентов отделов и сотрудников) и её отправка.
        services.AddSingleton<OneBase.Application.Telegram.Outbox.TelegramOutboxSignal>();
        services.AddScoped<OneBase.Application.Telegram.Outbox.TelegramOutbox>();
        services.AddScoped<OneBase.Application.Telegram.Outbox.TelegramOutboxRunner>();
        if (isolation.AllowOutbound<Telegram.TelegramOutboxWorker>("Telegram: исходящие отделов (ответы ИИ-агентов и сотрудников)"))
        {
            services.AddHostedService<Telegram.TelegramOutboxWorker>();
        }

        // ИИ-агенты отделов («Настройки → ИИ-агенты»): настройки, журнал ответов, доставка ответов с паузой «как человек»; Telegram-обработчик
        // для отделов без своего (снабжение, финансы…) — сам агент (OneBase.AI) отвечает, только если включён. Журнал ответов старше 90 дней
        // удаляет внутренняя служба (наружу не ходит).
        services.AddScoped<OneBase.Application.Agents.DialogAgentDelivery>();
        services.AddScoped<OneBase.Application.Agents.DialogAgentService>();
        services.AddScoped<OneBase.Application.Agents.DialogAgentAccounts>();
        services.AddScoped<OneBase.Application.Agents.DialogAgentHealth>();
        services.AddScoped<OneBase.Application.Telegram.Routing.ITelegramDepartmentHandler, OneBase.Application.Agents.AssistantTelegramHandler>();
        services.AddScoped<OneBase.Application.Telegram.Outbox.ITelegramOutboxObserver, OneBase.Application.Agents.DialogAgentOutboxObserver>();
        services.AddHostedService<Telegram.DialogAgentRetentionWorker>();

        // Раздел «Заявки» (снабжение): заявки на закупку, номера документов без повторов.
        services.AddScoped<OneBase.Application.Procurement.IProcurementNumbers, Persistence.ProcurementNumbers>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementStockLedger>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementRequestService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementStockService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementWarehouseService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementBatchService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementQualityService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementDocumentService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementSupplierService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementStockImportService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementOrderService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementReceiptService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementPurchaseService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementTenderService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementArrivalService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementHomeService>();
        // Настраиваемые закупки: универсальные процессы (версии, проверка схем) и «Настройки → Закупки».
        services.AddScoped<OneBase.Application.Workflow.WorkflowDefinitionService>();
        services.AddScoped<OneBase.Application.Procurement.Setup.ProcurementSetupService>();
        // Исполнение процессов: движок и предметы (заявка на закупку); заявки по типам закупки и их этапы.
        services.AddScoped<OneBase.Application.Workflow.WorkflowEngine>();
        services.AddScoped<OneBase.Application.Procurement.Process.ProcurementPaymentSchedule>();
        services.AddScoped<OneBase.Application.Workflow.IWorkflowTick>(sp => sp.GetRequiredService<OneBase.Application.Procurement.Process.ProcurementPaymentSchedule>());
        // Уведомления и правила автоматизации закупок — после графика платежей (новые строки графика сразу видны правилам сроков).
        services.AddScoped<OneBase.Application.Procurement.Process.ProcurementAutomation>();
        services.AddScoped<OneBase.Application.Workflow.IWorkflowTick>(sp => sp.GetRequiredService<OneBase.Application.Procurement.Process.ProcurementAutomation>());
        services.AddScoped<OneBase.Application.Procurement.Process.IProcurementServicePayment, OneBase.Application.Crm.ServiceProcurementPayment>();
        services.AddScoped<OneBase.Application.Procurement.Process.ProcurementProcessSubject>();
        services.AddScoped<OneBase.Application.Workflow.IWorkflowSubject>(sp => sp.GetRequiredService<OneBase.Application.Procurement.Process.ProcurementProcessSubject>());
        services.AddScoped<OneBase.Application.Procurement.Process.ProcurementProcessService>();
        services.AddScoped<OneBase.Application.Procurement.Process.ProcurementPaymentService>();
        services.AddScoped<OneBase.Application.Procurement.IServiceSupplyProcess>(sp => sp.GetRequiredService<OneBase.Application.Procurement.Process.ProcurementProcessService>());
        // Сроки этапов, ожидания и их уведомления — фоновый обработчик; в копии для проверки не запускается (пишет людям).
        if (isolation.AllowOutbound<Workflow.WorkflowTimerWorker>("Процессы: сроки этапов и ожидания"))
        {
            services.AddHostedService<Workflow.WorkflowTimerWorker>();
        }

        services.AddScoped<OneBase.Application.Sales.SalesProductPhotoService>();
        // Первичный набор фото товаров «Продаж» — в хранилище после запуска (раз на код товара); Sales:ProductPhotos:SeedOnStart=false — не ставить.
        // В копии для проверки не запускается: пишет в хранилище файлов.
        if (salesModule && config.GetValue("Sales:ProductPhotos:SeedOnStart", true) && isolation.AllowOutbound<Sales.SalesProductPhotoSeedWorker>("Фото товаров «Продаж»: первичный набор в хранилище"))
        {
            services.AddHostedService<Sales.SalesProductPhotoSeedWorker>();
        }
        // 1С:Бухгалтерия → OneBase: данные пишет только внутренний API по пакетам от службы интеграции (отдельный контейнер), сам API в 1С не ходит.

        services.AddSingleton<OneBase.Application.Finance.IOneCSettingsStore, OneC.OneCSettingsStore>();
        services.AddScoped<OneBase.Application.Finance.OneCImportService>();
        services.AddScoped<OneBase.Application.Finance.OneCSyncService>();
        services.AddScoped<OneBase.Application.Finance.OneCAdminService>();
        services.AddScoped<OneBase.Application.Finance.FinanceReportService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementReminderService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementAnalyticsService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementReportService>();
        services.AddScoped<OneBase.Application.Procurement.ProcurementInsightService>();
        if (isolation.AllowOutbound<Work.WorkTaskReminderWorker>("Задачи и снабжение: напоминания о сроках"))
        {
            services.AddHostedService<Work.WorkTaskReminderWorker>();
        }

        // Web Push (Lib.Net.Http.WebPush: aes128gcm + VAPID, как требует и Apple). Ключи VAPID — в базе, токены — в памяти
        // (Apple просит не обновлять JWT чаще раза в час); повтор по 429 — не больше двух раз.
        services.AddMemoryCache();
        services.AddMemoryVapidTokenCache();
        services.AddPushServiceClient(o => o.MaxRetriesAfter = 2);
        services.AddSingleton<Push.PushKeyProvider>();
        if (isolation.AllowOutbound<Push.PushSender>("Push-уведомления"))
        {
            services.AddHostedService<Push.PushSender>();
        }

        // Проверка восстановленной копии: миграции, ключи, расшифровка секретов, ссылки на файлы (GET /api/recovery/check).
        services.AddScoped<Recovery.RecoveryCheckService>();

        // «Аналитик» (OneBase Intelligence): каталог базы, аналитический движок только на чтение, аналитика отделов, фоновые задачи.
        Analytik.AnalytikRegistration.AddAnalytik(services, config);

        // «AI-финансист»: бот Telegram (Bot API) принимает финансовые документы сотрудников в личке и в группах юрлиц.
        FinanceAgent.FinanceAgentRegistration.AddFinanceAgent(services, isolation);

        return services;
    }
}
