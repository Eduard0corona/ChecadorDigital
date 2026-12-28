using System.Text.Json;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The row of <c>att.WorkdayRecord</c> of a calculated workday (BLK-F1-017 part 17c-1, <see cref="WorkdayRecords"/>): the values of the engine, the
/// dimensions of the worker, the segments and anomalies, the split by calendar date (RN-049) and the values used with their version (RN-222).
/// </summary>
public sealed class WorkdayRecordsTests
{
    private const string Monday = "2027-03-08";

    private static readonly Instant Later = Instant.FromUtc(2027, 3, 20, 0, 0);

    private static readonly EmployeeId Ana = EmployeeId.From(new Guid("0193a1b2-0000-7000-8000-000000000001"));

    private static readonly WorkdayPlacement Placement = new(
        new Guid("0193a1b2-0000-7000-8000-0000000000e1"), new Guid("0193a1b2-0000-7000-8000-0000000000c1"), new Guid("0193a1b2-0000-7000-8000-0000000000d1"));

    private static readonly WorkdayPolicies Policies = new(
        Duration.FromMinutes(240), Duration.FromHours(6), Duration.FromHours(4), Duration.FromHours(16), Duration.FromSeconds(60), Duration.FromMinutes(5), true,
        null, Duration.FromMinutes(10), Duration.FromDays(2));

    private static readonly WorkdayRuleSetSources Sources = new(
        Policies,
        [
            Legal(LegalParameterKeys.DailyMaxHoursDay, "8"),
            Legal(LegalParameterKeys.DailyMaxHoursMixed, "7.5"),
            Legal(LegalParameterKeys.DailyMaxHoursNight, "7"),
            Legal(LegalParameterKeys.MinorsUnder16DailyMaxHours, "6"),
            Legal(LegalParameterKeys.MixedNightThresholdHours, "3.5"),
            Legal(LegalParameterKeys.ShiftWindowNight, """{"from":"20:00","to":"06:00"}"""),
        ]);

    [Fact]
    public void RN_168_a_workday_without_an_accepted_agreement_keeps_NoAgreement_and_no_version_and_the_event_carries_the_flag()
    {
        var days = Week(Monday, Monday).Select(static day => day with { Agreement = AgreementAcceptanceHistory.None }).ToList();
        var workday = Calculate(days, Later, In($"{Monday}T09:00"), Out($"{Monday}T17:00")).ShouldHaveSingleItem();

        var record = WorkdayRecords.New(Ana, workday, Placement, Sources);

        (record.HasNoAgreement, record.AgreementVersionId).ShouldBe((true, (Guid?)null));
        WorkdayRecords.StatusOf(record).ShouldBe(WorkdayStates.NoAgreement);
        record.CalculationVersion.ShouldBe(
            5,
            "version 1 wrote NoAgreement whatever the worker accepted, version 2 no flag of RN-049, version 3 took a break without its type as a break of "
            + "the schedule, and version 4 did not store its minutes nor its cause");
    }

