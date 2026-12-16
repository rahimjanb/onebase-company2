using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_SheetImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CatalogModels",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ManufacturerId = table.Column<Guid>(type: "uuid", nullable: true),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Product = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PurchasePrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ClientPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    Comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmCatalogModels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmCatalogModels_Dictionary_ManufacturerId",
                        column: x => x.ManufacturerId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CatalogParts",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ManufacturerId = table.Column<Guid>(type: "uuid", nullable: true),
                    Article = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ArticleKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    NameRu = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PartType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmCatalogParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmCatalogParts_Dictionary_ManufacturerId",
                        column: x => x.ManufacturerId,
                        principalSchema: "crm",
                        principalTable: "Dictionary",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SheetImportRuns",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    FileName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    FileHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Totals = table.Column<string>(type: "jsonb", nullable: false),
                    Report = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmSheetImportRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmSheetImportRuns_Users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CatalogUsages",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ModelId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartId = table.Column<Guid>(type: "uuid", nullable: false),
                    Node = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Position = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Seq = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    NameRu = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PartType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Source = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmCatalogUsages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmCatalogUsages_Models_ModelId",
                        column: x => x.ModelId,
                        principalSchema: "crm",
                        principalTable: "CatalogModels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmCatalogUsages_Parts_PartId",
                        column: x => x.PartId,
                        principalSchema: "crm",
                        principalTable: "CatalogParts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SheetImportLinks",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Sheet = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Key = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    Row = table.Column<int>(type: "integer", nullable: false),
                    Entity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    Hash = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmSheetImportLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmSheetImportLinks_Runs_RunId",
                        column: x => x.RunId,
                        principalSchema: "crm",
                        principalTable: "SheetImportRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_CrmCatalogModels_Manufacturer_Model",
                schema: "crm",
                table: "CatalogModels",
                columns: new[] { "ManufacturerId", "Model" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_CrmCatalogParts_ArticleKey",
                schema: "crm",
                table: "CatalogParts",
                column: "ArticleKey");

            migrationBuilder.CreateIndex(
                name: "UX_CrmCatalogParts_Manufacturer_ArticleKey",
                schema: "crm",
                table: "CatalogParts",
                columns: new[] { "ManufacturerId", "ArticleKey" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_CrmCatalogUsages_PartId",
                schema: "crm",
                table: "CatalogUsages",
                column: "PartId");

            migrationBuilder.CreateIndex(
                name: "UX_CrmCatalogUsages_Model_Node_Position_Part_Seq",
                schema: "crm",
                table: "CatalogUsages",
                columns: new[] { "ModelId", "Node", "Position", "PartId", "Seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmSheetImportLinks_Entity_EntityId",
                schema: "crm",
                table: "SheetImportLinks",
                columns: new[] { "Entity", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_SheetImportLinks_RunId",
                schema: "crm",
                table: "SheetImportLinks",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "UX_CrmSheetImportLinks_Kind_Sheet_Key",
                schema: "crm",
                table: "SheetImportLinks",
                columns: new[] { "Kind", "Sheet", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmSheetImportRuns_CreatedAt",
                schema: "crm",
                table: "SheetImportRuns",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_SheetImportRuns_ActorId",
                schema: "crm",
                table: "SheetImportRuns",
                column: "ActorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CatalogUsages",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "SheetImportLinks",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "CatalogModels",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "CatalogParts",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "SheetImportRuns",
                schema: "crm");
        }
    }
}
