using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefGoogleCapabilities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Capability",
                table: "ChiefGoogleAuthorizations",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "drive");

            migrationBuilder.CreateTable(
                name: "ChiefGoogleCapabilityGrants",
                columns: table => new
                {
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Capability = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ProtectedAccessToken = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ProtectedRefreshToken = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    GrantedScope = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AccessExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ConnectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChiefGoogleCapabilityGrants", x => new { x.AccountId, x.Capability });
                    table.ForeignKey(
                        name: "FK_ChiefGoogleCapabilityGrants_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChiefGoogleCapabilityGrants");

            migrationBuilder.DropColumn(
                name: "Capability",
                table: "ChiefGoogleAuthorizations");
        }
    }
}