    [Fact]
    public void RN_031_a_row_keeps_the_values_the_engine_calculated_and_the_structure_of_the_worker()
    {
        // The entry carries a fraction of a millisecond, which datetime2(3) does not keep.
        var entry = new WorkdayPunch(NewId(), PunchTypeCode.ClockIn, At($"{Monday}T08:55") + Duration.FromTicks(1_234_567), At($"{Monday}T08:55"), PunchStatusCode.Valid);
        var meal = BreakStart($"{Monday}T13:00");
        var back = BreakEnd($"{Monday}T13:30");
        var exit = Out($"{Monday}T18:05");
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var workday = Calculate(Week(Monday, Monday, (Monday, shift)), Later, entry, meal, back, exit).ShouldHaveSingleItem();

        var record = WorkdayRecords.New(Ana, workday, Placement, Sources);

        (record.EmployeeId, record.WorkdayDate, record.Ordinal).ShouldBe((Ana, new DateOnly(2027, 3, 8), 1));
        (record.EmployerId, record.WorkSiteId, record.DepartmentId).ShouldBe((Placement.EmployerId, Placement.WorkSiteId, Placement.DepartmentId));
        record.ReferenceTimeZone.ShouldBe("America/Mexico_City");
        (record.WorkMode, record.DayKind, record.WorkdayType, record.ActualWorkdayType).ShouldBe(("OnSite", "Workday", "Day", "Day"));
        (record.IsHoliday, record.IsDesignatedToWork, record.ScheduleVersionId).ShouldBe((false, false, VersionId));
        record.ExpectedStartUtc.ShouldBe(new DateTime(2027, 3, 8, 15, 0, 0, DateTimeKind.Utc));
        record.ExpectedEndOrdinaryUtc.ShouldBe(new DateTime(2027, 3, 9, 0, 0, 0, DateTimeKind.Utc));
        record.FirstClockInUtc.ShouldBe(new DateTime(2027, 3, 8, 14, 55, 0, 123, DateTimeKind.Utc), "to the millisecond, as the column keeps it");
        record.LastClockOutUtc.ShouldBe(new DateTime(2027, 3, 9, 0, 5, 0, DateTimeKind.Utc));
        record.ScheduledMinutes.ShouldBe(540);
        var time = workday.Time;
        (record.GrossMinutes, record.ComputableBreakMinutes, record.NonComputableBreakMinutes, record.EarlyArrivalExcludedMinutes)
            .ShouldBe((time.GrossMinutes, time.ComputableBreakMinutes, time.NonComputableBreakMinutes, time.EarlyArrivalExcludedMinutes));
        (record.EffectiveMinutes, record.ProvisionalMinutes, record.DisputedMinutes).ShouldBe((time.EffectiveMinutes, time.ProvisionalMinutes, time.DisputedMinutes));
        (record.UnclassifiedBreakMinutes, record.IsUnclassifiedBreakPending)
            .ShouldBe(((int?)0, false), "version 5 knows there is no break without its type: 0, not unknown");
        record.GrossMinutes.ShouldBe(549, "08:55:00.123 to 18:05 is 549 whole minutes");
        WorkdayRecords.StatusOf(record).ShouldBe(WorkdayStates.None);
        (record.HasNoAgreement, record.AgreementVersionId).ShouldBe((false, (Guid?)AgreementVersionId), "tied to the version accepted before its entry (RN-168)");
        record.OpenUntilUtc.ShouldBeNull("a closed workday has no deadline");
        record.CalculationVersion.ShouldBe(WorkdayRecords.CalculationVersion);

        using var segments = JsonDocument.Parse(record.SegmentsJson);
        var segment = segments.RootElement.GetProperty("segments").EnumerateArray().ShouldHaveSingleItem();
        segment.GetProperty("start").GetProperty("punchId").GetGuid().ShouldBe(entry.PunchId);
        segment.GetProperty("start").GetProperty("at").GetString().ShouldBe("2027-03-08T14:55:00.1234567Z", "the JSON keeps the instant whole");
        segment.GetProperty("end").GetProperty("punchId").GetGuid().ShouldBe(exit.PunchId);
        var taken = segment.GetProperty("breaks").EnumerateArray().ShouldHaveSingleItem();
        taken.GetProperty("start").GetProperty("breakType").GetString().ShouldBe("Meal");
        taken.GetProperty("end").GetProperty("punchId").GetGuid().ShouldBe(back.PunchId);
        taken.GetProperty("closedByClockOut").GetBoolean().ShouldBeFalse();
        (segment.GetProperty("start").GetProperty("corrected").GetBoolean(), segment.GetProperty("start").GetProperty("disputed").GetBoolean())
            .ShouldBe((false, false), "the marks are written with the time and the status the calculation read");
        segments.RootElement.GetProperty("punches").EnumerateArray().Select(static id => id.GetGuid())
            .ShouldBe([entry.PunchId, meal.PunchId, back.PunchId, exit.PunchId]);
        segments.RootElement.GetProperty("anomalies").GetArrayLength().ShouldBe(0);
        segments.RootElement.GetProperty("invalidated").GetArrayLength().ShouldBe(0);
        segments.RootElement.GetProperty("nightMinutes").GetInt32().ShouldBe(0);
        record.CalendarSplitJson.ShouldBe($$"""[{"date":"2027-03-08","minutes":{{record.EffectiveMinutes}}}]""");
    }

