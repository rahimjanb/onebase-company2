using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Recruitment_HhSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HhProspects",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PersonKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CandidateId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    DoNotContact = table.Column<bool>(type: "boolean", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Area = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SalaryAmount = table.Column<int>(type: "integer", nullable: true),
                    SalaryCurrency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    ExperienceMonths = table.Column<int>(type: "integer", nullable: true),
                    EducationLevel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    HhUpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FirstFoundAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BestScore = table.Column<int>(type: "integer", nullable: true),
                    ContactsHidden = table.Column<bool>(type: "boolean", nullable: false),
                    ProtectedContacts = table.Column<string>(type: "text", nullable: true),
                    ContactsOpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ContactsOpenedById = table.Column<Guid>(type: "uuid", nullable: true),
                    FirstViewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FirstViewedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhProspects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HhProspects_Candidates_CandidateId",
                        column: x => x.CandidateId,
                        principalSchema: "recruitment",
                        principalTable: "Candidates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "HhSearchRuns",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Trigger = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    HeartbeatAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StopRequested = table.Column<bool>(type: "boolean", nullable: false),
                    Vacancies = table.Column<int>(type: "integer", nullable: false),
                    VacanciesDone = table.Column<int>(type: "integer", nullable: false),
                    Requests = table.Column<int>(type: "integer", nullable: false),
                    Found = table.Column<int>(type: "integer", nullable: false),
                    New = table.Column<int>(type: "integer", nullable: false),
                    Updated = table.Column<int>(type: "integer", nullable: false),
                    Analyzed = table.Column<int>(type: "integer", nullable: false),
                    FullResumes = table.Column<int>(type: "integer", nullable: false),
                    Errors = table.Column<int>(type: "integer", nullable: false),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DetailsJson = table.Column<string>(type: "jsonb", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhSearchRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HhSearchSettings",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    IntervalMinutes = table.Column<int>(type: "integer", nullable: false),
                    MinScore = table.Column<int>(type: "integer", nullable: false),
                    ResultsPerVacancy = table.Column<int>(type: "integer", nullable: false),
                    SearchRequestsPerDay = table.Column<int>(type: "integer", nullable: false),
                    AutoFullResumesPerDay = table.Column<int>(type: "integer", nullable: false),
                    FullResumesPerDay = table.Column<int>(type: "integer", nullable: false),
                    ContactsPerDay = table.Column<int>(type: "integer", nullable: false),
                    AiPerVacancyRun = table.Column<int>(type: "integer", nullable: false),
                    AiPerDay = table.Column<int>(type: "integer", nullable: false),
                    NotifyNew = table.Column<bool>(type: "boolean", nullable: false),
                    NotifyMinScore = table.Column<int>(type: "integer", nullable: false),
                    RetentionDays = table.Column<int>(type: "integer", nullable: false),
                    LastRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastSuccessAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AccessJson = table.Column<string>(type: "jsonb", nullable: true),
                    AccessCheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhSearchSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HhVacancySearches",
                schema: "recruitment",
                columns: table => new
                {
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Priority = table.Column<bool>(type: "boolean", nullable: false),
                    QueryJson = table.Column<string>(type: "jsonb", nullable: true),
                    QueryOrigin = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    QuerySourceHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    QueryBuiltAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    WeightsJson = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    MinScore = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    LastRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastSuccessAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SearchedUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastFound = table.Column<int>(type: "integer", nullable: false),
                    LastNew = table.Column<int>(type: "integer", nullable: false),
                    LastUpdated = table.Column<int>(type: "integer", nullable: false),
                    LastAnalyzed = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhVacancySearches", x => x.VacancyId);
                    table.ForeignKey(
                        name: "FK_HhVacancySearches_Vacancies_VacancyId",
                        column: x => x.VacancyId,
                        principalSchema: "recruitment",
                        principalTable: "Vacancies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HhContactOpenings",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProspectId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResumeId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CostNote = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    HttpStatus = table.Column<int>(type: "integer", nullable: true),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ExternalRef = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhContactOpenings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HhContactOpenings_HhProspects_ProspectId",
                        column: x => x.ProspectId,
                        principalSchema: "recruitment",
                        principalTable: "HhProspects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "HhProspectEvents",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    ProspectId = table.Column<Guid>(type: "uuid", nullable: false),
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: true),
                    MatchId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DataJson = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhProspectEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HhProspectEvents_HhProspects_ProspectId",
                        column: x => x.ProspectId,
                        principalSchema: "recruitment",
                        principalTable: "HhProspects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HhProspectResumes",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProspectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ResumeId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Area = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SalaryAmount = table.Column<int>(type: "integer", nullable: true),
                    SalaryCurrency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    ExperienceMonths = table.Column<int>(type: "integer", nullable: true),
                    EducationLevel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    HhCreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    HhUpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SiteUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ApiUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PdfUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ContactUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DataJson = table.Column<string>(type: "jsonb", nullable: false),
                    RawJson = table.Column<string>(type: "jsonb", nullable: false),
                    DataHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Full = table.Column<bool>(type: "boolean", nullable: false),
                    FullFetchedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FullFetchedById = table.Column<Guid>(type: "uuid", nullable: true),
                    FirstFoundAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhProspectResumes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HhProspectResumes_HhProspects_ProspectId",
                        column: x => x.ProspectId,
                        principalSchema: "recruitment",
                        principalTable: "HhProspects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HhMatches",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProspectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ResumeRowId = table.Column<Guid>(type: "uuid", nullable: false),
                    VacancyId = table.Column<Guid>(type: "uuid", nullable: false),
                    FoundInRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    SearchRank = table.Column<int>(type: "integer", nullable: true),
                    FirstFoundAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AnalysisStatus = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    AnalysisNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Score = table.Column<int>(type: "integer", nullable: true),
                    Completeness = table.Column<int>(type: "integer", nullable: true),
                    Unconfirmed = table.Column<int>(type: "integer", nullable: true),
                    Basis = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    Category = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    Summary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Recommendation = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DetailsJson = table.Column<string>(type: "jsonb", nullable: true),
                    AnalysisVersion = table.Column<int>(type: "integer", nullable: false),
                    AnalyzedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    AnalyzedHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Review = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedById = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhMatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HhMatches_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalSchema: "recruitment",
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_HhMatches_HhProspectResumes_ResumeRowId",
                        column: x => x.ResumeRowId,
                        principalSchema: "recruitment",
                        principalTable: "HhProspectResumes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HhMatches_HhProspects_ProspectId",
                        column: x => x.ProspectId,
                        principalSchema: "recruitment",
                        principalTable: "HhProspects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HhMatches_Vacancies_VacancyId",
                        column: x => x.VacancyId,
                        principalSchema: "recruitment",
                        principalTable: "Vacancies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HhMatchScores",
                schema: "recruitment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Score = table.Column<int>(type: "integer", nullable: false),
                    Completeness = table.Column<int>(type: "integer", nullable: false),
                    Unconfirmed = table.Column<int>(type: "integer", nullable: false),
                    Basis = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Category = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    Summary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    DetailsJson = table.Column<string>(type: "jsonb", nullable: true),
                    WeightsJson = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ResumeHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HhMatchScores", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HhMatchScores_HhMatches_MatchId",
                        column: x => x.MatchId,
                        principalSchema: "recruitment",
                        principalTable: "HhMatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HhContactOpenings_CreatedAt",
                schema: "recruitment",
                table: "HhContactOpenings",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_HhContactOpenings_ProspectId",
                schema: "recruitment",
                table: "HhContactOpenings",
                column: "ProspectId");

            migrationBuilder.CreateIndex(
                name: "IX_HhContactOpenings_ResumeId_Active",
                schema: "recruitment",
                table: "HhContactOpenings",
                column: "ResumeId",
                unique: true,
                filter: "\"Status\" IN ('Confirmed', 'Sending', 'Opened', 'Uncertain')");

            migrationBuilder.CreateIndex(
                name: "IX_HhMatches_AnalysisStatus_VacancyId",
                schema: "recruitment",
                table: "HhMatches",
                columns: new[] { "AnalysisStatus", "VacancyId" });

            migrationBuilder.CreateIndex(
                name: "IX_HhMatches_ApplicationId",
                schema: "recruitment",
                table: "HhMatches",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_HhMatches_ProspectId_VacancyId",
                schema: "recruitment",
                table: "HhMatches",
                columns: new[] { "ProspectId", "VacancyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HhMatches_ResumeRowId",
                schema: "recruitment",
                table: "HhMatches",
                column: "ResumeRowId");

            migrationBuilder.CreateIndex(
                name: "IX_HhMatches_VacancyId_Score",
                schema: "recruitment",
                table: "HhMatches",
                columns: new[] { "VacancyId", "Score" });

            migrationBuilder.CreateIndex(
                name: "IX_HhMatchScores_MatchId_Version",
                schema: "recruitment",
                table: "HhMatchScores",
                columns: new[] { "MatchId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HhProspectEvents_ProspectId_At",
                schema: "recruitment",
                table: "HhProspectEvents",
                columns: new[] { "ProspectId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_HhProspectResumes_ProspectId",
                schema: "recruitment",
                table: "HhProspectResumes",
                column: "ProspectId");

            migrationBuilder.CreateIndex(
                name: "IX_HhProspectResumes_ResumeId",
                schema: "recruitment",
                table: "HhProspectResumes",
                column: "ResumeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HhProspects_CandidateId",
                schema: "recruitment",
                table: "HhProspects",
                column: "CandidateId");

            migrationBuilder.CreateIndex(
                name: "IX_HhProspects_LastSeenAt",
                schema: "recruitment",
                table: "HhProspects",
                column: "LastSeenAt");

            migrationBuilder.CreateIndex(
                name: "IX_HhProspects_PersonKey",
                schema: "recruitment",
                table: "HhProspects",
                column: "PersonKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HhProspects_Status_FirstFoundAt",
                schema: "recruitment",
                table: "HhProspects",
                columns: new[] { "Status", "FirstFoundAt" });

            migrationBuilder.CreateIndex(
                name: "IX_HhSearchRuns_Running",
                schema: "recruitment",
                table: "HhSearchRuns",
                column: "Status",
                unique: true,
                filter: "\"Status\" = 'Running'");

            migrationBuilder.CreateIndex(
                name: "IX_HhSearchRuns_StartedAt",
                schema: "recruitment",
                table: "HhSearchRuns",
                column: "StartedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HhContactOpenings",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhMatchScores",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhProspectEvents",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhSearchRuns",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhSearchSettings",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhVacancySearches",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhMatches",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhProspectResumes",
                schema: "recruitment");

            migrationBuilder.DropTable(
                name: "HhProspects",
                schema: "recruitment");
        }
    }
}
