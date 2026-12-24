using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Тип договора сделки: «через нас» или прямой договор клиента с заводом (завод платит нам комиссию продавца).
    /// Сделки, у которых уже указана комиссия, — прямые; остальные — через нас.
    /// </summary>
    public partial class Company2_DealScheme : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Scheme",
                schema: "crm",
                table: "Deals",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "ThroughUs");

            migrationBuilder.Sql("""UPDATE crm."Deals" SET "Scheme" = 'Direct' WHERE "CommissionPercent" IS NOT NULL;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Scheme",
                schema: "crm",
                table: "Deals");
        }
    }
}
