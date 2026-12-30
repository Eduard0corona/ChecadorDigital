using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>What a run of <see cref="ApprovalRouteBackfill"/> wrote.</summary>
/// <param name="Backfilled">Instances opened with their revision 0 <c>Backfilled</c>.</param>
/// <param name="Reconstructed">Revisions <c>BackfilledReassignment</c> appended to an instance.</param>
internal sealed record ApprovalRouteBackfillResult(int Backfilled, int Reconstructed)
{
    /// <summary>Nothing written.</summary>
    public static ApprovalRouteBackfillResult None { get; } = new(0, 0);

    /// <summary>The sum of both.</summary>
    public static ApprovalRouteBackfillResult operator +(ApprovalRouteBackfillResult left, ApprovalRouteBackfillResult right) =>
        new(left.Backfilled + right.Backfilled, left.Reconstructed + right.Reconstructed);

    /// <summary>The sum of both (CA2225).</summary>
    public static ApprovalRouteBackfillResult Add(ApprovalRouteBackfillResult left, ApprovalRouteBackfillResult right) => left + right;
}

/// <summary>
/// The backfill of the frozen routes of the flows of the port that 19h opened or reassigned (06 ENT-ApprovalStep, «Flujos en curso al desplegar 4i»,
/// «Versiones mezcladas», «Reasignaciones de 19h» and «La ruta congelada se conserva»; 06 ENT-ApprovalRouteSnapshot <c>Backfilled</c> and
/// <c>BackfilledReassignment</c>; RN-200, RN-205; BLK-F2-004 part 4i-2b). Idempotent: it only takes pending steps without an instance, and each one leaves
/// with its instance and revision, so a second run writes nothing.
/// </summary>
/// <remarks>
/// <para>
/// For each pending step of the port without <c>FlowInstanceId</c>, under the lock of its subject (<see cref="RequestsLocks"/>) and in one transaction per
/// subject: a subject without a row in <c>req.ApprovalRouteSnapshot</c> gets a new instance whose revision 0 is <c>Backfilled</c> (no version of the route;
/// <see cref="FrozenRouteJson.Backfilled"/>), and its pending steps take the instance and the revision 0; a subject that already has its instance gets the
/// next revision <c>BackfilledReassignment</c> (cause and date null, never an invented message; <see cref="FrozenRouteJson.Reconstruct"/>) with the same
/// version of the route, and the step takes it. Steps already decided are never touched, so a flow without a pending step gets nothing.
/// </para>
/// <para>
/// Each tenant runs in its own scope (<see cref="TenantScope"/>, 05 §4.3), as <c>MissingPunchOccurrenceBackfill</c> does: row-level security exempts no
/// principal. It is never run on its own: <c>Jornada.DbMigrator</c> runs it only when <c>Approvals:BackfillRoutes</c> is true (off by default), and the
/// operator repeats it once no instance of 19h runs (<c>SUPUESTO</c> 202 of the note). Anything that does not fit (a subject with two instances, a frozen
/// route without the level of the step) fails closed: the run stops with an exception without ids, and what it committed before stays, ready for the next
/// run (<c>SUPUESTO</c> 204 and 206).
/// </para>
/// </remarks>
internal static class ApprovalRouteBackfill
{
    /// <summary>Backfills the tenants of <paramref name="tenants"/>, one after the other.</summary>
    public static async Task<ApprovalRouteBackfillResult> RunAsync(
        string connectionString, IEnumerable<TenantId> tenants, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(tenants);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // The persistence of the hosts (05 §3.5): the session of each connection carries the tenant of the scope, and the filter of the context too.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>($"ConnectionStrings:{SqlConnectionStringSource.ConnectionStringName}", connectionString)])
            .Build();
        var services = new ServiceCollection();
        services.AddJornadaPersistence(configuration);
        services.AddTenantDbContext<RequestsDbContext>(RequestsModule.Schema);
        await using var provider = services.BuildServiceProvider();

        var total = ApprovalRouteBackfillResult.None;
        foreach (var tenant in tenants)
        {
            using var tenantScope = TenantScope.Begin(tenant);
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            total += await OfTenantAsync(context, tenant, timeProvider, cancellationToken).ConfigureAwait(false);
        }

        return total;
    }

