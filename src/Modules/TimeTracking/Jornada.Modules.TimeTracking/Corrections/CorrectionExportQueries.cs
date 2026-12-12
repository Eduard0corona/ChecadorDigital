using System.Buffers.Text;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The corrections for the package of an authority export (<see cref="ICorrectionExportQueries"/>; BLK-F1-030 part 30e), over the tables of the module in
/// the tenant of the scope (the EF filter and the RLS). Six reads whatever the number of workers, each with its ids as one parameter (<c>OPENJSON</c>):
/// the corrections, their events, the punches they touch with their view, the changes of status that applied an invalidation, the commitments of their
/// notes, and the texts of the two kinds of note REP-028 names (the reason, <c>CorrectionReason</c>, and the justification of a resolution,
/// <c>EmployerResolution</c>). The text of any other note (the answer of the worker, the evidence) is never selected. Nothing is tracked and nothing is
/// written; inside the <c>SNAPSHOT</c> read of the export every read sees the same moment. No text goes to a log or to an exception.
/// </summary>
/// <param name="database">The context of the <c>time</c> schema.</param>
internal sealed class CorrectionExportQueries(TimeTrackingDbContext database) : ICorrectionExportQueries
{
    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<CorrectionForExport>> GetCorrectionsForExportAsync(
        IReadOnlyCollection<EmployeeId> employees,
        DateInterval workdays,
        IReadOnlyCollection<CorrectionStatusCode> statuses,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employees);
        ArgumentNullException.ThrowIfNull(workdays);
        ArgumentNullException.ThrowIfNull(statuses);
        List<EmployeeId> workers = [.. employees.Distinct()];
        if (workers.Count > ICorrectionExportQueries.MaxEmployees)
        {
            throw new ArgumentOutOfRangeException(
                nameof(employees), workers.Count, $"The corrections of an export are read for at most {ICorrectionExportQueries.MaxEmployees} workers at once.");
        }

        List<string> wanted = [.. statuses.Distinct().Select(static status => StatusOf(status).ToString())];
        if (workers.Count == 0 || wanted.Count == 0)
        {
            return [];
        }

        var corrections = await Touching(workers, workdays, wanted).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (corrections.Count == 0)
        {
            return [];
        }

