using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_SupplierPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ShipmentId",
                schema: "finance",
                table: "PlannedPayments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinancePlannedPayments_ShipmentId",
                schema: "finance",
                table: "PlannedPayments",
                column: "ShipmentId",
                filter: "\"ShipmentId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_FinancePlannedPayments_Shipments_ShipmentId",
                schema: "finance",
                table: "PlannedPayments",
                column: "ShipmentId",
                principalSchema: "crm",
                principalTable: "Shipments",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FinancePlannedPayments_Shipments_ShipmentId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropIndex(
                name: "IX_FinancePlannedPayments_ShipmentId",
                schema: "finance",
                table: "PlannedPayments");

            migrationBuilder.DropColumn(
                name: "ShipmentId",
                schema: "finance",
                table: "PlannedPayments");
        }
    }
}
