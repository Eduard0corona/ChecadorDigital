using Jornada.Application;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// What every change of the status of a punch publishes (RN-180): <c>PunchStatusChangedV1</c>, and <c>WorkdayInputsChangedV1</c> for the days whose
/// workdays read it, because a punch "en revisión" counts provisionally and an invalidated one does not count (RN-030).
/// </summary>
internal static class PunchStatusEvents
{
    /// <summary>
    /// Adds both events to the outbox of the command in progress. <c>SUPUESTO:</c> the days are the local date of the punch in its reference zone and the
    /// one before and after it, as for a new punch (RN-004).
    /// </summary>
    /// <param name="outbox">The outbox of the transaction of the change.</param>
    /// <param name="punchId">The punch.</param>
    /// <param name="employee">Its worker.</param>
    /// <param name="from">The status it had.</param>
    /// <param name="to">The status it has now.</param>
    /// <param name="reason">Why it changed.</param>
    /// <param name="trustedAtUtc">Its official time (UTC).</param>
    /// <param name="referenceTimeZone">Its reference zone (IANA); a canonical punch always has one.</param>
    public static void Add(
        IOutbox outbox,
        Guid punchId,
        EmployeeId employee,
        PunchStatus from,
        PunchStatus to,
        PunchStatusChangeReason reason,
        DateTime trustedAtUtc,
        string? referenceTimeZone)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        var zone = JornadaTzdb.Provider[referenceTimeZone ?? throw new InvalidOperationException("A canonical punch has its reference zone.")];
        var date = Instant.FromDateTimeUtc(DateTime.SpecifyKind(trustedAtUtc, DateTimeKind.Utc)).InZone(zone).Date;
        outbox.Add(new PunchStatusChangedV1(punchId, employee, PunchCodes.CodeOf(from), PunchCodes.CodeOf(to), PunchCodes.CodeOf(reason)));
        outbox.Add(new WorkdayInputsChangedV1(employee, date.PlusDays(-1), date.PlusDays(1), WorkdayInputsChange.PunchStatusChanged));
    }
}
