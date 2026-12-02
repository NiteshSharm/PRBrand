using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialEditorialSlice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    OidcIssuer = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    OidcSubject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Active = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Accounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Organizations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Organizations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workspaces",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspaces", x => x.Id);
                    table.CheckConstraint("CK_Workspace_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Workspaces_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AuditEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ResourceType = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuditEvents_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Executives",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Audience = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Positioning = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SensitiveTopics = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Examples = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Executives", x => x.Id);
                    table.UniqueConstraint("AK_Executives_WorkspaceId_Id", x => new { x.WorkspaceId, x.Id });
                    table.CheckConstraint("CK_Executive_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Executives_Accounts_OwnerAccountId",
                        column: x => x.OwnerAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Executives_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Memberships",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    Admin = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memberships", x => new { x.WorkspaceId, x.AccountId });
                    table.CheckConstraint("CK_Membership_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Memberships_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Memberships_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Drafts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Format = table.Column<int>(type: "int", nullable: false),
                    Audience = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Tone = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Angle = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CurrentVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrentVersionNumber = table.Column<int>(type: "int", nullable: false),
                    CurrentApprovalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HadExternalTransfer = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Drafts", x => x.Id);
                    table.UniqueConstraint("AK_Drafts_WorkspaceId_Id", x => new { x.WorkspaceId, x.Id });
                    table.CheckConstraint("CK_Draft_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Drafts_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Insights",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Speaker = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Context = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Insights", x => x.Id);
                    table.UniqueConstraint("AK_Insights_WorkspaceId_ExecutiveId_Id", x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
                    table.CheckConstraint("CK_Insight_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Insights_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Signals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceUrl = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Publisher = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SupportingPassage = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Signals", x => x.Id);
                    table.CheckConstraint("CK_Signal_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Signals_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ExecutiveGrants",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Executive = table.Column<bool>(type: "bit", nullable: false),
                    Editor = table.Column<bool>(type: "bit", nullable: false),
                    Approver = table.Column<bool>(type: "bit", nullable: false),
                    InternalReference = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExecutiveGrants", x => new { x.WorkspaceId, x.ExecutiveId, x.AccountId });
                    table.CheckConstraint("CK_ExecutiveGrant_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_ExecutiveGrants_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_ExecutiveGrants_Memberships_WorkspaceId_AccountId",
                        columns: x => new { x.WorkspaceId, x.AccountId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "WorkspaceId", "AccountId" });
                });

            migrationBuilder.CreateTable(
                name: "DraftVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ClaimsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RevisionInstruction = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    PromptVersion = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DraftVersions", x => x.Id);
                    table.UniqueConstraint("AK_DraftVersions_WorkspaceId_DraftId_Id", x => new { x.WorkspaceId, x.DraftId, x.Id });
                    table.CheckConstraint("CK_DraftVersion_Number", "[Number] > 0");
                    table.ForeignKey(
                        name: "FK_DraftVersions_Drafts_WorkspaceId_DraftId",
                        columns: x => new { x.WorkspaceId, x.DraftId },
                        principalTable: "Drafts",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Excerpts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InsightId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InsightVersion = table.Column<int>(type: "int", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Speaker = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PublicContext = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Cleared = table.Column<bool>(type: "bit", nullable: false),
                    Superseded = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Excerpts", x => x.Id);
                    table.UniqueConstraint("AK_Excerpts_WorkspaceId_Id", x => new { x.WorkspaceId, x.Id });
                    table.CheckConstraint("CK_Excerpt_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Excerpts_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_Excerpts_Insights_WorkspaceId_ExecutiveId_InsightId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId, x.InsightId },
                        principalTable: "Insights",
                        principalColumns: new[] { "WorkspaceId", "ExecutiveId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Approvals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApproverId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApproverName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Approvals", x => x.Id);
                    table.UniqueConstraint("AK_Approvals_WorkspaceId_DraftId_VersionId_Id", x => new { x.WorkspaceId, x.DraftId, x.VersionId, x.Id });
                    table.ForeignKey(
                        name: "FK_Approvals_Accounts_ApproverId",
                        column: x => x.ApproverId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Approvals_DraftVersions_WorkspaceId_DraftId_VersionId",
                        columns: x => new { x.WorkspaceId, x.DraftId, x.VersionId },
                        principalTable: "DraftVersions",
                        principalColumns: new[] { "WorkspaceId", "DraftId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "DraftEvidence",
                columns: table => new
                {
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    SourceVersion = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DraftEvidence", x => new { x.VersionId, x.SourceId });
                    table.ForeignKey(
                        name: "FK_DraftEvidence_DraftVersions_WorkspaceId_DraftId_VersionId",
                        columns: x => new { x.WorkspaceId, x.DraftId, x.VersionId },
                        principalTable: "DraftVersions",
                        principalColumns: new[] { "WorkspaceId", "DraftId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ClearanceEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExcerptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClearanceEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClearanceEvents_Excerpts_WorkspaceId_ExcerptId",
                        columns: x => new { x.WorkspaceId, x.ExcerptId },
                        principalTable: "Excerpts",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ExportReceipts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestFingerprint = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    BodyHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ExportedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExportReceipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExportReceipts_Approvals_WorkspaceId_DraftId_VersionId_ApprovalId",
                        columns: x => new { x.WorkspaceId, x.DraftId, x.VersionId, x.ApprovalId },
                        principalTable: "Approvals",
                        principalColumns: new[] { "WorkspaceId", "DraftId", "VersionId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_OidcIssuer_OidcSubject",
                table: "Accounts",
                columns: new[] { "OidcIssuer", "OidcSubject" },
                unique: true,
                filter: "[OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_ApproverId",
                table: "Approvals",
                column: "ApproverId");

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_DraftId_VersionId",
                table: "Approvals",
                columns: new[] { "DraftId", "VersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_WorkspaceId_At",
                table: "AuditEvents",
                columns: new[] { "WorkspaceId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_ClearanceEvents_WorkspaceId_ExcerptId",
                table: "ClearanceEvents",
                columns: new[] { "WorkspaceId", "ExcerptId" });

            migrationBuilder.CreateIndex(
                name: "IX_DraftEvidence_WorkspaceId_DraftId_VersionId",
                table: "DraftEvidence",
                columns: new[] { "WorkspaceId", "DraftId", "VersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_DraftEvidence_WorkspaceId_ExecutiveId_SourceId",
                table: "DraftEvidence",
                columns: new[] { "WorkspaceId", "ExecutiveId", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Drafts_WorkspaceId_ExecutiveId",
                table: "Drafts",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_DraftVersions_DraftId_Number",
                table: "DraftVersions",
                columns: new[] { "DraftId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Excerpts_WorkspaceId_ExecutiveId",
                table: "Excerpts",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Excerpts_WorkspaceId_ExecutiveId_InsightId",
                table: "Excerpts",
                columns: new[] { "WorkspaceId", "ExecutiveId", "InsightId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExecutiveGrants_WorkspaceId_AccountId",
                table: "ExecutiveGrants",
                columns: new[] { "WorkspaceId", "AccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_Executives_OwnerAccountId",
                table: "Executives",
                column: "OwnerAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ExportReceipts_WorkspaceId_DraftId_VersionId_ApprovalId",
                table: "ExportReceipts",
                columns: new[] { "WorkspaceId", "DraftId", "VersionId", "ApprovalId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExportReceipts_WorkspaceId_IdempotencyKey",
                table: "ExportReceipts",
                columns: new[] { "WorkspaceId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Insights_WorkspaceId_ExecutiveId",
                table: "Insights",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_AccountId",
                table: "Memberships",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Signals_WorkspaceId_ExecutiveId",
                table: "Signals",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_OrganizationId",
                table: "Workspaces",
                column: "OrganizationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditEvents");

            migrationBuilder.DropTable(
                name: "ClearanceEvents");

            migrationBuilder.DropTable(
                name: "DraftEvidence");

            migrationBuilder.DropTable(
                name: "ExecutiveGrants");

            migrationBuilder.DropTable(
                name: "ExportReceipts");

            migrationBuilder.DropTable(
                name: "Signals");

            migrationBuilder.DropTable(
                name: "Excerpts");

            migrationBuilder.DropTable(
                name: "Memberships");

            migrationBuilder.DropTable(
                name: "Approvals");

            migrationBuilder.DropTable(
                name: "Insights");

            migrationBuilder.DropTable(
                name: "DraftVersions");

            migrationBuilder.DropTable(
                name: "Drafts");

            migrationBuilder.DropTable(
                name: "Executives");

            migrationBuilder.DropTable(
                name: "Accounts");

            migrationBuilder.DropTable(
                name: "Workspaces");

            migrationBuilder.DropTable(
                name: "Organizations");
        }
    }
}
