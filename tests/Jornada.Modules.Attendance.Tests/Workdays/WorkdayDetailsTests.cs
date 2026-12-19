using System.Text.Json;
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
/// The detail of a day (BLK-F1-022 part 22a-2, <see cref="WorkdayDetails"/>): its workdays as the lists answer them, each punch with its original value and
/// its value in force, the corrections with who did each step and when, and the notes of the worker. Every time shown takes its evidence from the same
/// rule (<see cref="WorkdayViews.EvidenceOf"/>): a time a correction declared is never shown as certified (RN-007, 07 §4.7).
/// </summary>
public sealed class WorkdayDetailsTests
{
    private const string Monday = "2027-03-08";

    private static readonly LocalDate Day = new(2027, 3, 8);

    private static readonly Instant Later = Instant.FromUtc(2027, 3, 20, 0, 0);

    private static readonly EmployeeId Ana = EmployeeId.From(new Guid("0193a1b2-0000-7000-8000-000000000001"));

    private static readonly UserId Mariana = UserId.From(new Guid("0193a1b2-0000-7000-8000-0000000000a1"));

    private static readonly UserId AnaUser = UserId.From(new Guid("0193a1b2-0000-7000-8000-0000000000a2"));

    private static readonly UserId Gone = UserId.From(new Guid("0193a1b2-0000-7000-8000-0000000000a3"));

    private static readonly WorkdayPlacement Placement = new(
        new Guid("0193a1b2-0000-7000-8000-0000000000e1"), new Guid("0193a1b2-0000-7000-8000-0000000000c1"), new Guid("0193a1b2-0000-7000-8000-0000000000d1"));

    private static readonly WorkdayRuleSetSources Sources = new(
        new WorkdayPolicies(
            Duration.FromMinutes(240), Duration.FromHours(6), Duration.FromHours(4), Duration.FromHours(16), Duration.FromSeconds(60), Duration.FromMinutes(5),
            true, null, Duration.FromMinutes(10), Duration.FromDays(2)),
        [Legal(LegalParameterKeys.DailyMaxHoursDay, "8")]);

    private static readonly Dictionary<UserId, string> Names = new() { [Mariana] = "Mariana López", [AnaUser] = "Ana Ruiz" };

    [Fact]
    public void RN_162_a_corrected_punch_shows_its_original_value_and_its_value_in_force_each_with_the_evidence_of_its_own_time()
    {
        // The server observed the entry at 09:00; Mariana proposed 08:40 and Ana accepted it. The workday was calculated with 08:40.
        var entry = Punch(PunchTypeCode.ClockIn, $"{Monday}T08:40", corrected: true);
        var exit = Out($"{Monday}T18:00");
        var record = Record(entry, exit);
        var observed = At($"{Monday}T09:00");
        var correction = Correction(
            entry.PunchId, "ChangeTime", "Accepted", proposedAt: entry.At, steps:
            [
                Step("Proposed", null, "PendingEmployee", "Proposer", Mariana, $"{Monday}T19:00"),
                Step("Accepted", "PendingEmployee", "Accepted", "AffectedEmployee", AnaUser, $"{Monday}T19:30"),
            ]);
        var day = new DayRecord(
            [Recorded(entry, observed, "ServerObserved", corrected: true), Recorded(exit, exit.At, "ServerObserved")],
            [correction],
            []);

        var detail = WorkdayDetails.Of(Day, [record], day, Names);

        detail.WorkdayDate.ShouldBe(Monday);
        var punch = detail.Punches[0];
        (punch.PunchId, punch.Folio, punch.Channel).ShouldBe((entry.PunchId, "J-AAAAA-AAAAA", "Mobile"));
        punch.Original.ShouldBe(new WorkdayPunchValueView("ClockIn", null, "2027-03-08T15:00:00.000Z", "2027-03-08T09:00:00.000-06:00", "ServerObserved", false));
        punch.InForce.ShouldBe(
            new WorkdayPunchValueView("ClockIn", null, "2027-03-08T14:40:00.000Z", "2027-03-08T08:40:00.000-06:00", "UnanchoredEstimate", true),
            "08:40 was declared in the correction: never shown as certified");
        (punch.IsCorrected, punch.IsDisputed, punch.Status).ShouldBe((true, false, "Valid"));
        punch.TimeBound.ShouldBe(new WorkdayTimeBoundView("2027-03-08T15:00:00.000Z", "2027-03-08T15:00:00.000Z"), "online, the receipt is both ends");
        (punch.OccurredAtSource, punch.CaptureTime, punch.CaptureTimeZone, punch.ReferenceTimeZone)
            .ShouldBe(("ServerReceipt", "2027-03-08T07:00:00.000-08:00", "America/Tijuana", "America/Mexico_City"), "the recorded time on the wall of its capture");
        var start = detail.Workdays.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem().Start.ShouldNotBeNull();
        (start.OccurredAt, start.TimeEvidenceStatus, start.IsCorrected).ShouldBe((punch.InForce.OccurredAt, punch.InForce.TimeEvidenceStatus, true),
            "the workday and the punch say the same of the same time");

        var shown = detail.Corrections.ShouldHaveSingleItem();
        (shown.CorrectionId, shown.Kind, shown.Status, shown.TargetPunchId, shown.WorkdayDate)
            .ShouldBe((correction.CorrectionId, "ChangeTime", "Accepted", (Guid?)entry.PunchId, Monday));
        shown.Proposed.ShouldBe(new WorkdayProposedValueView(null, "2027-03-08T14:40:00.000Z", "2027-03-08T08:40:00.000-06:00", "UnanchoredEstimate", true, null));
        shown.ProposedBy.ShouldBe(new WorkdayActorView("User", "Proposer", "Mariana López"));
        shown.Steps.Select(static step => (step.EventType, step.Actor, step.RecordedAt)).ShouldBe(
        [
            ("Proposed", new WorkdayActorView("User", "Proposer", "Mariana López"), "2027-03-09T01:00:00.000Z"),
            ("Accepted", new WorkdayActorView("User", "AffectedEmployee", "Ana Ruiz"), "2027-03-09T01:30:00.000Z"),
        ], "who corrected it and when (RF-MAR-013, RF-COR-007)");
        shown.AppliedAt.ShouldBe("2027-03-09T01:30:00.000Z");
    }

