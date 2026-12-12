using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Platform.Persistence.Migrations
{
    /// <summary>
    /// Declares <c>TR_AuthorityExportTemplate_Lifecycle</c> (db/security/060_platform.sql) in the model so that EF saves the templates without OUTPUT
    /// (BLK-F1-029 part 29c-2). Nothing changes in the schema: the trigger itself lives with the security scripts.
    /// </summary>
    internal partial class DeclareAuthorityExportTemplateTrigger : Migration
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
