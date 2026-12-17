using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The detail of one day of a worker (07 <c>GET /me/workdays/{workdayDate}</c> and <c>GET /employees/{employeeId}/workdays/{workdayDate}</c>; RF-MAR-013,
/// RF-COR-007, UX-021, UX-055): its calculated workdays, as the lists answer them; each of their punches as it was recorded and as it is in force; the
/// corrections that touch the day, with who did each step and when; and the notes of the worker about those punches (D30).
/// </summary>
/// <param name="WorkdayDate">The date, <c>yyyy-MM-dd</c> in the reference zone of its workdays.</param>
/// <param name="Workdays">Its calculated workdays, by their place in the date (above 1, a double shift).</param>
/// <param name="Punches">Every punch of those workdays, invalidated ones included, by their time in force.</param>
/// <param name="Corrections">The corrections of the day, by when they were proposed.</param>
/// <param name="Annotations">The notes of the worker about those punches, oldest first.</param>
internal sealed record WorkdayDetail(
    string WorkdayDate,
    IReadOnlyList<WorkdayView> Workdays,
    IReadOnlyList<WorkdayDetailPunchView> Punches,
    IReadOnlyList<WorkdayCorrectionView> Corrections,
    IReadOnlyList<WorkdayAnnotationView> Annotations);

/// <summary>
/// A punch of the day with its original value, which never changes (P-1), and its value in force (RN-162). How certain each time is goes with the time
/// (<see cref="WorkdayViews.EvidenceOf"/>): a time a correction declared is never shown as certified (RN-007, 07 §4.7).
/// </summary>
/// <param name="PunchId">The punch.</param>
/// <param name="Folio">Its readable folio (RF-MAR-012).</param>
/// <param name="Channel">How it arrived (06 <c>Channel</c>): <c>Mobile</c>, <c>Web</c>, <c>Kiosk</c> or <c>Correction</c>, among others.</param>
/// <param name="Original">Its value as it was recorded.</param>
/// <param name="InForce">Its value in force now: the original with the accepted and resolved corrections applied.</param>
/// <param name="OccurredAtSource">Where the original time came from (07 <c>occurredAtSource</c>, 06 <c>TrustedTimeSource</c>).</param>
/// <param name="TimeBound">The window of the original time (07 §4.7).</param>
/// <param name="CaptureTime">The original time on the wall of the zone where it was captured, with its offset.</param>
/// <param name="CaptureTimeZone">The IANA zone where it was captured.</param>
/// <param name="ReferenceTimeZone">The IANA reference zone of its workday: the <c>referenceTime</c> of its values are in it.</param>
/// <param name="Status">Its status in force now (RN-180), such as <c>Valid</c>, <c>UnderReview</c> or <c>Invalidated</c>.</param>
/// <param name="IsCorrected">Whether a correction changed or added its value in force now (RN-162).</param>
/// <param name="IsDisputed">Whether a correction resolved by the employer affects its value in force now (RN-162, RN-164).</param>
internal sealed record WorkdayDetailPunchView(
    Guid PunchId,
    string Folio,
    string Channel,
    WorkdayPunchValueView Original,
    WorkdayPunchValueView InForce,
    string OccurredAtSource,
    WorkdayTimeBoundView TimeBound,
    string CaptureTime,
    string CaptureTimeZone,
    string ReferenceTimeZone,
    string Status,
    bool IsCorrected,
    bool IsDisputed);

/// <summary>A value of a punch: its type and its time, with how certain the time is.</summary>
/// <param name="Type"><c>ClockIn</c>, <c>ClockOut</c>, <c>BreakStart</c> or <c>BreakEnd</c>.</param>
/// <param name="BreakType">The type of a break, with a <c>BreakStart</c> when the worker gave it.</param>
/// <param name="OccurredAt">The time, UTC to the millisecond.</param>
/// <param name="ReferenceTime">The same time on the wall of the reference zone, with its offset.</param>
/// <param name="TimeEvidenceStatus">How certain the time is (06 <c>TimeEvidenceStatus</c>, <see cref="WorkdayViews.EvidenceOf"/>).</param>
/// <param name="IsEstimated">Whether the time is an estimate: true unless <paramref name="TimeEvidenceStatus"/> is <c>ServerObserved</c> (07 §4.7).</param>
internal sealed record WorkdayPunchValueView(
    string Type,
    string? BreakType,
    string OccurredAt,
    string ReferenceTime,
    string? TimeEvidenceStatus,
    bool IsEstimated);

/// <summary>The window of the original time of a punch (07 §4.7 <c>timeBound</c>, RN-007).</summary>
/// <param name="NotBefore">Its start: the receipt online; null for an estimate without an anchor.</param>
/// <param name="NotAfter">Its end: the receipt.</param>
internal sealed record WorkdayTimeBoundView(string? NotBefore, string NotAfter);

/// <summary>
/// A correction that touches the day (RN-160…164, RN-187), with who did each step of its life and when (RF-MAR-013 CA1, RF-COR-007). Its texts (the
/// reason, the comment of a rejection, the justification and the evidence of HR) are in its own detail (<c>GET /corrections/{correctionId}</c>).
/// </summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="WorkdayDate">The workday it corrects, <c>yyyy-MM-dd</c>.</param>
/// <param name="Kind">What it changes: <c>AddPunch</c>, <c>ChangeTime</c>, <c>ChangeType</c>, <c>InvalidatePunch</c> or <c>ReassignWorkdayDate</c>.</param>
/// <param name="Origin">Who started it: <c>Employee</c>, <c>Manager</c>, <c>Hr</c> or <c>Objection</c>.</param>
/// <param name="Status">Its status (RN-187), such as <c>PendingEmployee</c>, <c>Accepted</c> or <c>EmployerResolved</c>.</param>
/// <param name="TargetPunchId">The punch it corrects; null for an <c>AddPunch</c>.</param>
/// <param name="CreatedPunchId">The punch an applied <c>AddPunch</c> created.</param>
/// <param name="ParentCorrectionId">The correction it counterproposes or corrects.</param>
/// <param name="Proposed">The value it proposes.</param>
/// <param name="ProposedBy">Who proposed or requested it.</param>
/// <param name="ProposedAt">When, UTC to the millisecond.</param>
/// <param name="StatusChangedAt">When its status last changed.</param>
/// <param name="ResponseDueAt">Until when the worker may answer (RN-163); null when no time counts.</param>
/// <param name="AppliedAt">When it changed the value in force (RN-162); null while it has not.</param>
/// <param name="Steps">Every step of its life, in order, each with its actor and its time.</param>
internal sealed record WorkdayCorrectionView(
    Guid CorrectionId,
    string WorkdayDate,
    string Kind,
    string Origin,
    string Status,
    Guid? TargetPunchId,
    Guid? CreatedPunchId,
    Guid? ParentCorrectionId,
    WorkdayProposedValueView Proposed,
    WorkdayActorView ProposedBy,
    string ProposedAt,
    string StatusChangedAt,
    string? ResponseDueAt,
    string? AppliedAt,
    IReadOnlyList<WorkdayCorrectionStepView> Steps);

/// <summary>The value a correction proposes; what its kind does not propose is null.</summary>
/// <param name="Type">The proposed type (<c>AddPunch</c>, <c>ChangeType</c>).</param>
/// <param name="OccurredAt">The proposed time (<c>AddPunch</c>, <c>ChangeTime</c>), UTC to the millisecond.</param>
/// <param name="ReferenceTime">The same time on the wall of the reference zone of the punch or, before an <c>AddPunch</c> creates it, of the day.</param>
/// <param name="TimeEvidenceStatus">How certain the proposed time is: declared, never observed (<see cref="WorkdayViews.EvidenceOf"/>).</param>
/// <param name="IsEstimated">Whether the proposed time is an estimate; null without a proposed time.</param>
/// <param name="WorkdayDate">The proposed workday (<c>ReassignWorkdayDate</c>), <c>yyyy-MM-dd</c>.</param>
internal sealed record WorkdayProposedValueView(
    string? Type,
    string? OccurredAt,
    string? ReferenceTime,
    string? TimeEvidenceStatus,
    bool? IsEstimated,
    string? WorkdayDate);

/// <summary>Who did a step of a correction.</summary>
/// <param name="Kind"><c>User</c> or <c>System</c> (06 §1.4 <c>[E]</c>).</param>
/// <param name="Role">The part they played (06 <c>ActorRole</c>): <c>Proposer</c>, <c>AffectedEmployee</c>, <c>Approver</c>, <c>Hr</c> or <c>System</c>.</param>
/// <param name="DisplayName">The name the tenant shows of the person; null for the system or a person no longer in the tenant.</param>
internal sealed record WorkdayActorView(string Kind, string Role, string? DisplayName);

/// <summary>A step in the life of a correction.</summary>
/// <param name="EventId">The step.</param>
/// <param name="EventType">What happened, such as <c>Proposed</c>, <c>Accepted</c>, <c>Rejected</c> or <c>EmployerResolved</c>.</param>
/// <param name="FromStatus">The status before it; null for the first step.</param>
/// <param name="ToStatus">The status after it.</param>
/// <param name="Actor">Who did it.</param>
/// <param name="RecordedAt">When, UTC to the millisecond.</param>
internal sealed record WorkdayCorrectionStepView(Guid EventId, string EventType, string? FromStatus, string ToStatus, WorkdayActorView Actor, string RecordedAt);

/// <summary>A note of the worker about a punch of the day (D30): it never changes the punch.</summary>
/// <param name="AnnotationId">The note.</param>
/// <param name="PunchId">The punch it is about.</param>
/// <param name="Text">What the worker wrote; null once the retention suppressed it.</param>
/// <param name="RecordedAt">When it was saved, UTC to the millisecond.</param>
internal sealed record WorkdayAnnotationView(Guid AnnotationId, Guid PunchId, string? Text, string RecordedAt);

/// <summary>
/// Builds <see cref="WorkdayDetail"/> from the rows of <c>att.WorkdayRecord</c> of a date and what TimeTracking keeps of that day
/// (<see cref="DayRecord"/>): pure, without I/O or clock.
/// </summary>
/// <remarks>
/// Every time shown takes its evidence from <see cref="WorkdayViews.EvidenceOf"/>: the time recorded keeps the evidence of the punch, and any other one
/// (in force after a correction, or proposed) is <c>UnanchoredEstimate</c>. The workdays answer their punches as calculated (time, status and marks); the
/// punches of the detail answer their value in force now, so the two can differ only while a recalculation is pending.
/// </remarks>
internal static class WorkdayDetails
{
    private const string System = "System";

    /// <summary>The ids of the people who proposed the corrections of <paramref name="day"/> or did a step of them, each once.</summary>
    public static IReadOnlyCollection<UserId> PeopleOf(DayRecord day)
    {
        ArgumentNullException.ThrowIfNull(day);
        HashSet<UserId> people = [.. day.Corrections.Select(static correction => correction.ProposedBy)];
        people.UnionWith(day.Corrections.SelectMany(static correction => correction.Steps).Select(static step => step.Actor).OfType<UserId>());
        return people;
    }

    /// <summary>The detail of <paramref name="date"/> with its <paramref name="rows"/>, what TimeTracking keeps of it and the names of the people.</summary>
    public static WorkdayDetail Of(LocalDate date, IReadOnlyList<WorkdayRecord> rows, DayRecord day, IReadOnlyDictionary<UserId, string> names)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(day);
        ArgumentNullException.ThrowIfNull(names);
        var evidence = day.Punches.ToDictionary(static punch => punch.Punch.PunchId, static punch => punch.Evidence);
        var zones = day.Punches.ToDictionary(static punch => punch.Punch.PunchId, static punch => Zone(punch.ReferenceTimeZone));
        var dayZone = rows.Count > 0 ? Zone(rows[0].ReferenceTimeZone) : null;
        return new WorkdayDetail(
            LocalDatePattern.Iso.Format(date),
            [.. rows.Select(row => WorkdayViews.Of(row, evidence))],
            [.. day.Punches.Select(Punch)],
            [.. day.Corrections.Select(correction => Correction(correction, evidence, zones, dayZone, names))],
            [.. day.Annotations.Select(static note => new WorkdayAnnotationView(note.AnnotationId, note.PunchId, note.Text, UtcText(note.RecordedAt)))]);
    }

    private static WorkdayDetailPunchView Punch(PunchOfDay punch)
    {
        var zone = Zone(punch.ReferenceTimeZone);
        var inForce = punch.Punch;
        return new WorkdayDetailPunchView(
            inForce.PunchId,
            punch.Folio,
            punch.Channel,
            Value(punch.RecordedType, punch.RecordedBreakType, punch.RecordedAt, zone, punch.Evidence),
            Value(inForce.Type, inForce.BreakType, inForce.At, zone, punch.Evidence),
            punch.TimeSource,
            new WorkdayTimeBoundView(punch.NotBefore is { } start ? UtcText(start) : null, UtcText(inForce.ReceivedAt)),
            Wall(punch.RecordedAt, Zone(punch.CaptureTimeZone)),
            punch.CaptureTimeZone,
            punch.ReferenceTimeZone,
            inForce.Status.ToString(),
            inForce.Corrected,
            inForce.Disputed);
    }

    private static WorkdayPunchValueView Value(PunchTypeCode type, PunchBreakTypeCode? breakType, Instant at, DateTimeZone zone, PunchEvidence evidence)
    {
        var status = WorkdayViews.EvidenceOf(evidence, at);
        return new WorkdayPunchValueView(type.ToString(), breakType?.ToString(), UtcText(at), Wall(at, zone), status, WorkdayViews.IsEstimated(status));
    }

    private static WorkdayCorrectionView Correction(
        CorrectionOfDay correction,
        Dictionary<Guid, PunchEvidence> evidence,
        Dictionary<Guid, DateTimeZone> zones,
        DateTimeZone? dayZone,
        IReadOnlyDictionary<UserId, string> names)
    {
        // The punch the proposed time is about: the one it corrects or, once applied, the one an AddPunch created. Its zone and its evidence decide how the
        // proposed time reads; before an AddPunch creates its punch, the time was only declared.
        var punch = correction.TargetPunchId ?? correction.CreatedPunchId;
        var zone = punch is { } id && zones.TryGetValue(id, out var found) ? found : dayZone;
        string? status = null;
        if (correction.ProposedOccurredAt is { } proposed)
        {
            status = WorkdayViews.EvidenceOf(punch is { } known ? evidence.GetValueOrDefault(known) : null, proposed) ?? WorkdayViews.UnanchoredEstimate;
        }

        return new WorkdayCorrectionView(
            correction.CorrectionId,
            LocalDatePattern.Iso.Format(correction.WorkdayDate),
            correction.Kind,
            correction.Origin,
            correction.Status,
            correction.TargetPunchId,
            correction.CreatedPunchId,
            correction.ParentCorrectionId,
            new WorkdayProposedValueView(
                correction.ProposedType?.ToString(),
                correction.ProposedOccurredAt is { } at ? UtcText(at) : null,
                correction.ProposedOccurredAt is { } local && zone is not null ? Wall(local, zone) : null,
                status,
                status is null ? null : WorkdayViews.IsEstimated(status),
                correction.ProposedWorkdayDate is { } date ? LocalDatePattern.Iso.Format(date) : null),
            new WorkdayActorView("User", "Proposer", names.GetValueOrDefault(correction.ProposedBy)),
            UtcText(correction.ProposedAt),
            UtcText(correction.StatusChangedAt),
            correction.ResponseDueAt is { } due ? UtcText(due) : null,
            correction.AppliedAt is { } applied ? UtcText(applied) : null,
            [
                .. correction.Steps.Select(step => new WorkdayCorrectionStepView(
                    step.EventId,
                    step.EventType,
                    step.FromStatus,
                    step.ToStatus,
                    new WorkdayActorView(
                        step.ActorKind, step.ActorRole, step.ActorKind == System || step.Actor is not { } actor ? null : names.GetValueOrDefault(actor)),
                    UtcText(step.RecordedAt))),
            ]);
    }

    private static string UtcText(Instant at) => WorkdayViews.InstantText.Format(at);

    private static string Wall(Instant at, DateTimeZone zone) => WorkdayViews.OffsetText.Format(at.InZone(zone).ToOffsetDateTime());

    private static DateTimeZone Zone(string zone) =>
        JornadaTzdb.Provider.GetZoneOrNull(zone)
        ?? throw new InvalidOperationException("A stored zone is not in the TZDB: it was validated when the punch was recorded or the workday calculated.");
}
