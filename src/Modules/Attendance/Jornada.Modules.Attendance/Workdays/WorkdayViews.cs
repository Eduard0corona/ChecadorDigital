using System.Text.Json;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>The calculated workdays of a worker in a range (07 §1.5: <c>{"items":[…],"nextCursor":…}</c>).</summary>
/// <param name="Items">The workdays of the range, by date and then by their place in the date.</param>
/// <param name="NextCursor">Always null: a range of 31 days at most fits in one page.</param>
internal sealed record WorkdayPage(IReadOnlyList<WorkdayView> Items, string? NextCursor);

/// <summary>
/// A calculated workday (06 ENT-WorkdayRecord) as the history of the worker and the view of the manager and of HR read it (07 <c>GET /me/workdays</c> and
/// <c>GET /employees/{employeeId}/workdays</c>; RF-MAR-013, RN-031, UX-020, UX-055): its segments with their breaks and punches, its totals, its
/// incidents and its flags. Identifiers, codes, instants and minutes only: never the name of the worker.
/// </summary>
/// <param name="WorkdayDate">Its date (RN-004), <c>yyyy-MM-dd</c> in its reference zone.</param>
/// <param name="Ordinal">Its place among the workdays of its date, from 1; above 1, a double shift (RN-005).</param>
/// <param name="ReferenceTimeZone">The IANA zone of the workday (RN-003): its local times are in it.</param>
/// <param name="DayKind">The kind of the date (RN-041), such as <c>Workday</c> or <c>RestDay</c>.</param>
/// <param name="IsHoliday">Whether the date is a holiday of the worker (RN-048).</param>
/// <param name="WorkMode">The work mode of the date (RN-140).</param>
/// <param name="WorkdayType">The classification that governs (RN-045): <c>Day</c>, <c>Night</c> or <c>Mixed</c>.</param>
/// <param name="ActualWorkdayType">The classification of the time actually worked (INV-07).</param>
/// <param name="Segments">The segments of work, in order.</param>
/// <param name="DeductedBreaks">The breaks of the schedule deducted without being punched (RN-026).</param>
/// <param name="UnclassifiedBreaks">
/// The breaks taken without their type ("pausa sin clasificar, cálculo provisional", RN-026): neither deducted nor credited as a break of a type, apart
/// from the breaks deducted and from those that count or not; null, unknown, for a workday calculated before they were known.
/// </param>
/// <param name="PendingBreaks">
/// The breaks of the schedule those breaks touch, pending classification: neither deducted nor alerted; null, unknown, as <paramref name="UnclassifiedBreaks"/>.
/// </param>
/// <param name="Totals">The minutes of the workday (RN-027).</param>
/// <param name="Incidents">The alerts of the breaks and the anomalies of the punches (RN-022, RN-025, RN-026).</param>
/// <param name="Flags">Its flags (RN-031): <c>Open</c>, <c>Incomplete</c>, <c>Provisional</c>, <c>Corrected</c>, <c>Disputed</c>, <c>PostClose</c>,
/// <c>NoAgreement</c>, <c>Exempt</c> and <c>UnclassifiedBreakPending</c>, in that order, those it has.</param>
/// <param name="CalculatedAt">When it was calculated, UTC to the millisecond.</param>
internal sealed record WorkdayView(
    string WorkdayDate,
    int Ordinal,
    string ReferenceTimeZone,
    string DayKind,
    bool IsHoliday,
    string WorkMode,
    string WorkdayType,
    string ActualWorkdayType,
    IReadOnlyList<WorkdaySegmentView> Segments,
    IReadOnlyList<WorkdayDeductedBreakView> DeductedBreaks,
    IReadOnlyList<WorkdayUnclassifiedBreakView>? UnclassifiedBreaks,
    IReadOnlyList<WorkdayPendingBreakView>? PendingBreaks,
    WorkdayTotalsView Totals,
    IReadOnlyList<WorkdayIncidentView> Incidents,
    IReadOnlyList<string> Flags,
    string CalculatedAt);

/// <summary>A segment of work: from its entry to its exit, with the breaks inside.</summary>
/// <param name="Start">The punch that opens it; null when it lacks it (an exit without an entry, RN-025).</param>
/// <param name="End">The punch that closes it; null while it is open or when the exit is missing (RN-025: no hours are estimated for it).</param>
/// <param name="Breaks">Its breaks, in order.</param>
internal sealed record WorkdaySegmentView(WorkdayPunchView? Start, WorkdayPunchView? End, IReadOnlyList<WorkdayBreakView> Breaks);

