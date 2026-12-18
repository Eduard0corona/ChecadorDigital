using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Requests;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Requests.Requests;

/// <summary>The body of <c>POST /requests/{requestId}/revoke</c> (07 API-Requests: <c>{ reasonCode }</c>).</summary>
/// <param name="ReasonCode">Why it is revoked: a code of <see cref="RequestRevocationReasons"/>, never free text.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record RequestRevokeBody(string? ReasonCode);

/// <summary>A request once cancelled or revoked: its new status and its new version.</summary>
/// <param name="RequestId">The request.</param>
/// <param name="EventType">What was recorded (06 <c>EventType</c>): <c>Cancelled</c> or <c>Revoked</c>.</param>
/// <param name="FromStatus">The status before.</param>
/// <param name="Status">The status now (03 §10).</param>
/// <param name="RecordedAt">When, by the trusted clock of the server (07 <c>Instant</c>).</param>
/// <param name="ETag">The new version of the request; <c>etag</c> on the wire, as in its detail.</param>
internal sealed record RequestWithdrawalView(
    Guid RequestId,
    string EventType,
    string FromStatus,
    string Status,
    string RecordedAt,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>
/// Cancels (<c>Request.Cancel</c>) or revokes (<c>Request.Revoke</c>) a request (07 API-Requests <c>POST /requests/{requestId}/cancel</c> and
/// <c>/revoke</c>; BLK-F2-004 part 4e-2b).
/// </summary>
/// <param name="Person">Who acts.</param>
/// <param name="Scope">Their scope for the permission of the act: their own requests as the worker (S), their units as HR (O).</param>
/// <param name="RequestId">The request.</param>
/// <param name="Act"><see cref="RequestAct.Cancel"/> or <see cref="RequestAct.Revoke"/>.</param>
/// <param name="ReasonCode">The reason of a revocation; null for a cancellation.</param>
/// <param name="IfMatch">The <c>etag</c> of the detail the person read (07 §1.6: mandatory).</param>
internal sealed record WithdrawRequestCommand(UserId Person, EmployeeScope Scope, Guid RequestId, RequestAct Act, string? ReasonCode, string? IfMatch)
    : ICommand<RequestWithdrawalView>;

/// <summary>The reason of a revocation is a code of its catalog; the message never repeats what was sent.</summary>
internal sealed class WithdrawRequestValidator : IValidator<WithdrawRequestCommand>
{
    public IReadOnlyList<Error> Validate(WithdrawRequestCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Act is not (RequestAct.Cancel or RequestAct.Revoke))
        {
            throw new InvalidOperationException("A withdrawal is a cancellation or a revocation.");
        }

        return instance.Act == RequestAct.Revoke && !RequestRevocationReasons.IsCode(instance.ReasonCode)
            ? [RequestLists.Invalid(RequestRevocationReasons.Property, "El motivo debe ser uno de " + string.Join(", ", RequestRevocationReasons.Codes) + ".")]
            : [];
    }
}