    [Fact]
    public void RN_162_the_segments_keep_the_marks_corrected_and_disputed_each_punch_was_calculated_with()
    {
        var entry = Punch(PunchTypeCode.ClockIn, $"{Monday}T08:40", corrected: true, disputed: true);
        var exit = Punch(PunchTypeCode.ClockOut, $"{Monday}T18:00", corrected: true);
        var workday = Calculate(Week(Monday, Monday), Later, entry, exit).ShouldHaveSingleItem();

        var record = WorkdayRecords.New(Ana, workday, Placement, Sources);

        using var segments = JsonDocument.Parse(record.SegmentsJson);
        var segment = segments.RootElement.GetProperty("segments").EnumerateArray().ShouldHaveSingleItem();
        (segment.GetProperty("start").GetProperty("corrected").GetBoolean(), segment.GetProperty("start").GetProperty("disputed").GetBoolean())
            .ShouldBe((true, true));
        (segment.GetProperty("end").GetProperty("corrected").GetBoolean(), segment.GetProperty("end").GetProperty("disputed").GetBoolean())
            .ShouldBe((true, false));
        record.CalculationVersion.ShouldBe(
            5, "the marks are written, not calculated, so they did not change the version: 4 and 5 are those of the breaks without their type (BLK-F1-016)");
    }

    [Fact]
    public void RN_005_the_row_of_an_open_workday_keeps_its_deadline_to_the_millisecond()
    {
        // Without a schedule the deadline is the entry plus open_workday_max_hours; the entry carries a fraction of a millisecond.
        var entry = new WorkdayPunch(NewId(), PunchTypeCode.ClockIn, At($"{Monday}T09:00") + Duration.FromTicks(1_234_567), At($"{Monday}T09:00"), PunchStatusCode.Valid);
        var workday = Calculate(Week(Monday, Monday), At($"{Monday}T12:00"), entry).ShouldHaveSingleItem();

        var record = WorkdayRecords.New(Ana, workday, Placement, Sources);

        record.IsOpen.ShouldBeTrue();
        record.OpenUntilUtc.ShouldBe(new DateTime(2027, 3, 9, 7, 0, 0, 123, DateTimeKind.Utc), "09:00:00.123 in Mexico City plus 16 h, to the millisecond");
    }

