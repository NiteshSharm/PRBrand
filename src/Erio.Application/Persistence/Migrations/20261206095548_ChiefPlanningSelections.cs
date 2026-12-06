using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefPlanningSelections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChiefCalendarChecks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    BusyJson = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    CheckedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    GrantConnectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefCalendarChecks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefCalendarChecks_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefPlanningPassages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    StartOffset = table.Column<int>(type: "int", nullable: false),
                    Length = table.Column<int>(type: "int", nullable: false),
                    SourceSha256 = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    SelectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevocationKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RevocationExpectedVersion = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefPlanningPassages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefPlanningPassages_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefPlanningPassages_ChiefSources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "ChiefSources",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefAvailabilitySelections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    StartUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CalendarCheckId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CheckedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SelectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevocationKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RevocationExpectedVersion = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefAvailabilitySelections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefAvailabilitySelections_ChiefCalendarChecks_CalendarCheckId",
                        column: x => x.CalendarCheckId,
                        principalTable: "ChiefCalendarChecks",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefAvailabilitySelections_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefProjectPlanningLineages",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanningPassageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefProjectPlanningLineages", x => new { x.WorkspaceId, x.ProjectId, x.PlanningPassageId });
                    table.ForeignKey(
                        name: "FK_ChiefProjectPlanningLineages_ChiefPlanningPassages_PlanningPassageId",
                        column: x => x.PlanningPassageId,
                        principalTable: "ChiefPlanningPassages",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefProjectPlanningLineages_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefAvailabilitySelections_CalendarCheckId",
                table: "ChiefAvailabilitySelections",
                column: "CalendarCheckId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefAvailabilitySelections_ConversationId_RevokedAt",
                table: "ChiefAvailabilitySelections",
                columns: new[] { "ConversationId", "RevokedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefAvailabilitySelections_OwnerAccountId_IdempotencyKey",
                table: "ChiefAvailabilitySelections",
                columns: new[] { "OwnerAccountId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefCalendarChecks_ConversationId",
                table: "ChiefCalendarChecks",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefCalendarChecks_OwnerAccountId_ConversationId_ExpiresAt",
                table: "ChiefCalendarChecks",
                columns: new[] { "OwnerAccountId", "ConversationId", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefPlanningPassages_ConversationId_RevokedAt",
                table: "ChiefPlanningPassages",
                columns: new[] { "ConversationId", "RevokedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefPlanningPassages_OwnerAccountId_IdempotencyKey",
                table: "ChiefPlanningPassages",
                columns: new[] { "OwnerAccountId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefPlanningPassages_SourceId_RevokedAt",
                table: "ChiefPlanningPassages",
                columns: new[] { "SourceId", "RevokedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjectPlanningLineages_PlanningPassageId",
                table: "ChiefProjectPlanningLineages",
                column: "PlanningPassageId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjectPlanningLineages_SourceId",
                table: "ChiefProjectPlanningLineages",
                column: "SourceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefAvailabilitySelections");

            migrationBuilder.DropTable(
                name: "ChiefProjectPlanningLineages");

            migrationBuilder.DropTable(
                name: "ChiefCalendarChecks");

            migrationBuilder.DropTable(
                name: "ChiefPlanningPassages");
        }
    }
}
