using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <summary>
    /// Declares <c>TR_KioskPairingCode_SingleUse</c> (db/security/070_org_kiosk.sql) in the model so that EF saves the pairing codes without OUTPUT
    /// (BLK-F1-024 part 24b, MINOR of the review of #396). Nothing changes in the schema: the trigger itself lives with the security scripts.
    /// </summary>
    internal partial class DeclareKioskPairingCodeTrigger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
