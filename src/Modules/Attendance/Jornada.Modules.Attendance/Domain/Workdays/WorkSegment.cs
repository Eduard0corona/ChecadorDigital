using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// A segment of work (RN-022, <c>WorkSegment</c>): from the <c>ClockIn</c> that opened it to the <c>ClockOut</c> that closed it, with the breaks taken
/// inside. Without a <c>ClockOut</c> it stays open and adds no time (P-2): the engine never estimates the end.
/// </summary>
/// <param name="Start">The <c>ClockIn</c> that opened it.</param>
/// <param name="End">The <c>ClockOut</c> that closed it; null while it is open.</param>
/// <param name="Breaks">The breaks taken inside it, in order.</param>
internal sealed record WorkSegment(WorkdayPunch Start, WorkdayPunch? End, IReadOnlyList<TakenBreak> Breaks)
{
    /// <summary>Whether a <c>ClockOut</c> closed it.</summary>
    public bool IsClosed => End is not null;

    /// <summary>Its gross time (RN-027: <c>End − Start</c>, a difference of UTC instants, RN-003); zero while it is open (P-2).</summary>
    public Duration Gross => End is null ? Duration.Zero : End.At - Start.At;

    /// <summary>The punches it is made of, in order: its <c>ClockIn</c>, the punches of its breaks and its <c>ClockOut</c>, each once.</summary>
    public IEnumerable<WorkdayPunch> Punches
    {
        get
        {
            yield return Start;
            foreach (var taken in Breaks)
            {
                yield return taken.Start;
                if (taken.End is { } end && !taken.ClosedByClockOut)
                {
                    yield return end;
                }
            }

            if (End is not null)
            {
                yield return End;
            }
        }
    }

    /// <summary>Whether one of its punches is "en revisión": the time it adds is provisional (RN-027 <c>ProvisionalMinutes</c>, RN-030).</summary>
    public bool Provisional => Punches.Any(static punch => punch.Provisional);

    /// <summary>Whether one of its punches has a value resolved by the employer (RN-027 <c>DisputedMinutes</c>, RN-162).</summary>
    public bool Disputed => Punches.Any(static punch => punch.Disputed);
}

/// <summary>
/// A break taken inside a segment (RN-022, <c>Break</c>): from its <c>BreakStart</c> to the <c>BreakEnd</c> that closed it, or to the <c>ClockOut</c>
/// that closed the segment while it was open (<c>ClosedByClockOut</c>). Without either it stays open, like its segment.
/// </summary>
/// <param name="Start">The <c>BreakStart</c> that opened it.</param>
/// <param name="End">The <c>BreakEnd</c> that closed it, or the <c>ClockOut</c> of its segment; null while it is open.</param>
/// <param name="ClosedByClockOut">Whether the <c>ClockOut</c> of the segment closed it (RN-022 <c>ClosedByClockOut</c>).</param>
internal sealed record TakenBreak(WorkdayPunch Start, WorkdayPunch? End, bool ClosedByClockOut)
{
    /// <summary>Whether something closed it.</summary>
    public bool IsClosed => End is not null;

    /// <summary>Its real duration (<c>End − Start</c>); zero while it is open.</summary>
    public Duration Duration => End is null ? Duration.Zero : End.At - Start.At;
}