/// <summary>A break taken inside a segment.</summary>
/// <param name="Start">The punch that starts it.</param>
/// <param name="End">The punch that ends it; null when the exit of the segment closed it.</param>
/// <param name="ClosedByClockOut">Whether the exit of the segment closed it (RN-026).</param>
internal sealed record WorkdayBreakView(WorkdayPunchView? Start, WorkdayPunchView? End, bool ClosedByClockOut);

/// <summary>
/// A punch of a workday with its value in force (RN-162: the original with the accepted and resolved corrections applied), as the calculation used it. A
/// time that is an estimate says so (RN-007, 07 §4.7): it is never shown as certified.
/// </summary>
/// <param name="PunchId">The punch.</param>
/// <param name="Type">Its type in force: <c>ClockIn</c>, <c>ClockOut</c>, <c>BreakStart</c> or <c>BreakEnd</c>.</param>
/// <param name="BreakType">The type of a break, when the worker gave it.</param>
/// <param name="OccurredAt">Its time in force, UTC to the millisecond.</param>
/// <param name="ReferenceTime">The same time on the wall of the reference zone of the workday, with its offset.</param>
/// <param name="Status">Its status in force when the workday was calculated (RN-180): <c>Valid</c> or <c>UnderReview</c>.</param>
/// <param name="TimeEvidenceStatus">
/// How certain the time shown is (06 <c>TimeEvidenceStatus</c>): that of the time the punch recorded when it is the one shown, <c>UnanchoredEstimate</c>
/// when a correction declared it (<see cref="WorkdayViews.EvidenceOf"/>); null when TimeTracking does not answer for the punch.
/// </param>
/// <param name="IsEstimated">Whether the time is an estimate: true unless <see cref="TimeEvidenceStatus"/> is <c>ServerObserved</c> (07 §4.7).</param>
/// <param name="IsCorrected">
/// Whether a correction changed or added it (RN-162) when the workday was calculated, as its time and its status: the time is then the corrected one, not
/// the original (<see cref="WorkdayViews.MarksOf"/>).
/// </param>
/// <param name="IsDisputed">Whether a correction resolved by the employer affected it (RN-162) when the workday was calculated.</param>
internal sealed record WorkdayPunchView(
    Guid PunchId,
    string Type,
    string? BreakType,
    string OccurredAt,
    string ReferenceTime,
    string Status,
    string? TimeEvidenceStatus,
    bool IsEstimated,
    bool IsCorrected,
    bool IsDisputed);

/// <summary>A break of the schedule deducted from the time worked without being punched (RN-026).</summary>
/// <param name="Type">The type of the break.</param>
/// <param name="ExpectedMinutes">Its minutes in the schedule.</param>
/// <param name="DeductedMinutes">The minutes deducted.</param>
internal sealed record WorkdayDeductedBreakView(string Type, int ExpectedMinutes, int DeductedMinutes);

/// <summary>A break taken without its type, as the API shows it (RN-026 "Pausa sin clasificar, cálculo provisional"): its time, never a type.</summary>
/// <param name="Start">Its start, UTC to the millisecond.</param>
/// <param name="End">Its end, UTC to the millisecond.</param>
internal sealed record WorkdayUnclassifiedBreakView(string Start, string End);

/// <summary>A break of the schedule pending the classification of the breaks without their type that touch its window (RN-026), as the API shows it.</summary>
/// <param name="Type">The type of the break of the schedule.</param>
/// <param name="WindowStart">The start of its window, UTC to the millisecond.</param>
/// <param name="WindowEnd">The end of its window, UTC to the millisecond.</param>
/// <param name="ExpectedMinutes">Its minutes in the schedule.</param>
internal sealed record WorkdayPendingBreakView(string Type, string WindowStart, string WindowEnd, int ExpectedMinutes);

/// <summary>
/// The breaks taken without their type of a workday and the breaks of the schedule pending their classification (RN-026 "Pausa sin clasificar"), as the
/// calculation stored them in <c>SegmentsJson</c>, with the ids of the punches that <see cref="WorkdayView"/> does not carry (part 16b of the alignment
/// of BLK-F1-016 shows them without those ids).
/// </summary>
/// <param name="Breaks">The breaks taken without their type, in order.</param>
/// <param name="Minutes">Their minutes, the floor of their total once (03 §0.1).</param>
/// <param name="PendingBreaks">The breaks of the schedule that a break without its type touches: neither deducted nor alerted.</param>
internal sealed record StoredUnclassifiedBreaks(
    IReadOnlyList<StoredUnclassifiedBreak> Breaks, int Minutes, IReadOnlyList<StoredPendingBreak> PendingBreaks);

