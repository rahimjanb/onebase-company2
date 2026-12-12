using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_FinancePlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "finance");

            migrationBuilder.CreateTable(
                name: "BudgetLines",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    Article = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceBudgetLines", x => x.Id);
                    table.CheckConstraint("CK_FinanceBudgetLines_Month", "\"Month\" BETWEEN 1 AND 12");
                });

            migrationBuilder.CreateTable(
                name: "CashExpenses",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DirectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    PaidBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceCashExpenses", x => x.Id);
                    table.CheckConstraint("CK_FinanceCashExpenses_Amount", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_FinanceCashExpenses_Dictionary_DirectionId",
                        column: x => x.DirectionId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinanceCashExpenses_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "GroupDirections",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupSourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DirectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceGroupDirections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinanceGroupDirections_Dictionary_DirectionId",
                        column: x => x.DirectionId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Loans",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Lender = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ContractNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Principal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RatePercent = table.Column<decimal>(type: "numeric(7,3)", precision: 7, scale: 3, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceLoans", x => x.Id);
                    table.CheckConstraint("CK_FinanceLoans_Dates", "\"EndDate\" > \"StartDate\"");
                    table.CheckConstraint("CK_FinanceLoans_Principal", "\"Principal\" > 0");
                    table.CheckConstraint("CK_FinanceLoans_RatePercent", "\"RatePercent\" BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "FK_FinanceLoans_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PlannedPayments",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Flow = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Counterparty = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    DocumentNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: true),
                    SeriesId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinancePlannedPayments", x => x.Id);
                    table.CheckConstraint("CK_FinancePlannedPayments_Amount", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_FinancePlannedPayments_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Rates",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceRates", x => x.Id);
                    table.CheckConstraint("CK_FinanceRates_Rate", "\"Rate\" > 0");
                    table.ForeignKey(
                        name: "FK_FinanceRates_Users_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LoanPayments",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LoanId = table.Column<Guid>(type: "uuid", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Principal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Interest = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceLoanPayments", x => x.Id);
                    table.CheckConstraint("CK_FinanceLoanPayments_Amounts", "\"Principal\" >= 0 AND \"Interest\" >= 0");
                    table.ForeignKey(
                        name: "FK_FinanceLoanPayments_Loans_LoanId",
                        column: x => x.LoanId,
                        principalSchema: "finance",
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UX_FinanceBudgetLines_Year_Article_Month",
                schema: "finance",
                table: "BudgetLines",
                columns: new[] { "Year", "Article", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashExpenses_CreatedById",
                schema: "finance",
                table: "CashExpenses",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashExpenses_Date",
                schema: "finance",
                table: "CashExpenses",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceCashExpenses_DirectionId",
                schema: "finance",
                table: "CashExpenses",
                column: "DirectionId");

            migrationBuilder.CreateIndex(
                name: "IX_FinanceGroupDirections_DirectionId",
                schema: "finance",
                table: "GroupDirections",
                column: "DirectionId");

            migrationBuilder.CreateIndex(
                name: "UX_FinanceGroupDirections_GroupSourceId",
                schema: "finance",
                table: "GroupDirections",
                column: "GroupSourceId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinanceLoanPayments_LoanId_DueDate",
                schema: "finance",
                table: "LoanPayments",
                columns: new[] { "LoanId", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceLoanPayments_PaidOn_DueDate",
                schema: "finance",
                table: "LoanPayments",
                columns: new[] { "PaidOn", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_FinanceLoans_EndDate",
                schema: "finance",
                table: "Loans",
                column: "EndDate");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_CreatedById",
                schema: "finance",
                table: "Loans",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_FinancePlannedPayments_PaidOn_Date",
                schema: "finance",
                table: "PlannedPayments",
                columns: new[] { "PaidOn", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancePlannedPayments_SeriesId",
                schema: "finance",
                table: "PlannedPayments",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_PlannedPayments_CreatedById",
                schema: "finance",
                table: "PlannedPayments",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_Rates_UpdatedById",
                schema: "finance",
                table: "Rates",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "UX_FinanceRates_Currency",
                schema: "finance",
                table: "Rates",
                column: "Currency",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BudgetLines",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "CashExpenses",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "GroupDirections",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "LoanPayments",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PlannedPayments",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "Rates",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "Loans",
                schema: "finance");
        }
    }
}
