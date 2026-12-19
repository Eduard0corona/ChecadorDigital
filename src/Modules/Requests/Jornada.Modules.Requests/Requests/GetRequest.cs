using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Domain.Requests;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Requests;

/// <summary>
/// A request with its timeline (07 API-Requests <c>GET /requests/{requestId}</c>, UX-038: "tipo, <c>StatusBadge</c>, datos enviados, línea de tiempo").
/// The reason, the frozen route, the steps, the context of the approver, the payload of each type and the free texts arrive with the parts that write
/// them and decide who sees them (<c>SUPUESTO</c> 76 of the note).
/// </summary>
/// <param name="Id">The request.</param>
/// <param name="Type">Its type (06 <c>RequestType</c>).</param>
/// <param name="Employee">The worker it is for.</param>
/// <param name="Origin">Who submitted it (06 <c>Origin</c>).</param>
/// <param name="RequestedBy">The name the tenant shows of the person who submitted it; null for a person no longer in the tenant.</param>
/// <param name="Status">Its status (03 §10).</param>
/// <param name="EffectiveFrom">The first day of its effect (<c>YYYY-MM-DD</c>).</param>
/// <param name="EffectiveTo">The last day of its effect, included.</param>
/// <param name="SubmittedAt">When it was submitted (07 <c>Instant</c>).</param>
/// <param name="ResolvedAt">When it reached a resolved status; null while it has not.</param>
/// <param name="ExpiresAt">When it expires without a decision; null when no time counts.</param>
/// <param name="CurrentLevel">The level of its route that decides it now (RN-204); 0 when none does.</param>
/// <param name="Timeline">Its events (06 ENT-RequestEvent), the oldest first.</param>
/// <param name="ETag">The version of the row, for the <c>If-Match</c> of a cancellation; <c>etag</c> on the wire.</param>
internal sealed record RequestDetail(
    Guid Id,
    string Type,
    RequestEmployee Employee,
    string Origin,
    string? RequestedBy,
    string Status,
    string EffectiveFrom,
    string EffectiveTo,
    string SubmittedAt,
    string? ResolvedAt,
    string? ExpiresAt,
    int CurrentLevel,
    IReadOnlyList<RequestEventView> Timeline,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>
/// A step of the timeline (UX-038: "Enviada 13/11 08:40 → … → Aprobada por Luis, por delegación de Mariana, 11:02"): what happened, from which status to
/// which, at which level, when, and who, by the names the tenant shows. Never the device nor the payload of the type; of a revocation, only the code of its
/// reason (<c>SUPUESTO</c> 88 of the note).
/// </summary>
/// <param name="Id">The event.</param>
/// <param name="EventType">What happened (06 <c>EventType</c>).</param>
/// <param name="FromStatus">The status before; null for the submission.</param>
/// <param name="ToStatus">The status after.</param>
/// <param name="Level">The level of the route of an approver's act (RN-204); null for any other event.</param>
/// <param name="RecordedAt">When the server recorded it, by its trusted clock (07 <c>Instant</c>).</param>
/// <param name="ActorKind"><c>User</c> or <c>System</c> (the expiry).</param>
/// <param name="Actor">The name the tenant shows of the person who acted; null for the system or a person no longer in the tenant.</param>
/// <param name="OnBehalfOf">The name of the person on whose behalf they acted (06 §1.4); null when they acted for themselves.</param>
/// <param name="DelegatedFrom">The manager whose approval was delegated (RN-202, "por delegación de"); null without a delegation.</param>
/// <param name="ReasonCode">
/// The code of the reason of a <c>Revoked</c> event (<see cref="RequestRevocationReasons"/>), when what it carries is exactly that; null for any other.
/// </param>
internal sealed record RequestEventView(
    Guid Id,
    string EventType,
    string? FromStatus,
    string ToStatus,
    int? Level,
    string RecordedAt,
    string ActorKind,
    string? Actor,
    string? OnBehalfOf,
    RequestEmployee? DelegatedFrom,
    string? ReasonCode);

/// <summary>Reads a request (07 API-Requests <c>GET /requests/{requestId}</c>, <c>Request.View</c>).</summary>
/// <param name="Scope">The scope of the caller for <c>Request.View</c>.</param>
/// <param name="RequestId">The request.</param>
internal sealed record GetRequestQuery(EmployeeScope Scope, Guid RequestId) : IQuery<RequestDetail>;

/// <summary>
/// Reads a request and its events for whoever reaches its worker with <c>Request.View</c>: the worker their own, the manager their team, HR, payroll and
/// audit their scope (07: "Involucrados", <c>SUPUESTO</c> 77, as the detail of a correction). Outside that scope, or if it does not exist, 404.
/// </summary>
internal sealed class GetRequestHandler(RequestsDbContext context, IEmployeeScopeFilter scopeFilter, IOrganizationQueries organization, ITenantMembers members)
    : IQueryHandler<GetRequestQuery, RequestDetail>
{
    public async Task<Result<RequestDetail>> Handle(GetRequestQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var request = await context.Requests.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.RequestId, cancellationToken).ConfigureAwait(false);

        // 07 §2.3 and §1.7: outside the scope the request does not exist for the caller.
        if (request is null || !await query.Scope.IncludesAsync(request.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay una solicitud con ese id a tu alcance.");
        }

        var events = await context.RequestEvents.AsNoTracking()
            .Where(row => row.RequestId == request.Id)
            .OrderBy(static row => row.RecordedAtUtc)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        EmployeeId[] employees =
        [
            request.EmployeeId,
            .. events.Where(static row => row.DelegatedFromEmployeeId is not null).Select(static row => row.DelegatedFromEmployeeId!.Value),
        ];
        var names = await RequestLists.NamesAsync(organization, employees, cancellationToken).ConfigureAwait(false);
        UserId[] users =
        [
            request.RequesterUserId,
            .. events.Where(static row => row.ActorUserId is not null).Select(static row => row.ActorUserId!.Value),
            .. events.Where(static row => row.OnBehalfOfUserId is not null).Select(static row => row.OnBehalfOfUserId!.Value),
        ];
        var people = await members.FindManyAsync([.. users.Distinct()], cancellationToken).ConfigureAwait(false);
        var summary = RequestLists.Summary(request, names);
        return new RequestDetail(
            summary.Id,
            summary.Type,
            summary.Employee,
            summary.Origin,
            Name(people, request.RequesterUserId),
            summary.Status,
            summary.EffectiveFrom,
            summary.EffectiveTo,
            summary.SubmittedAt,
            summary.ResolvedAt,
            summary.ExpiresAt,
            summary.CurrentLevel,
            [.. events.Select(row => Event(row, names, people))],
            summary.ETag);
    }

    private static RequestEventView Event(RequestEventRecord row, IReadOnlyDictionary<EmployeeId, string> names, IReadOnlyDictionary<UserId, TenantMember> people) =>
        new(
            row.Id,
            row.EventType,
            row.FromStatus,
            row.ToStatus,
            row.Level,
            RequestLists.Text(row.RecordedAtUtc),
            row.ActorKind,
            row.ActorUserId is { } actor ? Name(people, actor) : null,
            row.OnBehalfOfUserId is { } principal ? Name(people, principal) : null,
            row.DelegatedFromEmployeeId is { } manager ? new RequestEmployee(manager.Value, names.GetValueOrDefault(manager)) : null,
            RequestRevocationReasons.Of(row.EventType, row.PayloadJson));

    private static string? Name(IReadOnlyDictionary<UserId, TenantMember> people, UserId user) => people.TryGetValue(user, out var person) ? person.DisplayName : null;
}