/// <summary>A break taken without its type (RN-026 "Pausa sin clasificar"): neither deducted from <c>W_d</c> nor credited as a break of any type.</summary>
/// <param name="BreakStartPunchId">Its <c>BreakStart</c>.</param>
/// <param name="Start">Its start, UTC to the millisecond.</param>
/// <param name="End">Its end, UTC to the millisecond.</param>
internal sealed record StoredUnclassifiedBreak(Guid BreakStartPunchId, string Start, string End);

/// <summary>A break of the schedule pending the classification of the breaks without their type that touch its window (RN-026).</summary>
/// <param name="Type">The type of the break of the schedule.</param>
/// <param name="WindowStart">The start of its window, UTC to the millisecond.</param>
/// <param name="WindowEnd">The end of its window, UTC to the millisecond.</param>
/// <param name="ExpectedMinutes">Its minutes in the schedule.</param>
/// <param name="Ordinal">Its place in the plan of the schedule version of the row (<c>ScheduleVersionId</c>); null, unknown, in a row stored without it.</param>
/// <param name="ReservedBy">
/// The <c>BreakStart</c> without their type that reserve it, in the order stored; null, unknown, in a row stored without them: never rebuilt from the
/// instants or from the schedule in force.
/// </param>
internal sealed record StoredPendingBreak(
    string Type, string WindowStart, string WindowEnd, int ExpectedMinutes, int? Ordinal, IReadOnlyList<Guid>? ReservedBy);

/// <summary>The minutes of a workday (RN-027), each the floor of its own time (03 §0.1).</summary>
/// <param name="ScheduledMinutes">Scheduled for the date.</param>
/// <param name="GrossMinutes">From the first entry to the last exit.</param>
/// <param name="ComputableBreakMinutes">Breaks that count as worked.</param>
/// <param name="NonComputableBreakMinutes">Breaks that do not count.</param>
/// <param name="EarlyArrivalExcludedMinutes">Early arrival left out by the policy.</param>
/// <param name="EffectiveMinutes">Worked (<c>W_d</c>).</param>
/// <param name="ProvisionalMinutes">Of them, from segments with a punch "en revisión" (RN-030).</param>
/// <param name="DisputedMinutes">Of them, from values resolved by the employer (RN-162).</param>
/// <param name="UnclassifiedBreakMinutes">
/// The real closed time of the breaks taken without their type ("pausa sin clasificar, cálculo provisional", RN-026), not their provisional part of
/// <c>W_d</c>: that part is inside <paramref name="ProvisionalMinutes"/>, and its breakdown is pending (MET-018); null, unknown, for a workday
/// calculated before they were known.
/// </param>
/// <param name="NightMinutes">Of the time actually worked, at night (INV-07).</param>
internal sealed record WorkdayTotalsView(
    int ScheduledMinutes,
    int GrossMinutes,
    int ComputableBreakMinutes,
    int NonComputableBreakMinutes,
    int EarlyArrivalExcludedMinutes,
    int EffectiveMinutes,
    int ProvisionalMinutes,
    int DisputedMinutes,
    int? UnclassifiedBreakMinutes,
    int NightMinutes);

/// <summary>An incident of a workday: an alert of its breaks or an anomaly of its punches.</summary>
/// <param name="Code"><c>MissingPunch</c> (RN-025), <c>OutOfSequence</c> (RN-022), <c>BreakNotRecorded</c> or <c>BreakOverrun</c> (RN-026).</param>
/// <param name="PunchType">The type of the punch that is missing (<c>MissingPunch</c>).</param>
/// <param name="PunchId">The punch it is about: the one next to the missing one, the one out of sequence or the start of the long break.</param>
/// <param name="BreakType">The type of the break of the schedule (the alerts of the breaks).</param>
/// <param name="ExpectedMinutes">The minutes of that break in the schedule.</param>
/// <param name="OverMinutes">The minutes over them (<c>BreakOverrun</c>).</param>
internal sealed record WorkdayIncidentView(string Code, string? PunchType, Guid? PunchId, string? BreakType, int? ExpectedMinutes, int? OverMinutes);

