using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Incentive3_NovemberPromos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AvgCheck",
                schema: "incentive",
                table: "RouteTargets",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Placement",
                schema: "incentive",
                table: "RouteTargets",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "route");

            migrationBuilder.AddColumn<bool>(
                name: "PlanAdded",
                schema: "incentive",
                table: "RouteTargets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Sets",
                schema: "incentive",
                table: "RouteTargets",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Sleeping",
                schema: "incentive",
                table: "RouteTargets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PromosJson",
                schema: "incentive",
                table: "Programs",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.CreateTable(
                name: "DayResults",
                schema: "incentive",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgentId = table.Column<long>(type: "bigint", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Wholesale = table.Column<bool>(type: "boolean", nullable: false),
                    TwizosKg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    OutOfRouteKg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    Sets = table.Column<int>(type: "integer", nullable: false),
                    Mugs = table.Column<int>(type: "integer", nullable: false),
                    Thermoses = table.Column<int>(type: "integer", nullable: false),
                    Kettles = table.Column<int>(type: "integer", nullable: false),
                    SleepingPlanned = table.Column<int>(type: "integer", nullable: false),
                    SleepingWoken = table.Column<int>(type: "integer", nullable: false),
                    Cashback = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    BestPlace = table.Column<int>(type: "integer", nullable: true),
                    BestWinner = table.Column<bool>(type: "boolean", nullable: false),
                    BestPrize = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncentiveDayResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DayResults_Programs_ProgramId",
                        column: x => x.ProgramId,
                        principalSchema: "incentive",
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Payouts",
                schema: "incentive",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgentId = table.Column<long>(type: "bigint", nullable: false),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PaidById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncentivePayouts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Payouts_Programs_ProgramId",
                        column: x => x.ProgramId,
                        principalSchema: "incentive",
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SleepingMarkets",
                schema: "incentive",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    MarketId = table.Column<long>(type: "bigint", nullable: false),
                    ListedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    RemovedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    FilePriority = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UploadedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncentiveSleepingMarkets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SleepingMarkets_Programs_ProgramId",
                        column: x => x.ProgramId,
                        principalSchema: "incentive",
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IncentiveDayResults_Program_Agent_Date",
                schema: "incentive",
                table: "DayResults",
                columns: new[] { "ProgramId", "AgentId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IncentiveDayResults_Program_Date",
                schema: "incentive",
                table: "DayResults",
                columns: new[] { "ProgramId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_IncentivePayouts_Program_Agent_Week_Kind",
                schema: "incentive",
                table: "Payouts",
                columns: new[] { "ProgramId", "AgentId", "WeekStart", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IncentiveSleepingMarkets_Program_Market",
                schema: "incentive",
                table: "SleepingMarkets",
                columns: new[] { "ProgramId", "MarketId" },
                unique: true);

            // company2: акции первой компании не создаются (данные — только в тестах, LegacySeed).
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // company2: откат данных акции первой компании не нужен — их нет.

            migrationBuilder.DropTable(
                name: "DayResults",
                schema: "incentive");

            migrationBuilder.DropTable(
                name: "Payouts",
                schema: "incentive");

            migrationBuilder.DropTable(
                name: "SleepingMarkets",
                schema: "incentive");

            migrationBuilder.DropColumn(
                name: "AvgCheck",
                schema: "incentive",
                table: "RouteTargets");

            migrationBuilder.DropColumn(
                name: "Placement",
                schema: "incentive",
                table: "RouteTargets");

            migrationBuilder.DropColumn(
                name: "PlanAdded",
                schema: "incentive",
                table: "RouteTargets");

            migrationBuilder.DropColumn(
                name: "Sets",
                schema: "incentive",
                table: "RouteTargets");

            migrationBuilder.DropColumn(
                name: "Sleeping",
                schema: "incentive",
                table: "RouteTargets");

            migrationBuilder.DropColumn(
                name: "PromosJson",
                schema: "incentive",
                table: "Programs");
        }
    }
}
