using System.Globalization;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Requests.Requests;

/// <summary>A page of requests (07 API-Requests), the latest effect first.</summary>
/// <param name="Items">The requests of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record RequestPage(IReadOnlyList<RequestSummary> Items, string? NextCursor);

/// <summary>The worker of a request: their employee record and the name the tenant shows of them (null without a name in Organization).</summary>
/// <param name="Id">The employee.</param>
/// <param name="DisplayName">The name the tenant shows.</param>
internal sealed record RequestEmployee(Guid Id, string? DisplayName);

/// <summary>
/// A request in a list (UX-030: "icono del tipo, título, fecha de efecto, <c>StatusBadge</c>"). Never its reason, its note nor its payload: the detail
/// shows what the list does not (<c>GET /requests/{requestId}</c>).
/// </summary>
/// <param name="Id">The request.</param>
/// <param name="Type">Its type (06 <c>RequestType</c>).</param>
/// <param name="Employee">The worker it is for (RN-182: the beneficiary, whoever submitted it).</param>
/// <param name="Origin">Who submitted it (06 <c>Origin</c>).</param>
/// <param name="Status">Its status (03 §10).</param>
/// <param name="EffectiveFrom">The first day of its effect (<c>YYYY-MM-DD</c>).</param>
/// <param name="EffectiveTo">The last day of its effect, included.</param>
/// <param name="SubmittedAt">When it was submitted (07 <c>Instant</c>).</param>
/// <param name="ResolvedAt">When it reached a resolved status; null while it has not.</param>
/// <param name="ExpiresAt">When it expires without a decision; null when no time counts.</param>
/// <param name="CurrentLevel">The level of its route that decides it now (RN-204); 0 when none does.</param>
/// <param name="ETag">The version of the row, for the <c>If-Match</c> of a cancellation; <c>etag</c> on the wire.</param>
internal sealed record RequestSummary(
    Guid Id,
    string Type,
    RequestEmployee Employee,
    string Origin,
    string Status,
    string EffectiveFrom,
    string EffectiveTo,
    string SubmittedAt,
    string? ResolvedAt,
    string? ExpiresAt,
    int CurrentLevel,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>
/// The requests of the workers in reach (07 API-Requests <c>GET /requests?employeeId=&amp;type=&amp;status=&amp;from=&amp;to=</c>), by pages of a cursor. The
/// scope of the caller for <c>Request.View</c> bounds the workers (05 §4.6); a worker named by the filters that the caller cannot see is not found (07 §2.3).
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Request.View</c>.</param>
/// <param name="EmployeeId">Only the requests of this worker.</param>
/// <param name="Type">Only the requests of one of these types; all of them when empty.</param>
/// <param name="Status">Only the requests in one of these statuses; all of them when empty.</param>
/// <param name="From">The first day (07 §1.5: <c>YYYY-MM-DD</c>, inclusive): the requests whose effect reaches it, or null.</param>
/// <param name="To">The last day (inclusive): the requests whose effect starts by then, or null.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListRequestsQuery(
    EmployeeScope Scope,
    Guid? EmployeeId,
    IReadOnlyList<string> Type,
    IReadOnlyList<string> Status,
    string? From,
    string? To,
    int? Limit,
    string? Cursor)
    : IQuery<RequestPage>;

/// <summary>
/// The requests of the person (07 API-Requests <c>GET /me/requests?type=&amp;status=</c>, UX-030 "Mis solicitudes"), by pages of a cursor: those of their
/// employee record in the tenant of the token; a person without one has none.
/// </summary>
/// <param name="Person">The authenticated person; the worker is their employee record (<see cref="ITenantMembers.GetEmployeeAsync"/>).</param>
/// <param name="Type">Only the requests of one of these types; all of them when empty.</param>
/// <param name="Status">Only the requests in one of these statuses; all of them when empty.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListMyRequestsQuery(UserId Person, IReadOnlyList<string> Type, IReadOnlyList<string> Status, int? Limit, string? Cursor)
    : IQuery<RequestPage>;

