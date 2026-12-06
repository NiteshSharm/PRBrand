using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefGoogleDriveConnection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Origin",
                table: "ChiefSources",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "upload");

            migrationBuilder.AddColumn<string>(
                name: "ProviderResourceId",
                table: "ChiefSources",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ChiefGoogleAuthorizations",
                columns: table => new
                {
                    StateHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProtectedCodeVerifier = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefGoogleAuthorizations", x => x.StateHash);
                    table.ForeignKey(
                        name: "FK_ChiefGoogleAuthorizations_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefGoogleAuthorizations_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefGoogleConnections",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProtectedAccessToken = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ProtectedRefreshToken = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    GrantedScopes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    AccessExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ConnectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefGoogleConnections", x => x.AccountId);
                    table.ForeignKey(
                        name: "FK_ChiefGoogleConnections_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefGoogleDriveSelections",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    MediaType = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    CanDownload = table.Column<bool>(type: "bit", nullable: false),
                    SelectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefGoogleDriveSelections", x => new { x.AccountId, x.ConversationId, x.FileId });
                    table.ForeignKey(
                        name: "FK_ChiefGoogleDriveSelections_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefGoogleDriveSelections_ChiefGoogleConnections_AccountId",
                        column: x => x.AccountId,
                        principalTable: "ChiefGoogleConnections",
                        principalColumn: "AccountId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefGoogleAuthorizations_AccountId_ExpiresAt",
                table: "ChiefGoogleAuthorizations",
                columns: new[] { "AccountId", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefGoogleAuthorizations_ConversationId",
                table: "ChiefGoogleAuthorizations",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefGoogleDriveSelections_ConversationId",
                table: "ChiefGoogleDriveSelections",
                column: "ConversationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefGoogleAuthorizations");

            migrationBuilder.DropTable(
                name: "ChiefGoogleDriveSelections");

            migrationBuilder.DropTable(
                name: "ChiefGoogleConnections");

            migrationBuilder.DropColumn(
                name: "Origin",
                table: "ChiefSources");

            migrationBuilder.DropColumn(
                name: "ProviderResourceId",
                table: "ChiefSources");
        }
    }
}
