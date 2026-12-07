using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>A punch in force as the simulation reads it: its id, its value in force (RN-162) and when the server received it (RN-021).</summary>
/// <param name="PunchId">Its id; <see cref="CorrectionSequence.AddedPunchId"/> for the punch an <c>AddPunch</c> would create.</param>
/// <param name="Type">Its type in force.</param>
/// <param name="At">Its time in force.</param>
/// <param name="ReceivedAt">When the server received it (<c>ServerReceivedAt</c>).</param>
internal readonly record struct SimulatedPunch(Guid PunchId, PunchType Type, Instant At, Instant ReceivedAt)
{
    /// <summary>What RN-021 orders it by.</summary>
    public PunchOrderKey Key => new(At, Type, ReceivedAt, PunchId);
}

/// <summary>A punch of a simulated sequence and what RN-022 says of it.</summary>
/// <param name="Punch">The punch, with the proposed value when the correction changes it.</param>
/// <param name="Verdict">What it is to the sequence.</param>
/// <param name="Touched">Whether the correction adds it or changes its type or its time.</param>
internal readonly record struct SimulatedVerdict(SimulatedPunch Punch, SequenceVerdict Verdict, bool Touched);

/// <summary>The sequence a correction would leave, and the punches it leaves out of it.</summary>
/// <param name="Sequence">Every punch after the correction, in the order of RN-021, with its verdict.</param>
/// <param name="Offending">
/// The punches a correction that proposes a value leaves out of sequence: the one it adds or changes, when it is not
/// <see cref="SequenceVerdict.InSequence"/>, and any other that was in sequence before and is not after. Always empty for an invalidation or a
/// reassignment, which propose no value (RN-160 simulates "el valor propuesto").
/// </param>
internal sealed record SequenceSimulation(IReadOnlyList<SimulatedVerdict> Sequence, IReadOnlyList<SimulatedVerdict> Offending)
{
    /// <summary>Whether RN-160 admits the correction (07 <c>CorrectionInvalidSequence</c> otherwise).</summary>
    public bool IsValid => Offending.Count == 0;
}

/// <summary>
/// RN-160: "al simular el valor propuesto, la secuencia de la jornada debe quedar válida según RN-022". Pure: the caller gives the punches in force of the
/// worker around the workday (RN-162, without the invalidated ones), and this replays them, with the proposed value, as the punch path does (RN-022 from
/// <c>Off</c>, and a workday without its exit open up to <c>ClockIn + open_workday_max_hours</c>, RN-005). A workday left open is not out of sequence
/// (RN-160: <c>ClockIn</c> 09:00 without its exit is the example); an exit without its entry is (<c>AddPunch(ClockOut, 08:30)</c> before it is rejected).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the workday is the sequence of the punch path (<see cref="PunchSequence"/>, <see cref="OpenWorkday"/>), not the grouping of
/// <c>Attendance</c> by date (RN-004): <c>TimeTracking</c> does not consume <c>Attendance</c> (05 §3.4). Like that grouping, a workday stays open up to
/// <c>ClockIn + open_workday_max_hours</c>, without the grace after the scheduled end: an exit added at 23:00 to a shift that ended at 18:00 is the fix of a
/// forgotten exit, not a punch out of any workday. A correction this admits and the calculation reads out of sequence sends its punch to review with
/// <c>OutOfSequence</c> (part 18e).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a correction is rejected when it leaves out of sequence the punch it adds or changes, or a punch that was in sequence before; a punch
/// already out of sequence elsewhere in the workday does not stop it. Otherwise a workday with two mistakes could never be fixed one correction at a time
/// (a pending correction changes nothing, RN-165).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> <c>ReassignWorkdayDate</c> does not move a punch in time, so it never changes this sequence; RN-160 bounds it to <c>d ± 1</c>
/// (<see cref="CorrectionShape"/>).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> an <c>InvalidatePunch</c> is never rejected for the sequence it leaves. RN-160 simulates "el valor propuesto", and an invalidation
/// proposes none: it removes a punch and moves no other. What it leaves (an exit without its entry, a break end without its start) is completed with an
/// <c>AddPunch</c> once it applies (RN-180: "<c>Invalidated</c> → se puede proponer <c>AddPunch</c>"; RN-022: "si la corrección invalida el primero, el
/// recálculo usa el segundo"), and meanwhile the calculation reads it as RN-022 does (part 18e). Rejecting it would leave no way to invalidate the entry
/// under review of a workday with its exit (RN-170) other than invalidating the legitimate exit first. The simulation still returns the sequence it
/// leaves, so the one who proposes sees it.
/// </para>
/// </remarks>
internal static class CorrectionSequence
{
    /// <summary>The id the simulation gives the punch an <c>AddPunch</c> would create: it has none until the correction is applied.</summary>
    public static Guid AddedPunchId => Guid.Empty;

