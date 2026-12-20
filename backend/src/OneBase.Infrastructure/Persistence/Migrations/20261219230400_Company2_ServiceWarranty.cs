using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_ServiceWarranty : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ServiceTicketId",
                schema: "procurement",
                table: "StockDocuments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DiagnosticsFee",
                schema: "crm",
                table: "ServiceVisits",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                schema: "crm",
                table: "ServiceVisits",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Done");

            migrationBuilder.AddColumn<decimal>(
                name: "VisitFee",
                schema: "crm",
                table: "ServiceVisits",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Address",
                schema: "crm",
                table: "ServiceTickets",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactPhone",
                schema: "crm",
                table: "ServiceTickets",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DiagnosedAt",
                schema: "crm",
                table: "ServiceTickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DiagnosedById",
                schema: "crm",
                table: "ServiceTickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Diagnosis",
                schema: "crm",
                table: "ServiceTickets",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RepairedAt",
                schema: "crm",
                table: "ServiceTickets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RepairedById",
                schema: "crm",
                table: "ServiceTickets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequiredWork",
                schema: "crm",
                table: "ServiceTickets",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Warranty",
                schema: "crm",
                table: "ServiceTickets",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "crm",
                table: "ServiceTickets",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<string>(
                name: "Article",
                schema: "crm",
                table: "ServiceParts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                schema: "crm",
                table: "ServiceParts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CostSource",
                schema: "crm",
                table: "ServiceParts",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "IssuedQty",
                schema: "crm",
                table: "ServiceParts",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "ItemId",
                schema: "crm",
                table: "ServiceParts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestItemId",
                schema: "crm",
                table: "ServiceParts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnedQty",
                schema: "crm",
                table: "ServiceParts",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                schema: "crm",
                table: "ServiceParts",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ServiceTicketId",
                schema: "procurement",
                table: "Requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ServiceEvents",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    FromStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    ToStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    RefType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    RefId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmServiceEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmServiceEvents_ServiceTickets_TicketId",
                        column: x => x.TicketId,
                        principalSchema: "crm",
                        principalTable: "ServiceTickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CrmServiceEvents_Users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementStockDocuments_ServiceTicketId",
                schema: "procurement",
                table: "StockDocuments",
                column: "ServiceTicketId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmServiceVisits_Fees",
                schema: "crm",
                table: "ServiceVisits",
                sql: "\"VisitFee\" >= 0 AND \"DiagnosticsFee\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceTickets_DiagnosedById",
                schema: "crm",
                table: "ServiceTickets",
                column: "DiagnosedById");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceTickets_RepairedById",
                schema: "crm",
                table: "ServiceTickets",
                column: "RepairedById");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceParts_ItemId",
                schema: "crm",
                table: "ServiceParts",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "UX_CrmServiceParts_RequestItemId",
                schema: "crm",
                table: "ServiceParts",
                column: "RequestItemId",
                unique: true,
                filter: "\"RequestItemId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmServiceParts_Issued",
                schema: "crm",
                table: "ServiceParts",
                sql: "\"ReturnedQty\" >= 0 AND \"ReturnedQty\" <= \"IssuedQty\" AND \"IssuedQty\" <= \"Quantity\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmServiceParts_UnitCost",
                schema: "crm",
                table: "ServiceParts",
                sql: "\"UnitCost\" IS NULL OR \"UnitCost\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_ProcurementRequests_ServiceTicketId",
                schema: "procurement",
                table: "Requests",
                column: "ServiceTicketId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceEvents_TicketId_CreatedAt",
                schema: "crm",
                table: "ServiceEvents",
                columns: new[] { "TicketId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceEvents_ActorId",
                schema: "crm",
                table: "ServiceEvents",
                column: "ActorId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProcurementRequests_ServiceTickets_ServiceTicketId",
                schema: "procurement",
                table: "Requests",
                column: "ServiceTicketId",
                principalSchema: "crm",
                principalTable: "ServiceTickets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmServiceParts_Items_ItemId",
                schema: "crm",
                table: "ServiceParts",
                column: "ItemId",
                principalSchema: "procurement",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmServiceParts_RequestItems_RequestItemId",
                schema: "crm",
                table: "ServiceParts",
                column: "RequestItemId",
                principalSchema: "procurement",
                principalTable: "RequestItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmServiceTickets_Users_DiagnosedById",
                schema: "crm",
                table: "ServiceTickets",
                column: "DiagnosedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmServiceTickets_Users_RepairedById",
                schema: "crm",
                table: "ServiceTickets",
                column: "RepairedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ProcurementStockDocuments_ServiceTickets_ServiceTicketId",
                schema: "procurement",
                table: "StockDocuments",
                column: "ServiceTicketId",
                principalSchema: "crm",
                principalTable: "ServiceTickets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProcurementRequests_ServiceTickets_ServiceTicketId",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmServiceParts_Items_ItemId",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmServiceParts_RequestItems_RequestItemId",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmServiceTickets_Users_DiagnosedById",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmServiceTickets_Users_RepairedById",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropForeignKey(
                name: "FK_ProcurementStockDocuments_ServiceTickets_ServiceTicketId",
                schema: "procurement",
                table: "StockDocuments");

            migrationBuilder.DropTable(
                name: "ServiceEvents",
                schema: "crm");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementStockDocuments_ServiceTicketId",
                schema: "procurement",
                table: "StockDocuments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmServiceVisits_Fees",
                schema: "crm",
                table: "ServiceVisits");

            migrationBuilder.DropIndex(
                name: "IX_ServiceTickets_DiagnosedById",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropIndex(
                name: "IX_ServiceTickets_RepairedById",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropIndex(
                name: "IX_CrmServiceParts_ItemId",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropIndex(
                name: "UX_CrmServiceParts_RequestItemId",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmServiceParts_Issued",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmServiceParts_UnitCost",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropIndex(
                name: "IX_ProcurementRequests_ServiceTicketId",
                schema: "procurement",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "ServiceTicketId",
                schema: "procurement",
                table: "StockDocuments");

            migrationBuilder.DropColumn(
                name: "DiagnosticsFee",
                schema: "crm",
                table: "ServiceVisits");

            migrationBuilder.DropColumn(
                name: "Status",
                schema: "crm",
                table: "ServiceVisits");

            migrationBuilder.DropColumn(
                name: "VisitFee",
                schema: "crm",
                table: "ServiceVisits");

            migrationBuilder.DropColumn(
                name: "Address",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "ContactPhone",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "DiagnosedAt",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "DiagnosedById",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "Diagnosis",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "RepairedAt",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "RepairedById",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "RequiredWork",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "Warranty",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "Article",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropColumn(
                name: "CostSource",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropColumn(
                name: "IssuedQty",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropColumn(
                name: "ItemId",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropColumn(
                name: "RequestItemId",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropColumn(
                name: "ReturnedQty",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                schema: "crm",
                table: "ServiceParts");

            migrationBuilder.DropColumn(
                name: "ServiceTicketId",
                schema: "procurement",
                table: "Requests");
        }
    }
}
