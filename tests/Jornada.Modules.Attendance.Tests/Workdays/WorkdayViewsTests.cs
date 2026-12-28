using System.Text.Json;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;
using static Jornada.Modules.Attendance.Tests.Workdays.Punches;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The view of a calculated workday (BLK-F1-022 part 22a, <see cref="WorkdayViews"/>): read back from the row that <see cref="WorkdayRecords"/> writes for a
/// workday the engine calculated, with what TimeTracking says of its punches. An estimate is never shown as certified (RN-007, 07 §4.7).
/// </summary>
public sealed class WorkdayViewsTests
{
    private const string Monday = "2027-03-08";

    private static readonly Instant Later = Instant.FromUtc(2027, 3, 20, 0, 0);

    private static readonly EmployeeId Ana = EmployeeId.From(new Guid("0193a1b2-0000-7000-8000-000000000001"));

    private static readonly WorkdayPlacement Placement = new(
        new Guid("0193a1b2-0000-7000-8000-0000000000e1"), new Guid("0193a1b2-0000-7000-8000-0000000000c1"), new Guid("0193a1b2-0000-7000-8000-0000000000d1"));

    private static readonly WorkdayRuleSetSources Sources = new(
        new WorkdayPolicies(
            Duration.FromMinutes(240), Duration.FromHours(6), Duration.FromHours(4), Duration.FromHours(16), Duration.FromSeconds(60), Duration.FromMinutes(5),
            true, null, Duration.FromMinutes(10), Duration.FromDays(2)),
        [Legal(LegalParameterKeys.DailyMaxHoursDay, "8")]);

    [Fact]
    public void RN_031_a_closed_workday_shows_its_segment_its_break_its_totals_and_no_flag()
    {
        var entry = In($"{Monday}T08:55");
        var meal = BreakStart($"{Monday}T13:00");
        var back = BreakEnd($"{Monday}T13:30");
        var exit = Out($"{Monday}T18:05");
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var record = Record(Calculate(Week(Monday, Monday, (Monday, shift)), Later, entry, meal, back, exit).ShouldHaveSingleItem());
        record.CalculatedAtUtc = new DateTime(2027, 3, 9, 1, 2, 3, 456, DateTimeKind.Utc);

        var view = WorkdayViews.Of(record, Observed(entry, meal, back, exit));

        (view.WorkdayDate, view.Ordinal, view.ReferenceTimeZone).ShouldBe((Monday, 1, "America/Mexico_City"));
        (view.DayKind, view.IsHoliday, view.WorkMode, view.WorkdayType, view.ActualWorkdayType).ShouldBe(("Workday", false, "OnSite", "Day", "Day"));
        var segment = view.Segments.ShouldHaveSingleItem();
        segment.Start.ShouldNotBeNull().ShouldSatisfyAllConditions(
            start => (start.PunchId, start.Type, start.BreakType).ShouldBe((entry.PunchId, "ClockIn", (string?)null)),
            start => start.OccurredAt.ShouldBe("2027-03-08T14:55:00.000Z"),
            start => start.ReferenceTime.ShouldBe("2027-03-08T08:55:00.000-06:00", "on the wall of the zone of the workday"),
            start => (start.Status, start.TimeEvidenceStatus, start.IsEstimated, start.IsCorrected, start.IsDisputed)
                .ShouldBe(("Valid", (string?)"ServerObserved", false, false, false)));
        segment.End.ShouldNotBeNull().PunchId.ShouldBe(exit.PunchId);
        var taken = segment.Breaks.ShouldHaveSingleItem();
        (taken.Start!.PunchId, taken.Start.BreakType, taken.End!.PunchId, taken.ClosedByClockOut).ShouldBe((meal.PunchId, (string?)"Meal", back.PunchId, false));
        view.Totals.ShouldBe(new WorkdayTotalsView(
            record.ScheduledMinutes,
            record.GrossMinutes,
            record.ComputableBreakMinutes,
            record.NonComputableBreakMinutes,
            record.EarlyArrivalExcludedMinutes,
            record.EffectiveMinutes,
            record.ProvisionalMinutes,
            record.DisputedMinutes,
            0,
            0));
        (view.Totals.ScheduledMinutes, view.Totals.GrossMinutes).ShouldBe((540, 550));
        view.Incidents.ShouldBeEmpty();
        view.DeductedBreaks.ShouldBeEmpty();
        view.Flags.ShouldBeEmpty();
        view.UnclassifiedBreaks.ShouldNotBeNull().ShouldBeEmpty("known and empty: version 4 says there is none");
        view.PendingBreaks.ShouldNotBeNull().ShouldBeEmpty();
        view.Totals.UnclassifiedBreakMinutes.ShouldBe(0);
        view.CalculatedAt.ShouldBe("2027-03-09T01:02:03.456Z");
        WorkdayViews.PunchesOf(record).ShouldBe([entry.PunchId, exit.PunchId, meal.PunchId, back.PunchId], ignoreOrder: true);
    }