    [Fact]
    public void RN_025_RN_026_the_segments_keep_the_anomalies_the_breaks_deducted_and_their_alerts()
    {
        // A meal of the schedule that need not be punched (deducted) and a rest that must be (an alert), neither punched while working, and an entry
        // without exit long after its deadline.
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var meal = new PlannedBreak(BreakKind.Meal, new Interval(At($"{Monday}T14:00"), At($"{Monday}T15:00")), Duration.FromMinutes(30), false, false);
        var rest = new PlannedBreak(BreakKind.Rest, new Interval(At($"{Monday}T11:00"), At($"{Monday}T11:15")), Duration.FromMinutes(15), true, false);
        var day = Plain(Day(Monday), MexicoCity, shift) with { PlannedBreaks = [meal, rest] };
        var days = Week(Monday, Monday);
        days[1] = day;
        var entry = In($"{Monday}T09:00");
        var exit = Out($"{Monday}T18:00");
        var worked = Calculate(days, Later, entry, exit).ShouldHaveSingleItem();
        var open = Calculate(days, Later, In($"{Monday}T09:00")).ShouldHaveSingleItem();

        using var segments = JsonDocument.Parse(WorkdayRecords.New(Ana, worked, Placement, Sources).SegmentsJson);
        var deducted = segments.RootElement.GetProperty("deductedBreaks").EnumerateArray().ShouldHaveSingleItem();
        (deducted.GetProperty("type").GetString(), deducted.GetProperty("expectedMinutes").GetInt32(), deducted.GetProperty("deductedMinutes").GetInt32())
            .ShouldBe(("Meal", 30, 30));
        deducted.GetProperty("windowStart").GetString().ShouldBe("2027-03-08T20:00:00Z");
        var alert = segments.RootElement.GetProperty("alerts").EnumerateArray().ShouldHaveSingleItem();
        (alert.GetProperty("code").GetString(), alert.GetProperty("type").GetString(), alert.GetProperty("expectedMinutes").GetInt32())
            .ShouldBe(("BreakNotRecorded", "Rest", 15));

        var incomplete = WorkdayRecords.New(Ana, open, Placement, Sources);
        incomplete.IsIncomplete.ShouldBeTrue();
        incomplete.LastClockOutUtc.ShouldBeNull();
        using var openSegments = JsonDocument.Parse(incomplete.SegmentsJson);
        var anomaly = openSegments.RootElement.GetProperty("anomalies").EnumerateArray().ShouldHaveSingleItem();
        (anomaly.GetProperty("code").GetString(), anomaly.GetProperty("missing").GetString()).ShouldBe(("MissingPunch", "ClockOut"));
        anomaly.GetProperty("relatedPunchId").GetGuid().ShouldBe(open.Punches[0].PunchId);
        openSegments.RootElement.GetProperty("segments")[0].GetProperty("end").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void RN_026_the_segments_keep_the_breaks_without_their_type_their_minutes_and_the_breaks_of_the_schedule_pending_them()
    {
        // A meal of the schedule of 14:00–15:00 that does not count, and 10 minutes without a type inside it: neither deducted nor credited (RN-026 "Pausa
        // sin clasificar"), shown apart from the breaks deducted, with the meal pending.
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var meal = new PlannedBreak(BreakKind.Meal, new Interval(At($"{Monday}T14:00"), At($"{Monday}T15:00")), Duration.FromMinutes(30), false, false);
        var days = Week(Monday, Monday);
        days[1] = Plain(Day(Monday), MexicoCity, shift) with { PlannedBreaks = [meal] };
        var untyped = BreakStart($"{Monday}T14:10") with { BreakType = null };
        var workday = Calculate(days, Later, In($"{Monday}T09:00"), untyped, BreakEnd($"{Monday}T14:20"), Out($"{Monday}T18:00")).ShouldHaveSingleItem();

        var record = WorkdayRecords.New(Ana, workday, Placement, Sources);

        (record.EffectiveMinutes, record.NonComputableBreakMinutes, record.ComputableBreakMinutes, record.ProvisionalMinutes).ShouldBe((540, 0, 0, 10));
        record.IsProvisional.ShouldBeTrue("a break without its type pending classification makes the workday provisional (RN-031, SUPUESTO)");
        (record.UnclassifiedBreakMinutes, record.IsUnclassifiedBreakPending).ShouldBe(((int?)10, true));
        WorkdayRecords.StatusOf(record).ShouldBe(WorkdayStates.Provisional | WorkdayStates.UnclassifiedBreakPending);
        WorkdayRecords.UnclassifiedBreakMinutesOf(record).ShouldBe(10);
        using var segments = JsonDocument.Parse(record.SegmentsJson);
        segments.RootElement.GetProperty("deductedBreaks").GetArrayLength().ShouldBe(0);
        segments.RootElement.GetProperty("alerts").GetArrayLength().ShouldBe(0);
        var unclassified = segments.RootElement.GetProperty("unclassifiedBreaks").EnumerateArray().ShouldHaveSingleItem();
        unclassified.GetProperty("breakStartPunchId").GetGuid().ShouldBe(untyped.PunchId);
        (unclassified.GetProperty("start").GetString(), unclassified.GetProperty("end").GetString()).ShouldBe(("2027-03-08T20:10:00Z", "2027-03-08T20:20:00Z"));
        segments.RootElement.GetProperty("unclassifiedBreakMinutes").GetInt32().ShouldBe(10);
        var pending = segments.RootElement.GetProperty("pendingBreaks").EnumerateArray().ShouldHaveSingleItem();
        (pending.GetProperty("type").GetString(), pending.GetProperty("expectedMinutes").GetInt32()).ShouldBe(("Meal", 30));
        (pending.GetProperty("windowStart").GetString(), pending.GetProperty("windowEnd").GetString())
            .ShouldBe(("2027-03-08T20:00:00Z", "2027-03-08T21:00:00Z"));
        pending.GetProperty("ordinal").GetInt32().ShouldBe(0);
        pending.GetProperty("reservedBy").EnumerateArray().Select(static id => id.GetGuid()).ShouldBe([untyped.PunchId]);
        segments.RootElement.GetProperty("segments")[0].GetProperty("breaks")[0].GetProperty("start").TryGetProperty("breakType", out _).ShouldBeFalse();
    }

    [Fact]
    public void RN_026_the_ordinal_of_a_pending_break_is_its_place_in_the_plan_and_stays_when_the_date_is_recalculated()
    {
        // The plan of the schedule version has a rest (ordinal 0) and a meal (ordinal 1); a break without its type over both leaves them pending. The rest
        // punched later with its type is matched and leaves the pending list, but the meal keeps ordinal 1, not its place among the pending ones.
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var rest = new PlannedBreak(BreakKind.Rest, new Interval(At($"{Monday}T14:15"), At($"{Monday}T14:45")), Duration.FromMinutes(15), false, false);
        var meal = new PlannedBreak(BreakKind.Meal, new Interval(At($"{Monday}T14:00"), At($"{Monday}T15:00")), Duration.FromMinutes(30), false, false);
        var days = Week(Monday, Monday);
        days[1] = Plain(Day(Monday), MexicoCity, shift) with { PlannedBreaks = [rest, meal] };
        var untyped = BreakStart($"{Monday}T14:10") with { BreakType = null };
        WorkdayPunch[] punches = [In($"{Monday}T09:00"), untyped, BreakEnd($"{Monday}T14:20"), Out($"{Monday}T18:00")];
        var record = WorkdayRecords.New(Ana, Calculate(days, Later, punches).ShouldHaveSingleItem(), Placement, Sources);
        Pending(record).ShouldBe([("Meal", 1), ("Rest", 0)]);

        WorkdayRecords.Fill(record, Calculate(days, Later, punches).ShouldHaveSingleItem(), Placement, Sources);
        Pending(record).ShouldBe([("Meal", 1), ("Rest", 0)], "the same inputs give the same links (RN-223)");

        var restTaken = BreakStart($"{Monday}T16:00", type: BreakKind.Rest);
        WorkdayRecords.Fill(record, Calculate(days, Later, [.. punches, restTaken, BreakEnd($"{Monday}T16:10")]).ShouldHaveSingleItem(), Placement, Sources);
        Pending(record).ShouldBe([("Meal", 1)]);

        static IEnumerable<(string?, int)> Pending(WorkdayRecord record)
        {
            using var segments = JsonDocument.Parse(record.SegmentsJson);
            return [.. segments.RootElement.GetProperty("pendingBreaks").EnumerateArray()
                .Select(static pending => (pending.GetProperty("type").GetString(), pending.GetProperty("ordinal").GetInt32()))];
        }
    }

    [Fact]
    public void RN_049_the_effective_time_is_split_by_local_date_of_the_reference_zone()
    {
        // The example of RN-049: without a schedule, 31 Dec 23:30 to 1 Jan 07:30 is a workday of 31 Dec with 30 min that day and 450 on the holiday.
        var workday = Calculate(Week("2026-12-31", "2026-12-31"), Later, In("2026-12-31T23:30"), Out("2027-01-01T07:30")).ShouldHaveSingleItem();

        var record = WorkdayRecords.New(Ana, workday, Placement, Sources);

        record.WorkdayDate.ShouldBe(new DateOnly(2026, 12, 31));
        record.CalendarSplitJson.ShouldBe("""[{"date":"2026-12-31","minutes":30},{"date":"2027-01-01","minutes":450}]""");

        // Real time, not the time of the clock: Tijuana moves from 02:00 to 03:00 on 14 March 2027, so 22:00 to 06:00 is 2 h on the 13th and 5 h on the 14th.
        var tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];
        WorkdayRecords.CalendarSplit([new Interval(Instant.FromUtc(2027, 3, 14, 6, 0), Instant.FromUtc(2027, 3, 14, 13, 0))], tijuana)
            .ShouldBe([(new LocalDate(2027, 3, 13), Duration.FromHours(2)), (new LocalDate(2027, 3, 14), Duration.FromHours(5))]);
        WorkdayRecords.CalendarSplit([], tijuana).ShouldBeEmpty();
    }

