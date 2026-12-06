using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Reporting.Persistence.Migrations
{
    /// <inheritdoc />
    internal partial class ReportingDailyFact : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "rep");

            migrationBuilder.CreateTable(
                name: "DailyEmployeeFact",
                schema: "rep",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkdayDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FactVersion = table.Column<int>(type: "int", nullable: false),
                    CalculationVersion = table.Column<int>(type: "int", nullable: true),
                    RuleSetVersion = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: true, collation: "Latin1_General_100_BIN2"),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    EmployerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkSiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DayKind = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsHoliday = table.Column<bool>(type: "bit", nullable: false),
                    DesignatedToWork = table.Column<bool>(type: "bit", nullable: false),
                    WorkdayType = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ActualWorkdayType = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ReferenceTimeZone = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    EffectiveWorkMode = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ScheduledMinutes = table.Column<int>(type: "int", nullable: false),
                    GrossMinutes = table.Column<int>(type: "int", nullable: false),
                    ComputableBreakMinutes = table.Column<int>(type: "int", nullable: false),
                    NonComputableBreakMinutes = table.Column<int>(type: "int", nullable: false),
                    EarlyArrivalExcludedMinutes = table.Column<int>(type: "int", nullable: false),
                    EffectiveMinutes = table.Column<int>(type: "int", nullable: false),
                    ProvisionalMinutes = table.Column<int>(type: "int", nullable: false),
                    DisputedMinutes = table.Column<int>(type: "int", nullable: false),
                    IsOpen = table.Column<bool>(type: "bit", nullable: false),
                    IsIncomplete = table.Column<bool>(type: "bit", nullable: false),
                    IsProvisional = table.Column<bool>(type: "bit", nullable: false),
                    IsCorrected = table.Column<bool>(type: "bit", nullable: false),
                    IsDisputed = table.Column<bool>(type: "bit", nullable: false),
                    IsPostClose = table.Column<bool>(type: "bit", nullable: false),
                    WorkdayCount = table.Column<int>(type: "int", nullable: false),
                    MissingPunchOpenCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyEmployeeFact", x => new { x.TenantId, x.WorkdayDate, x.EmployeeId })
                        .Annotation("SqlServer:Clustered", true);
                    table.CheckConstraint("CK_DailyEmployeeFact_ActualWorkdayType", "[ActualWorkdayType] IN ('Day', 'Night', 'Mixed')");
                    table.CheckConstraint("CK_DailyEmployeeFact_CalculationVersion", "[CalculationVersion] >= 1");
                    table.CheckConstraint("CK_DailyEmployeeFact_Counts", "[WorkdayCount] >= 0 AND [MissingPunchOpenCount] >= 0");
                    table.CheckConstraint("CK_DailyEmployeeFact_DayKind", "[DayKind] IN ('Workday', 'NonWorkingDay', 'RestDay', 'Holiday')");
                    table.CheckConstraint("CK_DailyEmployeeFact_DesignatedToWork", "[DesignatedToWork] = 0 OR [IsHoliday] = 1");
                    table.CheckConstraint("CK_DailyEmployeeFact_EffectiveMinutes", "[EffectiveMinutes] <= [GrossMinutes]");
                    table.CheckConstraint("CK_DailyEmployeeFact_EffectiveWorkMode", "[EffectiveWorkMode] IN ('OnSite', 'Remote', 'Field')");
                    table.CheckConstraint("CK_DailyEmployeeFact_FactVersion", "[FactVersion] >= 1");
                    table.CheckConstraint("CK_DailyEmployeeFact_Minutes", "[ScheduledMinutes] >= 0 AND [GrossMinutes] >= 0 AND [ComputableBreakMinutes] >= 0 AND [NonComputableBreakMinutes] >= 0 AND [EarlyArrivalExcludedMinutes] >= 0 AND [EffectiveMinutes] >= 0 AND [ProvisionalMinutes] >= 0 AND [DisputedMinutes] >= 0");
                    table.CheckConstraint("CK_DailyEmployeeFact_ProvisionalMinutes", "[ProvisionalMinutes] <= [EffectiveMinutes] AND [DisputedMinutes] <= [EffectiveMinutes]");
                    table.CheckConstraint("CK_DailyEmployeeFact_Workdays", "([WorkdayCount] >= 1 AND [CalculationVersion] IS NOT NULL AND [RuleSetVersion] IS NOT NULL AND [WorkdayType] IS NOT NULL AND [ActualWorkdayType] IS NOT NULL) OR ([WorkdayCount] = 0 AND [CalculationVersion] IS NULL AND [RuleSetVersion] IS NULL AND [WorkdayType] IS NULL AND [ActualWorkdayType] IS NULL AND [GrossMinutes] = 0 AND [IsOpen] = 0 AND [IsIncomplete] = 0 AND [IsProvisional] = 0 AND [MissingPunchOpenCount] = 0)");
                    table.CheckConstraint("CK_DailyEmployeeFact_WorkdayType", "[WorkdayType] IN ('Day', 'Night', 'Mixed')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_DailyEmployeeFact_TenantId_EmployeeId_WorkdayDate",
                schema: "rep",
                table: "DailyEmployeeFact",
                columns: new[] { "TenantId", "EmployeeId", "WorkdayDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DailyEmployeeFact",
                schema: "rep");
        }
    }
}
