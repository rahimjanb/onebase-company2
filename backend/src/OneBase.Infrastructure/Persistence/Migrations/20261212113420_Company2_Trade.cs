using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_Trade : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "LotNumbers",
                schema: "crm");

            migrationBuilder.AddColumn<Guid>(
                name: "LotId",
                schema: "crm",
                table: "Sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Lots",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('crm.\"LotNumbers\"')"),
                    Product = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Supplier = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Country = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ContractNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DirectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ManagerId = table.Column<Guid>(type: "uuid", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PricePerKg = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ExchangeRate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    ContractKg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    OrderedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Closed = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmLots", x => x.Id);
                    table.CheckConstraint("CK_CrmLots_ContractKg", "\"ContractKg\" > 0");
                    table.CheckConstraint("CK_CrmLots_ExchangeRate", "\"ExchangeRate\" IS NULL OR \"ExchangeRate\" > 0");
                    table.CheckConstraint("CK_CrmLots_PricePerKg", "\"PricePerKg\" > 0");
                    table.ForeignKey(
                        name: "FK_CrmLots_Dictionary_DirectionId",
                        column: x => x.DirectionId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmLots_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmLots_Users_ManagerId",
                        column: x => x.ManagerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Shipments",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DealId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    InvoiceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    InvoiceAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    InvoiceCurrency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Incoterms = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Carrier = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    TrackingNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CustomsDeclaration = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    OrderedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ShipPlanned = table.Column<DateOnly>(type: "date", nullable: true),
                    ShippedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ArrivalPlanned = table.Column<DateOnly>(type: "date", nullable: true),
                    ArrivedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ClearedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    DeliveryPlanned = table.Column<DateOnly>(type: "date", nullable: true),
                    DeliveredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmShipments", x => x.Id);
                    table.CheckConstraint("CK_CrmShipments_InvoiceAmount", "\"InvoiceAmount\" IS NULL OR \"InvoiceAmount\" >= 0");
                    table.ForeignKey(
                        name: "FK_CrmShipments_Deals_DealId",
                        column: x => x.DealId,
                        principalSchema: "crm",
                        principalTable: "Deals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CrmShipments_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LotTrucks",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LotId = table.Column<Guid>(type: "uuid", nullable: false),
                    Plate = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Kg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    DepartedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ArrivedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Freight = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Customs = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    OtherCosts = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmLotTrucks", x => x.Id);
                    table.CheckConstraint("CK_CrmLotTrucks_Amounts", "\"Kg\" > 0 AND \"Freight\" >= 0 AND \"Customs\" >= 0 AND \"OtherCosts\" >= 0");
                    table.ForeignKey(
                        name: "FK_CrmLotTrucks_Lots_LotId",
                        column: x => x.LotId,
                        principalSchema: "crm",
                        principalTable: "Lots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ShipmentCosts",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ShipmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmShipmentCosts", x => x.Id);
                    table.CheckConstraint("CK_CrmShipmentCosts_Amount", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_CrmShipmentCosts_Shipments_ShipmentId",
                        column: x => x.ShipmentId,
                        principalSchema: "crm",
                        principalTable: "Shipments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CrmSales_LotId",
                schema: "crm",
                table: "Sales",
                column: "LotId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmLots_Closed_OrderedOn",
                schema: "crm",
                table: "Lots",
                columns: new[] { "Closed", "OrderedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Lots_CreatedById",
                schema: "crm",
                table: "Lots",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_Lots_DirectionId",
                schema: "crm",
                table: "Lots",
                column: "DirectionId");

            migrationBuilder.CreateIndex(
                name: "IX_Lots_ManagerId",
                schema: "crm",
                table: "Lots",
                column: "ManagerId");

            migrationBuilder.CreateIndex(
                name: "UX_CrmLots_Number",
                schema: "crm",
                table: "Lots",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmLotTrucks_LotId",
                schema: "crm",
                table: "LotTrucks",
                column: "LotId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmShipmentCosts_ShipmentId",
                schema: "crm",
                table: "ShipmentCosts",
                column: "ShipmentId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmShipments_Cancelled_DeliveredOn",
                schema: "crm",
                table: "Shipments",
                columns: new[] { "Cancelled", "DeliveredOn" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmShipments_DealId",
                schema: "crm",
                table: "Shipments",
                column: "DealId");

            migrationBuilder.CreateIndex(
                name: "IX_Shipments_CreatedById",
                schema: "crm",
                table: "Shipments",
                column: "CreatedById");

            migrationBuilder.AddForeignKey(
                name: "FK_CrmSales_Lots_LotId",
                schema: "crm",
                table: "Sales",
                column: "LotId",
                principalSchema: "crm",
                principalTable: "Lots",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CrmSales_Lots_LotId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropTable(
                name: "LotTrucks",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "ShipmentCosts",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "Lots",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "Shipments",
                schema: "crm");

            migrationBuilder.DropIndex(
                name: "IX_CrmSales_LotId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "LotId",
                schema: "crm",
                table: "Sales");

            migrationBuilder.DropSequence(
                name: "LotNumbers",
                schema: "crm");
        }
    }
}