    [Fact]
    public void RN_222_the_row_keeps_the_values_it_used_and_their_version()
    {
        var workday = Calculate(Week(Monday, Monday), Later, In($"{Monday}T09:00"), Out($"{Monday}T17:00")).ShouldHaveSingleItem();

        var record = WorkdayRecords.New(Ana, workday, Placement, Sources);

        using var used = JsonDocument.Parse(record.PolicyVersionsJson);
        var policies = used.RootElement.GetProperty("policies");
        policies.GetProperty("Attendance.workday_association_window_minutes").GetInt64().ShouldBe(240);
        policies.GetProperty("Attendance.segment_merge_gap_hours").GetInt64().ShouldBe(6);
        policies.GetProperty("Attendance.missing_clockout_grace_hours").GetInt64().ShouldBe(4);
        policies.GetProperty("Attendance.open_workday_max_hours").GetInt64().ShouldBe(16);
        policies.GetProperty("Attendance.duplicate_window_seconds").GetInt64().ShouldBe(60);
        policies.GetProperty("Attendance.break_overrun_grace_minutes").GetInt64().ShouldBe(5);
        policies.GetProperty("Attendance.early_arrival_counts").GetBoolean().ShouldBeTrue();
        var legal = used.RootElement.GetProperty("legal").EnumerateArray().ToList();
        legal.Select(static value => value.GetProperty("key").GetString()).ShouldBe(Sources.Legal.Select(static value => value.Key));
        legal.Select(static value => value.GetProperty("parameterId").GetGuid()).ShouldBe(Sources.Legal.Select(static value => value.ParameterId));
        legal.ShouldAllBe(static value => value.GetProperty("parameterSet").GetString() == "LFT-2026-05");
        legal[1].GetProperty("value").GetDecimal().ShouldBe(7.5m);
        legal[5].GetProperty("value").GetProperty("from").GetString().ShouldBe("20:00");

        record.RuleSetVersion.Length.ShouldBe(WorkdayRecords.RuleSetVersionLength);
        record.RuleSetVersion.ShouldAllBe(static c => char.IsAsciiHexDigitLower(c) || char.IsAsciiDigit(c));
        WorkdayRecords.New(Ana, workday, Placement, Sources).RuleSetVersion.ShouldBe(record.RuleSetVersion, "the same values give the same version");
        var otherPolicies = Sources with { Policies = Policies with { BreakOverrunGrace = Duration.FromMinutes(10) } };
        WorkdayRecords.New(Ana, workday, Placement, otherPolicies).RuleSetVersion.ShouldNotBe(record.RuleSetVersion);
        var otherLegal = Sources with { Legal = [.. Sources.Legal.Skip(1), Legal(LegalParameterKeys.DailyMaxHoursDay, "8")] };
        WorkdayRecords.New(Ana, workday, Placement, otherLegal).RuleSetVersion.ShouldNotBe(record.RuleSetVersion, "another version of a legal parameter");
    }

