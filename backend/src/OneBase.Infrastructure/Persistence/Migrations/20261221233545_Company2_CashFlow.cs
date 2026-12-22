using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_CashFlow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CashFlowItemId",
                schema: "finance",
                table: "PlannedPayments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CounterpartyInn",
                schema: "finance",
                table: "PlannedPayments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LegalEntityId",
                schema: "finance",
                table: "PlannedPayments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedAmount",
                schema: "finance",
                table: "PlannedPayments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "BankAccounts",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Bank = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    OpeningBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    OpeningDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceBankAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinanceBankAccounts_LegalEntities_LegalEntityId",
                        column: x => x.LegalEntityId,
                        principalSchema: "finance",
                        principalTable: "LegalEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CashFlowImports",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RowsTotal = table.Column<int>(type: "integer", nullable: false),
                    RowsCreated = table.Column<int>(type: "integer", nullable: false),
                    RowsSkipped = table.Column<int>(type: "integer", nullable: false),
                    RowsFailed = table.Column<int>(type: "integer", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceCashFlowImports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowImports_LegalEntities_LegalEntityId",
                        column: x => x.LegalEntityId,
                        principalSchema: "finance",
                        principalTable: "LegalEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowImports_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CashFlowItems",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Group = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Section = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Hint = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: true),
                    OneCItemId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceCashFlowItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowItems_LegalEntities_LegalEntityId",
                        column: x => x.LegalEntityId,
                        principalSchema: "finance",
                        principalTable: "LegalEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowItems_Users_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CashFlowSettings",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AutoThreshold = table.Column<int>(type: "integer", nullable: false),
                    ReviewThreshold = table.Column<int>(type: "integer", nullable: false),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceCashFlowSettings", x => x.Id);
                    table.CheckConstraint("CK_FinanceCashFlowSettings_Thresholds", "\"ReviewThreshold\" BETWEEN 0 AND 100 AND \"AutoThreshold\" BETWEEN 0 AND 100 AND \"ReviewThreshold\" <= \"AutoThreshold\"");
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowSettings_Users_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ClassificationRules",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: true),
                    Direction = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    CounterpartyInn = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Counterparty = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PurposeWords = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceClassificationRules", x => x.Id);
                    table.CheckConstraint("CK_FinanceClassificationRules_Condition", "\"CounterpartyInn\" IS NOT NULL OR \"Counterparty\" IS NOT NULL OR \"PurposeWords\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_FinanceClassificationRules_BankAccounts_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "finance",
                        principalTable: "BankAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceClassificationRules_CashFlowItems_ItemId",
                        column: x => x.ItemId,
                        principalSchema: "finance",
                        principalTable: "CashFlowItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceClassificationRules_Dictionary_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinanceClassificationRules_LegalEntities_LegalEntityId",
                        column: x => x.LegalEntityId,
                        principalSchema: "finance",
                        principalTable: "LegalEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceClassificationRules_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinanceClassificationRules_Users_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CashFlowOperations",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Direction = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    AmountUzs = table.Column<decimal>(type: "numeric(20,2)", precision: 20, scale: 2, nullable: true),
                    RateSource = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Counterparty = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CounterpartyInn = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    Purpose = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    BankReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClassifiedBy = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RuleId = table.Column<Guid>(type: "uuid", nullable: true),
                    SuggestedItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    Confidence = table.Column<int>(type: "integer", nullable: true),
                    ClassificationNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ImportId = table.Column<Guid>(type: "uuid", nullable: true),
                    MatchedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    ConfirmedById = table.Column<Guid>(type: "uuid", nullable: true),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceCashFlowOperations", x => x.Id);
                    table.CheckConstraint("CK_FinanceCashFlowOperations_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_FinanceCashFlowOperations_AmountUzs", "\"AmountUzs\" IS NULL OR \"AmountUzs\" >= 0");
                    table.CheckConstraint("CK_FinanceCashFlowOperations_Confidence", "\"Confidence\" IS NULL OR \"Confidence\" BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_FinanceCashFlowOperations_Matched", "\"MatchedAmount\" >= 0 AND \"MatchedAmount\" <= \"Amount\"");
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_BankAccounts_AccountId",
                        column: x => x.AccountId,
                        principalSchema: "finance",
                        principalTable: "BankAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_CashFlowImports_ImportId",
                        column: x => x.ImportId,
                        principalSchema: "finance",
                        principalTable: "CashFlowImports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_CashFlowItems_ItemId",
                        column: x => x.ItemId,
                        principalSchema: "finance",
                        principalTable: "CashFlowItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_CashFlowItems_SuggestedItemId",
                        column: x => x.SuggestedItemId,
                        principalSchema: "finance",
                        principalTable: "CashFlowItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_ClassificationRules_RuleId",
                        column: x => x.RuleId,
                        principalSchema: "finance",
                        principalTable: "ClassificationRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_Dictionary_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_LegalEntities_LegalEntityId",
                        column: x => x.LegalEntityId,
                        principalSchema: "finance",
                        principalTable: "LegalEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_Users_ConfirmedById",
                        column: x => x.ConfirmedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperations_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ClassificationRuleChanges",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceClassificationRuleChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinanceClassificationRuleChanges_ClassificationRules_RuleId",
                        column: x => x.RuleId,
                        principalSchema: "finance",
                        principalTable: "ClassificationRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FinanceClassificationRuleChanges_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CashFlowOperationChanges",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Field = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Before = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    After = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceCashFlowOperationChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperationChanges_CashFlowOperations_OperationId",
                        column: x => x.OperationId,
                        principalSchema: "finance",
                        principalTable: "CashFlowOperations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FinanceCashFlowOperationChanges_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PaymentMatches",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlannedPaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OperationAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancePaymentMatches", x => x.Id);
                    table.CheckConstraint("CK_FinancePaymentMatches_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_FinancePaymentMatches_OperationAmount", "\"OperationAmount\" > 0");
                    table.ForeignKey(
                        name: "FK_FinancePaymentMatches_CashFlowOperations_OperationId",
                        column: x => x.OperationId,
                        principalSchema: "finance",
                        principalTable: "CashFlowOperations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinancePaymentMatches_PlannedPayments_PlannedPaymentId",
                        column: x => x.PlannedPaymentId,
                        principalSchema: "finance",
                        principalTable: "PlannedPayments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinancePaymentMatches_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinancePlannedPayments_CashFlowItemId",
                schema: "finance",
                table: "PlannedPayments",
                column: "CashFlowItemId");

            migrationBuilder.CreateIndex(
                name: "IX_FinancePlannedPayments_LegalEntityId",
                schema: "finance",
                table: "PlannedPayments",
                column: "LegalEntityId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FinancePlannedPayments_Matched",
                schema: "finance",
                table: "PlannedPayments",
                sql: "\"MatchedAmount\" >= 0 AND \"MatchedAmount\" <= \"Amount\"");

            migrationBuilder.CreateIndex(
                name: "UX_FinanceBankAccounts_LegalEntityId_Name",
                schema: "finance",
                table: "BankAccounts",
                columns: new[] { "LegalEntityId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowImports_CreatedById",
                schema: "finance",
                table: "CashFlowImports",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowImports_LegalEntityId_CreatedAt",
                schema: "finance",
                table: "CashFlowImports",
                columns: new[] { "LegalEntityId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowImports_Sha256",
                schema: "finance",
                table: "CashFlowImports",
                column: "Sha256");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowItems_UpdatedById",
                schema: "finance",
                table: "CashFlowItems",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "UX_FinanceCashFlowItems_LegalEntityId_Name",
                schema: "finance",
                table: "CashFlowItems",
                columns: new[] { "LegalEntityId", "Name" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperationChanges_OperationId_CreatedAt",
                schema: "finance",
                table: "CashFlowOperationChanges",
                columns: new[] { "OperationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperationChanges_UserId",
                schema: "finance",
                table: "CashFlowOperationChanges",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_AccountId",
                schema: "finance",
                table: "CashFlowOperations",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_ConfirmedById",
                schema: "finance",
                table: "CashFlowOperations",
                column: "ConfirmedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_CounterpartyInn",
                schema: "finance",
                table: "CashFlowOperations",
                column: "CounterpartyInn");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_CreatedById",
                schema: "finance",
                table: "CashFlowOperations",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_ImportId",
                schema: "finance",
                table: "CashFlowOperations",
                column: "ImportId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_ItemId",
                schema: "finance",
                table: "CashFlowOperations",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_LegalEntityId_BankReference",
                schema: "finance",
                table: "CashFlowOperations",
                columns: new[] { "LegalEntityId", "BankReference" },
                filter: "\"BankReference\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_LegalEntityId_Date",
                schema: "finance",
                table: "CashFlowOperations",
                columns: new[] { "LegalEntityId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_ProjectId",
                schema: "finance",
                table: "CashFlowOperations",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_RuleId",
                schema: "finance",
                table: "CashFlowOperations",
                column: "RuleId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_Status",
                schema: "finance",
                table: "CashFlowOperations",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowOperations_SuggestedItemId",
                schema: "finance",
                table: "CashFlowOperations",
                column: "SuggestedItemId");

            migrationBuilder.CreateIndex(
                name: "UX_FinanceCashFlowOperations_LegalEntityId_SourceKey",
                schema: "finance",
                table: "CashFlowOperations",
                columns: new[] { "LegalEntityId", "SourceKey" },
                unique: true,
                filter: "\"SourceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashFlowSettings_UpdatedById",
                schema: "finance",
                table: "CashFlowSettings",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRuleChanges_RuleId_CreatedAt",
                schema: "finance",
                table: "ClassificationRuleChanges",
                columns: new[] { "RuleId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRuleChanges_UserId",
                schema: "finance",
                table: "ClassificationRuleChanges",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRules_AccountId",
                schema: "finance",
                table: "ClassificationRules",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRules_CreatedById",
                schema: "finance",
                table: "ClassificationRules",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRules_Enabled_LegalEntityId",
                schema: "finance",
                table: "ClassificationRules",
                columns: new[] { "Enabled", "LegalEntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRules_ItemId",
                schema: "finance",
                table: "ClassificationRules",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRules_LegalEntityId",
                schema: "finance",
                table: "ClassificationRules",
                column: "LegalEntityId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRules_ProjectId",
                schema: "finance",
                table: "ClassificationRules",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceClassificationRules_UpdatedById",
                schema: "finance",
                table: "ClassificationRules",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinancePaymentMatches_CreatedById",
                schema: "finance",
                table: "PaymentMatches",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinancePaymentMatches_OperationId",
                schema: "finance",
                table: "PaymentMatches",
                column: "OperationId");

            migrationBuilder.CreateIndex(
                name: "UX_FinancePaymentMatches_PlannedPaymentId_OperationId",
                schema: "finance",
                table: "PaymentMatches",
                columns: new[] { "PlannedPaymentId", "OperationId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_FinancePlannedPayments_CashFlowItems_CashFlowItemId",
                schema: "finance",
                table: "PlannedPayments",
                column: "CashFlowItemId",
                principalSchema: "finance",
                principalTable: "CashFlowItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_FinancePlannedPayments_LegalEntities_LegalEntityId",
                schema: "finance",
                table: "PlannedPayments",
                column: "LegalEntityId",
                principalSchema: "finance",
                principalTable: "LegalEntities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FinancePlannedPayments_CashFlowItems_CashFlowItemId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_FinancePlannedPayments_LegalEntities_LegalEntityId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropTable(
                name: "CashFlowOperationChanges",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CashFlowSettings",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "ClassificationRuleChanges",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PaymentMatches",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CashFlowOperations",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CashFlowImports",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "ClassificationRules",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "BankAccounts",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CashFlowItems",
                schema: "finance");

            migrationBuilder.DropIndex(
                name: "IX_FinancePlannedPayments_CashFlowItemId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropIndex(
                name: "IX_FinancePlannedPayments_LegalEntityId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FinancePlannedPayments_Matched",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "CashFlowItemId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "CounterpartyInn",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "LegalEntityId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "MatchedAmount",
                schema: "finance",
                table: "PlannedPayments");
        }
    }
}
