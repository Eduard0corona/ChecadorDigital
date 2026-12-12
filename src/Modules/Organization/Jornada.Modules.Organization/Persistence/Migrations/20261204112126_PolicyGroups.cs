using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Organization.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class PolicyGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PolicyGroup",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    MembershipMode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, defaultValue: "Manual", collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyGroup", x => x.Id);
                    table.CheckConstraint("CK_PolicyGroup_MembershipMode", "[MembershipMode] = 'Manual'");
                    table.CheckConstraint("CK_PolicyGroup_Priority", "[Priority] BETWEEN 0 AND 1000");
                    table.CheckConstraint("CK_PolicyGroup_Status", "[Status] IN ('Active', 'Inactive')");
                });

            migrationBuilder.CreateTable(
                name: "PolicyGroupMembership",
                schema: "org",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PolicyGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Source = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, defaultValue: "Manual", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyGroupMembership", x => new { x.TenantId, x.PolicyGroupId, x.EmployeeId, x.ValidFrom });
                    table.CheckConstraint("CK_PolicyGroupMembership_Source", "[Source] = 'Manual'");
                    table.CheckConstraint("CK_PolicyGroupMembership_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.ForeignKey(
                        name: "FK_PolicyGroupMembership_Employee",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employee",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PolicyGroupMembership_PolicyGroup",
                        column: x => x.PolicyGroupId,
                        principalSchema: "org",
                        principalTable: "PolicyGroup",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_PolicyGroup_TenantId_Name",
                schema: "org",
                table: "PolicyGroup",
                columns: new[] { "TenantId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PolicyGroupMembership_EmployeeId",
                schema: "org",
                table: "PolicyGroupMembership",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyGroupMembership_PolicyGroupId",
                schema: "org",
                table: "PolicyGroupMembership",
                column: "PolicyGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyGroupMembership_TenantId_EmployeeId_ValidFrom",
                schema: "org",
                table: "PolicyGroupMembership",
                columns: new[] { "TenantId", "EmployeeId", "ValidFrom" })
                .Annotation("SqlServer:Include", new[] { "PolicyGroupId", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "UQ_PolicyGroupMembership_TenantId_PolicyGroupId_EmployeeId_Open",
                schema: "org",
                table: "PolicyGroupMembership",
                columns: new[] { "TenantId", "PolicyGroupId", "EmployeeId" },
                unique: true,
                filter: "[ValidTo] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PolicyGroupMembership",
                schema: "org");

            migrationBuilder.DropTable(
                name: "PolicyGroup",
                schema: "org");
        }
    }
}
