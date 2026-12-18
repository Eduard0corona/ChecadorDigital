using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>
/// RN-169 and D37: until when the worker may answer a version of the summary (06 <c>ResponseDueAtUtc</c>, 07 <c>responseDueAt</c>). Pure: the caller gives
/// the delivery, the zone and the value of <c>summary_response_days</c>. When the term passes without an answer the version becomes <c>NoResponse</c>, never
/// <c>Acknowledged</c> (D14).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> "5 días naturales desde la entrega" runs to the end of the last of those days in the zone of the worker, as the corrections read the same
/// words of RN-163 (BLK-F1-019, <c>CorrectionDeadline</c>) and as 09 shows it (N-24 and UX-024: a summary of the week of 2 to 8 November, delivered on Monday
/// the 9th, "Tienes hasta el sáb 14/11"): delivered on the 9th at any hour, it may be answered until the 14th at 23:59:59.999, with the precision of
/// <c>datetime2(3)</c>.
/// </para>
/// <para>
/// The extension of a term that ends inside a disconnection (RN-150: "al fin del siguiente día laboral") waits for the disconnection of BLK-F2-007, as the
/// one of the corrections does; until then the delivery is the instant the summary is generated (BLK-F1-021 writes the instant of creation).
/// </para>
/// </remarks>
internal static class TimesheetDeadline
{
    /// <summary>The last instant the worker may answer.</summary>
    /// <param name="deliveredAt">The delivery of the version (<c>DeliveredAtUtc</c>).</param>
    /// <param name="zone">The zone of reference of the worker (RN-002).</param>
    /// <param name="responseDays"><c>P.Correction.summary_response_days</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="responseDays"/> is not positive.</exception>
    public static Instant ResponseDue(Instant deliveredAt, DateTimeZone zone, int responseDays)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(responseDays);
        var lastDay = deliveredAt.InZone(zone).Date.PlusDays(responseDays);
        return zone.AtStartOfDay(lastDay.PlusDays(1)).ToInstant() - Duration.FromMilliseconds(1);
    }

    /// <summary>When a version still <c>Pending</c> becomes <c>NoResponse</c>: the first millisecond after <paramref name="due"/>.</summary>
    /// <param name="due">The last instant the worker may answer.</param>
    public static Instant ExpiresAt(Instant due) => due + Duration.FromMilliseconds(1);

    /// <summary>Whether the term is still open at <paramref name="now"/>: up to <paramref name="due"/> included.</summary>
    /// <param name="due">The last instant the worker may answer.</param>
    /// <param name="now">The instant of the answer.</param>
    public static bool IsOpen(Instant due, Instant now) => now <= due;
}
