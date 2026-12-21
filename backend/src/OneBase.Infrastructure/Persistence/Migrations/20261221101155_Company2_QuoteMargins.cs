using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_QuoteMargins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Warranty",
                schema: "crm",
                table: "QuoteSettings",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Remark",
                schema: "crm",
                table: "Quotes",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Warranty",
                schema: "crm",
                table: "Quotes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            // Право «CRM: себестоимость и маржа в КП» (crm.cost) — один раз всем, кто сейчас видит КП: ролям с CRM и сотрудникам с правами,
            // отмеченными вручную (иначе галочки без нового права его бы сняли). Дальше его снимают галочкой в окне сотрудника.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('public."RolePermission"') IS NOT NULL THEN
                        INSERT INTO public."RolePermission" ("RoleId", "Code")
                        SELECT DISTINCT rp."RoleId", 'crm.cost' FROM public."RolePermission" rp
                        WHERE rp."Code" = 'crm.use'
                          AND NOT EXISTS (SELECT 1 FROM public."RolePermission" x WHERE x."RoleId" = rp."RoleId" AND x."Code" = 'crm.cost');
                    END IF;
                    IF to_regclass('public."Users"') IS NOT NULL THEN
                        UPDATE public."Users" SET "Rights" = array_append("Rights", 'crm.cost')
                        WHERE "Rights" IS NOT NULL AND NOT ('crm.cost' = ANY ("Rights"));
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('public."RolePermission"') IS NOT NULL THEN
                        DELETE FROM public."RolePermission" WHERE "Code" = 'crm.cost';
                    END IF;
                    IF to_regclass('public."Users"') IS NOT NULL THEN
                        UPDATE public."Users" SET "Rights" = array_remove("Rights", 'crm.cost') WHERE "Rights" IS NOT NULL;
                    END IF;
                END $$;
                """);

            migrationBuilder.DropColumn(
                name: "Warranty",
                schema: "crm",
                table: "QuoteSettings");

            migrationBuilder.DropColumn(
                name: "Remark",
                schema: "crm",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "Warranty",
                schema: "crm",
                table: "Quotes");
        }
    }
}
