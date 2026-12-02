using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IntelligenceAndOperations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "PublishedAt",
                table: "Signals",
                type: "datetimeoffset",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset");

            migrationBuilder.AddColumn<string>(
                name: "CanonicalUrlHash",
                table: "Signals",
                type: "nchar(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalUrl",
                table: "Signals",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceId",
                table: "Signals",
                type: "uniqueidentifier",
                nullable: true);

            // Preserve all legacy IDs and evidence lineage, including historical
            // duplicates. Canonical keys are claimed lazily under WorkspaceGate
            // when a legacy URL is encountered; new writes always supply a key.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE [Signals] SET [OriginalUrl]=[SourceUrl] WHERE [OriginalUrl] IS NULL;');
                """);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Signals_WorkspaceId_ExecutiveId_Id",
                table: "Signals",
                columns: new[] { "WorkspaceId", "ExecutiveId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Excerpts_WorkspaceId_ExecutiveId_Id",
                table: "Excerpts",
                columns: new[] { "WorkspaceId", "ExecutiveId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Drafts_WorkspaceId_ExecutiveId_Id",
                table: "Drafts",
                columns: new[] { "WorkspaceId", "ExecutiveId", "Id" });

            migrationBuilder.CreateTable(
                name: "ActiveTimes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActiveTimes", x => x.Id);
                    table.CheckConstraint("CK_ActiveTime_Minutes", "[Minutes] BETWEEN 1 AND 1440");
                    table.CheckConstraint("CK_ActiveTime_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_ActiveTimes_Drafts_WorkspaceId_ExecutiveId_DraftId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId, x.DraftId },
                        principalTable: "Drafts",
                        principalColumns: new[] { "WorkspaceId", "ExecutiveId", "Id" });
                    table.ForeignKey(
                        name: "FK_ActiveTimes_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_ActiveTimes_Memberships_WorkspaceId_ActorId",
                        columns: x => new { x.WorkspaceId, x.ActorId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "WorkspaceId", "AccountId" });
                });

            migrationBuilder.CreateTable(
                name: "Opportunities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SignalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SignalVersion = table.Column<int>(type: "int", nullable: false),
                    ExcerptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExcerptVersion = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Connection = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Stakeholder = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    QuestionsJson = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DeferredUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Opportunities", x => x.Id);
                    table.CheckConstraint("CK_Opportunity_Defer", "([Status] = N'deferred' AND [DeferredUntil] IS NOT NULL) OR ([Status] <> N'deferred' AND [DeferredUntil] IS NULL)");
                    table.CheckConstraint("CK_Opportunity_References", "[SignalVersion] > 0 AND [ExcerptVersion] > 0 AND ISJSON([QuestionsJson]) = 1");
                    table.CheckConstraint("CK_Opportunity_Status", "[Status] IN (N'new',N'accepted',N'dismissed',N'deferred')");
                    table.CheckConstraint("CK_Opportunity_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Opportunities_Excerpts_WorkspaceId_ExecutiveId_ExcerptId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId, x.ExcerptId },
                        principalTable: "Excerpts",
                        principalColumns: new[] { "WorkspaceId", "ExecutiveId", "Id" });
                    table.ForeignKey(
                        name: "FK_Opportunities_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_Opportunities_Signals_WorkspaceId_ExecutiveId_SignalId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId, x.SignalId },
                        principalTable: "Signals",
                        principalColumns: new[] { "WorkspaceId", "ExecutiveId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "PilotMetrics",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Target = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Observed = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PilotMetrics", x => new { x.WorkspaceId, x.ExecutiveId, x.Key });
                    table.CheckConstraint("CK_PilotMetric_Key", "[Key] IN (N'effort',N'participation',N'acceptance',N'evidenceCoverage',N'renewal')");
                    table.CheckConstraint("CK_PilotMetric_Values", "([Target] IS NULL OR [Target] >= 0) AND ([Observed] IS NULL OR [Observed] >= 0)");
                    table.CheckConstraint("CK_PilotMetric_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_PilotMetrics_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_PilotMetrics_Memberships_WorkspaceId_ActorId",
                        columns: x => new { x.WorkspaceId, x.ActorId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "WorkspaceId", "AccountId" });
                });

            migrationBuilder.CreateTable(
                name: "Sources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Url = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: false),
                    UrlHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Quality = table.Column<int>(type: "int", nullable: false),
                    TopicsJson = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: false),
                    FrequencyMinutes = table.Column<int>(type: "int", nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    NextRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastScheduledSlot = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastSuccessAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastErrorCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sources", x => x.Id);
                    table.UniqueConstraint("AK_Sources_WorkspaceId_ExecutiveId_Id", x => new { x.WorkspaceId, x.ExecutiveId, x.Id });
                    table.CheckConstraint("CK_Source_Frequency", "[FrequencyMinutes] BETWEEN 15 AND 10080");
                    table.CheckConstraint("CK_Source_Quality", "[Quality] BETWEEN 1 AND 5");
                    table.CheckConstraint("CK_Source_Schedule", "[Enabled] = 0 OR [NextRunAt] IS NOT NULL");
                    table.CheckConstraint("CK_Source_Topics", "ISJSON([TopicsJson]) = 1");
                    table.CheckConstraint("CK_Source_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Sources_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_Sources_Memberships_WorkspaceId_ActorId",
                        columns: x => new { x.WorkspaceId, x.ActorId },
                        principalTable: "Memberships",
                        principalColumns: new[] { "WorkspaceId", "AccountId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Signals_WorkspaceId_ExecutiveId_CanonicalUrlHash",
                table: "Signals",
                columns: new[] { "WorkspaceId", "ExecutiveId", "CanonicalUrlHash" },
                unique: true,
                filter: "[CanonicalUrlHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Signals_WorkspaceId_ExecutiveId_SourceId",
                table: "Signals",
                columns: new[] { "WorkspaceId", "ExecutiveId", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveTimes_WorkspaceId_ActorId",
                table: "ActiveTimes",
                columns: new[] { "WorkspaceId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveTimes_WorkspaceId_ExecutiveId",
                table: "ActiveTimes",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_ActiveTimes_WorkspaceId_ExecutiveId_DraftId",
                table: "ActiveTimes",
                columns: new[] { "WorkspaceId", "ExecutiveId", "DraftId" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_WorkspaceId_ExecutiveId",
                table: "Opportunities",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_WorkspaceId_ExecutiveId_ExcerptId",
                table: "Opportunities",
                columns: new[] { "WorkspaceId", "ExecutiveId", "ExcerptId" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_WorkspaceId_ExecutiveId_SignalId_ExcerptId",
                table: "Opportunities",
                columns: new[] { "WorkspaceId", "ExecutiveId", "SignalId", "ExcerptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PilotMetrics_WorkspaceId_ActorId",
                table: "PilotMetrics",
                columns: new[] { "WorkspaceId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_PilotMetrics_WorkspaceId_ExecutiveId",
                table: "PilotMetrics",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Sources_Enabled_NextRunAt",
                table: "Sources",
                columns: new[] { "Enabled", "NextRunAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Sources_WorkspaceId_ActorId",
                table: "Sources",
                columns: new[] { "WorkspaceId", "ActorId" });

            migrationBuilder.CreateIndex(
                name: "IX_Sources_WorkspaceId_ExecutiveId",
                table: "Sources",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Sources_WorkspaceId_ExecutiveId_UrlHash",
                table: "Sources",
                columns: new[] { "WorkspaceId", "ExecutiveId", "UrlHash" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Signals_Sources_WorkspaceId_ExecutiveId_SourceId",
                table: "Signals",
                columns: new[] { "WorkspaceId", "ExecutiveId", "SourceId" },
                principalTable: "Sources",
                principalColumns: new[] { "WorkspaceId", "ExecutiveId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A schema rollback cannot truthfully turn an unknown publication
            // date into a required date. Refuse rather than fabricate/delete it.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Signals] WHERE [PublishedAt] IS NULL)
                    THROW 51000, 'Rollback blocked: unknown publication dates cannot be represented by the previous schema.', 1;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Signals_Sources_WorkspaceId_ExecutiveId_SourceId",
                table: "Signals");

            migrationBuilder.DropTable(
                name: "ActiveTimes");

            migrationBuilder.DropTable(
                name: "Opportunities");

            migrationBuilder.DropTable(
                name: "PilotMetrics");

            migrationBuilder.DropTable(
                name: "Sources");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Signals_WorkspaceId_ExecutiveId_Id",
                table: "Signals");

            migrationBuilder.DropIndex(
                name: "IX_Signals_WorkspaceId_ExecutiveId_CanonicalUrlHash",
                table: "Signals");

            migrationBuilder.DropIndex(
                name: "IX_Signals_WorkspaceId_ExecutiveId_SourceId",
                table: "Signals");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Excerpts_WorkspaceId_ExecutiveId_Id",
                table: "Excerpts");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Drafts_WorkspaceId_ExecutiveId_Id",
                table: "Drafts");

            migrationBuilder.DropColumn(
                name: "CanonicalUrlHash",
                table: "Signals");

            migrationBuilder.DropColumn(
                name: "OriginalUrl",
                table: "Signals");

            migrationBuilder.DropColumn(
                name: "SourceId",
                table: "Signals");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "PublishedAt",
                table: "Signals",
                type: "datetimeoffset",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset",
                oldNullable: true);
        }
    }
}
