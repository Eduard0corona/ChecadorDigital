using Hangfire;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>The deferred steps of a proposal that waits for the worker (<see cref="CorrectionDeadlineJob"/>).</summary>
internal interface ICorrectionDeadlineJobs
{
    /// <summary>Schedules a step of the correction at an instant.</summary>
    /// <param name="tenant">The tenant of the correction.</param>
    /// <param name="correctionId">The correction.</param>
    /// <param name="daysBefore">The reminder that many days before the last day (RN-163); null for the deadline.</param>
    /// <param name="at">When it runs.</param>
    void Schedule(TenantId tenant, Guid correctionId, int? daysBefore, Instant at);
}

/// <summary>The steps on Hangfire, in the queue <c>default</c> (05 §9.2), each with its <see cref="TenantId"/> as argument (<see cref="TenantJobFilter"/>).</summary>
internal sealed class HangfireCorrectionDeadlineJobs(IBackgroundJobClient client) : ICorrectionDeadlineJobs
{
    public void Schedule(TenantId tenant, Guid correctionId, int? daysBefore, Instant at) =>
        client.Schedule<CorrectionDeadlineJob>(
            JornadaQueues.Default, job => job.RunAsync(tenant, correctionId, daysBefore, CancellationToken.None), at.ToDateTimeOffset());
}

/// <summary>
/// Schedules the steps of a proposal of the employer (<see cref="CorrectionProposedV1"/> with <c>PendingEmployee</c>; 05 §9.2 <c>CorrectionDeadlineJob</c>
/// "diferido"; RN-163): one per reminder of <c>P.Correction.reminders_days_before</c> that is still ahead of the proposal
/// (<see cref="CorrectionDeadline.Reminders"/>), and the deadline, the first millisecond after <c>ResponseDueAtUtc</c>
/// (<see cref="CorrectionDeadline.ExpiresAt"/>). The event comes through the outbox of the proposal, so its steps are scheduled even when the worker
/// restarts right after the commit.
/// </summary>
/// <remarks>
/// <para>
/// A proposal that no longer waits for the worker when the event arrives (accepted, rejected, withdrawn or replaced meanwhile) gets no step, and neither
/// does an event of another status. The reminders follow the policy of the worker on the workday of the correction, as its time to answer did; without
/// an employment relation that day there is no policy and only the deadline is scheduled.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the steps are scheduled when the proposal is kept, from its <c>ResponseDueAtUtc</c>. RN-163 counts the time from the delivery of the
/// notification (RN-150), which arrives with BLK-F1-021: a step that finds the deadline later than it was scheduled for schedules itself again
/// (<see cref="CorrectionDeadlineJob"/>), so a deadline moved by the delivery needs no other step.
/// </para>
/// </remarks>
internal sealed class CorrectionDeadlineScheduler(
    TimeTrackingDbContext context, IOrganizationQueries organization, ITenantContext tenantContext, ICorrectionDeadlineJobs jobs)
    : IIntegrationEventConsumer<CorrectionProposedV1>
{
    public async Task HandleAsync(CorrectionProposedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        if (integrationEvent.Status != CorrectionStatusCode.PendingEmployee)
        {
            return;
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A correction is of one tenant: its event is delivered in the scope of its tenant.");
        var waiting = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.Id == integrationEvent.CorrectionId && row.Status == nameof(CorrectionStatus.PendingEmployee) && row.ResponseDueAtUtc != null)
            .Select(static row => new { row.EmployeeId, row.WorkdayDate, row.ProposedAtUtc, ResponseDueAtUtc = row.ResponseDueAtUtc!.Value })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (waiting is null)
        {
            return;
        }

        var due = CorrectionDeadlines.Utc(waiting.ResponseDueAtUtc);
        var policies = await organization.GetCorrectionPoliciesAsync(waiting.EmployeeId, LocalDate.FromDateOnly(waiting.WorkdayDate), cancellationToken)
            .ConfigureAwait(false);
        foreach (var reminder in CorrectionDeadline.Reminders(CorrectionDeadlines.Utc(waiting.ProposedAtUtc), due, policies?.RemindersDaysBefore ?? []))
        {
            jobs.Schedule(tenant, integrationEvent.CorrectionId, reminder.DaysBefore, reminder.At);
        }

        jobs.Schedule(tenant, integrationEvent.CorrectionId, daysBefore: null, CorrectionDeadline.ExpiresAt(due));
    }
}

