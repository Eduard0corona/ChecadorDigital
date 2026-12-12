using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Contracts;

/// <summary>
/// The corrections as the package for the authority writes them (04 REP-028 <c>datos/correcciones.csv</c>, RN-164, RN-165, RF-COR-005 CA2, RF-COR-007;
/// BLK-F1-030 part 30e): read only, in the tenant of the scope (row-level security and the filter of EF), inside the <c>SNAPSHOT</c> read of the export when
/// there is one, with identifiers, codes of the catalogue, instants, commitments and the two texts REP-028 names: the reason of the correction and the
/// justification of a resolution by the employer. The other texts (the answer of the worker, the evidence described in words) are not read: REP-028 asks
/// for the hash of the evidence and keeps free comments out by default, and the chain proves them through their commitments (05 §5.3).
/// </summary>
public interface ICorrectionExportQueries
{
    /// <summary>The most workers of one call of <see cref="GetCorrectionsForExportAsync"/>: a page of the population of the export (07 <c>Limit</c>, 200).</summary>
    public const int MaxEmployees = 200;

    /// <summary>
    /// The corrections of <paramref name="employees"/> that touch <paramref name="workdays"/> (the workday they correct, or the one a
    /// <c>ReassignWorkdayDate</c> proposes, falls in it) and whose status is one of <paramref name="statuses"/>, each with what REP-028 writes of it: the
    /// punch it corrects as it was recorded and as it is in force, the punch an applied <c>AddPunch</c> created, its proposed values, its reason, its author,
    /// its dates and every event of its life (RF-COR-007) with the <c>seq</c> of its entry in the chain of the worker; and the <c>seq</c> of the entry that
    /// applied it when it is not one of its events (the <c>PunchRecorded</c> of the punch an <c>AddPunch</c> created, the <c>PunchStatusChanged</c> of an
    /// <c>InvalidatePunch</c>). Every <c>seq</c> is one of the chain of the worker in this tenant, at most its head at the moment of the read.
    /// </summary>
    /// <param name="employees">The workers, at most <see cref="MaxEmployees"/> distinct ones, in the order the corrections are given; an id repeated counts
    /// once, and one that is not a worker of the tenant has none.</param>
    /// <param name="workdays">The workday dates, both ends included.</param>
    /// <param name="statuses">The statuses to read (RN-187); none reads nothing.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>
    /// The corrections, by the order of their worker in <paramref name="employees"/>, then by the workday they correct, when they were proposed and their
    /// id; the events of each one by their <c>seq</c>. A handful of reads whatever the number of workers, each with the ids as one parameter.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">More than <see cref="MaxEmployees"/> distinct workers.</exception>
    ValueTask<IReadOnlyList<CorrectionForExport>> GetCorrectionsForExportAsync(
        IReadOnlyCollection<EmployeeId> employees,
        DateInterval workdays,
        IReadOnlyCollection<CorrectionStatusCode> statuses,
        CancellationToken cancellationToken);
}

/// <summary>A correction as the package for the authority writes it (06 ENT-PunchCorrection; 04 REP-028).</summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="Employee">The worker whose record it corrects.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="Kind">What it changes (06 <c>Kind</c>): <c>AddPunch</c>, <c>ChangeTime</c>, <c>ChangeType</c>, <c>InvalidatePunch</c> or
/// <c>ReassignWorkdayDate</c>.</param>
/// <param name="Origin">Who started it (06 <c>Origin</c>, RN-161): <c>Employee</c>, <c>Manager</c>, <c>Hr</c> or <c>Objection</c>.</param>
/// <param name="Status">Its status (RN-187).</param>
/// <param name="ParentCorrectionId">The correction it counterproposes or corrects (RN-160), if any.</param>
/// <param name="ReasonCode">Its reason of the catalogue (06 <c>ReasonCode</c>).</param>
/// <param name="ReasonCommitment">The commitment of the text of its reason, in base64url without padding, as its entry <c>CorrectionProposed</c> carries it
/// (<c>reasonCommitment</c>).</param>
/// <param name="Reason">The text of its reason (06 ENT-PunchNote of kind <c>CorrectionReason</c>), or that the retention suppressed it.</param>
/// <param name="ProposedBy">The person who proposed or requested it.</param>
/// <param name="ProposedAt">When, by the trusted clock of the server.</param>
/// <param name="ResponseDueAt">Until when the worker may answer (RN-163); null when no time counts.</param>
/// <param name="AppliedAt">When it changed the value in force (RN-162); null while it has not.</param>
/// <param name="ProposedType">The proposed type (<c>AddPunch</c>, <c>ChangeType</c>); null otherwise.</param>
/// <param name="ProposedOccurredAt">The proposed time (<c>AddPunch</c>, <c>ChangeTime</c>); null otherwise.</param>
/// <param name="ProposedWorkdayDate">The proposed workday (<c>ReassignWorkdayDate</c>); null otherwise.</param>
/// <param name="Target">The punch it corrects; null for an <c>AddPunch</c>.</param>
/// <param name="Created">The punch of channel <c>Correction</c> an applied <c>AddPunch</c> created; null otherwise.</param>
/// <param name="ApplicationSeq">
/// The <c>seq</c> of the entry that applied it besides its own events: the <c>PunchRecorded</c> of <paramref name="Created"/>, or the
/// <c>PunchStatusChanged</c> of an applied <c>InvalidatePunch</c>; null otherwise (a change of time, of type or of workday is applied by the event that
/// accepts or resolves it).
/// </param>
/// <param name="Events">Every step of its life, by <c>seq</c>; the first one is its proposal or its request.</param>
public sealed record CorrectionForExport(
    Guid CorrectionId,
    EmployeeId Employee,
    LocalDate WorkdayDate,
    string Kind,
    string Origin,
    CorrectionStatusCode Status,
    Guid? ParentCorrectionId,
    string ReasonCode,
    string ReasonCommitment,
    NoteTextForExport Reason,
    UserId ProposedBy,
    Instant ProposedAt,
    Instant? ResponseDueAt,
    Instant? AppliedAt,
    PunchTypeCode? ProposedType,
    Instant? ProposedOccurredAt,
    LocalDate? ProposedWorkdayDate,
    CorrectionPunchForExport? Target,
    CorrectionPunchForExport? Created,
    long? ApplicationSeq,
    IReadOnlyList<CorrectionEventForExport> Events);

