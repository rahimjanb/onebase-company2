using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_GoodsPlanning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RecordedAt",
                schema: "crm",
                table: "StockCounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecordedById",
                schema: "crm",
                table: "StockCounts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PackQty",
                schema: "crm",
                table: "GoodsItems",
                type: "numeric(18,3)",
                precision: 18,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SafetyMonths",
                schema: "crm",
                table: "GoodsItems",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GoodsAlerts",
                schema: "crm",
                columns: table => new
                {
                    ItemSourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    NotifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmGoodsAlerts", x => x.ItemSourceId);
                });

            migrationBuilder.CreateTable(
                name: "GoodsFileSales",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemSourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    Revenue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Number = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Customer = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    LoadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LoadedById = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmGoodsFileSales", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmGoodsFileSales_Users_LoadedById",
                        column: x => x.LoadedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "GoodsOrders",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemSourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    OrderedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ExpectedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Supplier = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmGoodsOrders", x => x.Id);
                    table.CheckConstraint("CK_CrmGoodsOrders_Quantity", "\"Quantity\" > 0");
                    table.ForeignKey(
                        name: "FK_CrmGoodsOrders_Users_ClosedById",
                        column: x => x.ClosedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmGoodsOrders_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CrmStockCounts_RecordedById",
                schema: "crm",
                table: "StockCounts",
                column: "RecordedById");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmGoodsItems_PackQty",
                schema: "crm",
                table: "GoodsItems",
                sql: "\"PackQty\" IS NULL OR \"PackQty\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmGoodsItems_SafetyMonths",
                schema: "crm",
                table: "GoodsItems",
                sql: "\"SafetyMonths\" IS NULL OR \"SafetyMonths\" BETWEEN 0 AND 24");

            migrationBuilder.CreateIndex(
                name: "IX_CrmGoodsFileSales_Date",
                schema: "crm",
                table: "GoodsFileSales",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_CrmGoodsFileSales_ItemSourceId_Date",
                schema: "crm",
                table: "GoodsFileSales",
                columns: new[] { "ItemSourceId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmGoodsFileSales_LoadedById",
                schema: "crm",
                table: "GoodsFileSales",
                column: "LoadedById");

            migrationBuilder.CreateIndex(
                name: "IX_CrmGoodsOrders_ClosedById",
                schema: "crm",
                table: "GoodsOrders",
                column: "ClosedById");

            migrationBuilder.CreateIndex(
                name: "IX_CrmGoodsOrders_CreatedById",
                schema: "crm",
                table: "GoodsOrders",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_CrmGoodsOrders_ItemSourceId_Status",
                schema: "crm",
                table: "GoodsOrders",
                columns: new[] { "ItemSourceId", "Status" });

            migrationBuilder.AddForeignKey(
                name: "FK_CrmStockCounts_Users_RecordedById",
                schema: "crm",
                table: "StockCounts",
                column: "RecordedById",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CrmStockCounts_Users_RecordedById",
                schema: "crm",
                table: "StockCounts");

            migrationBuilder.DropTable(
                name: "GoodsAlerts",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "GoodsFileSales",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "GoodsOrders",
                schema: "crm");

            migrationBuilder.DropIndex(
                name: "IX_CrmStockCounts_RecordedById",
                schema: "crm",
                table: "StockCounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmGoodsItems_PackQty",
                schema: "crm",
                table: "GoodsItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmGoodsItems_SafetyMonths",
                schema: "crm",
                table: "GoodsItems");

            migrationBuilder.DropColumn(
                name: "RecordedAt",
                schema: "crm",
                table: "StockCounts");

            migrationBuilder.DropColumn(
                name: "RecordedById",
                schema: "crm",
                table: "StockCounts");

            migrationBuilder.DropColumn(
                name: "PackQty",
                schema: "crm",
                table: "GoodsItems");

            migrationBuilder.DropColumn(
                name: "SafetyMonths",
                schema: "crm",
                table: "GoodsItems");
        }
    }
}
