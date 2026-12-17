using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Attendance.Persistence.Migrations
{
    /// <summary>
    /// Expand of 06 ENT-MissingPunch (RN-025, D59; BLK-F1-017 part 17d-3a): <c>OccurrenceId</c> nullable, the index of the pages of the reconciliation and
    /// the one of the rows still without an occurrence. The backfill (<c>OccurrenceId = Id</c> where <c>NULL</c>) is not here: the migrator runs it right
    /// after this migration and on every later run, tenant by tenant (<c>MissingPunchOccurrenceBackfill</c>), because row-level security would hide every
    /// row from an <c>UPDATE</c> of the migration and a migration cannot be repeated. The <c>NOT NULL</c> is a later contract.
    /// </summary>
    internal partial class MissingPunchOccurrence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OccurrenceId",
                schema: "att",
                table: "MissingPunch",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MissingPunch_Escalated",
                schema: "att",
                table: "MissingPunch",
                columns: new[] { "TenantId", "EscalatedAtUtc", "OccurrenceId" },
                filter: "[Status] = 'Open' AND [EscalatedAtUtc] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MissingPunch_WithoutOccurrence",
                schema: "att",
                table: "MissingPunch",
                column: "TenantId",
                filter: "[OccurrenceId] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MissingPunch_Escalated",
                schema: "att",
                table: "MissingPunch");

            migrationBuilder.DropIndex(
                name: "IX_MissingPunch_WithoutOccurrence",
                schema: "att",
                table: "MissingPunch");

            migrationBuilder.DropColumn(
                name: "OccurrenceId",
                schema: "att",
                table: "MissingPunch");
        }
    }
}
