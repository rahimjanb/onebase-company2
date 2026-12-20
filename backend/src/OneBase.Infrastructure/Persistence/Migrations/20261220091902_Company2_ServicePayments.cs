using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_ServicePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmReceipts_Amount",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.AddColumn<string>(
                name: "CancelMoney",
                schema: "crm",
                table: "ServiceTickets",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ServicePartId",
                schema: "crm",
                table: "Sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ServiceTicketId",
                schema: "crm",
                table: "SaleDocuments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RefundOfId",
                schema: "crm",
                table: "Receipts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceNumber",
                schema: "crm",
                table: "Quotes",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "InvoicedOn",
                schema: "crm",
                table: "Quotes",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ServicePayments",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                    QuoteId = table.Column<Guid>(type: "uuid", nullable: true),
                    Method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    InvoiceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReceivedById = table.Column<Guid>(type: "uuid", nullable: true),
                    PostedById = table.Column<Guid>(type: "uuid", nullable: true),
                    PostedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReceiptId = table.Column<Guid>(type: "uuid", nullable: true),
                    RefundOfId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClientKey = table.Column<Guid>(type: "uuid", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledById = table.Column<Guid>(type: "uuid", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmServicePayments", x => x.Id);
                    table.CheckConstraint("CK_CrmServicePayments_Amount", "(\"Amount\" > 0 AND \"RefundOfId\" IS NULL) OR (\"Amount\" < 0 AND \"RefundOfId\" IS NOT NULL)");
                    table.CheckConstraint("CK_CrmServicePayments_Posted", "\"Status\" <> 'Posted' OR \"ReceiptId\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "crm",
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_Quotes_QuoteId",
                        column: x => x.QuoteId,
                        principalSchema: "crm",
                        principalTable: "Quotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_Receipts_ReceiptId",
                        column: x => x.ReceiptId,
                        principalSchema: "crm",
                        principalTable: "Receipts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_ServicePayments_RefundOfId",
                        column: x => x.RefundOfId,
                        principalSchema: "crm",
                        principalTable: "ServicePayments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_ServiceTickets_TicketId",
                        column: x => x.TicketId,
                        principalSchema: "crm",
                        principalTable: "ServiceTickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_Users_CancelledById",
                        column: x => x.CancelledById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_Users_PostedById",
                        column: x => x.PostedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmServicePayments_Users_ReceivedById",
                        column: x => x.ReceivedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CrmSales_ServicePartId",
                schema: "crm",
                table: "Sales",
                column: "ServicePartId",
                filter: "\"ServicePartId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CrmSaleDocuments_ServiceTicketId",
                schema: "crm",
                table: "SaleDocuments",
                column: "ServiceTicketId",
                filter: "\"ServiceTicketId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CrmReceipts_RefundOfId",
                schema: "crm",
                table: "Receipts",
                column: "RefundOfId",
                filter: "\"RefundOfId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmReceipts_Amount",
                schema: "crm",
                table: "Receipts",
                sql: "\"Amount\" > 0 OR (\"Amount\" < 0 AND \"RefundOfId\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServicePayments_RefundOfId",
                schema: "crm",
                table: "ServicePayments",
                column: "RefundOfId",
                filter: "\"RefundOfId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServicePayments_Status_Date",
                schema: "crm",
                table: "ServicePayments",
                columns: new[] { "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmServicePayments_TicketId",
                schema: "crm",
                table: "ServicePayments",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_ServicePayments_CancelledById",
                schema: "crm",
                table: "ServicePayments",
                column: "CancelledById");

            migrationBuilder.CreateIndex(
                name: "IX_ServicePayments_ClientId",
                schema: "crm",
                table: "ServicePayments",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ServicePayments_PostedById",
                schema: "crm",
                table: "ServicePayments",
                column: "PostedById");

            migrationBuilder.CreateIndex(
                name: "IX_ServicePayments_QuoteId",
                schema: "crm",
                table: "ServicePayments",
                column: "QuoteId");

            migrationBuilder.CreateIndex(
                name: "IX_ServicePayments_ReceivedById",
                schema: "crm",
                table: "ServicePayments",
                column: "ReceivedById");

            migrationBuilder.CreateIndex(
                name: "UX_CrmServicePayments_CreatedById_ClientKey",
                schema: "crm",
                table: "ServicePayments",
                columns: new[] { "CreatedById", "ClientKey" },
                unique: true,
                filter: "\"ClientKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_CrmServicePayments_ReceiptId",
                schema: "crm",
                table: "ServicePayments",
                column: "ReceiptId",
                unique: true,
                filter: "\"ReceiptId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_CrmReceipts_Receipts_RefundOfId",
                schema: "crm",
                table: "Receipts",
                column: "RefundOfId",
                principalSchema: "crm",
                principalTable: "Receipts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmSaleDocuments_ServiceTickets_ServiceTicketId",
                schema: "crm",
                table: "SaleDocuments",
                column: "ServiceTicketId",
                principalSchema: "crm",
                principalTable: "ServiceTickets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmSales_ServiceParts_ServicePartId",
                schema: "crm",
                table: "Sales",
                column: "ServicePartId",
                principalSchema: "crm",
                principalTable: "ServiceParts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CrmReceipts_Receipts_RefundOfId",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmSaleDocuments_ServiceTickets_ServiceTicketId",
                schema: "crm",
                table: "SaleDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmSales_ServiceParts_ServicePartId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropTable(
                name: "ServicePayments",
                schema: "crm");

            migrationBuilder.DropIndex(
                name: "IX_CrmSales_ServicePartId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_CrmSaleDocuments_ServiceTicketId",
                schema: "crm",
                table: "SaleDocuments");

            migrationBuilder.DropIndex(
                name: "IX_CrmReceipts_RefundOfId",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmReceipts_Amount",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "CancelMoney",
                schema: "crm",
                table: "ServiceTickets");

            migrationBuilder.DropColumn(
                name: "ServicePartId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ServiceTicketId",
                schema: "crm",
                table: "SaleDocuments");

            migrationBuilder.DropColumn(
                name: "RefundOfId",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "InvoiceNumber",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "InvoicedOn",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmReceipts_Amount",
                schema: "crm",
                table: "Receipts",
                sql: "\"Amount\" > 0");
        }
    }
}
