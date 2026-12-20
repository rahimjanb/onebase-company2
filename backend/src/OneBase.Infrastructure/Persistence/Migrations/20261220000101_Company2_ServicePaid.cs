using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_ServicePaid : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "RepairPrice",
                schema: "crm",
                table: "ServiceTickets",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PrepaymentPercent",
                schema: "crm",
                table: "Quotes",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 100m);

            migrationBuilder.AddColumn<Guid>(
                name: "ServiceTicketId",
                schema: "crm",
                table: "Quotes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CostSource",
                schema: "crm",
                table: "QuoteLines",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServiceKind",
                schema: "crm",
                table: "QuoteLines",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ServicePartId",
                schema: "crm",
                table: "QuoteLines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ServiceVisitId",
                schema: "crm",
                table: "QuoteLines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmServiceTickets_RepairPrice",
                schema: "crm",
                table: "ServiceTickets",
                sql: "\"RepairPrice\" IS NULL OR \"RepairPrice\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_CrmQuotes_ServiceTicketId",
                schema: "crm",
                table: "Quotes",
                column: "ServiceTicketId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmQuotes_Prepayment",
                schema: "crm",
                table: "Quotes",
                sql: "\"PrepaymentPercent\" >= 0 AND \"PrepaymentPercent\" <= 100");

            migrationBuilder.CreateIndex(
                name: "IX_CrmQuoteLines_ServicePartId",
                schema: "crm",
                table: "QuoteLines",
                column: "ServicePartId");

            migrationBuilder.CreateIndex(
                name: "IX_QuoteLines_ServiceVisitId",
                schema: "crm",
                table: "QuoteLines",
                column: "ServiceVisitId");

            migrationBuilder.AddForeignKey(
                name: "FK_CrmQuoteLines_ServiceParts_ServicePartId",
                schema: "crm",
                table: "QuoteLines",
                column: "ServicePartId",
                principalSchema: "crm",
                principalTable: "ServiceParts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmQuoteLines_ServiceVisits_ServiceVisitId",
                schema: "crm",
                table: "QuoteLines",
                column: "ServiceVisitId",
                principalSchema: "crm",
                principalTable: "ServiceVisits",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmQuotes_ServiceTickets_ServiceTicketId",
                schema: "crm",
                table: "Quotes",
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
                name: "FK_CrmQuoteLines_ServiceParts_ServicePartId",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmQuoteLines_ServiceVisits_ServiceVisitId",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmQuotes_ServiceTickets_ServiceTicketId",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmServiceTickets_RepairPrice",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropIndex(
                name: "IX_CrmQuotes_ServiceTicketId",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmQuotes_Prepayment",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropIndex(
                name: "IX_CrmQuoteLines_ServicePartId",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropIndex(
                name: "IX_QuoteLines_ServiceVisitId",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "RepairPrice",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "PrepaymentPercent",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "ServiceTicketId",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "CostSource",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "ServiceKind",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "ServicePartId",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "ServiceVisitId",
                schema: "crm",
                table: "QuoteLines");
        }
    }
}
