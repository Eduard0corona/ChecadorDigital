using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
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

/// <summary>"Mi equipo hoy" (07 <c>GET /team/today?scope=direct|chain&amp;shift=&amp;date=&amp;limit=&amp;cursor=</c>).</summary>
/// <param name="Viewer">Who asks.</param>
/// <param name="Scope">Their scope of <c>Team.View</c>.</param>
/// <param name="Reach">The parameter <c>scope</c>: <c>direct</c>, <c>chain</c> or nothing.</param>
/// <param name="Shift">The parameter <c>shift</c>: the start of a shift, <c>HH:mm</c>.</param>
/// <param name="Date">The parameter <c>date</c>: today or yesterday, <c>yyyy-MM-dd</c>.</param>
/// <param name="Limit">The size of the page, from 1 to 200 (200 without it, S16).</param>
/// <param name="Cursor">The cursor of the next page given by the previous one.</param>
internal sealed record GetTeamTodayQuery(
    UserId Viewer, EmployeeScope Scope, string? Reach, string? Shift, string? Date, int? Limit, string? Cursor) : IQuery<TeamTodayView>
{
    /// <summary>The filters its cursor is bound to.</summary>
    public string Filters => TeamToday.Filters(Reach, Shift, Date);
}

/// <summary>
/// The shape of "Mi equipo hoy": the team, the shift and the date in their formats, the size of the page and a cursor of this query. Whether the date is
/// today or yesterday is checked by the handler, with the same instant it reads at.
/// </summary>
internal sealed class GetTeamTodayValidator : IValidator<GetTeamTodayQuery>
{
    public IReadOnlyList<Error> Validate(GetTeamTodayQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (!TodayBoard.TryParseReach(instance.Reach, out _))
        {
            errors.Add(Invalid("scope", "El alcance es direct (tu equipo directo) o chain (toda tu cadena de mando)."));
        }

        if (!TeamToday.TryParseShift(instance.Shift, out _))
        {
            errors.Add(Invalid("shift", "El turno es su hora de entrada en formato HH:mm, por ejemplo 22:00."));
        }

        if (!TeamToday.TryParseDate(instance.Date, out _))
        {
            errors.Add(Invalid("date", "La fecha va en formato aaaa-mm-dd y es la de hoy o la de ayer."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        // 07 §1.5: a cursor of another query (other filters) is a 400, not a page that starts somewhere else.
        if (instance.Cursor is not null && NameCursor.Decode(instance.Cursor, instance.Filters) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido para esta consulta; vuelve a la primera página."));
        }

        return errors;
    }

    /// <summary>A field that does not have the shape it should (400 <c>ValidationFailed</c>), with its message in es-MX and nothing of the value.</summary>
    internal static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Answers "Mi equipo hoy": the board without names from the cache of 30 seconds (05 §11.2), computed with <see cref="TeamTodayReader"/> when the cache
/// does not have it, then the page asked for with the names of its people, read from Organization for this request only (S16: at most 200 at once).
/// </summary>
internal sealed class GetTeamTodayHandler(
    IOrganizationQueries organization, ITenantMembers members, ITenantContext tenantContext, HybridCache cache, IServiceScopeFactory scopes, IClock clock)
    : IQueryHandler<GetTeamTodayQuery, TeamTodayView>
{
    public async Task<Result<TeamTodayView>> Handle(GetTeamTodayQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // The validator already checked the shapes: these parse.
        _ = TodayBoard.TryParseReach(query.Reach, out var reach);
        _ = TeamToday.TryParseShift(query.Shift, out var shift);
        _ = TeamToday.TryParseDate(query.Date, out var date);
        var now = clock.GetCurrentInstant();
        if (date is { } asked && !TeamToday.IsTodayOrYesterday(asked, now))
        {
            return GetTeamTodayValidator.Invalid("date", "La fecha va en formato aaaa-mm-dd y es la de hoy o la de ayer.");
        }

        // The team of the caller narrows the scope of the permission, never widens it (as in /dashboards/today). Someone without an employee record has no
        // team.
        EmployeeScope? team = null;
        if (reach is { } chosen)
        {
            team = await members.GetEmployeeAsync(query.Viewer, cancellationToken).ConfigureAwait(false) is { } employee
                ? EmployeeScope.TeamOf(employee, chosen)
                : EmployeeScope.Nothing;
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The team of today is read inside the scope of a tenant.");
        var request = new TeamTodayRequest(query.Scope, team, shift, date);
        var board = await cache.GetOrCreateAsync(
            TeamToday.CacheKey(tenant, request, now),
            (Scopes: scopes, Tenant: tenant, Request: request, Now: now),
            static async (state, token) =>
            {
                // HybridCache runs the factory without the execution context of the caller: the scope of the tenant is opened again, with its own scope
                // of DI (see GetTodayBoardHandler).
                using var tenantScope = TenantScope.Begin(state.Tenant);
                await using var services = state.Scopes.CreateAsyncScope();
                return await services.ServiceProvider.GetRequiredService<TeamTodayReader>().ReadAsync(state.Request, state.Now, token).ConfigureAwait(false);
            },
            TodayBoard.EntryOptions,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var filters = query.Filters;
        var (page, next) = TeamToday.Page(board, NameCursor.Decode(query.Cursor, filters), query.Limit ?? TeamToday.DefaultLimit);
        var names = page.Count == 0
            ? new Dictionary<EmployeeId, string>()
            : await organization.GetEmployeeDisplayNamesAsync([.. page.Select(static entry => EmployeeId.From(entry.EmployeeId))], cancellationToken)
                .ConfigureAwait(false);
        return TeamToday.View(board, page, names, next?.Encode(filters));
    }
}

/// <summary>
/// Computes the board of "Mi equipo hoy" without names: who the scope reaches (and the team, when narrowed), their rows of the daily fact of the date (or
/// around today), the row of each one, and their presence live from TimeTracking, with the reads of <see cref="DashboardRows"/>.
/// </summary>
/// <remarks>SUPUESTO: as on the board of the day, a worker within reach without a row of the date does not appear (S8).</remarks>
internal sealed class TeamTodayReader(ReportingDbContext context, IEmployeeScopeFilter filter, ITimeTrackingQueries timeTracking)
{
    public async Task<TeamTodayBoard> ReadAsync(TeamTodayRequest request, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var anchor = now.InZone(TodayBoard.AnchorZone).Date;
        var within = await DashboardRows.WithinAsync(request.Scope, request.Team, filter, cancellationToken).ConfigureAwait(false);
        if (within is { Count: 0 })
        {
            return TeamToday.Board([], new Dictionary<EmployeeId, EmployeePresence>(), now, request.Date ?? anchor, request.Shift);
        }

        var (from, to) = request.Date is { } date ? (date, date) : (anchor.PlusDays(-1), anchor.PlusDays(1));
        var read = await DashboardRows.Between(context, from, to, within).ToListAsync(cancellationToken).ConfigureAwait(false);
        var rows = request.Date is null ? TodayBoard.Today(read, now) : read;
        var presence = await DashboardRows.PresenceAsync(timeTracking, rows, now, cancellationToken).ConfigureAwait(false);
        return TeamToday.Board(rows, presence, now, request.Date ?? TodayBoard.SharedDate(rows, anchor), request.Shift);
    }
}
