using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>
/// Where workers are on a day and the values of the tenant that name them, as far as RN-220 needs it: what the effective policy of a worker (5d-2), the
/// impact of a change (5d-3) and the rule of verification of a punch (5e) share.
/// </summary>
internal static class PolicyPlacements
{
    /// <summary>
    /// The placement on <paramref name="day"/> of each worker of <paramref name="employees"/> that has one: the employer of the labour relation in force
    /// (from its hire date to its termination date, both included), the work site of the adscription in force, and the teams and groups of policies they
    /// are a member of that day. A worker without a relation or without an adscription that day (not yet hired, or after their termination) has none.
    /// Four queries whatever the number of workers: <paramref name="employees"/> goes to the database as a subquery, never as a list of ids.
    /// </summary>
    /// <param name="context">The context of the module, under the row-level security of the tenant.</param>
    /// <param name="employees">The workers to place, as a query of their ids.</param>
    /// <param name="day">The day.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    public static async Task<IReadOnlyList<PolicyPlacement>> LoadAsync(
        OrganizationDbContext context, IQueryable<Guid> employees, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(employees);
        var today = day.ToDateOnly();
        var employments = await context.Employments.AsNoTracking()
            .Where(row => employees.Contains(row.EmployeeId) && row.HireDate <= today && (row.TerminationDate == null || today <= row.TerminationDate))
            .Select(static row => new { row.EmployeeId, row.EmployerId, row.HireDate })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var assignments = await context.EmployeeAssignments.AsNoTracking()
            .Where(row => employees.Contains(row.EmployeeId) && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
            .Select(static row => new { row.EmployeeId, row.WorkSiteId, row.ValidFrom })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var (teamsOf, groupsOf) = await MembershipsAsync(context, employees, today, cancellationToken).ConfigureAwait(false);

        // One relation and one adscription in force a day; were there two, the one that started last.
        var employers = employments.GroupBy(static row => row.EmployeeId).ToDictionary(static rows => rows.Key, static rows => rows.MaxBy(static row => row.HireDate)!.EmployerId);
        var sites = assignments.GroupBy(static row => row.EmployeeId).ToDictionary(static rows => rows.Key, static rows => rows.MaxBy(static row => row.ValidFrom)!.WorkSiteId);
        return
        [
            .. employers
                .Where(employer => sites.ContainsKey(employer.Key))
                .OrderBy(static employer => employer.Key)
                .Select(employer => new PolicyPlacement(employer.Key, employer.Value, sites[employer.Key], [.. teamsOf[employer.Key]], [.. groupsOf[employer.Key]])),
        ];
    }

