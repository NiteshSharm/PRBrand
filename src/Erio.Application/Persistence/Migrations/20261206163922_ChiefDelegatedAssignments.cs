using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erio.Application.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChiefDelegatedAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByAccountId",
                table: "ChiefAssignments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreationKey",
                table: "ChiefAssignments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CreationRequestHash",
                table: "ChiefAssignments",
                type: "nchar(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "ChiefAssignments",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                table: "ChiefAssignments",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedByAccountId",
                table: "ChiefAssignments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChiefAssignments_CreatedByAccountId_CreationKey",
                table: "ChiefAssignments",
                columns: new[] { "CreatedByAccountId", "CreationKey" },
                unique: true,
                filter: "[CreationKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChiefAssignments_CreatedByAccountId_CreationKey",
                table: "ChiefAssignments");

            migrationBuilder.DropColumn(
                name: "CreatedByAccountId",
                table: "ChiefAssignments");

            migrationBuilder.DropColumn(
                name: "CreationKey",
                table: "ChiefAssignments");

            migrationBuilder.DropColumn(
                name: "CreationRequestHash",
                table: "ChiefAssignments");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "ChiefAssignments");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "ChiefAssignments");

            migrationBuilder.DropColumn(
                name: "ReviewedByAccountId",
                table: "ChiefAssignments");
        }
    }
}
