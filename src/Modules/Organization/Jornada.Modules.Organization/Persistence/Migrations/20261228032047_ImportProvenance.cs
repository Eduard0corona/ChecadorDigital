using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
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
