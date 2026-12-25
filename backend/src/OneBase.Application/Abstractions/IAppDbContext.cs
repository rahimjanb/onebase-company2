using Microsoft.EntityFrameworkCore;
using OneBase.Domain.AI;
using OneBase.Domain.Audit;
using OneBase.Domain.Files;
using OneBase.Domain.Identity;
using OneBase.Domain.Sales;

namespace OneBase.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<UserSession> UserSessions { get; }
    DbSet<Role> Roles { get; }
    DbSet<Department> Departments { get; }

    DbSet<Folder> Folders { get; }
    DbSet<FileItem> Files { get; }
    DbSet<FileVersion> FileVersions { get; }
    DbSet<ResourcePermission> ResourcePermissions { get; }
    DbSet<FileConnection> FileConnections { get; }

    DbSet<AuditLog> AuditLogs { get; }
    DbSet<SystemLog> SystemLogs { get; }

    DbSet<AgentToolGrant> AgentToolGrants { get; }
    DbSet<ApprovalRequest> ApprovalRequests { get; }

    DbSet<AiProvider> AiProviders { get; }
    DbSet<AiModel> AiModels { get; }
    DbSet<AiSettings> AiSettings { get; }
    DbSet<AiConversation> AiConversations { get; }
    DbSet<AiMessage> AiMessages { get; }
    DbSet<AiReport> AiReports { get; }
    DbSet<AiDailyPlan> AiDailyPlans { get; }
    DbSet<AiAgent> AiAgents { get; }
    DbSet<AiAgentKnowledgeSource> AiAgentKnowledgeSources { get; }
    DbSet<AiKnowledgeDocument> AiKnowledgeDocuments { get; }
    DbSet<AiKnowledgeChunk> AiKnowledgeChunks { get; }
    DbSet<AiMemory> AiMemories { get; }
    DbSet<AiAlert> AiAlerts { get; }
    DbSet<AiUsage> AiUsage { get; }
    DbSet<AiAuditLog> AiAuditLogs { get; }
    DbSet<AiModelComparison> AiModelComparisons { get; }

    // AI Data Manager: чаты, отчёты, планы изменений
    DbSet<DataConversation> DataConversations { get; }
    DbSet<DataMessage> DataMessages { get; }
    DbSet<DataFile> DataFiles { get; }
    DbSet<DataChangeSet> DataChangeSets { get; }
    DbSet<DataChangeItem> DataChangeItems { get; }

    DbSet<LinkoUser> LinkoUsers { get; }
    DbSet<LinkoMarket> LinkoMarkets { get; }
    DbSet<LinkoProduct> LinkoProducts { get; }
    DbSet<LinkoProductType> LinkoProductTypes { get; }
    DbSet<LinkoMarketUser> LinkoMarketUsers { get; }
    DbSet<LinkoOrder> LinkoOrders { get; }
    DbSet<LinkoOrderLine> LinkoOrderLines { get; }
    DbSet<LinkoOrderReturn> LinkoOrderReturns { get; }
    DbSet<LinkoOrderReturnLine> LinkoOrderReturnLines { get; }
    DbSet<LinkoVisit> LinkoVisits { get; }
    DbSet<LinkoKpiPlan> LinkoKpiPlans { get; }
    DbSet<LinkoSyncState> LinkoSyncStates { get; }
    DbSet<LinkoSyncRun> LinkoSyncRuns { get; }
    DbSet<LinkoPromotion> LinkoPromotions { get; }
    DbSet<LinkoPromotionProduct> LinkoPromotionProducts { get; }
    DbSet<LinkoStock> LinkoStocks { get; }
    DbSet<LinkoProductBalance> LinkoProductBalances { get; }
    DbSet<LinkoReservation> LinkoReservations { get; }
    DbSet<LinkoStockTransfer> LinkoStockTransfers { get; }
    DbSet<LinkoStockTransferLine> LinkoStockTransferLines { get; }
    DbSet<LinkoPayment> LinkoPayments { get; }
    DbSet<LinkoPriceList> LinkoPriceLists { get; }
    DbSet<LinkoPriceListItem> LinkoPriceListItems { get; }
    DbSet<LinkoProvider> LinkoProviders { get; }
    DbSet<LinkoCurrency> LinkoCurrencies { get; }
    DbSet<LinkoContract> LinkoContracts { get; }

    DbSet<SalesDirection> SalesDirections { get; }
    DbSet<SalesRegion> SalesRegions { get; }
    DbSet<SalesAgentProfile> SalesAgentProfiles { get; }
    DbSet<SalesUserScope> SalesUserScopes { get; }
    DbSet<SalesProductPhoto> SalesProductPhotos { get; }
    DbSet<SalesProductPhotoSeed> SalesProductPhotoSeeds { get; }
    DbSet<SalesRegionPlan> SalesRegionPlans { get; }
    DbSet<SalesFactoryPlan> SalesFactoryPlans { get; }
    DbSet<SalesAgentPlan> SalesAgentPlans { get; }
    DbSet<SalesTarget> SalesTargets { get; }
    DbSet<SalesPnlValue> SalesPnlValues { get; }
    DbSet<SalesStaffPlan> SalesStaffPlans { get; }
    DbSet<SalesHoliday> SalesHolidays { get; }
    DbSet<SalesStaffIndicator> SalesStaffIndicators { get; }
    DbSet<SalesDealerLedgerEntry> SalesDealerLedger { get; }
    DbSet<SalesDealerTerm> SalesDealerTerms { get; }
    DbSet<SalesDealerSchedule> SalesDealerSchedules { get; }
    DbSet<SalesStockMorning> SalesStockMornings { get; }
    DbSet<SalesChannelPlan> SalesChannelPlans { get; }


    DbSet<OneBase.Domain.Work.WorkTask> WorkTasks { get; }
    DbSet<OneBase.Domain.Work.WorkTaskChecklistItem> WorkTaskChecklist { get; }
    DbSet<OneBase.Domain.Work.WorkTaskComment> WorkTaskComments { get; }
    DbSet<OneBase.Domain.Work.WorkTaskAttachment> WorkTaskAttachments { get; }
    DbSet<OneBase.Domain.Work.WorkTaskEvent> WorkTaskEvents { get; }
    DbSet<OneBase.Domain.Work.WorkProject> WorkProjects { get; }

    // CRM
    DbSet<OneBase.Domain.Crm.CrmDictionaryItem> CrmDictionary { get; }
    DbSet<OneBase.Domain.Crm.CrmClient> CrmClients { get; }
    DbSet<OneBase.Domain.Crm.CrmClientDirection> CrmClientDirections { get; }
    DbSet<OneBase.Domain.Crm.CrmContact> CrmContacts { get; }
    DbSet<OneBase.Domain.Crm.CrmEquipment> CrmEquipment { get; }
    DbSet<OneBase.Domain.Crm.CrmDeal> CrmDeals { get; }
    DbSet<OneBase.Domain.Crm.CrmDealPayment> CrmDealPayments { get; }
    DbSet<OneBase.Domain.Crm.CrmDealFile> CrmDealFiles { get; }
    DbSet<OneBase.Domain.Crm.CrmActivity> CrmActivities { get; }
    DbSet<OneBase.Domain.Crm.CrmSale> CrmSales { get; }
    DbSet<OneBase.Domain.Crm.CrmReceipt> CrmReceipts { get; }
    DbSet<OneBase.Domain.Crm.CrmSaleDocument> CrmSaleDocuments { get; }
    DbSet<OneBase.Domain.Crm.CrmChange> CrmChanges { get; }
    DbSet<OneBase.Domain.Crm.CrmQuote> CrmQuotes { get; }
    DbSet<OneBase.Domain.Crm.CrmQuoteLine> CrmQuoteLines { get; }
    DbSet<OneBase.Domain.Crm.CrmQuoteUnit> CrmQuoteUnits { get; }
    DbSet<OneBase.Domain.Crm.CrmQuoteSettings> CrmQuoteSettings { get; }
    DbSet<OneBase.Domain.Crm.CrmSheetImportRun> CrmSheetImportRuns { get; }
    DbSet<OneBase.Domain.Crm.CrmSheetImportLink> CrmSheetImportLinks { get; }
    DbSet<OneBase.Domain.Crm.CrmCatalogModel> CrmCatalogModels { get; }
    DbSet<OneBase.Domain.Crm.CrmCatalogPart> CrmCatalogParts { get; }
    DbSet<OneBase.Domain.Crm.CrmCatalogUsage> CrmCatalogUsages { get; }
    DbSet<OneBase.Domain.Crm.CrmRequest> CrmRequests { get; }
    DbSet<OneBase.Domain.Crm.CrmGoodsItem> CrmGoodsItems { get; }
    DbSet<OneBase.Domain.Crm.CrmStockCount> CrmStockCounts { get; }
    DbSet<OneBase.Domain.Crm.CrmStockCountLine> CrmStockCountLines { get; }
    DbSet<OneBase.Domain.Crm.CrmGoodsOrder> CrmGoodsOrders { get; }
    DbSet<OneBase.Domain.Crm.CrmGoodsFileSale> CrmGoodsFileSales { get; }
    DbSet<OneBase.Domain.Crm.CrmGoodsAlert> CrmGoodsAlerts { get; }
    DbSet<OneBase.Domain.Crm.CrmServiceTicket> CrmServiceTickets { get; }
    DbSet<OneBase.Domain.Crm.CrmServiceVisit> CrmServiceVisits { get; }
    DbSet<OneBase.Domain.Crm.CrmServicePart> CrmServiceParts { get; }
    DbSet<OneBase.Domain.Crm.CrmServiceEvent> CrmServiceEvents { get; }
    DbSet<OneBase.Domain.Crm.CrmServicePayment> CrmServicePayments { get; }
    DbSet<OneBase.Domain.Crm.CrmShipment> CrmShipments { get; }
    DbSet<OneBase.Domain.Crm.CrmShipmentCost> CrmShipmentCosts { get; }
    DbSet<OneBase.Domain.Crm.CrmLot> CrmLots { get; }
    DbSet<OneBase.Domain.Crm.CrmLotTruck> CrmLotTrucks { get; }
    DbSet<OneBase.Domain.Crm.CrmManagerTarget> CrmManagerTargets { get; }
    DbSet<OneBase.Domain.Crm.ManageIssue> ManageIssues { get; }
    DbSet<OneBase.Domain.Crm.ManageIssueNote> ManageIssueNotes { get; }
    DbSet<OneBase.Domain.Crm.ManageDigestSubscription> ManageDigestSubscriptions { get; }
    DbSet<OneBase.Domain.Crm.FinanceGroupDirection> FinanceGroupDirections { get; }
    DbSet<OneBase.Domain.Crm.FinanceRate> FinanceRates { get; }
    DbSet<OneBase.Domain.Crm.FinanceLoan> FinanceLoans { get; }
    DbSet<OneBase.Domain.Crm.FinanceLoanPayment> FinanceLoanPayments { get; }
    DbSet<OneBase.Domain.Crm.FinancePlannedPayment> FinancePlannedPayments { get; }
    DbSet<OneBase.Domain.Crm.FinanceBudgetLine> FinanceBudgetLines { get; }
    DbSet<OneBase.Domain.Crm.FinanceCashExpense> FinanceCashExpenses { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceLegalEntity> FinanceLegalEntities { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceLegalEntityAccess> FinanceLegalEntityAccess { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceAgentBot> FinanceAgentBots { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceAgentUser> FinanceAgentUsers { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceAgentGroup> FinanceAgentGroups { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceAgentGroupUser> FinanceAgentGroupUsers { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceAgentUpdate> FinanceAgentUpdates { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceAgentDocument> FinanceAgentDocuments { get; }
    DbSet<OneBase.Domain.FinanceAgent.CashFlowItem> CashFlowItems { get; }
    DbSet<OneBase.Domain.FinanceAgent.FinanceBankAccount> FinanceBankAccounts { get; }
    DbSet<OneBase.Domain.FinanceAgent.CashFlowOperation> CashFlowOperations { get; }
    DbSet<OneBase.Domain.FinanceAgent.CashFlowOperationChange> CashFlowOperationChanges { get; }
    DbSet<OneBase.Domain.FinanceAgent.CashFlowImport> CashFlowImports { get; }
    DbSet<OneBase.Domain.FinanceAgent.ClassificationRule> ClassificationRules { get; }
    DbSet<OneBase.Domain.FinanceAgent.ClassificationRuleChange> ClassificationRuleChanges { get; }
    DbSet<OneBase.Domain.FinanceAgent.PaymentMatch> PaymentMatches { get; }
    DbSet<OneBase.Domain.FinanceAgent.CashFlowSettings> CashFlowSettings { get; }
    DbSet<OneBase.Domain.Work.WorkProjectMember> WorkProjectMembers { get; }
    DbSet<OneBase.Domain.Work.WorkDepartmentHead> WorkDepartmentHeads { get; }
    DbSet<OneBase.Domain.Work.WorkTaskSuggestion> WorkTaskSuggestions { get; }
    DbSet<OneBase.Domain.Work.UserNotification> UserNotifications { get; }
    DbSet<OneBase.Domain.Work.CalendarEvent> CalendarEvents { get; }
    DbSet<OneBase.Domain.Work.CalendarEventParticipant> CalendarEventParticipants { get; }

    // Снабжение: заявки на закупку, позиции, категории, единицы, история, вложения.
    DbSet<OneBase.Domain.Procurement.ProcurementRequest> ProcurementRequests { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementRequestItem> ProcurementRequestItems { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementCategory> ProcurementCategories { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementUnit> ProcurementUnits { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementAuditLog> ProcurementAuditLogs { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementDocument> ProcurementDocuments { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementItem> ProcurementItems { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementWarehouse> ProcurementWarehouses { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementWarehouseKeeper> ProcurementWarehouseKeepers { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementBatch> ProcurementBatches { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementBatchBalance> ProcurementBatchBalances { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementQualitySpec> ProcurementQualitySpecs { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementQualityCheck> ProcurementQualityChecks { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementQualityResult> ProcurementQualityResults { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementQualityApprover> ProcurementQualityApprovers { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementItemUnit> ProcurementItemUnits { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementStockBalance> ProcurementStockBalances { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementStockDocument> ProcurementStockDocuments { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementReceiptLine> ProcurementReceiptLines { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementDigest> ProcurementDigests { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementEscalation> ProcurementEscalations { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementStockMovement> ProcurementStockMovements { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementStockReservation> ProcurementStockReservations { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementApproval> ProcurementApprovals { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementSettings> ProcurementSettings { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementSupplier> ProcurementSuppliers { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementSupplierCategory> ProcurementSupplierCategories { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementOffer> ProcurementOffers { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementOfferItem> ProcurementOfferItems { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementPurchaseOrder> ProcurementPurchaseOrders { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementPurchaseOrderItem> ProcurementPurchaseOrderItems { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementTender> ProcurementTenders { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementSheetImport> ProcurementSheetImports { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementStockImport> ProcurementStockImports { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementStockImportRow> ProcurementStockImportRows { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementTenderItem> ProcurementTenderItems { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementOrderApproval> ProcurementOrderApprovals { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementArrival> ProcurementArrivals { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementArrivalLine> ProcurementArrivalLines { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementType> ProcurementTypes { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementPaymentTerm> ProcurementPaymentTerms { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementPaymentTermPart> ProcurementPaymentTermParts { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementApprovalRule> ProcurementApprovalRules { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementClientTerms> ProcurementClientTerms { get; }
    DbSet<OneBase.Domain.Procurement.ProcurementDocumentType> ProcurementDocumentTypes { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowDefinition> WorkflowDefinitions { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowVersion> WorkflowVersions { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowRule> WorkflowRules { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowNotificationRule> WorkflowNotificationRules { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowHoliday> WorkflowHolidays { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowSettingChange> WorkflowSettingChanges { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowInstance> WorkflowInstances { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowStep> WorkflowSteps { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowAssignment> WorkflowAssignments { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowDecision> WorkflowDecisions { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowEvent> WorkflowEvents { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowTimer> WorkflowTimers { get; }
    DbSet<OneBase.Domain.Workflow.WorkflowAutomationLog> WorkflowAutomationLogs { get; }
    DbSet<OneBase.Domain.Work.PushSubscription> PushSubscriptions { get; }
    DbSet<OneBase.Domain.Work.PushKeys> PushKeys { get; }
    DbSet<OneBase.Domain.Battle.BattleGoal> BattleGoals { get; }

    // Накопительные акции для ТП (Twizos): настройки акции и цели магазинов маршрута дня в кг.
    DbSet<OneBase.Domain.Incentive.IncentiveProgram> IncentivePrograms { get; }
    DbSet<OneBase.Domain.Incentive.IncentiveRouteTarget> IncentiveRouteTargets { get; }
    DbSet<OneBase.Domain.Incentive.IncentiveSleepingMarket> IncentiveSleepingMarkets { get; }
    DbSet<OneBase.Domain.Incentive.IncentiveDayResult> IncentiveDayResults { get; }
    DbSet<OneBase.Domain.Incentive.IncentivePayout> IncentivePayouts { get; }
    DbSet<OneBase.Domain.Incentive.IncentiveCashbackAccrual> IncentiveCashbackAccruals { get; }

    // Источники данных: привязки Google Sheets определяют владельца полей OneBase; конфликты — журнал отказов и строк с ошибками.
    DbSet<OneBase.Domain.Integrations.DataSourceConnection> DataSourceConnections { get; }
    DbSet<OneBase.Domain.Integrations.DataSourceBinding> DataSourceBindings { get; }
    DbSet<OneBase.Domain.Integrations.DataSourceConflict> DataSourceConflicts { get; }

    // Telegram: аккаунты, агент, разрешения, чаты, материалы, журнал агента, рассылки.
    DbSet<OneBase.Domain.Telegram.TelegramAccount> TelegramAccounts { get; }
    DbSet<OneBase.Domain.Telegram.TelegramAgentSettings> TelegramAgentSettings { get; }
    DbSet<OneBase.Domain.Telegram.TelegramUserPermission> TelegramUserPermissions { get; }
    DbSet<OneBase.Domain.Telegram.TelegramLinkCode> TelegramLinkCodes { get; }
    DbSet<OneBase.Domain.Telegram.TelegramChat> TelegramChats { get; }
    DbSet<OneBase.Domain.Telegram.TelegramMaterial> TelegramMaterials { get; }
    DbSet<OneBase.Domain.Telegram.TelegramMaterialChunk> TelegramMaterialChunks { get; }
    DbSet<OneBase.Domain.Telegram.TelegramIncomingMessage> TelegramIncomingMessages { get; }
    DbSet<OneBase.Domain.Telegram.TelegramAgentExecution> TelegramAgentExecutions { get; }
    DbSet<OneBase.Domain.Telegram.TelegramCampaign> TelegramCampaigns { get; }
    DbSet<OneBase.Domain.Telegram.TelegramCampaignRecipient> TelegramCampaignRecipients { get; }
    DbSet<OneBase.Domain.Telegram.TelegramCampaignAttachment> TelegramCampaignAttachments { get; }
    DbSet<OneBase.Domain.Telegram.TelegramAccountDepartment> TelegramAccountDepartments { get; }
    DbSet<OneBase.Domain.Telegram.TelegramConversation> TelegramConversations { get; }

    // Автоотчёты в Telegram: настройки, расписания, получатели, журнал отправок.
    DbSet<OneBase.Domain.Telegram.TelegramReportSettings> TelegramReportSettings { get; }
    DbSet<OneBase.Domain.Telegram.TelegramReportSchedule> TelegramReportSchedules { get; }
    DbSet<OneBase.Domain.Telegram.TelegramReportSubscription> TelegramReportSubscriptions { get; }
    DbSet<OneBase.Domain.Telegram.TelegramReportSubscriptionChat> TelegramReportSubscriptionChats { get; }
    DbSet<OneBase.Domain.Telegram.TelegramReportDelivery> TelegramReportDeliveries { get; }
    DbSet<OneBase.Domain.Telegram.TelegramReportJob> TelegramReportJobs { get; }
    DbSet<OneBase.Domain.Telegram.TelegramWeeklyPdfSettings> TelegramWeeklyPdfSettings { get; }
    DbSet<OneBase.Domain.Telegram.TelegramReportRun> TelegramReportRuns { get; }
    DbSet<OneBase.Domain.Telegram.TelegramReportDailyPlan> TelegramReportDailyPlans { get; }

    /// <summary>
    /// Транзакция с блокировками PostgreSQL на ключи (advisory, до конца транзакции, по возрастанию ключей — без взаимных блокировок): запись
    /// очереди Telegram и импорта 1С без гонок, даже если серверов OneBase несколько. Без CommitAsync — откат.
    /// </summary>
    Task<IAppTransaction> LockedTransactionAsync(IReadOnlyCollection<long> keys, CancellationToken ct);

    // Переписка отделов в Telegram (диалоги, общая очередь исходящих) и ИИ-агенты отделов.
    DbSet<OneBase.Domain.Telegram.TelegramConversationMessage> TelegramConversationMessages { get; }
    DbSet<OneBase.Domain.Telegram.TelegramOutgoingMessage> TelegramOutgoingMessages { get; }
    DbSet<OneBase.Domain.AI.DialogAgent> DialogAgents { get; }
    DbSet<OneBase.Domain.AI.DialogAgentAnswer> DialogAgentAnswers { get; }
    DbSet<OneBase.Domain.AI.DialogAgentReply> DialogAgentReplies { get; }

    // 1С:Бухгалтерия → OneBase (схема onec): факты 1С и состояние синхронизации.
    DbSet<OneBase.Domain.OneC.OneCOrganization> OneCOrganizations { get; }
    DbSet<OneBase.Domain.OneC.OneCAccount> OneCAccounts { get; }
    DbSet<OneBase.Domain.OneC.OneCCounterparty> OneCCounterparties { get; }
    DbSet<OneBase.Domain.OneC.OneCContract> OneCContracts { get; }
    DbSet<OneBase.Domain.OneC.OneCCurrency> OneCCurrencies { get; }
    DbSet<OneBase.Domain.OneC.OneCExchangeRate> OneCExchangeRates { get; }
    DbSet<OneBase.Domain.OneC.OneCReference> OneCReferences { get; }
    DbSet<OneBase.Domain.OneC.OneCItem> OneCItems { get; }
    DbSet<OneBase.Domain.OneC.OneCDocument> OneCDocuments { get; }
    DbSet<OneBase.Domain.OneC.OneCDocumentLine> OneCDocumentLines { get; }
    DbSet<OneBase.Domain.OneC.OneCEntry> OneCEntries { get; }
    DbSet<OneBase.Domain.OneC.OneCBalance> OneCBalances { get; }
    DbSet<OneBase.Domain.OneC.OneCChange> OneCChanges { get; }
    DbSet<OneBase.Domain.OneC.OneCSyncRun> OneCSyncRuns { get; }
    DbSet<OneBase.Domain.OneC.OneCSyncCheckpoint> OneCSyncCheckpoints { get; }
    DbSet<OneBase.Domain.OneC.OneCImportBatch> OneCImportBatches { get; }
    DbSet<OneBase.Domain.OneC.OneCSyncFailure> OneCSyncFailures { get; }
    DbSet<OneBase.Domain.OneC.OneCHistoricalImport> OneCHistoricalImports { get; }
    DbSet<OneBase.Domain.OneC.OneCWorkerCommand> OneCWorkerCommands { get; }
    DbSet<OneBase.Domain.OneC.OneCWorkerState> OneCWorkerStates { get; }


    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Отслеживаемые сущности — чтобы отбросить несохранённые строки после конфликта уникального индекса (второй экземпляр службы).</summary>
    Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker ChangeTracker { get; }
}
