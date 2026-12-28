using System.Text.Json;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Domain.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The recalculation of the workdays of a date (05 §11.2, RN-223; BLK-F1-017 part 17c-1) over SQL Server, with the inputs of the other modules given
/// through their contracts: the first one keeps the workday and publishes <see cref="WorkdayRecalculatedV1"/> with the commit, one with the same inputs
/// writes and publishes nothing, a change takes the next revision and a date whose worker is no longer placed on it is left without workdays; each tenant
/// recalculates only its own rows (SEC-002). Since BLK-F1-020 part 20h, the workday keeps the version of the agreement of register in force at its first
/// punch (RN-168), and carries <c>NoAgreement</c> only without one. Since BLK-F2-003 part 3j, it writes the minutes of a rest day and of a holiday of
/// RN-049.
/// </summary>
public sealed class RecalculateWorkdayTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_223_a_date_is_written_and_published_only_when_its_workdays_change()
    {
        var world = new WorkdayWorld();
        await using var database = await CreateAsync(world);

        // 09:00 to 18:00 without punching the meal, which is deducted (RN-026): 8 effective hours.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(20, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));

        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        row.ShouldSatisfyAllConditions(
            () => row.Ordinal.ShouldBe(1),
            () => row.Revision.ShouldBe(1),
            () => row.LastRecalcReason.ShouldBe("PunchRecorded"),
            () => row.CalculatedAtUtc.ShouldBe(At(20, 0).ToDateTimeUtc()),
            () => (row.EmployerId, row.WorkSiteId, row.DepartmentId).ShouldBe((Employer, Site, (Guid?)Department)),
            () => row.ScheduleVersionId.ShouldBe(ScheduleVersion),
            () => (row.GrossMinutes, row.NonComputableBreakMinutes, row.EffectiveMinutes).ShouldBe((540, 60, 480)),
            () => (row.IsOpen, row.IsIncomplete, row.HasNoAgreement).ShouldBe((false, false, true)),
            () => row.CalendarSplitJson.ShouldBe("""[{"date":"2027-03-10","minutes":480}]"""),
            () => row.CalculationVersion.ShouldBe(WorkdayRecords.CalculationVersion),
            () => row.RuleSetVersion.Length.ShouldBe(32));
        (await EventsAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, 1, (int)WorkdayStates.NoAgreement)]);

        // The same inputs later: nothing is written (not even the instant) and nothing is published.
        world.Now = At(22, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PolicyChanged")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: false));
        var same = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (same.Revision, same.LastRecalcReason, same.CalculatedAtUtc).ShouldBe((1, "PunchRecorded", At(20, 0).ToDateTimeUtc()));
        same.RowVersion.ShouldBe(row.RowVersion, "the row was not written");
        (await EventsAsync(database)).Count.ShouldBe(1);

        // A later exit changes the workday: the next revision, with its reason and its instant.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 19)];
        world.Now = At(23, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected")).ShouldBe(new RecalculatedWorkday(2, 1, Changed: true));
        var changed = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (changed.Revision, changed.LastRecalcReason, changed.CalculatedAtUtc, changed.EffectiveMinutes).ShouldBe((2, "PunchCorrected", At(23, 0).ToDateTimeUtc(), 540));
        (await EventsAsync(database)).Last().ShouldBe((TestDatabase.TenantA.Value, 2, (int)WorkdayStates.NoAgreement));

        // The worker is no longer placed on the date: it is left without workdays, and the event says so with revision 0 and no flags.
        world.Placed = false;
        (await RecalculateAsync(database, TestDatabase.TenantA, "EmployeeChanged")).ShouldBe(new RecalculatedWorkday(0, 0, Changed: true));
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EventsAsync(database)).Last().ShouldBe((TestDatabase.TenantA.Value, 0, (int)WorkdayStates.None));

        (await RecalculateAsync(database, TestDatabase.TenantA, "EmployeeChanged")).ShouldBe(new RecalculatedWorkday(0, 0, Changed: false));
        (await EventsAsync(database)).Count.ShouldBe(3);

        // Placed again: the date has workdays again, from revision 1 (no row keeps the last one).
        world.Placed = true;
        (await RecalculateAsync(database, TestDatabase.TenantA, "EmployeeChanged")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
    }

    [Fact]
    public async Task RN_168_the_workday_keeps_the_version_accepted_before_its_first_punch_and_an_acceptance_after_it_is_a_change_only_when_recalculated()
    {
        var v1 = Guid.Parse("0199c000-0000-7000-8000-0000000001a1");
        var v2 = Guid.Parse("0199c000-0000-7000-8000-0000000001a2");
        var world = new WorkdayWorld
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)],
            Now = At(20, 0),

            // v1 accepted the day before; v2 accepted at 09:30, after the first punch of the workday: the workday stays tied to v1.
            Agreement = new AgreementAcceptanceHistory([new(v1, 1, At(9, 0) - Duration.FromDays(1)), new(v2, 2, At(9, 30))]),
        };
        await using var database = await CreateAsync(world);

        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (row.AgreementVersionId, row.HasNoAgreement).ShouldBe(((Guid?)v1, false));
        (await EventsAsync(database)).ShouldBe([(TestDatabase.TenantA.Value, 1, (int)WorkdayStates.None)]);

        // Without any acceptance (the history read before it committed, say), the workday has no agreement; once it is there, the recalculation that the
        // acceptance queues ties it and takes the next revision.
        world.Agreement = AgreementAcceptanceHistory.None;
        world.Now = At(21, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(2, 1, Changed: true));
        var without = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (without.AgreementVersionId, without.HasNoAgreement).ShouldBe(((Guid?)null, true));

        world.Agreement = new AgreementAcceptanceHistory([new(v1, 1, At(8, 59))]);
        world.Now = At(22, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, AgreementAcceptedConsumer.Reason)).ShouldBe(new RecalculatedWorkday(3, 1, Changed: true));
        var tied = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (tied.AgreementVersionId, tied.HasNoAgreement, tied.LastRecalcReason).ShouldBe(((Guid?)v1, false, AgreementAcceptedConsumer.Reason));
        (await EventsAsync(database)).Select(static e => e.Flags).ShouldBe([(int)WorkdayStates.None, (int)WorkdayStates.NoAgreement, (int)WorkdayStates.None]);
    }

    [Fact]
    public async Task SEC_002_the_recalculation_of_a_tenant_neither_sees_nor_touches_the_workdays_of_another()
    {
        var world = new WorkdayWorld
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)],
            Now = At(20, 0),
        };
        await using var database = await CreateAsync(world);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));

        // The same worker and date in another tenant: it does not see the row of the first one, so it writes its own (were it to see it, nothing would
        // change); leaving it without workdays deletes only its own.
        world.Now = At(21, 0);
        (await RecalculateAsync(database, TestDatabase.TenantB, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
        world.Placed = false;
        (await RecalculateAsync(database, TestDatabase.TenantB, "EmployeeChanged")).ShouldBe(new RecalculatedWorkday(0, 0, Changed: true));

        (await RowsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (row.TenantId, row.Revision, row.CalculatedAtUtc).ShouldBe((TestDatabase.TenantA, 1, At(20, 0).ToDateTimeUtc()));
        (await EventsAsync(database)).ShouldBe([
            (TestDatabase.TenantA.Value, 1, (int)WorkdayStates.NoAgreement),
            (TestDatabase.TenantB.Value, 1, (int)WorkdayStates.NoAgreement),
            (TestDatabase.TenantB.Value, 0, (int)WorkdayStates.None),
        ]);
    }

    [Fact]
    public async Task RN_049_the_minutes_of_a_rest_day_and_of_a_holiday_are_written_by_the_recalculation_of_each_tenant_and_refresh_a_row_of_an_older_version()
    {
        // Wednesday 10 March is the weekly rest of Ana (a rotation that rests on it), without hours: 09:00 to 18:00 is 9 h worked, all of it effective,
        // and L_d of a day workday is 8 h (BLK-F2-003 part 3j).
        var world = new WorkdayWorld
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)],
            Now = At(20, 0),
            Calendar = (DayKind.RestDay, false, false),
            WithHours = false,
        };
        await using var database = await CreateAsync(world);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
        var rest = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (rest.DayKind, rest.EffectiveMinutes, rest.RestDayWorkMinutes, rest.HolidayWorkMinutes, rest.IsSundayWork).ShouldBe(("RestDay", 540, 480, 0, false));
        rest.CalculationVersion.ShouldBe(WorkdayRecords.CalculationVersion);

        // The same worker and date in tenant B, where the date is a holiday without designation: B writes its own row and does not see or touch A's.
        world.Calendar = (DayKind.Holiday, true, false);
        world.Now = At(21, 0);
        (await RecalculateAsync(database, TestDatabase.TenantB, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
        var holiday = (await RowsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (holiday.TenantId, holiday.DayKind, holiday.IsHoliday, holiday.RestDayWorkMinutes, holiday.HolidayWorkMinutes)
            .ShouldBe((TestDatabase.TenantB, "Holiday", true, 0, 480));
        var untouched = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (untouched.Revision, untouched.DayKind, untouched.RestDayWorkMinutes, untouched.HolidayWorkMinutes).ShouldBe((1, "RestDay", 480, 0));

        // The export of each tenant reads its own minutes (BLK-F1-029).
        var dates = new DateInterval(Wednesday, Wednesday);
        (await WorkdaysForExportAsync(database, TestDatabase.TenantA, dates)).Select(static workday => (workday.RestDayWorkMinutes, workday.HolidayWorkMinutes))
            .ShouldBe([(480, 0)]);
        (await WorkdaysForExportAsync(database, TestDatabase.TenantB, dates)).Select(static workday => (workday.RestDayWorkMinutes, workday.HolidayWorkMinutes))
            .ShouldBe([(0, 480)]);

        // A row of B as the calculation of version 2 wrote it, before part 3j: without the minutes of the holiday. The next recalculation of its date
        // writes them and its version, though no input changed (SUPUESTO 104 of the note), and then nothing changes any more (RN-223).
        await using (var connection = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE att.WorkdayRecord SET CalculationVersion = 2, HolidayWorkMinutes = 0;")).ShouldBe(1);
        }

        world.Now = At(22, 0);
        (await RecalculateAsync(database, TestDatabase.TenantB, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(2, 1, Changed: true));
        var refreshed = (await RowsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (refreshed.Revision, refreshed.CalculationVersion, refreshed.HolidayWorkMinutes).ShouldBe((2, WorkdayRecords.CalculationVersion, 480));
        (await RecalculateAsync(database, TestDatabase.TenantB, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(2, 1, Changed: false));
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Revision.ShouldBe(1, "the row of A was never touched");
        (await EventsAsync(database)).ShouldBe([
            (TestDatabase.TenantA.Value, 1, (int)WorkdayStates.NoAgreement),
            (TestDatabase.TenantB.Value, 1, (int)WorkdayStates.NoAgreement),
            (TestDatabase.TenantB.Value, 2, (int)WorkdayStates.NoAgreement),
        ]);
    }

    [Fact]
    public async Task RF_AUT_002_a_workday_for_the_export_is_what_the_calculation_recorded_by_date_and_place_with_its_punches_and_only_in_its_tenant()
    {
        var world = new WorkdayWorld
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)],
            Now = At(20, 0),
        };
        await using var database = await CreateAsync(world);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();

        // A second workday of the date, still open, on a holiday it was not designated to work and with minutes already classified, and workdays the day
        // before and two days after, with segments as the calculation writes them (an object, here without punches): rows as the schema admits them,
        // beside the one the calculation wrote. Each field of the open workday has a value of its own, other than those of the calculated one, so that
        // two fields crossed in the positional constructor of the export fail here.
        var entry = Guid.CreateVersion7();
        var invalidated = Guid.CreateVersion7();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            var ana = ("EmployeeId", $"'{Ana.Value}'");
            foreach (var statement in new[]
            {
                AttendanceSchemaTests.Workday(
                    2, ana, ("IsOpen", "1"), ("FirstClockInUtc", "'2027-03-11T04:00:00'"), ("LastClockOutUtc", "NULL"), ("OrdinaryMinutes", "420"),
                    ("ExcessOverAgreedMinutes", "45"), ("ExcessOverLegalMinutes", "15"), ("HasNoAgreement", "0"), ("IsExempt", "1"),
                    ("IsHoliday", "1"), ("IsDesignatedToWork", "0"), ("ScheduledMinutes", "470"), ("GrossMinutes", "530"), ("EffectiveMinutes", "500"),
                    ("ComputableBreakMinutes", "13"), ("NonComputableBreakMinutes", "17"), ("ProvisionalMinutes", "7"), ("DisputedMinutes", "11"),
                    ("RestDayWorkMinutes", "3"), ("HolidayWorkMinutes", "5"), ("UnclassifiedBreakMinutes", "9"), ("IsUnclassifiedBreakPending", "1"),
                    ("SegmentsJson", $$"""N'{"punches":["{{entry}}"],"invalidated":["{{invalidated}}"]}'""")),
                AttendanceSchemaTests.Workday(1, ana, ("WorkdayDate", "'2027-03-09'"), ("SegmentsJson", "N'{}'")),
                AttendanceSchemaTests.Workday(1, ana, ("WorkdayDate", "'2027-03-12'"), ("SegmentsJson", "N'{}'")),
            })
            {
                (await AppendOnlyTests.ExecuteAsync(connection, statement)).ShouldBe(1);
            }
        }

        var workdays = await WorkdaysForExportAsync(database, TestDatabase.TenantA, new DateInterval(Wednesday, Wednesday.PlusDays(1)));

        workdays.Select(static workday => (workday.Date, workday.Ordinal)).ShouldBe([(Wednesday, 1), (Wednesday, 2)], "the dates asked, by date and place");
        var calculated = workdays[0];
        calculated.ShouldSatisfyAllConditions(
            () => (calculated.EmployerId, calculated.WorkSiteId, calculated.ReferenceTimeZone).ShouldBe((Employer, Site, row.ReferenceTimeZone)),
            () => (calculated.WorkMode, calculated.DayKind, calculated.WorkdayType).ShouldBe((row.WorkMode, row.DayKind, row.WorkdayType)),
            () => (calculated.IsHoliday, calculated.DesignatedToWork).ShouldBe((false, false)),
            () => calculated.Start.ShouldBe(At(9, 0)),
            () => calculated.End.ShouldBe(At(18, 0)),
            () => (calculated.ScheduledMinutes, calculated.GrossMinutes, calculated.EffectiveMinutes).ShouldBe((row.ScheduledMinutes, 540, 480)),
            () => (calculated.ComputableBreakMinutes, calculated.NonComputableBreakMinutes).ShouldBe((0, 60)),
            () => (calculated.ProvisionalMinutes, calculated.DisputedMinutes).ShouldBe((0, 0)),
            () => calculated.UnclassifiedBreakMinutes.ShouldBe(0, "version 5 knows there is no break without its type"),
            () => calculated.Flags.ShouldBe(WorkdayStates.NoAgreement),
            () => (calculated.CalculationVersion, calculated.RuleSetVersion).ShouldBe((WorkdayRecords.CalculationVersion, row.RuleSetVersion)),
            () => calculated.PunchIds.ShouldBe([ClockIn, ClockOut], "the punches the calculation put in the workday, for punch.workdayDate"));

        var open = workdays[1];
        open.ShouldSatisfyAllConditions(
            () => open.Start.ShouldBe(Instant.FromUtc(2027, 3, 11, 4, 0)),
            () => open.End.ShouldBeNull("an open workday has no end: an exit is never estimated"),
            () => (open.IsHoliday, open.DesignatedToWork).ShouldBe((true, false)),
            () => (open.ScheduledMinutes, open.GrossMinutes, open.EffectiveMinutes).ShouldBe((470, 530, 500)),
            () => (open.ComputableBreakMinutes, open.NonComputableBreakMinutes).ShouldBe((13, 17)),
            () => (open.ProvisionalMinutes, open.DisputedMinutes).ShouldBe((7, 11)),
            () => (open.OrdinaryMinutes, open.ExcessOverAgreedMinutes, open.ExcessOverLegalMinutes).ShouldBe((420, 45, 15)),
            () => (open.RestDayWorkMinutes, open.HolidayWorkMinutes).ShouldBe((3, 5)),
            () => open.Flags.ShouldBe(WorkdayStates.Open | WorkdayStates.Exempt, "a row of an older version never carries UnclassifiedBreakPending"),
            () => open.UnclassifiedBreakMinutes.ShouldBeNull("unknown in a row of an older version, whatever the column keeps"),
            () => open.PunchIds.ShouldBe([entry, invalidated], "the invalidated punches keep their workday too"));

        // Both ends of the dates asked are included: a single day is its first and its last, and a range that starts the day after the date ends on the
        // day of the later workday.
        (await WorkdaysForExportAsync(database, TestDatabase.TenantA, new DateInterval(Wednesday.PlusDays(-1), Wednesday.PlusDays(-1))))
            .Select(static workday => (workday.Date, workday.Ordinal)).ShouldBe([(Wednesday.PlusDays(-1), 1)], "a single day");
        (await WorkdaysForExportAsync(database, TestDatabase.TenantA, new DateInterval(Wednesday.PlusDays(1), Wednesday.PlusDays(2))))
            .Select(static workday => (workday.Date, workday.Ordinal)).ShouldBe([(Wednesday.PlusDays(2), 1)], "the last day of the range");
        (await WorkdaysForExportAsync(database, TestDatabase.TenantA, new DateInterval(Wednesday.PlusDays(3), Wednesday.PlusDays(9)))).ShouldBeEmpty();
        (await WorkdaysForExportAsync(database, TestDatabase.TenantB, new DateInterval(Wednesday, Wednesday.PlusDays(2)))).ShouldBeEmpty("another tenant");
    }

    [Fact]
    public async Task RF_AUT_002_a_new_export_of_JORNADA_PROPIA_v1_says_UnclassifiedBreakPending_in_its_flags_only_for_a_workday_of_version_5()
    {
        // RN-026 "Pausa sin clasificar" (BLK-F1-016 16b; review of PR #571, answer 6): «Señales» of the published template v1 is the extensible list of the
        // flags of a workday. Rows of versions 3 and 4 keep what a version 5 left in the columns (expand, a downgrade) and never say the new cause; a known
        // workday of version 5 says it with its minutes, and also with 0 (an open break). The template and its layout do not change.
        await using var database = await CreateAsync(new WorkdayWorld { Punches = [], Now = At(20, 0) });
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            foreach (var (date, version, minutes) in new[] { ("2027-03-08", 3, 30), ("2027-03-09", 4, 30), ("2027-03-10", 5, 30), ("2027-03-11", 5, 0) })
            {
                (await AppendOnlyTests.ExecuteAsync(connection, AttendanceSchemaTests.Workday(
                    1, ("EmployeeId", $"'{Ana.Value}'"), ("WorkdayDate", $"'{date}'"), ("HasNoAgreement", "0"), ("IsProvisional", "1"),
                    ("IsUnclassifiedBreakPending", "1"), ("UnclassifiedBreakMinutes", $"{minutes}"), ("CalculationVersion", $"{version}"),
                    ("SegmentsJson", "N'{}'")))).ShouldBe(1);
            }
        }

        var workdays = await WorkdaysForExportAsync(database, TestDatabase.TenantA, new DateInterval(new LocalDate(2027, 3, 8), new LocalDate(2027, 3, 11)));
        var (headers, rows) = await ExportV1Async(workdays);

        rows.Select(row => row[Array.IndexOf(headers, "Señales")]).ShouldBe(
            ["Provisional", "Provisional", "Provisional|UnclassifiedBreakPending", "Provisional|UnclassifiedBreakPending"],
            "versions 3 and 4 never say the cause, whatever their columns keep; version 5 says it, with 30 minutes and with 0");
        workdays.Select(static workday => workday.UnclassifiedBreakMinutes).ShouldBe([null, null, 30, 0]);
    }

    [Fact]
    public async Task RN_031_a_punch_out_of_sequence_keeps_the_stored_workday_provisional_with_no_minute_of_its_own_until_the_order_is_restored_and_its_signal_stays()
    {
        // #572 §6 a, d and e (review of #572, answer 3), from the calculation over SQL Server: the entry at 09:00, the end of a break at 12:00 that never
        // started and the exit at 18:00, all valid, with the agreement accepted the day before. RN-022 keeps the end of the break and does not pair it, so
        // the only cause of Provisional is its sequence (RN-031); the meal of 14:00–15:00 of the shift is deducted as without it (RN-026): 480 effective.
        var stray = Guid.Parse("0199c000-0000-7000-8000-000000000105");
        var late = Guid.Parse("0199c000-0000-7000-8000-000000000106");
        var (entry, end, exit) = (Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(stray, PunchTypeCode.BreakEnd, 12), Punch(ClockOut, PunchTypeCode.ClockOut, 18));
        var world = new WorkdayWorld
        {
            Punches = [entry, end, exit],
            Now = At(20, 0),
            Agreement = new AgreementAcceptanceHistory([new(Guid.Parse("0199c000-0000-7000-8000-0000000001a1"), 1, At(9, 0) - Duration.FromDays(1))]),
        };
        await using var database = await CreateAsync(world);
        var signal = new AddRiskSignalV1(stray, SignalCode.OutOfSequence, SignalSeverityCode.Medium);

        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).ShouldBe(new RecalculatedWorkday(1, 1, Changed: true));
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        Causes(row).ShouldBe((true, false, 0, (int?)0, 480), "Provisional by its sequence alone, with no minute of its own and none discounted");
        (row.GrossMinutes, row.NonComputableBreakMinutes, row.IsIncomplete, row.HasNoAgreement).ShouldBe((540, 60, false, false));
        Anomalies(row).ShouldBe([("OutOfSequence", stray)]);
        (await SignalsAsync(database)).ShouldBe([signal]);
        (await RecalculatedFlagsAsync(database)).ShouldBe([(int)WorkdayStates.Provisional]);

        // A new export of JORNADA-PROPIA v1 takes the workday as the calculation wrote it: «Señales» says Provisional and never the cause of a break,
        // with its minutes whole.
        var (headers, rows) = await ExportV1Async(await WorkdaysForExportAsync(database, TestDatabase.TenantA, new DateInterval(Wednesday, Wednesday)));
        var exported = rows.ShouldHaveSingleItem();
        (exported[Array.IndexOf(headers, "Señales")], exported[Array.IndexOf(headers, "Minutos efectivos")], exported[Array.IndexOf(headers, "Sin convenio aceptado")])
            .ShouldBe(("Provisional", "480", "No"));

        // TimeTracking sends the end of the break "en revisión" with the signal (D18), and then a reviewer validates it: in no segment, it adds no minute
        // either way, and validating it does not restore the order, so the cause stays. Each recalculation sends the punch again (BLK-F1-018 part 18e).
        foreach (var (status, hour) in new[] { (PunchStatusCode.UnderReview, 21), (PunchStatusCode.Valid, 22) })
        {
            world.Punches = [entry, end with { Status = status }, exit];
            world.Now = At(hour, 0);
            await RecalculateAsync(database, TestDatabase.TenantA, "PunchStatusChanged");
            var same = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
            Causes(same).ShouldBe((true, false, 0, (int?)0, 480), $"{status}: the order is still broken");
            Anomalies(same).ShouldBe([("OutOfSequence", stray)]);
        }

        (await SignalsAsync(database)).ShouldBe([signal, signal, signal]);

        // The start of the break, recorded offline at 11:00 without its type, arrives: the order is restored and the recalculation takes away the cause of
        // sequence alone. The break without its type keeps its own (RN-026 "Pausa sin clasificar"): its 60 minutes, provisional, and not deducted. No
        // signal is sent for the end of the break, and none is taken back: the outbox keeps the three and has no other command.
        world.Punches = [entry, new(late, PunchTypeCode.BreakStart, At(11, 0), At(23, 0), PunchStatusCode.Valid, false, false, null), end, exit];
        world.Now = At(23, 0);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded")).Changed.ShouldBeTrue();
        var restored = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        Causes(restored).ShouldBe((true, true, 60, (int?)60, 480));
        Anomalies(restored).ShouldBeEmpty();
        (await SignalsAsync(database)).ShouldBe([signal, signal, signal], "the signal of D35 is history: it is neither sent again nor withdrawn");
        (await PunchPipelineTests.EventsAsync(database)).Select(static message => message.Type).Distinct().Order()
            .ShouldBe([nameof(AddRiskSignalV1), nameof(WorkdayRecalculatedV1)]);

        // HR gives the break its type, Meal (a correction, a new fact that recalculates the date: RN-026, RN-223): no cause is left. The break is the meal
        // of the shift taken early and deducted once (RN-026), so W_d is still 480.
        world.Punches = [entry, new(late, PunchTypeCode.BreakStart, At(11, 0), At(23, 0), PunchStatusCode.Valid, true, false, PunchBreakTypeCode.Meal), end, exit];
        world.Now = At(23, 30);
        (await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected")).Changed.ShouldBeTrue();
        var classified = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        Causes(classified).ShouldBe((false, false, 0, (int?)0, 480));
        (classified.IsCorrected, classified.NonComputableBreakMinutes).ShouldBe((true, 60));
        (await SignalsAsync(database)).Count.ShouldBe(3);
        (await RecalculatedFlagsAsync(database)).ShouldBe(
            [(int)WorkdayStates.Provisional, (int)(WorkdayStates.Provisional | WorkdayStates.UnclassifiedBreakPending), (int)WorkdayStates.Corrected]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Corrección")]
    [InlineData("Punch Recorded")]
    [InlineData("ThisReasonIsLongerThanTheFortyEightCharactersOfIt")]
    public async Task A_reason_that_is_not_a_code_of_its_column_is_rejected_and_nothing_is_written(string reason)
    {
        var world = new WorkdayWorld
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)],
            Now = At(20, 0),
        };
        await using var database = await CreateAsync(world);

        var result = await SendAsync(database, TestDatabase.TenantA, reason);

        result.IsSuccess.ShouldBeFalse();
        result.Error!.Code.ShouldBe(ErrorCodes.ValidationFailed);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await EventsAsync(database)).ShouldBeEmpty();
    }

    /// <summary>The causes of <c>IsProvisional</c> a row keeps (RN-031) and its <c>W_d</c>.</summary>
    private static (bool Provisional, bool UnclassifiedBreakPending, int ProvisionalMinutes, int? UnclassifiedBreakMinutes, int Effective) Causes(WorkdayRecord row) =>
        (row.IsProvisional, row.IsUnclassifiedBreakPending, row.ProvisionalMinutes, row.UnclassifiedBreakMinutes, row.EffectiveMinutes);

    /// <summary>The code and the punch of each anomaly of <c>SegmentsJson</c>, in order.</summary>
    private static List<(string Code, Guid Punch)> Anomalies(WorkdayRecord row)
    {
        using var segments = JsonDocument.Parse(row.SegmentsJson);
        return [.. segments.RootElement.GetProperty("anomalies").EnumerateArray()
            .Select(static anomaly => (anomaly.GetProperty("code").GetString()!, anomaly.GetProperty("punchId").GetGuid()))];
    }

    /// <summary>The <see cref="AddRiskSignalV1"/> of the outbox, in the order they were added.</summary>
    private static async Task<List<AddRiskSignalV1>> SignalsAsync(TestDatabase database) =>
        [.. (await PunchPipelineTests.EventsAsync(database)).Where(static message => message.Type == nameof(AddRiskSignalV1))
            .Select(PunchPipelineTests.Read<AddRiskSignalV1>)];

    /// <summary>The flags of each <see cref="WorkdayRecalculatedV1"/> of the outbox, in the order they were added.</summary>
    private static async Task<List<int>> RecalculatedFlagsAsync(TestDatabase database) =>
        [.. (await PunchPipelineTests.EventsAsync(database)).Where(static message => message.Type == nameof(WorkdayRecalculatedV1))
            .Select(static message => (int)PunchPipelineTests.Read<WorkdayRecalculatedV1>(message).Flags)];

    /// <summary>
    /// A new export of <paramref name="workdays"/> with the file «jornadas» of the published template JORNADA-PROPIA v1, read from its seed: its headers,
    /// checked to be the layout of version 1 as published, and the cells of each row.
    /// </summary>
    private static async Task<(string[] Headers, List<string[]> Rows)> ExportV1Async(IReadOnlyList<WorkdayForExport> workdays)
    {
        var seed = File.ReadAllText(Path.Combine(RepoRoot(), "db", "seed", "plat", "020_authority_export_templates.sql"));
        var start = seed.IndexOf("DECLARE @Definition nvarchar(max) = N'", StringComparison.Ordinal) + "DECLARE @Definition nvarchar(max) = N'".Length;
        var file = ExportTemplateParser.Parse(seed[start..seed.IndexOf("';\n", start, StringComparison.Ordinal)], out _).ShouldNotBeNull()
            .Files.Single(static each => each.Name == "jornadas");
        var party = new ExportRowParty(new EmployerProfile(Employer, "Comercial del Norte SA de CV", "CNO010101AB1", []), Site, null, "001", "Ana Torres");
        using var output = new MemoryStream();
        await CsvExportWriter.WriteAsync(
            output,
            ExportLayout.For(file, includeSensitive: false),
            workdays.Select(workday => (IExportRow)new WorkdayExportRow(party, workday, DateTimeZone.Utc, DateTimeZone.Utc)).ToAsyncEnumerable(),
            Token);

        var lines = System.Text.Encoding.UTF8.GetString(output.ToArray()).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var headers = lines[0].Split(',');
        headers.ShouldBe(file.Columns.Select(static column => column.Header), "the layout of version 1, as published");
        headers.Length.ShouldBe(27);
        return (headers, [.. lines.Skip(1).Select(static line => line.Split(','))]);

        static string RepoRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new InvalidOperationException("The repository root (Jornada.slnx) is not above the test output.");
        }
    }

    private Task<TestDatabase> CreateAsync(WorkdayWorld world) => TestDatabase.CreateAsync(sql, withAttendance: true, withOutbox: true, configure: services =>
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddAttendanceModule();
        services.AddUnusedWorkdayReadServices();
        world.Register(services);
    });

    private static async Task<RecalculatedWorkday> RecalculateAsync(TestDatabase database, TenantId tenant, string reason)
    {
        var result = await SendAsync(database, tenant, reason);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
        return result.Value;
    }

    private static async Task<Result<RecalculatedWorkday>> SendAsync(TestDatabase database, TenantId tenant, string reason)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, reason), Token);
    }

    private static async Task<IReadOnlyList<WorkdayForExport>> WorkdaysForExportAsync(TestDatabase database, TenantId tenant, DateInterval dates)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAttendanceQueries>().GetWorkdaysForExportAsync(Ana, dates, Token);
    }

    private static async Task<List<WorkdayRecord>> RowsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().WorkdayRecords.AsNoTracking().OrderBy(static row => row.Ordinal).ToListAsync(Token);
    }

    /// <summary>The tenant, the revision and the flags of each <see cref="WorkdayRecalculatedV1"/> in the outbox, in the order they were added.</summary>
    private static async Task<List<(Guid Tenant, int Revision, int Flags)>> EventsAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        var messages = await context.Messages.AsNoTracking().OrderBy(static m => m.Id).ToListAsync(Token);
        return [.. messages.Select(static message =>
        {
            message.Type.ShouldBe(nameof(WorkdayRecalculatedV1));
            using var payload = JsonDocument.Parse(message.PayloadJson);
            payload.RootElement.GetProperty("employeeId").GetGuid().ShouldBe(Ana.Value);
            payload.RootElement.GetProperty("workdayDate").GetString().ShouldBe("2027-03-10");
            return (message.TenantId, payload.RootElement.GetProperty("revision").GetInt32(), payload.RootElement.GetProperty("flags").GetInt32());
        })];
    }
}
