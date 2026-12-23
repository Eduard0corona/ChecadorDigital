using NodaTime;

namespace Jornada.Modules.Notifications.Escalation;

/// <summary>
/// The windows on <c>EscalatedAtUtc</c> that each part of the reconciliation reads (RN-025 "Conciliación"; BLK-F1-021 part 21g-2), each from its own
/// checkpoint, which <c>IAttendanceQueries.ListEscalatedOccurrencesAsync</c> takes as the position to start strictly after. Without input or output, so
/// the unit tests reach them.
/// </summary>
internal static class ReconciliationWindows
{
    /// <summary>The initial part: everything escalated before the cutoff, without a lower bound.</summary>
    /// <param name="cutoff">The cutoff of the tenant.</param>
    public static Interval Initial(Instant cutoff) => new(null, cutoff);

    /// <summary>
    /// The periodic part: <c>[cutoff − margin, now − margin)</c>, from its checkpoint, so <c>[max(checkpoint, cutoff − margin), now − margin)</c> (RN-025).
    /// The margin before the cutoff covers what escalated just before it and committed after the initial part read its page; the margin before now leaves
    /// out what may still be committed behind it. None while now − margin is not after cutoff − margin (a clock behind the cutoff).
    /// </summary>
    /// <param name="cutoff">The cutoff of the tenant.</param>
    /// <param name="now">The start of the run.</param>
    /// <param name="margin">The margin.</param>
    public static Interval? Periodic(Instant cutoff, Instant now, Duration margin)
    {
        var start = cutoff - margin;
        var end = now - margin;
        return end > start ? new Interval(start, end) : null;
    }

    /// <summary>
    /// A pass of the backup: everything escalated before its bound, without a lower bound (RN-025), from its checkpoint. The bound is fixed for the whole
    /// pass: the end of the previous pass or, for the first one, the cutoff. So a pass ends however many occurrences escalate while it runs, and what
    /// escalated after its bound, or committed behind its checkpoint, is read by the next pass, whose bound is the end of this one.
    /// </summary>
    /// <param name="cutoff">The cutoff of the tenant.</param>
    /// <param name="lastPassCompleted">When the previous pass completed; none before the first.</param>
    public static Interval Backup(Instant cutoff, Instant? lastPassCompleted) => new(null, lastPassCompleted ?? cutoff);
}