/// <summary>The shape of the list of the scope; never the values in the messages.</summary>
internal sealed class ListRequestsValidator : IValidator<ListRequestsQuery>
{
    public IReadOnlyList<Error> Validate(ListRequestsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.EmployeeId == Guid.Empty)
        {
            // The empty UUID is never the id of a worker, and EmployeeId.From refuses it: 400 and not a 500 (MINOR of the review of #479).
            errors.Add(RequestLists.Invalid("employeeId", "El trabajador es el id de un expediente."));
        }

        RequestLists.CheckValues(instance.Type, instance.Status, errors);
        var from = RequestLists.Day(instance.From);
        var to = RequestLists.Day(instance.To);
        if (instance.From is not null && from is null)
        {
            errors.Add(RequestLists.Invalid("from", "La fecha inicial debe ser una fecha AAAA-MM-DD."));
        }

        if (instance.To is not null && to is null)
        {
            errors.Add(RequestLists.Invalid("to", "La fecha final debe ser una fecha AAAA-MM-DD."));
        }

        if (from is { } start && to is { } end && end < start)
        {
            errors.Add(RequestLists.Invalid("to", "La fecha final no puede ser anterior a la inicial."));
        }

        RequestLists.CheckPage(instance.Limit, instance.Cursor, ListRequestsHandler.Filters(instance), errors);
        return errors;
    }
}

/// <summary>The shape of the list of the person; never the values in the messages.</summary>
internal sealed class ListMyRequestsValidator : IValidator<ListMyRequestsQuery>
{
    public IReadOnlyList<Error> Validate(ListMyRequestsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        RequestLists.CheckValues(instance.Type, instance.Status, errors);
        RequestLists.CheckPage(instance.Limit, instance.Cursor, ListRequestsHandler.Filters(instance), errors);
        return errors;
    }
}

