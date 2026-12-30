using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// The evidence of a resolution again of RN-205 in a revision <c>ManagerChanged</c> (06 ENT-ApprovalRouteSnapshot <c>CauseMessageId</c> and
/// <c>CauseEffectiveDate</c>; BLK-F2-004 part 4i-2a).
/// </summary>
/// <param name="MessageId">The <c>MessageId</c> of the <c>ManagerChangedV1</c>, or the id of the step a reassignment supersedes (<c>SUPUESTO</c> 197).</param>
/// <param name="EffectiveDate">The effective date of the change, or the date of the reassignment in the zone of the tenant.</param>
internal sealed record RouteRevisionCause(Guid MessageId, LocalDate EffectiveDate);

/// <summary>
/// The revisions of the frozen route of an instance of a flow of the port (06 ENT-ApprovalRouteSnapshot, «Resolución otra vez por RN-205»; RN-200, RN-205;
/// resolution of the owner on <c>PA-F2-004-46</c>; BLK-F2-004 part 4i-2a): the current one is the greatest committed, each resolution again appends the
/// next one in the transaction that replaces the pending step, and only a step of the current one decides.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 199 of the note: the update of an instance is serialized by the lock of its subject (<see cref="RequestsLocks"/>), which every writer of
/// its steps takes, since an instance belongs to one subject in all its revisions (<c>FK_ApprovalRouteSnapshot_Opening</c>). Since part 4i-3a the decision of
/// every step takes it too, with or without an instance (the backfill may put a step of 19h in one meanwhile), and reads the step again under it before
/// any check, since it may open the next level (comment 8230320059).
/// </remarks>
internal static class RouteRevisions
{
    /// <summary>Whether <paramref name="cause"/> already made a revision of <paramref name="flow"/> (the filtered unique index of <c>CauseMessageId</c>).</summary>
    public static Task<bool> SeenAsync(RequestsDbContext context, Guid flow, Guid cause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.ApprovalRouteSnapshots.AnyAsync(snapshot => snapshot.FlowInstanceId == flow && snapshot.CauseMessageId == cause, cancellationToken);
    }

