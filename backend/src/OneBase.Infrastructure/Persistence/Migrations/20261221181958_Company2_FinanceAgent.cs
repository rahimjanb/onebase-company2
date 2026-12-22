using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OneBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Company2_FinanceAgent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "finagent");

            migrationBuilder.CreateSequence(
                name: "DocumentNumbers",
                schema: "finagent");

            migrationBuilder.CreateTable(
                name: "Bots",
                schema: "finagent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenProtected = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    TokenHint = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    BotId = table.Column<long>(type: "bigint", nullable: true),
                    Username = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CanReadAllGroupMessages = table.Column<bool>(type: "boolean", nullable: false),
                    Mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    WebhookUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    WebhookSecretHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    PollingOffset = table.Column<long>(type: "bigint", nullable: true),
                    MaxFileMb = table.Column<int>(type: "integer", nullable: false),
                    AllowedKinds = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    LastUpdateAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    LastErrorAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinAgentBots", x => x.Id);
                    table.CheckConstraint("CK_FinAgentBots_MaxFileMb", "\"MaxFileMb\" BETWEEN 1 AND 20");
                    table.ForeignKey(
                        name: "FK_FinAgentBots_Users_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LegalEntities",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Inn = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    OneCOrganizationId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceLegalEntities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Updates",
                schema: "finagent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UpdateId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ChatId = table.Column<long>(type: "bigint", nullable: true),
                    FromId = table.Column<long>(type: "bigint", nullable: true),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinAgentUpdates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Users",
                schema: "finagent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TelegramUserId = table.Column<long>(type: "bigint", nullable: false),
                    Username = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PrivateChatId = table.Column<long>(type: "bigint", nullable: true),
                    LinkedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinAgentUsers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinAgentUsers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Groups",
                schema: "finagent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChatId = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ChatType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: true),
                    BotIsAdmin = table.Column<bool>(type: "boolean", nullable: false),
                    AutoAnalyze = table.Column<bool>(type: "boolean", nullable: false),
                    RequireApproval = table.Column<bool>(type: "boolean", nullable: false),
                    OnlyListedUsers = table.Column<bool>(type: "boolean", nullable: false),
                    AllowedKinds = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AddedByTelegramUserId = table.Column<long>(type: "bigint", nullable: true),
                    LastMessageAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinAgentGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinAgentGroups_LegalEntities_LegalEntityId",
                        column: x => x.LegalEntityId,
                        principalSchema: "finance",
                        principalTable: "LegalEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinAgentGroups_Users_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LegalEntityAccess",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinanceLegalEntityAccess", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinanceLegalEntityAccess_LegalEntities_LegalEntityId",
                        column: x => x.LegalEntityId,
                        principalSchema: "finance",
                        principalTable: "LegalEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FinanceLegalEntityAccess_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Documents",
                schema: "finagent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "nextval('finagent.\"DocumentNumbers\"')"),
                    LegalEntityId = table.Column<Guid>(type: "uuid", nullable: true),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: true),
                    ChatId = table.Column<long>(type: "bigint", nullable: false),
                    MessageId = table.Column<long>(type: "bigint", nullable: false),
                    TelegramUserId = table.Column<long>(type: "bigint", nullable: false),
                    SenderId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FileUniqueId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    StorageKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Caption = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    StatusText = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DuplicateOfId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReplyMessageId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinAgentDocuments", x => x.Id);
                    table.CheckConstraint("CK_FinAgentDocuments_SizeBytes", "\"SizeBytes\" >= 0");
                    table.ForeignKey(
                        name: "FK_FinAgentDocuments_Documents_DuplicateOfId",
                        column: x => x.DuplicateOfId,
                        principalSchema: "finagent",
                        principalTable: "Documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinAgentDocuments_Groups_GroupId",
                        column: x => x.GroupId,
                        principalSchema: "finagent",
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FinAgentDocuments_LegalEntities_LegalEntityId",
                        column: x => x.LegalEntityId,
                        principalSchema: "finance",
                        principalTable: "LegalEntities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FinAgentDocuments_Users_SenderId",
                        column: x => x.SenderId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "GroupUsers",
                schema: "finagent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CanSubmit = table.Column<bool>(type: "boolean", nullable: false),
                    CanApprove = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinAgentGroupUsers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinAgentGroupUsers_Groups_GroupId",
                        column: x => x.GroupId,
                        principalSchema: "finagent",
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FinAgentGroupUsers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bots_UpdatedById",
                schema: "finagent",
                table: "Bots",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "IX_Documents_DuplicateOfId",
                schema: "finagent",
                table: "Documents",
                column: "DuplicateOfId");

            migrationBuilder.CreateIndex(
                name: "IX_Documents_GroupId",
                schema: "finagent",
                table: "Documents",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentDocuments_FileUniqueId",
                schema: "finagent",
                table: "Documents",
                column: "FileUniqueId");

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentDocuments_LegalEntityId_CreatedAt",
                schema: "finagent",
                table: "Documents",
                columns: new[] { "LegalEntityId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentDocuments_SenderId_CreatedAt",
                schema: "finagent",
                table: "Documents",
                columns: new[] { "SenderId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentDocuments_Sha256",
                schema: "finagent",
                table: "Documents",
                column: "Sha256");

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentDocuments_Status",
                schema: "finagent",
                table: "Documents",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_FinAgentDocuments_ChatId_MessageId",
                schema: "finagent",
                table: "Documents",
                columns: new[] { "ChatId", "MessageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_FinAgentDocuments_Number",
                schema: "finagent",
                table: "Documents",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentGroups_LegalEntityId",
                schema: "finagent",
                table: "Groups",
                column: "LegalEntityId");

            migrationBuilder.CreateIndex(
                name: "IX_Groups_UpdatedById",
                schema: "finagent",
                table: "Groups",
                column: "UpdatedById");

            migrationBuilder.CreateIndex(
                name: "UX_FinAgentGroups_ChatId",
                schema: "finagent",
                table: "Groups",
                column: "ChatId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentGroupUsers_UserId",
                schema: "finagent",
                table: "GroupUsers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_FinAgentGroupUsers_GroupId_UserId",
                schema: "finagent",
                table: "GroupUsers",
                columns: new[] { "GroupId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_FinanceLegalEntities_Inn",
                schema: "finance",
                table: "LegalEntities",
                column: "Inn",
                unique: true,
                filter: "\"Inn\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_FinanceLegalEntities_Name",
                schema: "finance",
                table: "LegalEntities",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinanceLegalEntityAccess_UserId",
                schema: "finance",
                table: "LegalEntityAccess",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_FinanceLegalEntityAccess_LegalEntityId_UserId",
                schema: "finance",
                table: "LegalEntityAccess",
                columns: new[] { "LegalEntityId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentUpdates_Status_CreatedAt",
                schema: "finagent",
                table: "Updates",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_FinAgentUpdates_UpdateId",
                schema: "finagent",
                table: "Updates",
                column: "UpdateId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinAgentUsers_UserId",
                schema: "finagent",
                table: "Users",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_FinAgentUsers_TelegramUserId",
                schema: "finagent",
                table: "Users",
                column: "TelegramUserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Bots",
                schema: "finagent");

            migrationBuilder.DropTable(
                name: "Documents",
                schema: "finagent");

            migrationBuilder.DropTable(
                name: "GroupUsers",
                schema: "finagent");

            migrationBuilder.DropTable(
                name: "LegalEntityAccess",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "Updates",
                schema: "finagent");

            migrationBuilder.DropTable(
                name: "Users",
                schema: "finagent");

            migrationBuilder.DropTable(
                name: "Groups",
                schema: "finagent");

            migrationBuilder.DropTable(
                name: "LegalEntities",
                schema: "finance");

            migrationBuilder.DropSequence(
                name: "DocumentNumbers",
                schema: "finagent");
        }
    }
}