    [Fact]
    public void RN_025_an_incomplete_workday_shows_its_missing_exit_as_null_with_MissingPunch_and_Incomplete_and_no_estimated_hours()
    {
        var entry = In($"{Monday}T09:00");
        var record = Record(Calculate(Week(Monday, Monday, (Monday, Shift(($"{Monday}T09:00", $"{Monday}T18:00")))), Later, entry).ShouldHaveSingleItem());

        var view = WorkdayViews.Of(record, Observed(entry));

        var segment = view.Segments.ShouldHaveSingleItem();
        segment.Start.ShouldNotBeNull().PunchId.ShouldBe(entry.PunchId);
        segment.End.ShouldBeNull("the system never makes up the exit (P-2)");
        view.Incidents.ShouldBe([new WorkdayIncidentView("MissingPunch", "ClockOut", entry.PunchId, null, null, null)]);
        view.Flags.ShouldBe(["Incomplete"]);
        (view.Totals.GrossMinutes, view.Totals.EffectiveMinutes).ShouldBe((0, 0), "no hours are estimated for the missing exit");
    }

    [Fact]
    public void RN_007_a_time_the_server_did_not_observe_is_shown_as_an_estimate_and_one_without_evidence_too()
    {
        var entry = In($"{Monday}T09:00");
        var meal = BreakStart($"{Monday}T13:00");
        var back = BreakEnd($"{Monday}T13:30");
        var exit = Punch(PunchTypeCode.ClockOut, $"{Monday}T18:00", corrected: true);
        var record = Record(Calculate(Week(Monday, Monday), Later, entry, meal, back, exit).ShouldHaveSingleItem());
        Dictionary<Guid, PunchEvidence> evidence = new()
        {
            [entry.PunchId] = new(entry.PunchId, entry.At, "ServerObserved", false, false),
            [meal.PunchId] = new(meal.PunchId, meal.At, "AnchoredEstimate", false, false),
            [exit.PunchId] = new(exit.PunchId, exit.At, "UnanchoredEstimate", true, false),
        };

        var view = WorkdayViews.Of(record, evidence);

        var segment = view.Segments.ShouldHaveSingleItem();
        (segment.Start!.TimeEvidenceStatus, segment.Start.IsEstimated).ShouldBe(("ServerObserved", false));
        (segment.Breaks[0].Start!.TimeEvidenceStatus, segment.Breaks[0].Start!.IsEstimated).ShouldBe(("AnchoredEstimate", true));
        (segment.Breaks[0].End!.TimeEvidenceStatus, segment.Breaks[0].End!.IsEstimated).ShouldBe(((string?)null, true), "TimeTracking did not answer for it");
        (segment.End!.TimeEvidenceStatus, segment.End.IsEstimated, segment.End.IsCorrected).ShouldBe(("UnanchoredEstimate", true, true), "added by a correction");
        WorkdayViews.IsEstimated(null).ShouldBeTrue();
        WorkdayViews.IsEstimated(WorkdayViews.EvidenceOf(new PunchEvidence(entry.PunchId, entry.At, "ServerObserved", true, true), entry.At))
            .ShouldBeFalse("a correction that kept the time (it changed the type) is said apart, not as an estimate");
    }

