using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ScopeStatutoryHolidayUniquenessToItsSet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StatutoryHoliday_ParameterSetId",
                schema: "plat",
                table: "StatutoryHoliday");

            migrationBuilder.DropIndex(
                name: "UQ_StatutoryHoliday_Date_Key_State",
                schema: "plat",
                table: "StatutoryHoliday");

            migrationBuilder.CreateIndex(
                name: "UQ_StatutoryHoliday_Set_Date_Key_State",
                schema: "plat",
                table: "StatutoryHoliday",
                columns: new[] { "ParameterSetId", "HolidayDate", "Key", "StateCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UQ_StatutoryHoliday_Set_Date_Key_State",
                schema: "plat",
                table: "StatutoryHoliday");

            migrationBuilder.CreateIndex(
                name: "IX_StatutoryHoliday_ParameterSetId",
                schema: "plat",
                table: "StatutoryHoliday",
                column: "ParameterSetId");

            migrationBuilder.CreateIndex(
                name: "UQ_StatutoryHoliday_Date_Key_State",
                schema: "plat",
                table: "StatutoryHoliday",
                columns: new[] { "HolidayDate", "Key", "StateCode" },
                unique: true);
        }
    }
}