/// <summary>A punch a correction touches: as it was recorded, which never changes (P-1), and as it is in force (06 ENT-PunchView, RN-162).</summary>
/// <param name="PunchId">The punch.</param>
/// <param name="Folio">Its readable folio (RF-MAR-012).</param>
/// <param name="EmployerId">The employer of the relation it was recorded under.</param>
/// <param name="WorkSiteId">The work site of the assignment it was recorded under.</param>
/// <param name="ReferenceTimeZone">The IANA reference zone of its workday (Z7).</param>
/// <param name="LedgerSeq">The <c>seq</c> of its entry <c>PunchRecorded</c> in the chain of the worker.</param>
/// <param name="RecordedType">Its type as it was recorded.</param>
/// <param name="RecordedAt">Its official time as it was recorded (RN-007).</param>
/// <param name="Type">Its type in force.</param>
/// <param name="At">Its time in force.</param>
/// <param name="Status">Its status in force (RN-180).</param>
/// <param name="WorkdayDate">The workday it belongs to in force, once the calculation assigned it or a <c>ReassignWorkdayDate</c> gave it one.</param>
public sealed record CorrectionPunchForExport(
    Guid PunchId,
    string Folio,
    Guid EmployerId,
    Guid WorkSiteId,
    string ReferenceTimeZone,
    long LedgerSeq,
    PunchTypeCode RecordedType,
    Instant RecordedAt,
    PunchTypeCode Type,
    Instant At,
    PunchStatusCode Status,
    LocalDate? WorkdayDate);

/// <summary>A step in the life of a correction (06 ENT-PunchCorrectionEvent), as RF-COR-007 and REP-028 show it.</summary>
/// <param name="EventId">The step; also the <c>source</c> of its entry in the chain.</param>
/// <param name="EventType">What happened (06 <c>EventType</c>), such as <c>Proposed</c>, <c>Accepted</c> or <c>EmployerResolved</c>.</param>
/// <param name="FromStatus">The status before it; null for the first step.</param>
/// <param name="ToStatus">The status after it.</param>
/// <param name="ActorRole">The part the actor played (06 <c>ActorRole</c>): <c>Proposer</c>, <c>AffectedEmployee</c>, <c>Approver</c>, <c>Hr</c> or
/// <c>System</c>.</param>
/// <param name="Actor">The person who acted; null when the system did.</param>
/// <param name="OnBehalfOf">The person the actor acted for, under a delegation; null otherwise.</param>
/// <param name="RecordedAt">When, by the trusted clock of the server.</param>
/// <param name="LedgerSeq">The <c>seq</c> of its entry in the chain of the worker (<c>CorrectionProposed</c>, <c>CorrectionResponded</c> or
/// <c>CorrectionResolved</c>, 06 §5.3).</param>
/// <param name="ContentSha256">The SHA-256 of the content the actor saw (RN-161), in base64url without padding.</param>
/// <param name="NoteCommitment">The commitment of its note (the comment of a rejection, the justification of a resolution), in base64url without padding;
/// null without one.</param>
/// <param name="Justification">The text of the justification of a resolution by the employer (06 ENT-PunchNote of kind <c>EmployerResolution</c>, RN-164),
/// or that the retention suppressed it; null for every other step, whose note (the answer of the worker) is not read.</param>
/// <param name="EvidenceCommitment">The commitment of the evidence of a resolution described in words (<c>PA-019-2</c>, until the attachments of
/// BLK-F2-010), in base64url without padding; null for every other step. Never the text.</param>
public sealed record CorrectionEventForExport(
    Guid EventId,
    string EventType,
    string? FromStatus,
    string ToStatus,
    string ActorRole,
    UserId? Actor,
    UserId? OnBehalfOf,
    Instant RecordedAt,
    long LedgerSeq,
    string ContentSha256,
    string? NoteCommitment,
    NoteTextForExport? Justification,
    string? EvidenceCommitment);

/// <summary>
/// The text of a note the package for the authority carries (06 ENT-PunchNote): as it was written, or null once the retention suppressed it (PRV-035);
/// the commitment of the note stays in the chain either way. A note never has an empty text (<c>CK_PunchNote_Text</c>), and its text is null exactly when
/// it was suppressed (<c>CK_PunchNote_Suppression</c>).
/// </summary>
/// <param name="Text">The text; null when it was suppressed.</param>
public sealed record NoteTextForExport(string? Text)
{
    /// <summary>Whether the retention suppressed the text.</summary>
    public bool Suppressed => Text is null;
}
