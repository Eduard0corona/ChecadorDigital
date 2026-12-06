using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts;

/// <summary>
/// The queries that the Attendance module offers to other modules (05 §3.4): since BLK-F1-017 part 17f-2 the attendance of a worker by date, which the
/// daily fact of Reporting projects (04 §2.2, §2.7). It runs inside the tenant of the caller.
/// </summary>
public interface IAttendanceQueries
{
    /// <summary>
    /// The attendance of <paramref name="employee"/> on each date of <paramref name="dates"/> on which a labour relation and an adscription of theirs are
    /// in force, by date: also a date without workdays (a rest day, a holiday or an absence), which is what makes the daily fact dense (04 S-01). A date
    /// outside every labour relation is left out.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    ValueTask<IReadOnlyList<AttendanceDay>> GetAttendanceDaysAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken);
}
