namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// A span of wall-clock time of a scheduled day, in minutes from the midnight of its date: a segment that crosses midnight ends after 1,440, and a break
/// window that starts the evening before starts below 0. The date and the zone turn it into instants (<see cref="DayDefinition.Resolve"/>).
/// </summary>
/// <param name="Start">The first minute.</param>
/// <param name="End">The minute where it ends (not included), after <paramref name="Start"/>.</param>
internal readonly record struct WallSpan(int Start, int End)
{
    /// <summary>Its length in wall-clock minutes.</summary>
    public int Minutes => End - Start;

    /// <summary>Whether it shares at least one minute with another span.</summary>
    public bool Overlaps(WallSpan other) => Start < other.End && other.Start < End;
}
