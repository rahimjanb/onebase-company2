using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_Goods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GoodsItems",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemSourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DirectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                    PurchasePrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    LeadTimeDays = table.Column<int>(type: "integer", nullable: true),
                    MinQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    WearPart = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmGoodsItems", x => x.Id);
                    table.CheckConstraint("CK_CrmGoodsItems_LeadTimeDays", "\"LeadTimeDays\" IS NULL OR \"LeadTimeDays\" BETWEEN 0 AND 730");
                    table.CheckConstraint("CK_CrmGoodsItems_MinQty", "\"MinQty\" IS NULL OR \"MinQty\" >= 0");
                    table.CheckConstraint("CK_CrmGoodsItems_PurchasePrice", "\"PurchasePrice\" IS NULL OR \"PurchasePrice\" >= 0");
                    table.ForeignKey(
                        name: "FK_CrmGoodsItems_Dictionary_DirectionId",
                        column: x => x.DirectionId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmGoodsItems_Dictionary_SupplierId",
                        column: x => x.SupplierId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmGoodsItems_Users_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "StockCounts",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    WarehouseSourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmStockCounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmStockCounts_Users_CompletedById",
                        column: x => x.CompletedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmStockCounts_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "StockCountLines",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemSourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Counted = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    BookQty = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    UnitCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmStockCountLines", x => x.Id);
                    table.CheckConstraint("CK_CrmStockCountLines_Counted", "\"Counted\" IS NULL OR \"Counted\" >= 0");
                    table.ForeignKey(
                        name: "FK_CrmStockCountLines_StockCounts_CountId",
                        column: x => x.CountId,
                        principalSchema: "crm",
                        principalTable: "StockCounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GoodsItems_DirectionId",
                schema: "crm",
                table: "GoodsItems",
                column: "DirectionId");

            migrationBuilder.CreateIndex(
                name: "IX_GoodsItems_SupplierId",
                schema: "crm",
                table: "GoodsItems",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_GoodsItems_UpdatedById",
                schema: "crm",
                table: "GoodsItems",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "UX_CrmGoodsItems_ItemSourceId",
                schema: "crm",
                table: "GoodsItems",
                column: "ItemSourceId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CrmStockCountLines_CountId_ItemSourceId",
                schema: "crm",
                table: "StockCountLines",
                columns: new[] { "CountId", "ItemSourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmStockCounts_Date",
                schema: "crm",
                table: "StockCounts",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_StockCounts_CompletedById",
                schema: "crm",
                table: "StockCounts",
                column: "CompletedById");

            migrationBuilder.CreateIndex(
                name: "IX_StockCounts_CreatedById",
                schema: "crm",
                table: "StockCounts",
                column: "CreatedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GoodsItems",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "StockCountLines",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "StockCounts",
                schema: "crm");
        }
    }
}