/// <summary>
/// <c>CorrectionDeadlineJob</c> (05 §9.2: deferred, queue <c>default</c>; RN-163, D14; RF-COR-005): one step of a proposal that waits for the worker. The
/// deadline (<c>daysBefore</c> null) leaves it <c>NoResponse</c> with <see cref="ExpireCorrectionCommand"/>, never <c>Accepted</c>: there is no tacit
/// acceptance. A reminder publishes <see cref="CorrectionReminderDueV1"/> with <see cref="RemindCorrectionCommand"/>.
/// </summary>
/// <remarks>
/// Every step is idempotent: it reads the correction again and does nothing once it no longer waits for the worker, so a step scheduled twice, or one of a
/// correction answered meanwhile, changes nothing. A step that runs before its instant (its deadline moved later) schedules itself again at the new one.
/// A worker busy with another change, or a database that does not answer, fails the run, and Hangfire retries it (the global retries).
/// </remarks>
internal sealed class CorrectionDeadlineJob(IDispatcher dispatcher, ICorrectionDeadlineJobs jobs)
{
    /// <summary>Runs one step of the correction.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="correctionId">The correction.</param>
    /// <param name="daysBefore">The reminder that many days before the last day; null for the deadline.</param>
    /// <param name="cancellationToken">Cancels the step.</param>
    /// <exception cref="InvalidOperationException">The step was refused (a busy worker): Hangfire retries it.</exception>
    public async Task RunAsync(TenantId tenant, Guid correctionId, int? daysBefore, CancellationToken cancellationToken)
    {
        var result = daysBefore is { } days
            ? await dispatcher.Send(new RemindCorrectionCommand(correctionId, days), cancellationToken).ConfigureAwait(false)
            : await dispatcher.Send(new ExpireCorrectionCommand(correctionId), cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"The step of the correction was refused ({result.Error!.Code}); Hangfire retries it.");
        }

        if (result.Value!.NotBefore is { } at)
        {
            jobs.Schedule(tenant, correctionId, daysBefore, at);
        }
    }
}

/// <summary>What a step of <see cref="CorrectionDeadlineJob"/> left to do.</summary>
/// <param name="NotBefore">When to run it again, because its instant moved later; null when it is done or there is nothing to do.</param>
internal sealed record CorrectionDeadlineOutcome(Instant? NotBefore)
{
    /// <summary>Done, or nothing to do.</summary>
    public static CorrectionDeadlineOutcome Done { get; } = new(NotBefore: null);
}

/// <summary>The time to answer a proposal ran out (RN-163, D14; RN-187 "Vence el plazo"): the system leaves it <c>NoResponse</c>.</summary>
/// <param name="CorrectionId">The correction.</param>
internal sealed record ExpireCorrectionCommand(Guid CorrectionId) : ICommand<CorrectionDeadlineOutcome>;

/// <summary>A reminder of a proposal that waits for the worker is due (RN-163 <c>reminders_days_before</c>).</summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="DaysBefore">The days before the last day the worker may answer.</param>
internal sealed record RemindCorrectionCommand(Guid CorrectionId, int DaysBefore) : ICommand<CorrectionDeadlineOutcome>;

/// <summary>
/// Keeps the end of the time to answer in one transaction, with the lock of the sequence of the worker (<see cref="PunchLocks.Worker"/>), so an answer of
/// the worker and the deadline take turns: the entry <c>CorrectionResponded</c> (<c>event</c> <c>NoResponse</c>, <c>actorRole</c> <c>System</c>, no
/// <c>actor</c>) in the chain of the worker, the event <c>NoResponse</c> of the system and the status of the correction, the punch freed for another
/// correction (<c>PunchView.OpenCorrectionId</c>), <see cref="CorrectionRespondedV1"/> with <c>NoResponse</c> (RN-187 "Notif. a RH"), and the entry of the
/// audit log, last, as the system. Nothing changes the punch nor the value in force (RN-165): the proposal now waits for HR (RN-164).
/// </summary>
/// <remarks>
/// <para>
/// A correction that no longer waits for the worker (answered, withdrawn or replaced before the lock) is left as it is. One whose deadline has not passed
/// yet is left as it is too, with the instant to try again: RN-163 gives the worker every millisecond up to <c>ResponseDueAtUtc</c>, as the answers do.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the event and the entry of the system carry the content of the proposal (<c>ContentSha256</c>, 06: "lo que vio quien actuó") and no
/// device, address, reauthentication nor note: no person acted.
/// </para>
/// </remarks>
internal sealed class ExpireCorrectionHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<ExpireCorrectionCommand, CorrectionDeadlineOutcome>
{
    /// <summary>The action of 06 ENT-AuditEntry for a proposal whose time ran out.</summary>
    public const string ExpiredAction = "CorrectionNoResponse";