    /// <summary>
    /// The workers the level and target may name on the day, to place: the whole organization, the relations of the employer, the adscriptions to the work
    /// site, the members of the team or of the group, or the worker. The placement and <see cref="PolicyResolution.Reaches"/> settle it (the impact of a
    /// change, 5d-3, and the warning of a rule that asks for a geofence, 10b-3).
    /// </summary>
    public static IQueryable<Guid> Named(OrganizationDbContext context, PolicyScopeType level, Guid? scopeId, LocalDate day)
    {
        ArgumentNullException.ThrowIfNull(context);
        var today = day.ToDateOnly();
        var id = scopeId.GetValueOrDefault();
        return level switch
        {
            PolicyScopeType.Employer => context.Employments
                .Where(row => row.EmployerId == id && row.HireDate <= today && (row.TerminationDate == null || today <= row.TerminationDate))
                .Select(static row => row.EmployeeId),
            PolicyScopeType.WorkSite => context.EmployeeAssignments
                .Where(row => row.WorkSiteId == id && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
                .Select(static row => row.EmployeeId),
            PolicyScopeType.Team => context.TeamMemberships
                .Where(row => row.TeamId == id && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
                .Select(static row => row.EmployeeId),
            PolicyScopeType.PolicyGroup => context.PolicyGroupMemberships
                .Where(row => row.PolicyGroupId == id && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
                .Select(static row => row.EmployeeId),
            PolicyScopeType.Employee => context.Employees.Where(row => row.Id == id).Select(static row => row.Id),
            _ => context.Employees.Select(static row => row.Id),
        };
    }

    /// <summary>
    /// The placement of one worker whose employer and work site the caller already knows (the context of a punch, which reads them in the zone of the work
    /// site): adds the teams and the groups of policies they are a member of on <paramref name="day"/>, in two queries.
    /// </summary>
    public static async Task<PolicyPlacement> WithMembershipsAsync(
        OrganizationDbContext context, Guid employee, Guid employer, Guid workSite, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (teamsOf, groupsOf) = await MembershipsAsync(context, context.Employees.Where(row => row.Id == employee).Select(static row => row.Id), day.ToDateOnly(), cancellationToken)
            .ConfigureAwait(false);
        return new PolicyPlacement(employee, employer, workSite, [.. teamsOf[employee]], [.. groupsOf[employee]]);
    }

    /// <summary>
    /// The values of the tenant in force on <paramref name="day"/> at the levels of <paramref name="placement"/> of the keys <paramref name="keys"/>, by key:
    /// one read for several keys of several policies (the context of a punch).
    /// </summary>
    public static async Task<Dictionary<string, List<PolicyValueCandidate>>> CandidatesAsync(
        OrganizationDbContext context, PolicyPlacement placement, LocalDate day, IReadOnlyCollection<PolicyKey> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var wanted = keys.Select(static key => key.ToString()).ToHashSet(StringComparer.Ordinal);
        var names = keys.Select(static key => key.Name).Distinct(StringComparer.Ordinal).ToList();
        var candidates = await CandidatesAsync(context, placement, day, null, null, names, cancellationToken).ConfigureAwait(false);

        // The names narrow the read; a name of one policy that another policy also has is dropped here.
        foreach (var other in candidates.Keys.Where(found => !wanted.Contains(found)).ToList())
        {
            candidates.Remove(other);
        }

        return candidates;
    }

    /// <summary>
    /// The values of the tenant in force on <paramref name="day"/> at the levels of <paramref name="placement"/>, by key (<c>Attendance.grace_in_minutes</c>):
    /// of every key, of the keys of <paramref name="area"/>, or of one key of it.
    /// </summary>
    public static Task<Dictionary<string, List<PolicyValueCandidate>>> CandidatesAsync(
        OrganizationDbContext context, PolicyPlacement placement, LocalDate day, PolicyArea? area, string? key, CancellationToken cancellationToken) =>
        CandidatesAsync(context, placement, day, area, key, null, cancellationToken);

    private static async Task<Dictionary<string, List<PolicyValueCandidate>>> CandidatesAsync(
        OrganizationDbContext context,
        PolicyPlacement placement,
        LocalDate day,
        PolicyArea? area,
        string? key,
        List<string>? names,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(placement);
        var today = day.ToDateOnly();
        var tenant = nameof(PolicyScopeType.Tenant);
        var employer = nameof(PolicyScopeType.Employer);
        var workSite = nameof(PolicyScopeType.WorkSite);
        var team = nameof(PolicyScopeType.Team);
        var policyGroup = nameof(PolicyScopeType.PolicyGroup);
        var worker = nameof(PolicyScopeType.Employee);
        var policy = area?.ToString();
        var teams = placement.TeamIds.ToList();
        var groups = placement.Groups.Select(static group => group.GroupId).ToList();
        var rows = await context.PolicyValues.AsNoTracking()
            .Where(row => row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
            .Where(row => policy == null || row.Policy == policy)
            .Where(row => key == null || row.Key == key)
            .Where(row => names == null || names.Contains(row.Key))
            .Where(row => row.ScopeType == tenant
                || (row.ScopeType == employer && row.ScopeId == placement.EmployerId)
                || (row.ScopeType == workSite && row.ScopeId == placement.WorkSiteId)
                || (row.ScopeType == team && teams.Contains(row.ScopeId!.Value))
                || (row.ScopeType == policyGroup && groups.Contains(row.ScopeId!.Value))
                || (row.ScopeType == worker && row.ScopeId == placement.EmployeeId))
            .Select(static row => new { row.Id, row.Policy, row.Key, row.ScopeType, row.ScopeId, row.ValueJson, row.ValidFrom, row.ValidTo })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows
            .GroupBy(static row => $"{row.Policy}.{row.Key}", StringComparer.Ordinal)
            .ToDictionary(
                static group => group.Key,
                static group => group.Select(static row => new PolicyValueCandidate(
                        row.Id,
                        Enum.Parse<PolicyScopeType>(row.ScopeType),
                        row.ScopeId,
                        PolicyValueRules.Json(row.ValueJson),
                        LocalDate.FromDateOnly(row.ValidFrom),
                        row.ValidTo is { } to ? LocalDate.FromDateOnly(to) : null))
                    .ToList(),
                StringComparer.Ordinal);
    }

    /// <summary>The teams and the groups of policies (with their priority) of <paramref name="employees"/> in force on <paramref name="today"/>, by worker.</summary>
    private static async Task<(ILookup<Guid, Guid> Teams, ILookup<Guid, PolicyGroupRank> Groups)> MembershipsAsync(
        OrganizationDbContext context, IQueryable<Guid> employees, DateOnly today, CancellationToken cancellationToken)
    {
        var teams = await context.TeamMemberships.AsNoTracking()
            .Where(row => employees.Contains(row.EmployeeId) && row.ValidFrom <= today && (row.ValidTo == null || today < row.ValidTo))
            .Select(static row => new { row.EmployeeId, row.TeamId })
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var groups = await (
                from membership in context.PolicyGroupMemberships.AsNoTracking()
                join policyGroup in context.PolicyGroups.AsNoTracking() on membership.PolicyGroupId equals policyGroup.Id
                where employees.Contains(membership.EmployeeId) && membership.ValidFrom <= today && (membership.ValidTo == null || today < membership.ValidTo)
                select new { membership.EmployeeId, policyGroup.Id, policyGroup.Priority })
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return (teams.ToLookup(static row => row.EmployeeId, static row => row.TeamId), groups.ToLookup(static row => row.EmployeeId, static row => new PolicyGroupRank(row.Id, row.Priority)));
    }
}
