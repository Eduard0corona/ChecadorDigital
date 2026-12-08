using Jornada.Application;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>A counterproposal to add (<see cref="CorrectionCounterProposals.AddAsync"/>).</summary>
/// <param name="Parent">The correction it answers, already out of the open statuses (withdrawn by the approver or rejected by the worker) and saved.</param>
/// <param name="Change">Its values: the kind, the punch and the workday of the parent with the values proposed instead.</param>
/// <param name="Origin">Who proposes it: the employer (<c>Manager</c>, <c>Hr</c>) waits for the worker, the worker (<c>Employee</c>) for approval.</param>
/// <param name="Proposer">The person who proposes it.</param>
/// <param name="ReasonText">The text of its reason.</param>
/// <param name="ReasonAuthor">Who wrote that text.</param>
/// <param name="EmployerId">The employer of the records of the workday (05 §5.4), whose leaf its entry is.</param>
/// <param name="RecordedAt">When, by the trusted clock of the server, to the millisecond.</param>
/// <param name="ResponseDue">The time to answer of a proposal of the employer (RN-163); null for a request, whose step has its own (ADR-020).</param>
internal sealed record CounterProposal(
    PunchCorrection Parent,
    ProposedChange Change,
    CorrectionOrigin Origin,
    UserId Proposer,
    string ReasonText,
    UserId ReasonAuthor,
    Guid EmployerId,
    DateTime RecordedAt,
    Instant? ResponseDue);