    /// <summary>
    /// Whether a <c>ManagerChangedV1</c> already made a revision of <paramref name="flow"/>: a repetition (<c>SUPUESTO</c> 201). The id of a step of the
    /// tenant is never a <c>MessageId</c> (<c>SUPUESTO</c> 197: a reassignment uses the id of the step it supersedes), so a message whose id is the id of a
    /// step has an origin that cannot be told apart and fails closed, on its first delivery as on a repetition: it neither writes a revision nor counts as
    /// a repetition (recommendations of the authorized assistant, comments 8211473331 and 8212077361). A step of another tenant is never read.
    /// </summary>
    /// <exception cref="InvalidOperationException">The id of the message is the id of a step of the tenant: the origins of the evidence collide.</exception>
    public static async Task<bool> RepeatedAsync(RequestsDbContext context, Guid flow, Guid message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (await context.ApprovalSteps.AnyAsync(step => step.Id == message, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The id of a message is the id of a step: the origin of the evidence cannot be told apart.");
        }

        return await SeenAsync(context, flow, message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The current revision of <paramref name="flow"/> (the greatest committed), or null when the instance has none.</summary>
    public static Task<int?> CurrentAsync(RequestsDbContext context, Guid flow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.ApprovalRouteSnapshots.Where(snapshot => snapshot.FlowInstanceId == flow).MaxAsync(static snapshot => (int?)snapshot.Revision, cancellationToken);
    }

    /// <summary>
    /// The row of the current revision of <paramref name="flow"/>, or null when the instance has none. A row without a version of the route belongs to an
    /// instance whose revision 0 is <c>Backfilled</c> (06 ENT-ApprovalRouteSnapshot: "4i valida que una fila con nulos pertenece a una instancia
    /// <c>Backfilled</c>"; part 4i-2b): anything else fails closed, so no revision ever copies a missing version into an instance opened with a route.
    /// </summary>
    /// <exception cref="InvalidOperationException">A row without a version of the route in an instance that was not backfilled.</exception>
    public static async Task<ApprovalRouteSnapshotRecord?> CurrentRowAsync(RequestsDbContext context, Guid flow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var current = await context.ApprovalRouteSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.FlowInstanceId == flow)
            .OrderByDescending(static snapshot => snapshot.Revision)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (current is { ApprovalRouteId: null }
            && !await context.ApprovalRouteSnapshots.AnyAsync(
                snapshot => snapshot.FlowInstanceId == flow && snapshot.Revision == 0 && snapshot.Cause == RequestsVocabulary.SnapshotBackfilled, cancellationToken)
                .ConfigureAwait(false))
        {
            throw new InvalidOperationException("A frozen route without its version belongs to a backfilled instance.");
        }

        return current;
    }

    /// <summary>
    /// Whether a step of an instance belongs to its current revision (PA-F2-004-46: "el paso decide solo si su <c>RouteRevision</c> es la mayor confirmada
    /// de su <c>FlowInstanceId</c>"). An instance without any revision fails closed. Pure.
    /// </summary>
    /// <param name="stepRevision">The <c>RouteRevision</c> of the step.</param>
    /// <param name="current">The current revision of its instance (<see cref="CurrentAsync"/>).</param>
    public static bool IsCurrent(int? stepRevision, int? current) => stepRevision is { } revision && current is { } greatest && revision == greatest;

    /// <summary>
    /// Appends to the instance of <paramref name="step"/> its next revision, <c>ManagerChanged</c> with <paramref name="cause"/>, whose route is the current
    /// one with the level of the step resolved again to <paramref name="next"/> (<see cref="FrozenRouteJson.Reassign"/>), and returns its number. The row is
    /// added to the context and saved with the step that refers to it. The caller holds the lock of the subject and read <paramref name="step"/> under it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The instance has no revision, the step is not of the current one, or the cause already made a revision (it fails closed).</exception>
    public static async Task<int> AppendAsync(
        RequestsDbContext context, ApprovalStep step, Assignment next, RouteRevisionCause cause, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(cause);
        var flow = step.FlowInstanceId ?? throw new ArgumentException("Only a step of an instance has revisions.", nameof(step));
        var current = await CurrentRowAsync(context, flow, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("A step of an instance names a frozen route of it.");
        if (current.Revision != step.RouteRevision)
        {
            // Never written: the revision that came after it superseded it in its transaction.
            throw new InvalidOperationException("Only a pending step of the current revision of its instance is replaced.");
        }

        // The cause never made a revision of the instance before (the filtered unique index would refuse it at the save): a reassignment whose step id
        // already names one, or any other incoherence of origins, fails closed here without writing (comment 8211473331).
        if (await SeenAsync(context, flow, cause.MessageId, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The cause of the revision already made a revision of the instance.");
        }

        var revision = current.Revision + 1;
        context.ApprovalRouteSnapshots.Add(new ApprovalRouteSnapshotRecord
        {
            Id = Guid.CreateVersion7(now),
            SubjectModule = step.SubjectModule,
            SubjectType = step.SubjectType,
            SubjectId = step.SubjectId,
            FlowInstanceId = flow,
            SubjectKind = current.SubjectKind,
            ApprovalRouteId = current.ApprovalRouteId,
            RouteVersion = current.RouteVersion,
            Revision = revision,
            Cause = RequestsVocabulary.SnapshotManagerChanged,
            CauseMessageId = cause.MessageId,
            CauseEffectiveDate = cause.EffectiveDate.ToDateOnly(),
            RouteJson = FrozenRouteJson.Reassign(current.RouteJson, step.Level, next),
            RecordedAtUtc = now.UtcDateTime,
            ActorKind = RequestsVocabulary.SystemActor,
        });
        return revision;
    }
}
