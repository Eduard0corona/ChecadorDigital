using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Policies;

/// <summary>Where workers are on a day, as far as RN-220 needs it: what the effective policy of a worker (5d-2) and the impact of a change (5d-3) share.</summary>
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

        // One relation and one adscription in force a day; were there two, the one that started last.
        var employers = employments.GroupBy(static row => row.EmployeeId).ToDictionary(static rows => rows.Key, static rows => rows.MaxBy(static row => row.HireDate)!.EmployerId);
        var sites = assignments.GroupBy(static row => row.EmployeeId).ToDictionary(static rows => rows.Key, static rows => rows.MaxBy(static row => row.ValidFrom)!.WorkSiteId);
        var teamsOf = teams.ToLookup(static row => row.EmployeeId, static row => row.TeamId);
        var groupsOf = groups.ToLookup(static row => row.EmployeeId, static row => new PolicyGroupRank(row.Id, row.Priority));
        return
        [
            .. employers
                .Where(employer => sites.ContainsKey(employer.Key))
                .OrderBy(static employer => employer.Key)
                .Select(employer => new PolicyPlacement(employer.Key, employer.Value, sites[employer.Key], [.. teamsOf[employer.Key]], [.. groupsOf[employer.Key]])),
        ];
    }
}