    [Fact]
    public void RN_162_a_corrected_and_disputed_punch_shows_its_time_in_force_and_says_so_and_the_workday_carries_both_flags()
    {
        var entry = Punch(PunchTypeCode.ClockIn, $"{Monday}T08:40", corrected: true, disputed: true);
        var exit = Out($"{Monday}T18:00");
        var record = Record(Calculate(Week(Monday, Monday), Later, entry, exit).ShouldHaveSingleItem());
        Dictionary<Guid, PunchEvidence> evidence = new()
        {
            [entry.PunchId] = new(entry.PunchId, entry.At + Duration.FromMinutes(20), "ServerObserved", true, true),
            [exit.PunchId] = new(exit.PunchId, exit.At, "ServerObserved", false, false),
        };

        var view = WorkdayViews.Of(record, evidence);

        var start = view.Segments.ShouldHaveSingleItem().Start.ShouldNotBeNull();
        (start.OccurredAt, start.ReferenceTime).ShouldBe(("2027-03-08T14:40:00.000Z", "2027-03-08T08:40:00.000-06:00"), "the value in force (RN-162)");
        (start.IsCorrected, start.IsDisputed).ShouldBe((true, true));
        (start.TimeEvidenceStatus, start.IsEstimated).ShouldBe(("UnanchoredEstimate", true), "the server observed 09:00; 08:40 was declared in the correction");
        view.Flags.ShouldBe(["Corrected", "Disputed"]);
        view.Totals.DisputedMinutes.ShouldBe(record.DisputedMinutes);
    }

    [Fact]
    public void RN_007_the_evidence_is_of_the_time_the_workday_shows_never_of_the_time_in_force_now()
    {
        // The workday was calculated while a correction had moved the entry to 08:30; a second one returned it to the 09:00 the server observed, and a
        // third moved the exit to 18:30 after the calculation. Until it is calculated again the view shows what it stored.
        var entry = Punch(PunchTypeCode.ClockIn, $"{Monday}T08:30", corrected: true);
        var exit = Out($"{Monday}T18:00");
        var record = Record(Calculate(Week(Monday, Monday), Later, entry, exit).ShouldHaveSingleItem());
        Dictionary<Guid, PunchEvidence> evidence = new()
        {
            [entry.PunchId] = new(entry.PunchId, entry.At + Duration.FromMinutes(30), "ServerObserved", true, false),
            [exit.PunchId] = new(exit.PunchId, exit.At, "ServerObserved", true, false),
        };

        var segment = WorkdayViews.Of(record, evidence).Segments.ShouldHaveSingleItem();

        (segment.Start!.OccurredAt, segment.Start.TimeEvidenceStatus, segment.Start.IsEstimated)
            .ShouldBe(("2027-03-08T14:30:00.000Z", "UnanchoredEstimate", true), "08:30 was declared in a correction, whatever the time in force is now");
        (segment.End!.OccurredAt, segment.End.TimeEvidenceStatus, segment.End.IsEstimated)
            .ShouldBe(("2027-03-09T00:00:00.000Z", "ServerObserved", false), "18:00 is the time the server observed");
        WorkdayViews.EvidenceOf(evidence[entry.PunchId], entry.At + Duration.FromMinutes(30)).ShouldBe("ServerObserved");
        WorkdayViews.EvidenceOf(new PunchEvidence(entry.PunchId, entry.At, "AnchoredEstimate", false, false), entry.At).ShouldBe("AnchoredEstimate");
        WorkdayViews.EvidenceOf(new PunchEvidence(entry.PunchId, entry.At, "AnchoredEstimate", true, false), entry.At + Duration.FromTicks(1))
            .ShouldBe("UnanchoredEstimate", "any other time, by a tick");
        WorkdayViews.EvidenceOf(null, entry.At).ShouldBeNull();
    }

