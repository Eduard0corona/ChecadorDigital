using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling.Contracts;

/// <summary>
/// The synchronous queries other modules make to Scheduling (05 §3.4): read only, in the tenant of the request, with identifiers only (never personal
/// data). The verification of a punch (05 §7.1 step 4) and the calculation of the workday (Attendance) read the day of a worker here.
/// </summary>
public interface ISchedulingQueries
{
    /// <summary>
    /// The context of <paramref name="employee"/> on <paramref name="workdayDate"/> (10 BLK-F1-004): the effective work mode (RN-140 without trips or exceptions
    /// of a day), the reference zone (RN-002 without trips) and the effective schedule in that zone (RN-040 with fixed and weekly schedules, RN-041, RN-044,
    /// RN-045, RN-048). Null when the worker is not placed that day: no labour relation or no adscription in force, or an id that is not a worker of the
    /// tenant.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="workdayDate">The day (<c>WorkdayDate</c>, RN-004).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<DayContext?> GetDayContextAsync(EmployeeId employee, LocalDate workdayDate, CancellationToken cancellationToken);
}
