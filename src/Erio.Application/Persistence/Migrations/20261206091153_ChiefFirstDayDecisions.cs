using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefFirstDayDecisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DueAtUtc",
                table: "ChiefProjects",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DueBasis",
                table: "ChiefProjects",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "unset");

            migrationBuilder.AddColumn<string>(
                name: "PriorityReason",
                table: "ChiefProjects",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerAccountId",
                table: "ChiefAssignments",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.CreateTable(
                name: "ChiefDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Question = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    OptionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    ResolvedOptionId = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    ResolvedByAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResolutionKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResolutionHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChiefDecisions_Accounts_ResolvedByAccountId",
                        column: x => x.ResolvedByAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChiefDecisions_ChiefProjects_WorkspaceId_ProjectId",
                        columns: x => new { x.WorkspaceId, x.ProjectId },
                        principalTable: "ChiefProjects",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChiefDecisions_ResolvedByAccountId",
                table: "ChiefDecisions",
                column: "ResolvedByAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ChiefDecisions_WorkspaceId_ProjectId",
                table: "ChiefDecisions",
                columns: new[] { "WorkspaceId", "ProjectId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefDecisions");

            migrationBuilder.DropColumn(
                name: "DueAtUtc",
                table: "ChiefProjects");

            migrationBuilder.DropColumn(
                name: "DueBasis",
                table: "ChiefProjects");

            migrationBuilder.DropColumn(
                name: "PriorityReason",
                table: "ChiefProjects");

            migrationBuilder.Sql("""
                UPDATE assignment
                SET OwnerAccountId = project.CreatedByAccountId
                FROM ChiefAssignments AS assignment
                INNER JOIN ChiefProjects AS project
                    ON project.WorkspaceId = assignment.WorkspaceId AND project.Id = assignment.ProjectId
                WHERE assignment.OwnerAccountId IS NULL;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "OwnerAccountId",
                table: "ChiefAssignments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
