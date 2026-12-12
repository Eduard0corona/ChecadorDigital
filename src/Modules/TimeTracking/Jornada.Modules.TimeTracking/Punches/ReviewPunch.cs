using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>The body of <c>POST /punches/{punchId}/validate</c> (07 API-PunchReviews): the comment of whoever validates, optional, at most 1,000 characters.</summary>
/// <param name="Comment">What the reviewer saw; null for none.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PunchValidationRequest(string? Comment);

/// <summary>The body of <c>POST /punches/{punchId}/reopen-review</c> (07 API-PunchReviews): the reason, required (RN-180), at most 1,000 characters.</summary>
/// <param name="Reason">Why the punch goes back to review.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PunchReopenRequest(string? Reason);

/// <summary>A change of status that a person made to a punch (RN-180), as the answer of the review endpoints.</summary>
/// <param name="PunchId">The punch.</param>
/// <param name="ChangeId">The <c>PunchStatusChange</c>; also the source of its entry <c>PunchStatusChanged</c> in the chain of the worker.</param>
/// <param name="FromStatus">The status it had.</param>
/// <param name="Status">The status it has now.</param>
/// <param name="StatusReasonCategory">Why it is "en revisión", as the worker sees it (RN-143); null when it is valid.</param>
/// <param name="Reason">06 ENT-PunchStatusChange <c>Reason</c>: <c>ReviewValidated</c> or <c>ReviewReopened</c>.</param>
/// <param name="RecordedAt">When it changed, by the trusted clock of the server (RFC 3339 UTC with milliseconds).</param>
internal sealed record PunchReviewDecision(
    Guid PunchId, Guid ChangeId, string FromStatus, string Status, string? StatusReasonCategory, string Reason, string RecordedAt);

/// <summary>
/// A person who reviews punches changes the status of one (RN-170, RN-180): validates one "en revisión" (<see cref="PunchStatusChangeReason.ReviewValidated"/>)
/// or sends a valid one back to review (<see cref="PunchStatusChangeReason.ReviewReopened"/>). It is an event of status, not a correction: the punch is never
/// touched (D18) and the worker accepts nothing (RN-170).
/// </summary>
/// <param name="Person">The authenticated person who reviews.</param>
/// <param name="Scope">Their scope for the permission of the endpoint (<c>PunchReview.Resolve</c> or <c>PunchReview.Reopen</c>).</param>
/// <param name="PunchId">The punch.</param>
/// <param name="Reason">Which change.</param>
/// <param name="Note">The comment of a validation (optional) or the reason of a reopening (required).</param>
internal sealed record ReviewPunchCommand(UserId Person, EmployeeScope Scope, Guid PunchId, PunchStatusChangeReason Reason, string? Note)
    : ICommand<PunchReviewDecision>;

/// <summary>The shape of the note; never its text in the messages.</summary>
internal sealed class ReviewPunchValidator : IValidator<ReviewPunchCommand>
{
    public IReadOnlyList<Error> Validate(ReviewPunchCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!PunchStatusMachine.ByReviewer(instance.Reason))
        {
            throw new ArgumentException("Only a validation or a reopening is a review.", nameof(instance));
        }

        var required = PunchStatusMachine.NoteRequired(instance.Reason);
        var field = required ? "reason" : "comment";
        if (instance.Note is null)
        {
            return required ? [Error.InvalidField(field, ErrorCodes.ValidationFailed, "Escribe el motivo para reabrir la revisión.")] : [];
        }

        if (string.IsNullOrWhiteSpace(instance.Note))
        {
            return [Error.InvalidField(field, ErrorCodes.ValidationFailed, required ? "Escribe el motivo para reabrir la revisión." : "Escribe el comentario o no lo envíes.")];
        }

        // 06 ENT-PunchNote: nvc(1000), so 1,000 UTF-16 code units, as the column counts them.
        if (instance.Note.Length > PunchNoteKinds.TextMaxLength)
        {
            return [Error.InvalidField(field, ErrorCodes.ValidationFailed, "El texto tiene más de 1,000 caracteres.")];
        }

        // A lone surrogate has no UTF-8: the commitment could not prove the text the column keeps.
        return PunchNotes.IsWellFormed(instance.Note) ? [] : [Error.InvalidField(field, ErrorCodes.ValidationFailed, "El texto tiene caracteres que no son válidos.")];
    }
}

