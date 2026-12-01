using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvitationAuthorityFloor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InvitationFloor",
                table: "Memberships",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "IssuedWorkspaceVersion",
                table: "Invitations",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Membership_InvitationFloor",
                table: "Memberships",
                sql: "[InvitationFloor] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Invitation_IssuedWorkspaceVersion",
                table: "Invitations",
                sql: "[IssuedWorkspaceVersion] >= 0");

            // Legacy pending tokens have no trustworthy issuance counter. Revoke
            // them rather than allowing them to restore withdrawn authority.
            // EXEC also makes the idempotent deployment script safe to compile
            // before the preceding new-column batches have executed.
            migrationBuilder.Sql("""
                EXEC(N'
                DECLARE @revoked TABLE ([Id] uniqueidentifier NOT NULL, [WorkspaceId] uniqueidentifier NOT NULL);
                UPDATE [Invitations]
                  SET [Status]=N''revoked'', [Version]=[Version]+1
                  OUTPUT INSERTED.[Id], INSERTED.[WorkspaceId] INTO @revoked
                  WHERE [Status]=N''pending'' AND [IssuedWorkspaceVersion]=0;
                INSERT INTO [AuditEvents]
                  ([Id],[WorkspaceId],[ExecutiveId],[ActorId],[Action],[ResourceType],[ResourceId],[At],[CorrelationId])
                SELECT NEWID(), [WorkspaceId], NULL, CONVERT(uniqueidentifier,N''00000000-0000-0000-0000-000000000000''),
                  N''invitation.revoked.securityUpgrade'', N''invitation'', [Id],
                  TODATETIMEOFFSET(SYSUTCDATETIME(),N''+00:00''), N''migration-20261201103042''
                FROM @revoked;
                ');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A schema rollback must not resurrect revoked bearer tokens or
            // remove the non-content security-upgrade audit.
            migrationBuilder.DropCheckConstraint(
                name: "CK_Membership_InvitationFloor",
                table: "Memberships");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Invitation_IssuedWorkspaceVersion",
                table: "Invitations");

            migrationBuilder.DropColumn(
                name: "InvitationFloor",
                table: "Memberships");

            migrationBuilder.DropColumn(
                name: "IssuedWorkspaceVersion",
                table: "Invitations");
        }
    }
}
