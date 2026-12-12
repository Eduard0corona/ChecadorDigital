using Jornada.Application;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// Who added a signal after the punch: the <c>detector</c> of its entry <c>PunchSignalAdded</c> (06 §5.3). <c>SUPUESTO:</c> 06 does not list the values;
/// they are the detectors of 05 §7.1 step 9, and each part that builds one adds its name.
/// </summary>
internal enum SignalDetector
{
    /// <summary>
    /// Attendance, through the command <c>AddRiskSignalV1</c> (05 §7.1 step 9, ADR-020): <c>PunchDuringAbsence</c>, and <c>OutOfSequence</c> from the
    /// recalculation of the workday (RN-022; part 18e).
    /// </summary>
    Attendance,

    /// <summary>The detector of impossible travel of the worker, after <c>PunchRecordedV1</c> (05 §7.1 step 9, RN-147; part 18d).</summary>
    ImpossibleTravel,
}

/// <summary>
/// A detector after the punch adds a signal to it (05 §7.1 step 9, BLK-F1-018 part 18b). The punch is never touched (D18): the signal is a new fact
/// beside it, chained as <c>PunchSignalAdded</c>, that may send a valid punch to review (RN-144, RN-180).
/// </summary>
/// <param name="PunchId">The punch.</param>
/// <param name="Signal">The signal with the severity of its case.</param>
/// <param name="Detector">Who found it.</param>
internal sealed record AddRiskSignalCommand(Guid PunchId, RiskSignal Signal, SignalDetector Detector) : ICommand<RiskSignalAdded>;

/// <summary>What the punch is after the command.</summary>
/// <param name="Added">Whether the signal was added; false when the punch already had it, which changes nothing (the command is idempotent).</param>
/// <param name="Status">The status in force of the punch.</param>
/// <param name="RiskScore">Its score (RN-143).</param>
internal sealed record RiskSignalAdded(bool Added, PunchStatus Status, int RiskScore);

/// <summary>
/// Only a signal that 06 §3.6.1 gives to a detector after the punch, with a severity of its catalogue (<see cref="SignalEscalation.Accepts"/>); from
/// Attendance, also <c>OutOfSequence</c> (<see cref="SignalEscalation.AcceptsFromAttendance"/>).
/// </summary>
internal sealed class AddRiskSignalValidator : IValidator<AddRiskSignalCommand>
{
    public IReadOnlyList<Error> Validate(AddRiskSignalCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var accepted = instance.Signal is not null && (instance.Detector == SignalDetector.Attendance
            ? SignalEscalation.AcceptsFromAttendance(instance.Signal)
            : SignalEscalation.Accepts(instance.Signal));
        return accepted
            ? []
            : [Error.InvalidField("signalCode", ErrorCodes.ValidationFailed, "La señal no es de un detector posterior al marcaje o su severidad no es la de su catálogo.")];
    }
}