/// <summary>
/// Keeps the decision of a reviewer in one transaction, with the lock of the sequence of the worker (<see cref="PunchLocks.Worker"/>), so a punch, a signal
/// and a change of status of the same worker take turns:
/// <list type="number">
/// <item>the note of the reviewer (<c>ReviewComment</c>), when there is one, with its salt and its commitment;</item>
/// <item>the entry <c>PunchStatusChanged</c> in the chain of the worker, under the employer of the punch, with the commitment of the note and never its text;</item>
/// <item>the <c>PunchStatusChange</c> of the person, with the seq of its entry;</item>
/// <item>the status and the category of <c>time.PunchView</c> (a reopened punch is <see cref="StatusReasonCategory.ManualReview"/>: a person sent it);</item>
/// <item><see cref="PunchStatusEvents"/>;</item>
/// <item>and, for a reopening, its entry in the audit log of the tenant (<see cref="ReopenedAction"/>; RN-180: "bitácora"), last.</item>
/// </list>
/// A punch outside the scope of the person, not canonical or that does not exist answers 404; one of the person's own worker, 403
/// <see cref="ConflictOfInterest"/> (RN-170); one whose status does not allow the change (RN-180), 409 <see cref="InvalidStateTransition"/>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the person acts in their own name (<c>OnBehalfOfUserId</c> null), also a delegate of a manager: the delegations come with their block.
/// A reopening is an entry of the audit log because the row <c>Valid</c> → "Reabrir revisión" of RN-180 lists "bitácora" among its effects; a
/// validation is not one (its row of RN-180 does not list it, 08 §4.7 lists the corrections and RN-170 says a validation is not one): its evidence is the
/// <c>PunchStatusChange</c> with its actor and its entry in the chain of the worker. The entry keeps the change of status and the id of the change; the
/// reason stays in its note, never in the audit log (free text).
/// </remarks>
internal sealed class ReviewPunchHandler(
    TimeTrackingDbContext context,
    ITenantContext tenantContext,
    ITenantMembers members,
    IEmployeeScopeFilter scopeFilter,
    IIntegrityLedger ledger,
    IOutbox outbox,
    IAuditTrail audit,
    IClock clock,
    TimeProvider timeProvider)
    : ICommandHandler<ReviewPunchCommand, PunchReviewDecision>
{
    /// <summary>The action of 06 ENT-AuditEntry for a reopening (RN-180: "bitácora").</summary>
    public const string ReopenedAction = "PunchReviewReopened";

    /// <summary>07 §1: deciding something of the own worker (RN-170).</summary>
    public const string ConflictOfInterest = "ConflictOfInterest";

    /// <summary>07 §1: a transition the machine of RN-180 does not allow.</summary>
    public const string InvalidStateTransition = "InvalidStateTransition";

    public async Task<Result<PunchReviewDecision>> Handle(ReviewPunchCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("A review is of one tenant: the command runs with its tenant in scope.");
        var punch = await context.Punches.AsNoTracking()
            .Where(row => row.Id == command.PunchId && row.LedgerSeq != null)
            .Select(static row => new { row.Id, row.EmployeeId, row.EmployerId, row.TrustedOccurredAtUtc, row.ReferenceTimeZone })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (punch?.EmployerId is not { } employer || !await command.Scope.IncludesAsync(punch.EmployeeId, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return PunchNotes.NotFound();
        }

        var employee = punch.EmployeeId;
        if (await members.GetEmployeeAsync(command.Person, cancellationToken).ConfigureAwait(false) == employee)
        {
            return Error.Forbidden(ConflictOfInterest, "No puedes revisar tus propios marcajes.");
        }

        if (!await PunchLocks.AcquireAsync(context, PunchLocks.Worker(tenant, employee), cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(RecordPunchHandler.PunchBusy, "Otro marcaje o cambio del trabajador se estaba registrando. Inténtalo de nuevo.");
        }

        var view = await context.PunchViews.SingleAsync(row => row.PunchId == punch.Id, cancellationToken).ConfigureAwait(false);
        var from = Enum.Parse<PunchStatus>(view.CurrentStatus);
        if (PunchStatusMachine.Next(from, command.Reason) is not { } to)
        {
            return Error.Conflict(
                InvalidStateTransition,
                command.Reason == PunchStatusChangeReason.ReviewValidated
                    ? "El marcaje no está en revisión: no hay nada que validar."
                    : "Solo se reabre la revisión de un marcaje válido.");
        }

        var now = clock.GetCurrentInstant().ToDateTimeUtc();
        var recordedAt = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        var note = command.Note is { } text
            ? PunchNotes.New(PunchNoteKinds.ReviewComment, employee, punch.Id, text, command.Person, recordedAt, timeProvider)
            : null;
        var change = new PunchStatusChange
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            PunchId = punch.Id,
            EmployeeId = employee,
            FromStatus = from.ToString(),
            ToStatus = to.ToString(),
            Reason = command.Reason.ToString(),
            ReferenceId = null,
            NoteId = note?.Id,
            RecordedAtUtc = recordedAt,
            ActorUserId = command.Person,
            ActorKind = PunchVocabulary.UserActor,
            OnBehalfOfUserId = null,
        };

        // 05 §5.5: the entry first, so the change carries its seq; the note, the entry, the change and the view commit together or not at all.
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, employer, LedgerEntryTypes.PunchStatusChanged, change.Id, PunchLedger.PunchStatusChangedBody(change, note?.Commitment)),
            cancellationToken).ConfigureAwait(false);
        change.LedgerSeq = entry.Seq;
        if (note is not null)
        {
            context.PunchNotes.Add(note);
        }

        context.PunchStatusChanges.Add(change);
        var category = to == PunchStatus.UnderReview ? StatusReasonCategory.ManualReview.ToString() : null;
        view.CurrentStatus = to.ToString();
        view.StatusReasonCode = category;
        view.UpdatedAtUtc = recordedAt;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        PunchStatusEvents.Add(outbox, punch.Id, employee, from, to, command.Reason, punch.TrustedOccurredAtUtc, punch.ReferenceTimeZone);
        if (command.Reason == PunchStatusChangeReason.ReviewReopened)
        {
            // IAuditTrail: last, after the facts chained for the worker.
            var audited = new AuditRecord(ReopenedAction, nameof(Persistence.Punch), punch.Id.ToString("D"))
            {
                Scope = new JsonObject { ["changeId"] = change.Id.ToString("D") },
                Changes = [AuditChange.Plain("Status", from.ToString(), to.ToString())],
            };
            await audit.RecordAsync(audited, cancellationToken).ConfigureAwait(false);
        }

        return new PunchReviewDecision(
            punch.Id,
            change.Id,
            change.FromStatus,
            change.ToStatus,
            category,
            change.Reason,
            PunchViews.InstantText.Format(Instant.FromDateTimeUtc(recordedAt)));
    }
}