    [Fact]
    public void RN_162_a_punch_answers_the_marks_it_was_calculated_with_while_a_recalculation_is_pending()
    {
        // The entry was calculated as observed; a correction accepted and then resolved by the employer moved it later (RN-164), and the workday is not
        // calculated again yet. The exit was calculated as corrected; that correction was then withdrawn by another one.
        var entry = In($"{Monday}T09:00");
        var exit = Punch(PunchTypeCode.ClockOut, $"{Monday}T18:30", corrected: true);
        var record = Record(Calculate(Week(Monday, Monday), Later, entry, exit).ShouldHaveSingleItem());
        Dictionary<Guid, PunchEvidence> evidence = new()
        {
            [entry.PunchId] = new(entry.PunchId, entry.At, "ServerObserved", true, true),
            [exit.PunchId] = new(exit.PunchId, exit.At - Duration.FromMinutes(30), "ServerObserved", false, false),
        };

        var view = WorkdayViews.Of(record, evidence);

        var segment = view.Segments.ShouldHaveSingleItem();
        (segment.Start!.OccurredAt, segment.Start.IsCorrected, segment.Start.IsDisputed)
            .ShouldBe(("2027-03-08T15:00:00.000Z", false, false), "the time shown is the one calculated, and so are its marks");
        (segment.End!.OccurredAt, segment.End.IsCorrected, segment.End.IsDisputed, segment.End.TimeEvidenceStatus)
            .ShouldBe(("2027-03-09T00:30:00.000Z", true, false, "UnanchoredEstimate"));
        view.Flags.ShouldBe(["Corrected"], "the flags of the workday and the marks of its punches say the same");
    }

    [Fact]
    public void RN_162_a_row_calculated_before_the_marks_were_stored_answers_the_marks_of_TimeTracking()
    {
        var entry = In($"{Monday}T09:00");
        var exit = Out($"{Monday}T18:00");
        var record = Record(Calculate(Week(Monday, Monday), Later, entry, exit).ShouldHaveSingleItem());
        record.SegmentsJson = Unmarked(record.SegmentsJson);
        Dictionary<Guid, PunchEvidence> evidence = new()
        {
            [entry.PunchId] = new(entry.PunchId, entry.At, "ServerObserved", true, true),
        };

        var segment = WorkdayViews.Of(record, evidence).Segments.ShouldHaveSingleItem();

        (segment.Start!.IsCorrected, segment.Start.IsDisputed).ShouldBe((true, true), "the window of a row written before part 22a-2 (SUPUESTO)");
        (segment.End!.IsCorrected, segment.End.IsDisputed).ShouldBe((false, false), "TimeTracking does not answer for it");
    }

    [Fact]
    public void Every_punch_of_a_row_is_found_the_linked_and_the_invalidated_too()
    {
        var entry = In($"{Monday}T09:00");
        var voided = Out($"{Monday}T12:00", PunchStatusCode.Invalidated);
        var exit = Out($"{Monday}T18:00");
        var record = Record(Calculate(Week(Monday, Monday), Later, entry, voided, exit).ShouldHaveSingleItem());

        WorkdayViews.PunchesOf(record).ShouldBe([entry.PunchId, exit.PunchId], ignoreOrder: true);
        WorkdayViews.AllPunchesOf(record).ShouldBe([entry.PunchId, voided.PunchId, exit.PunchId], ignoreOrder: true);
    }

    [Fact]
    public void RN_026_the_breaks_deducted_and_the_alerts_of_the_breaks_are_shown()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var meal = new PlannedBreak(BreakKind.Meal, new Interval(At($"{Monday}T14:00"), At($"{Monday}T15:00")), Duration.FromMinutes(30), false, false);
        var rest = new PlannedBreak(BreakKind.Rest, new Interval(At($"{Monday}T11:00"), At($"{Monday}T11:15")), Duration.FromMinutes(15), true, false);
        var days = Week(Monday, Monday);
        days[1] = Plain(Day(Monday), MexicoCity, shift) with { PlannedBreaks = [meal, rest] };
        var entry = In($"{Monday}T09:00");
        var exit = Out($"{Monday}T18:00");
        var record = Record(Calculate(days, Later, entry, exit).ShouldHaveSingleItem());

        var view = WorkdayViews.Of(record, Observed(entry, exit));

