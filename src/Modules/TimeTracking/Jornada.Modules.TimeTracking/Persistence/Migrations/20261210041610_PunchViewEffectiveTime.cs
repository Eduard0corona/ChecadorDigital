using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PunchViewEffectiveTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_PunchView_Effective",
                schema: "time",
                table: "PunchView",
                columns: new[] { "TenantId", "EmployeeId", "EffectiveOccurredAtUtc" })
                .Annotation("SqlServer:Include", new[] { "EffectivePunchType", "CurrentStatus" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PunchView_Effective",
                schema: "time",
                table: "PunchView");
        }
    }
}
