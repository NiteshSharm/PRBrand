using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccessModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Accounts_OidcIssuer_OidcSubject",
                table: "Accounts");

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerAccountId",
                table: "Organizations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Organizations",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "EmailVerified",
                table: "Accounts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "OidcIdentityKey",
                table: "Accounts",
                type: "binary(32)",
                nullable: true,
                computedColumnSql: "CASE WHEN [OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL THEN CONVERT(binary(32), HASHBYTES('SHA2_256', CONVERT(binary(4), DATALENGTH([OidcIssuer])) + CONVERT(varbinary(max), [OidcIssuer]) + CONVERT(binary(4), DATALENGTH([OidcSubject])) + CONVERT(varbinary(max), [OidcSubject]))) END",
                stored: true);

            migrationBuilder.CreateTable(
                name: "Invitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    NormalizedEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TokenHash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Admin = table.Column<bool>(type: "bit", nullable: false),
                    Executive = table.Column<bool>(type: "bit", nullable: false),
                    Editor = table.Column<bool>(type: "bit", nullable: false),
                    Approver = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AcceptedByAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitations", x => x.Id);
                    table.UniqueConstraint("AK_Invitations_WorkspaceId_Id", x => new { x.WorkspaceId, x.Id });
                    table.CheckConstraint("CK_Invitation_Acceptance", "([Status] = N'accepted' AND [AcceptedByAccountId] IS NOT NULL AND [AcceptedAt] IS NOT NULL) OR ([Status] <> N'accepted' AND [AcceptedByAccountId] IS NULL AND [AcceptedAt] IS NULL)");
                    table.CheckConstraint("CK_Invitation_Expiry", "[ExpiresAt] >= DATEADD(hour, 1, [CreatedAt]) AND [ExpiresAt] <= DATEADD(day, 7, [CreatedAt])");
                    table.CheckConstraint("CK_Invitation_Roles", "[Admin] = 1 OR [Executive] = 1 OR [Editor] = 1 OR [Approver] = 1");
                    table.CheckConstraint("CK_Invitation_Status", "[Status] IN (N'pending', N'accepted', N'revoked')");
                    table.CheckConstraint("CK_Invitation_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_Invitations_Accounts_AcceptedByAccountId",
                        column: x => x.AcceptedByAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Invitations_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "InvitationExecutives",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvitationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExecutiveId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvitationExecutives", x => new { x.WorkspaceId, x.InvitationId, x.ExecutiveId });
                    table.ForeignKey(
                        name: "FK_InvitationExecutives_Executives_WorkspaceId_ExecutiveId",
                        columns: x => new { x.WorkspaceId, x.ExecutiveId },
                        principalTable: "Executives",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_InvitationExecutives_Invitations_WorkspaceId_InvitationId",
                        columns: x => new { x.WorkspaceId, x.InvitationId },
                        principalTable: "Invitations",
                        principalColumns: new[] { "WorkspaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_OwnerAccountId",
                table: "Organizations",
                column: "OwnerAccountId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Organization_Version",
                table: "Organizations",
                sql: "[Version] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_Executives_WorkspaceId_OwnerAccountId",
                table: "Executives",
                columns: new[] { "WorkspaceId", "OwnerAccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_OidcIdentityKey",
                table: "Accounts",
                column: "OidcIdentityKey",
                unique: true,
                filter: "[OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Account_OidcPair",
                table: "Accounts",
                sql: "([OidcIssuer] IS NULL AND [OidcSubject] IS NULL) OR ([OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Account_VerifiedEmail",
                table: "Accounts",
                sql: "[EmailVerified] = 0 OR LEN([Email]) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_InvitationExecutives_WorkspaceId_ExecutiveId",
                table: "InvitationExecutives",
                columns: new[] { "WorkspaceId", "ExecutiveId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_AcceptedByAccountId",
                table: "Invitations",
                column: "AcceptedByAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_TokenHash",
                table: "Invitations",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_WorkspaceId_NormalizedEmail",
                table: "Invitations",
                columns: new[] { "WorkspaceId", "NormalizedEmail" },
                unique: true,
                filter: "[Status] = N'pending'");

            migrationBuilder.AddForeignKey(
                name: "FK_Executives_Memberships_WorkspaceId_OwnerAccountId",
                table: "Executives",
                columns: new[] { "WorkspaceId", "OwnerAccountId" },
                principalTable: "Memberships",
                principalColumns: new[] { "WorkspaceId", "AccountId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Organizations_Accounts_OwnerAccountId",
                table: "Organizations",
                column: "OwnerAccountId",
                principalTable: "Accounts",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Never merge or delete distinct exact identities to restore the
            // legacy SQL string index. Fail before any destructive rollback.
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [Accounts]
                    WHERE [OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL
                    GROUP BY [OidcIssuer], [OidcSubject] HAVING COUNT(*) > 1)
                    THROW 51000, 'Rollback blocked: exact OIDC identities would collide in the legacy index.', 1;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Executives_Memberships_WorkspaceId_OwnerAccountId",
                table: "Executives");

            migrationBuilder.DropForeignKey(
                name: "FK_Organizations_Accounts_OwnerAccountId",
                table: "Organizations");

            migrationBuilder.DropTable(
                name: "InvitationExecutives");

            migrationBuilder.DropTable(
                name: "Invitations");

            migrationBuilder.DropIndex(
                name: "IX_Organizations_OwnerAccountId",
                table: "Organizations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Organization_Version",
                table: "Organizations");

            migrationBuilder.DropIndex(
                name: "IX_Executives_WorkspaceId_OwnerAccountId",
                table: "Executives");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_OidcIdentityKey",
                table: "Accounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Account_OidcPair",
                table: "Accounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Account_VerifiedEmail",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "OidcIdentityKey",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "OwnerAccountId",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "EmailVerified",
                table: "Accounts");

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_OidcIssuer_OidcSubject",
                table: "Accounts",
                columns: new[] { "OidcIssuer", "OidcSubject" },
                unique: true,
                filter: "[OidcIssuer] IS NOT NULL AND [OidcSubject] IS NOT NULL");
        }
    }
}