    [Fact]
    public void RN_223_filling_a_row_leaves_its_key_its_revision_and_the_columns_of_the_blocks_to_come()
    {
        var workday = Calculate(Week(Monday, Monday), Later, In($"{Monday}T09:00"), Out($"{Monday}T17:00")).ShouldHaveSingleItem();
        var calculatedAt = new DateTime(2027, 3, 9, 1, 0, 0, DateTimeKind.Utc);
        var period = Guid.CreateVersion7();
        var record = new WorkdayRecord
        {
            EmployeeId = Ana,
            WorkdayDate = new DateOnly(2027, 3, 8),
            Ordinal = 1,
            Revision = 7,
            LastRecalcReason = "PunchRecorded",
            CalculatedAtUtc = calculatedAt,
            RowVersion = [1, 2, 3],
            PayPeriodId = period,
            LateMinutes = 5,
            OrdinaryMinutes = 480,
            EmergencyMinutes = 15,
            IsSundayWork = true,
            RestDayWorkMinutes = 3,
            HolidayWorkMinutes = 5,
            IsPostClose = true,
            AgreementVersionId = period,
        };

        WorkdayRecords.Fill(record, workday, Placement, Sources);

        (record.Revision, record.LastRecalcReason, record.CalculatedAtUtc).ShouldBe((7, "PunchRecorded", calculatedAt));
        record.RowVersion.ShouldBe([1, 2, 3]);
        (record.PayPeriodId, record.LateMinutes, record.OrdinaryMinutes, record.EmergencyMinutes).ShouldBe((period, 5, 480, 15));
        record.IsPostClose.ShouldBeTrue();
        record.EffectiveMinutes.ShouldBe(480);
        record.AgreementVersionId.ShouldBe(AgreementVersionId, "the version of the agreement is calculated since BLK-F1-020 part 20h, not left");
        (record.IsSundayWork, record.RestDayWorkMinutes, record.HolidayWorkMinutes)
            .ShouldBe((false, 0, 0), "the flags of RN-049 are calculated since BLK-F2-003 part 3j, not left: a Monday that is a workday has none");
    }