    [Fact]
    public void RN_007_a_time_in_force_equal_to_the_recorded_one_keeps_its_evidence_and_an_estimate_stays_one()
    {
        // A correction changed the type of the exit, not its time; the break was captured offline with an anchor.
        var entry = In($"{Monday}T09:00");
        var meal = BreakStart($"{Monday}T13:00");
        var back = BreakEnd($"{Monday}T13:30");
        var exit = Punch(PunchTypeCode.ClockOut, $"{Monday}T18:00", corrected: true);
        var record = Record(entry, meal, back, exit);
        var day = new DayRecord(
            [
                Recorded(entry, entry.At, "ServerObserved"),
                Recorded(meal, meal.At, "AnchoredEstimate", breakType: PunchBreakTypeCode.Meal),
                Recorded(back, back.At, "AnchoredEstimate"),
                Recorded(exit, exit.At, "ServerObserved", corrected: true, recordedType: PunchTypeCode.BreakStart),
            ],
            [],
            []);

        var detail = WorkdayDetails.Of(Day, [record], day, Names);

        var changed = detail.Punches.Single(punch => punch.PunchId == exit.PunchId);
        (changed.Original.Type, changed.InForce.Type).ShouldBe(("BreakStart", "ClockOut"));
        (changed.InForce.TimeEvidenceStatus, changed.InForce.IsEstimated).ShouldBe(("ServerObserved", false), "the time is the one the server observed");
        var offline = detail.Punches.Single(punch => punch.PunchId == meal.PunchId);
        (offline.Original.TimeEvidenceStatus, offline.Original.IsEstimated, offline.InForce.IsEstimated).ShouldBe(("AnchoredEstimate", true, true));
        (offline.Original.BreakType, offline.InForce.BreakType).ShouldBe(("Meal", "Meal"));
        offline.TimeBound.NotBefore.ShouldBeNull("an estimate has no start of window here (RN-007)");
        detail.Punches.Select(static punch => punch.PunchId).ShouldBe([entry.PunchId, meal.PunchId, back.PunchId, exit.PunchId]);
    }

