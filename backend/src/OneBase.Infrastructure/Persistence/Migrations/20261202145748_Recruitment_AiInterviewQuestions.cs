using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Recruitment_AiInterviewQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AiInterviewItems",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CandidateId = table.Column<Guid>(type: "uuid", nullable: false),
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SetId = table.Column<Guid>(type: "uuid", nullable: true),
                    QuestionId = table.Column<Guid>(type: "uuid", nullable: true),
                    QuestionCode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    ParentItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    Category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Competency = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    QuestionText = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    AskedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AnswerText = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Score = table.Column<int>(type: "integer", nullable: true),
                    Rationale = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ConfirmedJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    GapsJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    NeedsFollowUp = table.Column<bool>(type: "boolean", nullable: false),
                    Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: true),
                    MessageId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiInterviewItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiInterviewItems_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalSchema: "recruitment",
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AiInterviewReports",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CandidateId = table.Column<Guid>(type: "uuid", nullable: false),
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SetId = table.Column<Guid>(type: "uuid", nullable: true),
                    Trigger = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Asked = table.Column<int>(type: "integer", nullable: false),
                    Answered = table.Column<int>(type: "integer", nullable: false),
                    AverageScore = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: true),
                    CategoryScoresJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    StrongJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    GapsJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ToVerifyJson = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    SummaryJson = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    Recommendation = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiInterviewReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiInterviewReports_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalSchema: "recruitment",
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VacancyQuestionSets",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Origin = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    SourceHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SettingsJson = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ProfileJson = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    InputTokens = table.Column<int>(type: "integer", nullable: false),
                    OutputTokens = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    BasedOnSetId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    ActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VacancyQuestionSets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VacancyQuestionSets_Vacancies_VacancyId",
                        column: x => x.VacancyId,
                        principalSchema: "recruitment",
                        principalTable: "Vacancies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VacancyQuestionSettings",
                schema: "recruitment",
                columns: table => new
                {
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Difficulty = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    CountsJson = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CategoriesJson = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ChatBudget = table.Column<int>(type: "integer", nullable: false),
                    AutoGenerate = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VacancyQuestionSettings", x => x.VacancyId);
                    table.ForeignKey(
                        name: "FK_VacancyQuestionSettings_Vacancies_VacancyId",
                        column: x => x.VacancyId,
                        principalSchema: "recruitment",
                        principalTable: "Vacancies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VacancyQuestions",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Competency = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Difficulty = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Expected = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Origin = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Approved = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VacancyQuestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VacancyQuestions_VacancyQuestionSets_SetId",
                        column: x => x.SetId,
                        principalSchema: "recruitment",
                        principalTable: "VacancyQuestionSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiInterviewItems_ApplicationId_AskedAt",
                schema: "recruitment",
                table: "AiInterviewItems",
                columns: new[] { "ApplicationId", "AskedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiInterviewReports_ApplicationId_CreatedAt",
                schema: "recruitment",
                table: "AiInterviewReports",
                columns: new[] { "ApplicationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_VacancyQuestions_SetId_Order",
                schema: "recruitment",
                table: "VacancyQuestions",
                columns: new[] { "SetId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_VacancyQuestionSets_VacancyId_Active",
                schema: "recruitment",
                table: "VacancyQuestionSets",
                column: "VacancyId",
                unique: true,
                filter: "\"Status\" = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_VacancyQuestionSets_VacancyId_Version",
                schema: "recruitment",
                table: "VacancyQuestionSets",
                columns: new[] { "VacancyId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiInterviewItems",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "AiInterviewReports",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "VacancyQuestions",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "VacancyQuestionSettings",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "VacancyQuestionSets",
                schema: "recruitment");
        }
    }
}