    [Fact]
    public void RN_049_a_row_keeps_the_flags_of_Sunday_rest_day_and_holiday_of_its_workday()
    {
        // Sunday 12 September 2027, the weekly rest, without a schedule: 10 h worked, L_d of a day workday is 8 h. Thursday 16 September, a holiday:
        // 5 h worked.
        var days = Week("2027-09-12", "2027-09-16")
            .Select(static day => day.Date == Day("2027-09-12") ? day with { Kind = DayKind.RestDay }
                : day.Date == Day("2027-09-16") ? day with { Kind = DayKind.Holiday, IsHoliday = true }
                : day)
            .ToList();
        var workdays = Calculate(
            days, Later, In("2027-09-12T08:00"), Out("2027-09-12T18:00"), In("2027-09-16T09:00"), Out("2027-09-16T14:00"));

        var sunday = WorkdayRecords.New(Ana, workdays[0], Placement, Sources);
        var holiday = WorkdayRecords.New(Ana, workdays[1], Placement, Sources);

        (sunday.DayKind, sunday.IsSundayWork, sunday.RestDayWorkMinutes, sunday.HolidayWorkMinutes).ShouldBe(("RestDay", true, 480, 0));
        (holiday.DayKind, holiday.IsSundayWork, holiday.RestDayWorkMinutes, holiday.HolidayWorkMinutes).ShouldBe(("Holiday", false, 0, 300));
        (sunday.CalculationVersion, holiday.CalculationVersion).ShouldBe((WorkdayRecords.CalculationVersion, WorkdayRecords.CalculationVersion));

        // Filled again with the same workday, nothing changes (RN-223): the recalculation compares that way.
        var again = WorkdayRecords.New(Ana, workdays[0], Placement, Sources);
        WorkdayRecords.Fill(again, workdays[0], Placement, Sources);
        (again.IsSundayWork, again.RestDayWorkMinutes, again.HolidayWorkMinutes).ShouldBe((true, 480, 0));
    }