    [Fact]
    public void RN_164_a_proposal_without_a_punch_yet_is_declared_and_a_step_of_the_system_or_of_someone_gone_has_no_name()
    {
        var entry = In($"{Monday}T09:00");
        var record = Record(entry);
        var add = Correction(
            null, "AddPunch", "NoResponse", proposedAt: At($"{Monday}T18:00"), proposedType: PunchTypeCode.ClockOut, proposedBy: Gone, steps:
            [
                Step("Proposed", null, "PendingEmployee", "Proposer", Gone, $"{Monday}T19:00"),
                Step("NoResponse", "PendingEmployee", "NoResponse", "System", null, $"{Monday}T23:00", kind: "System"),
            ]);
        var note = new AnnotationOfDay(Guid.CreateVersion7(), entry.PunchId, "Llegué antes; el kiosco no servía.", At($"{Monday}T09:10"));
        var day = new DayRecord([Recorded(entry, entry.At, "ServerObserved")], [add], [note]);

        var detail = WorkdayDetails.Of(Day, [record], day, Names);

        var shown = detail.Corrections.ShouldHaveSingleItem();
        shown.Proposed.ShouldBe(new WorkdayProposedValueView(
            "ClockOut", "2027-03-09T00:00:00.000Z", "2027-03-08T18:00:00.000-06:00", "UnanchoredEstimate", true, null), "declared, in the zone of the day");
        shown.ProposedBy.DisplayName.ShouldBeNull("a person no longer in the tenant");
        shown.Steps[1].Actor.ShouldBe(new WorkdayActorView("System", "System", null));
        detail.Annotations.ShouldBe([new WorkdayAnnotationView(note.AnnotationId, entry.PunchId, note.Text, "2027-03-08T15:10:00.000Z")]);
        WorkdayDetails.PeopleOf(day).ShouldBe([Gone]);
    }

    [Fact]
    public void A_correction_that_proposes_no_time_shows_none()
    {
        var entry = In($"{Monday}T09:00");
        var record = Record(entry);
        var move = Correction(entry.PunchId, "ReassignWorkdayDate", "PendingEmployee", proposedAt: null, proposedDate: Day.PlusDays(1), steps: []);

        var detail = WorkdayDetails.Of(Day, [record], new DayRecord([Recorded(entry, entry.At, "ServerObserved")], [move], []), Names);

        detail.Corrections.ShouldHaveSingleItem().Proposed.ShouldBe(new WorkdayProposedValueView(null, null, null, null, null, "2027-03-09"));
    }

    private static WorkdayRecord Record(params WorkdayPunch[] punches) =>
        WorkdayRecords.New(Ana, Calculate(Week(Monday, Monday), Later, punches).ShouldHaveSingleItem(), Placement, Sources);

    private static PunchOfDay Recorded(
        WorkdayPunch punch,
        Instant recordedAt,
        string evidence,
        bool corrected = false,
        PunchTypeCode? recordedType = null,
        PunchBreakTypeCode? breakType = null)
    {
        var inForce = new PunchInForce(
            punch.PunchId, punch.Type, punch.At, recordedAt, punch.Status, corrected, punch.Disputed, breakType ?? Break(punch), Day);
        return new PunchOfDay(
            inForce,
            recordedType ?? punch.Type,
            breakType ?? Break(punch),
            recordedAt,
            evidence,
            evidence == "ServerObserved" ? "ServerReceipt" : "MonotonicEstimate",
            evidence == "ServerObserved" ? recordedAt : null,
            "J-AAAAA-AAAAA",
            "Mobile",
            "America/Tijuana",
            "America/Mexico_City");
    }

    private static PunchBreakTypeCode? Break(WorkdayPunch punch) =>
        punch.BreakType is { } kind ? Enum.Parse<PunchBreakTypeCode>(kind.ToString()) : null;

    private static CorrectionOfDay Correction(
        Guid? target,
        string kind,
        string status,
        Instant? proposedAt,
        IReadOnlyList<CorrectionStepOfDay> steps,
        PunchTypeCode? proposedType = null,
        LocalDate? proposedDate = null,
        UserId? proposedBy = null) =>
        new(
            Guid.CreateVersion7(),
            Day,
            kind,
            "Manager",
            status,
            target,
            null,
            null,
            proposedType,
            proposedAt,
            proposedDate,
            proposedBy ?? Mariana,
            At($"{Monday}T19:00"),
            steps.Count > 0 ? steps[^1].RecordedAt : At($"{Monday}T19:00"),
            null,
            status == "Accepted" ? steps[^1].RecordedAt : null,
            steps);

    private static CorrectionStepOfDay Step(string type, string? from, string to, string role, UserId? actor, string local, string kind = "User") =>
        new(Guid.CreateVersion7(), type, from, to, role, kind, actor, At(local));

    private static LegalParameterValue Legal(string key, string json) =>
        new(Guid.CreateVersion7(), key, JsonDocument.Parse(json).RootElement, new LocalDate(2026, 5, 1), null, LegalLevel.Fixed, ImprovementDirection.None, "LFT", "LFT-2026-05");
}
