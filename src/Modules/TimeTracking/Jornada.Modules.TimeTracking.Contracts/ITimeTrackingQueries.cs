using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Contracts;

/// <summary>
/// The synchronous queries other modules make to TimeTracking (05 §3.4): read only, in the tenant of the request, with identifiers only (never personal
/// data). The calculation of the workday (Attendance, BLK-F1-017) reads the punches of a worker here.
/// </summary>
public interface ITimeTrackingQueries
{
    /// <summary>
    /// The punches of <paramref name="employee"/> whose time in force falls in <paramref name="interval"/> (start included, end excluded), with their
    /// values in force (06 ENT-PunchView: the original with the corrections applied, RN-162) and their status in force (RN-180), the invalidated ones
    /// included: the calculation leaves them out of the hours (RN-020) but marks the workday they fall in. In the order of RN-021 by time, then by the
    /// instant the server received them, then by id; the calculation orders them again by type (RN-021).
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="interval">A bounded interval of instants.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<PunchInForce>> GetPunchesInForceAsync(EmployeeId employee, Interval interval, CancellationToken cancellationToken);
}

/// <summary>A punch with its values in force (06 ENT-PunchView), as the calculation of the workday reads it.</summary>
/// <param name="PunchId">The punch (06 ENT-Punch).</param>
/// <param name="Type">Its type in force.</param>
/// <param name="At">Its time in force: the official time (RN-007) or the corrected one (RN-162).</param>
/// <param name="ReceivedAt">When the server received it (<c>ReceivedAtUtc</c>): the third key of the order of RN-021.</param>
/// <param name="Status">Its status in force (RN-180).</param>
/// <param name="Corrected">Whether a correction changed or added it (<c>IsCorrected</c>, RN-162).</param>
/// <param name="Disputed">Whether an <c>EmployerResolved</c> correction affects it (<c>IsDisputed</c>, RN-162).</param>
/// <param name="BreakType">The type of break, on a <c>BreakStart</c> when the worker gave it; null otherwise.</param>
/// <param name="WorkdayDate">
/// The workday date an accepted <c>ReassignWorkdayDate</c> gave it (06 ENT-PunchView <c>WorkdayDate</c>, RN-160); null while the calculation gives it
/// its date (RN-004). The calculation puts its workday on that date.
/// </param>
public sealed record PunchInForce(
    Guid PunchId,
    PunchTypeCode Type,
    Instant At,
    Instant ReceivedAt,
    PunchStatusCode Status,
    bool Corrected,
    bool Disputed,
    PunchBreakTypeCode? BreakType,
    LocalDate? WorkdayDate = null);

/// <summary>The type of break of a <c>BreakStart</c> (06 ENT-Punch <c>BreakType</c>, RN-026). The numbers are the wire format: a new type takes a new number.</summary>
public enum PunchBreakTypeCode
{
    /// <summary>A meal.</summary>
    Meal = 0,

    /// <summary>A rest.</summary>
    Rest = 1,

    /// <summary>A personal break.</summary>
    Personal = 2,

    /// <summary>A break to nurse (art. 170 fr. IV).</summary>
    Lactation = 3,

    /// <summary>A trip that does not count.</summary>
    UncountedTravel = 4,
}
