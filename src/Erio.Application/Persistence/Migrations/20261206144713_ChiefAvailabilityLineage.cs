using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefAvailabilityLineage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChiefProjectAvailabilityLineages",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AvailabilitySelectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefProjectAvailabilityLineages", x => new { x.WorkspaceId, x.ProjectId, x.AvailabilitySelectionId });
                    table.ForeignKey(
                        name: "FK_ChiefProjectAvailabilityLineages_ChiefAvailabilitySelections_AvailabilitySelectionId",
                        column: x => x.AvailabilitySelectionId,
                        principalTable: "ChiefAvailabilitySelections",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefProjectAvailabilityLineages_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefProjectAvailabilityLineages_AvailabilitySelectionId",
                table: "ChiefProjectAvailabilityLineages",
                column: "AvailabilitySelectionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefProjectAvailabilityLineages");
        }
    }
}
