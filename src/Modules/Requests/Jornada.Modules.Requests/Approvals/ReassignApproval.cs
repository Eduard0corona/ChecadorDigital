using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// The body of <c>POST /approvals/{stepId}/reassign</c> (07 API-Approvals: "Reasignar a otro aprobador con motivo"). <c>SUPUESTO</c> 47 of the note: 07 does
/// not give it, so it is <c>{"assignee":"HrOfScope","reasonCode":"…"}</c> or <c>{"assignee":"SpecificUser","userId":"…","reasonCode":"…"}</c>.
/// </summary>
/// <param name="Assignee">Who the step waits for after it: <c>HrOfScope</c> or <c>SpecificUser</c>.</param>
/// <param name="ReasonCode">Why: a code of <see cref="ApprovalReassignmentReasons"/>, never free text (<c>PA-F2-004-15</c>, option (b)).</param>
/// <param name="UserId">The user of a <c>SpecificUser</c>; absent for HR of the scope.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalReassignRequest(string? Assignee, string? ReasonCode, Guid? UserId = null);

/// <summary>The new step of a reassignment (<c>SUPUESTO</c> 47: the step, as the answer of a decision).</summary>
/// <param name="StepId">The new pending step.</param>
/// <param name="SupersededStepId">The step it supersedes.</param>
/// <param name="SubjectType">The type of its subject.</param>
/// <param name="SubjectId">Its subject.</param>
/// <param name="Level">Its level in the route, the one of the superseded step.</param>
/// <param name="Assignee"><c>HrOfScope</c> or <c>SpecificUser</c>.</param>
/// <param name="UserId">The user of a <c>SpecificUser</c>; null for HR of the scope.</param>
/// <param name="Status"><c>Pending</c>: reassigning never decides (D14).</param>
/// <param name="DueAt">When it escalates, the date of the superseded step (<c>PA-F2-004-9</c>; 07 <c>Instant</c>); null when that step had none (<c>NoticeOnly</c>).</param>
/// <param name="ReassignedAt">When, by the trusted clock of the server (07 <c>Instant</c>).</param>
/// <param name="ETag">The version of the new step, for the <c>If-Match</c> of its decision; <c>etag</c> on the wire.</param>
internal sealed record ApprovalReassignmentView(
    Guid StepId,
    Guid SupersededStepId,
    string SubjectType,
    Guid SubjectId,
    int Level,
    string Assignee,
    Guid? UserId,
    string Status,
    string? DueAt,
    string ReassignedAt,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>Reassigns a pending step (07 API-Approvals <c>POST /approvals/{stepId}/reassign</c>, <c>Approval.Reassign</c>; BLK-F2-004 part 4d-2).</summary>
/// <param name="Person">Who reassigns.</param>
/// <param name="Scope">Their scope for <c>Approval.Reassign</c>: their units as HR (O) or the whole tenant as an administrator (A).</param>
/// <param name="StepId">The step.</param>
/// <param name="Assignee"><c>HrOfScope</c> or <c>SpecificUser</c>.</param>
/// <param name="UserId">The user of a <c>SpecificUser</c>.</param>
/// <param name="ReasonCode">The code of the reason.</param>
/// <param name="IfMatch">The <c>etag</c> the person read, if they send it (07 §1.6, as a decision); null for the version in force.</param>
internal sealed record ReassignApprovalCommand(
    UserId Person, EmployeeScope Scope, Guid StepId, string? Assignee, Guid? UserId, string? ReasonCode, string? IfMatch)
    : ICommand<ApprovalReassignmentView>;

/// <summary>The shape of the body; the messages are in es-MX and never repeat what was sent.</summary>
internal sealed class ReassignApprovalValidator : IValidator<ReassignApprovalCommand>
{
    public IReadOnlyList<Error> Validate(ReassignApprovalCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        switch (instance.Assignee)
        {
            case RequestsVocabulary.HrOfScope when instance.UserId is not null:
                errors.Add(Invalid(ReassignApprovalHandler.UserIdField, "RH del alcance es un grupo: no lleva usuario."));
                break;
            case RequestsVocabulary.SpecificUser when instance.UserId is not { } user || user == Guid.Empty:
                errors.Add(Invalid(ReassignApprovalHandler.UserIdField, "Indica el usuario que decidirá el paso."));
                break;
            case RequestsVocabulary.HrOfScope or RequestsVocabulary.SpecificUser:
                break;
            default:
                errors.Add(Invalid(ReassignApprovalHandler.AssigneeField, "Indica a quién pasa el paso: HrOfScope o SpecificUser."));
                break;
        }

        if (!ApprovalReassignmentReasons.IsCode(instance.ReasonCode))
        {
            errors.Add(Invalid(ApprovalReassignmentReasons.Property, "El motivo debe ser uno de " + string.Join(", ", ApprovalReassignmentReasons.Codes) + "."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Reassigns a pending step (A-4, RN-205): HR whose units reach its worker, or an administrator, gives it to HR of the scope or to one user of the tenant
/// whose <c>Approval.Decide</c> reaches that worker (SEC-028: role and scope, denied by default), with a code of the reason. The step is <c>Superseded</c> and a new pending step of the same level waits for the new
/// approver with its date of escalation (<see cref="PendingStepReplacement"/>, the mechanics of part 4d-1); nobody decides either (D14), and the module
/// of the subject is told nothing, because it still waits for one decision. The audit log gets ids and the code only.
/// </summary>
/// <remarks>
/// In this order: 400 for the body (the pipeline); 404 for a step that does not exist or out of the scope of the permission (07 §2.3, SEC-028), and for a
/// user who is not an active member of the tenant; under the lock of the subject, 403 <c>ConflictOfInterest</c> for a reassigner or a new approver who is
/// the worker or the requester (RN-201), 409 <c>InvalidStateTransition</c> for a step no longer pending, for the same approver and for a user whose
/// <c>Approval.Decide</c> does not reach its worker; 412 for an <c>If-Match</c> that is not the version in force (<c>SUPUESTO</c> 91 to 95 of the note).
/// <para>
/// A step of an instance of a frozen route is replaced with the next revision of its route, <c>ManagerChanged</c> (part 4i-2a, 06: "cada reasignación
/// agrega una fila"). <c>SUPUESTO</c> 197 of the note: its <c>CauseMessageId</c> is the id of the step it supersedes, which a reassignment supersedes once
/// (it is never pending again), so a retry can never make a second revision, and its <c>CauseEffectiveDate</c> is the date of the reassignment in the
/// zone of the tenant. <c>SUPUESTO</c> 200: the row is of the system, as <c>CK_ApprovalRouteSnapshot_Actor</c> demands; who asked for it stays in the
/// steps and in the audit log.
/// </para>
/// </remarks>
internal sealed class ReassignApprovalHandler(
    RequestsDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IPersonAccess people,
    IEmployeeScopeFilter scopeFilter,
    IManagerReachPolicy reachPolicy,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider,
    TenantCalendar calendar)
    : ICommandHandler<ReassignApprovalCommand, ApprovalReassignmentView>
{
    /// <summary>The name of the new approver in the body.</summary>
    public const string AssigneeField = "assignee";

    /// <summary>The name of the user of a <c>SpecificUser</c> in the body.</summary>
    public const string UserIdField = "userId";

    /// <summary>The cause of a reassignment asked for with <c>POST /approvals/{stepId}/reassign</c>, in the scope of its entry.</summary>
    public const string ReassignCause = "Reassign";

    // 07 Instant: UTC with milliseconds and Z.
    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    public async Task<Result<ApprovalReassignmentView>> Handle(ReassignApprovalCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var found = await context.ApprovalSteps.AsNoTracking()
            .Where(row => row.Id == command.StepId)
            .Select(static row => new { row.SubjectType, row.SubjectId, row.SubjectEmployeeId })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        // 07 §2.3: out of the scope of Approval.Reassign (HR its units, the administrator the tenant) the step does not exist for the caller (SEC-028).
        if (found is null || !await command.Scope.IncludesAsync(found.SubjectEmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un paso de aprobación con ese id a tu alcance.");
        }

        var (target, mayDecide) = await TargetAsync(command, found.SubjectEmployeeId, cancellationToken).ConfigureAwait(false);
        if (target is null)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay una persona activa con ese usuario en la empresa.");
        }

        // As the other commands over the steps of a subject (part 4d-1): under its lock, read again, so an opening, a cancellation or a change of manager of
        // the same subject waits for this one or is seen by it.
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A step is of one tenant: the command runs with its tenant in scope.");
        if (!await RequestsLocks.AcquireAsync(context, RequestsLocks.Subject(tenant, found.SubjectType, found.SubjectId), cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The lock of the subject was not granted.");
        }

        var step = await context.ApprovalSteps.SingleAsync(row => row.Id == command.StepId, cancellationToken).ConfigureAwait(false);
        var reassigner = new Party(command.Person, await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false));
        var conflicts = new ConflictSet(step.SubjectEmployeeId, new Party(step.RequesterUserId, null));
        var current = PendingStepRoutes.AssignmentOf(step);
        var refusal = ApprovalReassignments.Check(Enum.Parse<StepStatus>(step.Status), current, target, conflicts, reassigner, mayDecide);
        if (Refused(refusal) is { } error)
        {
            return error;
        }

        if (command.IfMatch is not null && !(EntityTags.Parse(command.IfMatch) is { } expected && expected.AsSpan().SequenceEqual(step.RowVersion)))
        {
            return Error.PreconditionFailed(
                ErrorCodes.ConcurrencyConflict, "El paso cambió desde que lo consultaste: vuelve a leer la bandeja y reasigna la versión nueva.");
        }

        var reassignedAt = clock.GetCurrentInstant();

        // A step of an instance (part 4i-2a) gets the next revision of its route; one of 19h is reassigned as before, without reading the zone.
        var cause = step.FlowInstanceId is null ? null
            : new RouteRevisionCause(step.Id, TenantCalendar.Today(reassignedAt, await calendar.ZoneAsync(cancellationToken).ConfigureAwait(false)));
        ApprovalStep replacement;
        try
        {
            replacement = await PendingStepReplacement.SupersedeAsync(context, step, target, command.Person, cause, timeProvider, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A decision, which does not take the lock, landed between the read and the save: the step no longer waits (RN-203: the first one wins).
            return Refused(ReassignmentRefusal.NotPending)!;
        }

        // IAuditTrail: last. Ids, codes and the code of the reason only; never a name nor free text.
        await audit.RecordAsync(
            new AuditRecord(RerouteAfterManagerChangeHandler.ReassignedAction, nameof(ApprovalStep), step.Id.ToString("D"))
            {
                Scope = new JsonObject
                {
                    ["subjectType"] = step.SubjectType,
                    ["subjectId"] = step.SubjectId.ToString("D"),
                    ["employeeId"] = step.SubjectEmployeeId.Value.ToString("D"),
                    ["replacementStepId"] = replacement.Id.ToString("D"),
                    ["cause"] = ReassignCause,
                },
                Changes =
                [
                    AuditChange.Plain("Status", RequestsVocabulary.Pending, step.Status),
                    AuditChange.Plain("AssigneeKind", current.Kind.ToString(), replacement.AssigneeKind),
                    AuditChange.Plain("AssigneeEmployeeId", step.AssigneeEmployeeId?.Value.ToString("D"), replacement.AssigneeEmployeeId?.Value.ToString("D")),
                    AuditChange.Plain("AssigneeUserId", step.AssigneeUserId?.Value.ToString("D"), replacement.AssigneeUserId?.Value.ToString("D")),
                ],
                Reason = command.ReasonCode,
            },
            cancellationToken).ConfigureAwait(false);

        return new ApprovalReassignmentView(
            replacement.Id,
            step.Id,
            replacement.SubjectType,
            replacement.SubjectId,
            replacement.Level,
            replacement.AssigneeKind,
            replacement.AssigneeUserId?.Value,
            replacement.Status,
            replacement.DueAtUtc is { } due ? InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(due, DateTimeKind.Utc))) : null,
            InstantText.Format(reassignedAt),
            EntityTags.Format(replacement.RowVersion));
    }

    /// <summary>The answer of 07 §1.3 to a refusal; null when it is admitted.</summary>
    internal static Error? Refused(ReassignmentRefusal refusal) => refusal switch
    {
        ReassignmentRefusal.None => null,
        ReassignmentRefusal.ReassignerInConflict =>
            Error.Forbidden(DecideApprovalHandler.ConflictOfInterest, "Nadie reasigna un paso sobre su propio registro: otra persona de RH debe hacerlo."),
        ReassignmentRefusal.TargetInConflict =>
            Error.Forbidden(DecideApprovalHandler.ConflictOfInterest, "El paso no puede pasar al trabajador ni a quien hizo la solicitud: nadie decide lo suyo."),
        ReassignmentRefusal.NotPending =>
            Error.Conflict(ApprovalDelegationRules.InvalidStateTransition, "Este paso ya no espera una decisión: no se reasigna."),
        ReassignmentRefusal.SameApprover =>
            Error.Conflict(ApprovalDelegationRules.InvalidStateTransition, "El paso ya espera a ese aprobador."),
        ReassignmentRefusal.TargetMayNotDecide =>
            Error.Conflict(ApprovalDelegationRules.InvalidStateTransition, "Esa persona no decide aprobaciones de este trabajador: elige a otra o a RH del alcance."),
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A refusal of a reassignment."),
    };

    // The new approver: HR of the scope, or an active member of the tenant (a user of another tenant, or of nobody, does not exist here). A specific user
    // decides only with Approval.Decide in one of their roles in force whose scope reaches the worker of the step (SEC-028; SUPUESTO 92 of the note: a
    // person never gets a step about someone their scope does not reach), counted as in a session with a second factor, because every role that holds it
    // asks for one (SEC-024), and with the reach of a manager of the tenant.
    private async ValueTask<(Assignment? Target, bool MayDecide)> TargetAsync(
        ReassignApprovalCommand command, EmployeeId worker, CancellationToken cancellationToken)
    {
        if (command.Assignee != RequestsVocabulary.SpecificUser)
        {
            return (Assignment.Hr, true);
        }

        var user = Jornada.SharedKernel.UserId.From(command.UserId!.Value);
        var access = await people.ReadAsync(user, cancellationToken).ConfigureAwait(false);
        if (access.Status != TenantMemberStatus.Active)
        {
            return (null, false);
        }

        var (scope, held) = await PermissionReach.ResolveAsync(
            PermissionReach.Counting(access.Roles, multiFactor: true),
            Permissions.ApprovalDecide,
            PermissionCondition.None,
            audience: null,
            _ => ValueTask.FromResult(access.Employee),
            reachPolicy.GetAsync,
            cancellationToken).ConfigureAwait(false);
        var reaches = held && await scope.IncludesAsync(worker, scopeFilter, cancellationToken).ConfigureAwait(false);
        return (new Assignment(ApproverKind.SpecificUser, new Party(user, access.Employee)), reaches);
    }
}
