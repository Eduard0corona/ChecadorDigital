using Jornada.Application;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Features;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// Takes the command <c>OpenApprovalV1</c> of another module (ADR-020; BLK-F1-019 part 19h-1) and opens the first level of its route in
/// <c>req.ApprovalStep</c>: the approver of <see cref="ApprovalRoute.FirstLevel"/>, the card the module of the subject gives
/// (<see cref="IApprovalSubjectProvider"/>) and its date of escalation. The step commits with the delivery.
/// </summary>
/// <remarks>
/// <para>
/// Idempotent by subject: a subject that already has a step opens nothing, so a delivery that is repeated opens the step once (ADR-020: idempotent by
/// subject type, subject and round; a counterproposal of the worker is a new correction and so a new subject, part 19h-4). The filtered unique index of
/// one pending step per subject keeps two concurrent deliveries from opening two: the second one fails, is retried and finds the first.
/// </para>
/// <para>
/// The delivery takes the lock of its subject (<see cref="RequestsLocks"/>) before it reads the card, as <see cref="CancelApprovalConsumer"/> does before
/// it looks for the step: if the cancellation goes first, the subject no longer waits for its approval and the card is null; if the opening goes first,
/// the cancellation waits for its commit and cancels its step. Without it, two workers could deliver both at once and leave a pending step of a subject
/// that no longer waits (part 19h-3a).
/// </para>
/// <para>
/// A command that could never be kept is logged and dropped instead of retried forever: a type, module or kind outside the port, a subject without the
/// date its route is decided on, or a subject that its module no longer finds. A type without its provider is a fault of the deployment, so the
/// delivery fails and is retried until it has one. The logs carry only the reason, never the subject or the worker (SEC-047).
/// </para>
/// <para>
/// With <see cref="ApprovalFlowOptions.FreezeRoutes"/> (BLK-F2-004 part 4i-1, off by default) the route is frozen first (RN-200; 06
/// ENT-ApprovalRouteSnapshot): see <see cref="FreezeAsync"/>. Off, the step is opened as 19h does and nothing else changes.
/// </para>
/// </remarks>
internal sealed partial class OpenApprovalConsumer(
    RequestsDbContext context,
    IOrganizationQueries organization,
    IEnumerable<IApprovalSubjectProvider> providers,
    TimeProvider timeProvider,
    ILogger<OpenApprovalConsumer> logger,
    IOptions<ApprovalFlowOptions> options,
    IApprovalRoutesReadiness readiness,
    ApprovalRouteCatalog catalog,
    TenantCalendar calendar,
    IApprovalsCutover cutover)
    : IIntegrationEventConsumer<OpenApprovalV1>
{
    public async Task HandleAsync(OpenApprovalV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (!ApprovalRoute.Agrees(integrationEvent))
        {
            LogDropped(logger, DropReason.OutsideThePort);
            return;
        }

        if (integrationEvent.EffectiveFrom is not { } effectiveFrom)
        {
            LogDropped(logger, DropReason.NoEffectiveDate);
            return;
        }

        var subjectType = integrationEvent.SubjectType.ToString();
        var subjectId = integrationEvent.SubjectId;

        // Before the card is read: a cancellation of the subject that commits meanwhile waits for this delivery and finds its step (RequestsLocks).
        var subject = RequestsLocks.Subject(eventContext.TenantId, subjectType, subjectId);
        if (!await RequestsLocks.AcquireAsync(context, subject, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The lock of the subject was not granted; the delivery is retried.");
        }

        if (await context.ApprovalSteps.AnyAsync(step => step.SubjectType == subjectType && step.SubjectId == subjectId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var provider = providers.FirstOrDefault(candidate => candidate.SubjectType == integrationEvent.SubjectType)
            ?? throw new InvalidOperationException($"No module provides the subjects of type {subjectType}; the delivery is retried.");
        if (await provider.GetSummaryAsync(subjectId, cancellationToken).ConfigureAwait(false) is not { } summary)
        {
            LogDropped(logger, DropReason.NoSubject);
            return;
        }

        if (options.Value.FreezeRoutes)
        {
            await FreezeAsync(integrationEvent, eventContext, effectiveFrom, summary.GetRawText(), cancellationToken).ConfigureAwait(false);
            return;
        }

        var employee = integrationEvent.SubjectEmployeeId;
        var policies = await organization.GetCorrectionPoliciesAsync(employee, effectiveFrom, cancellationToken).ConfigureAwait(false);
        var manager = string.Equals(policies?.EmployeeRequestApprover, ApprovalRoute.DirectManagerPolicy, StringComparison.Ordinal)
            ? await organization.GetDirectManagerAsync(employee, eventContext.OccurredAt, cancellationToken).ConfigureAwait(false)
            : null;
        var assignee = ApprovalRoute.FirstLevel(policies?.EmployeeRequestApprover, employee, manager);
        context.ApprovalSteps.Add(new ApprovalStep
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            SubjectModule = integrationEvent.SubjectModule.ToString(),
            SubjectType = subjectType,
            SubjectId = subjectId,
            SubjectEmployeeId = employee,
            RequesterUserId = integrationEvent.RequesterUserId,
            Level = 1,
            AssigneeKind = assignee.AssigneeKind,
            AssigneeEmployeeId = assignee.AssigneeEmployeeId,
            Status = RequestsVocabulary.Pending,
            DueAtUtc = (eventContext.OccurredAt + ApprovalRoute.DecisionWindow).ToDateTimeUtc(),
            SummaryJson = summary.GetRawText(),
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Freezes the route of the subject and opens the step of its first level, with the delivery (BLK-F2-004 part 4i-1; RN-200, RN-204; 06
    /// ENT-ApprovalRouteSnapshot; the contract of <see cref="IApprovalRoutesReadiness"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The date of the route is the date of creation of the subject in the zone of the tenant: the instant of the envelope, which the module wrote in the
    /// transaction that created the subject and every retry keeps (never the date of the delivery). A zone that is not valid fails closed (1911).
    /// <c>SUPUESTO</c> (part 4i-1): the zone is the one the tenant has when the delivery runs; nothing writes <c>plat.Tenant.DefaultTimeZone</c> after the
    /// tenant is created, so every retry reads the zone of the first attempt. Neither the envelope nor the subject keeps a zone, and keeping one would
    /// change the contract of <c>OpenApprovalV1</c>; so a way to change the zone of a tenant, or turning the switch on, needs first the date of creation
    /// kept from accredited context (a gate of the note, §20, and its open question), never a date read again with another zone.
    /// </para>
    /// <para>
    /// While the routes of the tenant are not ready that date, the outcome is "aprovisionamiento pendiente": nothing is written, the delivery fails and the
    /// dispatcher retries it with the same date and its bounded backoff, and after its attempts the message is poison, with its alert, until operations
    /// resumes it (<c>SUPUESTO</c> 191). No route is invented, no less specific route is taken, and nothing is frozen. The log says whether the routes are
    /// still to be seeded (1917, transient) or the date falls where a series of the tenant does not reach (1918, a gap that a retry never closes,
    /// <c>PA-F2-004-59</c>).
    /// </para>
    /// <para>
    /// The route is the most specific version in force that date (<see cref="ApprovalRouteCatalog.FindAsync"/>), frozen before the cutover with its
    /// mandatory levels only (<see cref="RouteFreezing.BeforeCutover"/>). After the mark of the cutover (<see cref="IApprovalsCutover"/>, part 4i-3b-1;
    /// <c>SUPUESTO</c> 218 to 220), a subject created at or after it is frozen with its optional levels too (<see cref="RouteFreezing.AfterCutover"/>), and
    /// a condition of one that the facts of the subject cannot evaluate fails closed (<c>SUPUESTO</c> 221). The reference of <c>PunchCorrection</c> is resolved with the criterion of 19h
    /// (<see cref="ApprovalRoute.FirstLevel"/>): the value of the key on the date of the subject and the direct manager at the instant of the envelope; the
    /// frozen route keeps that value and the <c>org.PolicyValue</c> it came from. A flow of more than one level before the mark, or a route without
    /// escalation (<c>NoticeOnly</c>, whose step would have a null <c>DueAtUtc</c>) on either side of it, is never opened: the delivery fails closed (the
    /// gates of 06 «Corte de 19h a 4i»).
    /// The step escalates as in 19h (<see cref="ApprovalRoute.DecisionWindow"/>) until part 4j reads the frozen rule.
    /// </para>
    /// </remarks>
    private async Task FreezeAsync(OpenApprovalV1 open, IntegrationEventContext eventContext, LocalDate effectiveFrom, string summary, CancellationToken cancellationToken)
    {
        var zone = await calendar.ZoneAsync(cancellationToken).ConfigureAwait(false);
        var createdOn = TenantCalendar.Today(eventContext.OccurredAt, zone);
        var coverage = await readiness.CoverageAsync(createdOn, cancellationToken).ConfigureAwait(false);
        if (!coverage.Ready)
        {
            var missing = coverage.Missing.Select(static kind => kind.ToString()).ToList();
            var tenantScope = RequestsVocabulary.RouteScopeTypes[(int)RouteScopeType.Tenant];
            var seeded = await context.ApprovalRoutes.AsNoTracking()
                .Where(route => route.ScopeType == tenantScope && missing.Contains(route.SubjectKind))
                .Select(static route => route.SubjectKind)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var diagnosis = Diagnose(missing, seeded);
            if (diagnosis.HasFlag(ReadinessGap.NotSeeded))
            {
                LogNotSeeded(logger);
            }

            if (diagnosis.HasFlag(ReadinessGap.NotCovered))
            {
                LogNotCovered(logger);
            }

            throw new InvalidOperationException("Aprovisionamiento pendiente: the routes of the tenant are not ready on the date of the subject; the delivery is retried.");
        }

        var employee = open.SubjectEmployeeId;
        var placements = await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The worker of the subject is not in the tenant of the message; the delivery is retried.");
        var kind = RouteSubjectKinds.From(open.SubjectKind);
        var stored = await catalog.FindAsync(kind, placements, createdOn, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No route of the kind is in force on a date the routes of the tenant are ready; the delivery is retried.");

        ApproverSpec? policyApprover = null;
        PolicyReferenceValue? reference = null;
        var referenceLevel = stored.Route.Levels.FirstOrDefault(static level => level.Assignee == LevelAssignee.PolicyReference);
        if (referenceLevel is not null)
        {
            var policies = await organization.GetCorrectionPoliciesAsync(employee, effectiveFrom, cancellationToken).ConfigureAwait(false);
            var value = policies?.EmployeeRequestApprover;
            reference = new PolicyReferenceValue(referenceLevel.Policy!, policies?.EmployeeRequestApproverValueId, value);
            policyApprover = new ApproverSpec(
                string.Equals(value, ApprovalRoute.DirectManagerPolicy, StringComparison.Ordinal) ? ApproverKind.DirectManager : ApproverKind.HrOfScope);
        }

        // The requester decides nothing of their own (RN-201 (1)); require_distinct_approvers of the worker on the date of the route (RN-201 (3), part
        // 4i-2b), which with one level has nobody to compare with yet. Part 4i-3a freezes it with its provenance in the revision 0, so every later
        // resolution of the instance reads it from there and never the policy of the day (SUPUESTO 209).
        // The mark of the cutover (part 4i-3b-1): read in this delivery, without a cache; it counts for a subject created at or after it (SUPUESTO 220).
        var afterCutover = await cutover.CompletedAtAsync(cancellationToken).ConfigureAwait(false) is { } mark && eventContext.OccurredAt >= mark;

        // Before the mark the chart is the one of a single level, exactly as before. After it, every level of the route resolves over the same chart, so it
        // is the whole chain above the worker at the instant of the envelope (SUPUESTO 224; MAJOR 5107336722 of the review of #599).
        var conflicts = new ConflictSet(employee, new Party(open.RequesterUserId, null));
        var chart = afterCutover ? await FullChartAsync(employee, eventContext.OccurredAt, cancellationToken).ConfigureAwait(false)
            : policyApprover?.Kind == ApproverKind.HrOfScope ? new OrgChart(new Dictionary<EmployeeId, EmployeeId>())
            : await ChartAsync(employee, conflicts, eventContext.OccurredAt, cancellationToken).ConfigureAwait(false);
        var distinct = ApprovalRoute.DistinctApprovers(
            await organization.GetApprovalPoliciesAsync(employee, createdOn, cancellationToken).ConfigureAwait(false));
        var routeContext = new RouteContext(conflicts, chart, distinct.Value);
        var frozen = afterCutover
            ? RouteFreezing.AfterCutover(stored.Route, policyApprover, RouteFreezing.NoFacts, routeContext)
            : RouteFreezing.BeforeCutover(stored.Route, policyApprover, routeContext);
        if ((!afterCutover && frozen.Levels.Count != 1) || frozen.Escalation.Mode != EscalationMode.Escalation)
        {
            throw new InvalidOperationException("Before the cutover a flow opens with one level, and on either side with a rule of escalation (06); the delivery is retried.");
        }

        var now = timeProvider.GetUtcNow();
        var flow = Guid.CreateVersion7(now);
        context.ApprovalRouteSnapshots.Add(new ApprovalRouteSnapshotRecord
        {
            Id = Guid.CreateVersion7(now),
            SubjectModule = open.SubjectModule.ToString(),
            SubjectType = open.SubjectType.ToString(),
            SubjectId = open.SubjectId,
            FlowInstanceId = flow,
            SubjectKind = kind.ToString(),
            ApprovalRouteId = stored.Id,
            RouteVersion = stored.Version,
            Revision = 0,
            Cause = RequestsVocabulary.SnapshotOpened,
            RouteJson = FrozenRouteJson.Write(frozen, referenceLevel?.Level, reference, optionalLevelsDeferred: !afterCutover, distinct),
            RecordedAtUtc = now.UtcDateTime,
            ActorKind = RequestsVocabulary.SystemActor,
        });

        var first = frozen.Levels[0].Assignment;
        context.ApprovalSteps.Add(new ApprovalStep
        {
            Id = Guid.CreateVersion7(now),
            SubjectModule = open.SubjectModule.ToString(),
            SubjectType = open.SubjectType.ToString(),
            SubjectId = open.SubjectId,
            SubjectEmployeeId = employee,
            RequesterUserId = open.RequesterUserId,
            Level = 1,
            AssigneeKind = first.Kind.ToString(),
            AssigneeEmployeeId = first.Kind == ApproverKind.HrOfScope ? null : first.Approver?.Employee,
            AssigneeUserId = first.Kind == ApproverKind.SpecificUser ? first.Approver?.User : null,
            Status = RequestsVocabulary.Pending,
            DueAtUtc = (eventContext.OccurredAt + ApprovalRoute.DecisionWindow).ToDateTimeUtc(),
            SummaryJson = summary,
            FlowInstanceId = flow,
            RouteRevision = 0,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Why the routes of the tenant are not ready on a date, per kind that is missing (recommendation of the authorized assistant, comment 8205878449): a
    /// kind without any version of the tenant is still to be seeded (<see cref="ReadinessGap.NotSeeded"/>, 1917), and a kind with versions that do not reach
    /// the date is a gap a retry never closes (<see cref="ReadinessGap.NotCovered"/>, 1918). Both when both happen, so one never hides the other.
    /// </summary>
    /// <param name="missing">The kinds without a version of the tenant in force on the date.</param>
    /// <param name="seeded">The kinds of <paramref name="missing"/> that have some version of the tenant.</param>
    internal static ReadinessGap Diagnose(IReadOnlyCollection<string> missing, IReadOnlyCollection<string> seeded)
    {
        ArgumentNullException.ThrowIfNull(missing);
        ArgumentNullException.ThrowIfNull(seeded);
        var gap = ReadinessGap.None;
        if (missing.Any(kind => !seeded.Contains(kind, StringComparer.Ordinal)))
        {
            gap |= ReadinessGap.NotSeeded;
        }

        if (missing.Any(kind => seeded.Contains(kind, StringComparer.Ordinal)))
        {
            gap |= ReadinessGap.NotCovered;
        }

        return gap;
    }

    // The direct manager of the worker at the instant of the envelope, as 19h reads it, and the ones above while the one reached may not decide (A-1, RN-201),
    // until the chain ends or closes a cycle (A-2: HR).
    private async Task<OrgChart> ChartAsync(EmployeeId employee, ConflictSet conflicts, Instant at, CancellationToken cancellationToken)
    {
        Dictionary<EmployeeId, EmployeeId> managers = [];
        HashSet<EmployeeId> seen = [employee];
        for (var current = employee; await organization.GetDirectManagerAsync(current, at, cancellationToken).ConfigureAwait(false) is { } manager;)
        {
            managers[current] = manager;
            if (!seen.Add(manager) || !conflicts.Includes(Party.OfEmployee(manager)))
            {
                break;
            }

            current = manager;
        }

        return new OrgChart(managers);
    }

    // After the cutover (SUPUESTO 224): the direct manager of the worker at the instant of the envelope and every one above, until the chain ends, whoever is
    // in conflict; ApprovalRoutes.Freeze resolves each level over it (ManagerOfManager, A-1 and require_distinct_approvers climb it). Unknown data is never
    // read as A-2 (recommendation of the authorized assistant, comment 8248616210): a person whose lack of a manager cannot be told apart from an
    // adscription that does not resolve, or a chain that closes a cycle (Organization refuses one when it is written, ManagerCycleDetected), fails closed
    // without freezing, with the containment of every other failure of the freezing; a failed read throws and is retried the same way.
    private Task<OrgChart> FullChartAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken) =>
        FullChartAsync(
            employee,
            at,
            person => organization.GetDirectManagerAsync(person, at, cancellationToken),
            person => organization.GetEmployeePlacementsAsync(person, cancellationToken));

    /// <summary>The whole chain of managers above <paramref name="employee"/> at <paramref name="at"/> (<c>SUPUESTO</c> 224), failing closed on unknown data.</summary>
    /// <param name="employee">The worker.</param>
    /// <param name="at">The instant of the envelope.</param>
    /// <param name="managerOf">The direct manager of a person at <paramref name="at"/> (<c>IOrganizationQueries.GetDirectManagerAsync</c>).</param>
    /// <param name="placementsOf">Where a person is placed (<c>IOrganizationQueries.GetEmployeePlacementsAsync</c>).</param>
    /// <exception cref="InvalidOperationException">A person without a manager whose adscription does not resolve at the instant, or a cycle.</exception>
    internal static async Task<OrgChart> FullChartAsync(
        EmployeeId employee, Instant at, Func<EmployeeId, ValueTask<EmployeeId?>> managerOf, Func<EmployeeId, ValueTask<EmployeePlacements?>> placementsOf)
    {
        ArgumentNullException.ThrowIfNull(managerOf);
        ArgumentNullException.ThrowIfNull(placementsOf);
        Dictionary<EmployeeId, EmployeeId> managers = [];
        HashSet<EmployeeId> seen = [employee];
        for (var current = employee; ;)
        {
            // Recommendation of the authorized assistant, comment 8249225527: every link of the chain, the worker and every manager above, is accredited
            // before its edge or its end is accepted. GetDirectManagerAsync reads the latest adscription that started by the instant (in its own zone) and
            // the manager on that local date; it is accepted only when that same adscription covers the day (ValidTo exclusive), so the date of the edge
            // and the adscription validated are the same. Anything else is unknown data and fails closed, never A-2.
            var placements = await placementsOf(current).ConfigureAwait(false);
            var latest = placements?.Adscriptions
                .Where(adscription => adscription.ValidFrom <= DayOf(adscription, at))
                .MaxBy(static adscription => adscription.ValidFrom);
            if (latest is null || !latest.Covers(DayOf(latest, at)))
            {
                throw new InvalidOperationException("A person of the chain of managers has no adscription that resolves at the instant of the subject; the route is not frozen.");
            }

            if (await managerOf(current).ConfigureAwait(false) is not { } manager)
            {
                // Placed that day without a manager: A-2 above this person.
                return new OrgChart(managers);
            }

            if (!seen.Add(manager))
            {
                throw new InvalidOperationException("The chain of managers closes a cycle at the instant of the subject; the route is not frozen.");
            }

            managers[current] = manager;
            current = manager;
        }
    }

    // The local date of the instant in the zone of the work site of the adscription.
    private static LocalDate DayOf(AdscriptionPeriod adscription, Instant at) => at.InZone(JornadaTzdb.Provider[adscription.TimeZone]).Date;

    [LoggerMessage(EventId = 1901, Level = LogLevel.Warning, Message = "An OpenApprovalV1 was dropped: {Reason}.")]
    private static partial void LogDropped(ILogger logger, DropReason reason);

    [LoggerMessage(
        EventId = 1917,
        Level = LogLevel.Warning,
        Message = "An OpenApprovalV1 waits: the routes of the tenant are not seeded yet (aprovisionamiento pendiente); the delivery is retried.")]
    private static partial void LogNotSeeded(ILogger logger);

    [LoggerMessage(
        EventId = 1918,
        Level = LogLevel.Error,
        Message = "An OpenApprovalV1 waits: the date of the subject falls where a route of the tenant does not reach (aprovisionamiento pendiente, PA-F2-004-59); a retry does not fix it.")]
    private static partial void LogNotCovered(ILogger logger);

    /// <summary>The causes of a date where the routes of the tenant are not ready (<see cref="Diagnose"/>).</summary>
    [Flags]
    internal enum ReadinessGap
    {
        /// <summary>Nothing is missing.</summary>
        None = 0,

        /// <summary>A kind has no version of the tenant yet (1917, transient).</summary>
        NotSeeded = 1,

        /// <summary>A kind has versions of the tenant that do not reach the date (1918, a retry does not fix it).</summary>
        NotCovered = 2,
    }

    /// <summary>Why a command was dropped; an enumeration, so the log can never carry anything else (SEC-047).</summary>
    internal enum DropReason
    {
        /// <summary>A type, module or kind of a newer sender, or that do not agree with each other.</summary>
        OutsideThePort,

        /// <summary>A subject without the date its route is decided on.</summary>
        NoEffectiveDate,

        /// <summary>A subject its module does not find in the tenant of the message.</summary>
        NoSubject,
    }
}
