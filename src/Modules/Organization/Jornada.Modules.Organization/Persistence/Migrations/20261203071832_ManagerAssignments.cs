using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ManagerAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ManagerAssignment",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ManagerEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManagerAssignment", x => x.Id);
                    table.CheckConstraint("CK_ManagerAssignment_NotSelf", "[EmployeeId] <> [ManagerEmployeeId]");
                    table.CheckConstraint("CK_ManagerAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.ForeignKey(
                        name: "FK_ManagerAssignment_Employee",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ManagerAssignment_Manager",
                        column: x => x.ManagerEmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ManagerClosure",
                schema: "org",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AncestorEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DescendantEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Depth = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManagerClosure", x => new { x.TenantId, x.AncestorEmployeeId, x.DescendantEmployeeId });
                    table.CheckConstraint("CK_ManagerClosure_Depth", "[Depth] >= 1");
                    table.ForeignKey(
                        name: "FK_ManagerClosure_Ancestor",
                        column: x => x.AncestorEmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ManagerClosure_Descendant",
                        column: x => x.DescendantEmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ManagerAssignment_EmployeeId",
                schema: "org",
                table: "ManagerAssignment",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ManagerAssignment_ManagerEmployeeId",
                schema: "org",
                table: "ManagerAssignment",
                column: "ManagerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ManagerAssignment_TenantId_ManagerEmployeeId_ValidFrom",
                schema: "org",
                table: "ManagerAssignment",
                columns: new[] { "TenantId", "ManagerEmployeeId", "ValidFrom" })
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "UQ_ManagerAssignment_TenantId_EmployeeId_Open",
                schema: "org",
                table: "ManagerAssignment",
                columns: new[] { "TenantId", "EmployeeId" },
                unique: true,
                filter: "[ValidTo] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UQ_ManagerAssignment_TenantId_EmployeeId_ValidFrom",
                schema: "org",
                table: "ManagerAssignment",
                columns: new[] { "TenantId", "EmployeeId", "ValidFrom" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "ManagerEmployeeId", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_ManagerClosure_AncestorEmployeeId",
                schema: "org",
                table: "ManagerClosure",
                column: "AncestorEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ManagerClosure_DescendantEmployeeId",
                schema: "org",
                table: "ManagerClosure",
                column: "DescendantEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ManagerClosure_TenantId_DescendantEmployeeId",
                schema: "org",
                table: "ManagerClosure",
                columns: new[] { "TenantId", "DescendantEmployeeId" })
                .Annotation("SqlServer:Include", new[] { "Depth" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ManagerAssignment",
                schema: "org");

            migrationBuilder.DropTable(
                name: "ManagerClosure",
                schema: "org");
        }
    }
}
