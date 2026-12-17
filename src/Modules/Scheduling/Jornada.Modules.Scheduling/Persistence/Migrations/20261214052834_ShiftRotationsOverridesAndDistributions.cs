using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ShiftRotationsOverridesAndDistributions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShiftOverride",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsHolidayWorkDesignation = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ApprovedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftOverride", x => x.Id);
                    table.CheckConstraint("CK_ShiftOverride_DefinitionJson", "ISJSON([DefinitionJson], VALUE) = 1");
                });

            migrationBuilder.CreateTable(
                name: "ShiftRotation",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CycleLengthDays = table.Column<short>(type: "smallint", nullable: false),
                    AnchorDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PositionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Active", collation: "Latin1_General_100_BIN2"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftRotation", x => x.Id);
                    table.UniqueConstraint("UQ_ShiftRotation_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_ShiftRotation_CycleLengthDays", "[CycleLengthDays] BETWEEN 2 AND 366");
                    table.CheckConstraint("CK_ShiftRotation_PositionsJson", "ISJSON([PositionsJson], ARRAY) = 1");
                    table.CheckConstraint("CK_ShiftRotation_Status", "[Status] IN ('Active', 'Inactive')");
                });

            migrationBuilder.CreateTable(
                name: "WorkWeekDistribution",
                schema: "sched",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    DailyMinutesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DocumentAttachmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LegalRiskAcknowledgedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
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
                    table.PrimaryKey("PK_WorkWeekDistribution", x => x.Id);
                    table.UniqueConstraint("UQ_WorkWeekDistribution_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("CK_WorkWeekDistribution_DailyMinutesJson", "ISJSON([DailyMinutesJson]) = 1");
                    table.CheckConstraint("CK_WorkWeekDistribution_Validity", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                });

            migrationBuilder.CreateTable(
                name: "ShiftRotationCrew",
                schema: "sched",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShiftRotationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CrewCode = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OffsetDays = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftRotationCrew", x => new { x.TenantId, x.ShiftRotationId, x.CrewCode });
                    table.CheckConstraint("CK_ShiftRotationCrew_OffsetDays", "[OffsetDays] BETWEEN 0 AND 365");
                    table.ForeignKey(
                        name: "FK_ShiftRotationCrew_ShiftRotation",
                        columns: x => new { x.TenantId, x.ShiftRotationId },
                        principalSchema: "sched",
                        principalTable: "ShiftRotation",
                        principalColumns: new[] { "TenantId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleAssignment_TenantId_ShiftRotationId",
                schema: "sched",
                table: "ScheduleAssignment",
                columns: new[] { "TenantId", "ShiftRotationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleAssignment_TenantId_WorkWeekDistributionId",
                schema: "sched",
                table: "ScheduleAssignment",
                columns: new[] { "TenantId", "WorkWeekDistributionId" });

            migrationBuilder.CreateIndex(
                name: "UQ_ShiftOverride_TenantId_EmployeeId_WorkdayDate",
                schema: "sched",
                table: "ShiftOverride",
                columns: new[] { "TenantId", "EmployeeId", "WorkdayDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShiftRotation_TenantId_Name_Id",
                schema: "sched",
                table: "ShiftRotation",
                columns: new[] { "TenantId", "Name", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkWeekDistribution_TenantId_Name_Id",
                schema: "sched",
                table: "WorkWeekDistribution",
                columns: new[] { "TenantId", "Name", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduleAssignment_ShiftRotation",
                schema: "sched",
                table: "ScheduleAssignment",
                columns: new[] { "TenantId", "ShiftRotationId" },
                principalSchema: "sched",
                principalTable: "ShiftRotation",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduleAssignment_WorkWeekDistribution",
                schema: "sched",
                table: "ScheduleAssignment",
                columns: new[] { "TenantId", "WorkWeekDistributionId" },
                principalSchema: "sched",
                principalTable: "WorkWeekDistribution",
                principalColumns: new[] { "TenantId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ScheduleAssignment_ShiftRotation",
                schema: "sched",
                table: "ScheduleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_ScheduleAssignment_WorkWeekDistribution",
                schema: "sched",
                table: "ScheduleAssignment");

            migrationBuilder.DropTable(
                name: "ShiftOverride",
                schema: "sched");

            migrationBuilder.DropTable(
                name: "ShiftRotationCrew",
                schema: "sched");

            migrationBuilder.DropTable(
                name: "WorkWeekDistribution",
                schema: "sched");

            migrationBuilder.DropTable(
                name: "ShiftRotation",
                schema: "sched");

            migrationBuilder.DropIndex(
                name: "IX_ScheduleAssignment_TenantId_ShiftRotationId",
                schema: "sched",
                table: "ScheduleAssignment");

            migrationBuilder.DropIndex(
                name: "IX_ScheduleAssignment_TenantId_WorkWeekDistributionId",
                schema: "sched",
                table: "ScheduleAssignment");
        }
    }
}