/// <summary>
/// Reads one page of requests, the latest effect first (by <c>EffectiveFrom</c>, then by id), then the names of their workers in one call per 200.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> 73 of the note: both lists take <c>Request.View</c>, which the matrix gives each worker over their own records (S), as the lists of
/// corrections take <c>Correction.View</c>; <c>GET /requests</c> lists those of the scope of the caller, so a worker who calls it sees only their own.
/// </para>
/// <para>
/// <c>SUPUESTO</c> 74: the order is the latest effect first (RF-INC-012: "orden por fecha de efecto"), and <c>from</c> and <c>to</c> keep the requests
/// whose days of effect meet the range: a vacation of the 1st to the 10th is in a list from the 5th.
/// </para>
/// <para>
/// <c>SUPUESTO</c> 75: the cursor keeps the first day of the last row and its id, with the filters: a cursor of the other list or with other filters is
/// refused with 400, as in the lists of corrections.
/// </para>
/// </remarks>
internal sealed class ListRequestsHandler(RequestsDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, ITenantMembers members)
    : IQueryHandler<ListRequestsQuery, RequestPage>, IQueryHandler<ListMyRequestsQuery, RequestPage>
{
    public async Task<Result<RequestPage>> Handle(ListRequestsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        IReadOnlyList<EmployeeId>? reached;
        if (query.EmployeeId is { } id)
        {
            var employee = EmployeeId.From(id);
            if (!await query.Scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false)
                || !await organization.EmployeeExistsAsync(employee, cancellationToken).ConfigureAwait(false))
            {
                // 07 §2.3: a worker outside the scope, of another tenant or that does not exist is the same answer.
                return Error.NotFound(ErrorCodes.NotFound, "No hay un trabajador con ese id a tu alcance.");
            }

            reached = [employee];
        }
        else
        {
            reached = await query.Scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        }

        if (reached is { Count: 0 })
        {
            return new RequestPage([], NextCursor: null);
        }

        var rows = context.Requests.AsNoTracking();
        if (reached is not null)
        {
            var workers = reached.ToList();
            rows = rows.Where(row => workers.Contains(row.EmployeeId));
        }

        if (RequestLists.Day(query.From) is { } from)
        {
            var first = new DateOnly(from.Year, from.Month, from.Day);
            rows = rows.Where(row => row.EffectiveTo >= first);
        }

        if (RequestLists.Day(query.To) is { } to)
        {
            var last = new DateOnly(to.Year, to.Month, to.Day);
            rows = rows.Where(row => row.EffectiveFrom <= last);
        }

        return await PageAsync(rows, query.Type, query.Status, query.Limit, query.Cursor, Filters(query), cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<RequestPage>> Handle(ListMyRequestsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await members.GetEmployeeAsync(query.Person, cancellationToken).ConfigureAwait(false) is not { } employee)
        {
            return new RequestPage([], NextCursor: null);
        }

        var rows = context.Requests.AsNoTracking().Where(row => row.EmployeeId == employee);
        return await PageAsync(rows, query.Type, query.Status, query.Limit, query.Cursor, Filters(query), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The filters of the list of the scope as its cursor keeps them, in their canonical form: a cursor of another list is refused.</summary>
    internal static string Filters(ListRequestsQuery query) =>
        string.Join(
            '&',
            "list=requests",
            "employeeId=" + query.EmployeeId?.ToString("D", CultureInfo.InvariantCulture),
            "type=" + RequestLists.Canonical(query.Type),
            "status=" + RequestLists.Canonical(query.Status),
            "from=" + query.From,
            "to=" + query.To);

    /// <summary>The filters of the list of the person as its cursor keeps them.</summary>
    internal static string Filters(ListMyRequestsQuery query) =>
        string.Join('&', "list=me-requests", "type=" + RequestLists.Canonical(query.Type), "status=" + RequestLists.Canonical(query.Status));

    private async Task<RequestPage> PageAsync(
        IQueryable<RequestRecord> rows,
        IReadOnlyList<string> type,
        IReadOnlyList<string> status,
        int? limit,
        string? cursor,
        string filters,
        CancellationToken cancellationToken)
    {
        var types = type.Distinct(StringComparer.Ordinal).ToList();
        if (types.Count > 0)
        {
            rows = rows.Where(row => types.Contains(row.RequestType));
        }

        var statuses = status.Distinct(StringComparer.Ordinal).ToList();
        if (statuses.Count > 0)
        {
            rows = rows.Where(row => statuses.Contains(row.Status));
        }

        if (RequestLists.After(cursor, filters) is { } after)
        {
            // Keyset: the requests after the last one of the previous page in the same order. The ids are compared by SQL Server, as it sorts them.
            rows = rows.Where(row => row.EffectiveFrom < after.EffectiveFrom || (row.EffectiveFrom == after.EffectiveFrom && row.Id < after.Id));
        }

        var size = limit ?? NameCursor.DefaultLimit;
        var page = await rows
            .OrderByDescending(static row => row.EffectiveFrom)
            .ThenByDescending(static row => row.Id)
            .Take(size + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var kept = page.Take(size).ToList();
        var next = page.Count > size ? new NameCursor(RequestLists.Text(kept[^1].EffectiveFrom), kept[^1].Id).Encode(filters) : null;
        var names = await RequestLists.NamesAsync(organization, kept.Select(static row => row.EmployeeId), cancellationToken).ConfigureAwait(false);
        return new RequestPage([.. kept.Select(row => RequestLists.Summary(row, names))], next);
    }
}

/// <summary>The filters, the shape, the cursor and the views the reads of requests share.</summary>
internal static class RequestLists
{
    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private static readonly HashSet<string> Types = new(RequestsVocabulary.RequestTypes, StringComparer.Ordinal);

    private static readonly HashSet<string> Statuses = new(RequestsVocabulary.RequestStatuses, StringComparer.Ordinal);

    /// <summary>The filters <c>type</c> and <c>status</c> name values of 06 (exactly: no other case, no number).</summary>
    public static void CheckValues(IReadOnlyList<string> type, IReadOnlyList<string> status, List<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(errors);
        if (type.Any(static value => !Types.Contains(value)))
        {
            errors.Add(Invalid("type", "El tipo debe ser " + string.Join(", ", RequestsVocabulary.RequestTypes) + "."));
        }

        if (status.Any(static value => !Statuses.Contains(value)))
        {
            errors.Add(Invalid("status", "El estado debe ser " + string.Join(", ", RequestsVocabulary.RequestStatuses) + "."));
        }
    }

    /// <summary>The size of the page is 1 to 200, and the cursor is one of a list with the same <paramref name="filters"/>.</summary>
    public static void CheckPage(int? limit, string? cursor, string filters, List<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (cursor is not null && After(cursor, filters) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una lista con otros filtros."));
        }
    }

    /// <summary>
    /// A day of a filter or of a cursor (<c>YYYY-MM-DD</c>, exactly), or null. The year 0 reads as a valid ISO date but has no <see cref="DateOnly"/>, so it
    /// is refused (400), not a 500 (the MINOR of the second review of #476).
    /// </summary>
    public static LocalDate? Day(string? text) => ApprovalDelegationRules.Date(text) is { Year: >= 1 } day ? day : null;

    /// <summary>The values of a filter in their canonical form: without repetitions and in order.</summary>
    public static string Canonical(IReadOnlyList<string> values) => string.Join(',', values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>Where the previous page ended, or null when the cursor does not decode or is of another list.</summary>
    public static (DateOnly EffectiveFrom, Guid Id)? After(string? cursor, string filters) =>
        NameCursor.Decode(cursor, filters) is { } decoded && Day(decoded.Name) is { } day ? (new DateOnly(day.Year, day.Month, day.Day), decoded.Id) : null;

    /// <summary>The text of a day as 07 writes it.</summary>
    public static string Text(DateOnly day) => ApprovalDelegationRules.Text(new LocalDate(day.Year, day.Month, day.Day));

    /// <summary>The text of an instant of a row as 07 writes it (<c>2027-01-15T15:02:11.482Z</c>).</summary>
    public static string Text(DateTime utc) => InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    /// <summary>The list item of a row, with the name the tenant shows of its worker.</summary>
    public static RequestSummary Summary(RequestRecord row, IReadOnlyDictionary<EmployeeId, string> names)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(names);
        return new RequestSummary(
            row.Id,
            row.RequestType,
            new RequestEmployee(row.EmployeeId.Value, names.GetValueOrDefault(row.EmployeeId)),
            row.Origin,
            row.Status,
            Text(row.EffectiveFrom),
            Text(row.EffectiveTo),
            Text(row.SubmittedAtUtc),
            row.ResolvedAtUtc is { } resolved ? Text(resolved) : null,
            row.ExpiresAtUtc is { } expires ? Text(expires) : null,
            row.CurrentLevel,
            EntityTags.Format(row.RowVersion));
    }

    /// <summary>The names the tenant shows of some workers, in calls of at most 200 (<see cref="IOrganizationQueries.GetEmployeeDisplayNamesAsync"/>).</summary>
    public static async Task<IReadOnlyDictionary<EmployeeId, string>> NamesAsync(
        IOrganizationQueries organization, IEnumerable<EmployeeId> employees, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(employees);
        Dictionary<EmployeeId, string> names = [];
        foreach (var chunk in employees.Distinct().Chunk(NameCursor.MaxLimit))
        {
            foreach (var (employee, name) in await organization.GetEmployeeDisplayNamesAsync(chunk, cancellationToken).ConfigureAwait(false))
            {
                names[employee] = name;
            }
        }

        return names;
    }

    /// <summary>A 400 of a field; the message is in es-MX and never repeats what was sent.</summary>
    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}
