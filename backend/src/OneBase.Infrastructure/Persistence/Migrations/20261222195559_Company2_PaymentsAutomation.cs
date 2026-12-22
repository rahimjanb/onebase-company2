using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_PaymentsAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ServiceTypeId",
                schema: "procurement",
                table: "Settings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ClientAmount",
                schema: "procurement",
                table: "Requests",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClientCurrency",
                schema: "procurement",
                table: "Requests",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScheduleParties",
                schema: "procurement",
                table: "Requests",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SchedulePending",
                schema: "procurement",
                table: "Requests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ProcurementRequestId",
                schema: "finance",
                table: "PlannedPayments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScheduleKey",
                schema: "finance",
                table: "PlannedPayments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AutomationLog",
                schema: "workflow",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    InstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowAutomationLog", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowAutomationLog_Instances_InstanceId",
                        column: x => x.InstanceId,
                        principalSchema: "workflow",
                        principalTable: "Instances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Settings_ServiceTypeId",
                schema: "procurement",
                table: "Settings",
                column: "ServiceTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementRequests_SchedulePending",
                schema: "procurement",
                table: "Requests",
                column: "SchedulePending",
                filter: "\"SchedulePending\"");

            migrationBuilder.CreateIndex(
                name: "IX_FinancePlannedPayments_ProcurementRequestId",
                schema: "finance",
                table: "PlannedPayments",
                column: "ProcurementRequestId",
                filter: "\"ProcurementRequestId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_FinancePlannedPayments_ScheduleKey",
                schema: "finance",
                table: "PlannedPayments",
                column: "ScheduleKey",
                unique: true,
                filter: "\"ScheduleKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowAutomationLog_InstanceId",
                schema: "workflow",
                table: "AutomationLog",
                column: "InstanceId");

            migrationBuilder.CreateIndex(
                name: "UX_WorkflowAutomationLog_Rule_Instance_Key",
                schema: "workflow",
                table: "AutomationLog",
                columns: new[] { "RuleId", "InstanceId", "Key" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_FinancePlannedPayments_Requests_ProcurementRequestId",
                schema: "finance",
                table: "PlannedPayments",
                column: "ProcurementRequestId",
                principalSchema: "procurement",
                principalTable: "Requests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProcurementSettings_Types_ServiceTypeId",
                schema: "procurement",
                table: "Settings",
                column: "ServiceTypeId",
                principalSchema: "procurement",
                principalTable: "Types",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FinancePlannedPayments_Requests_ProcurementRequestId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_ProcurementSettings_Types_ServiceTypeId",
                schema: "procurement",
                table: "Settings");

            migrationBuilder.DropTable(
                name: "AutomationLog",
                schema: "workflow");

            migrationBuilder.DropIndex(
                name: "IX_Settings_ServiceTypeId",
                schema: "procurement",
                table: "Settings");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementRequests_SchedulePending",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropIndex(
                name: "IX_FinancePlannedPayments_ProcurementRequestId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropIndex(
                name: "UX_FinancePlannedPayments_ScheduleKey",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "ServiceTypeId",
                schema: "procurement",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ClientAmount",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "ClientCurrency",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "ScheduleParties",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "SchedulePending",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "ProcurementRequestId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "ScheduleKey",
                schema: "finance",
                table: "PlannedPayments");
        }
    }
}
