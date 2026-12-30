using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Attendance.Persistence.Migrations
{
    /// <summary>
    /// Expand of 06 ENT-TimesheetObjectionCase (BLK-F1-028 part 28f-2a-1; ADR-IMP-014 point 7.6): the nullable column <c>ReferenceScanCompletedAtUtc</c>, which
    /// the scan of references writes once (the trigger of db/security, <c>setOnceColumns</c>, refuses a second value). Nothing writes it yet, and the code
    /// before this part never names it, so it runs on this schema.
    /// </summary>
    internal partial class ObjectionCaseReferenceScan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ReferenceScanCompletedAtUtc",
                schema: "att",
                table: "TimesheetObjectionCase",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReferenceScanCompletedAtUtc",
                schema: "att",
                table: "TimesheetObjectionCase");
        }
    }
}
