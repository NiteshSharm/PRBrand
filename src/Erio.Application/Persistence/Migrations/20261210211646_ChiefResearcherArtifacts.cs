using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefResearcherArtifacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SnapshotHash",
                table: "ChiefResearchRunSources",
                type: "nchar(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotPublisher",
                table: "ChiefResearchRunSources",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotSummary",
                table: "ChiefResearchRunSources",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotTitle",
                table: "ChiefResearchRunSources",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotUrl",
                table: "ChiefResearchRunSources",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ArtifactJson",
                table: "ChiefResearchRuns",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CancelExpectedVersion",
                table: "ChiefResearchRuns",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CancelKey",
                table: "ChiefResearchRuns",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CancelledByAccountId",
                table: "ChiefResearchRuns",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RetryAllowed",
                table: "ChiefResearchRuns",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SnapshotHash",
                table: "ChiefResearchRunSources");

            migrationBuilder.DropColumn(
                name: "SnapshotPublisher",
                table: "ChiefResearchRunSources");

            migrationBuilder.DropColumn(
                name: "SnapshotSummary",
                table: "ChiefResearchRunSources");

            migrationBuilder.DropColumn(
                name: "SnapshotTitle",
                table: "ChiefResearchRunSources");

            migrationBuilder.DropColumn(
                name: "SnapshotUrl",
                table: "ChiefResearchRunSources");

            migrationBuilder.DropColumn(
                name: "ArtifactJson",
                table: "ChiefResearchRuns");

            migrationBuilder.DropColumn(
                name: "CancelExpectedVersion",
                table: "ChiefResearchRuns");

            migrationBuilder.DropColumn(
                name: "CancelKey",
                table: "ChiefResearchRuns");

            migrationBuilder.DropColumn(
                name: "CancelledByAccountId",
                table: "ChiefResearchRuns");

            migrationBuilder.DropColumn(
                name: "RetryAllowed",
                table: "ChiefResearchRuns");
        }
    }
}
