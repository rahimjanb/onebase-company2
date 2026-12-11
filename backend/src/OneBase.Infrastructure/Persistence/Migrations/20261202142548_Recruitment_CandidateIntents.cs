using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Recruitment_CandidateIntents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContactPauseReason",
                schema: "recruitment",
                table: "Candidates",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ContactPausedUntil",
                schema: "recruitment",
                table: "Candidates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DoNotContact",
                schema: "recruitment",
                table: "Candidates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DoNotContactAt",
                schema: "recruitment",
                table: "Candidates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DoNotContactReason",
                schema: "recruitment",
                table: "Candidates",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DoNotContactSource",
                schema: "recruitment",
                table: "Candidates",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CloseReason",
                schema: "recruitment",
                table: "Applications",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ContactSuppressions",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ValueHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CandidateId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    LiftedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LiftedById = table.Column<Guid>(type: "uuid", nullable: true),
                    LiftBasis = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactSuppressions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "IntentEvents",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CandidateId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: true),
                    MessageId = table.Column<int>(type: "integer", nullable: true),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Intent = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    Confidence = table.Column<decimal>(type: "numeric(3,2)", precision: 3, scale: 2, nullable: false),
                    Detector = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Action = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    StatusBefore = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StatusAfter = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CancelledMessages = table.Column<int>(type: "integer", nullable: false),
                    CancelledInterviews = table.Column<int>(type: "integer", nullable: false),
                    Result = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IntentEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IntentEvents_Candidates_CandidateId",
                        column: x => x.CandidateId,
                        principalSchema: "recruitment",
                        principalTable: "Candidates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContactSuppressions_CandidateId",
                schema: "recruitment",
                table: "ContactSuppressions",
                column: "CandidateId");

            migrationBuilder.CreateIndex(
                name: "IX_ContactSuppressions_Kind_ValueHash",
                schema: "recruitment",
                table: "ContactSuppressions",
                columns: new[] { "Kind", "ValueHash" },
                unique: true,
                filter: "\"LiftedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_IntentEvents_CandidateId_CreatedAt",
                schema: "recruitment",
                table: "IntentEvents",
                columns: new[] { "CandidateId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContactSuppressions",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "IntentEvents",
                schema: "recruitment");

            migrationBuilder.DropColumn(
                name: "ContactPauseReason",
                schema: "recruitment",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "ContactPausedUntil",
                schema: "recruitment",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "DoNotContact",
                schema: "recruitment",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "DoNotContactAt",
                schema: "recruitment",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "DoNotContactReason",
                schema: "recruitment",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "DoNotContactSource",
                schema: "recruitment",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "CloseReason",
                schema: "recruitment",
                table: "Applications");
        }
    }
}
