using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The body of <c>POST /corrections/{correctionId}/resolve</c> (07 API-Corrections: <c>{"justification":"…","evidenceAttachmentId":"…"}</c>): the
/// justification of HR and its evidence, both required (RN-164).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> <c>evidenceAttachmentId</c> enters with the attachments of BLK-F2-010 (decision <c>PA-019-2</c> of the owner). Until then the body
/// does not have it, so a body that sends it is refused (400) like any member the body does not know, and it names nothing that the isolation suite
/// (TST-050) would have to find in another tenant.
/// </remarks>
/// <param name="Justification">Why HR applies the correction without the agreement of the worker, at most 1,000 characters.</param>
/// <param name="EvidenceText">
/// The evidence described in words, at most 1,000 characters. <c>SUPUESTO:</c> temporary (decision <c>PA-019-2</c> of the owner), until the attachments of
/// BLK-F2-010.
/// </param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CorrectionResolutionRequest(string? Justification, string? EvidenceText);

/// <summary>The resolution of a correction by the employer (07: "<c>200</c> → <c>EmployerResolved</c>, jornada con bandera <c>Disputed</c>").</summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="EventId">The <c>PunchCorrectionEvent</c> <c>EmployerResolved</c>; also the source of its entry <c>CorrectionResolved</c> in the chain of the worker.</param>
/// <param name="FromStatus">The status it had: <c>Rejected</c> or <c>NoResponse</c>.</param>
/// <param name="Status">The status it has now: <c>EmployerResolved</c>.</param>
/// <param name="RecordedAt">When HR resolved it, by the trusted clock of the server (RFC 3339 UTC with milliseconds).</param>
/// <param name="AppliedAt">When it took effect in the value in force of the punch (RN-162): the same instant, because resolving applies it.</param>
/// <param name="CreatedPunchId">The punch an <c>AddPunch</c> created (channel <c>Correction</c>, in dispute); null for every other kind.</param>
internal sealed record CorrectionResolution(
    Guid CorrectionId, Guid EventId, string FromStatus, string Status, string RecordedAt, string AppliedAt, Guid? CreatedPunchId);

/// <summary>HR resolves a correction the worker rejected or did not answer (07 <c>POST /corrections/{correctionId}/resolve</c>; RN-164, D14).</summary>
/// <param name="Person">The authenticated person who resolves it.</param>
/// <param name="Granted">Their reach for <c>Correction.Resolve</c>: HR in its scope and the administrator.</param>
/// <param name="CorrectionId">The correction.</param>
/// <param name="Justification">Why, required.</param>
/// <param name="EvidenceText">The evidence described in words, required while there are no attachments.</param>
/// <param name="AuthenticatedAt">When the person authenticated (<c>auth_time</c>); null when the session does not say.</param>
internal sealed record ResolveCorrectionCommand(
    UserId Person,
    EmployeeScope Granted,
    Guid CorrectionId,
    string? Justification,
    string? EvidenceText,
    Instant? AuthenticatedAt) : ICommand<CorrectionResolution>;

/// <summary>The shape of the justification and the evidence of a resolution; never their text in the messages.</summary>
internal sealed class ResolveCorrectionValidator : IValidator<ResolveCorrectionCommand>
{
    /// <summary>The name of the justification in the body.</summary>
    public const string JustificationField = "justification";

    /// <summary>The name of the evidence described in words in the body.</summary>
    public const string EvidenceTextField = "evidenceText";

    public IReadOnlyList<Error> Validate(ResolveCorrectionCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var errors = new List<Error>();
        Text(errors, JustificationField, instance.Justification, "Escribe por qué aplicas la corrección sin la aceptación del trabajador.");
        Text(errors, EvidenceTextField, instance.EvidenceText, "Describe la evidencia que respalda la corrección.");
        return errors;
    }

