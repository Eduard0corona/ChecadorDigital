using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The structure a report filters and groups its rows by, and the policies that tell when the evaluation of a date closes (07
/// <c>GET /reports/{reportCode}</c>, BLK-F1-032 part 32d-1; RF-REP-011). Each row of the daily fact already carries the employer, the work site, the
/// department and the manager of its date: this gives what the row does not, over the tables of the module in the tenant of the request. Ids and
/// values of the company only, never personal data.
/// </summary>
public interface IReportStructure
{
    /// <summary>
    /// The department and every department under it in the tree of today (<c>org.DepartmentClosure</c>, 06 ENT-Department), each once; empty when the
    /// tenant has no department with that id (a 404 for the caller). A report filters the department of the date of each row against it (S15).
    /// </summary>
    /// <param name="department">The department.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<Guid>> GetDepartmentSubtreeAsync(Guid department, CancellationToken cancellationToken);

    /// <summary>
    /// The memberships of a team (06 ENT-Team, D38) in force on some date of <paramref name="dates"/>, of <paramref name="teams"/> or of every team of
    /// the tenant when null: a worker counts in a team on the dates its membership covers, and in each of their teams (S15).
    /// </summary>
    /// <param name="teams">The teams; null for all of them.</param>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<TeamMembershipPeriod>> ListTeamMembershipsAsync(IReadOnlyCollection<Guid>? teams, DateInterval dates, CancellationToken cancellationToken);

    /// <summary>
    /// The names of departments of the tenant, by id (a group of a report); an id the tenant does not have is left out. At most
    /// <see cref="ReportStructureLimits.MaxNames"/> at once (a page of a report).
    /// </summary>
    /// <param name="departments">The departments.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentException">More than <see cref="ReportStructureLimits.MaxNames"/> distinct ids.</exception>
    ValueTask<IReadOnlyDictionary<Guid, string>> GetDepartmentNamesAsync(IReadOnlyCollection<Guid> departments, CancellationToken cancellationToken);

    /// <summary>The names of teams of the tenant, by id, as <see cref="GetDepartmentNamesAsync"/>.</summary>
    /// <param name="teams">The teams.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentException">More than <see cref="ReportStructureLimits.MaxNames"/> distinct ids.</exception>
    ValueTask<IReadOnlyDictionary<Guid, string>> GetTeamNamesAsync(IReadOnlyCollection<Guid> teams, CancellationToken cancellationToken);

    /// <summary>
    /// The largest <c>Attendance.open_workday_max_hours</c> and <c>Attendance.absence_detection_delay_hours</c> in force on some date of
    /// <paramref name="dates"/> at any level of the tenant, or their defaults of 03 §12.3 when larger: <c>CERR</c> of 04 §1.8 (S5) closes a date only after
    /// every workday of it could have ended and its absence detection passed, for every worker of the report at once, so it closes later, never earlier.
    /// </summary>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<EvaluationClosingPolicies> GetLargestEvaluationClosingAsync(DateInterval dates, CancellationToken cancellationToken);
}

/// <summary>The bounds of <see cref="IReportStructure"/>.</summary>
public static class ReportStructureLimits
{
    /// <summary>The most names read at once: the largest page of a report.</summary>
    public const int MaxNames = 200;
}

/// <summary>A worker in a team, valid in <c>[ValidFrom, ValidTo)</c> (<see cref="IReportStructure.ListTeamMembershipsAsync"/>).</summary>
/// <param name="TeamId">The team.</param>
/// <param name="Employee">The worker.</param>
/// <param name="ValidFrom">The first day in the team.</param>
/// <param name="ValidTo">The first day out of the team; null while it lasts.</param>
public sealed record TeamMembershipPeriod(Guid TeamId, EmployeeId Employee, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether the worker is in the team on <paramref name="date"/>.</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } end || date < end);
}

/// <summary>The policies of the closing of the evaluation of a date (<see cref="IReportStructure.GetLargestEvaluationClosingAsync"/>).</summary>
/// <param name="OpenWorkdayMax"><c>Attendance.open_workday_max_hours</c> (RN-005).</param>
/// <param name="AbsenceDetectionDelay"><c>Attendance.absence_detection_delay_hours</c> (RN-124).</param>
public sealed record EvaluationClosingPolicies(Duration OpenWorkdayMax, Duration AbsenceDetectionDelay);
