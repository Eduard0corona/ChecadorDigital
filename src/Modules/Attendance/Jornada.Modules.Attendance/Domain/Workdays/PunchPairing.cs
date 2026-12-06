using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>The segments, the breaks and the anomalies of a set of punches (RN-022), with the order the pairing followed (RN-021).</summary>
/// <param name="Punches">The punches that count (RN-020: without the invalidated ones), in the order of RN-021.</param>
/// <param name="Segments">The segments, in order; only the last can be open.</param>
/// <param name="Anomalies">The anomalies, in the order they were found.</param>
internal sealed record Pairing(IReadOnlyList<WorkdayPunch> Punches, IReadOnlyList<WorkSegment> Segments, IReadOnlyList<PairingAnomaly> Anomalies)
{
    /// <summary><c>Gross_d</c> (RN-027): the sum of the closed segments. An open segment adds nothing (P-2).</summary>
    public Duration Gross => Segments.Aggregate(Duration.Zero, static (total, segment) => total + segment.Gross);
}

/// <summary>
/// The pairing of the punches of a workday into segments and breaks (RN-022): a state machine over the set in force (RN-020) in the order of RN-021.
/// It never invents a punch (P-1) and never drops one (P-4): every punch that counts ends in a segment, in a break or in an anomaly.
/// </summary>
internal static class PunchPairing
{
    private enum State
    {
        Off,
        Working,
        OnBreak,
    }

    /// <summary>Pairs the punches of a workday.</summary>
    /// <param name="punches">The punches of the workday with their value in force (RN-162), in any order.</param>
    /// <param name="duplicateWindow">
    /// <c>P.Attendance.duplicate_window_seconds</c> of the worker (RN-023; 0 to 60): an exit with no segment open that comes within it after the previous
    /// exit is a double tap, out of sequence, and not an exit without its entry.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Two punches have the same id, a punch has a type that is not one of the four of 06 ENT-Punch, a punch that is not a <c>BreakStart</c> has a type
    /// of break or a type of break is not one of the five, or <paramref name="duplicateWindow"/> is negative.
    /// </exception>
    public static Pairing Pair(IEnumerable<WorkdayPunch> punches, Duration duplicateWindow)
    {
        ArgumentNullException.ThrowIfNull(punches);
        if (duplicateWindow < Duration.Zero)
        {
            throw new ArgumentException("duplicate_window_seconds is not negative.", nameof(duplicateWindow));
        }

        var counted = InForce(punches);

        var segments = new List<WorkSegment>();
        var anomalies = new List<PairingAnomaly>();
        var state = State.Off;
        WorkdayPunch? segmentStart = null;
        WorkdayPunch? breakStart = null;
        Instant? lastClockOut = null;
        var breaks = new List<TakenBreak>();
        foreach (var punch in counted)
        {
            switch (state, punch.Type)
            {
                case (State.Off, PunchTypeCode.ClockIn):
                    segmentStart = punch;
                    breaks = [];
                    state = State.Working;
                    break;
                case (State.Working, PunchTypeCode.BreakStart):
                    breakStart = punch;
                    state = State.OnBreak;
                    break;
                case (State.OnBreak, PunchTypeCode.BreakEnd):
                    breaks.Add(new TakenBreak(breakStart!, punch, ClosedByClockOut: false));
                    breakStart = null;
                    state = State.Working;
                    break;
                case (State.Working, PunchTypeCode.ClockOut):
                    segments.Add(new WorkSegment(segmentStart!, punch, [.. breaks]));
                    segmentStart = null;
                    state = State.Off;
                    break;
                case (State.OnBreak, PunchTypeCode.ClockOut):
                    breaks.Add(new TakenBreak(breakStart!, punch, ClosedByClockOut: true));
                    segments.Add(new WorkSegment(segmentStart!, punch, [.. breaks]));
                    breakStart = null;
                    segmentStart = null;
                    state = State.Off;
                    break;
                case (State.Off, PunchTypeCode.ClockOut) when lastClockOut is { } exit && punch.At - exit <= duplicateWindow:
                    // RN-023: two punches of the same type within duplicate_window_seconds are both kept and RN-022 leaves the second out of sequence. For
                    // ClockIn, BreakStart and BreakEnd the table already does it; for a second exit it would say MissingPunch(ClockIn), so it is caught here.
                    anomalies.Add(new OutOfSequence(punch.PunchId));
                    break;
                case (State.Off, PunchTypeCode.ClockOut):
                    anomalies.Add(new MissingPunch(PunchTypeCode.ClockIn, punch.PunchId));
                    break;
                default:
                    anomalies.Add(new OutOfSequence(punch.PunchId));
                    break;
            }

            if (punch.Type == PunchTypeCode.ClockOut)
            {
                lastClockOut = punch.At;
            }
        }

        if (state == State.OnBreak)
        {
            breaks.Add(new TakenBreak(breakStart!, End: null, ClosedByClockOut: false));
            anomalies.Add(new MissingPunch(PunchTypeCode.BreakEnd, breakStart!.PunchId));
        }

        if (state != State.Off)
        {
            segments.Add(new WorkSegment(segmentStart!, End: null, [.. breaks]));
            anomalies.Add(new MissingPunch(PunchTypeCode.ClockOut, segmentStart!.PunchId));
        }

        return new Pairing(counted, segments, anomalies);
    }

    /// <summary>
    /// The punches that count (RN-020: without the invalidated ones), in the order of RN-021, after checking the set: the pairing and the grouping in
    /// workdays (RN-004, RN-005) start from it.
    /// </summary>
    /// <param name="punches">The punches with their value in force (RN-162), in any order.</param>
    /// <exception cref="ArgumentException">
    /// Two punches have the same id, a punch has a type that is not one of the four of 06 ENT-Punch, or a punch that is not a <c>BreakStart</c> has a
    /// type of break or a type of break is not one of the five.
    /// </exception>
    internal static List<WorkdayPunch> InForce(IEnumerable<WorkdayPunch> punches)
    {
        ArgumentNullException.ThrowIfNull(punches);

        var counted = new List<WorkdayPunch>();
        var ids = new HashSet<Guid>();
        foreach (var punch in punches)
        {
            ArgumentNullException.ThrowIfNull(punch, nameof(punches));
            if (!ids.Add(punch.PunchId))
            {
                throw new ArgumentException("Each punch appears once in the set of a workday.", nameof(punches));
            }

            if (!Enum.IsDefined(punch.Type))
            {
                throw new ArgumentException("A punch is ClockIn, BreakEnd, BreakStart or ClockOut.", nameof(punches));
            }

            // CK_Punch_BreakType as the table keeps it (BLK-F1-006): only a BreakStart carries a type of break, one of the five, and it may carry none. A
            // real punch stored without its type is never refused here (D18, P-4): RN-026 then takes the type of the break of the schedule it matches.
            if ((punch.Type != PunchTypeCode.BreakStart && punch.BreakType.HasValue) || (punch.BreakType is { } kind && !Enum.IsDefined(kind)))
            {
                throw new ArgumentException("Only a BreakStart carries a type of break, and it is one of the five.", nameof(punches));
            }

            // RN-020: a punch whose status in force is Invalidated never counts; one "en revisión" counts provisionally (RN-030).
            if (punch.Status != PunchStatusCode.Invalidated)
            {
                counted.Add(punch);
            }
        }

        counted.Sort(PunchOrder.Instance);

        return counted;
    }
}
