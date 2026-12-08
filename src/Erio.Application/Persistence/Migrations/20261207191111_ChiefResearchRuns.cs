using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefResearchRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChiefResearchRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedByAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Question = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    TimeLimitMinutes = table.Column<int>(type: "int", nullable: false),
                    DeadlineAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    RetryKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RetryExpectedVersion = table.Column<int>(type: "int", nullable: true),
                    ReviewStatus = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    ReviewKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewExpectedVersion = table.Column<int>(type: "int", nullable: true),
                    ReviewAccepted = table.Column<bool>(type: "bit", nullable: true),
                    ReviewedByAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefResearchRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefResearchRuns_Accounts_RequestedByAccountId",
                        column: x => x.RequestedByAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefResearchRuns_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ChiefResearchRunSources",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WebsiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WebsiteVersion = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Claim = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    SupportingText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ErrorCode = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefResearchRunSources", x => new { x.RunId, x.WebsiteId });
                    table.ForeignKey(
                        name: "FK_ChiefResearchRunSources_ChiefProjectWebsites_WebsiteId",
                        column: x => x.WebsiteId,
                        principalTable: "ChiefProjectWebsites",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefResearchRunSources_ChiefResearchRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "ChiefResearchRuns",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefResearchRuns_RequestedByAccountId_IdempotencyKey",
                table: "ChiefResearchRuns",
                columns: new[] { "RequestedByAccountId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefResearchRuns_Status_RequestedAt",
                table: "ChiefResearchRuns",
                columns: new[] { "Status", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefResearchRuns_WorkspaceId_ProjectId",
                table: "ChiefResearchRuns",
                columns: new[] { "WorkspaceId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefResearchRunSources_WebsiteId",
                table: "ChiefResearchRunSources",
                column: "WebsiteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefResearchRunSources");

            migrationBuilder.DropTable(
                name: "ChiefResearchRuns");
        }
    }
}
