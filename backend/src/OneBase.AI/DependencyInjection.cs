using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OneBase.AI.Agents;
using OneBase.AI.Approvals;
using OneBase.AI.Consultant;
using OneBase.AI.Gateway;
using OneBase.AI.Llm;
using OneBase.AI.Providers;
using OneBase.AI.Security;
using OneBase.AI.Tools;
using OneBase.AI.Tools.Data;

namespace OneBase.AI;

public static class DependencyInjection
{
    public static IServiceCollection AddAi(this IServiceCollection services, IConfiguration config)
    {
        // Копия для проверки (Recovery:Isolated): AI по расписанию и Telegram-агент не запускаются, платные вызовы заблокированы (AiSafetyOptions).
        var isolation = OneBase.Application.Recovery.RecoveryIsolation.Register(services, config[OneBase.Application.Recovery.RecoveryIsolation.ConfigKey]);

        // Ключи провайдеров задаются в «Настройки → AI»; переменные окружения — запасной вариант.
        // Ни провайдер, ни модель в окружении не заданы — основная модель по умолчанию Claude.
        var provider = Value(config, "Llm:Provider", "LLM_PROVIDER");
        var model = Value(config, "Llm:Model", "LLM_MODEL");
        if (provider is null && model is null)
        {
            (provider, model) = (AnthropicProvider.ProviderCode, AnthropicProvider.DefaultModel);
        }

        services.AddSingleton(new AiEnvironment
        {
            Provider = provider,
            ApiKey = config["Llm:ApiKey"] ?? config["LLM_API_KEY"],
            Model = model,
            EmbeddingModel = config["Llm:EmbeddingModel"] ?? config["EMBEDDING_MODEL"],
            OpenAiApiKey = config["OPENAI_API_KEY"],
            AnthropicApiKey = config["ANTHROPIC_API_KEY"],
        });

        // Провайдеры LLM. Новый провайдер — ещё одна реализация IAiProvider.
        services.AddHttpClient(OpenAiProvider.ProviderCode, http => http.Timeout = Timeout.InfiniteTimeSpan);
        services.AddHttpClient(AnthropicProvider.ProviderCode, http => http.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton<IAiProvider, OpenAiProvider>();
        services.AddSingleton<IAiProvider, AnthropicProvider>();
        services.AddSingleton<AiProviderRegistry>();
        // Защита от платных вызовов для проверок и стендов (Ai:Safety): эмулятор, блокировка, лимиты процесса.
        services.AddSingleton(AiSafetyOptions.From(config));
        services.AddSingleton<AiSettingsStore>();
        services.AddSingleton<IAiSettingsSource>(sp => sp.GetRequiredService<AiSettingsStore>());

        // Учёт вызовов моделей (токены, стоимость), бюджет и лимит одновременных вызовов, AI-журнал запросов.
        services.AddSingleton<OneBase.AI.Monitoring.IAiLimits, OneBase.AI.Monitoring.AiLimits>();
        services.AddSingleton<IAiUsageRecorder, OneBase.AI.Monitoring.DbUsageRecorder>();
        services.AddScoped<OneBase.AI.Monitoring.AiAuditService>();
        // Модели по категориям простых задач: сравнение исходной модели и модели категории (фон и эталонный набор).
        services.AddSingleton<OneBase.AI.Monitoring.IModelComparisons, OneBase.AI.Monitoring.ModelComparisons>();
        services.AddScoped<OneBase.AI.Monitoring.RoutingEvaluation>();
        // AI-диспетчер задач: предложения по данным OneBase, создаются задачами только после подтверждения руководителем.
        services.AddScoped<OneBase.AI.Work.TaskSuggestionService>();
        services.AddSingleton<OneBase.AI.Work.DailyPlanQueue>();
        services.AddScoped<OneBase.AI.Work.DailyPlanService>();
        services.AddSingleton<OneBase.AI.Monitoring.RoutingEvaluationRunner>();
        services.AddSingleton<AiGateway>();
        services.AddSingleton<IAiGateway>(sp => sp.GetRequiredService<AiGateway>());
        services.AddSingleton<ILlmClient>(sp => sp.GetRequiredService<AiGateway>());

        // «Источники данных»: ИИ предлагает сопоставление столбцов Google Sheets с полями OneBase (только предложение — сохраняет человек).
        services.AddSingleton<OneBase.Application.DataSources.ISheetMappingAdvisor, DataSources.SheetMappingAdvisor>();
        services.AddScoped<AiModelCatalog>();

        // AI-сотрудники: настройки, права пользователя, выполнение задач.
        services.AddScoped<IUserPermissions, UserPermissions>();
        services.AddScoped<AiAgentStore>();
        services.AddScoped<SalesGlossary>();
        services.AddScoped<OneBase.Application.Sales.ISalesWarmStep, SalesToolsWarmStep>();
        services.AddScoped<AgentRunner>();
        services.AddSingleton(new AgentRunnerOptions(int.TryParse(config["Ai:Agents:MaxParallelTools"], out var parallelTools) && parallelTools > 0 ? parallelTools : 4));

        // Консультант: чаты и движок ответа.
        // Консультант: маршрутизация → AI-сотрудники параллельно → единый ответ.
        // Проактивный анализ: правила по данным OneBase по расписанию → AI Alerts.
        services.AddSingleton(new OneBase.AI.Proactive.ProactiveOptions
        {
            IntervalMinutes = int.TryParse(config["Ai:Proactive:IntervalMinutes"], out var interval) ? interval : 60,
        });
        services.AddSingleton<OneBase.AI.Proactive.ProactiveStatus>();
        services.AddScoped<OneBase.AI.Proactive.ProactiveAnalyzer>();
        if (isolation.AllowOutbound<OneBase.AI.Proactive.ProactiveAnalysisWorker>("AI: проактивный анализ по расписанию"))
        {
            services.AddHostedService<OneBase.AI.Proactive.ProactiveAnalysisWorker>();
        }

        if (isolation.AllowOutbound<OneBase.AI.Work.DailyPlanWorker>("AI: план на день"))
        {
            services.AddHostedService<OneBase.AI.Work.DailyPlanWorker>();
        }

        services.AddScoped<OneBase.AI.Memory.AiMemoryStore>();
        services.AddScoped<OneBase.AI.Orchestration.AiRouter>();
        services.AddScoped<OneBase.AI.Orchestration.AgentOrchestrator>();
        services.AddScoped<IConsultantEngine, OneBase.AI.Orchestration.OrchestratedConsultantEngine>();
        // Кэш ответов: тот же первый вопрос того же пользователя при неизменных данных — без вызовов модели (Ai:AnswerCache:Minutes, 0 — выкл.).
        services.AddSingleton(config.GetSection(AnswerCacheOptions.Section).Get<AnswerCacheOptions>() ?? new AnswerCacheOptions());
        services.AddScoped<ConsultantAnswerCache>();
        services.AddScoped<ConsultantChatService>();
        services.AddScoped<OneBase.AI.Reports.ReportService>();
        // Telegram: входящие из очереди TelegramInbox (её наполняет клиент Telegram из Infrastructure) → маршрутизатор → обработчик
        // подразделения. Продажи — AI-агент продаж; у HR обработчик появится вместе с рекрутером.
        services.AddScoped<OneBase.AI.Telegram.TelegramAgentService>();
        services.AddScoped<OneBase.Application.Telegram.Routing.ITelegramDepartmentHandler, OneBase.AI.Telegram.SalesTelegramHandler>();
        // Подбор: AI-рекрутер в диалогах HR (ИИ-агент «Рекрутер» из «Настройки → ИИ-агенты»: работает, только если агент включён и у вакансии
        // включён AI-рекрутер), оценка резюме, тексты объявлений; фото и сканы резюме читает модель.
        services.AddScoped<OneBase.Application.Recruitment.Telegram.IRecruiterAgent, OneBase.AI.Recruitment.RecruiterAgent>();
        services.AddScoped<OneBase.Application.Recruitment.ICandidateScorer, OneBase.AI.Recruitment.CandidateScoring>();
        // AI-вопросы вакансии (анализ и набор) и краткое резюме кандидата в отчёте AI-интервью — платные вызовы в очереди заданий подбора.
        services.AddScoped<OneBase.Application.Recruitment.IVacancyQuestionGenerator, OneBase.AI.Recruitment.VacancyQuestionGenerator>();
        services.AddScoped<OneBase.Application.Recruitment.IInterviewReportWriter, OneBase.AI.Recruitment.InterviewReportWriter>();
        // «HeadHunter AI Search»: запрос поиска по описанию вакансии и оценка соответствия найденного резюме (платные вызовы).
        services.AddScoped<OneBase.Application.Recruitment.Hh.IHhQueryWriter, OneBase.AI.Recruitment.HhQueryWriter>();
        services.AddScoped<OneBase.Application.Recruitment.Hh.IHhMatchAnalyzer, OneBase.AI.Recruitment.HhMatchAnalyzer>();
        services.AddScoped<OneBase.Application.Recruitment.Screening.ICandidateComparer, OneBase.AI.Recruitment.CandidateComparer>();
        services.AddScoped<OneBase.Application.Recruitment.Documents.IResumeAnalyzer, OneBase.AI.Recruitment.ResumeAnalyzer>();
        services.AddScoped<OneBase.Application.Abstractions.IDocumentVisionReader, OneBase.AI.Documents.DocumentVisionReader>();
        // ИИ-агенты остальных отделов (помощники) и «Проверка» агента в настройках.
        services.AddScoped<OneBase.Application.Agents.IAssistantAgent, OneBase.AI.DialogAgents.AssistantAgent>();
        services.AddScoped<OneBase.AI.DialogAgents.DialogAgentTester>();
        if (isolation.AllowOutbound<OneBase.AI.Telegram.TelegramAgentWorker>("Telegram: ответы AI-агента"))
        {
            services.AddHostedService<OneBase.AI.Telegram.TelegramAgentWorker>();
        }

        // Рассылки: мастер и управление (сервис), очередь в PostgreSQL (runner) и фоновая отправка.
        services.AddScoped<OneBase.AI.Telegram.TelegramCampaignService>();
        services.AddSingleton<OneBase.AI.Telegram.TelegramCampaignRunner>();
        if (isolation.AllowOutbound<OneBase.AI.Telegram.TelegramCampaignWorker>("Telegram: рассылки"))
        {
            services.AddHostedService<OneBase.AI.Telegram.TelegramCampaignWorker>();
        }

        // Голос консультанта: вопрос голосом и озвучка ответа (OpenAI audio; ключ — из «Настройки → AI»).
        services.AddSingleton(config.GetSection(OneBase.AI.Voice.VoiceOptions.Section).Get<OneBase.AI.Voice.VoiceOptions>()
                              ?? new OneBase.AI.Voice.VoiceOptions());
        services.AddScoped<OneBase.AI.Voice.VoiceService>();

        // AI Data Manager: Claude (официальный SDK) + инструменты чтения и подготовки планов изменений.
        // Применение — только по подтверждению администратора (DataManagerChatService.ApplyAsync), у модели такого инструмента нет.
        services.AddSingleton<OneBase.AI.DataManager.IDataManagerModel, OneBase.AI.DataManager.ClaudeDataManagerModel>();
        services.AddScoped<OneBase.AI.DataManager.DataManagerTools>();
        services.AddScoped<OneBase.AI.DataManager.DataManagerChatService>();

        services.AddScoped<ITool, DelegateToAgentTool>();

        // Инструменты данных OneBase — только чтение, с правами пользователя.
        services.AddScoped<ITool, GetSalesTool>();
        services.AddScoped<ITool, GetSalesByBranchTool>();
        services.AddScoped<ITool, GetSalesByEmployeeTool>();
        services.AddScoped<ITool, GetProblemAgentsTool>();
        services.AddScoped<ITool, GetProductsTool>();
        services.AddScoped<ITool, FindProductsTool>();
        services.AddScoped<ITool, GetCustomersTool>();
        services.AddScoped<ITool, GetLapsedCustomersTool>();
        services.AddScoped<ITool, GetVisitsTool>();
        services.AddScoped<ITool, GetSalesDaysTool>();
        services.AddScoped<ITool, GetSalesPeriodTool>();
        services.AddScoped<ITool, GetTelegramTool>();
        services.AddScoped<ITool, GetSalesKpiTool>();
        services.AddScoped<ITool, GetSalesTrendTool>();
        services.AddScoped<ITool, GetSkuSalesTool>();
        services.AddScoped<ITool, GetExportSalesTool>();
        services.AddScoped<ITool, GetDealerPnlTool>();
        services.AddScoped<ITool, GetInventoryTool>();
        // Снабжение: 12 инструментов только для чтения с правами и областью видимости пользователя.
        services.AddScoped<ITool, GetProcurementOverviewTool>();
        services.AddScoped<ITool, GetPurchaseRequestsTool>();
        services.AddScoped<ITool, GetPendingApprovalsTool>();
        services.AddScoped<ITool, GetPurchaseOrdersTool>();
        services.AddScoped<ITool, GetOverdueDeliveriesTool>();
        services.AddScoped<ITool, GetWarehouseStockTool>();
        services.AddScoped<ITool, GetSupplierHistoryTool>();
        services.AddScoped<ITool, CompareSupplierOffersTool>();
        services.AddScoped<ITool, GetProcurementExpensesTool>();
        services.AddScoped<ITool, GetProcurementEmployeeKpiTool>();
        services.AddScoped<ITool, GetLowStockItemsTool>();
        services.AddScoped<ITool, GetPurchasePriceHistoryTool>();
        services.AddScoped<ITool, GetStockReloadTool>();
        services.AddScoped<ITool, GetOutstockTool>();
        services.AddScoped<ITool, GetDepartmentTasksTool>();
        services.AddScoped<ITool, GetWorkProjectsTool>();
        services.AddScoped<ITool, GetAiAlertsTool>();

        // HR (Verifix): посещаемость за день, сотрудники, карточка, опоздания и отсутствия, табель — расчёты HrService.
        services.AddScoped<ITool, GetHrDayTool>();
        services.AddScoped<ITool, GetHrEmployeesTool>();
        services.AddScoped<ITool, GetHrEmployeeTool>();
        services.AddScoped<ITool, GetHrDeviationsTool>();
        services.AddScoped<ITool, GetHrTimesheetTool>();
        services.AddScoped<ITool, GetHrLeadersTool>();
        services.AddScoped<ITool, GetPrimaryShipmentsTool>();
        services.AddScoped<ITool, GetPaymentsTool>();
        services.AddScoped<ITool, GetSuppliersTool>();
        services.AddScoped<ITool, GetPricesTool>();
        services.AddScoped<ITool, SearchKnowledgeTool>();

        // Детализация до записей: карточки ТП и точки, визиты по точкам, заказы с позициями, KPI, «Акции», «Акт сверки», DSO.
        services.AddScoped<ITool, GetAgentTool>();
        services.AddScoped<ITool, GetAgentVisitsTool>();
        services.AddScoped<ITool, GetStoreTool>();
        services.AddScoped<ITool, GetOrdersTool>();
        services.AddScoped<ITool, GetKpiTool>();
        services.AddScoped<ITool, GetPromoTool>();
        services.AddScoped<ITool, GetAktTool>();
        services.AddScoped<ITool, GetDsoTool>();
        // Бухгалтерия 1С (факт): только чтение, право «Финансы» и доступ AI, включённый администратором.
        services.AddScoped<ITool, Tools.Data.FinanceOverviewTool>();
        services.AddScoped<ITool, Tools.Data.FinancePnlTool>();
        services.AddScoped<ITool, Tools.Data.FinanceCompareTool>();
        services.AddScoped<ITool, Tools.Data.FinanceCashFlowTool>();
        services.AddScoped<ITool, Tools.Data.FinanceSettlementsTool>();
        services.AddScoped<ITool, Tools.Data.FinanceAccountsTool>();
        services.AddScoped<ITool, Tools.Data.FinanceOperationsTool>();
        services.AddScoped<ITool, Tools.Data.FinanceAnomaliesTool>();
        services.AddScoped<ITool, Tools.Data.FinanceEntriesTool>();

        // Разделы компании: CRM, ВЭД и партии, KPI, сервис, товары, план финансов, вопросы руководства и сводка — только чтение, права разделов.
        services.AddScoped<ITool, Tools.Data.GetCrmPipelineTool>();
        services.AddScoped<ITool, Tools.Data.GetCrmDebtsTool>();
        services.AddScoped<ITool, Tools.Data.GetManagerKpiTool>();
        services.AddScoped<ITool, Tools.Data.GetTradeTool>();
        services.AddScoped<ITool, Tools.Data.GetServiceTicketsTool>();
        services.AddScoped<ITool, Tools.Data.GetGoodsStockTool>();
        services.AddScoped<ITool, Tools.Data.GetPaymentCalendarTool>();
        services.AddScoped<ITool, Tools.Data.GetIssuesTool>();
        services.AddScoped<ITool, Tools.Data.GetManagementSummaryTool>();

        // База знаний: документы, фрагменты, полнотекстовый и семантический поиск.
        services.AddScoped<OneBase.AI.Knowledge.KnowledgeService>();
        services.AddScoped<IToolRegistry, ToolRegistry>();
        services.AddScoped<ToolExecutor>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<IAiDirector, AiDirector>();

        // «Аналитик» (OneBase Intelligence): аналитика отделов, прогнозы, риски, отчёты, AI-аналитик и его инструменты, фоновые задачи.
        Analytik.AnalytikAiRegistration.AddAnalytikAi(services,
            config.GetSection("Analytik").Get<OneBase.Application.Analytik.AnalytikOptions>() ?? new OneBase.Application.Analytik.AnalytikOptions(), isolation);

        return services;
    }

    /// <summary>Значение настройки или переменной окружения; пустая строка (docker-compose передаёт незаданные как "") — как не задано.</summary>
    private static string? Value(IConfiguration config, string key, string variable) =>
        !string.IsNullOrWhiteSpace(config[key]) ? config[key]
        : !string.IsNullOrWhiteSpace(config[variable]) ? config[variable]
        : null;
}
