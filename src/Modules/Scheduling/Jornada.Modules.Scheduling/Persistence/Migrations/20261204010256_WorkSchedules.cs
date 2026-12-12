using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class WorkSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sched");

            migrationBuilder.CreateTable(
                name: "WorkSchedule",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSchedule", x => x.Id);
                    table.CheckConstraint("CK_WorkSchedule_Kind", "[Kind] IN ('Fixed', 'WeeklyVariable', 'Flexible', 'Unscheduled')");
                    table.CheckConstraint("CK_WorkSchedule_Status", "[Status] IN ('Active', 'Inactive')");
                });

            migrationBuilder.CreateTable(
                name: "WorkScheduleVersion",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkScheduleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ScheduledWorkdayType = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    WeeklyScheduledMinutes = table.Column<int>(type: "int", nullable: false),
                    ValidationResultJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AcceptedWarningsByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkScheduleVersion", x => x.Id);
                    table.CheckConstraint("CK_WorkScheduleVersion_DefinitionJson", "ISJSON([DefinitionJson]) = 1");
                    table.CheckConstraint("CK_WorkScheduleVersion_ScheduledWorkdayType", "[ScheduledWorkdayType] IN ('Day', 'Night', 'Mixed')");
                    table.CheckConstraint("CK_WorkScheduleVersion_ValidationResultJson", "[ValidationResultJson] IS NULL OR ISJSON([ValidationResultJson]) = 1");
                    table.CheckConstraint("CK_WorkScheduleVersion_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.CheckConstraint("CK_WorkScheduleVersion_VersionNumber", "[VersionNumber] >= 1");
                    table.CheckConstraint("CK_WorkScheduleVersion_WeeklyScheduledMinutes", "[WeeklyScheduledMinutes] BETWEEN 0 AND 10080");
                    table.ForeignKey(
                        name: "FK_WorkScheduleVersion_WorkSchedule",
                        column: x => x.WorkScheduleId,
                        principalSchema: "sched",
                        principalTable: "WorkSchedule",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkSchedule_TenantId_Name_Id",
                schema: "sched",
                table: "WorkSchedule",
                columns: new[] { "TenantId", "Name", "Id" });

            migrationBuilder.CreateIndex(
                name: "UQ_WorkSchedule_TenantId_Code",
                schema: "sched",
                table: "WorkSchedule",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkScheduleVersion_TenantId_WorkScheduleId_ValidFrom",
                schema: "sched",
                table: "WorkScheduleVersion",
                columns: new[] { "TenantId", "WorkScheduleId", "ValidFrom" })
                .Annotation("SqlServer:Include", new[] { "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkScheduleVersion_WorkScheduleId",
                schema: "sched",
                table: "WorkScheduleVersion",
                column: "WorkScheduleId");

            migrationBuilder.CreateIndex(
                name: "UQ_WorkScheduleVersion_TenantId_WorkScheduleId_VersionNumber",
                schema: "sched",
                table: "WorkScheduleVersion",
                columns: new[] { "TenantId", "WorkScheduleId", "VersionNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkScheduleVersion",
                schema: "sched");

            migrationBuilder.DropTable(
                name: "WorkSchedule",
                schema: "sched");
        }
    }
}