        List<Guid> ids = [.. corrections.Select(static correction => correction.Id)];
        var events = (await database.PunchCorrectionEvents.AsNoTracking()
                .Where(row => EF.Parameter(ids).Contains(row.CorrectionId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(static row => row.CorrectionId);
        var punches = await PunchesAsync(corrections, cancellationToken).ConfigureAwait(false);
        var invalidations = await InvalidationsAsync(corrections, cancellationToken).ConfigureAwait(false);
        var commitments = await CommitmentsAsync(corrections, events, cancellationToken).ConfigureAwait(false);
        var texts = await TextsAsync(corrections, events, cancellationToken).ConfigureAwait(false);

        var order = workers.Select(static (worker, index) => (worker, index)).ToDictionary(static pair => pair.worker, static pair => pair.index);
        return
        [
            .. corrections
                .OrderBy(correction => order[correction.EmployeeId])
                .ThenBy(static correction => correction.WorkdayDate)
                .ThenBy(static correction => correction.ProposedAtUtc)
                .ThenBy(static correction => correction.Id)
                .Select(correction => ToExport(correction, events[correction.Id], punches, invalidations, commitments, texts)),
        ];
    }

    /// <summary>
    /// The corrections of <paramref name="workers"/> in <paramref name="statuses"/> whose workday, or the one a reassignment proposes, falls in
    /// <paramref name="workdays"/>; the ids and the statuses go as one parameter each (<c>OPENJSON</c>).
    /// </summary>
    internal IQueryable<PunchCorrection> Touching(List<EmployeeId> workers, DateInterval workdays, List<string> statuses)
    {
        var from = workdays.Start.ToDateOnly();
        var to = workdays.End.ToDateOnly();
        return database.PunchCorrections.AsNoTracking()
            .Where(row => EF.Parameter(workers).Contains(row.EmployeeId)
                && EF.Parameter(statuses).Contains(row.Status)
                && ((row.WorkdayDate >= from && row.WorkdayDate <= to)
                    || (row.ProposedWorkdayDate != null && row.ProposedWorkdayDate >= from && row.ProposedWorkdayDate <= to)));
    }

    private static CorrectionForExport ToExport(
        PunchCorrection correction,
        IEnumerable<PunchCorrectionEvent> events,
        Dictionary<Guid, CorrectionPunchForExport> punches,
        Dictionary<Guid, long> invalidations,
        Dictionary<Guid, byte[]> commitments,
        Dictionary<Guid, string?> texts)
    {
        var target = correction.TargetPunchId is { } targetId ? Punch(punches, targetId) : null;
        var created = correction.CreatedPunchId is { } createdId ? Punch(punches, createdId) : null;
        long? application = created?.LedgerSeq;
        if (correction.Kind == nameof(CorrectionKind.InvalidatePunch) && correction.AppliedAtUtc is not null)
        {
            application = invalidations.TryGetValue(correction.Id, out var seq)
                ? seq
                : throw new InvalidOperationException("An applied invalidation has its change of status InvalidatedByCorrection: the applier writes both together.");
        }

        return new CorrectionForExport(
            correction.Id,
            correction.EmployeeId,
            LocalDate.FromDateOnly(correction.WorkdayDate),
            correction.Kind,
            correction.Origin,
            CorrectionLedger.CodeOf(Enum.Parse<CorrectionStatus>(correction.Status)),
            correction.ParentCorrectionId,
            correction.ReasonCode,
            Base64Url.EncodeToString(Commitment(commitments, correction.ReasonNoteId)),
            Text(texts, correction.ReasonNoteId),
            correction.ProposedByUserId,
            CorrectionReads.Utc(correction.ProposedAtUtc),
            correction.ResponseDueAtUtc is { } due ? CorrectionReads.Utc(due) : null,
            correction.AppliedAtUtc is { } applied ? CorrectionReads.Utc(applied) : null,
            correction.ProposedPunchType is { } type ? PunchCodes.CodeOf(PunchCodes.TypeOf(type)) : null,
            correction.ProposedOccurredAtUtc is { } at ? CorrectionReads.Utc(at) : null,
            correction.ProposedWorkdayDate is { } date ? LocalDate.FromDateOnly(date) : null,
            target,
            created,
            application,
            [
                .. events.OrderBy(static row => row.LedgerSeq).Select(row => new CorrectionEventForExport(
                    row.Id,
                    row.EventType,
                    row.FromStatus,
                    row.ToStatus,
                    row.ActorRole,
                    row.ActorUserId,
                    row.OnBehalfOfUserId,
                    CorrectionReads.Utc(row.RecordedAtUtc),
                    row.LedgerSeq,
                    Base64Url.EncodeToString(row.ContentSha256),
                    row.NoteId is { } note ? Base64Url.EncodeToString(Commitment(commitments, note)) : null,
                    IsResolution(row)
                        ? Text(texts, row.NoteId ?? throw new InvalidOperationException("A resolution by the employer has its justification (RN-164)."))
                        : null,
                    row.EvidenceNoteId is { } evidence ? Base64Url.EncodeToString(Commitment(commitments, evidence)) : null)),
            ]);
    }

    // The punches the corrections correct or created, each with its view: a punch with a view is canonical (CK_Punch_Canonical).
    private async Task<Dictionary<Guid, CorrectionPunchForExport>> PunchesAsync(List<PunchCorrection> corrections, CancellationToken cancellationToken)
    {
        List<Guid> ids =
        [
            .. corrections.SelectMany(static correction => new[] { correction.TargetPunchId, correction.CreatedPunchId }).OfType<Guid>().Distinct(),
        ];
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await (
                from punch in database.Punches.AsNoTracking()
                join view in database.PunchViews.AsNoTracking() on punch.Id equals view.PunchId
                where EF.Parameter(ids).Contains(punch.Id)
                select new PunchColumns
                {
                    PunchId = punch.Id,
                    Folio = punch.Folio,
                    EmployerId = punch.EmployerId,
                    WorkSiteId = punch.WorkSiteId,
                    ReferenceTimeZone = punch.ReferenceTimeZone,
                    LedgerSeq = punch.LedgerSeq,
                    PunchType = punch.PunchType,
                    OriginalOccurredAtUtc = view.OriginalOccurredAtUtc,
                    EffectivePunchType = view.EffectivePunchType,
                    EffectiveOccurredAtUtc = view.EffectiveOccurredAtUtc,
                    CurrentStatus = view.CurrentStatus,
                    WorkdayDate = view.WorkdayDate,
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.ToDictionary(static row => row.PunchId, static row => row.ToPunch());
    }

    // The seq of the change of status that applied each applied invalidation (RN-180 InvalidatedByCorrection, its ReferenceId the correction).
    private async Task<Dictionary<Guid, long>> InvalidationsAsync(List<PunchCorrection> corrections, CancellationToken cancellationToken)
    {
        List<Guid> ids =
        [
            .. corrections
                .Where(static correction => correction.Kind == nameof(CorrectionKind.InvalidatePunch) && correction.AppliedAtUtc is not null)
                .Select(static correction => correction.Id),
        ];
        if (ids.Count == 0)
        {
            return [];
        }

        var reason = nameof(PunchStatusChangeReason.InvalidatedByCorrection);
        var rows = await database.PunchStatusChanges.AsNoTracking()
            .Where(change => change.Reason == reason && change.ReferenceId != null && EF.Parameter(ids).Contains(change.ReferenceId.Value))
            .Select(static change => new { CorrectionId = change.ReferenceId!.Value, change.LedgerSeq })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.ToDictionary(static row => row.CorrectionId, static row => row.LedgerSeq);
    }

    // The commitments of the reasons and of the notes and evidences of the events: a commitment stays when the retention suppresses the text (06 ENT-PunchNote).
    private async Task<Dictionary<Guid, byte[]>> CommitmentsAsync(
        List<PunchCorrection> corrections, ILookup<Guid, PunchCorrectionEvent> events, CancellationToken cancellationToken)
    {
        List<Guid> ids =
        [
            .. corrections.Select(static correction => correction.ReasonNoteId)
                .Concat(events.SelectMany(static group => group).SelectMany(static row => new[] { row.NoteId, row.EvidenceNoteId }).OfType<Guid>())
                .Distinct(),
        ];
        return await database.PunchNotes.AsNoTracking()
            .Where(note => EF.Parameter(ids).Contains(note.Id))
            .Select(static note => new { note.Id, note.Commitment })
            .ToDictionaryAsync(static note => note.Id, static note => note.Commitment, cancellationToken)
            .ConfigureAwait(false);
    }

    // The texts of the reasons and of the justifications of the resolutions, and only of them: the kind is checked in the query too, so the text of
    // another note never leaves the database. Null when the retention suppressed it (CK_PunchNote_Suppression).
    private async Task<Dictionary<Guid, string?>> TextsAsync(
        List<PunchCorrection> corrections, ILookup<Guid, PunchCorrectionEvent> events, CancellationToken cancellationToken)
    {
        List<Guid> ids =
        [
            .. corrections.Select(static correction => correction.ReasonNoteId)
                .Concat(events.SelectMany(static group => group).Where(IsResolution).Select(static row => row.NoteId).OfType<Guid>())
                .Distinct(),
        ];
        var reason = PunchNoteKinds.CorrectionReason;
        var justification = PunchNoteKinds.EmployerResolution;
        return await database.PunchNotes.AsNoTracking()
            .Where(note => EF.Parameter(ids).Contains(note.Id) && (note.Kind == reason || note.Kind == justification))
            .Select(static note => new { note.Id, note.Text })
            .ToDictionaryAsync(static note => note.Id, static note => note.Text, cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool IsResolution(PunchCorrectionEvent row) => row.EventType == nameof(CorrectionEventType.EmployerResolved);

    private static NoteTextForExport Text(Dictionary<Guid, string?> texts, Guid note) =>
        texts.TryGetValue(note, out var text)
            ? new NoteTextForExport(text)
            : throw new InvalidOperationException("The reason of a correction and the justification of a resolution are notes of their kind in the tenant.");

    private static CorrectionPunchForExport Punch(Dictionary<Guid, CorrectionPunchForExport> punches, Guid id) =>
        punches.TryGetValue(id, out var punch)
            ? punch
            : throw new InvalidOperationException("The punch of a correction is a canonical punch of the tenant, with its view.");

    private static byte[] Commitment(Dictionary<Guid, byte[]> commitments, Guid note) =>
        commitments.TryGetValue(note, out var commitment)
            ? commitment
            : throw new InvalidOperationException("A note of a correction is a note of the tenant: the reason, the comment and the evidence are saved with it.");

    private static CorrectionStatus StatusOf(CorrectionStatusCode status) => status switch
    {
        CorrectionStatusCode.PendingEmployee => CorrectionStatus.PendingEmployee,
        CorrectionStatusCode.PendingApproval => CorrectionStatus.PendingApproval,
        CorrectionStatusCode.Accepted => CorrectionStatus.Accepted,
        CorrectionStatusCode.Rejected => CorrectionStatus.Rejected,
        CorrectionStatusCode.NoResponse => CorrectionStatus.NoResponse,
        CorrectionStatusCode.EmployerResolved => CorrectionStatus.EmployerResolved,
        CorrectionStatusCode.Withdrawn => CorrectionStatus.Withdrawn,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "A status of RN-187."),
    };

    /// <summary>The columns of a punch a correction touches, with its view.</summary>
    private sealed class PunchColumns
    {
        public required Guid PunchId { get; init; }

        public required string? Folio { get; init; }

        public required Guid? EmployerId { get; init; }

        public required Guid? WorkSiteId { get; init; }

        public required string? ReferenceTimeZone { get; init; }

        public required long? LedgerSeq { get; init; }

        public required string PunchType { get; init; }

        public required DateTime OriginalOccurredAtUtc { get; init; }

        public required string EffectivePunchType { get; init; }

        public required DateTime EffectiveOccurredAtUtc { get; init; }

        public required string CurrentStatus { get; init; }

        public required DateOnly? WorkdayDate { get; init; }

        // A punch with a view is canonical (CK_Punch_Canonical): its folio, relation, zone and seq are all filled.
        public CorrectionPunchForExport ToPunch() => new(
            PunchId,
            Folio ?? throw NotCanonical(),
            EmployerId ?? throw NotCanonical(),
            WorkSiteId ?? throw NotCanonical(),
            ReferenceTimeZone ?? throw NotCanonical(),
            LedgerSeq ?? throw NotCanonical(),
            PunchCodes.CodeOf(PunchCodes.TypeOf(PunchType)),
            CorrectionReads.Utc(OriginalOccurredAtUtc),
            PunchCodes.CodeOf(PunchCodes.TypeOf(EffectivePunchType)),
            CorrectionReads.Utc(EffectiveOccurredAtUtc),
            PunchCodes.CodeOf(Enum.Parse<PunchStatus>(CurrentStatus)),
            WorkdayDate is { } date ? LocalDate.FromDateOnly(date) : null);

        private static InvalidOperationException NotCanonical() =>
            new("Only a canonical punch has a view: CK_Punch_Canonical makes its columns all filled.");
    }
}
