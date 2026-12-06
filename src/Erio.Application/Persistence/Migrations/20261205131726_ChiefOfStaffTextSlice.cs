using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefOfStaffTextSlice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChiefConversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    AiProcessingConsent = table.Column<bool>(type: "bit", nullable: false),
                    Question = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CurrentProposalRevision = table.Column<int>(type: "int", nullable: false),
                    Planner = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    PromptVersion = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefConversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefConversations_Accounts_OwnerAccountId",
                        column: x => x.OwnerAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefAccountAudits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefAccountAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefAccountAudits_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefAccountAudits_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefCommitReceipts",
                columns: table => new
                {
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefCommitReceipts", x => x.ConversationId);
                    table.ForeignKey(
                        name: "FK_ChiefCommitReceipts_Accounts_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefCommitReceipts_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefProjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedByAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefProjects", x => x.Id);
                    table.UniqueConstraint("AK_ChiefProjects_WorkspaceId_Id", x => new { x.WorkspaceId, x.Id });
                    table.ForeignKey(
                        name: "FK_ChiefProjects_Accounts_CreatedByAccountId",
                        column: x => x.CreatedByAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefProjects_ChiefConversations_SourceConversationId",
                        column: x => x.SourceConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefProjects_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefProposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    Json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefProposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefProposals_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefTurns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequestHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefTurns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefTurns_ChiefConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "ChiefConversations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ChiefAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ExpectedOutcome = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    TimeLimitMinutes = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false),
                    Result = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefAssignments_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_ChiefAssignments_Memberships_WorkspaceId_OwnerAccountId",
                        columns: x => new { x.WorkspaceId, x.OwnerAccountId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "WorkspaceId", "AccountId" });
                });

            migrationBuilder.CreateTable(
                name: "ChiefGoals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefGoals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefGoals_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ChiefPlanVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    FirstDayPlan = table.Column<string>(type: "nvarchar(3000)", maxLength: 3000, nullable: false),
                    ContextJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefPlanVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefPlanVersions_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ChiefProjectGrants",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CanRead = table.Column<bool>(type: "bit", nullable: false),
                    CanManage = table.Column<bool>(type: "bit", nullable: false),
                    CanExecute = table.Column<bool>(type: "bit", nullable: false),
                    Revoked = table.Column<bool>(type: "bit", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefProjectGrants", x => new { x.WorkspaceId, x.ProjectId, x.AccountId });
                    table.ForeignKey(
                        name: "FK_ChiefProjectGrants_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_ChiefProjectGrants_Memberships_WorkspaceId_AccountId",
                        columns: x => new { x.WorkspaceId, x.AccountId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "WorkspaceId", "AccountId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefAccountAudits_AccountId_At",
                table: "ChiefAccountAudits",
                columns: new[] { "AccountId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefAccountAudits_ConversationId",
                table: "ChiefAccountAudits",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefAssignments_WorkspaceId_OwnerAccountId",
                table: "ChiefAssignments",
                columns: new[] { "WorkspaceId", "OwnerAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefAssignments_WorkspaceId_ProjectId",
                table: "ChiefAssignments",
                columns: new[] { "WorkspaceId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefCommitReceipts_ActorId_IdempotencyKey",
                table: "ChiefCommitReceipts",
                columns: new[] { "ActorId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefConversations_OwnerAccountId_UpdatedAt",
                table: "ChiefConversations",
                columns: new[] { "OwnerAccountId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefGoals_WorkspaceId_ProjectId",
                table: "ChiefGoals",
                columns: new[] { "WorkspaceId", "ProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefPlanVersions_WorkspaceId_ProjectId_Number",
                table: "ChiefPlanVersions",
                columns: new[] { "WorkspaceId", "ProjectId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjectGrants_WorkspaceId_AccountId",
                table: "ChiefProjectGrants",
                columns: new[] { "WorkspaceId", "AccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjects_CreatedByAccountId",
                table: "ChiefProjects",
                column: "CreatedByAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjects_SourceConversationId",
                table: "ChiefProjects",
                column: "SourceConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProposals_ConversationId_Revision",
                table: "ChiefProposals",
                columns: new[] { "ConversationId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefTurns_ConversationId_IdempotencyKey",
                table: "ChiefTurns",
                columns: new[] { "ConversationId", "IdempotencyKey" },
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefTurns_ConversationId_Number",
                table: "ChiefTurns",
                columns: new[] { "ConversationId", "Number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefAccountAudits");

            migrationBuilder.DropTable(
                name: "ChiefAssignments");

            migrationBuilder.DropTable(
                name: "ChiefCommitReceipts");

            migrationBuilder.DropTable(
                name: "ChiefGoals");

            migrationBuilder.DropTable(
                name: "ChiefPlanVersions");

            migrationBuilder.DropTable(
                name: "ChiefProjectGrants");

            migrationBuilder.DropTable(
                name: "ChiefProposals");

            migrationBuilder.DropTable(
                name: "ChiefTurns");

            migrationBuilder.DropTable(
                name: "ChiefProjects");

            migrationBuilder.DropTable(
                name: "ChiefConversations");
        }
    }
}
