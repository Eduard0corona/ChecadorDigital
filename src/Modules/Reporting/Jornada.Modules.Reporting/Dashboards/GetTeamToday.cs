using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Reports;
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
/// Answers "Mi equipo hoy": the board without names (<see cref="TeamTodayBoards"/>), then the page asked for with the names of its people, read from
/// Organization for this request only (S16: at most 200 at once).
/// </summary>
internal sealed class GetTeamTodayHandler(IOrganizationQueries organization, ITeamTodayBoards boards, IClock clock)
    : IQueryHandler<GetTeamTodayQuery, TeamTodayView>
{
    public async Task<Result<TeamTodayView>> Handle(GetTeamTodayQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var now = clock.GetCurrentInstant();
        var read = await boards.ReadAsync(query.Viewer, query.Scope, query.Reach, query.Shift, query.Date, now, cancellationToken).ConfigureAwait(false);
        if (read.IsFailure)
        {
            return read.Error!;
        }

        var board = read.Value;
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
/// The board of "Mi equipo hoy" without names: the list (<see cref="GetTeamTodayHandler"/>) and its CSV (<see cref="ExportTeamTodayHandler"/>) read the
/// same board for the same filters.
/// </summary>
internal interface ITeamTodayBoards
{
    /// <summary>
    /// The board of <paramref name="scope"/> narrowed by the parameters <c>scope</c>, <c>shift</c> and <c>date</c> (already validated in their shapes) at
    /// <paramref name="now"/>; a date that is neither today nor yesterday is a 400, with the same instant the board is read at.
    /// </summary>
    Task<Result<TeamTodayBoard>> ReadAsync(
        UserId viewer, EmployeeScope scope, string? reachText, string? shiftText, string? dateText, Instant now, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="ITeamTodayBoards"/> from the cache of 30 seconds (05 §11.2), or computed with <see cref="TeamTodayReader"/> when the cache does not have it.
/// </summary>
internal sealed class TeamTodayBoards(ITenantMembers members, ITenantContext tenantContext, HybridCache cache, IServiceScopeFactory scopes) : ITeamTodayBoards
{
    public async Task<Result<TeamTodayBoard>> ReadAsync(
        UserId viewer, EmployeeScope scope, string? reachText, string? shiftText, string? dateText, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        // The validator already checked the shapes: these parse.
        _ = TodayBoard.TryParseReach(reachText, out var reach);
        _ = TeamToday.TryParseShift(shiftText, out var shift);
        _ = TeamToday.TryParseDate(dateText, out var date);
        if (date is { } asked && !TeamToday.IsTodayOrYesterday(asked, now))
        {
            return GetTeamTodayValidator.Invalid("date", "La fecha va en formato aaaa-mm-dd y es la de hoy o la de ayer.");
        }

        // The team of the caller narrows the scope of the permission, never widens it (as in /dashboards/today). Someone without an employee record has no
        // team.
        EmployeeScope? team = null;
        if (reach is { } chosen)
        {
            team = await members.GetEmployeeAsync(viewer, cancellationToken).ConfigureAwait(false) is { } employee
                ? EmployeeScope.TeamOf(employee, chosen)
                : EmployeeScope.Nothing;
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The team of today is read inside the scope of a tenant.");
        var request = new TeamTodayRequest(scope, team, shift, date);
        return await cache.GetOrCreateAsync(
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
    }
}

/// <summary>
/// Computes the board of "Mi equipo hoy" without names: who the scope reaches (and the team, when narrowed), their rows of the daily fact of the date (or
/// around today), the row of each one, and their presence live from TimeTracking, with the reads of <see cref="DashboardRows"/>. A row of a past date (the
/// <c>date</c> of yesterday) is seen only on the structure of its date too (D54 DD-1, <see cref="DashboardRows.OnTheirDateAsync"/>).
/// </summary>
/// <remarks>
/// <para>SUPUESTO: as on the board of the day, a worker within reach without a row of the date does not appear (S8).</para>
/// <para>
/// SUPUESTO (S6 for today): without <c>date</c> every row is of today in its reference zone (<see cref="TodayBoard.Today"/>), the today the scope of
/// today reads at the work site of each worker, so the scope alone decides, as on the board of the day. With <c>date</c>, a row of a date before today in
/// its zone is of the past: the worker must be in the scope of today and their structure of that date in the scope too.
/// </para>
/// </remarks>
internal sealed class TeamTodayReader(ReportingDbContext context, IEmployeeScopeFilter filter, ReportReaches reaches, ITimeTrackingQueries timeTracking)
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
        var rows = request.Date is null
            ? TodayBoard.Today(read, now)
            : await DashboardRows.OnTheirDateAsync(read, request.Scope, request.Team, within, now, reaches, cancellationToken).ConfigureAwait(false);
        var presence = await DashboardRows.PresenceAsync(timeTracking, rows, now, cancellationToken).ConfigureAwait(false);
        return TeamToday.Board(rows, presence, now, request.Date ?? TodayBoard.SharedDate(rows, anchor), request.Shift);
    }
}
