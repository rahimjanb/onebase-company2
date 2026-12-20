using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_ProcurementInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "ClearedOn",
                schema: "procurement",
                table: "PurchaseOrders",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomsDeclaration",
                schema: "procurement",
                table: "PurchaseOrders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InvoiceAmount",
                schema: "procurement",
                table: "PurchaseOrders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceCurrency",
                schema: "procurement",
                table: "PurchaseOrders",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "InvoiceDate",
                schema: "procurement",
                table: "PurchaseOrders",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceNumber",
                schema: "procurement",
                table: "PurchaseOrders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InvoiceRate",
                schema: "procurement",
                table: "PurchaseOrders",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ShippedOn",
                schema: "procurement",
                table: "PurchaseOrders",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ClientKey",
                schema: "finance",
                table: "PlannedPayments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CostKind",
                schema: "finance",
                table: "PlannedPayments",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "InCost",
                schema: "finance",
                table: "PlannedPayments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "PurchaseOrderId",
                schema: "finance",
                table: "PlannedPayments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Rate",
                schema: "finance",
                table: "PlannedPayments",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InvoiceAmount",
                schema: "procurement",
                table: "Offers",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceCurrency",
                schema: "procurement",
                table: "Offers",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "InvoiceDate",
                schema: "procurement",
                table: "Offers",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceNumber",
                schema: "procurement",
                table: "Offers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InvoiceRate",
                schema: "procurement",
                table: "Offers",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancePlannedPayments_CreatedById_ClientKey",
                schema: "finance",
                table: "PlannedPayments",
                columns: new[] { "CreatedById", "ClientKey" },
                unique: true,
                filter: "\"ClientKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FinancePlannedPayments_PurchaseOrderId",
                schema: "finance",
                table: "PlannedPayments",
                column: "PurchaseOrderId",
                filter: "\"PurchaseOrderId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_FinancePlannedPayments_PurchaseOrders_PurchaseOrderId",
                schema: "finance",
                table: "PlannedPayments",
                column: "PurchaseOrderId",
                principalSchema: "procurement",
                principalTable: "PurchaseOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FinancePlannedPayments_PurchaseOrders_PurchaseOrderId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropIndex(
                name: "IX_FinancePlannedPayments_CreatedById_ClientKey",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropIndex(
                name: "IX_FinancePlannedPayments_PurchaseOrderId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "ClearedOn",
                schema: "procurement",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "CustomsDeclaration",
                schema: "procurement",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "InvoiceAmount",
                schema: "procurement",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "InvoiceCurrency",
                schema: "procurement",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "InvoiceDate",
                schema: "procurement",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "InvoiceNumber",
                schema: "procurement",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "InvoiceRate",
                schema: "procurement",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "ShippedOn",
                schema: "procurement",
                table: "PurchaseOrders");

            migrationBuilder.DropColumn(
                name: "ClientKey",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "CostKind",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "InCost",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "PurchaseOrderId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "Rate",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "InvoiceAmount",
                schema: "procurement",
                table: "Offers");

            migrationBuilder.DropColumn(
                name: "InvoiceCurrency",
                schema: "procurement",
                table: "Offers");

            migrationBuilder.DropColumn(
                name: "InvoiceDate",
                schema: "procurement",
                table: "Offers");

            migrationBuilder.DropColumn(
                name: "InvoiceNumber",
                schema: "procurement",
                table: "Offers");

            migrationBuilder.DropColumn(
                name: "InvoiceRate",
                schema: "procurement",
                table: "Offers");
        }
    }
}
