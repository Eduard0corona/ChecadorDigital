using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// BLK-F1-032 part 32i-1 (expand): <c>rep.ExportEmployee</c>, the workers whose data the file of an exported report holds, which its download checks
    /// against the scope of who downloads it (D54, D63) and its expiry deletes with the file (7 days). A new table only; its row-level security and its
    /// permissions come from its <c>TenantId</c> and db/security/table-classes.json (mutable).
    /// </summary>
    internal partial class ReportingExportEmployee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExportEmployee",
                schema: "rep",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExportJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExportEmployee", x => new { x.TenantId, x.ExportJobId, x.EmployeeId })
                        .Annotation("SqlServer:Clustered", true);
                    table.ForeignKey(
                        name: "FK_ExportEmployee_ExportJob",
                        columns: x => new { x.TenantId, x.ExportJobId },
                        principalSchema: "rep",
                        principalTable: "ExportJob",
                        principalColumns: new[] { "TenantId", "Id" });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExportEmployee",
                schema: "rep");
        }
    }
}