        view.DeductedBreaks.ShouldBe([new WorkdayDeductedBreakView("Meal", 30, 30)]);
        view.Incidents.ShouldBe([new WorkdayIncidentView("BreakNotRecorded", null, null, "Rest", 15, null)]);
    }

    [Fact]
    public void RN_026_the_breaks_without_their_type_and_the_breaks_pending_them_are_read_back_apart_from_the_view_and_a_row_written_before_has_none()
    {
        var shift = Shift(($"{Monday}T09:00", $"{Monday}T18:00"));
        var rest = new PlannedBreak(BreakKind.Rest, new Interval(At($"{Monday}T14:30"), At($"{Monday}T14:45")), Duration.FromMinutes(15), true, false);
        var meal = new PlannedBreak(BreakKind.Meal, new Interval(At($"{Monday}T14:00"), At($"{Monday}T15:00")), Duration.FromMinutes(30), false, false);
        var days = Week(Monday, Monday);
        days[1] = Plain(Day(Monday), MexicoCity, shift) with { PlannedBreaks = [rest, meal] };
        var entry = In($"{Monday}T09:00");
        var untyped = BreakStart($"{Monday}T14:20") with { BreakType = null };
        var back = BreakEnd($"{Monday}T14:40") with { At = At($"{Monday}T14:40") + Duration.FromSeconds(30) };
        var exit = Out($"{Monday}T18:00");
        var record = Record(Calculate(days, Later, entry, untyped, back, exit).ShouldHaveSingleItem());

        var unclassified = WorkdayViews.UnclassifiedOf(record).ShouldNotBeNull();

        unclassified.Breaks.ShouldBe([new StoredUnclassifiedBreak(untyped.PunchId, "2027-03-08T20:20:00.000Z", "2027-03-08T20:40:30.000Z")]);
        unclassified.Minutes.ShouldBe(20, "the floor of 20:30, once");
        unclassified.PendingBreaks.Select(static pending => (pending.Type, pending.WindowStart, pending.WindowEnd, pending.ExpectedMinutes, pending.Ordinal))
            .ShouldBe([
                ("Meal", "2027-03-08T20:00:00.000Z", "2027-03-08T21:00:00.000Z", 30, (int?)1),
                ("Rest", "2027-03-08T20:30:00.000Z", "2027-03-08T20:45:00.000Z", 15, (int?)0),
            ]);
        unclassified.PendingBreaks.ShouldAllBe(pending => pending.ReservedBy!.SequenceEqual(new[] { untyped.PunchId }));

        // The view of the API (part 16b) shows them apart from the breaks deducted, without the ids of the punches, with their minutes and the cause of
        // Provisional; no deduction and no alert.
        var view = WorkdayViews.Of(record, Observed(entry, untyped, back, exit));
        view.DeductedBreaks.ShouldBeEmpty();
        view.Incidents.ShouldBeEmpty();
        view.Flags.ShouldBe(["Provisional", "UnclassifiedBreakPending"]);
        view.UnclassifiedBreaks.ShouldBe([new WorkdayUnclassifiedBreakView("2027-03-08T20:20:00.000Z", "2027-03-08T20:40:30.000Z")]);
        view.PendingBreaks.ShouldBe([
            new WorkdayPendingBreakView("Meal", "2027-03-08T20:00:00.000Z", "2027-03-08T21:00:00.000Z", 30),
            new WorkdayPendingBreakView("Rest", "2027-03-08T20:30:00.000Z", "2027-03-08T20:45:00.000Z", 15),
        ]);
        (view.Totals.EffectiveMinutes, view.Totals.NonComputableBreakMinutes, view.Totals.ProvisionalMinutes, view.Totals.UnclassifiedBreakMinutes)
            .ShouldBe((540, 0, 20, (int?)20));

        // A row stored before the links: its pending breaks have neither ordinal nor punches that reserve them, unknown and not rebuilt from the instants.
        var unlinked = System.Text.Json.Nodes.JsonNode.Parse(record.SegmentsJson)!.AsObject();
        foreach (var pending in unlinked["pendingBreaks"]!.AsArray())
        {
            pending!.AsObject().Remove("ordinal").ShouldBeTrue();
            pending.AsObject().Remove("reservedBy").ShouldBeTrue();
        }

        record.SegmentsJson = unlinked.ToJsonString();
        WorkdayViews.UnclassifiedOf(record).ShouldNotBeNull().PendingBreaks.ShouldAllBe(static pending => pending.Ordinal == null && pending.ReservedBy == null);

        // A row calculated before part 16a of the alignment has no array: unknown (null), not zero, and it is not recalculated to fill them.
        var root = System.Text.Json.Nodes.JsonNode.Parse(record.SegmentsJson)!.AsObject();
        root.Remove("unclassifiedBreaks").ShouldBeTrue();
        root.Remove("unclassifiedBreakMinutes").ShouldBeTrue();
        root.Remove("pendingBreaks").ShouldBeTrue();
        record.SegmentsJson = root.ToJsonString();
        WorkdayViews.UnclassifiedOf(record).ShouldBeNull();
        var written = WorkdayViews.Of(record, Observed(entry, untyped, back, exit));
        written.Segments.ShouldHaveSingleItem().Breaks.ShouldHaveSingleItem();
        (written.UnclassifiedBreaks, written.PendingBreaks).ShouldBe((null, null), "unknown, never an empty list");

        // The code of the previous version (part 16a, version 4) rewrites the row without the new columns (expand, or after a rollback): whatever they
        // keep, unknown and no cause.
        record.CalculationVersion = 4;
        var older = WorkdayViews.Of(record, Observed(entry, untyped, back, exit));
        older.Totals.UnclassifiedBreakMinutes.ShouldBeNull();
        older.Flags.ShouldBe(["Provisional"]);
    }

    [Fact]
    public void RN_031_the_flags_are_named_in_their_order_and_none_is_left_out()
    {
        var all = Enum.GetValues<WorkdayStates>().Aggregate(WorkdayStates.None, static (flags, flag) => flags | flag);

        WorkdayViews.Flags(all).ShouldBe(["Open", "Incomplete", "Provisional", "Corrected", "Disputed", "PostClose", "NoAgreement", "Exempt", "UnclassifiedBreakPending"]);
        WorkdayViews.Flags(all).ShouldBe(Enum.GetNames<WorkdayStates>().Where(static name => name != nameof(WorkdayStates.None)), ignoreOrder: true,
            "a flag added to the states and not to the order of RN-031 would not be shown");
        WorkdayViews.Flags(WorkdayStates.None).ShouldBeEmpty();
        WorkdayViews.Flags(WorkdayStates.Exempt | WorkdayStates.Open).ShouldBe(["Open", "Exempt"]);
    }

    [Fact]
    public void The_flags_of_a_row_are_its_columns()
    {
        var entry = In($"{Monday}T09:00");
        var exit = Out($"{Monday}T18:00");
        var record = Record(Calculate(Week(Monday, Monday), Later, entry, exit).ShouldHaveSingleItem());
        record.IsProvisional = true;
        record.IsPostClose = true;
        record.HasNoAgreement = true;

        WorkdayViews.Of(record, Observed(entry, exit)).Flags.ShouldBe(["Provisional", "PostClose", "NoAgreement"]);
    }

    private static WorkdayRecord Record(WorkdayResult workday) => WorkdayRecords.New(Ana, workday, Placement, Sources);

    // The segments as a row calculated before part 22a-2 kept them: its punches without the marks corrected and disputed.
    private static string Unmarked(string segmentsJson)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(segmentsJson)!;
        foreach (var segment in root["segments"]!.AsArray())
        {
            foreach (var punch in new[] { segment!["start"], segment["end"] }.Concat(segment["breaks"]!.AsArray().SelectMany(static taken => new[] { taken!["start"], taken["end"] })))
            {
                if (punch is System.Text.Json.Nodes.JsonObject marked)
                {
                    marked.Remove("corrected").ShouldBeTrue();
                    marked.Remove("disputed").ShouldBeTrue();
                }
            }
        }

        return root.ToJsonString();
    }

    private static Dictionary<Guid, PunchEvidence> Observed(params WorkdayPunch[] punches) =>
        punches.ToDictionary(static punch => punch.PunchId, static punch => new PunchEvidence(punch.PunchId, punch.At, "ServerObserved", false, false));

    private static LegalParameterValue Legal(string key, string json) =>
        new(Guid.CreateVersion7(), key, JsonDocument.Parse(json).RootElement, new LocalDate(2026, 5, 1), null, LegalLevel.Fixed, ImprovementDirection.None, "LFT", "LFT-2026-05");
}
