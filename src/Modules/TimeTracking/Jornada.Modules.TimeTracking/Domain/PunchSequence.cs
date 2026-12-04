namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>Where a worker stands in a workday (RN-022, RF-MAR-004): out of it, working or on a break.</summary>
internal enum WorkState
{
    /// <summary>No segment of work is open.</summary>
    Off,

    /// <summary>A segment of work is open and no break.</summary>
    Working,

    /// <summary>A segment of work and a break in it are open.</summary>
    OnBreak,
}

/// <summary>What a punch is to the sequence it arrives in (RN-022).</summary>
internal enum SequenceVerdict
{
    /// <summary>It follows <c>ClockIn → (BreakStart → BreakEnd)* → ClockOut</c>; an exit on a break closes the break too.</summary>
    InSequence,

    /// <summary>
    /// An exit with no segment open: RN-022 records the anomaly <c>MissingPunch(ClockIn)</c> when it calculates the workday. It is not out of sequence:
    /// the worker forgot the entry, not the order.
    /// </summary>
    MissingClockIn,

    /// <summary>Any other case (two entries in a row, a break with no segment open…): kept, with the signal <c>OutOfSequence</c> and "en revisión" (RF-MAR-004).</summary>
    OutOfSequence,
}

/// <summary>A punch read against the state it arrives in: the state it leaves and what it is to the sequence.</summary>
/// <param name="Next">The state after the punch. A punch out of sequence leaves it as it was (RN-022: it is not paired).</param>
/// <param name="Verdict">What the punch is to the sequence.</param>
internal readonly record struct SequenceStep(WorkState Next, SequenceVerdict Verdict);

/// <summary>
/// The sequence of a workday (RN-022 and RF-MAR-004): <c>ClockIn → (BreakStart → BreakEnd)* → ClockOut</c>. Pure: the state comes from the punches already
/// recorded, in the order of RN-021. A punch out of sequence is never discarded (D18); this says only what it is.
/// </summary>
internal static class PunchSequence
{
    /// <summary>The state and the verdict after <paramref name="type"/> arrives in <paramref name="state"/>, as the table of RN-022.</summary>
    /// <param name="state">The state of the workday before the punch.</param>
    /// <param name="type">The type of the punch.</param>
    /// <param name="nearDuplicate">
    /// Whether the punch carries <c>NearDuplicate</c>. RN-023 leaves such a punch out of sequence whatever its type: a second exit a few seconds after
    /// the first is a double tap, not an exit without an entry (the table alone would make it <c>MissingPunch(ClockIn)</c>).
    /// </param>
    public static SequenceStep Step(WorkState state, PunchType type, bool nearDuplicate = false) => nearDuplicate
        ? new(state, SequenceVerdict.OutOfSequence)
        : Table(state, type);

    private static SequenceStep Table(WorkState state, PunchType type) => (state, type) switch
    {
        (WorkState.Off, PunchType.ClockIn) => new(WorkState.Working, SequenceVerdict.InSequence),
        (WorkState.Working, PunchType.BreakStart) => new(WorkState.OnBreak, SequenceVerdict.InSequence),
        (WorkState.OnBreak, PunchType.BreakEnd) => new(WorkState.Working, SequenceVerdict.InSequence),
        (WorkState.Working, PunchType.ClockOut) => new(WorkState.Off, SequenceVerdict.InSequence),
        (WorkState.OnBreak, PunchType.ClockOut) => new(WorkState.Off, SequenceVerdict.InSequence),
        (WorkState.Off, PunchType.ClockOut) => new(WorkState.Off, SequenceVerdict.MissingClockIn),
        _ => new(state, SequenceVerdict.OutOfSequence),
    };

    /// <summary>The state after <paramref name="types"/>, in their order, from a worker out of any workday.</summary>
    public static WorkState Replay(IEnumerable<PunchType> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        return types.Aggregate(WorkState.Off, static (state, type) => Step(state, type).Next);
    }

    /// <summary>The punches that follow the sequence from <paramref name="state"/>: the buttons a worker is offered (RF-MAR-004 CA1).</summary>
    public static IReadOnlyList<PunchType> Expected(WorkState state) => state switch
    {
        WorkState.Off => [PunchType.ClockIn],
        WorkState.Working => [PunchType.BreakStart, PunchType.ClockOut],
        WorkState.OnBreak => [PunchType.BreakEnd, PunchType.ClockOut],
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown state of a workday."),
    };
}
