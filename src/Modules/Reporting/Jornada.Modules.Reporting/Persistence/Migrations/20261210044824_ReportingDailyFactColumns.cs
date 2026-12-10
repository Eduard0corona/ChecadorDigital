using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jornada.Modules.Reporting.Persistence.Migrations
{
    /// <summary>
    /// BLK-F1-032 part 32b-3 (expand): the columns of <c>rep.DailyEmployeeFact</c> that the dashboards and reports of the block read (04 §2.2): the
    /// manager, the schedule and the expected start of the date, the standing before the agreement of register and the punches of the date by their
    /// status. All of them nullable and without backfill (S18): the code of the previous version keeps writing its rows while the migration runs, and a
    /// row written before says "sin dato" until its next write.
    /// </summary>
    internal partial class ReportingDailyFactColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AgreementStatus",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "varchar(24)",
                unicode: false,
                maxLength: 24,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<int>(
                name: "AgreementVersion",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExpectedStartLocalMinute",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpectedStartUtc",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "datetime2(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ManagerEmployeeId",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NoAgreement",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PunchByCorrectionCount",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PunchCount",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PunchInitialUnderReviewCount",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PunchInvalidatedCount",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PunchUnderReviewCount",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PunchValidCount",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegistrationGraceMinutes",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScheduleKind",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "varchar(8)",
                unicode: false,
                maxLength: 8,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<Guid>(
                name: "ScheduleTemplateId",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ShiftStartLocalMinute",
                schema: "rep",
                table: "DailyEmployeeFact",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_DailyEmployeeFact_AgreementStatus",
                schema: "rep",
                table: "DailyEmployeeFact",
                sql: "[AgreementStatus] IN ('Accepted', 'PendingReacceptance', 'WithoutAgreement', 'Declined')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DailyEmployeeFact_AgreementVersion",
                schema: "rep",
                table: "DailyEmployeeFact",
                sql: "[AgreementVersion] IS NULL OR ([AgreementVersion] >= 1 AND [AgreementStatus] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DailyEmployeeFact_ExpectedStart",
                schema: "rep",
                table: "DailyEmployeeFact",
                sql: "([ExpectedStartUtc] IS NULL AND [ExpectedStartLocalMinute] IS NULL) OR ([ExpectedStartUtc] IS NOT NULL AND [ExpectedStartLocalMinute] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DailyEmployeeFact_LocalMinutes",
                schema: "rep",
                table: "DailyEmployeeFact",
                sql: "[ShiftStartLocalMinute] BETWEEN 0 AND 1439 AND [ExpectedStartLocalMinute] BETWEEN 0 AND 1439");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DailyEmployeeFact_PunchCounts",
                schema: "rep",
                table: "DailyEmployeeFact",
                sql: "([PunchCount] IS NULL AND [PunchValidCount] IS NULL AND [PunchUnderReviewCount] IS NULL AND [PunchInitialUnderReviewCount] IS NULL AND [PunchInvalidatedCount] IS NULL AND [PunchByCorrectionCount] IS NULL) OR ([PunchCount] IS NOT NULL AND [PunchCount] >= 0 AND [PunchValidCount] IS NOT NULL AND [PunchValidCount] >= 0 AND [PunchUnderReviewCount] IS NOT NULL AND [PunchUnderReviewCount] >= 0 AND [PunchInitialUnderReviewCount] IS NOT NULL AND [PunchInitialUnderReviewCount] >= 0 AND [PunchInvalidatedCount] IS NOT NULL AND [PunchInvalidatedCount] >= 0 AND [PunchByCorrectionCount] IS NOT NULL AND [PunchByCorrectionCount] >= 0 AND [PunchValidCount] + [PunchUnderReviewCount] + [PunchInvalidatedCount] <= [PunchCount] AND [PunchInitialUnderReviewCount] <= [PunchCount] AND [PunchByCorrectionCount] <= [PunchCount])");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DailyEmployeeFact_RegistrationGraceMinutes",
                schema: "rep",
                table: "DailyEmployeeFact",
                sql: "[RegistrationGraceMinutes] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DailyEmployeeFact_ScheduleKind",
                schema: "rep",
                table: "DailyEmployeeFact",
                sql: "[ScheduleKind] IN ('Fixed', 'Rotating', 'Flexible', 'None')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_DailyEmployeeFact_AgreementStatus",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DailyEmployeeFact_AgreementVersion",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DailyEmployeeFact_ExpectedStart",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DailyEmployeeFact_LocalMinutes",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DailyEmployeeFact_PunchCounts",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DailyEmployeeFact_RegistrationGraceMinutes",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DailyEmployeeFact_ScheduleKind",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "AgreementStatus",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "AgreementVersion",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "ExpectedStartLocalMinute",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "ExpectedStartUtc",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "ManagerEmployeeId",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "NoAgreement",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "PunchByCorrectionCount",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "PunchCount",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "PunchInitialUnderReviewCount",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "PunchInvalidatedCount",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "PunchUnderReviewCount",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "PunchValidCount",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "RegistrationGraceMinutes",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "ScheduleKind",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "ScheduleTemplateId",
                schema: "rep",
                table: "DailyEmployeeFact");

            migrationBuilder.DropColumn(
                name: "ShiftStartLocalMinute",
                schema: "rep",
                table: "DailyEmployeeFact");
        }
    }
}
