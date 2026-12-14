using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Compliance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ArcoRequestEventActorOnBehalfOf : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ArcoRequestEvent_Actor",
                schema: "compl",
                table: "ArcoRequestEvent");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ArcoRequestEvent_Actor",
                schema: "compl",
                table: "ArcoRequestEvent",
                sql: "[ActorKind] NOT IN ('User', 'System', 'Kiosk', 'Support') OR ([ActorKind] = 'User' AND [ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NULL) OR ([ActorKind] = 'Support' AND [ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ArcoRequestEvent_Actor",
                schema: "compl",
                table: "ArcoRequestEvent");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ArcoRequestEvent_Actor",
                schema: "compl",
                table: "ArcoRequestEvent",
                sql: "[ActorKind] NOT IN ('User', 'System', 'Kiosk', 'Support') OR ([ActorKind] IN ('User', 'Support') AND [ActorUserId] IS NOT NULL)");
        }
    }
}
