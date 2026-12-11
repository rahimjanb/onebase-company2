using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Recruitment_HhAdvancedMatching : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ProfileBuiltAt",
                schema: "recruitment",
                table: "HhVacancySearches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProfileJson",
                schema: "recruitment",
                table: "HhVacancySearches",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProfileOrigin",
                schema: "recruitment",
                table: "HhVacancySearches",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProfileSourceHash",
                schema: "recruitment",
                table: "HhVacancySearches",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ThresholdsJson",
                schema: "recruitment",
                table: "HhVacancySearches",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompanyProfileJson",
                schema: "recruitment",
                table: "HhSearchSettings",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BreakdownJson",
                schema: "recruitment",
                table: "HhMatchScores",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Confidence",
                schema: "recruitment",
                table: "HhMatchScores",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Eligibility",
                schema: "recruitment",
                table: "HhMatchScores",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EligibilityReason",
                schema: "recruitment",
                table: "HhMatchScores",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IndustryScore",
                schema: "recruitment",
                table: "HhMatchScores",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MatchGroup",
                schema: "recruitment",
                table: "HhMatchScores",
                type: "character varying(1)",
                maxLength: 1,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BreakdownJson",
                schema: "recruitment",
                table: "HhMatches",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Confidence",
                schema: "recruitment",
                table: "HhMatches",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Eligibility",
                schema: "recruitment",
                table: "HhMatches",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EligibilityDecision",
                schema: "recruitment",
                table: "HhMatches",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EligibilityDecisionAt",
                schema: "recruitment",
                table: "HhMatches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EligibilityDecisionById",
                schema: "recruitment",
                table: "HhMatches",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EligibilityDecisionNote",
                schema: "recruitment",
                table: "HhMatches",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EligibilityReason",
                schema: "recruitment",
                table: "HhMatches",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EngineVersion",
                schema: "recruitment",
                table: "HhMatches",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EvaluatedAt",
                schema: "recruitment",
                table: "HhMatches",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EvaluatedHash",
                schema: "recruitment",
                table: "HhMatches",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IndustryScore",
                schema: "recruitment",
                table: "HhMatches",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MatchGroup",
                schema: "recruitment",
                table: "HhMatches",
                type: "character varying(1)",
                maxLength: 1,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewReason",
                schema: "recruitment",
                table: "HhMatches",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_HhMatches_EngineVersion",
                schema: "recruitment",
                table: "HhMatches",
                column: "EngineVersion");

            migrationBuilder.CreateIndex(
                name: "IX_HhMatches_VacancyId_MatchGroup",
                schema: "recruitment",
                table: "HhMatches",
                columns: new[] { "VacancyId", "MatchGroup" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_HhMatches_EngineVersion",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropIndex(
                name: "IX_HhMatches_VacancyId_MatchGroup",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "ProfileBuiltAt",
                schema: "recruitment",
                table: "HhVacancySearches");

            migrationBuilder.DropColumn(
                name: "ProfileJson",
                schema: "recruitment",
                table: "HhVacancySearches");

            migrationBuilder.DropColumn(
                name: "ProfileOrigin",
                schema: "recruitment",
                table: "HhVacancySearches");

            migrationBuilder.DropColumn(
                name: "ProfileSourceHash",
                schema: "recruitment",
                table: "HhVacancySearches");

            migrationBuilder.DropColumn(
                name: "ThresholdsJson",
                schema: "recruitment",
                table: "HhVacancySearches");

            migrationBuilder.DropColumn(
                name: "CompanyProfileJson",
                schema: "recruitment",
                table: "HhSearchSettings");

            migrationBuilder.DropColumn(
                name: "BreakdownJson",
                schema: "recruitment",
                table: "HhMatchScores");

            migrationBuilder.DropColumn(
                name: "Confidence",
                schema: "recruitment",
                table: "HhMatchScores");

            migrationBuilder.DropColumn(
                name: "Eligibility",
                schema: "recruitment",
                table: "HhMatchScores");

            migrationBuilder.DropColumn(
                name: "EligibilityReason",
                schema: "recruitment",
                table: "HhMatchScores");

            migrationBuilder.DropColumn(
                name: "IndustryScore",
                schema: "recruitment",
                table: "HhMatchScores");

            migrationBuilder.DropColumn(
                name: "MatchGroup",
                schema: "recruitment",
                table: "HhMatchScores");

            migrationBuilder.DropColumn(
                name: "BreakdownJson",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "Confidence",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "Eligibility",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "EligibilityDecision",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "EligibilityDecisionAt",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "EligibilityDecisionById",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "EligibilityDecisionNote",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "EligibilityReason",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "EngineVersion",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "EvaluatedAt",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "EvaluatedHash",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "IndustryScore",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "MatchGroup",
                schema: "recruitment",
                table: "HhMatches");

            migrationBuilder.DropColumn(
                name: "ReviewReason",
                schema: "recruitment",
                table: "HhMatches");
        }
    }
}