/// <summary>
/// Builds <see cref="WorkdayView"/> from a row of <c>att.WorkdayRecord</c> and what TimeTracking says of its punches (<see cref="PunchEvidence"/>): pure,
/// without I/O or clock. The segments, breaks, alerts and anomalies come from <c>SegmentsJson</c> as <see cref="WorkdayRecords"/> writes it.
/// </summary>
internal static class WorkdayViews
{
    /// <summary>The time evidence of a time the server observed (06 <c>TimeEvidenceStatus</c>): the only one that is not an estimate.</summary>
    public const string ServerObserved = "ServerObserved";

    /// <summary>The time evidence of a time declared in a correction (06 <c>TimeEvidenceStatus</c>): never observed, an estimate without an anchor.</summary>
    public const string UnanchoredEstimate = "UnanchoredEstimate";

    /// <summary>Instants of 07 §1.8: RFC 3339 in UTC with milliseconds.</summary>
    public static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>07 <c>OffsetDateTime</c> as the server writes it: <c>2026-11-09T09:02:11.482-06:00</c>.</summary>
    public static readonly OffsetDateTimePattern OffsetText = OffsetDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fffo<+HH:mm>");

    private static readonly InstantPattern StoredInstant = InstantPattern.ExtendedIso;

    private static readonly WorkdayStates[] FlagOrder =
    [
        WorkdayStates.Open, WorkdayStates.Incomplete, WorkdayStates.Provisional, WorkdayStates.Corrected, WorkdayStates.Disputed, WorkdayStates.PostClose,
        WorkdayStates.NoAgreement, WorkdayStates.Exempt, WorkdayStates.UnclassifiedBreakPending,
    ];

    /// <summary>The ids of the punches the segments of <paramref name="record"/> show, each once.</summary>
    public static IReadOnlyCollection<Guid> PunchesOf(WorkdayRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        using var document = JsonDocument.Parse(record.SegmentsJson);
        HashSet<Guid> ids = [];
        foreach (var segment in document.RootElement.GetProperty("segments").EnumerateArray())
        {
            AddId(ids, segment, "start");
            AddId(ids, segment, "end");
            foreach (var taken in segment.GetProperty("breaks").EnumerateArray())
            {
                AddId(ids, taken, "start");
                AddId(ids, taken, "end");
            }
        }

        return ids;
    }

    /// <summary>
    /// The ids of every punch of <paramref name="record"/>, each once: those its segments show, those the calculation linked to it (P-4) and those it left
    /// out as invalidated (<see cref="WorkdayRecords"/>).
    /// </summary>
    public static IReadOnlyCollection<Guid> AllPunchesOf(WorkdayRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        HashSet<Guid> ids = [.. PunchesOf(record)];
        using var document = JsonDocument.Parse(record.SegmentsJson);
        foreach (var name in (ReadOnlySpan<string>)["punches", "invalidated"])
        {
            if (document.RootElement.TryGetProperty(name, out var punches))
            {
                ids.UnionWith(punches.EnumerateArray().Select(static punch => punch.GetGuid()));
            }
        }

        return ids;
    }

