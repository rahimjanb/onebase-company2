using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_QuoteDeal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DealId",
                schema: "crm",
                table: "Quotes",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmQuotes_DealId",
                schema: "crm",
                table: "Quotes",
                column: "DealId");

            migrationBuilder.AddForeignKey(
                name: "FK_CrmQuotes_Deals_DealId",
                schema: "crm",
                table: "Quotes",
                column: "DealId",
                principalSchema: "crm",
                principalTable: "Deals",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CrmQuotes_Deals_DealId",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropIndex(
                name: "IX_CrmQuotes_DealId",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "DealId",
                schema: "crm",
                table: "Quotes");
        }
    }
}
