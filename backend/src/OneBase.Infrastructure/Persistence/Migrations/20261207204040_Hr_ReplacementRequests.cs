using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Hr_ReplacementRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                schema: "recruitment",
                table: "HiringRequests",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "New");

            migrationBuilder.AddColumn<long>(
                name: "ReplacedLinkoUserId",
                schema: "recruitment",
                table: "HiringRequests",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReplacedName",
                schema: "recruitment",
                table: "HiringRequests",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                schema: "recruitment",
                table: "HiringRequests",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ReplacementDecisions",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LinkoUserId = table.Column<long>(type: "bigint", nullable: false),
                    AgentName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TaskId = table.Column<Guid>(type: "uuid", nullable: true),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HrReplacementDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HrReplacementDecisions_WorkTasks_TaskId",
                        column: x => x.TaskId,
                        principalSchema: "work",
                        principalTable: "Tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequests_Kind_Status",
                schema: "recruitment",
                table: "HiringRequests",
                columns: new[] { "Kind", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequests_ReplacedLinkoUserId",
                schema: "recruitment",
                table: "HiringRequests",
                column: "ReplacedLinkoUserId",
                filter: "\"ReplacedLinkoUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_HiringRequests_ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests",
                column: "ReplacedOrgNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_HrReplacementDecisions_LinkoUserId_CreatedAt",
                schema: "hr",
                table: "ReplacementDecisions",
                columns: new[] { "LinkoUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ReplacementDecisions_TaskId",
                schema: "hr",
                table: "ReplacementDecisions",
                column: "TaskId");

            migrationBuilder.AddForeignKey(
                name: "FK_HiringRequests_OrgNodes_ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests",
                column: "ReplacedOrgNodeId",
                principalSchema: "hr",
                principalTable: "OrgNodes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HiringRequests_OrgNodes_ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropTable(
                name: "ReplacementDecisions",
                schema: "hr");

            migrationBuilder.DropIndex(
                name: "IX_HiringRequests_Kind_Status",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropIndex(
                name: "IX_HiringRequests_ReplacedLinkoUserId",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropIndex(
                name: "IX_HiringRequests_ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropColumn(
                name: "Kind",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropColumn(
                name: "ReplacedLinkoUserId",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropColumn(
                name: "ReplacedName",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropColumn(
                name: "ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropColumn(
                name: "Source",
                schema: "recruitment",
                table: "HiringRequests");
        }
    }
}
