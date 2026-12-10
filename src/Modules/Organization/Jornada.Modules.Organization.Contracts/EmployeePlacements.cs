using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// Where a worker is placed over time (<see cref="IOrganizationQueries.GetEmployeePlacementsAsync"/>): every labour relation, adscription and membership
/// of a team or a group of policies, and every direct manager, each with its period. Identifiers, priorities, zones and dates only. The effective
/// schedule of a day reads the employer, the work site, the teams and the groups in force on it (RN-040), and its holidays the employer and the work site
/// (RN-048); the daily fact, the manager of its date (04 §2.2 <c>ManagerEmployeeId</c>, RF-REP-011; BLK-F1-032 part 32b-1).
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="Employments">The labour relations (06 ENT-Employment), by hire date.</param>
/// <param name="Adscriptions">The adscriptions (06 ENT-EmployeeAssignment), by first day.</param>
/// <param name="Teams">The memberships of teams (06 ENT-Team, D38), by first day and then team.</param>
/// <param name="PolicyGroups">The memberships of groups of policies (06 ENT-PolicyGroup, BLK-F1-005), by first day and then group.</param>
/// <param name="Managers">The assignments of a direct manager (06 ENT-ManagerAssignment, D38), by first day: one at a time.</param>
public sealed record EmployeePlacements(
    EmployeeId Employee,
    IReadOnlyList<EmploymentPeriod> Employments,
    IReadOnlyList<AdscriptionPeriod> Adscriptions,
    IReadOnlyList<TeamPeriod> Teams,
    IReadOnlyList<PolicyGroupPeriod> PolicyGroups,
    IReadOnlyList<ManagerPeriod> Managers)
{
    /// <summary>The labour relation in force on <paramref name="date"/>, or null: not hired yet, terminated before it or between two relations.</summary>
    public EmploymentPeriod? EmploymentOn(LocalDate date) => Employments.LastOrDefault(period => period.Covers(date));

    /// <summary>The adscription in force on <paramref name="date"/>, or null.</summary>
    public AdscriptionPeriod? AdscriptionOn(LocalDate date) => Adscriptions.LastOrDefault(period => period.Covers(date));

    /// <summary>The teams the worker is a member of on <paramref name="date"/>: several at once is allowed (D38).</summary>
    public IReadOnlyList<TeamPeriod> TeamsOn(LocalDate date) => [.. Teams.Where(period => period.Covers(date))];

    /// <summary>The groups of policies the worker is a member of on <paramref name="date"/>: several at once is allowed (RN-220 orders them by priority).</summary>
    public IReadOnlyList<PolicyGroupPeriod> PolicyGroupsOn(LocalDate date) => [.. PolicyGroups.Where(period => period.Covers(date))];

    /// <summary>The direct manager of the worker on <paramref name="date"/> (D38: one at a time), or null when none is assigned that day.</summary>
    public EmployeeId? ManagerOn(LocalDate date) => Managers.LastOrDefault(period => period.Covers(date))?.Manager;
}

/// <summary>A labour relation with one employer (06 ENT-Employment).</summary>
/// <param name="EmploymentId">The relation.</param>
/// <param name="EmployerId">Its employer.</param>
/// <param name="HireDate">Its first day.</param>
/// <param name="TerminationDate">Its last day worked (inclusive, RF-ADM-015); null while it is open.</param>
public sealed record EmploymentPeriod(Guid EmploymentId, Guid EmployerId, LocalDate HireDate, LocalDate? TerminationDate)
{
    /// <summary>Whether the relation is in force on <paramref name="date"/>: from the hire date to the termination date, both included.</summary>
    public bool Covers(LocalDate date) => HireDate <= date && (TerminationDate is not { } last || date <= last);
}

/// <summary>An adscription to a work site (06 ENT-EmployeeAssignment), with the zone of that work site.</summary>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="TimeZone">Its IANA zone (06 ENT-WorkSite): the reference zone of a day on site (RN-002).</param>
/// <param name="ValidFrom">The first day.</param>
/// <param name="ValidTo">The first day after it (exclusive); null while it is the last one.</param>
/// <param name="DepartmentId">The department of the adscription (06 ENT-EmployeeAssignment <c>DepartmentId</c>), a dimension of the calculated workday
/// (06 ENT-WorkdayRecord, BLK-F1-017); null when it has none.</param>
public sealed record AdscriptionPeriod(Guid WorkSiteId, string TimeZone, LocalDate ValidFrom, LocalDate? ValidTo, Guid? DepartmentId = null)
{
    /// <summary>Whether the adscription is in force on <paramref name="date"/> (half-open period).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>A membership of a team (06 ENT-Team, D38).</summary>
/// <param name="TeamId">The team.</param>
/// <param name="ValidFrom">The first day in the team.</param>
/// <param name="ValidTo">The first day out of it (exclusive); null while it lasts.</param>
public sealed record TeamPeriod(Guid TeamId, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether the worker is a member on <paramref name="date"/> (half-open period).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>An assignment of a direct manager (06 ENT-ManagerAssignment, D38).</summary>
/// <param name="Manager">The manager.</param>
/// <param name="ValidFrom">The first day.</param>
/// <param name="ValidTo">The first day after it (exclusive); null while it lasts.</param>
public sealed record ManagerPeriod(EmployeeId Manager, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether the manager is the direct manager of the worker on <paramref name="date"/> (half-open period).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}

/// <summary>A membership of a group of policies (06 ENT-PolicyGroup, <c>org.PolicyGroupMembership</c>), with the priority of the group.</summary>
/// <param name="PolicyGroupId">The group.</param>
/// <param name="Priority">
/// The priority of the group (RN-220: the highest wins). <c>SUPUESTO:</c> its current one, for every day: 06 keeps no history of the priority, as the
/// effective policy (BLK-F1-005 part 5d-2) reads it.
/// </param>
/// <param name="ValidFrom">The first day in the group.</param>
/// <param name="ValidTo">The first day out of it (exclusive); null while it lasts.</param>
public sealed record PolicyGroupPeriod(Guid PolicyGroupId, int Priority, LocalDate ValidFrom, LocalDate? ValidTo)
{
    /// <summary>Whether the worker is a member on <paramref name="date"/> (half-open period).</summary>
    public bool Covers(LocalDate date) => ValidFrom <= date && (ValidTo is not { } to || date < to);
}