    [Fact]
    public void RN_031_the_flags_of_a_row_are_those_of_the_event()
    {
        WorkdayRecords.StatusOf(new WorkdayRecord()).ShouldBe(WorkdayStates.None);
        WorkdayRecords.StatusOf(new WorkdayRecord { IsOpen = true, IsCorrected = true, IsPostClose = true })
            .ShouldBe(WorkdayStates.Open | WorkdayStates.Corrected | WorkdayStates.PostClose);
        WorkdayRecords.StatusOf(new WorkdayRecord { IsIncomplete = true, IsProvisional = true, IsDisputed = true, HasNoAgreement = true, IsExempt = true })
            .ShouldBe(WorkdayStates.Incomplete | WorkdayStates.Provisional | WorkdayStates.Disputed | WorkdayStates.NoAgreement | WorkdayStates.Exempt);

        // The cause of a break without its type goes with Provisional, never instead of the other causes; a row of an older version never carries it
        // nor knows its minutes, whatever its columns keep (written before, or rewritten by the code of the previous version, expand).
        WorkdayRecords.StatusOf(new WorkdayRecord { IsProvisional = true, IsUnclassifiedBreakPending = true, CalculationVersion = 5 })
            .ShouldBe(WorkdayStates.Provisional | WorkdayStates.UnclassifiedBreakPending);
        foreach (var version in new[] { 3, 4 })
        {
            // Version 4 is part 16a, which calculates the breaks without their type but does not know these columns: it leaves them as they were.
            var older = new WorkdayRecord { IsProvisional = true, IsUnclassifiedBreakPending = true, UnclassifiedBreakMinutes = 30, CalculationVersion = version };
            WorkdayRecords.StatusOf(older).ShouldBe(WorkdayStates.Provisional, $"version {version}");
            WorkdayRecords.UnclassifiedBreakMinutesOf(older).ShouldBeNull($"version {version}: unknown, never the value a newer calculation left in the column");
        }

        WorkdayRecords.UnclassifiedBreakMinutesOf(new WorkdayRecord { UnclassifiedBreakMinutes = 0, CalculationVersion = 5 }).ShouldBe(0);
        WorkdayRecords.UnclassifiedBreakMinutesOf(new WorkdayRecord { CalculationVersion = 5 }).ShouldBeNull();

        // The bits of the event are those of the engine (RN-031), one by one.
        Enum.GetValues<WorkdayStates>().Select(static state => (int)state)
            .ShouldBe(Enum.GetValues<WorkdayFlags>().Select(static flag => (int)flag));
        Enum.GetNames<WorkdayStates>().ShouldBe(Enum.GetNames<WorkdayFlags>());
    }

    [Fact]
    public void An_instant_is_kept_to_the_millisecond()
    {
        WorkdayRecords.Utc(Instant.FromUtc(2027, 3, 8, 14, 55, 0) + Duration.FromTicks(9_999)).ShouldBe(new DateTime(2027, 3, 8, 14, 55, 0, DateTimeKind.Utc));
        WorkdayRecords.Utc(Instant.FromUtc(2027, 3, 8, 14, 55, 0) + Duration.FromTicks(10_000)).ShouldBe(new DateTime(2027, 3, 8, 14, 55, 0, 1, DateTimeKind.Utc));
        WorkdayRecords.Utc(Instant.FromUtc(2027, 3, 8, 14, 55, 0)).Kind.ShouldBe(DateTimeKind.Utc);
    }

    private static LegalParameterValue Legal(string key, string json) =>
        new(Guid.CreateVersion7(), key, JsonDocument.Parse(json).RootElement, new LocalDate(2026, 5, 1), null, LegalLevel.Fixed, ImprovementDirection.None, "LFT", "LFT-2026-05");
}
