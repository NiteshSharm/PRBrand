using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefProjectSourcePassages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChiefProjectSourcePassages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedByAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    StartOffset = table.Column<int>(type: "int", nullable: false),
                    Length = table.Column<int>(type: "int", nullable: false),
                    SourceSha256 = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefProjectSourcePassages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefProjectSourcePassages_Accounts_CreatedByAccountId",
                        column: x => x.CreatedByAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefProjectSourcePassages_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefProjectSourcePassages_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_ChiefProjectSourcePassages_ChiefSources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "ChiefSources",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjectSourcePassages_ConversationId",
                table: "ChiefProjectSourcePassages",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjectSourcePassages_CreatedByAccountId_IdempotencyKey",
                table: "ChiefProjectSourcePassages",
                columns: new[] { "CreatedByAccountId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjectSourcePassages_SourceId_DeletedAt",
                table: "ChiefProjectSourcePassages",
                columns: new[] { "SourceId", "DeletedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjectSourcePassages_WorkspaceId_ProjectId_DeletedAt",
                table: "ChiefProjectSourcePassages",
                columns: new[] { "WorkspaceId", "ProjectId", "DeletedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefProjectSourcePassages");
        }
    }
}
