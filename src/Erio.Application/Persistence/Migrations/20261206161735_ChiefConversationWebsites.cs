using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefConversationWebsites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "ProviderResourceId",
                table: "ChiefSources",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "ChiefConversationWebsites",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Url = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    WarningsJson = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    ErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewAccepted = table.Column<bool>(type: "bit", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefConversationWebsites", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefConversationWebsites_Accounts_OwnerAccountId",
                        column: x => x.OwnerAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefConversationWebsites_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefConversationWebsites_ChiefSources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "ChiefSources",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefConversationWebsites_ConversationId_RequestedAt",
                table: "ChiefConversationWebsites",
                columns: new[] { "ConversationId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefConversationWebsites_OwnerAccountId_IdempotencyKey",
                table: "ChiefConversationWebsites",
                columns: new[] { "OwnerAccountId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefConversationWebsites_SourceId",
                table: "ChiefConversationWebsites",
                column: "SourceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefConversationWebsites");

            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [ChiefSources] WHERE LEN([ProviderResourceId]) > 200) BEGIN THROW 51000, 'Cannot narrow ChiefSources.ProviderResourceId without truncating website URLs.', 1; END");
            migrationBuilder.AlterColumn<string>(
                name: "ProviderResourceId",
                table: "ChiefSources",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(2000)",
                oldMaxLength: 2000,
                oldNullable: true);
        }
    }
}
