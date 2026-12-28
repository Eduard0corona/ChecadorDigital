using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <summary>
    /// The provenance of the imported registrations (06 ENT-ImportJob, Procedencia de los efectos; P-09, opción A): <c>SourceImportJobId</c> in the three
    /// tables and <c>ImportJob.ProvenanceVersion</c>, additive and nullable, nothing backfilled. No trigger here: the triggers that make them immutable
    /// come after the barrier of versions (review 8139477909 of #566). Rollback: fix forward. <c>Down</c> only while no job has written a mark or a
    /// coverage (with <c>Imports:Enabled</c> off and before the triggers), never after: it would erase historical provenance.
    /// </summary>
    internal partial class ImportProvenance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "ProvenanceVersion",
                schema: "org",
                table: "ImportJob",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceImportJobId",
                schema: "org",
                table: "Employment",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceImportJobId",
                schema: "org",
                table: "EmployeeAssignment",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceImportJobId",
                schema: "org",
                table: "Employee",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Employment_TenantId_SourceImportJobId",
                schema: "org",
                table: "Employment",
                columns: new[] { "TenantId", "SourceImportJobId" },
                filter: "[SourceImportJobId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAssignment_TenantId_SourceImportJobId",
                schema: "org",
                table: "EmployeeAssignment",
                columns: new[] { "TenantId", "SourceImportJobId" },
                filter: "[SourceImportJobId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Employee_TenantId_SourceImportJobId",
                schema: "org",
                table: "Employee",
                columns: new[] { "TenantId", "SourceImportJobId" },
                filter: "[SourceImportJobId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Employment_TenantId_SourceImportJobId",
                schema: "org",
                table: "Employment");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeAssignment_TenantId_SourceImportJobId",
                schema: "org",
                table: "EmployeeAssignment");

            migrationBuilder.DropIndex(
                name: "IX_Employee_TenantId_SourceImportJobId",
                schema: "org",
                table: "Employee");

            migrationBuilder.DropColumn(
                name: "ProvenanceVersion",
                schema: "org",
                table: "ImportJob");

            migrationBuilder.DropColumn(
                name: "SourceImportJobId",
                schema: "org",
                table: "Employment");

            migrationBuilder.DropColumn(
                name: "SourceImportJobId",
                schema: "org",
                table: "EmployeeAssignment");

            migrationBuilder.DropColumn(
                name: "SourceImportJobId",
                schema: "org",
                table: "Employee");
        }
    }
}