    /// <summary>The view of <paramref name="record"/>, with the evidence of its punches by id.</summary>
    public static WorkdayView Of(WorkdayRecord record, IReadOnlyDictionary<Guid, PunchEvidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(evidence);
        var zone = JornadaTzdb.Provider.GetZoneOrNull(record.ReferenceTimeZone)
            ?? throw new InvalidOperationException("The reference zone of a calculated workday is not in the TZDB: the calculation read it from there.");
        using var document = JsonDocument.Parse(record.SegmentsJson);
        var root = document.RootElement;
        var segments = root.GetProperty("segments").EnumerateArray()
            .Select(segment => new WorkdaySegmentView(
                Punch(segment, "start", zone, evidence),
                Punch(segment, "end", zone, evidence),
                [
                    .. segment.GetProperty("breaks").EnumerateArray().Select(taken => new WorkdayBreakView(
                        Punch(taken, "start", zone, evidence), Punch(taken, "end", zone, evidence), taken.GetProperty("closedByClockOut").GetBoolean())),
                ]))
            .ToList();
        var deducted = root.GetProperty("deductedBreaks").EnumerateArray()
            .Select(static deducted => new WorkdayDeductedBreakView(
                deducted.GetProperty("type").GetString()!, deducted.GetProperty("expectedMinutes").GetInt32(), deducted.GetProperty("deductedMinutes").GetInt32()))
            .ToList();
        var unclassified = Unclassified(root);
        List<WorkdayIncidentView> incidents =
        [
            .. root.GetProperty("anomalies").EnumerateArray().Select(Anomaly),
            .. root.GetProperty("alerts").EnumerateArray().Select(Alert),
        ];
        var totals = new WorkdayTotalsView(
            record.ScheduledMinutes,
            record.GrossMinutes,
            record.ComputableBreakMinutes,
            record.NonComputableBreakMinutes,
            record.EarlyArrivalExcludedMinutes,
            record.EffectiveMinutes,
            record.ProvisionalMinutes,
            record.DisputedMinutes,
            WorkdayRecords.UnclassifiedBreakMinutesOf(record),
            root.GetProperty("nightMinutes").GetInt32());
        return new WorkdayView(
            LocalDatePattern.Iso.Format(LocalDate.FromDateOnly(record.WorkdayDate)),
            record.Ordinal,
            record.ReferenceTimeZone,
            record.DayKind,
            record.IsHoliday,
            record.WorkMode,
            record.WorkdayType,
            record.ActualWorkdayType,
            segments,
            deducted,
            unclassified?.Breaks.Select(static taken => new WorkdayUnclassifiedBreakView(taken.Start, taken.End)).ToList(),
            unclassified?.PendingBreaks
                .Select(static pending => new WorkdayPendingBreakView(pending.Type, pending.WindowStart, pending.WindowEnd, pending.ExpectedMinutes))
                .ToList(),
            totals,
            incidents,
            Flags(WorkdayRecords.StatusOf(record)),
            InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(record.CalculatedAtUtc, DateTimeKind.Utc))));
    }

    /// <summary>
    /// The breaks without their type of <paramref name="record"/> and the breaks of the schedule pending them (RN-026 "Pausa sin clasificar"), read next to
    /// <c>deductedBreaks</c>. A row calculated before part 16a of the alignment of BLK-F1-016 lacks them: null, unknown and not zero, as its version
    /// (<see cref="WorkdayRecords.CalculationVersion"/> below 4) says; it is not recalculated to fill them. The JSON is rewritten whole by whoever
    /// calculates the row, so it always says what its own version knew.
    /// </summary>
    public static StoredUnclassifiedBreaks? UnclassifiedOf(WorkdayRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        using var document = JsonDocument.Parse(record.SegmentsJson);
        return Unclassified(document.RootElement);
    }

    private static StoredUnclassifiedBreaks? Unclassified(JsonElement root)
    {
        if (!root.TryGetProperty("unclassifiedBreaks", out var unclassified))
        {
            return null;
        }

        var breaks = unclassified.EnumerateArray()
            .Select(static taken => new StoredUnclassifiedBreak(
                taken.GetProperty("breakStartPunchId").GetGuid(), Stored(taken.GetProperty("start")), Stored(taken.GetProperty("end"))))
            .ToList();
        var pending = root.GetProperty("pendingBreaks").EnumerateArray()
            .Select(static planned => new StoredPendingBreak(
                planned.GetProperty("type").GetString()!,
                Stored(planned.GetProperty("windowStart")),
                Stored(planned.GetProperty("windowEnd")),
                planned.GetProperty("expectedMinutes").GetInt32(),
                planned.TryGetProperty("ordinal", out var ordinal) ? ordinal.GetInt32() : null,
                planned.TryGetProperty("reservedBy", out var reservedBy) ? [.. reservedBy.EnumerateArray().Select(static id => id.GetGuid())] : null))
            .ToList();
        return new StoredUnclassifiedBreaks(breaks, root.GetProperty("unclassifiedBreakMinutes").GetInt32(), pending);
    }

    /// <summary>
    /// How certain <paramref name="shown"/> is as the time of a punch with <paramref name="evidence"/> (RN-007, 07 §4.7): that of the time the punch
    /// recorded when it is the one shown; <see cref="UnanchoredEstimate"/> when it is not, since a correction declared it and the server never observed
    /// it; null when TimeTracking does not answer for the punch. The time shown is the one stored when the workday was calculated, so it is compared with
    /// the time recorded, never with the time in force now: a correction can change that one before the workday is calculated again.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> 06 has no evidence of its own for a time changed by a correction; <c>UnanchoredEstimate</c> keeps <c>isEstimated</c> true exactly
    /// when the evidence is not <c>ServerObserved</c> (TST-096 h) and never shows a corrected time as certified. The time recorded keeps its evidence in
    /// <c>time.Punch</c> and in <c>/me/punches</c>.
    /// </remarks>
    public static string? EvidenceOf(PunchEvidence? evidence, Instant shown) =>
        evidence is null ? null : shown == evidence.RecordedAt ? evidence.TimeEvidenceStatus : UnanchoredEstimate;

    /// <summary>
    /// Whether a time with <paramref name="evidence"/> is an estimate (RN-007, 07 §4.7): anything the server did not observe, and a punch TimeTracking
    /// does not answer for, which is never shown as certified.
    /// </summary>
    public static bool IsEstimated(string? evidence) => evidence != ServerObserved;

    /// <summary>The names of the flags of <paramref name="states"/>, in the order of RN-031.</summary>
    public static IReadOnlyList<string> Flags(WorkdayStates states) => [.. FlagOrder.Where(flag => states.HasFlag(flag)).Select(static flag => flag.ToString())];

    private static WorkdayPunchView? Punch(JsonElement parent, string name, DateTimeZone zone, IReadOnlyDictionary<Guid, PunchEvidence> evidence)
    {
        var punch = parent.GetProperty(name);
        if (punch.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var id = punch.GetProperty("punchId").GetGuid();
        var at = StoredInstant.Parse(punch.GetProperty("at").GetString()!).GetValueOrThrow();
        var found = evidence.GetValueOrDefault(id);
        var status = EvidenceOf(found, at);
        var (corrected, disputed) = MarksOf(punch, found);
        return new WorkdayPunchView(
            id,
            punch.GetProperty("type").GetString()!,
            punch.TryGetProperty("breakType", out var breakType) ? breakType.GetString() : null,
            InstantText.Format(at),
            OffsetText.Format(at.InZone(zone).ToOffsetDateTime()),
            punch.GetProperty("status").GetString()!,
            status,
            IsEstimated(status),
            corrected,
            disputed);
    }

    /// <summary>
    /// The marks <c>Corrected</c> and <c>Disputed</c> of a punch of <c>SegmentsJson</c> (RN-162): those the calculation stored with its time and its status
    /// (<see cref="WorkdayRecords"/>, since BLK-F1-022 part 22a-2), so a punch never contradicts the workday while a recalculation is pending; for a row
    /// calculated before, which lacks them, those of TimeTracking now (<paramref name="evidence"/>), or none when it does not answer for the punch.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (BLK-F1-022 part 22a-2): the window of a row calculated before the marks were stored, and changed by a correction applied after its
    /// calculation, closes with the recalculation that the correction asks for (RN-162); until then its punch answers the marks in force.
    /// </remarks>
    internal static (bool Corrected, bool Disputed) MarksOf(JsonElement punch, PunchEvidence? evidence) =>
        punch.TryGetProperty("corrected", out var corrected) && punch.TryGetProperty("disputed", out var disputed)
            ? (corrected.GetBoolean(), disputed.GetBoolean())
            : (evidence?.Corrected ?? false, evidence?.Disputed ?? false);

    private static WorkdayIncidentView Anomaly(JsonElement anomaly)
    {
        var code = anomaly.GetProperty("code").GetString()!;
        return code switch
        {
            "MissingPunch" => new WorkdayIncidentView(code, anomaly.GetProperty("missing").GetString(), anomaly.GetProperty("relatedPunchId").GetGuid(), null, null, null),
            "OutOfSequence" => new WorkdayIncidentView(code, null, anomaly.GetProperty("punchId").GetGuid(), null, null, null),
            _ => throw new InvalidOperationException("An anomaly of SegmentsJson without a form in the view of the workday."),
        };
    }

    private static WorkdayIncidentView Alert(JsonElement alert)
    {
        var code = alert.GetProperty("code").GetString()!;
        var type = alert.GetProperty("type").GetString();
        var expected = alert.GetProperty("expectedMinutes").GetInt32();
        return code switch
        {
            "BreakNotRecorded" => new WorkdayIncidentView(code, null, null, type, expected, null),
            "BreakOverrun" => new WorkdayIncidentView(
                code, null, alert.GetProperty("breakStartPunchId").GetGuid(), type, expected, alert.GetProperty("overMinutes").GetInt32()),
            _ => throw new InvalidOperationException("An alert of SegmentsJson without a form in the view of the workday."),
        };
    }

    private static string Stored(JsonElement instant) => InstantText.Format(StoredInstant.Parse(instant.GetString()!).GetValueOrThrow());

    private static void AddId(HashSet<Guid> ids, JsonElement parent, string name)
    {
        if (parent.GetProperty(name) is { ValueKind: JsonValueKind.Object } punch)
        {
            ids.Add(punch.GetProperty("punchId").GetGuid());
        }
    }
}