    /// <summary>The sequence <paramref name="change"/> would leave.</summary>
    /// <param name="inForce">The punches in force of the worker around the workday, with their value in force (RN-162), without the invalidated ones.</param>
    /// <param name="change">The proposal, with the shape of its kind (<see cref="CorrectionShape"/>).</param>
    /// <param name="now">The trusted time of the simulation: when the server would receive the punch an <c>AddPunch</c> creates.</param>
    /// <param name="openWorkdayMax"><c>open_workday_max_hours</c> of the worker (RN-005).</param>
    /// <exception cref="ArgumentException">
    /// The punch to correct is not among <paramref name="inForce"/>, two punches have the same id, the proposal lacks a value of its kind, or
    /// <paramref name="openWorkdayMax"/> is not positive.
    /// </exception>
    public static SequenceSimulation Simulate(IReadOnlyCollection<SimulatedPunch> inForce, ProposedChange change, Instant now, Duration openWorkdayMax)
    {
        ArgumentNullException.ThrowIfNull(inForce);
        ArgumentNullException.ThrowIfNull(change);
        var before = Replay(inForce, openWorkdayMax).ToDictionary(static verdict => verdict.Punch.PunchId, static verdict => verdict.Verdict);
        var (after, touched) = Apply(inForce, change, now);
        var sequence = Replay(after, openWorkdayMax).Select(verdict => verdict with { Touched = verdict.Punch.PunchId == touched }).ToList();
        if (!ProposesAValue(change.Kind))
        {
            return new SequenceSimulation(sequence, []);
        }

        var offending = sequence.Where(verdict => verdict.Verdict != SequenceVerdict.InSequence
                && (verdict.Touched || before.GetValueOrDefault(verdict.Punch.PunchId) == SequenceVerdict.InSequence))
            .ToList();
        return new SequenceSimulation(sequence, offending);
    }

    /// <summary>
    /// RN-022 over <paramref name="punches"/>, in the order of RN-021, from a worker out of any workday: what each one is to the sequence. A workday without
    /// its exit closes at <c>ClockIn + open_workday_max_hours</c> (RN-005), and the next punch arrives out of it.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="openWorkdayMax"/> is not positive.</exception>
    public static IReadOnlyList<SimulatedVerdict> Replay(IEnumerable<SimulatedPunch> punches, Duration openWorkdayMax)
    {
        ArgumentNullException.ThrowIfNull(punches);
        if (openWorkdayMax <= Duration.Zero)
        {
            throw new ArgumentException("open_workday_max_hours is positive.", nameof(openWorkdayMax));
        }

        var rules = new OpenWorkdayRules(Duration.Zero, openWorkdayMax);
        var state = WorkState.Off;
        Instant? expiresAt = null;
        var verdicts = new List<SimulatedVerdict>();
        foreach (var punch in punches.OrderBy(static punch => punch.Key, PunchOrder.Instance))
        {
            var arrival = OpenWorkday.Arrival(state, expiresAt, punch.At);
            var step = PunchSequence.Step(arrival, punch.Type);
            expiresAt = OpenWorkday.After(arrival, step, expiresAt, punch.At, scheduledEnd: null, rules);
            state = step.Next;
            verdicts.Add(new SimulatedVerdict(punch, step.Verdict, Touched: false));
        }

        return verdicts;
    }

    // A type or a time to judge in its place: RN-160 simulates "el valor propuesto".
    private static bool ProposesAValue(CorrectionKind kind) => kind is CorrectionKind.AddPunch or CorrectionKind.ChangeTime or CorrectionKind.ChangeType;

    private static (List<SimulatedPunch> After, Guid? Touched) Apply(IReadOnlyCollection<SimulatedPunch> inForce, ProposedChange change, Instant now)
    {
        if (change.Kind == CorrectionKind.AddPunch)
        {
            var added = new SimulatedPunch(AddedPunchId, Required(change.Type), Required(change.OccurredAt), now);
            return ([.. inForce, added], AddedPunchId);
        }

        var target = Required(change.TargetPunchId);
        if (!inForce.Any(punch => punch.PunchId == target))
        {
            throw new ArgumentException("The punch to correct is among the punches in force.", nameof(inForce));
        }

        return change.Kind switch
        {
            CorrectionKind.ChangeTime => (Replace(inForce, target, punch => punch with { At = Required(change.OccurredAt) }), target),
            CorrectionKind.ChangeType => (Replace(inForce, target, punch => punch with { Type = Required(change.Type) }), target),
            CorrectionKind.InvalidatePunch => ([.. inForce.Where(punch => punch.PunchId != target)], null),
            CorrectionKind.ReassignWorkdayDate => ([.. inForce], null),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change.Kind, "A kind of 06 ENT-PunchCorrection."),
        };
    }

    private static List<SimulatedPunch> Replace(IEnumerable<SimulatedPunch> inForce, Guid target, Func<SimulatedPunch, SimulatedPunch> change) =>
        [.. inForce.Select(punch => punch.PunchId == target ? change(punch) : punch)];

    private static T Required<T>(T? value)
        where T : struct => value ?? throw new ArgumentException("The proposal carries every value of its kind.", nameof(value));
}
