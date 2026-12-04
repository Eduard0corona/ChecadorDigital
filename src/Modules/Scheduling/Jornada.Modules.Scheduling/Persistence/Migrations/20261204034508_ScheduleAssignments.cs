using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ScheduleAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ScheduleAssignment",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    TargetId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    WorkScheduleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ShiftRotationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CrewCode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: true, collation: "Latin1_General_100_BIN2"),
                    WorkWeekDistributionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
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
                    table.PrimaryKey("PK_ScheduleAssignment", x => x.Id);
                    table.CheckConstraint("CK_ScheduleAssignment_Schedule", "([WorkScheduleId] IS NOT NULL AND [ShiftRotationId] IS NULL) OR ([WorkScheduleId] IS NULL AND [ShiftRotationId] IS NOT NULL)");
                    table.CheckConstraint("CK_ScheduleAssignment_TargetId", "([TargetType] = 'Tenant' AND [TargetId] IS NULL) OR ([TargetType] <> 'Tenant' AND [TargetId] IS NOT NULL)");
                    table.CheckConstraint("CK_ScheduleAssignment_TargetType", "[TargetType] IN ('Employee', 'PolicyGroup', 'Team', 'WorkSite', 'Employer', 'Tenant')");
                    table.CheckConstraint("CK_ScheduleAssignment_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.ForeignKey(
                        name: "FK_ScheduleAssignment_WorkSchedule",
                        column: x => x.WorkScheduleId,
                        principalSchema: "sched",
                        principalTable: "WorkSchedule",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleAssignment_TenantId_TargetType_TargetId_ValidFrom",
                schema: "sched",
                table: "ScheduleAssignment",
                columns: new[] { "TenantId", "TargetType", "TargetId", "ValidFrom" })
                .Annotation("SqlServer:Include", new[] { "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleAssignment_WorkScheduleId",
                schema: "sched",
                table: "ScheduleAssignment",
                column: "WorkScheduleId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScheduleAssignment",
                schema: "sched");
        }
    }
}
