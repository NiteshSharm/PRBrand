using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefResearchAuthorityFence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GrantedExecutionVersion",
                table: "ChiefResearchRuns",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GrantedMembershipVersion",
                table: "ChiefResearchRuns",
                type: "int",
                nullable: true);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GrantedExecutionVersion",
                table: "ChiefResearchRuns");

            migrationBuilder.DropColumn(
                name: "GrantedMembershipVersion",
                table: "ChiefResearchRuns");

        }
    }
}
