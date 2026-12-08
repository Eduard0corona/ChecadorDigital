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
    /// Where the rest of the line of <paramref name="correction"/> stands (RN-187): the corrections it descends from and the counterproposals that answer
    /// it, directly or through another counterproposal. One still waits (RN-160); one was agreed or resolved and changed the value in force (RN-162); a
    /// later one, of the employer or of an approver, was rejected or not answered and waits for HR in its place; or none of them is in any of those states.
    /// The proposal of the employer rejected with a counterproposal stays <c>Rejected</c> in any case.
    /// </summary>
    public static async Task<CounterProposalLine> LineAsync(TimeTrackingDbContext context, PunchCorrection correction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(correction);

        // A counterproposal keeps the workday of the correction it answers, so the whole line is among the corrections of that workday of the worker.
        var day = await context.PunchCorrections.AsNoTracking()
            .Where(row => row.EmployeeId == correction.EmployeeId && row.WorkdayDate == correction.WorkdayDate)
            .Select(static row => new { row.Id, row.ParentCorrectionId, row.Status, row.Origin })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var parents = day.ToDictionary(static row => row.Id, static row => row.ParentCorrectionId);
        var earlier = Ancestors(correction.ParentCorrectionId, parents);
        var line = CounterProposalLine.None;
        foreach (var row in day)
        {
            var later = Answers(row.ParentCorrectionId, correction.Id, parents);
            if (!later && !earlier.Contains(row.Id))
            {
                continue;
            }

            var status = Enum.Parse<CorrectionStatus>(row.Status);
            if (CorrectionStatuses.IsOpen(status))
            {
                return CounterProposalLine.Open;
            }

            if (CorrectionStatuses.IsApplied(status))
            {
                line = CounterProposalLine.Applied;
            }
            else if (later && line == CounterProposalLine.None && AwaitsResolution(status, Enum.Parse<CorrectionOrigin>(row.Origin)))
            {
                line = CounterProposalLine.Later;
            }
        }

        return line;
    }

    // Whether HR could resolve the correction (RN-164): of the employer or of an approver, rejected or not answered.
    private static bool AwaitsResolution(CorrectionStatus status, CorrectionOrigin origin) =>
        CorrectionMachine.Decide(status, origin, CorrectionAction.Resolve, CorrectionActors.Hr).Verdict == CorrectionVerdict.Allowed;

    // The corrections the line of parents that starts at parent goes through. A parent is always older than its child, so the line ends; the count of
    // corrections of the workday bounds it all the same.
    private static HashSet<Guid> Ancestors(Guid? parent, Dictionary<Guid, Guid?> parents)
    {
        var found = new HashSet<Guid>();
        for (var step = 0; parent is { } id && step <= parents.Count && found.Add(id); step++)
        {
            parent = parents.GetValueOrDefault(id);
        }

        return found;
    }

    // Whether the line of parents that starts at parent reaches the correction. A parent is always older than its child, so the line ends; the count of
    // corrections of the workday bounds it all the same.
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

/// <summary>Where the rest of the line of a correction stands (RN-187, see <see cref="CorrectionCounterProposals.LineAsync"/>).</summary>
internal enum CounterProposalLine
{
    /// <summary>
    /// None waits, changed the value in force or waits for HR in its place: withdrawn, a request rejected by its approver, an earlier proposal rejected or
    /// without an answer, or there is none.
    /// </summary>
    None,

    /// <summary>One still waits for its answer (RN-160).</summary>
    Open,

    /// <summary>One was agreed or resolved: it changed the value in force (RN-162).</summary>
    Applied,

    /// <summary>A later counterproposal, of the employer or of an approver, was rejected or not answered: HR resolves that one or withdraws it (RN-164).</summary>
    Later,
}
