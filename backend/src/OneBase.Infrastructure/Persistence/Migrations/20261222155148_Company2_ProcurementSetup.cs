using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_ProcurementSetup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "workflow");

            migrationBuilder.AddColumn<string>(
                name: "Agreements",
                schema: "procurement",
                table: "Suppliers",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                schema: "procurement",
                table: "Suppliers",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryTerms",
                schema: "procurement",
                table: "Suppliers",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ManagerId",
                schema: "procurement",
                table: "Suppliers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MinOrderAmount",
                schema: "procurement",
                table: "Suppliers",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaymentTermId",
                schema: "procurement",
                table: "Suppliers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ClientId",
                schema: "procurement",
                table: "Requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TermsSnapshot",
                schema: "procurement",
                table: "Requests",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TypeId",
                schema: "procurement",
                table: "Requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Warranty",
                schema: "procurement",
                table: "Requests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "Definitions",
                schema: "workflow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Module = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    ArchivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowDefinitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DocumentTypes",
                schema: "procurement",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Formats = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    System = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcurementDocumentTypes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Holidays",
                schema: "workflow",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowHolidays", x => x.Date);
                });

            migrationBuilder.CreateTable(
                name: "PaymentTerms",
                schema: "procurement",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Party = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    DayKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Individual = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcurementPaymentTerms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RoleUpgrades",
                columns: table => new
                {
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Permission = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoleUpgrades", x => new { x.RoleId, x.Permission });
                    table.ForeignKey(
                        name: "FK_RoleUpgrades_Roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SettingChanges",
                schema: "workflow",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Module = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Entity = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityId = table.Column<Guid>(type: "uuid", nullable: true),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Before = table.Column<string>(type: "jsonb", nullable: true),
                    After = table.Column<string>(type: "jsonb", nullable: true),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowSettingChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowSettingChanges_Users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "NotificationRules",
                schema: "workflow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Module = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Event = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Recipients = table.Column<string>(type: "jsonb", nullable: false),
                    OffsetDays = table.Column<int>(type: "integer", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowNotificationRules", x => x.Id);
                    table.CheckConstraint("CK_WorkflowNotificationRules_OffsetDays", "\"OffsetDays\" IS NULL OR \"OffsetDays\" BETWEEN -365 AND 365");
                    table.ForeignKey(
                        name: "FK_WorkflowNotificationRules_Definitions_DefinitionId",
                        column: x => x.DefinitionId,
                        principalSchema: "workflow",
                        principalTable: "Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Rules",
                schema: "workflow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Module = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Trigger = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Condition = table.Column<string>(type: "jsonb", nullable: true),
                    Actions = table.Column<string>(type: "jsonb", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowRules_Definitions_DefinitionId",
                        column: x => x.DefinitionId,
                        principalSchema: "workflow",
                        principalTable: "Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Versions",
                schema: "workflow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Graph = table.Column<string>(type: "jsonb", nullable: false),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Checksum = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowVersions", x => x.Id);
                    table.CheckConstraint("CK_WorkflowVersions_DraftNumber", "(\"Status\" = 'Draft') = (\"Number\" = 0)");
                    table.CheckConstraint("CK_WorkflowVersions_Number", "\"Number\" >= 0");
                    table.ForeignKey(
                        name: "FK_WorkflowVersions_Definitions_DefinitionId",
                        column: x => x.DefinitionId,
                        principalSchema: "workflow",
                        principalTable: "Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ClientTerms",
                schema: "procurement",
                columns: table => new
                {
                    ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequirePrepayment = table.Column<bool>(type: "boolean", nullable: true),
                    PrepaymentPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    AllowWithoutPrepayment = table.Column<bool>(type: "boolean", nullable: false),
                    WarrantyWithoutPrepayment = table.Column<bool>(type: "boolean", nullable: false),
                    MinOrderAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    DebtLimit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Overrides = table.Column<bool>(type: "boolean", nullable: false),
                    PaymentTermId = table.Column<Guid>(type: "uuid", nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcurementClientTerms", x => x.ClientId);
                    table.CheckConstraint("CK_ProcurementClientTerms_Amounts", "(\"MinOrderAmount\" IS NULL OR \"MinOrderAmount\" >= 0) AND (\"DebtLimit\" IS NULL OR \"DebtLimit\" >= 0)");
                    table.CheckConstraint("CK_ProcurementClientTerms_PrepaymentPercent", "\"PrepaymentPercent\" IS NULL OR (\"PrepaymentPercent\" > 0 AND \"PrepaymentPercent\" <= 100)");
                    table.ForeignKey(
                        name: "FK_ProcurementClientTerms_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "crm",
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProcurementClientTerms_PaymentTerms_PaymentTermId",
                        column: x => x.PaymentTermId,
                        principalSchema: "procurement",
                        principalTable: "PaymentTerms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymentTermParts",
                schema: "procurement",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TermId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Base = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    OffsetDays = table.Column<int>(type: "integer", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcurementPaymentTermParts", x => x.Id);
                    table.CheckConstraint("CK_ProcurementPaymentTermParts_OffsetDays", "\"OffsetDays\" BETWEEN -365 AND 365");
                    table.CheckConstraint("CK_ProcurementPaymentTermParts_Value", "(\"Percent\" IS NULL) <> (\"Amount\" IS NULL) AND (\"Percent\" IS NULL OR (\"Percent\" > 0 AND \"Percent\" <= 100)) AND (\"Amount\" IS NULL OR \"Amount\" > 0)");
                    table.ForeignKey(
                        name: "FK_ProcurementPaymentTermParts_PaymentTerms_TermId",
                        column: x => x.TermId,
                        principalSchema: "procurement",
                        principalTable: "PaymentTerms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Types",
                schema: "procurement",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    BaseKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    ArchivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequiredFields = table.Column<string>(type: "jsonb", nullable: false),
                    SupplierTermId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClientTermId = table.Column<Guid>(type: "uuid", nullable: true),
                    WarrantyClientTermId = table.Column<Guid>(type: "uuid", nullable: true),
                    WarrantyAllowed = table.Column<bool>(type: "boolean", nullable: false),
                    StockRules = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcurementTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProcurementTypes_Definitions_DefinitionId",
                        column: x => x.DefinitionId,
                        principalSchema: "workflow",
                        principalTable: "Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProcurementTypes_PaymentTerms_ClientTermId",
                        column: x => x.ClientTermId,
                        principalSchema: "procurement",
                        principalTable: "PaymentTerms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProcurementTypes_PaymentTerms_SupplierTermId",
                        column: x => x.SupplierTermId,
                        principalSchema: "procurement",
                        principalTable: "PaymentTerms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProcurementTypes_PaymentTerms_WarrantyClientTermId",
                        column: x => x.WarrantyClientTermId,
                        principalSchema: "procurement",
                        principalTable: "PaymentTerms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApprovalRules",
                schema: "procurement",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    TypeId = table.Column<Guid>(type: "uuid", nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                    MinAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    MaxAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Levels = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcurementApprovalRules", x => x.Id);
                    table.CheckConstraint("CK_ProcurementApprovalRules_Amounts", "(\"MinAmount\" IS NULL OR \"MinAmount\" >= 0) AND (\"MaxAmount\" IS NULL OR \"MaxAmount\" >= 0) AND (\"MinAmount\" IS NULL OR \"MaxAmount\" IS NULL OR \"MinAmount\" <= \"MaxAmount\")");
                    table.ForeignKey(
                        name: "FK_ProcurementApprovalRules_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProcurementApprovalRules_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalSchema: "procurement",
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProcurementApprovalRules_Types_TypeId",
                        column: x => x.TypeId,
                        principalSchema: "procurement",
                        principalTable: "Types",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementSuppliers_ManagerId",
                schema: "procurement",
                table: "Suppliers",
                column: "ManagerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementSuppliers_PaymentTermId",
                schema: "procurement",
                table: "Suppliers",
                column: "PaymentTermId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementRequests_ClientId",
                schema: "procurement",
                table: "Requests",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementRequests_TypeId",
                schema: "procurement",
                table: "Requests",
                column: "TypeId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementApprovalRules_DepartmentId",
                schema: "procurement",
                table: "ApprovalRules",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementApprovalRules_IsActive_Priority",
                schema: "procurement",
                table: "ApprovalRules",
                columns: new[] { "IsActive", "Priority" });

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementApprovalRules_SupplierId",
                schema: "procurement",
                table: "ApprovalRules",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementApprovalRules_TypeId",
                schema: "procurement",
                table: "ApprovalRules",
                column: "TypeId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementClientTerms_PaymentTermId",
                schema: "procurement",
                table: "ClientTerms",
                column: "PaymentTermId");

            migrationBuilder.CreateIndex(
                name: "UX_WorkflowDefinitions_Module_Code",
                schema: "workflow",
                table: "Definitions",
                columns: new[] { "Module", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ProcurementDocumentTypes_Code",
                schema: "procurement",
                table: "DocumentTypes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ProcurementDocumentTypes_Name",
                schema: "procurement",
                table: "DocumentTypes",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowNotificationRules_DefinitionId",
                schema: "workflow",
                table: "NotificationRules",
                column: "DefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowNotificationRules_Module_Event_IsActive",
                schema: "workflow",
                table: "NotificationRules",
                columns: new[] { "Module", "Event", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementPaymentTermParts_TermId_SortOrder",
                schema: "procurement",
                table: "PaymentTermParts",
                columns: new[] { "TermId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "UX_ProcurementPaymentTerms_Party_Name",
                schema: "procurement",
                table: "PaymentTerms",
                columns: new[] { "Party", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowRules_DefinitionId",
                schema: "workflow",
                table: "Rules",
                column: "DefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowRules_Module_Trigger_IsActive",
                schema: "workflow",
                table: "Rules",
                columns: new[] { "Module", "Trigger", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_SettingChanges_ActorId",
                schema: "workflow",
                table: "SettingChanges",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowSettingChanges_Entity_EntityId",
                schema: "workflow",
                table: "SettingChanges",
                columns: new[] { "Entity", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowSettingChanges_Module_At",
                schema: "workflow",
                table: "SettingChanges",
                columns: new[] { "Module", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementTypes_ClientTermId",
                schema: "procurement",
                table: "Types",
                column: "ClientTermId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementTypes_SupplierTermId",
                schema: "procurement",
                table: "Types",
                column: "SupplierTermId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementTypes_WarrantyClientTermId",
                schema: "procurement",
                table: "Types",
                column: "WarrantyClientTermId");

            migrationBuilder.CreateIndex(
                name: "UX_ProcurementTypes_Code",
                schema: "procurement",
                table: "Types",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ProcurementTypes_DefinitionId",
                schema: "procurement",
                table: "Types",
                column: "DefinitionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ProcurementTypes_Name",
                schema: "procurement",
                table: "Types",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_WorkflowVersions_DefinitionId_Number",
                schema: "workflow",
                table: "Versions",
                columns: new[] { "DefinitionId", "Number" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ProcurementRequests_Clients_ClientId",
                schema: "procurement",
                table: "Requests",
                column: "ClientId",
                principalSchema: "crm",
                principalTable: "Clients",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProcurementRequests_Types_TypeId",
                schema: "procurement",
                table: "Requests",
                column: "TypeId",
                principalSchema: "procurement",
                principalTable: "Types",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProcurementSuppliers_PaymentTerms_PaymentTermId",
                schema: "procurement",
                table: "Suppliers",
                column: "PaymentTermId",
                principalSchema: "procurement",
                principalTable: "PaymentTerms",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProcurementSuppliers_Users_ManagerId",
                schema: "procurement",
                table: "Suppliers",
                column: "ManagerId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProcurementRequests_Clients_ClientId",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropForeignKey(
                name: "FK_ProcurementRequests_Types_TypeId",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropForeignKey(
                name: "FK_ProcurementSuppliers_PaymentTerms_PaymentTermId",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropForeignKey(
                name: "FK_ProcurementSuppliers_Users_ManagerId",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropTable(
                name: "ApprovalRules",
                schema: "procurement");

            migrationBuilder.DropTable(
                name: "ClientTerms",
                schema: "procurement");

            migrationBuilder.DropTable(
                name: "DocumentTypes",
                schema: "procurement");

            migrationBuilder.DropTable(
                name: "Holidays",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "NotificationRules",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "PaymentTermParts",
                schema: "procurement");

            migrationBuilder.DropTable(
                name: "RoleUpgrades");

            migrationBuilder.DropTable(
                name: "Rules",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "SettingChanges",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "Versions",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "Types",
                schema: "procurement");

            migrationBuilder.DropTable(
                name: "Definitions",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "PaymentTerms",
                schema: "procurement");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementSuppliers_ManagerId",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementSuppliers_PaymentTermId",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementRequests_ClientId",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementRequests_TypeId",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "Agreements",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Currency",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "DeliveryTerms",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "ManagerId",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "MinOrderAmount",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                schema: "procurement",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "ClientId",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "TermsSnapshot",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "TypeId",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "Warranty",
                schema: "procurement",
                table: "Requests");
        }
    }
}
