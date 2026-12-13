using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefFundingDiligence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FundingFindingsJson",
                table: "ChiefDiscoveryRuns",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FundingInputJson",
                table: "ChiefDiscoveryRuns",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FundingSourceRunId",
                table: "ChiefDiscoveryRuns",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FundingSourceVersion",
                table: "ChiefDiscoveryRuns",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefDiscoveryRuns_FundingSourceRunId",
                table: "ChiefDiscoveryRuns",
                column: "FundingSourceRunId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChiefDiscoveryRuns_FundingSourceRunId",
                table: "ChiefDiscoveryRuns");

            migrationBuilder.DropColumn(
                name: "FundingFindingsJson",
                table: "ChiefDiscoveryRuns");

            migrationBuilder.DropColumn(
                name: "FundingInputJson",
                table: "ChiefDiscoveryRuns");

            migrationBuilder.DropColumn(
                name: "FundingSourceRunId",
                table: "ChiefDiscoveryRuns");

            migrationBuilder.DropColumn(
                name: "FundingSourceVersion",
                table: "ChiefDiscoveryRuns");
        }
    }
}
