using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>RN-163: until when the worker may answer a proposal. Pure: the caller gives the instant the time counts from, the zone and the value.</summary>
/// <remarks>
/// <c>SUPUESTO:</c> RN-163 gives "<c>employee_response_days</c> días naturales desde la entrega". The time runs to the end of the last of those days in the
/// zone of the worker, as the example of 07 (<c>"responseDueAt": "2027-01-21T05:59:59.999Z"</c>, the end of a day in Mexico City): a proposal delivered on
/// the 15th at any hour may be answered until the 20th at 23:59:59.999, with the precision of <c>datetime2(3)</c>.
/// </remarks>
internal static class CorrectionDeadline
{
    /// <summary>The last instant the worker may answer.</summary>
    /// <param name="from">The instant the time counts from: the delivery of the notification (RN-163).</param>
    /// <param name="zone">The zone of reference of the worker (RN-002).</param>
    /// <param name="responseDays"><c>P.Correction.employee_response_days</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="responseDays"/> is not positive.</exception>
    public static Instant ResponseDue(Instant from, DateTimeZone zone, int responseDays)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(responseDays);
        var lastDay = from.InZone(zone).Date.PlusDays(responseDays);
        return zone.AtStartOfDay(lastDay.PlusDays(1)).ToInstant() - Duration.FromMilliseconds(1);
    }

    /// <summary>When a proposal still waiting for the worker becomes <c>NoResponse</c> (RN-163): the first millisecond after <paramref name="due"/>.</summary>
    /// <param name="due">The last instant the worker may answer (<c>ResponseDueAtUtc</c>).</param>
    public static Instant ExpiresAt(Instant due) => due + Duration.FromMilliseconds(1);

    /// <summary>
    /// When the reminder <paramref name="daysBefore"/> days before the deadline is due (RN-163 <c>reminders_days_before</c>): the start of the day that many
    /// days before the last day the worker may answer.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> "3 y 1 días antes del vencimiento" is the day 3 (and 1) days before the last day, so the worker reads on the 19th that the time ends
    /// on the 20th. The instant counts whole days back from <see cref="ExpiresAt"/>, so in a zone that changes its offset in between it is an hour before or
    /// after midnight; Notifications delivers it in the work window of the worker anyway (RN-150).
    /// </remarks>
    /// <param name="due">The last instant the worker may answer.</param>
    /// <param name="daysBefore">The days before the last day; 0 is the last day itself.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="daysBefore"/> is negative.</exception>
    public static Instant ReminderAt(Instant due, int daysBefore)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(daysBefore);
        return ExpiresAt(due) - Duration.FromDays(daysBefore + 1);
    }

    /// <summary>
    /// The reminders of a proposal (RN-163), earliest first: one per value of <paramref name="daysBefore"/> whose instant is after
    /// <paramref name="proposedAt"/>. A reminder that would come before the proposal, or at its instant, is left out: the notice of the proposal tells the
    /// worker then.
    /// </summary>
    /// <param name="proposedAt">When the time to answer started.</param>
    /// <param name="due">The last instant the worker may answer.</param>
    /// <param name="daysBefore"><c>P.Correction.reminders_days_before</c>.</param>
    public static IReadOnlyList<CorrectionReminder> Reminders(Instant proposedAt, Instant due, IEnumerable<int> daysBefore)
    {
        ArgumentNullException.ThrowIfNull(daysBefore);
        return [.. daysBefore.Distinct()
            .Select(days => new CorrectionReminder(days, ReminderAt(due, days)))
            .Where(reminder => reminder.At > proposedAt)
            .OrderBy(static reminder => reminder.At)];
    }
}

/// <summary>A reminder of a proposal that waits for the worker (RN-163).</summary>
/// <param name="DaysBefore">The days before the last day the worker may answer.</param>
/// <param name="At">When it is due (<see cref="CorrectionDeadline.ReminderAt"/>).</param>
internal sealed record CorrectionReminder(int DaysBefore, Instant At);