    private static void Text(List<Error> errors, string field, string? text, string missing)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add(CorrectionProposals.Invalid(field, missing));
        }
        else if (text.Length > PunchNoteKinds.TextMaxLength)
        {
            // 06 ENT-PunchNote: nvc(1000), so 1,000 UTF-16 code units, as the column counts them.
            errors.Add(CorrectionProposals.Invalid(field, "El texto tiene más de 1,000 caracteres."));
        }
        else if (!PunchNotes.IsWellFormed(text))
        {
            // A lone surrogate has no UTF-8: the commitment could not prove the text the column keeps.
            errors.Add(CorrectionProposals.Invalid(field, "El texto tiene caracteres que no son válidos."));
        }
    }
}

/// <summary>
/// Keeps the resolution of HR in one transaction, with the lock of the sequence of the worker (<see cref="PunchLocks.Worker"/>):
/// <list type="number">
/// <item>the justification (<c>time.PunchNote</c>, kind <c>EmployerResolution</c>) and the evidence described in words (kind <c>ResolutionEvidence</c>),
/// each with its salt and its commitment;</item>
/// <item>the event <c>EmployerResolved</c> with both notes, the trusted time, the commitment to the address HR resolved from (<c>IpCommitment</c>, with the
/// salt of the entry of the audit log) and the time of its recent authentication (<c>ReauthAtUtc</c>, always: 07 §2.2);</item>
/// <item>the entry <c>CorrectionResolved</c> in the chain of the worker, with the commitments of both notes and never their text, and the punch it
/// applies to (<c>appliedPunchId</c>);</item>
/// <item>the correction applied as an acceptance applies it (<see cref="CorrectionApplier"/>), but in dispute: the value in force of the punch with
/// <c>IsDisputed</c> (RN-162, RN-164), or the punch of an <c>AddPunch</c> in dispute, and the correction <c>EmployerResolved</c> with its
/// <c>AppliedAtUtc</c>;</item>
/// <item><see cref="CorrectionResolvedV1"/>, the events of the change (<see cref="WorkdayInputsChangedV1"/>, <see cref="PunchRecordedV1"/> or those of a
/// change of status), so its workdays are recalculated and carry <c>Disputed</c>; and the entry of the audit log, last.</item>
/// </list>
/// The original punch never changes (P-1, INV-05).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the correction is visible to HR whose reach for <c>Correction.Resolve</c> holds its worker (the administrator, HR in its scope); to anyone
/// else it is 404 (07 §2.3). HR who is the affected worker is 403 <see cref="ProposeCorrectionHandler.ConflictOfInterest"/> (RN-164: "el usuario que
/// resuelve no puede ser el trabajador afectado"); a correction that is not <c>Rejected</c> nor <c>NoResponse</c>, or that the worker requested, is 409
/// <see cref="CorrectionWindow.InvalidStateTransition"/>.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the order of the answers is the reach, the state, then the recent authentication (401 <see cref="AcceptCorrectionHandler.ReauthenticationRequired"/>,
/// always asked: 07 §2.2 lists "resolver correcciones"), then where an added punch goes (409 <see cref="CorrectionApplier.NotApplicable"/>): an
/// authentication asked for only when the step is possible.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the evidence is a text until the attachments of BLK-F2-010 (decision <c>PA-019-2</c> of the owner): a note of its own
/// (<c>EvidenceNoteId</c>), suppressible as any note, whose commitment enters the chain (<c>evidenceCommitment</c>), and <c>evidenceSha256</c> null. The
/// body does not have <c>evidenceAttachmentId</c> until then (<see cref="CorrectionResolutionRequest"/>).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> no new proposal nor request of the same punch can have come in between: a new proposal replaces a correction <c>Rejected</c> or
/// <c>NoResponse</c> (RN-160). Only a counterproposal of the worker (part 19h-4) is linked to it and keeps it <c>Rejected</c> (RN-187): while that one,
/// or a counterproposal of its own, waits, the resolution is 409 <see cref="CorrectionWindow.InvalidStateTransition"/>, so it is decided first (CP-26).
/// Rejected, withdrawn or without an answer, the counterproposal leaves the proposal as it was, and its resolution applies on top of every other applied
/// one in the order of RN-162. Agreed or resolved, the counterproposal is the value in force, so the resolution is 409 as well and HR can only withdraw
/// the proposal: the resolution neither overrides an agreed value nor adds a second punch for an <c>AddPunch</c> (RN-022).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> a line can have two corrections HR could resolve: a proposal rejected with a counterproposal of the worker, that one approved with
/// changes (part 19h-3b), and the new proposal rejected or not answered. Only the last one of the line is resolved; while it waits, the resolution of an
/// earlier one is 409 <see cref="CorrectionWindow.InvalidStateTransition"/> (<see cref="CounterProposalLine.Later"/>), and once it is resolved it is the
/// value in force (<see cref="CounterProposalLine.Applied"/>). HR who wants the earlier value withdraws the later one first. So no line applies two values
/// of the same punch, nor two punches of an <c>AddPunch</c>, without simulating the sequence again.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the indicator <c>CorrectionWithoutConsent</c> of the compliance dashboard (RN-164) is computed from the status <c>EmployerResolved</c>
/// by the dashboard that shows it; the notification to the worker, by the consumer of <see cref="CorrectionResolvedV1"/> (BLK-F1-021). The web carries no
/// device id, so <c>DeviceId</c> is null.
/// </para>
/// </remarks>
internal sealed class ResolveCorrectionHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IOrganizationQueries organization,
    ISchedulingQueries scheduling,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IAuditTrail audit,
    IAuditActorAccessor actor,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<ResolveCorrectionCommand, CorrectionResolution>
{
    /// <summary>The action of 06 ENT-AuditEntry for a resolution by the employer.</summary>
    public const string ResolvedAction = "CorrectionResolved";

    public async Task<Result<CorrectionResolution>> Handle(ResolveCorrectionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A correction is of one tenant: the command runs with its tenant in scope.");
        var justificationText = command.Justification ?? throw new InvalidOperationException("The validator admitted a resolution without its justification.");
        var evidenceText = command.EvidenceText ?? throw new InvalidOperationException("The validator admitted a resolution without its evidence.");
        var employee = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.Id == command.CorrectionId)
            .Select(static row => (EmployeeId?)row.EmployeeId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (employee is not { } worker || !await command.Granted.IncludesAsync(worker, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return CorrectionAnswers.NotFound();
        }

        var actors = CorrectionActors.Hr
            | (await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false) == worker ? CorrectionActors.AffectedEmployee : CorrectionActors.None);
        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, worker), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(RecordPunchHandler.PunchBusy, "Otro marcaje o cambio del trabajador se estaba registrando. Inténtalo de nuevo.");
        }

        var correction = await context.PunchCorrections.SingleAsync(row => row.Id == command.CorrectionId, cancellationToken).ConfigureAwait(false);
        var decision = CorrectionMachine.Decide(
            Enum.Parse<CorrectionStatus>(correction.Status), Enum.Parse<CorrectionOrigin>(correction.Origin), CorrectionAction.Resolve, actors);
        if (decision.Transition is not { } row)
        {
            return CorrectionAnswers.Refused(decision.Verdict);
        }

        switch (await CorrectionCounterProposals.LineAsync(context, correction, cancellationToken).ConfigureAwait(false))
        {
            case CounterProposalLine.Open:
                return Error.Conflict(
                    CorrectionWindow.InvalidStateTransition, "La corrección tiene una contrapropuesta en espera de respuesta: decídela antes de resolverla.");
            case CounterProposalLine.Applied:
                return Error.Conflict(
                    CorrectionWindow.InvalidStateTransition,
                    "Una contrapropuesta de esta corrección ya se acordó y cambió el valor vigente: la corrección ya no se puede resolver, solo retirar.");
            case CounterProposalLine.Later:
                return Error.Conflict(
                    CorrectionWindow.InvalidStateTransition,
                    "Una contrapropuesta posterior de esta corrección también espera la resolución de RH: resuelve esa o retírala antes de resolver esta.");
        }

        var now = clock.GetCurrentInstant();
        if (command.AuthenticatedAt is not { } authenticatedAt || !RecentAuthenticationWindow.IsRecent(authenticatedAt, now))
        {
            return Error.Unauthorized(
                AcceptCorrectionHandler.ReauthenticationRequired,
                "Resolver una corrección requiere que te hayas autenticado en los últimos 10 minutos: vuelve a autenticarte y repítelo.");
        }

        var employer = await CorrectionAnswers.EmployerAsync(context, ledger, correction, cancellationToken).ConfigureAwait(false);
        var placed = await CorrectionApplier.PlaceAsync(
            organization,
            scheduling,
            correction,
            employer,
            "A la hora propuesta el trabajador ya no tenía relación laboral vigente con ese empleador: la corrección no se puede aplicar.",
            cancellationToken).ConfigureAwait(false);
        if (placed.IsFailure)
        {
            return placed.Error!;
        }

        var recordedAt = CorrectionAnswers.Milliseconds(now);
        var justification = PunchNotes.New(PunchNoteKinds.EmployerResolution, worker, correction.Id, justificationText, command.Person, recordedAt, timeProvider);
        var evidence = PunchNotes.New(PunchNoteKinds.ResolutionEvidence, worker, correction.Id, evidenceText, command.Person, recordedAt, timeProvider);
        var resolved = CorrectionAnswers.Event(correction, row, command.Person, recordedAt, timeProvider);
        resolved.NoteId = justification.Id;
        resolved.EvidenceNoteId = evidence.Id;
        var salt = RandomNumberGenerator.GetBytes(PunchNetworks.SaltLength);
        resolved.IpCommitment = actor.Current.IpAddress is { } address ? PunchNetworks.Commitment(salt, address) : null;

        // As for an acceptance: an auth_time ahead of the clock of the API, within its skew, is kept as the time of the act it allows.
        resolved.ReauthAtUtc = authenticatedAt.ToDateTimeUtc() is var authenticated && authenticated < recordedAt ? authenticated : recordedAt;
        resolved.DeviceId = null;

        // 05 §5.5: the resolution first, then the change it causes; every row commits with its entry or not at all.
        var applier = new CorrectionApplier(context, ledger, timeProvider);
        var punchId = applier.AppliedPunchId(correction);
        var entry = await ledger.AppendAsync(
            new LedgerFact(
                worker,
                employer,
                LedgerEntryTypes.CorrectionResolved,
                resolved.Id,
                CorrectionLedger.ResolvedBody(resolved, justification.Commitment, evidence.Commitment, punchId)),
            cancellationToken).ConfigureAwait(false);
        resolved.LedgerSeq = entry.Seq;
        context.PunchNotes.Add(justification);
        context.PunchNotes.Add(evidence);
        var effect = await applier.ApplyAsync(correction, placed.Value, row.To, punchId, employer, command.Person, recordedAt, cancellationToken).ConfigureAwait(false);
        await CorrectionAnswers.ApplyAsync(context, correction, resolved, row, recordedAt, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        outbox.Add(new CorrectionResolvedV1(correction.Id, worker, LocalDate.FromDateOnly(correction.WorkdayDate), CorrectionLedger.CodeOf(row.To)));
        effect.Publish(outbox, worker);

        // IAuditTrail: last, after the facts chained for the worker, with the salt of the commitment of the event. The justification and the evidence stay
        // in their notes, never in the audit log (free text).
        await audit.RecordAsync(
            new AuditRecord(ResolvedAction, nameof(PunchCorrection), correction.Id.ToString("D"))
            {
                Changes = [AuditChange.Plain("Status", row.From.ToString(), row.To.ToString())],
                IpSalt = salt,
            },
            cancellationToken).ConfigureAwait(false);
        var appliedAt = PunchViews.InstantText.Format(Instant.FromDateTimeUtc(recordedAt));
        return new CorrectionResolution(correction.Id, resolved.Id, row.From.ToString(), row.To.ToString(), appliedAt, appliedAt, effect.Created?.PunchId);
    }
}
