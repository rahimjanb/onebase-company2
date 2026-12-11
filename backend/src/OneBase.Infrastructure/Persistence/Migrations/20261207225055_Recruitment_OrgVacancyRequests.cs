using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Recruitment_OrgVacancyRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HiringRequests_OrgNodes_ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.RenameColumn(
                name: "ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests",
                newName: "OrgNodeId");

            migrationBuilder.RenameIndex(
                name: "IX_HiringRequests_ReplacedOrgNodeId",
                schema: "recruitment",
                table: "HiringRequests",
                newName: "IX_HiringRequests_OrgNodeId");

            migrationBuilder.AddColumn<bool>(
                name: "OrgVacancyAdded",
                schema: "recruitment",
                table: "HiringRequests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddForeignKey(
                name: "FK_HiringRequests_OrgNodes_OrgNodeId",
                schema: "recruitment",
                table: "HiringRequests",
                column: "OrgNodeId",
                principalSchema: "hr",
                principalTable: "OrgNodes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HiringRequests_OrgNodes_OrgNodeId",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.DropColumn(
                name: "OrgVacancyAdded",
                schema: "recruitment",
                table: "HiringRequests");

            migrationBuilder.RenameColumn(
                name: "OrgNodeId",
                schema: "recruitment",
                table: "HiringRequests",
                newName: "ReplacedOrgNodeId");

            migrationBuilder.RenameIndex(
                name: "IX_HiringRequests_OrgNodeId",
                schema: "recruitment",
                table: "HiringRequests",
                newName: "IX_HiringRequests_ReplacedOrgNodeId");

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
    }
}
