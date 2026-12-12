using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.TimeTracking.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ApproverRejection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PunchCorrectionEvent_Note",
                schema: "time",
                table: "PunchCorrectionEvent");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PunchCorrectionEvent_Note",
                schema: "time",
                table: "PunchCorrectionEvent",
                sql: "[EventType] NOT IN ('Rejected', 'EmployerResolved') OR [NoteId] IS NOT NULL OR ([EventType] = 'Rejected' AND [ActorRole] = 'Approver')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PunchCorrectionEvent_Note",
                schema: "time",
                table: "PunchCorrectionEvent");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PunchCorrectionEvent_Note",
                schema: "time",
                table: "PunchCorrectionEvent",
                sql: "[EventType] NOT IN ('Rejected', 'EmployerResolved') OR [NoteId] IS NOT NULL");
        }
    }
}
