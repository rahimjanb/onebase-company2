using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Hr_OrgStructure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrgNodes",
                schema: "hr",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Tag = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    PersonName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Meta = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Tone = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Positions = table.Column<int>(type: "integer", nullable: false),
                    Filled = table.Column<int>(type: "integer", nullable: false),
                    Vacancies = table.Column<int>(type: "integer", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmployeeId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HrOrgNodes", x => x.Id);
                    table.CheckConstraint("CK_HrOrgNodes_Counts", "\"Positions\" >= 0 AND \"Filled\" >= 0 AND \"Vacancies\" >= 0");
                    table.ForeignKey(
                        name: "FK_HrOrgNodes_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_HrOrgNodes_HrEmployees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "hr",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_HrOrgNodes_Parent",
                        column: x => x.ParentId,
                        principalSchema: "hr",
                        principalTable: "OrgNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HrOrgNodes_ParentId_SortOrder",
                schema: "hr",
                table: "OrgNodes",
                columns: new[] { "ParentId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_OrgNodes_DepartmentId",
                schema: "hr",
                table: "OrgNodes",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgNodes_EmployeeId",
                schema: "hr",
                table: "OrgNodes",
                column: "EmployeeId");

            // company2: штатное расписание первой компании не создаётся (структуру ведёт HR; данные для тестов — LegacySeed, обезличены).
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrgNodes",
                schema: "hr");
        }
    }
}