/// <summary>
/// Cancels or revokes a request the person reaches with the permission of the act, as <see cref="RequestWithdrawals"/> decides: the worker cancels their
/// pending request and their approved permission before it starts; HR of the scope cancels a pending request and revokes an approved permission, never one
/// of their own (RN-182, RN-201). Records the event in <c>req.RequestEvent</c> (append-only) and its projection in <c>req.Request</c>, then the audit
/// log with ids and codes only. Outside the scope, or if it does not exist, 404.
/// </summary>
internal sealed class WithdrawRequestHandler(
    RequestsDbContext context,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<WithdrawRequestCommand, RequestWithdrawalView>
{
    /// <summary>The action of 06 ENT-AuditEntry for a cancelled request.</summary>
    public const string CancelledAction = "RequestCancelled";

    /// <summary>The action of 06 ENT-AuditEntry for a revoked request.</summary>
    public const string RevokedAction = "RequestRevoked";

    // 03 §12: the reference zone of the country, for a worker without a work site in force.
    private static readonly DateTimeZone ReferenceZone = JornadaTzdb.Provider["America/Mexico_City"];

    public async Task<Result<RequestWithdrawalView>> Handle(WithdrawRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var request = await context.Requests.SingleOrDefaultAsync(row => row.Id == command.RequestId, cancellationToken).ConfigureAwait(false);

        // 07 §2.3 and §1.7: outside the scope of the permission of the act the request does not exist for the caller (SUPUESTO 81 of the note).
        if (request is null || !await command.Scope.IncludesAsync(request.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay una solicitud con ese id a tu alcance.");
        }

        var type = RequestWithdrawals.Of<RequestType>(request.RequestType);
        var from = RequestWithdrawals.Of<RequestStatus>(request.Status);
        var now = clock.GetCurrentInstant();
        var parts = await PartsAsync(command, request, cancellationToken).ConfigureAwait(false);

        // Only the cancellation of an approved request asks whether it started (RN-182, RN-108); the other rows have no such guard.
        var hasStarted = from == RequestStatus.Approved && command.Act == RequestAct.Cancel
            && await HasStartedAsync(request, now, cancellationToken).ConfigureAwait(false);
        var (refusal, transition) = RequestWithdrawals.Decide(type, from, command.Act, parts, hasStarted);
        if (Refused(refusal, command.Act) is { } error)
        {
            return error;
        }

        if (EntityTags.Parse(command.IfMatch) is not { } expected || !expected.AsSpan().SequenceEqual(request.RowVersion))
        {
            return Stale();
        }

        var row = transition!;
        var recordedAtUtc = now.ToDateTimeUtc();
        context.RequestEvents.Add(new RequestEventRecord
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            RequestId = request.Id,
            EventType = row.Event.ToString(),
            FromStatus = request.Status,
            ToStatus = row.To.ToString(),
            PayloadJson = command.Act == RequestAct.Revoke ? RequestRevocationReasons.Payload(command.ReasonCode!) : null,
            RecordedAtUtc = recordedAtUtc,
            ActorUserId = command.Person,
            ActorKind = RequestsVocabulary.UserActor,
        });
        request.Status = row.To.ToString();
        if (RequestMachine.IsResolved(row.To))
        {
            // SUPUESTO 68: each resolution writes its time again; the whole history stays in the events.
            request.ResolvedAtUtc = recordedAtUtc;
        }

        request.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        request.UpdatedByUserId = command.Person;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale();
        }

        // IAuditTrail: last, with ids and codes only (the reason of a revocation is a code of its catalog).
        await audit.RecordAsync(
            new AuditRecord(command.Act == RequestAct.Revoke ? RevokedAction : CancelledAction, "Request", request.Id.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["employeeId"] = request.EmployeeId.Value.ToString("D"),
                    ["requestType"] = request.RequestType,
                    ["eventType"] = row.Event.ToString(),
                },
                Changes = [AuditChange.Plain("Status", from.ToString(), request.Status)],
                Reason = command.Act == RequestAct.Revoke ? command.ReasonCode : null,
            },
            cancellationToken).ConfigureAwait(false);

        return new RequestWithdrawalView(
            request.Id, row.Event.ToString(), from.ToString(), request.Status, RequestLists.Text(recordedAtUtc), EntityTags.Format(request.RowVersion));
    }

    /// <summary>The answer of 07 §1.3 to a refusal of the machine; null when it is admitted.</summary>
    /// <param name="refusal">The refusal.</param>
    /// <param name="act">What was asked for.</param>
    internal static Error? Refused(RequestRefusal refusal, RequestAct act) => refusal switch
    {
        RequestRefusal.None => null,
        RequestRefusal.RequestAlreadyResolved =>
            Error.Conflict(DecideApprovalHandler.RequestAlreadyResolved, "Esta solicitud ya se resolvió: la primera resolución gana."),
        RequestRefusal.InvalidStateTransition => Error.Conflict(
            ApprovalDelegationRules.InvalidStateTransition,
            act == RequestAct.Revoke
                ? "Solo se revoca un permiso aprobado."
                : "Esta solicitud ya no se puede cancelar desde aquí: ya empezó, o su cancelación la resuelve su tipo."),
        RequestRefusal.Forbidden => Error.Forbidden(
            ErrorCodes.Forbidden,
            act == RequestAct.Revoke ? "Solo RH del alcance revoca un permiso aprobado." : "Una solicitud aprobada solo la cancela el trabajador."),
        RequestRefusal.ConflictOfInterest =>
            Error.Forbidden(DecideApprovalHandler.ConflictOfInterest, "Nadie revoca su propia solicitud: otra persona de RH debe hacerlo."),
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A refusal of the machine."),
    };

    // The parts the person plays towards the request (RequestParts): the worker it is for, who filed it, and HR whose units (or the whole tenant) reach
    // its worker. Never the approver: no request opens a step yet (part 4i), and an approver neither cancels nor revokes.
    private async ValueTask<RequestParts> PartsAsync(WithdrawRequestCommand command, RequestRecord request, CancellationToken cancellationToken)
    {
        var parts = RequestParts.None;
        if (await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false) == request.EmployeeId)
        {
            parts |= RequestParts.Worker;
        }

        if (request.RequesterUserId == command.Person)
        {
            parts |= RequestParts.Requester;
        }

        var hr = ApprovalInboxHandler.HrScope(command.Scope);
        if (!hr.IsNothing && await scopeFilter.ContainsAsync(hr, request.EmployeeId, cancellationToken).ConfigureAwait(false))
        {
            parts |= RequestParts.Hr;
        }

        return parts;
    }

    // SUPUESTO 83 of the note: until the subtype gives the authorized time (BLK-F2-005), a permission starts with its first day, at 00:00 of the zone of
    // the work site of the worker in force (or the reference zone, without one), so on that day it is no longer cancelled.
    private async ValueTask<bool> HasStartedAsync(RequestRecord request, Instant now, CancellationToken cancellationToken)
    {
        var today = (await organization.GetPunchContextAsync(request.EmployeeId, now, cancellationToken).ConfigureAwait(false))?.Date
            ?? now.InZone(ReferenceZone).Date;
        return today.ToDateOnly() >= request.EffectiveFrom;
    }

    private static Error Stale() =>
        Error.PreconditionFailed(ErrorCodes.ConcurrencyConflict, "La solicitud cambió desde que la consultaste: vuelve a leerla.");
}
