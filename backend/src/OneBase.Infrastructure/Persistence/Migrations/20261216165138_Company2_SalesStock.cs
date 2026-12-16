using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_SalesStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                schema: "crm",
                table: "Sales",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ItemId",
                schema: "crm",
                table: "Sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LineNo",
                schema: "crm",
                table: "Sales",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "SaleDocumentId",
                schema: "crm",
                table: "Sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancelReason",
                schema: "crm",
                table: "Receipts",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                schema: "crm",
                table: "Receipts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CancelledById",
                schema: "crm",
                table: "Receipts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ClientKey",
                schema: "crm",
                table: "Receipts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Changes",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Entity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ClientId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Before = table.Column<string>(type: "jsonb", nullable: true),
                    After = table.Column<string>(type: "jsonb", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmChanges_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "crm",
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmChanges_Users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SaleDocuments",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uuid", nullable: true),
                    StockDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClientKey = table.Column<Guid>(type: "uuid", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledById = table.Column<Guid>(type: "uuid", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReversalDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReplacesId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmSaleDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmSaleDocuments_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "crm",
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmSaleDocuments_SaleDocuments_ReplacesId",
                        column: x => x.ReplacesId,
                        principalSchema: "crm",
                        principalTable: "SaleDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmSaleDocuments_StockDocuments_ReversalDocumentId",
                        column: x => x.ReversalDocumentId,
                        principalSchema: "procurement",
                        principalTable: "StockDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmSaleDocuments_StockDocuments_StockDocumentId",
                        column: x => x.StockDocumentId,
                        principalSchema: "procurement",
                        principalTable: "StockDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmSaleDocuments_Users_CancelledById",
                        column: x => x.CancelledById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmSaleDocuments_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CrmSales_ItemId",
                schema: "crm",
                table: "Sales",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmSales_SaleDocumentId",
                schema: "crm",
                table: "Sales",
                column: "SaleDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_Receipts_CancelledById",
                schema: "crm",
                table: "Receipts",
                column: "CancelledById");

            migrationBuilder.CreateIndex(
                name: "UX_CrmReceipts_ClientKey",
                schema: "crm",
                table: "Receipts",
                column: "ClientKey",
                unique: true,
                filter: "\"ClientKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Changes_ActorId",
                schema: "crm",
                table: "Changes",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmChanges_ClientId_CreatedAt",
                schema: "crm",
                table: "Changes",
                columns: new[] { "ClientId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmChanges_CreatedAt",
                schema: "crm",
                table: "Changes",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CrmChanges_Entity_EntityId",
                schema: "crm",
                table: "Changes",
                columns: new[] { "Entity", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmSaleDocuments_CancelledAt",
                schema: "crm",
                table: "SaleDocuments",
                column: "CancelledAt");

            migrationBuilder.CreateIndex(
                name: "IX_CrmSaleDocuments_ClientId_Date",
                schema: "crm",
                table: "SaleDocuments",
                columns: new[] { "ClientId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmSaleDocuments_Date",
                schema: "crm",
                table: "SaleDocuments",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_SaleDocuments_CancelledById",
                schema: "crm",
                table: "SaleDocuments",
                column: "CancelledById");

            migrationBuilder.CreateIndex(
                name: "IX_SaleDocuments_CreatedById",
                schema: "crm",
                table: "SaleDocuments",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_SaleDocuments_ReversalDocumentId",
                schema: "crm",
                table: "SaleDocuments",
                column: "ReversalDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleDocuments_StockDocumentId",
                schema: "crm",
                table: "SaleDocuments",
                column: "StockDocumentId");

            migrationBuilder.CreateIndex(
                name: "UX_CrmSaleDocuments_ClientKey",
                schema: "crm",
                table: "SaleDocuments",
                column: "ClientKey",
                unique: true,
                filter: "\"ClientKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_CrmSaleDocuments_Number",
                schema: "crm",
                table: "SaleDocuments",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CrmSaleDocuments_ReplacesId",
                schema: "crm",
                table: "SaleDocuments",
                column: "ReplacesId",
                unique: true,
                filter: "\"ReplacesId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_CrmReceipts_Users_CancelledById",
                schema: "crm",
                table: "Receipts",
                column: "CancelledById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmSales_ProcurementItems_ItemId",
                schema: "crm",
                table: "Sales",
                column: "ItemId",
                principalSchema: "procurement",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CrmSales_SaleDocuments_SaleDocumentId",
                schema: "crm",
                table: "Sales",
                column: "SaleDocumentId",
                principalSchema: "crm",
                principalTable: "SaleDocuments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CrmReceipts_Users_CancelledById",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmSales_ProcurementItems_ItemId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropForeignKey(
                name: "FK_CrmSales_SaleDocuments_SaleDocumentId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropTable(
                name: "Changes",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "SaleDocuments",
                schema: "crm");

            migrationBuilder.DropIndex(
                name: "IX_CrmSales_ItemId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_CrmSales_SaleDocumentId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_Receipts_CancelledById",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropIndex(
                name: "UX_CrmReceipts_ClientKey",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ItemId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "LineNo",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "SaleDocumentId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "CancelReason",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "CancelledById",
                schema: "crm",
                table: "Receipts");

            migrationBuilder.DropColumn(
                name: "ClientKey",
                schema: "crm",
                table: "Receipts");
        }
    }
}
