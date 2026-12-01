using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class InitialRoleAssignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "org");

            migrationBuilder.CreateTable(
                name: "RoleAssignment",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Role = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    GrantedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoleAssignment", x => x.Id);
                    table.CheckConstraint("CK_RoleAssignment_AuditorEnds", "[Role] <> 'Auditor' OR [ValidTo] IS NOT NULL");
                    table.CheckConstraint("CK_RoleAssignment_Role", "[Role] IN ('Employee', 'HrGeneralist', 'TenantAdmin', 'Payroll', 'Auditor', 'DeviceAdmin', 'ExecutiveViewer')");
                    table.CheckConstraint("CK_RoleAssignment_ScopeId", "([ScopeType] IN ('Tenant', 'Self') AND [ScopeId] IS NULL) OR ([ScopeType] NOT IN ('Tenant', 'Self') AND [ScopeId] IS NOT NULL)");
                    table.CheckConstraint("CK_RoleAssignment_ScopeType", "[ScopeType] IN ('Tenant', 'Employer', 'WorkSite', 'Department', 'Team', 'Self')");
                    table.CheckConstraint("CK_RoleAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] >= [ValidFrom]");
                });

            migrationBuilder.CreateIndex(
                name: "IX_RoleAssignment_TenantId_UserId",
                schema: "org",
                table: "RoleAssignment",
                columns: new[] { "TenantId", "UserId" })
                .Annotation("SqlServer:Include", new[] { "Role", "ScopeType", "ScopeId", "ValidFrom", "ValidTo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RoleAssignment",
                schema: "org");
        }
    }
}
