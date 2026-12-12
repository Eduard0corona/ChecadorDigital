using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class RoleAssignmentRevocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RevokedAtUtc",
                schema: "org",
                table: "RoleAssignment",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RevokedByUserId",
                schema: "org",
                table: "RoleAssignment",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RoleAssignment_Revoked",
                schema: "org",
                table: "RoleAssignment",
                sql: "([RevokedAtUtc] IS NULL AND [RevokedByUserId] IS NULL) OR ([RevokedAtUtc] IS NOT NULL AND [RevokedByUserId] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RoleAssignment_Revoked",
                schema: "org",
                table: "RoleAssignment");

            migrationBuilder.DropColumn(
                name: "RevokedAtUtc",
                schema: "org",
                table: "RoleAssignment");

            migrationBuilder.DropColumn(
                name: "RevokedByUserId",
                schema: "org",
                table: "RoleAssignment");
        }
    }
}
