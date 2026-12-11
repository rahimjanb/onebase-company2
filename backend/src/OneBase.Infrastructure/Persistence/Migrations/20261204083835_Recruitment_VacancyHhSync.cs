using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Recruitment_VacancyHhSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArchivedAt",
                schema: "recruitment",
                table: "Vacancies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HhDataHash",
                schema: "recruitment",
                table: "Vacancies",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HhEmployerId",
                schema: "recruitment",
                table: "Vacancies",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HhState",
                schema: "recruitment",
                table: "Vacancies",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HhSyncError",
                schema: "recruitment",
                table: "Vacancies",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "HhSyncedAt",
                schema: "recruitment",
                table: "Vacancies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                schema: "recruitment",
                table: "Vacancies",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "OneBase"); // все вакансии до 04.12 созданы в OneBase

            migrationBuilder.AddColumn<Guid>(
                name: "ImportDepartmentId",
                schema: "recruitment",
                table: "HhConnection",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ImportVacancies",
                schema: "recruitment",
                table: "HhConnection",
                type: "boolean",
                nullable: false,
                defaultValue: true); // импорт вакансий HH включён по ТЗ 04.12 (выключается в «Интеграции → HR → HH.uz»)

            // Связи вакансий с HH до 04.12 — без работодателя: проставить работодателя подключённого аккаунта (только пустые поля, данные не меняются).
            migrationBuilder.Sql("""
                UPDATE recruitment."Vacancies" AS v
                SET "HhEmployerId" = c."EmployerId"
                FROM recruitment."HhConnection" AS c
                WHERE c."Id" = 1 AND c."EmployerId" IS NOT NULL AND v."HhVacancyId" IS NOT NULL AND v."HhEmployerId" IS NULL;
                """);

            migrationBuilder.CreateTable(
                name: "VacancyHhEvents",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: true),
                    HhVacancyId = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Error = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VacancyHhEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Vacancies_HhEmployerId_HhVacancyId",
                schema: "recruitment",
                table: "Vacancies",
                columns: new[] { "HhEmployerId", "HhVacancyId" },
                unique: true,
                filter: "\"HhVacancyId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_VacancyHhEvents_At",
                schema: "recruitment",
                table: "VacancyHhEvents",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_VacancyHhEvents_VacancyId_At",
                schema: "recruitment",
                table: "VacancyHhEvents",
                columns: new[] { "VacancyId", "At" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VacancyHhEvents",
                schema: "recruitment");

            migrationBuilder.DropIndex(
                name: "IX_Vacancies_HhEmployerId_HhVacancyId",
                schema: "recruitment",
                table: "Vacancies");

            migrationBuilder.DropColumn(
                name: "ArchivedAt",
                schema: "recruitment",
                table: "Vacancies");

            migrationBuilder.DropColumn(
                name: "HhDataHash",
                schema: "recruitment",
                table: "Vacancies");

            migrationBuilder.DropColumn(
                name: "HhEmployerId",
                schema: "recruitment",
                table: "Vacancies");

            migrationBuilder.DropColumn(
                name: "HhState",
                schema: "recruitment",
                table: "Vacancies");

            migrationBuilder.DropColumn(
                name: "HhSyncError",
                schema: "recruitment",
                table: "Vacancies");

            migrationBuilder.DropColumn(
                name: "HhSyncedAt",
                schema: "recruitment",
                table: "Vacancies");

            migrationBuilder.DropColumn(
                name: "Source",
                schema: "recruitment",
                table: "Vacancies");

            migrationBuilder.DropColumn(
                name: "ImportDepartmentId",
                schema: "recruitment",
                table: "HhConnection");

            migrationBuilder.DropColumn(
                name: "ImportVacancies",
                schema: "recruitment",
                table: "HhConnection");
        }
    }
}
