using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_Service : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "ServiceTicketNumbers",
                schema: "crm");

            migrationBuilder.AddColumn<int>(
                name: "ServiceIntervalMonths",
                schema: "crm",
                table: "Equipment",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ServiceTickets",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('crm.\"ServiceTicketNumbers\"')"),
                    ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                    EquipmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    DealId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    Contact = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    OpenedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PlannedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ClosedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    EngineerId = table.Column<Guid>(type: "uuid", nullable: true),
                    Billable = table.Column<bool>(type: "boolean", nullable: false),
                    Resolution = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmServiceTickets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmServiceTickets_Clients_ClientId",
                        column: x => x.ClientId,
                        principalSchema: "crm",
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CrmServiceTickets_Deals_DealId",
                        column: x => x.DealId,
                        principalSchema: "crm",
                        principalTable: "Deals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmServiceTickets_Equipment_EquipmentId",
                        column: x => x.EquipmentId,
                        principalSchema: "crm",
                        principalTable: "Equipment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmServiceTickets_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CrmServiceTickets_Users_EngineerId",
                        column: x => x.EngineerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ServiceParts",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemSourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                    Price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmServiceParts", x => x.Id);
                    table.CheckConstraint("CK_CrmServiceParts_Amounts", "\"Quantity\" > 0 AND \"Amount\" >= 0 AND (\"Price\" IS NULL OR \"Price\" >= 0)");
                    table.ForeignKey(
                        name: "FK_CrmServiceParts_ServiceTickets_TicketId",
                        column: x => x.TicketId,
                        principalSchema: "crm",
                        principalTable: "ServiceTickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ServiceVisits",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    EngineerId = table.Column<Guid>(type: "uuid", nullable: true),
                    Hours = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    LaborAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Expenses = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Summary = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmServiceVisits", x => x.Id);
                    table.CheckConstraint("CK_CrmServiceVisits_Amounts", "\"LaborAmount\" >= 0 AND \"Expenses\" >= 0");
                    table.CheckConstraint("CK_CrmServiceVisits_Hours", "\"Hours\" BETWEEN 0 AND 500");
                    table.ForeignKey(
                        name: "FK_CrmServiceVisits_ServiceTickets_TicketId",
                        column: x => x.TicketId,
                        principalSchema: "crm",
                        principalTable: "ServiceTickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CrmServiceVisits_Users_EngineerId",
                        column: x => x.EngineerId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_CrmEquipment_ServiceIntervalMonths",
                schema: "crm",
                table: "Equipment",
                sql: "\"ServiceIntervalMonths\" IS NULL OR \"ServiceIntervalMonths\" BETWEEN 1 AND 60");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceParts_TicketId",
                schema: "crm",
                table: "ServiceParts",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceTickets_ClientId",
                schema: "crm",
                table: "ServiceTickets",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceTickets_ClosedOn",
                schema: "crm",
                table: "ServiceTickets",
                column: "ClosedOn");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceTickets_EngineerId",
                schema: "crm",
                table: "ServiceTickets",
                column: "EngineerId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceTickets_EquipmentId",
                schema: "crm",
                table: "ServiceTickets",
                column: "EquipmentId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceTickets_Status_DueDate",
                schema: "crm",
                table: "ServiceTickets",
                columns: new[] { "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiceTickets_CreatedById",
                schema: "crm",
                table: "ServiceTickets",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceTickets_DealId",
                schema: "crm",
                table: "ServiceTickets",
                column: "DealId");

            migrationBuilder.CreateIndex(
                name: "UX_CrmServiceTickets_Number",
                schema: "crm",
                table: "ServiceTickets",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceVisits_Date_EngineerId",
                schema: "crm",
                table: "ServiceVisits",
                columns: new[] { "Date", "EngineerId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmServiceVisits_TicketId",
                schema: "crm",
                table: "ServiceVisits",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceVisits_EngineerId",
                schema: "crm",
                table: "ServiceVisits",
                column: "EngineerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ServiceParts",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "ServiceVisits",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "ServiceTickets",
                schema: "crm");

            migrationBuilder.DropCheckConstraint(
                name: "CK_CrmEquipment_ServiceIntervalMonths",
                schema: "crm",
                table: "Equipment");

            migrationBuilder.DropColumn(
                name: "ServiceIntervalMonths",
                schema: "crm",
                table: "Equipment");

            migrationBuilder.DropSequence(
                name: "ServiceTicketNumbers",
                schema: "crm");
        }
    }
}
