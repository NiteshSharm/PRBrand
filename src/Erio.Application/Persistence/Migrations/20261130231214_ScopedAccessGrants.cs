using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScopedAccessGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Approver",
                table: "InvitationExecutives",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Editor",
                table: "InvitationExecutives",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Executive",
                table: "InvitationExecutives",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Preserve each already-issued legacy invitation's uniform authority
            // before per-executive grants become the acceptance source of truth.
            migrationBuilder.Sql("""
                UPDATE scope
                SET [Executive] = invitation.[Executive],
                    [Editor] = invitation.[Editor],
                    [Approver] = invitation.[Approver]
                FROM [InvitationExecutives] AS scope
                INNER JOIN [Invitations] AS invitation
                    ON invitation.[WorkspaceId] = scope.[WorkspaceId] AND invitation.[Id] = scope.[InvitationId];
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_InvitationExecutive_Roles",
                table: "InvitationExecutives",
                sql: "[Executive] = 1 OR [Editor] = 1 OR [Approver] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old application would apply the invitation-wide union to
            // every scope. Never silently broaden a heterogeneous invitation.
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [InvitationExecutives] AS scope
                    INNER JOIN [Invitations] AS invitation
                        ON invitation.[WorkspaceId] = scope.[WorkspaceId] AND invitation.[Id] = scope.[InvitationId]
                    WHERE scope.[Executive] <> invitation.[Executive]
                        OR scope.[Editor] <> invitation.[Editor]
                        OR scope.[Approver] <> invitation.[Approver])
                    THROW 51000, 'Rollback blocked: scoped invitation authority cannot be represented by legacy uniform roles.', 1;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_InvitationExecutive_Roles",
                table: "InvitationExecutives");

            migrationBuilder.DropColumn(
                name: "Approver",
                table: "InvitationExecutives");

            migrationBuilder.DropColumn(
                name: "Editor",
                table: "InvitationExecutives");

            migrationBuilder.DropColumn(
                name: "Executive",
                table: "InvitationExecutives");
        }
    }
}
