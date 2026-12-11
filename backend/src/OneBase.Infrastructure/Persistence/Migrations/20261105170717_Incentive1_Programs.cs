using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Incentive1_Programs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "incentive");

            migrationBuilder.CreateTable(
                name: "Programs",
                schema: "incentive",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Product = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ProductTypeIds = table.Column<long[]>(type: "bigint[]", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TiersJson = table.Column<string>(type: "jsonb", nullable: false),
                    MonthsJson = table.Column<string>(type: "jsonb", nullable: false),
                    StoreSetsJson = table.Column<string>(type: "jsonb", nullable: false),
                    WholesaleAgentIds = table.Column<long[]>(type: "bigint[]", nullable: false),
                    SeparateWholesale = table.Column<bool>(type: "boolean", nullable: false),
                    SvCopies = table.Column<bool>(type: "boolean", nullable: false),
                    SvSummary = table.Column<bool>(type: "boolean", nullable: false),
                    RmMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    StaleData = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncentivePrograms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RouteTargets",
                schema: "incentive",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgentId = table.Column<long>(type: "bigint", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    MarketId = table.Column<long>(type: "bigint", nullable: false),
                    MarketName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    RouteSource = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Sub = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Set = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TargetKg = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    Prize = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    BattleLevel = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    AvgMonth = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncentiveRouteTargets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RouteTargets_Programs_ProgramId",
                        column: x => x.ProgramId,
                        principalSchema: "incentive",
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IncentivePrograms_Code",
                schema: "incentive",
                table: "Programs",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IncentiveRouteTargets_Program_Agent_Date_Market",
                schema: "incentive",
                table: "RouteTargets",
                columns: new[] { "ProgramId", "AgentId", "Date", "MarketId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IncentiveRouteTargets_Program_Date",
                schema: "incentive",
                table: "RouteTargets",
                columns: new[] { "ProgramId", "Date" });

            // company2: стартовая акция первой компании не создаётся (данные — только в тестах, LegacySeed).
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RouteTargets",
                schema: "incentive");

            migrationBuilder.DropTable(
                name: "Programs",
                schema: "incentive");
        }
    }
}
