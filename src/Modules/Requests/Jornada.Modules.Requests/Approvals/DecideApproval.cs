using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>The body of <c>POST /approvals/{stepId}/approve</c> (07 API-Approvals): an optional comment and the optional <c>changes</c> of its type.</summary>
/// <param name="Comment">What the approver says (at most 1,000 characters); null or absent for none.</param>
/// <param name="Changes">The <c>changes</c> of the type of the subject (for a correction, <c>{"proposed":{…}}</c>, a counterproposal); null for none.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalApproveRequest(string? Comment, JsonElement? Changes);

/// <summary>The body of <c>POST /approvals/{stepId}/reject</c> (07 API-Approvals): the comment, mandatory (RN-182, RN-184).</summary>
/// <param name="Comment">Why it is rejected (1 to 1,000 characters).</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalRejectRequest(string? Comment);

/// <summary>A step once decided (07 API-Approvals: "paso actualizado").</summary>
/// <param name="StepId">The step.</param>
/// <param name="SubjectType">The type of its subject.</param>
/// <param name="SubjectId">Its subject.</param>
/// <param name="Status"><c>Approved</c> or <c>Rejected</c>.</param>
/// <param name="DecidedAt">When, by the trusted clock of the server (07 <c>Instant</c>).</param>
/// <param name="WithChanges">Whether it was approved with <c>changes</c>.</param>
/// <param name="ETag">The new version of the step; <c>etag</c> on the wire, as in the inbox.</param>
internal sealed record ApprovalDecisionView(
    Guid StepId,
    string SubjectType,
    Guid SubjectId,
    string Status,
    string DecidedAt,
    bool WithChanges,
    [property: JsonPropertyName("etag")] string ETag);

/// <summary>Decides a pending step (07 API-Approvals <c>approve</c> and <c>reject</c>, <c>Approval.Decide</c>; BLK-F1-019 part 19h-3).</summary>
/// <param name="Person">Who decides.</param>
/// <param name="Scope">Their scope for <c>Approval.Decide</c>: their team as a manager (T), their units as HR (O) or the whole tenant (A).</param>
/// <param name="StepId">The step.</param>
/// <param name="Decision">Approve or reject.</param>
/// <param name="Comment">The comment; mandatory to reject.</param>
/// <param name="Changes">The <c>changes</c> of an approval; never in a rejection.</param>
/// <param name="IfMatch">The <c>etag</c> the person read in the inbox, if they send it (07 §1.6); null to decide on the version in force.</param>
/// <param name="SecondFactor">
/// Whether the session passed a second factor (<see cref="PermissionReach.PassedSecondFactor"/>): which roles count when the scope is resolved again under
/// the lock (SEC-024), as the endpoint counted them.
/// </param>
internal sealed record DecideApprovalCommand(
    UserId Person,
    EmployeeScope Scope,
    Guid StepId,
    ApprovalDecision Decision,
    string? Comment,
    JsonElement? Changes,
    string? IfMatch,
    bool SecondFactor = false)
    : ICommand<ApprovalDecisionView>;

/// <summary>The shape of the body; the messages are in es-MX and never repeat what was sent.</summary>
internal sealed class DecideApprovalValidator : IValidator<DecideApprovalCommand>
{
    public IReadOnlyList<Error> Validate(DecideApprovalCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Comment is { } comment)
        {
            if (comment.Length > RequestsVocabulary.NoteMaxLength)
            {
                errors.Add(Invalid(DecideApprovalHandler.CommentField, "El comentario admite hasta 1,000 caracteres."));
            }
            else if (!RequestNotes.IsWellFormed(comment))
            {
                errors.Add(Invalid(DecideApprovalHandler.CommentField, "El comentario tiene caracteres que no son texto válido."));
            }
        }

        if (instance.Decision == ApprovalDecision.Rejected && string.IsNullOrWhiteSpace(instance.Comment))
        {
            errors.Add(Invalid(DecideApprovalHandler.CommentField, "Escribe por qué rechazas la solicitud."));
        }

