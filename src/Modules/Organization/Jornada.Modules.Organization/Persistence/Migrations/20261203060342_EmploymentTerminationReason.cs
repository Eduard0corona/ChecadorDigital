using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class EmploymentTerminationReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_Employment_TerminationReason",
                schema: "org",
                table: "Employment",
                sql: "([TerminationDate] IS NULL AND [TerminationReasonCode] IS NULL) OR ([TerminationDate] IS NOT NULL AND [TerminationReasonCode] IS NOT NULL AND [TerminationReasonCode] IN ('Resignation', 'Dismissal', 'MutualAgreement', 'EndOfTerm', 'Retirement', 'Death', 'Other', 'EmployerTransfer'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Employment_TerminationReason",
                schema: "org",
                table: "Employment");
        }
    }
}
