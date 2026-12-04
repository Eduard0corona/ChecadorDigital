using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>The values of RN-005 that close a workday left without its exit (<c>P.Attendance</c>, 03 §12.3).</summary>
/// <param name="MissingClockOutGrace"><c>missing_clockout_grace_hours</c> (4 h by default): after the scheduled end.</param>
/// <param name="OpenWorkdayMax"><c>open_workday_max_hours</c> (16 h by default): after the entry, at most.</param>
internal sealed record OpenWorkdayRules(Duration MissingClockOutGrace, Duration OpenWorkdayMax);

/// <summary>
/// RN-005 on the punch path: a workday without its exit stays open until <c>min(fin programado + missing_clockout_grace_hours, ClockIn +
/// open_workday_max_hours)</c>, and then the calculation closes it as incomplete. RN-022 pairs the punches of one workday, from <c>Off</c>, so a punch after
/// that instant arrives out of any workday: the entry of the next day after a forgotten exit is in sequence, not out of it. Pure: the caller gives the
/// instants and the values.
/// </summary>
internal static class OpenWorkday
{
    /// <summary>
    /// When the workday opened by an entry at <paramref name="clockIn"/> closes without its exit. The scheduled end bounds it only when the entry comes
    /// before that end plus the grace: an entry after it is not of that shift, and closing its workday at once would leave its own exit without an entry.
    /// </summary>
    /// <param name="clockIn">The trusted time of the entry.</param>
    /// <param name="scheduledEnd">The scheduled end of the day of the entry (RN-003, <c>ExpectedEnd</c>); null on a day without schedule.</param>
    /// <param name="rules">The values of RN-005 of the worker.</param>
    public static Instant ExpiresAt(Instant clockIn, Instant? scheduledEnd, OpenWorkdayRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var latest = clockIn + rules.OpenWorkdayMax;
        return scheduledEnd is { } end && end + rules.MissingClockOutGrace is var closes && closes > clockIn && closes < latest ? closes : latest;
    }

    /// <summary>Where a punch at <paramref name="at"/> arrives: the stored state, or <c>Off</c> once the open workday has closed.</summary>
    /// <param name="stored">The state after the last punch.</param>
    /// <param name="expiresAt">When its open workday closes; null when it is <c>Off</c>.</param>
    /// <param name="at">The trusted time of the new punch.</param>
    public static WorkState Arrival(WorkState stored, Instant? expiresAt, Instant at) =>
        stored != WorkState.Off && expiresAt is { } closes && at >= closes ? WorkState.Off : stored;

    /// <summary>
    /// When the open workday closes after a punch: an entry that opens a workday fixes it, a punch inside the workday keeps it, and a punch that leaves the
    /// worker out of any workday has none.
    /// </summary>
    /// <param name="arrival">Where the punch arrived (<see cref="Arrival"/>).</param>
    /// <param name="step">The step of RN-022 of the punch.</param>
    /// <param name="expiresAt">When the open workday closed before the punch; null when it arrived <c>Off</c>.</param>
    /// <param name="at">The trusted time of the punch.</param>
    /// <param name="scheduledEnd">The scheduled end of the day of the punch; null on a day without schedule.</param>
    /// <param name="rules">The values of RN-005 of the worker.</param>
    public static Instant? After(WorkState arrival, SequenceStep step, Instant? expiresAt, Instant at, Instant? scheduledEnd, OpenWorkdayRules rules)
    {
        if (step.Next == WorkState.Off)
        {
            return null;
        }

        return arrival == WorkState.Off
            ? ExpiresAt(at, scheduledEnd, rules)
            : expiresAt ?? throw new ArgumentException("A worker inside a workday has the instant it closes.", nameof(expiresAt));
    }
}
