using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Attendance.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class AttendanceWorkdays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "att");

            migrationBuilder.CreateTable(
                name: "MissingPunch",
                schema: "att",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    MissingType = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DetectedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    Status = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, defaultValue: "Open", collation: "Latin1_General_100_BIN2"),
                    EscalatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MissingPunch", x => x.Id);
                    table.CheckConstraint("CK_MissingPunch_MissingType", "[MissingType] IN ('ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd')");
                    table.CheckConstraint("CK_MissingPunch_Status", "[Status] IN ('Open', 'ResolvedByPunch', 'ResolvedByCorrection')");
                });

            migrationBuilder.CreateTable(
                name: "RecalcQueue",
                schema: "att",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EnqueuedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    LockedUntilUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    Attempts = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecalcQueue", x => new { x.TenantId, x.EmployeeId, x.WorkdayDate })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_RecalcQueue_Attempts", "[Attempts] >= 0");
                });

            migrationBuilder.CreateTable(
                name: "WorkdayRecord",
                schema: "att",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Ordinal = table.Column<int>(type: "int", nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkSiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PayPeriodId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReferenceTimeZone = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    WorkMode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DayKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsHoliday = table.Column<bool>(type: "bit", nullable: false),
                    IsDesignatedToWork = table.Column<bool>(type: "bit", nullable: false),
                    WorkdayType = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ActualWorkdayType = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScheduleVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExpectedStartUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ExpectedEndOrdinaryUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    FirstClockInUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    LastClockOutUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ScheduledMinutes = table.Column<int>(type: "int", nullable: false),
                    GrossMinutes = table.Column<int>(type: "int", nullable: false),
                    ComputableBreakMinutes = table.Column<int>(type: "int", nullable: false),
                    NonComputableBreakMinutes = table.Column<int>(type: "int", nullable: false),
                    EarlyArrivalExcludedMinutes = table.Column<int>(type: "int", nullable: false),
                    EffectiveMinutes = table.Column<int>(type: "int", nullable: false),
                    ProvisionalMinutes = table.Column<int>(type: "int", nullable: false),
                    DisputedMinutes = table.Column<int>(type: "int", nullable: false),
                    LateMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    EarlyDepartureMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    PermissionMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    AbsenceMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    OrdinaryMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    ExcessOverAgreedMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    ExcessOverLegalMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    EmergencyMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    RestDayWorkMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    HolidayWorkMinutes = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    IsSundayWork = table.Column<bool>(type: "bit", nullable: false),
                    IsOpen = table.Column<bool>(type: "bit", nullable: false),
                    IsIncomplete = table.Column<bool>(type: "bit", nullable: false),
                    IsProvisional = table.Column<bool>(type: "bit", nullable: false),
                    IsCorrected = table.Column<bool>(type: "bit", nullable: false),
                    IsDisputed = table.Column<bool>(type: "bit", nullable: false),
                    IsPostClose = table.Column<bool>(type: "bit", nullable: false),
                    HasNoAgreement = table.Column<bool>(type: "bit", nullable: false),
                    IsExempt = table.Column<bool>(type: "bit", nullable: false),
                    AgreementVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LateArrivalNoticeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SegmentsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CalendarSplitJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PolicyVersionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CalculationVersion = table.Column<int>(type: "int", nullable: false),
                    RuleSetVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    LastRecalcReason = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CalculatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkdayRecord", x => new { x.TenantId, x.EmployeeId, x.WorkdayDate, x.Ordinal })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_WorkdayRecord_ActualWorkdayType", "[ActualWorkdayType] IN ('Day', 'Night', 'Mixed')");
                    table.CheckConstraint("CK_WorkdayRecord_CalculationVersion", "[CalculationVersion] >= 1");
                    table.CheckConstraint("CK_WorkdayRecord_CalendarSplitJson", "ISJSON([CalendarSplitJson]) = 1");
                    table.CheckConstraint("CK_WorkdayRecord_DayKind", "[DayKind] IN ('Workday', 'NonWorkingDay', 'RestDay', 'Holiday')");
                    table.CheckConstraint("CK_WorkdayRecord_DesignatedToWork", "[IsDesignatedToWork] = 0 OR [IsHoliday] = 1");
                    table.CheckConstraint("CK_WorkdayRecord_EffectiveMinutes", "[EffectiveMinutes] <= [GrossMinutes]");
                    table.CheckConstraint("CK_WorkdayRecord_Minutes", "[ScheduledMinutes] >= 0 AND [GrossMinutes] >= 0 AND [ComputableBreakMinutes] >= 0 AND [NonComputableBreakMinutes] >= 0 AND [EarlyArrivalExcludedMinutes] >= 0 AND [EffectiveMinutes] >= 0 AND [ProvisionalMinutes] >= 0 AND [DisputedMinutes] >= 0 AND [LateMinutes] >= 0 AND [EarlyDepartureMinutes] >= 0 AND [PermissionMinutes] >= 0 AND [AbsenceMinutes] >= 0 AND [OrdinaryMinutes] >= 0 AND [ExcessOverAgreedMinutes] >= 0 AND [ExcessOverLegalMinutes] >= 0 AND [EmergencyMinutes] >= 0 AND [RestDayWorkMinutes] >= 0 AND [HolidayWorkMinutes] >= 0");
                    table.CheckConstraint("CK_WorkdayRecord_Open", "[IsOpen] = 0 OR [FirstClockInUtc] IS NOT NULL");
                    table.CheckConstraint("CK_WorkdayRecord_Ordinal", "[Ordinal] >= 1");
                    table.CheckConstraint("CK_WorkdayRecord_PolicyVersionsJson", "ISJSON([PolicyVersionsJson]) = 1");
                    table.CheckConstraint("CK_WorkdayRecord_ProvisionalMinutes", "[ProvisionalMinutes] <= [EffectiveMinutes] AND [DisputedMinutes] <= [EffectiveMinutes]");
                    table.CheckConstraint("CK_WorkdayRecord_Revision", "[Revision] >= 1");
                    table.CheckConstraint("CK_WorkdayRecord_SegmentsJson", "ISJSON([SegmentsJson]) = 1");
                    table.CheckConstraint("CK_WorkdayRecord_WorkdayType", "[WorkdayType] IN ('Day', 'Night', 'Mixed')");
                    table.CheckConstraint("CK_WorkdayRecord_WorkMode", "[WorkMode] IN ('OnSite', 'Remote', 'Field')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_MissingPunch_Open",
                schema: "att",
                table: "MissingPunch",
                columns: new[] { "TenantId", "Status", "DetectedAtUtc" },
                filter: "[Status] = 'Open'");

            migrationBuilder.CreateIndex(
                name: "IX_RecalcQueue_TenantId_EnqueuedAtUtc",
                schema: "att",
                table: "RecalcQueue",
                columns: new[] { "TenantId", "EnqueuedAtUtc" })
                .Annotation("SqlServer:Include", new[] { "LockedUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkdayRecord_TenantId_WorkdayDate",
                schema: "att",
                table: "WorkdayRecord",
                columns: new[] { "TenantId", "WorkdayDate" })
                .Annotation("SqlServer:Include", new[] { "EmployeeId", "WorkSiteId", "IsOpen", "IsIncomplete", "LateMinutes" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MissingPunch",
                schema: "att");

            migrationBuilder.DropTable(
                name: "RecalcQueue",
                schema: "att");

            migrationBuilder.DropTable(
                name: "WorkdayRecord",
                schema: "att");
        }
    }
}