/// <summary>
/// The counterproposal linked to a correction answered with other values (RN-187): of the approver who changes a request of the worker (part 19h-3b), it
/// waits for the worker; of the worker who rejects a proposal of the employer (part 19h-4), it waits for approval. It is a correction of its own, linked
/// with <c>ParentCorrectionId</c>; the one it answers is never edited.
/// </summary>
internal static class CorrectionCounterProposals
{
    /// <summary>
    /// Adds the counterproposal and saves it: its reason in a note of its own, the correction with the code of the reason of its parent, its first event
    /// <c>CounterProposed</c> by the part <c>Proposer</c> with its entry <c>CorrectionProposed</c> in the chain of the worker, and the punch held for it
    /// (RN-160). Everything commits together or not at all (05 §5.5).
    /// </summary>
    /// <returns>The counterproposal, saved.</returns>
    public static async Task<PunchCorrection> AddAsync(
        TimeTrackingDbContext context,
        IIntegrityLedger ledger,
        ICanonicalJson canonical,
        TimeProvider timeProvider,
        CounterProposal counter,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(canonical);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(counter);
        var (parent, change) = (counter.Parent, counter.Change);
        var employee = parent.EmployeeId;
        var start = CorrectionMachine.Start(counter.Origin, counterProposal: true);
        var id = Guid.CreateVersion7(timeProvider.GetUtcNow());
        var note = PunchNotes.New(PunchNoteKinds.CorrectionReason, employee, id, counter.ReasonText, counter.ReasonAuthor, counter.RecordedAt, timeProvider);
        var correction = new PunchCorrection
        {
            Id = id,
            EmployeeId = employee,
            WorkdayDate = change.WorkdayDate.ToDateOnly(),
            Kind = change.Kind.ToString(),
            TargetPunchId = change.TargetPunchId,
            ProposedPunchType = change.Type?.ToString(),
            ProposedOccurredAtUtc = change.OccurredAt?.ToDateTimeUtc(),
            ProposedWorkdayDate = change.ProposedWorkdayDate?.ToDateOnly(),
            ReasonCode = parent.ReasonCode,
            ReasonNoteId = note.Id,
            Origin = counter.Origin.ToString(),
            ProposedByUserId = counter.Proposer,
            ProposedAtUtc = counter.RecordedAt,
            ParentCorrectionId = parent.Id,
            BatchId = null,
            ObjectionCaseId = null,
            IsExtemporaneous = parent.IsExtemporaneous,
            Status = start.Status.ToString(),
            StatusChangedAtUtc = counter.RecordedAt,
            ResponseDueAtUtc = counter.ResponseDue?.ToDateTimeUtc(),
            AppliedAtUtc = null,
            CreatedPunchId = null,
        };
        correction.ContentSha256 = canonical.Sha256(CorrectionLedger.Content(correction, note.Commitment));
        var first = new PunchCorrectionEvent
        {
            Id = Guid.CreateVersion7(timeProvider.GetUtcNow()),
            CorrectionId = id,
            EmployeeId = employee,
            EventType = start.Event.ToString(),
            FromStatus = null,
            ToStatus = start.Status.ToString(),
            ActorRole = CorrectionVocabulary.ProposerRole,
            ContentSha256 = correction.ContentSha256,
            RecordedAtUtc = counter.RecordedAt,
            ActorUserId = counter.Proposer,
            ActorKind = PunchVocabulary.UserActor,
            OnBehalfOfUserId = null,
        };

        // 05 §5.5: the entry first, so the event carries its seq; the note, the entry, the correction, its event and the view commit together or not at all.
        var entry = await ledger.AppendAsync(
            new LedgerFact(employee, counter.EmployerId, LedgerEntryTypes.CorrectionProposed, first.Id, CorrectionLedger.ProposedBody(correction, note.Commitment)),
            cancellationToken).ConfigureAwait(false);
        first.LedgerSeq = entry.Seq;
        context.PunchNotes.Add(note);
        context.PunchCorrections.Add(correction);
        context.PunchCorrectionEvents.Add(first);
        if (change.TargetPunchId is { } punch)
        {
            var view = await context.PunchViews.SingleAsync(row => row.PunchId == punch, cancellationToken).ConfigureAwait(false);
            view.OpenCorrectionId = id;
            view.UpdatedAtUtc = counter.RecordedAt;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return correction;
    }

    /// <summary>
    /// Where the counterproposals that answer <paramref name="correction"/>, directly or through another counterproposal (RN-187), stand: one still waits
    /// (RN-160), one was agreed or resolved and changed the value in force (RN-162), or none of them did either. The proposal of the employer rejected with a
    /// counterproposal stays <c>Rejected</c> in any case.
    /// </summary>
    public static async Task<CounterProposalLine> LineAsync(TimeTrackingDbContext context, PunchCorrection correction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(correction);

        // A counterproposal keeps the workday of the correction it answers, so its whole line is among the linked corrections of that workday.
        var linked = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.EmployeeId == correction.EmployeeId && row.WorkdayDate == correction.WorkdayDate && row.ParentCorrectionId != null)
            .Select(static row => new { row.Id, row.ParentCorrectionId, row.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var parents = linked.ToDictionary(static row => row.Id, static row => row.ParentCorrectionId);
        var line = CounterProposalLine.None;
        foreach (var row in linked)
        {
            var status = Enum.Parse<CorrectionStatus>(row.Status);
            var state = CorrectionStatuses.IsOpen(status) ? CounterProposalLine.Open
                : CorrectionStatuses.IsApplied(status) ? CounterProposalLine.Applied
                : CounterProposalLine.None;
            if (state == CounterProposalLine.None || !Answers(row.ParentCorrectionId, correction.Id, parents))
            {
                continue;
            }

            if (state == CounterProposalLine.Open)
            {
                return CounterProposalLine.Open;
            }

            line = CounterProposalLine.Applied;
        }

        return line;
    }

    // Whether the line of parents that starts at parent reaches the correction. A parent is always older than its child, so the line ends; the count of
    // linked corrections bounds it all the same.
    private static bool Answers(Guid? parent, Guid correction, Dictionary<Guid, Guid?> parents)
    {
        for (var step = 0; parent is { } id && step <= parents.Count; step++)
        {
            if (id == correction)
            {
                return true;
            }

            parent = parents.GetValueOrDefault(id);
        }

        return false;
    }
}

/// <summary>Where the counterproposals that answer a correction stand (RN-187, see <see cref="CorrectionCounterProposals.LineAsync"/>).</summary>
internal enum CounterProposalLine
{
    /// <summary>None waits nor changed the value in force: rejected, withdrawn, without an answer, or there is none.</summary>
    None,

    /// <summary>One still waits for its answer (RN-160).</summary>
    Open,

    /// <summary>One was agreed or resolved: it changed the value in force (RN-162).</summary>
    Applied,
}
