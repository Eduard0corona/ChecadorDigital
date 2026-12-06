using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Attendance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class WorkdayOpenUntil : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OpenUntilUtc",
                schema: "att",
                table: "WorkdayRecord",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkdayRecord_OpenUntil",
                schema: "att",
                table: "WorkdayRecord",
                columns: new[] { "TenantId", "OpenUntilUtc" },
                filter: "[OpenUntilUtc] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkdayRecord_OpenUntil",
                schema: "att",
                table: "WorkdayRecord");

            migrationBuilder.DropColumn(
                name: "OpenUntilUtc",
                schema: "att",
                table: "WorkdayRecord");
        }
    }
}
