using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Attendance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class UnclassifiedBreaks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsUnclassifiedBreakPending",
                schema: "att",
                table: "WorkdayRecord",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "UnclassifiedBreakMinutes",
                schema: "att",
                table: "WorkdayRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkdayRecord_UnclassifiedBreakMinutes",
                schema: "att",
                table: "WorkdayRecord",
                sql: "[UnclassifiedBreakMinutes] IS NULL OR [UnclassifiedBreakMinutes] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkdayRecord_UnclassifiedBreakMinutes",
                schema: "att",
                table: "WorkdayRecord");

            migrationBuilder.DropColumn(
                name: "IsUnclassifiedBreakPending",
                schema: "att",
                table: "WorkdayRecord");

            migrationBuilder.DropColumn(
                name: "UnclassifiedBreakMinutes",
                schema: "att",
                table: "WorkdayRecord");
        }
    }
}
