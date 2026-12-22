using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_QuoteEquipment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EquipmentId",
                schema: "crm",
                table: "QuoteLines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "QuoteEquipment",
                schema: "crm",
                columns: table => new
                {
                    QuoteId = table.Column<Guid>(type: "uuid", nullable: false),
                    EquipmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmQuoteEquipment", x => new { x.QuoteId, x.EquipmentId });
                    table.ForeignKey(
                        name: "FK_CrmQuoteEquipment_Equipment_EquipmentId",
                        column: x => x.EquipmentId,
                        principalSchema: "crm",
                        principalTable: "Equipment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CrmQuoteEquipment_Quotes_QuoteId",
                        column: x => x.QuoteId,
                        principalSchema: "crm",
                        principalTable: "Quotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CrmQuoteLines_EquipmentId",
                schema: "crm",
                table: "QuoteLines",
                column: "EquipmentId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmQuoteEquipment_EquipmentId",
                schema: "crm",
                table: "QuoteEquipment",
                column: "EquipmentId");

            migrationBuilder.AddForeignKey(
                name: "FK_CrmQuoteLines_Equipment_EquipmentId",
                schema: "crm",
                table: "QuoteLines",
                column: "EquipmentId",
                principalSchema: "crm",
                principalTable: "Equipment",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Прежнее единственное оборудование КП — первая единица КП. Строки КП по сервисной заявке — для оборудования заявки (оно же у КП);
            // строки обычных КП не привязываются: для какой единицы позиция, раньше не указывали.
            migrationBuilder.Sql("""
                INSERT INTO crm."QuoteEquipment" ("QuoteId", "EquipmentId", "SortOrder")
                SELECT q."Id", q."EquipmentId", 0 FROM crm."Quotes" q WHERE q."EquipmentId" IS NOT NULL
                ON CONFLICT DO NOTHING;

                UPDATE crm."QuoteLines" l SET "EquipmentId" = q."EquipmentId"
                FROM crm."Quotes" q
                WHERE l."QuoteId" = q."Id" AND q."ServiceTicketId" IS NOT NULL AND q."EquipmentId" IS NOT NULL AND l."EquipmentId" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CrmQuoteLines_Equipment_EquipmentId",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropTable(
                name: "QuoteEquipment",
                schema: "crm");

            migrationBuilder.DropIndex(
                name: "IX_CrmQuoteLines_EquipmentId",
                schema: "crm",
                table: "QuoteLines");

            migrationBuilder.DropColumn(
                name: "EquipmentId",
                schema: "crm",
                table: "QuoteLines");
        }
    }
}
