using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class WorkModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HybridPattern",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WeekPatternJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_HybridPattern", x => x.Id);
                    table.CheckConstraint("CK_HybridPattern_OwnerType", "[OwnerType] IN ('Employee', 'Team')");
                    table.CheckConstraint("CK_HybridPattern_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.CheckConstraint("CK_HybridPattern_WeekPatternJson", "ISJSON([WeekPatternJson]) = 1");
                });

            migrationBuilder.CreateTable(
                name: "WorkModeAssignment",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkMode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    HybridPatternId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TeleworkAgreementRef = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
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
                    table.PrimaryKey("PK_WorkModeAssignment", x => x.Id);
                    table.CheckConstraint("CK_WorkModeAssignment_HybridPatternId", "([WorkMode] = 'Hybrid' AND [HybridPatternId] IS NOT NULL) OR ([WorkMode] <> 'Hybrid' AND [HybridPatternId] IS NULL)");
                    table.CheckConstraint("CK_WorkModeAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.CheckConstraint("CK_WorkModeAssignment_WorkMode", "[WorkMode] IN ('OnSite', 'Remote', 'Hybrid', 'Field')");
                    table.ForeignKey(
                        name: "FK_WorkModeAssignment_HybridPattern",
                        column: x => x.HybridPatternId,
                        principalSchema: "sched",
                        principalTable: "HybridPattern",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_HybridPattern_TenantId_OwnerType_OwnerId_ValidFrom",
                schema: "sched",
                table: "HybridPattern",
                columns: new[] { "TenantId", "OwnerType", "OwnerId", "ValidFrom" })
                .Annotation("SqlServer:Include", new[] { "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkModeAssignment_HybridPatternId",
                schema: "sched",
                table: "WorkModeAssignment",
                column: "HybridPatternId");

            migrationBuilder.CreateIndex(
                name: "UQ_WorkModeAssignment_TenantId_EmployeeId_ValidFrom",
                schema: "sched",
                table: "WorkModeAssignment",
                columns: new[] { "TenantId", "EmployeeId", "ValidFrom" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "ValidTo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkModeAssignment",
                schema: "sched");

            migrationBuilder.DropTable(
                name: "HybridPattern",
                schema: "sched");
        }
    }
}
