using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>A version of a route read from <c>req.ApprovalRoute</c>: its row, its version and scope, and what it says.</summary>
/// <param name="Id">The row (the frozen route keeps it, part 4i).</param>
/// <param name="Version">Its version.</param>
/// <param name="Scope">Its kind of scope.</param>
/// <param name="ScopeId">The employer or the group; null for the tenant.</param>
/// <param name="Route">Its levels and its escalation.</param>
/// <param name="ValidFrom">Its first day.</param>
/// <param name="ValidTo">The first day it no longer applies, or null while it is the last one.</param>
internal sealed record StoredApprovalRoute(Guid Id, int Version, RouteScopeType Scope, Guid? ScopeId, RouteConfiguration Route, LocalDate ValidFrom, LocalDate? ValidTo);

/// <summary>
/// The routes of approval of the tenant of the scope (06 ENT-ApprovalRoute; BLK-F2-004 part 4h-1): the idempotent seed of the twelve routes of the scope
/// <c>Tenant</c>, and the route that applies to a worker on a date. It reads and writes only through the context of the module, under the filter of the
/// tenant and row-level security; who calls it opens the scope of the tenant (a request, or a job per tenant).
/// </summary>
internal sealed class ApprovalRouteCatalog(RequestsDbContext context, TimeProvider timeProvider)
{
    /// <summary>
    /// Inserts the seeded route (<see cref="RouteDefaults"/>) of each kind that has no version at the scope <c>Tenant</c> yet, as version 1 from
    /// <paramref name="validFrom"/> without an end; a kind with any version at that scope is left as it is, so a route of the tenant is never overwritten
    /// and running it again changes nothing (06 ENT-ApprovalRoute, «Rutas iniciales»; 06 §9.3).
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (part 4h-1): two seeds of one tenant at once are kept apart by the unique index of the version (the second fails with 2601 and its
    /// transaction writes nothing, so running it again completes it). Who calls it for a new tenant and for the existing ones is part 4h-2.
    /// </remarks>
    /// <param name="validFrom">The first day of the seeded routes: the date of creation of the tenant in its zone (06).</param>
    /// <param name="cancellationToken">Cancels the seed.</param>
    /// <returns>How many routes it inserted.</returns>
    public async Task<int> SeedDefaultsAsync(LocalDate validFrom, CancellationToken cancellationToken)
    {
        var tenantScope = RequestsVocabulary.RouteScopeTypes[(int)RouteScopeType.Tenant];
        var seeded = await context.ApprovalRoutes
            .Where(route => route.ScopeType == tenantScope)
            .Select(static route => route.SubjectKind)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var missing = RouteDefaults.All.Where(route => !seeded.Contains(route.Kind.ToString(), StringComparer.Ordinal)).ToList();
        foreach (var route in missing)
        {
            context.ApprovalRoutes.Add(new ApprovalRouteRecord
            {
                Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
                SubjectKind = route.Kind.ToString(),
                ScopeType = tenantScope,
                LevelsJson = RouteJson.WriteLevels(route.Levels),
                EscalationJson = RouteJson.WriteEscalation(route.Escalation),
                Version = 1,
                ValidFrom = validFrom.ToDateOnly(),
            });
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return missing.Count;
    }

    /// <summary>
    /// The route of <paramref name="kind"/> that applies to the worker of <paramref name="placements"/> on <paramref name="date"/>: the most specific of the
    /// versions in force that reach them (<see cref="RouteScopes.MostSpecific"/>: <c>PolicyGroup</c> &gt; <c>Employer</c> &gt; <c>Tenant</c>), or null when
    /// none does (a tenant not seeded yet).
    /// </summary>
    /// <param name="kind">The kind of subject.</param>
    /// <param name="placements">Where the worker is (<c>IOrganizationQueries.GetEmployeePlacementsAsync</c>).</param>
    /// <param name="date">The date of creation of the subject in the zone of the tenant (06: "la versión vigente en la fecha de creación").</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="InvalidOperationException">The chosen version holds texts that are not canonical: a row nobody may have written.</exception>
    public async Task<StoredApprovalRoute?> FindAsync(RouteSubjectKind kind, EmployeePlacements placements, LocalDate date, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(placements);
        var name = kind.ToString();
        var day = date.ToDateOnly();
        var rows = await context.ApprovalRoutes.AsNoTracking()
            .Where(route => route.SubjectKind == name && route.ValidFrom <= day && (route.ValidTo == null || day < route.ValidTo))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var groups = placements.PolicyGroupsOn(date).Select(static group => new RouteGroupRank(group.PolicyGroupId, group.Priority)).ToList();
        var chosen = RouteScopes.MostSpecific(
            rows.Select(static row => new RouteCandidate(row.Id, row.Version, Enum.Parse<RouteScopeType>(row.ScopeType), row.ScopeId)),
            placements.EmploymentOn(date)?.EmployerId,
            groups);
        if (chosen is null)
        {
            return null;
        }

        var row = rows.Single(row => row.Id == chosen.Id);
        var levels = RouteJson.ReadLevels(row.LevelsJson);
        var escalation = RouteJson.ReadEscalation(row.EscalationJson);
        if (levels is null || escalation is null)
        {
            // Fail closed: a route read as something close to it could send a subject to someone the configuration never named.
            throw new InvalidOperationException($"The route {row.Id} does not hold the canonical texts of 06 ENT-ApprovalRoute.");
        }

        return new StoredApprovalRoute(
            row.Id,
            row.Version,
            chosen.Scope,
            row.ScopeId,
            new RouteConfiguration(kind, levels, escalation),
            LocalDate.FromDateOnly(row.ValidFrom),
            row.ValidTo is { } end ? LocalDate.FromDateOnly(end) : null);
    }
}
