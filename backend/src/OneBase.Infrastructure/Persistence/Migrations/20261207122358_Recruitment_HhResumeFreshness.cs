using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Свежесть резюме HH (07.12.2026): срок «резюме обновлено не позже, дней» (60) и допустимые статусы поиска работы в настройках поиска, статус
    /// поиска работы у найденного человека и его резюме. Только новые колонки; существующая строка настроек получает значения по умолчанию.
    /// </summary>
    public partial class Recruitment_HhResumeFreshness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "JobSearchStatuses",
                schema: "recruitment",
                table: "HhSearchSettings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "active_search,looking_for_offers,has_job_offer");

            migrationBuilder.AddColumn<int>(
                name: "MaxResumeAgeDays",
                schema: "recruitment",
                table: "HhSearchSettings",
                type: "integer",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.AddColumn<string>(
                name: "JobSearchStatus",
                schema: "recruitment",
                table: "HhProspects",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JobSearchStatus",
                schema: "recruitment",
                table: "HhProspectResumes",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "JobSearchStatuses",
                schema: "recruitment",
                table: "HhSearchSettings");

            migrationBuilder.DropColumn(
                name: "MaxResumeAgeDays",
                schema: "recruitment",
                table: "HhSearchSettings");

            migrationBuilder.DropColumn(
                name: "JobSearchStatus",
                schema: "recruitment",
                table: "HhProspects");

            migrationBuilder.DropColumn(
                name: "JobSearchStatus",
                schema: "recruitment",
                table: "HhProspectResumes");
        }
    }
}
