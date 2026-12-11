using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Sales_DealerSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DealerSchedules",
                schema: "sales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Counterparty = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Slots = table.Column<List<int>>(type: "integer[]", nullable: false),
                    TruckMinKg = table.Column<decimal>(type: "numeric(12,1)", precision: 12, scale: 1, nullable: true),
                    TruckMaxKg = table.Column<decimal>(type: "numeric(12,1)", precision: 12, scale: 1, nullable: true),
                    Car = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DealerSchedules", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DealerSchedules_Counterparty",
                schema: "sales",
                table: "DealerSchedules",
                column: "Counterparty",
                unique: true);

            // company2: расписания дилеров первой компании не создаются (данные — только в тестах, LegacySeed).
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DealerSchedules",
                schema: "sales");
        }
    }
}
