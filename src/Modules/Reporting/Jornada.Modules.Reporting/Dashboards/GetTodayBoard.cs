using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace Jornada.Modules.Reporting.Dashboards;

/// <summary>The board of the day (07 <c>GET /dashboards/today?scope=&amp;workSiteId=&amp;departmentId=</c>).</summary>
/// <param name="Viewer">Who asks.</param>
/// <param name="Scope">Their scope of <c>Team.View</c>.</param>
/// <param name="Reach">The parameter <c>scope</c>: <c>direct</c>, <c>chain</c> or nothing.</param>
/// <param name="WorkSiteId">Only the workers whose row of today is of this work site.</param>
/// <param name="DepartmentId">Only the workers whose row of today is of this department.</param>
internal sealed record GetTodayBoardQuery(UserId Viewer, EmployeeScope Scope, string? Reach, Guid? WorkSiteId, Guid? DepartmentId) : IQuery<TodayBoardView>;

/// <summary>
/// Checks what the board asks for and answers it from the cache of 30 seconds (05 §11.2), computing it with <see cref="TodayBoardReader"/> when the cache
/// does not have it. A work site or a department that is not of the tenant is a 404 (SEC-003), as in the other filters of the API.
/// </summary>
internal sealed class GetTodayBoardHandler(
    IOrganizationQueries organization, ITenantMembers members, ITenantContext tenantContext, HybridCache cache, IServiceScopeFactory scopes, IClock clock)
    : IQueryHandler<GetTodayBoardQuery, TodayBoardView>
{
    public async Task<Result<TodayBoardView>> Handle(GetTodayBoardQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!TodayBoard.TryParseReach(query.Reach, out var reach))
        {
            return Error.InvalidField("scope", ErrorCodes.ValidationFailed, "El alcance es direct (tu equipo directo) o chain (toda tu cadena de mando).");
        }

        if (query.WorkSiteId is { } site && (await organization.GetWorkSiteNamesAsync([site], cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No encontramos ese centro de trabajo.");
        }

        if (query.DepartmentId is { } department && !await organization.DepartmentExistsAsync(department, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No encontramos esa área.");
        }

        // The team of the caller narrows the scope of the permission, never widens it: the reader keeps only who both reach. Someone without an employee
        // record has no team.
        EmployeeScope? team = null;
        if (reach is { } chosen)
        {
            team = await members.GetEmployeeAsync(query.Viewer, cancellationToken).ConfigureAwait(false) is { } employee
                ? EmployeeScope.TeamOf(employee, chosen)
                : EmployeeScope.Nothing;
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The board of the day is read inside the scope of a tenant.");
        var request = new TodayBoardRequest(query.Scope, team, query.WorkSiteId, query.DepartmentId);
        var now = clock.GetCurrentInstant();
        return await cache.GetOrCreateAsync(
            TodayBoard.CacheKey(tenant, request, now),
            (Scopes: scopes, Tenant: tenant, Request: request, Now: now),
            static async (state, token) =>
            {
                // HybridCache runs the factory without the execution context of the caller, so the ambient scope of the tenant does not reach it: the tenant
                // filter and row-level security would return nothing. The scope of the same tenant is opened again, with its own scope of DI (the callers
                // that join this factory must not depend on the request that started it).
                using var tenantScope = TenantScope.Begin(state.Tenant);
                await using var services = state.Scopes.CreateAsyncScope();
                return await services.ServiceProvider.GetRequiredService<TodayBoardReader>().ReadAsync(state.Request, state.Now, token).ConfigureAwait(false);
            },
            TodayBoard.EntryOptions,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Computes the board of the day: who the scope reaches (and the team, when narrowed), their rows of the daily fact around today, the row of today of each
/// one, and their presence live from TimeTracking for each date of today (one or two), with the reads of <see cref="DashboardRows"/>.
/// </summary>
/// <remarks>
/// SUPUESTO: a worker within reach without a row of today does not appear (S8): the nightly sweep creates the rows of today and tomorrow, and a hire of the
/// day appears with the sweep or their first punch.
/// </remarks>
internal sealed class TodayBoardReader(ReportingDbContext context, IEmployeeScopeFilter filter, ITimeTrackingQueries timeTracking)
{
    public async Task<TodayBoardView> ReadAsync(TodayBoardRequest request, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var anchor = now.InZone(TodayBoard.AnchorZone).Date;
        var within = await DashboardRows.WithinAsync(request.Scope, request.Team, filter, cancellationToken).ConfigureAwait(false);
        if (within is { Count: 0 })
        {
            return TodayBoard.View([], new Dictionary<EmployeeId, EmployeePresence>(), now, anchor);
        }

        var rows = DashboardRows.Between(context, anchor.PlusDays(-1), anchor.PlusDays(1), within);
        if (request.WorkSiteId is { } site)
        {
            rows = rows.Where(row => row.WorkSiteId == site);
        }

        if (request.DepartmentId is { } department)
        {
            rows = rows.Where(row => row.DepartmentId == department);
        }

        var today = TodayBoard.Today(await rows.ToListAsync(cancellationToken).ConfigureAwait(false), now);
        var presence = await DashboardRows.PresenceAsync(timeTracking, today, now, cancellationToken).ConfigureAwait(false);
        return TodayBoard.View(today, presence, now, anchor);
    }
}