/// <summary>
/// Keeps the signal in one transaction, with the lock of the sequence of the worker (<see cref="PunchLocks.Worker"/>), so a punch, a signal and a change
/// of status of the same worker take turns:
/// <list type="number">
/// <item>the row <c>Async</c> of <c>time.RiskSignal</c> with the seq of its entry <c>PunchSignalAdded</c> in the chain of the worker, under the employer of
/// the punch;</item>
/// <item>the score and the greatest severity of <c>time.PunchView</c> with the weight of the signal (RN-143);</item>
/// <item>when the signal sends a valid punch to review (<see cref="SignalEscalation"/>, with the policies of the worker at the official time of the punch):
/// the <c>PunchStatusChange</c> <c>AsyncSignalEscalation</c> by the system with its entry <c>PunchStatusChanged</c>, the status and the category of the
/// view (RN-143: the worker sees the category), <c>PunchStatusChangedV1</c> and <c>WorkdayInputsChangedV1</c>, because a punch "en revisión" counts
/// provisionally (RN-030);</item>
/// <item>and <c>PunchSignalAddedV1</c>.</item>
/// </list>
/// A punch that already has the signal changes nothing and answers what it is (idempotent: a detector delivered twice adds the signal once). A punch that is
/// not canonical or does not exist is not found.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the thresholds are the policies of the worker at the official time of the punch, the ones its initial status was decided with (RN-144),
/// or those of the tenant when the worker no longer has a relation in force then. The days the workdays are recalculated are those of
/// <see cref="PunchStatusEvents"/>.
/// </remarks>
internal sealed class AddRiskSignalHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    IOrganizationQueries organization,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<AddRiskSignalCommand, RiskSignalAdded>
{
    public async Task<Result<RiskSignalAdded>> Handle(AddRiskSignalCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A signal is of one tenant: the command runs with its tenant in scope.");
        var punch = await context.Punches.AsNoTracking()
            .Where(row => row.Id == command.PunchId && row.LedgerSeq != null)
            .Select(static row => new { row.Id, row.EmployeeId, row.EmployerId, row.TrustedOccurredAtUtc, row.ReferenceTimeZone })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (punch?.EmployerId is not { } employer)
        {
            return Error.NotFound(ErrorCodes.NotFound, "No hay un marcaje con ese id.");
        }

        var employee = punch.EmployeeId;
        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, employee), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(RecordPunchHandler.PunchBusy, "Otro marcaje o señal del trabajador se estaba registrando. Inténtalo de nuevo.");
        }

        var signal = command.Signal;
        var code = signal.Code.ToString();
        var view = await context.PunchViews.SingleAsync(row => row.PunchId == punch.Id, cancellationToken).ConfigureAwait(false);
        var status = Enum.Parse<PunchStatus>(view.CurrentStatus);
        if (await context.RiskSignals.AnyAsync(row => row.PunchId == punch.Id && row.SignalCode == code, cancellationToken).ConfigureAwait(false))
        {
            return new RiskSignalAdded(Added: false, status, view.RiskScore);
        }

        var trustedAt = Instant.FromDateTimeUtc(DateTime.SpecifyKind(punch.TrustedOccurredAtUtc, DateTimeKind.Utc));
        var policies = (await organization.GetPunchContextAsync(employee, trustedAt, cancellationToken).ConfigureAwait(false))?.Policies
            ?? await organization.GetTenantPunchPoliciesAsync(trustedAt, cancellationToken).ConfigureAwait(false);
        var addition = SignalEscalation.Of(
            status,
            view.RiskScore,
            view.MaxSeverity is { } max ? Enum.Parse<Severity>(max) : null,
            signal,
            new ReviewThresholds(PunchCodes.SeverityOf(policies.ReviewMinSeverity), policies.RiskScoreThreshold, JustificationOnHigh: false));

        var now = clock.GetCurrentInstant().ToDateTimeUtc();
        var recordedAt = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        var row = RiskSignalVocabulary.AsyncRow(punch.Id, employee, signal, Guid.CreateVersion7(timeProvider.GetUtcNow()), recordedAt);

        // 05 §5.5: the entry first, so the row carries its seq; the row, its entry, the change and the view commit together or not at all.
        var signalEntry = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.PunchSignalAdded, row.Id, PunchLedger.PunchSignalAddedBody(row, command.Detector)),
            cancellationToken).ConfigureAwait(false);
        row.LedgerSeq = signalEntry.Seq;
        context.RiskSignals.Add(row);

        if (addition.Escalated is { } escalated)
        {
            var change = new PunchStatusChange
            {
                Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
                PunchId = punch.Id,
                EmployeeId = employee,
                FromStatus = status.ToString(),
                ToStatus = escalated.ToString(),
                Reason = nameof(PunchStatusChangeReason.AsyncSignalEscalation),
                ReferenceId = null,
                NoteId = null,
                RecordedAtUtc = recordedAt,
                ActorUserId = null,
                ActorKind = PunchStatusChangeVocabulary.SystemActor,
                OnBehalfOfUserId = null,
            };
            var changeEntry = await ledger.AppendAsync(
                new LedgerFact(employee, employer, LedgerEntryTypes.PunchStatusChanged, change.Id, PunchLedger.PunchStatusChangedBody(change, noteCommitment: null)),
                cancellationToken).ConfigureAwait(false);
            change.LedgerSeq = changeEntry.Seq;
            context.PunchStatusChanges.Add(change);
            view.CurrentStatus = escalated.ToString();
            view.StatusReasonCode = ReviewCategory.Of(signal.Code).ToString();
        }

        view.RiskScore = checked((short)addition.RiskScore);
        view.MaxSeverity = addition.MaxSeverity.ToString();
        view.UpdatedAtUtc = recordedAt;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new PunchSignalAddedV1(punch.Id, employee, PunchCodes.CodeOf(signal.Code), PunchCodes.CodeOf(signal.Severity)));
        if (addition.Escalated is { } to)
        {
            PunchStatusEvents.Add(
                outbox, punch.Id, employee, status, to, PunchStatusChangeReason.AsyncSignalEscalation, punch.TrustedOccurredAtUtc, punch.ReferenceTimeZone);
        }

        return new RiskSignalAdded(Added: true, addition.Escalated ?? status, addition.RiskScore);
    }
}
