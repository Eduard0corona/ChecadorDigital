using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>Whether the routes of approval of the tenant of the scope cover a date: the kinds without a route of the scope <c>Tenant</c> in force then.</summary>
/// <param name="Date">The date that was checked, in the zone of the tenant.</param>
/// <param name="Missing">The kinds of <see cref="RouteDefaults.All"/> with no version of the scope <c>Tenant</c> in force on <paramref name="Date"/>, in the order of the enumeration.</param>
internal sealed record ApprovalRoutesCoverage(LocalDate Date, IReadOnlyList<RouteSubjectKind> Missing)
{
    /// <summary>Every kind has its route of the tenant on <see cref="Date"/>: the routes are provisioned for that date.</summary>
    public bool Ready => Missing.Count == 0;
}

/// <summary>
/// Whether the routes of approval of the tenant of the scope are ready (BLK-F2-004 part 4h-2b-3b; resolution of the owner on <c>PA-F2-004-58</c>: "la
/// disponibilidad es distinta del envío del evento"). The commit of <c>TenantCreatedV1</c> in the outbox, or a pending run of the hourly seed, says that
/// the seed was asked for, not that the routes exist: what an operation that depends on a route reads is this, derived from <c>req.ApprovalRoute</c>
/// itself, never from a flag that could say "ready" while a route is missing.
/// </summary>
/// <remarks>
/// <para>
/// The contract for part 4i (<c>OpenApprovalConsumer</c>, which does not read the catalogue yet): before it freezes a route it calls
/// <see cref="CoverageAsync"/> with the ORIGINAL date of creation of the subject in the zone of the tenant (never the date of the consumer). When it is not
/// <see cref="ApprovalRoutesCoverage.Ready"/>, the outcome is a recoverable "aprovisionamiento pendiente": the delivery is retried later with the same date,
/// no step is opened, no route is frozen or invented, and nothing writes a less specific route in its place. Coverage at the scope <c>Tenant</c> is what
/// makes every worker reachable: a route of an employer or a group does not cover the workers of the others.
/// </para>
/// <para>
/// <see cref="GapsAsync"/> finds the kinds whose first version of the scope <c>Tenant</c> starts after the date of creation of the tenant: the seed is
/// insert-only and skips any kind with a version of that scope, so such a gap is never closed by a retry; it is reported (<see cref="SeedApprovalRoutesJob"/>,
/// <c>EventId</c> 1916) and remedied explicitly, never rewritten automatically.
/// </para>
/// </remarks>
internal interface IApprovalRoutesReadiness
{
    /// <summary>The kinds without a route of the scope <c>Tenant</c> in force on <paramref name="date"/> (<c>[ValidFrom, ValidTo)</c>).</summary>
    /// <param name="date">The date of creation of the subject in the zone of the tenant.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ApprovalRoutesCoverage> CoverageAsync(LocalDate date, CancellationToken cancellationToken);

    /// <summary>The kinds whose first version of the scope <c>Tenant</c> starts after <paramref name="createdOn"/>, in the order of the enumeration.</summary>
    /// <param name="createdOn">The date of creation of the tenant in its zone (<see cref="TenantCalendar.CreatedOnAsync"/>).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyList<RouteSubjectKind>> GapsAsync(LocalDate createdOn, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IApprovalRoutesReadiness"/> over the context of the module: it reads only the versions of the scope <c>Tenant</c> of the tenant of the
/// scope, under the filter of EF and row-level security, and writes nothing.
/// </summary>
internal sealed class ApprovalRoutesReadiness(RequestsDbContext context) : IApprovalRoutesReadiness
{
    /// <inheritdoc />
    public async Task<ApprovalRoutesCoverage> CoverageAsync(LocalDate date, CancellationToken cancellationToken)
    {
        var day = date.ToDateOnly();
        var tenantScope = RequestsVocabulary.RouteScopeTypes[(int)RouteScopeType.Tenant];
        var covered = await context.ApprovalRoutes.AsNoTracking()
            .Where(route => route.ScopeType == tenantScope && route.ValidFrom <= day && (route.ValidTo == null || day < route.ValidTo))
            .Select(static route => route.SubjectKind)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return new ApprovalRoutesCoverage(
            date,
            [.. RouteDefaults.All.Select(static route => route.Kind).Where(kind => !covered.Contains(kind.ToString(), StringComparer.Ordinal))]);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RouteSubjectKind>> GapsAsync(LocalDate createdOn, CancellationToken cancellationToken)
    {
        var tenantScope = RequestsVocabulary.RouteScopeTypes[(int)RouteScopeType.Tenant];
        var first = await context.ApprovalRoutes.AsNoTracking()
            .Where(route => route.ScopeType == tenantScope)
            .GroupBy(static route => route.SubjectKind)
            .Select(static series => new { Kind = series.Key, From = series.Min(static route => route.ValidFrom) })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var day = createdOn.ToDateOnly();
        return [.. RouteDefaults.All.Select(static route => route.Kind)
            .Where(kind => first.Any(series => series.Kind == kind.ToString() && series.From > day))];
    }
}