    public async Task<Result<CorrectionDeadlineOutcome>> Handle(ExpireCorrectionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A correction is of one tenant: the command runs with its tenant in scope.");
        var employee = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.Id == command.CorrectionId)
            .Select(static row => (EmployeeId?)row.EmployeeId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (employee is not { } worker)
        {
            return CorrectionDeadlineOutcome.Done;
        }

        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, worker), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(RecordPunchHandler.PunchBusy, "Otro marcaje o cambio del trabajador se estaba registrando. Inténtalo de nuevo.");
        }

        var correction = await context.PunchCorrections.SingleAsync(row => row.Id == command.CorrectionId, cancellationToken).ConfigureAwait(false);
        var from = Enum.Parse<CorrectionStatus>(correction.Status);
        if (from != CorrectionStatus.PendingEmployee || correction.ResponseDueAtUtc is not { } dueUtc)
        {
            return CorrectionDeadlineOutcome.Done;
        }

        var due = CorrectionDeadlines.Utc(dueUtc);
        var now = clock.GetCurrentInstant();
        if (now <= due)
        {
            return new CorrectionDeadlineOutcome(CorrectionDeadline.ExpiresAt(due));
        }

        var decision = CorrectionMachine.Decide(from, Enum.Parse<CorrectionOrigin>(correction.Origin), CorrectionAction.Expire, CorrectionActors.System);
        var row = decision.Transition ?? throw new InvalidOperationException("RN-187 lets the system end the time of a proposal that waits for the worker.");
        var recordedAt = CorrectionAnswers.Milliseconds(now);
        var expired = new PunchCorrectionEvent
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            CorrectionId = correction.Id,
            EmployeeId = worker,
            EventType = row.Event.ToString(),
            FromStatus = row.From.ToString(),
            ToStatus = row.To.ToString(),
            ActorRole = CorrectionVocabulary.SystemRole,
            ContentSha256 = correction.ContentSha256,
            RecordedAtUtc = recordedAt,
            ActorUserId = null,
            ActorKind = CorrectionVocabulary.SystemActor,
            OnBehalfOfUserId = null,
        };
        var employer = await CorrectionAnswers.EmployerAsync(context, ledger, correction, cancellationToken).ConfigureAwait(false);
        var entry = await ledger.AppendAsync(
            new LedgerFact(worker, employer, LedgerEntryTypes.CorrectionResponded, expired.Id, CorrectionLedger.RespondedBody(expired, noteCommitment: null)),
            cancellationToken).ConfigureAwait(false);
        expired.LedgerSeq = entry.Seq;
        await CorrectionAnswers.ApplyAsync(context, correction, expired, row, recordedAt, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new CorrectionRespondedV1(correction.Id, worker, LocalDate.FromDateOnly(correction.WorkdayDate), CorrectionLedger.CodeOf(row.To)));
        await audit.RecordAsync(
            new AuditRecord(ExpiredAction, nameof(PunchCorrection), correction.Id.ToString("D"))
            {
                Changes = [AuditChange.Plain("Status", row.From.ToString(), row.To.ToString())],
            },
            cancellationToken).ConfigureAwait(false);
        return CorrectionDeadlineOutcome.Done;
    }
}

/// <summary>
/// Publishes the reminder of a proposal that still waits for the worker (<see cref="CorrectionReminderDueV1"/>; RN-163), for Notifications. It changes no
/// row and chains nothing: a reminder is a notice, not a step of the correction (RN-187).
/// </summary>
/// <remarks>
/// A correction that no longer waits for the worker, or whose deadline passed, gets no reminder; one whose reminder is still ahead (its deadline moved
/// later) gets the instant to try again.
/// </remarks>
internal sealed class RemindCorrectionHandler(TimeTrackingDbContext context, IOutbox outbox, IClock clock)
    : ICommandHandler<RemindCorrectionCommand, CorrectionDeadlineOutcome>
{
    public async Task<Result<CorrectionDeadlineOutcome>> Handle(RemindCorrectionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var waiting = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.Id == command.CorrectionId && row.Status == nameof(CorrectionStatus.PendingEmployee) && row.ResponseDueAtUtc != null)
            .Select(static row => new { row.EmployeeId, row.WorkdayDate, ResponseDueAtUtc = row.ResponseDueAtUtc!.Value })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (waiting is null || command.DaysBefore < 0)
        {
            return CorrectionDeadlineOutcome.Done;
        }

        var due = CorrectionDeadlines.Utc(waiting.ResponseDueAtUtc);
        var now = clock.GetCurrentInstant();
        if (now > due)
        {
            return CorrectionDeadlineOutcome.Done;
        }

        if (CorrectionDeadline.ReminderAt(due, command.DaysBefore) is var at && now < at)
        {
            return new CorrectionDeadlineOutcome(at);
        }

        outbox.Add(new CorrectionReminderDueV1(command.CorrectionId, waiting.EmployeeId, LocalDate.FromDateOnly(waiting.WorkdayDate), command.DaysBefore, due));
        return CorrectionDeadlineOutcome.Done;
    }
}

/// <summary>What the steps of the deadline share.</summary>
internal static class CorrectionDeadlines
{
    /// <summary>A UTC column (06: <c>datetime2(3)</c>, read as unspecified) as an instant.</summary>
    public static Instant Utc(DateTime column) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(column, DateTimeKind.Utc));
}