    /// <summary>Backfills the subjects of the tenant of <paramref name="context"/>, each in its own transaction.</summary>
    internal static async Task<ApprovalRouteBackfillResult> OfTenantAsync(
        RequestsDbContext context, TenantId tenant, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(timeProvider);
        // 06: the steps of a req.Request (SubjectModule = Requests) never get an instance (their route is Request.RouteSnapshotJson); the frontier is
        // explicit here, even while CK_ApprovalStep_SubjectModule does not admit that module yet (recommendation 8218383289).
        var subjects = await context.ApprovalSteps.AsNoTracking()
            .Where(static step => step.Status == RequestsVocabulary.Pending && step.FlowInstanceId == null && step.SubjectModule != RequestModule)
            .OrderBy(static step => step.Id)
            .Select(static step => new { step.SubjectType, step.SubjectId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var total = ApprovalRouteBackfillResult.None;
        foreach (var subject in subjects.Distinct())
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (!await RequestsLocks.AcquireAsync(context, RequestsLocks.Subject(tenant, subject.SubjectType, subject.SubjectId), cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The lock of a subject was not granted; the backfill stops and is run again.");
            }

            total += await SubjectAsync(context, subject.SubjectType, subject.SubjectId, timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            context.ChangeTracker.Clear();
        }

        return total;
    }

    // Under the lock: the pending steps without an instance are read again (a decision or another run may have come first).
    private static async Task<ApprovalRouteBackfillResult> SubjectAsync(
        RequestsDbContext context, string subjectType, Guid subjectId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pending = await context.ApprovalSteps
            .Where(step => step.SubjectType == subjectType && step.SubjectId == subjectId && step.Status == RequestsVocabulary.Pending && step.FlowInstanceId == null
                && step.SubjectModule != RequestModule)
            .OrderBy(static step => step.Level)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (pending.Count == 0)
        {
            return ApprovalRouteBackfillResult.None;
        }

        // Before writing anything, in both branches (recommendation 8218383289): one module, one known kind of the port and one worker for the pending
        // steps of the subject; incoherent data fails closed and the run stops without choosing.
        // One pending step per subject (UQ_ApprovalStep_PendingPerSubject; a flow of 19h has one level), checked here and not only assumed
        // (recommendation 8219111722): two pending steps stop the run in both branches.
        if (pending is not [var first])
        {
            throw new InvalidOperationException("A subject of the port has more than one pending step: the backfill does not choose one.");
        }

        _ = KindOf(first.SubjectModule, first.SubjectType);

        var flows = await context.ApprovalRouteSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.SubjectType == subjectType && snapshot.SubjectId == subjectId)
            .Select(static snapshot => snapshot.FlowInstanceId)
            .Distinct()
            .Take(2)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        switch (flows)
        {
            case []:
                Opening(context, pending, now);
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return new(1, 0);
            case [var flow] when pending is [var step]:
                await ReconstructAsync(context, step, flow, now, cancellationToken).ConfigureAwait(false);
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return new(0, 1);
            default:
                // A subject opens one instance (OpenApprovalConsumer is idempotent by subject) and keeps one pending step (UQ_ApprovalStep_PendingPerSubject).
                throw new InvalidOperationException("A subject of the port has more than one instance or pending step: the backfill does not choose one.");
        }
    }

    // 06 «Flujos en curso al desplegar 4i»: a new instance, revision 0 Backfilled without a version of the route, built from the pending steps alone.
    private static void Opening(RequestsDbContext context, List<ApprovalStep> pending, DateTimeOffset now)
    {
        var first = pending[0];
        var flow = Guid.CreateVersion7(now);
        context.ApprovalRouteSnapshots.Add(new ApprovalRouteSnapshotRecord
        {
            Id = Guid.CreateVersion7(now),
            SubjectModule = first.SubjectModule,
            SubjectType = first.SubjectType,
            SubjectId = first.SubjectId,
            FlowInstanceId = flow,
            SubjectKind = KindOf(first.SubjectModule, first.SubjectType).ToString(),
            Revision = 0,
            Cause = RequestsVocabulary.SnapshotBackfilled,
            RouteJson = FrozenRouteJson.Backfilled([.. pending.Select(static step => (step.Level, PendingStepRoutes.Undelegated(step)))]),
            RecordedAtUtc = now.UtcDateTime,
            ActorKind = RequestsVocabulary.SystemActor,
        });
        foreach (var step in pending)
        {
            step.FlowInstanceId = flow;
            step.RouteRevision = 0;
        }
    }

    // 06 «Reasignaciones de 19h»: the next revision of the instance of the subject, the route before copied whole with only the approver of the level changed.
    private static async Task ReconstructAsync(RequestsDbContext context, ApprovalStep step, Guid flow, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var current = await RouteRevisions.CurrentRowAsync(context, flow, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("An instance has its revision 0.");
        if (!string.Equals(current.SubjectModule, step.SubjectModule, StringComparison.Ordinal)
            || !string.Equals(current.SubjectType, step.SubjectType, StringComparison.Ordinal)
            || current.SubjectId != step.SubjectId)
        {
            throw new InvalidOperationException("The instance and the step name the same subject.");
        }

        // The continuity of the holder (06, D56; RequestsAccess.Coherent): the snapshot keeps no worker, so the steps that already hang from the instance
        // (at least the one 19h superseded) must be of the same subject and the same worker as the pending step; otherwise no lineage is invented and the
        // run stops without attributing a revision (recommendation 8219111722). Only this tenant is read (its filter and RLS).
        var holders = await context.ApprovalSteps.AsNoTracking()
            .Where(row => row.FlowInstanceId == flow)
            .Select(static row => new { row.SubjectModule, row.SubjectType, row.SubjectId, row.SubjectEmployeeId })
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (holders is not [var holder]
            || !string.Equals(holder.SubjectModule, step.SubjectModule, StringComparison.Ordinal)
            || !string.Equals(holder.SubjectType, step.SubjectType, StringComparison.Ordinal)
            || holder.SubjectId != step.SubjectId
            || holder.SubjectEmployeeId != step.SubjectEmployeeId)
        {
            throw new InvalidOperationException("The steps of the instance and the pending step do not name one holder.");
        }

        var revision = current.Revision + 1;
        context.ApprovalRouteSnapshots.Add(new ApprovalRouteSnapshotRecord
        {
            Id = Guid.CreateVersion7(now),
            SubjectModule = current.SubjectModule,
            SubjectType = current.SubjectType,
            SubjectId = current.SubjectId,
            FlowInstanceId = flow,
            SubjectKind = current.SubjectKind,
            ApprovalRouteId = current.ApprovalRouteId,
            RouteVersion = current.RouteVersion,
            Revision = revision,
            Cause = RequestsVocabulary.SnapshotBackfilledReassignment,
            RouteJson = FrozenRouteJson.Reconstruct(current.RouteJson, step.Level, PendingStepRoutes.Undelegated(step)),
            RecordedAtUtc = now.UtcDateTime,
            ActorKind = RequestsVocabulary.SystemActor,
        });
        step.FlowInstanceId = flow;
        step.RouteRevision = revision;
    }

    // The module of the steps of a req.Request, which 06 leaves out of the backfill.
    private const string RequestModule = "Requests";

    // The kind of the route of a pair of module and type of the port (ADR-020: ApprovalRoute.Agrees); a pair this version does not know fails closed.
    private static RouteSubjectKind KindOf(string subjectModule, string subjectType) =>
        Enum.TryParse<ApprovalSubjectModule>(subjectModule, out var module) && module == ApprovalSubjectModule.TimeTracking
            && Enum.TryParse<ApprovalSubjectType>(subjectType, out var type) && type == ApprovalSubjectType.PunchCorrection
            ? RouteSubjectKinds.From(ApprovalSubjectKind.PunchCorrection)
            : throw new InvalidOperationException("A subject of the port this version does not know.");
}
