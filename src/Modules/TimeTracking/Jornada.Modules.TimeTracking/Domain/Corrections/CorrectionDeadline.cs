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
}
