using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefWebsiteWatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChiefWebsiteWatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WebsiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WebsiteVersion = table.Column<int>(type: "int", nullable: false),
                    CreatedByAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    FrequencyMinutes = table.Column<int>(type: "int", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    NextCheckAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastCheckAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefWebsiteWatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefWebsiteWatches_Accounts_CreatedByAccountId",
                        column: x => x.CreatedByAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefWebsiteWatches_ChiefProjectWebsites_WebsiteId",
                        column: x => x.WebsiteId,
                        principalTable: "ChiefProjectWebsites",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefWebsiteWatches_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ChiefWebsiteWatchChecks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WebsiteVersion = table.Column<int>(type: "int", nullable: false),
                    SlotAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    FetchToken = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeaseUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Url = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Publisher = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    WarningsJson = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ContentDigest = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReviewKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewExpectedVersion = table.Column<int>(type: "int", nullable: true),
                    ReviewExpectedWebsiteVersion = table.Column<int>(type: "int", nullable: true),
                    ReviewAccepted = table.Column<bool>(type: "bit", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefWebsiteWatchChecks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefWebsiteWatchChecks_ChiefWebsiteWatches_WatchId",
                        column: x => x.WatchId,
                        principalTable: "ChiefWebsiteWatches",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefWebsiteWatchChecks_Status_LeaseUntil",
                table: "ChiefWebsiteWatchChecks",
                columns: new[] { "Status", "LeaseUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefWebsiteWatchChecks_WatchId_SlotAt",
                table: "ChiefWebsiteWatchChecks",
                columns: new[] { "WatchId", "SlotAt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefWebsiteWatches_CreatedByAccountId_IdempotencyKey",
                table: "ChiefWebsiteWatches",
                columns: new[] { "CreatedByAccountId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefWebsiteWatches_Status_NextCheckAt",
                table: "ChiefWebsiteWatches",
                columns: new[] { "Status", "NextCheckAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefWebsiteWatches_WebsiteId",
                table: "ChiefWebsiteWatches",
                column: "WebsiteId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefWebsiteWatches_WorkspaceId_ProjectId_WebsiteId",
                table: "ChiefWebsiteWatches",
                columns: new[] { "WorkspaceId", "ProjectId", "WebsiteId" },
                unique: true,
                filter: "[Status] <> 'stopped' AND [Status] <> 'expired'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefWebsiteWatchChecks");

            migrationBuilder.DropTable(
                name: "ChiefWebsiteWatches");
        }
    }
}
