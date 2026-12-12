using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The rules of <c>att.RecalcQueue</c> (06 ENT-RecalcQueue, 05 §11.2; BLK-F1-017 part 17c-2): which dates a change queues, how a date already queued
/// is queued again, how many dates a batch takes and for how long, and how long a date that failed waits before it is taken again.
/// </summary>
internal static class RecalcQueuePolicy
{
    /// <summary>The most dates one change names: a year. A change of more is not a change of the inputs of some workdays but a malformed event.</summary>
    public const int MaxDays = 366;

    /// <summary>How many dates a batch of <see cref="RecalculateWorkdaysJob"/> takes.</summary>
    public const int BatchSize = 50;

    /// <summary>How many times a date is taken without finishing before it waits for a new change (<c>Attempts</c>).</summary>
    public const int MaxAttempts = 10;

    /// <summary>
    /// How long a batch holds its dates: far more than the calculation of 50 dates, so a job that died frees them soon, and less than the first retry of
    /// a job that failed (<see cref="RecalculateWorkdaysJob.RunAsync"/>).
    /// </summary>
    public static readonly Duration Lease = Duration.FromMinutes(2);

    /// <summary>The longest wait between two attempts of a date that fails.</summary>
    public static readonly Duration MaxBackoff = Duration.FromHours(1);

    /// <summary>Whether a date used all its attempts: no batch takes it until a change of its inputs gives them back.</summary>
    public static bool Exhausted(int attempts) => attempts >= MaxAttempts;

    /// <summary>
    /// How many dates beyond each end of a change are queued with it: one. <c>SUPUESTO:</c> the date that a <c>ReassignWorkdayDate</c> gave a workday
    /// (RN-160) holds only while every punch of that workday is a day or less from it (BLK-F1-019 part 19e-3), and a punch is a day or less from the
    /// workday it falls in. A punch that arrives, changes or leaves after the reassignment was accepted can therefore move a workday to or from a date two
    /// days from its own, which the change, made of the days around that punch, does not name.
    /// </summary>
    public const int Reach = 1;

    /// <summary>
    /// The dates a change from <paramref name="first"/> to <paramref name="last"/> queues: its own and <see cref="Reach"/> more on each side, so the
    /// workday that leaves or takes a date that a correction gave is recalculated on both dates.
    /// </summary>
    /// <exception cref="ArgumentException">The last date is before the first one, or the change has more than <see cref="MaxDays"/> dates.</exception>
    public static IReadOnlyList<DateOnly> Queued(LocalDate first, LocalDate last)
    {
        if (last < first)
        {
            throw new ArgumentException("The last date of a change of the inputs of the workdays is before its first one.", nameof(last));
        }

        var count = Period.Between(first, last, PeriodUnits.Days).Days + 1;
        if (count > MaxDays)
        {
            throw new ArgumentException($"A change of the inputs of the workdays names at most {MaxDays} dates.", nameof(last));
        }

        return [.. Enumerable.Range(-Reach, count + (2 * Reach)).Select(offset => first.PlusDays(offset).ToDateOnly())];
    }

    /// <summary>
    /// The new <c>EnqueuedAtUtc</c> of a date queued again: now, and always later than the one it had, so the batch that holds it sees that it changed and
    /// does not delete it (both are milliseconds of <c>datetime2(3)</c>, and two changes can fall in the same one).
    /// </summary>
    public static DateTime Requeued(DateTime previous, DateTime now) => now > previous ? now : previous.AddMilliseconds(1);

    /// <summary>
    /// How long a date that failed waits before it is taken again, after its <paramref name="attempts"/>-th attempt: 1 minute, then twice as long each time,
    /// up to <see cref="MaxBackoff"/>.
    /// </summary>
    public static Duration Backoff(int attempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        var minutes = Math.Pow(2, Math.Min(attempts - 1, 10));
        var wait = Duration.FromMinutes(minutes);
        return wait < MaxBackoff ? wait : MaxBackoff;
    }
}
