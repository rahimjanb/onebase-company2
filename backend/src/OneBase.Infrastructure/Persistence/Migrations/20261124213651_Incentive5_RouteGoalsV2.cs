using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Incentive5_RouteGoalsV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Goals",
                schema: "incentive",
                table: "RouteTargets",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CashbackAccruals",
                schema: "incentive",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    AgentId = table.Column<long>(type: "bigint", nullable: false),
                    MarketId = table.Column<long>(type: "bigint", nullable: false),
                    OrderDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OrderCreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Segment = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                    ListSum = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    BaseSum = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    NetSum = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Issued = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    DeliveredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Stand = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncentiveCashbackAccruals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CashbackAccruals_Programs_ProgramId",
                        column: x => x.ProgramId,
                        principalSchema: "incentive",
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IncentiveCashbackAccruals_Program_Agent_Date",
                schema: "incentive",
                table: "CashbackAccruals",
                columns: new[] { "ProgramId", "AgentId", "OrderDate" });

            migrationBuilder.CreateIndex(
                name: "IX_IncentiveCashbackAccruals_Program_Kind_Order",
                schema: "incentive",
                table: "CashbackAccruals",
                columns: new[] { "ProgramId", "Kind", "OrderId" },
                unique: true);

            // company2: цели акции первой компании не создаются (данные — только в тестах, LegacySeed).

            // company2: срок акции первой компании не меняется — акции нет.

            // Расписание v2: итог команды СВР — 18:30 (было 19:30), итог месяца — последний рабочий день месяца 18:00 (было 1-е число 09:00). Только
            // запуски, время которых администратор не менял.
            migrationBuilder.Sql("""
                UPDATE telegram."ReportJobs" SET "Time" = '18:30', "Version" = "Version" + 1, "ArmedAt" = now(), "UpdatedAt" = now()
                WHERE "Code" = 'incentive.team' AND "Time" = '19:30';
                UPDATE telegram."ReportJobs" SET "Time" = '18:00', "Version" = "Version" + 1, "ArmedAt" = now(), "UpdatedAt" = now()
                WHERE "Code" = 'incentive.month' AND "Time" = '09:00';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE telegram."ReportJobs" SET "Time" = '19:30', "Version" = "Version" + 1, "UpdatedAt" = now() WHERE "Code" = 'incentive.team' AND "Time" = '18:30';
                UPDATE telegram."ReportJobs" SET "Time" = '09:00', "Version" = "Version" + 1, "UpdatedAt" = now() WHERE "Code" = 'incentive.month' AND "Time" = '18:00';
                """);

            migrationBuilder.DropTable(
                name: "CashbackAccruals",
                schema: "incentive");

            migrationBuilder.DropColumn(
                name: "Goals",
                schema: "incentive",
                table: "RouteTargets");
        }
    }
}