        if (instance.Changes is { } changes && changes.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
        {
            errors.Add(Invalid(DecideApprovalHandler.ChangesField, "Los cambios deben ser un objeto."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Decides a pending step of one level (ADR-020; RN-200, RN-201, A-4): whoever it is assigned to (the direct manager of a <c>DirectManager</c> step, the
/// user of a <c>SpecificUser</c> step) or HR whose scope reaches its worker, whatever its assignee (A-4: "RH puede resolver"); never the worker it is about
/// (RN-201: 403 <c>ConflictOfInterest</c>).
/// The module of the subject checks first that it still waits and that the <c>changes</c> are valid (<see cref="IApprovalSubjectValidator"/>). Then, in one
/// transaction: the step <c>Approved</c> or <c>Rejected</c> with who, when, the <c>changes</c> and the comment (<c>req.RequestNote</c>, apart, with its
/// commitment), <see cref="ApprovalDecidedV1"/> for the module of the subject and the entry of the audit log, last. A step without an instance is the only
/// level of its route (19h): its decision is final. A step of an instance of a frozen route (part 4i-3a) follows <see cref="ApprovalChain.AfterDecision"/>
/// over the levels of the current revision: a rejection, the approval of the last level or an approval with changes at any level (a counterproposal, which
/// closes the instance: part 4i-3b-2, <c>PA-F2-004-67</c> option (A)) is final; any other approval is not (<c>Final = false</c>) and
/// opens, in the same transaction and under the lock of the subject, the step of the next level for the approver the frozen route keeps, checked again
/// (<see cref="FrozenRouteAdvance"/>), with <see cref="ApprovalStepOpenedV1"/>. Every step, with or without an instance, is decided under the lock of its
/// subject, once admitted by its reach (a step out of it is 404 at once, without waiting), and read again under it before any check, its reach included;
/// the history of an instance and its frozen <c>require_distinct_approvers</c> are accredited before anything is written, or the decision fails closed
/// (recommendations of the authorized assistant, comments 8230320059 and 8231126871).
/// </summary>
/// <remarks>
/// <para>
/// A step out of the reach of the person, or that does not exist, is 404 (07 §2.3); one already decided or cancelled, 409 <c>RequestAlreadyResolved</c>
/// (RN-203: the first decision wins), also when two decisions race (the version of the row). An <c>If-Match</c> that is not the version in force is 412.
/// A step of an instance of a frozen route that is not of its current revision is also 409 <c>RequestAlreadyResolved</c> (RN-200, RN-205, PA-F2-004-46;
/// part 4i-2a); a step without an instance (19h) decides without comparing revisions (06 ENT-ApprovalStep, «Paso del puerto sin instancia»).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the module applies the decision when <see cref="ApprovalDecidedV1"/> arrives, a few seconds later (ADR-020: "eventualmente
/// consistente"), so the answer has the step and not yet the new status of the subject. <c>ApprovalDecidedV1</c> carries who decided and when, which ADR-020
/// does not list, so the module records its actor.
/// </para>
/// </remarks>
internal sealed class DecideApprovalHandler(
    RequestsDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IPersonAccess people,
    IManagerReachPolicy reachPolicy,
    IEmployeeScopeFilter scopeFilter,
    IEnumerable<IApprovalSubjectValidator> validators,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<DecideApprovalCommand, ApprovalDecisionView>
{
    /// <summary>The name of the comment in the body of 07.</summary>
    public const string CommentField = "comment";

    /// <summary>The name of the changes in the body of 07.</summary>
    public const string ChangesField = "changes";

    /// <summary>07 §1.3: the step was already decided or cancelled (RN-203: the first decision wins).</summary>
    public const string RequestAlreadyResolved = "RequestAlreadyResolved";

    /// <summary>07 §1.3: nobody decides about their own record (RN-201, 02 A-1).</summary>
    public const string ConflictOfInterest = "ConflictOfInterest";

    /// <summary>The action of 06 ENT-AuditEntry for an approved step.</summary>
    public const string ApprovedAction = "ApprovalApproved";

    /// <summary>The action of 06 ENT-AuditEntry for a rejected step.</summary>
    public const string RejectedAction = "ApprovalRejected";

    /// <summary>The code of the audit log for an instance a counterproposal closed before its last level (part 4i-3b-2, <c>closedBy</c>).</summary>
    public const string CounterproposalClosure = "Counterproposal";

    // 07 Instant: UTC with milliseconds and Z.
    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    public async Task<Result<ApprovalDecisionView>> Handle(DecideApprovalCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        // Admission (comment 8231126871): a step that does not exist or is out of the reach of the person is 404 at once, without waiting for the lock of
        // its subject; this is not the authorization, which is checked again under the lock.
        var step = await context.ApprovalSteps.SingleOrDefaultAsync(row => row.Id == command.StepId, cancellationToken).ConfigureAwait(false);
        if (step is null || !await ReachesAsync(command, step, cancellationToken).ConfigureAwait(false))
        {
            return NotFound();
        }

        // Part 4i-3a (recommendation of the authorized assistant, comment 8230320059): every step is decided under the lock of its subject, with or without
        // an instance, as every other writer of its steps (SUPUESTO 199), and read again under it before any check: the backfill (part 4i-2b) may have put a
        // step of 19h in an instance meanwhile, a reassignment or a change of manager may have moved it, and its decision may open the next level in this
        // transaction. Every check runs on what is read again: a step that is gone or no longer in the reach of the person is 404, with nothing written.
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A step is of one tenant: the command runs with its tenant in scope.");
        if (!await RequestsLocks.AcquireAsync(context, RequestsLocks.Subject(tenant, step.SubjectType, step.SubjectId), cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The lock of the subject was not granted.");
        }

        var entry = context.Entry(step);
        await entry.ReloadAsync(cancellationToken).ConfigureAwait(false);

        // SUPUESTO 213 (recommendation of the authorized assistant, comment 8231894039): the authority of the person is resolved again under the lock from
        // the source in force, never from the scope the endpoint resolved before the wait: their membership, their roles of today (IPersonAccess, without
        // the cache of a minute of the roles of a request) and the scope of Approval.Decide they give, with the rules of the matrix (PermissionReach, the
        // same the endpoint applies), counted with the second factor of the session. A membership that is no longer active, or no role that holds the
        // permission, is 403; a step that is gone or out of the scope of today, 404; nothing is written in any case.
        // The same answer for both causes (technical answer of the authorized assistant, comment 8232652069): 403 to a token still valid, never 401, and
        // a body that tells neither the state of the membership nor which permission is missing.
        var access = await people.ReadAsync(command.Person, cancellationToken).ConfigureAwait(false);
        if (access.Status != TenantMemberStatus.Active)
        {
            return CannotDecide();
        }

        var (current, held) = await PermissionReach.ResolveAsync(
            PermissionReach.Counting(access.Roles, command.SecondFactor),
            Permissions.ApprovalDecide,
            PermissionCondition.None,
            audience: null,
            _ => ValueTask.FromResult(access.Employee),
            reachPolicy.GetAsync,
            cancellationToken).ConfigureAwait(false);
        if (!held)
        {
            return CannotDecide();
        }

        if (entry.State == EntityState.Detached || !await ReachesAsync(command with { Scope = current }, step, cancellationToken).ConfigureAwait(false))
        {
            return NotFound();
        }

        var decider = access.Employee;
        if (decider == step.SubjectEmployeeId)
        {
            return Error.Forbidden(ConflictOfInterest, "Nadie decide sobre su propio registro: otra persona debe resolver esta solicitud.");
        }

        if (step.Status != RequestsVocabulary.Pending)
        {
            return AlreadyResolved();
        }

        // PA-F2-004-46 (part 4i-2a): a step of an instance decides only while it belongs to the current revision of its route; a screen read before a
        // resolution again of RN-205 never authorizes the former approver. The same answer as a superseded step, without saying which revision is current.
        var route = step.FlowInstanceId is { } flow ? await RouteRevisions.CurrentRowAsync(context, flow, cancellationToken).ConfigureAwait(false) : null;
        if (step.FlowInstanceId is not null && !RouteRevisions.IsCurrent(step.RouteRevision, route?.Revision))
        {
            return AlreadyResolved();
        }

        // Part 4i-3a: RN-201 (3) with require_distinct_approvers frozen in the revision 0 of the instance (SUPUESTO 209 and 216), never the policy of the day,
        // and whoever decided an earlier level, as the accredited history of the instance says (SUPUESTO 215): they do not decide this one, whatever part
        // they play (HR of the scope too). A history that cannot be accredited fails closed before anything is written.
        var me = new Party(command.Person, decider);
        var levelCount = route is null ? 1 : FrozenRouteAdvance.LevelCount(route.RouteJson);
        IReadOnlyList<Party> earlier = route is null ? [] : await EarlierDecidersAsync(step, levelCount, cancellationToken).ConfigureAwait(false);
        var distinct = route is not null && await RequireDistinctApproversAsync(route.FlowInstanceId, cancellationToken).ConfigureAwait(false);
        if (distinct && earlier.Any(person => person.IsSameAs(me)))
        {
            return Error.Forbidden(ConflictOfInterest, "Ya decidiste un nivel anterior de esta solicitud: otra persona debe resolver este.");
        }

        // RN-204 (part 4i-3a): what the decision does to the chain of the frozen route; a step without an instance is its only level (19h). Part 4i-3b-2
        // (PA-F2-004-67, option (A) of the owner; SUPUESTO 225, which replaces 212): an approval with changes is final at any level and closes the instance,
        // so its changes reach the module of the subject with ApprovalDecidedV1.Final; the later levels never open and no step of it is left pending.
        var withChanges = command.Changes is { ValueKind: JsonValueKind.Object };
        var outcome = route is null
            ? new ChainOutcome(command.Decision, null)
            : ApprovalChain.AfterDecision(step.Level, levelCount, command.Decision, withChanges);

        if (command.IfMatch is not null && !Matches(command.IfMatch, step.RowVersion))
        {
            return Error.PreconditionFailed(
                ErrorCodes.ConcurrencyConflict, "El paso cambió desde que lo consultaste: vuelve a leer la bandeja y decide sobre la versión nueva.");
        }

        var type = Enum.Parse<ApprovalSubjectType>(step.SubjectType);
        var validator = validators.SingleOrDefault(candidate => candidate.SubjectType == type)
            ?? throw new InvalidOperationException($"No module validates the decisions about subjects of type {type}.");
        var changes = withChanges ? command.Changes : null;
        var verdict = await validator.ValidateAsync(new ApprovalSubjectDecision(step.SubjectId, command.Decision, changes), cancellationToken).ConfigureAwait(false);
        if (verdict.Refusal is { } refusal)
        {
            return refusal;
        }

        // What is kept and published is the canonical form the module validated, never the body as it was sent (ADR-020: the typed changes).
        if ((changes is null) != (verdict.Changes is null))
        {
            throw new InvalidOperationException($"The validator of {type} must return the canonical changes exactly when the decision has changes.");
        }

        var decidedAt = clock.GetCurrentInstant();
        var decidedAtUtc = decidedAt.ToDateTimeUtc();
        var from = step.Status;
        step.Status = command.Decision == ApprovalDecision.Approved ? RequestsVocabulary.Approved : RequestsVocabulary.Rejected;
        step.DecidedByUserId = command.Person;
        step.DecidedAtUtc = decidedAtUtc;
        step.DecisionPayloadJson = verdict.Changes;
        step.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        step.UpdatedByUserId = command.Person;
        if (!string.IsNullOrEmpty(command.Comment))
        {
            var note = RequestNotes.New(step.SubjectEmployeeId, step.Id, command.Comment, command.Person, decidedAtUtc, timeProvider);
            context.RequestNotes.Add(note);
            step.NoteId = note.Id;
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another decision, or a cancellation, landed between the read and the save (RN-203: the first one wins).
            return AlreadyResolved();
        }

        // RN-204 (part 4i-3a): an approval that is not of the last level opens the next one in this transaction, with the same instance and revision.
        var opened = outcome.NextLevel is { } next
            ? await OpenNextAsync(step, route!.RouteJson, next, [.. earlier, me], distinct, decidedAt, cancellationToken).ConfigureAwait(false)
            : null;

        outbox.Add(new ApprovalDecidedV1(
            step.Id, type, step.SubjectId, command.Decision, outcome.Final, step.DecisionPayloadJson, command.Person, decider, decidedAt));
        if (opened is not null)
        {
            outbox.Add(new ApprovalStepOpenedV1(opened.Id, type, opened.SubjectId, opened.AssigneeUserId, opened.Level));
        }

        // IAuditTrail: last. The comment stays in its note, never in the audit log (free text); the changes are ids, codes and times of the subject.
        var scope = new JsonObject
        {
            ["subjectType"] = step.SubjectType,
            ["subjectId"] = step.SubjectId.ToString("D"),
            ["employeeId"] = step.SubjectEmployeeId.Value.ToString("D"),
            ["withChanges"] = changes is not null,
        };
        if (opened is not null)
        {
            // Part 4i-3a: the step of the next level this decision opened, only an id.
            scope["nextStepId"] = opened.Id.ToString("D");
        }

        if (outcome.ClosedByCounterproposal)
        {
            // Part 4i-3b-2 (SUPUESTO 226): a counterproposal closed the instance before its last level, only a code and the levels of the route (D26).
            scope["closedBy"] = CounterproposalClosure;
            scope["levelCount"] = levelCount;
        }

        await audit.RecordAsync(
            new AuditRecord(command.Decision == ApprovalDecision.Approved ? ApprovedAction : RejectedAction, nameof(ApprovalStep), step.Id.ToString("D"))
            {
                Scope = scope,
                Changes = [AuditChange.Plain("Status", from, step.Status)],
            },
            cancellationToken).ConfigureAwait(false);

        return new ApprovalDecisionView(
            step.Id, step.SubjectType, step.SubjectId, step.Status, InstantText.Format(decidedAt), changes is not null, EntityTags.Format(step.RowVersion));
    }

    // Who decided the earlier levels of the instance of the step, from its history accredited under the lock (SUPUESTO 215: FrozenRouteAdvance.AccreditHistory,
    // which fails closed), each with their employee record of today when they have one: the user kept with the decision is the link that proves who
    // decided; the record of today only adds a conflict, so a manager named by their record is the same person as the user who decided with it.
    private async Task<IReadOnlyList<Party>> EarlierDecidersAsync(ApprovalStep step, int levelCount, CancellationToken cancellationToken)
    {
        var rows = await context.ApprovalSteps.AsNoTracking()
            .Where(row => row.FlowInstanceId == step.FlowInstanceId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var users = FrozenRouteAdvance.AccreditHistory(Accredited(step), [.. rows.Select(Accredited)], levelCount);
        List<Party> deciders = [];
        foreach (var user in users.Distinct())
        {
            deciders.Add(new Party(user, await members.GetEmployeeAsync(user, cancellationToken).ConfigureAwait(false)));
        }

        return deciders;
    }

    // A step as its history is accredited; a status this version does not know fails closed.
    private static InstanceStep Accredited(ApprovalStep row) => new(
        row.Id,
        row.SubjectModule,
        row.SubjectType,
        row.SubjectId,
        row.SubjectEmployeeId,
        row.RequesterUserId,
        row.Level,
        Enum.TryParse<InstanceStepStatus>(row.Status, ignoreCase: false, out var status) && Enum.IsDefined(status) && !int.TryParse(row.Status, out _)
            ? status
            : throw new InvalidOperationException("A step of an instance has a status this version knows."),
        row.DecidedByUserId,
        row.DecidedAtUtc);

    // SUPUESTO 216 (comment 8230320059): require_distinct_approvers of the instance, read from its revision 0 and checked against every later revision
    // (FrozenRouteJson.RequireDistinctApprovers); any other shape fails closed.
    private async Task<bool> RequireDistinctApproversAsync(Guid flow, CancellationToken cancellationToken)
    {
        var revisions = await context.ApprovalRouteSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.FlowInstanceId == flow)
            .OrderBy(static snapshot => snapshot.Revision)
            .Select(static snapshot => new { snapshot.Revision, snapshot.Cause, snapshot.RouteJson })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (revisions is not [{ Revision: 0 } root, ..]
            || root.Cause is not (RequestsVocabulary.SnapshotOpened or RequestsVocabulary.SnapshotBackfilled))
        {
            throw new InvalidOperationException("An instance has its revision 0, Opened or Backfilled.");
        }

        try
        {
            return FrozenRouteJson.RequireDistinctApprovers(
                root.RouteJson, root.Cause == RequestsVocabulary.SnapshotBackfilled, [.. revisions.Skip(1).Select(static revision => revision.RouteJson)]);
        }
        catch (Exception exception) when (exception is ArgumentException or JsonException)
        {
            throw new InvalidOperationException("The frozen require_distinct_approvers of the instance cannot be accredited.", exception);
        }
    }

    /// <summary>
    /// Opens the step of <paramref name="level"/> of the instance of <paramref name="decided"/> (RN-204; part 4i-3a, <c>SUPUESTO</c> 210): its approver is
    /// the one the current revision of the frozen route keeps, checked again (<see cref="FrozenRouteAdvance"/>), with the same instance, revision, subject,
    /// worker, requester and card; it escalates as the steps of 19h (<see cref="ApprovalRoute.DecisionWindow"/> from now) until part 4j reads the frozen
    /// rule, so it never has a null <c>DueAtUtc</c>. The decided step is already saved: the filtered unique index keeps one pending step per subject.
    /// </summary>
    private async Task<ApprovalStep> OpenNextAsync(
        ApprovalStep decided, string routeJson, byte level, IReadOnlyList<Party> deciders, bool distinct, Instant now, CancellationToken cancellationToken)
    {
        var frozen = FrozenRouteAdvance.FrozenApprover(routeJson, level);
        var active = frozen.Approver?.User is not { } user
            || await members.GetStatusAsync(user, cancellationToken).ConfigureAwait(false) == TenantMemberStatus.Active;
        var conflicts = new ConflictSet(decided.SubjectEmployeeId, new Party(decided.RequesterUserId, null));
        var assignment = FrozenRouteAdvance.Revalidate(frozen, conflicts, deciders, distinct, active);
        var opened = new ApprovalStep
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            SubjectModule = decided.SubjectModule,
            SubjectType = decided.SubjectType,
            SubjectId = decided.SubjectId,
            SubjectEmployeeId = decided.SubjectEmployeeId,
            RequesterUserId = decided.RequesterUserId,
            Level = level,
            AssigneeKind = assignment.Kind.ToString(),
            AssigneeEmployeeId = assignment.Kind == ApproverKind.HrOfScope ? null : assignment.Approver?.Employee,
            AssigneeUserId = assignment.Kind == ApproverKind.SpecificUser ? assignment.Approver?.User : null,
            Status = RequestsVocabulary.Pending,
            DueAtUtc = (now + ApprovalRoute.DecisionWindow).ToDateTimeUtc(),
            SummaryJson = decided.SummaryJson,
            FlowInstanceId = decided.FlowInstanceId,
            RouteRevision = decided.RouteRevision,
        };
        context.ApprovalSteps.Add(opened);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return opened;
    }

    // A membership that is no longer active and a permission that is no longer held answer alike (SUPUESTO 213).
    private static Error CannotDecide() => Error.Forbidden(ErrorCodes.Forbidden, "No puedes decidir esta aprobación.");

    // RFC 9110 §13.1.1: If-Match uses the strong comparison, and only a tag of ours names a version (EntityTags.Parse).
    private static bool Matches(string ifMatch, byte[] version) =>
        EntityTags.Parse(ifMatch) is { } expected && expected.AsSpan().SequenceEqual(version);

    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay un paso de aprobación con ese id a tu alcance.");

    private static Error AlreadyResolved() =>
        Error.Conflict(RequestAlreadyResolved, "Esta solicitud ya se resolvió o ya no espera una decisión.");

    // The direct manager decides the steps assigned to them (T); a specific user, the steps reassigned to them (part 4d-2), whatever their scope; HR
    // decides any step whose worker its units reach (O), or the whole tenant (A), as A-4 says.
    private async ValueTask<bool> ReachesAsync(DecideApprovalCommand command, ApprovalStep step, CancellationToken cancellationToken)
    {
        if (step.AssigneeKind == RequestsVocabulary.SpecificUser && step.AssigneeUserId == command.Person)
        {
            return true;
        }

        var scope = command.Scope;
        var managerKinds = new[] { RequestsVocabulary.DirectManager, RequestsVocabulary.ManagerOfManager };
        if (scope.IncludesTeam && scope.Employee is { } manager && managerKinds.Contains(step.AssigneeKind) && step.AssigneeEmployeeId == manager)
        {
            return true;
        }

        var hr = ApprovalInboxHandler.HrScope(scope);
        return !hr.IsNothing && await scopeFilter.ContainsAsync(hr, step.SubjectEmployeeId, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// What the notes of a decision share (06 ENT-RequestNote, as 06 ENT-PunchNote): a new note with its salt and its commitment
/// <c>HMAC-SHA256(key = salt, msg = UTF-8(text))</c> (05 §5.3, ADR-004), over the text exactly as written.
/// </summary>
internal static class RequestNotes
{
    /// <summary>The length of the salt of a commitment (06: b32).</summary>
    public const int SaltLength = 32;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>A new comment of a decision about <paramref name="step"/>: the text as written, a random salt and its <see cref="Commitment"/>.</summary>
    /// <exception cref="ArgumentException">The text is not well-formed UTF-16 (a lone surrogate).</exception>
    public static RequestNote New(EmployeeId employee, Guid step, string text, UserId author, DateTime createdAtUtc, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        return new RequestNote
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            EmployeeId = employee,
            Kind = RequestsVocabulary.DecisionComment,
            SubjectId = step,
            Text = text,
            Salt = salt,
            Commitment = Commitment(salt, text),
            AuthorUserId = author,
            CreatedAtUtc = createdAtUtc,
        };
    }

    /// <summary><c>HMAC-SHA256(key = salt, msg = UTF-8(text))</c>, over the text exactly as kept.</summary>
    /// <exception cref="ArgumentException">The text is not well-formed UTF-16 (a lone surrogate).</exception>
    public static byte[] Commitment(byte[] salt, string text)
    {
        ArgumentNullException.ThrowIfNull(salt);
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            return HMACSHA256.HashData(salt, StrictUtf8.GetBytes(text));
        }
        catch (EncoderFallbackException exception)
        {
            throw new ArgumentException("A note is well-formed UTF-16.", nameof(text), exception);
        }
    }

    /// <summary>Whether the text has a UTF-8 form (no lone surrogate).</summary>
    public static bool IsWellFormed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            _ = StrictUtf8.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}
