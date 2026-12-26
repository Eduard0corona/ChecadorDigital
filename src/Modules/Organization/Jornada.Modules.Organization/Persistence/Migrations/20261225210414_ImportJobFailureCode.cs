using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <summary>
    /// Why an import failed (resolution of the owner 8073872451 on PR #535; BLK-F1-009 part 9f-2b-2): <c>org.ImportJob.FailureCode</c>, nullable and
    /// bounded (<c>varchar(64)</c>, binary collation), for a closed list of stable codes. Expand only, compatible with N-1: the code before it does not map
    /// the column and leaves it null. No NOT NULL for the jobs that failed before it and no rebuilding of their row 1 (legacy: null); the CHECK of the codes
    /// and of "Failed has a code" arrives once no producer of the earlier version remains.
    /// </summary>
    internal partial class ImportJobFailureCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FailureCode",
                schema: "org",
                table: "ImportJob",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true,
                collation: "Latin1_General_100_BIN2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailureCode",
                schema: "org",
                table: "ImportJob");
        }
    }
}
