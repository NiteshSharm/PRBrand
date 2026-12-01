using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CaptureAndDurableJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BackgroundJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResourceVersion = table.Column<int>(type: "int", nullable: false),
                    InputPayload = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    MaxAttempts = table.Column<int>(type: "int", nullable: false),
                    Recoverable = table.Column<bool>(type: "bit", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ErrorCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Provider = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PromptVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LeaseToken = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeaseEpoch = table.Column<long>(type: "bigint", nullable: false),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DispatchedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PurgedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResultVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    NotificationPending = table.Column<bool>(type: "bit", nullable: false),
                    NotificationAttempts = table.Column<int>(type: "int", nullable: false),
                    NotificationErrorCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NotificationNextAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BackgroundJobs", x => x.Id);
                    table.UniqueConstraint("AK_BackgroundJobs_WorkspaceId_ExecutiveId_Id", x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
                    table.CheckConstraint("CK_BackgroundJob_Attempts", "[Attempts] BETWEEN 0 AND [MaxAttempts] AND [MaxAttempts] BETWEEN 1 AND 3");
                    table.CheckConstraint("CK_BackgroundJob_Lease", "([Status] = N'processing' AND [LeaseToken] IS NOT NULL AND [LeaseExpiresAt] IS NOT NULL) OR ([Status] <> N'processing' AND [LeaseToken] IS NULL AND [LeaseExpiresAt] IS NULL)");
                    table.CheckConstraint("CK_BackgroundJob_LeaseEpoch", "[LeaseEpoch] >= 0");
                    table.CheckConstraint("CK_BackgroundJob_Purge", "[PurgedAt] IS NULL OR [InputPayload] IS NULL");
                    table.CheckConstraint("CK_BackgroundJob_Status", "[Status] IN (N'queued', N'processing', N'succeeded', N'failed', N'needsReconciliation', N'invalidated', N'cancelled')");
                    table.CheckConstraint("CK_BackgroundJob_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_BackgroundJobs_Accounts_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BackgroundJobs_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Interviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    CurrentQuestionIndex = table.Column<int>(type: "int", nullable: false),
                    QuestionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TurnsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Transcript = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SuggestedInsight = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SuggestedPositioning = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SuggestionJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Provider = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PromptVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AcceptedInsightId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ConsentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Interviews", x => x.Id);
                    table.UniqueConstraint("AK_Interviews_WorkspaceId_ExecutiveId_Id", x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
                    table.CheckConstraint("CK_Interview_Acceptance", "([Status] = N'accepted' AND [AcceptedInsightId] IS NOT NULL) OR [Status] <> N'accepted'");
                    table.CheckConstraint("CK_Interview_Question", "[CurrentQuestionIndex] BETWEEN 0 AND 12");
                    table.CheckConstraint("CK_Interview_Status", "[Status] IN (N'active', N'paused', N'completed', N'accepted', N'deleted')");
                    table.CheckConstraint("CK_Interview_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Interviews_Accounts_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Interviews_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_Interviews_Insights_WorkspaceId_ExecutiveId_AcceptedInsightId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId, x.AcceptedInsightId },
                        principalTable: "Insights",
                        principalColumns: new[] { "WorkspaceId", "ExecutiveId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Recordings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Transcript = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TranscriptReviewed = table.Column<bool>(type: "bit", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ErrorCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AcceptedInsightId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AudioPurgePending = table.Column<bool>(type: "bit", nullable: false),
                    ConsentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recordings", x => x.Id);
                    table.UniqueConstraint("AK_Recordings_WorkspaceId_ExecutiveId_Id", x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
                    table.CheckConstraint("CK_Recording_Size", "[Size] BETWEEN 0 AND 20971520");
                    table.CheckConstraint("CK_Recording_Status", "[Status] IN (N'uploading', N'uploaded', N'queued', N'processing', N'manualTranscriptRequired', N'readyForCorrection', N'corrected', N'accepted', N'failed', N'deleted')");
                    table.CheckConstraint("CK_Recording_Tombstone", "[Status] <> N'deleted' OR ([Transcript] IS NULL AND [FileName] = N'')");
                    table.CheckConstraint("CK_Recording_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Recordings_Accounts_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Recordings_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_Recordings_Insights_WorkspaceId_ExecutiveId_AcceptedInsightId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId, x.AcceptedInsightId },
                        principalTable: "Insights",
                        principalColumns: new[] { "WorkspaceId", "ExecutiveId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "JobCommandReceipts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Operation = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Fingerprint = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobCommandReceipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobCommandReceipts_BackgroundJobs_WorkspaceId_ExecutiveId_JobId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId, x.JobId },
                        principalTable: "BackgroundJobs",
                        principalColumns: new[] { "WorkspaceId", "ExecutiveId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_BackgroundJobs_ActorId",
                table: "BackgroundJobs",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_BackgroundJobs_Status_NextAttemptAt_CreatedAt",
                table: "BackgroundJobs",
                columns: new[] { "Status", "NextAttemptAt", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BackgroundJobs_WorkspaceId_ExecutiveId",
                table: "BackgroundJobs",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_BackgroundJobs_WorkspaceId_ExecutiveId_ResourceId",
                table: "BackgroundJobs",
                columns: new[] { "WorkspaceId", "ExecutiveId", "ResourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Interviews_AcceptedInsightId",
                table: "Interviews",
                column: "AcceptedInsightId",
                unique: true,
                filter: "[AcceptedInsightId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Interviews_ActorId",
                table: "Interviews",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_Interviews_WorkspaceId_ExecutiveId",
                table: "Interviews",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Interviews_WorkspaceId_ExecutiveId_AcceptedInsightId",
                table: "Interviews",
                columns: new[] { "WorkspaceId", "ExecutiveId", "AcceptedInsightId" });

            migrationBuilder.CreateIndex(
                name: "IX_JobCommandReceipts_WorkspaceId_ExecutiveId_JobId",
                table: "JobCommandReceipts",
                columns: new[] { "WorkspaceId", "ExecutiveId", "JobId" });

            migrationBuilder.CreateIndex(
                name: "IX_JobCommandReceipts_WorkspaceId_IdempotencyKey",
                table: "JobCommandReceipts",
                columns: new[] { "WorkspaceId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Recordings_AcceptedInsightId",
                table: "Recordings",
                column: "AcceptedInsightId",
                unique: true,
                filter: "[AcceptedInsightId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Recordings_ActorId",
                table: "Recordings",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_Recordings_WorkspaceId_ExecutiveId",
                table: "Recordings",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Recordings_WorkspaceId_ExecutiveId_AcceptedInsightId",
                table: "Recordings",
                columns: new[] { "WorkspaceId", "ExecutiveId", "AcceptedInsightId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Interviews");

            migrationBuilder.DropTable(
                name: "JobCommandReceipts");

            migrationBuilder.DropTable(
                name: "Recordings");

            migrationBuilder.DropTable(
                name: "BackgroundJobs");
        }
    }
}
