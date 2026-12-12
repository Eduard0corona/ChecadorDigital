using System.Buffers.Text;
using System.Text.Json.Nodes;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// What a correction writes in the chain of its worker (06 §5.3) and the canonical content its <c>ContentSha256</c> seals (RN-161): ids as UUIDs, instants
/// in the form of 07 (<c>2027-01-15T00:05:00.000Z</c>), days as <c>2027-01-14</c> and hashes and commitments in base64url without padding (05 §5.3). Never
/// the text of the reason, only its commitment.
/// </summary>
internal static class CorrectionLedger
{
    /// <summary>The version of the canonical content of a correction: a change of its members takes a new one.</summary>
    public const int ContentVersion = 1;

    /// <summary>
    /// The canonical content of <paramref name="correction"/>: what the worker accepts or rejects (RN-161: "hash del contenido aceptado"; 06
    /// <c>ContentSha256</c>: "hash canónico de lo propuesto"). Its SHA-256 over JCS is the <c>ContentSha256</c> of the row, of its first event and of its
    /// entry <c>CorrectionProposed</c>.
    /// </summary>
    /// <param name="correction">The row, with its content filled in.</param>
    /// <param name="reasonCommitment">The commitment of the text of its reason (<see cref="PunchNote.Commitment"/>).</param>
    /// <remarks>
    /// <c>SUPUESTO:</c> the content is the correction itself (its id, worker, workday, kind, punch, proposed values, reason and its commitment, origin and
    /// author), not the value in force of the punch: the id of the punch names the original, which never changes (P-1), and the id of the correction ties an
    /// acceptance to this proposal and no other with the same values. The text of the reason enters through its commitment, salted, so the hash proves the
    /// text without letting it be guessed once the note is suppressed.
    /// </remarks>
    public static JsonObject Content(PunchCorrection correction, byte[] reasonCommitment)
    {
        ArgumentNullException.ThrowIfNull(correction);
        ArgumentNullException.ThrowIfNull(reasonCommitment);
        return new JsonObject
        {
            ["v"] = ContentVersion,
            ["correctionId"] = correction.Id.ToString("D"),
            ["employeeId"] = correction.EmployeeId.Value.ToString("D"),
            ["workdayDate"] = Day(correction.WorkdayDate),
            ["kind"] = correction.Kind,
            ["targetPunchId"] = correction.TargetPunchId?.ToString("D"),
            ["proposed"] = Proposed(correction),
            ["reasonCode"] = correction.ReasonCode,
            ["reasonCommitment"] = Base64Url.EncodeToString(reasonCommitment),
            ["origin"] = correction.Origin,
            ["proposedBy"] = correction.ProposedByUserId.Value.ToString("D"),
            ["parentCorrectionId"] = correction.ParentCorrectionId?.ToString("D"),
        };
    }

    /// <summary>
    /// The body of <c>CorrectionProposed</c> (06 §5.3): <c>correctionId</c>, <c>kind</c>, <c>targetPunchId</c>, <c>proposed {punchType, occurredAt,
    /// workdayDate}</c>, <c>reasonCode</c>, <c>reasonCommitment</c>, <c>origin</c>, <c>proposedBy</c>, <c>parentCorrectionId</c> and <c>contentSha256</c>.
    /// </summary>
    /// <param name="correction">The row, with its <c>ContentSha256</c>.</param>
    /// <param name="reasonCommitment">The commitment of the text of its reason.</param>
    public static JsonObject ProposedBody(PunchCorrection correction, byte[] reasonCommitment)
    {
        ArgumentNullException.ThrowIfNull(correction);
        ArgumentNullException.ThrowIfNull(reasonCommitment);
        return new JsonObject
        {
            ["correctionId"] = correction.Id.ToString("D"),
            ["kind"] = correction.Kind,
            ["targetPunchId"] = correction.TargetPunchId?.ToString("D"),
            ["proposed"] = Proposed(correction),
            ["reasonCode"] = correction.ReasonCode,
            ["reasonCommitment"] = Base64Url.EncodeToString(reasonCommitment),
            ["origin"] = correction.Origin,
            ["proposedBy"] = correction.ProposedByUserId.Value.ToString("D"),
            ["parentCorrectionId"] = correction.ParentCorrectionId?.ToString("D"),
            ["contentSha256"] = Base64Url.EncodeToString(correction.ContentSha256),
        };
    }

    /// <summary>
    /// The body of <c>CorrectionResponded</c> (06 §5.3), read from the event: <c>correctionId</c>, <c>event</c>, <c>actorRole</c>, <c>actor</c>,
    /// <c>contentSha256</c>, <c>deviceId</c>, <c>ipCommitment</c>, <c>reauthAt</c> and <c>noteCommitment</c>.
    /// </summary>
    /// <param name="correctionEvent">The event of a person who answered the correction.</param>
    /// <param name="noteCommitment">The commitment of its note; null when it has none.</param>
    public static JsonObject RespondedBody(PunchCorrectionEvent correctionEvent, byte[]? noteCommitment)
    {
        ArgumentNullException.ThrowIfNull(correctionEvent);
        if ((correctionEvent.NoteId is null) != (noteCommitment is null))
        {
            throw new ArgumentException("An event with a note carries the commitment of that note, and one without a note carries none.", nameof(noteCommitment));
        }

        return new JsonObject
        {
            ["correctionId"] = correctionEvent.CorrectionId.ToString("D"),
            ["event"] = correctionEvent.EventType,
            ["actorRole"] = correctionEvent.ActorRole,
            ["actor"] = correctionEvent.ActorUserId?.Value.ToString("D"),
            ["contentSha256"] = Base64Url.EncodeToString(correctionEvent.ContentSha256),
            ["deviceId"] = correctionEvent.DeviceId?.ToString("D"),
            ["ipCommitment"] = correctionEvent.IpCommitment is { } address ? Base64Url.EncodeToString(address) : null,
            ["reauthAt"] = correctionEvent.ReauthAtUtc is { } reauth ? Instant(reauth) : null,
            ["noteCommitment"] = noteCommitment is null ? null : Base64Url.EncodeToString(noteCommitment),
        };
    }

    /// <summary>
    /// The body of <c>CorrectionResolved</c> (06 §5.3), read from the event <c>EmployerResolved</c>: <c>correctionId</c>, <c>resolution</c>,
    /// <c>resolvedBy</c>, <c>justificationCommitment</c>, <c>evidenceSha256</c> and <c>appliedPunchId</c>; and <c>evidenceCommitment</c>, the commitment of
    /// the evidence described in words.
    /// </summary>
    /// <param name="correctionEvent">The event <c>EmployerResolved</c>, with its note and its evidence.</param>
    /// <param name="justificationCommitment">The commitment of the note of its justification.</param>
    /// <param name="evidenceCommitment">The commitment of the note of its evidence; null when the evidence is an attachment.</param>
    /// <param name="appliedPunchId">The punch whose value in force it changes, or the one an <c>AddPunch</c> created.</param>
    /// <remarks>
    /// <c>SUPUESTO:</c> until the attachments of BLK-F2-010 the evidence is a text (decision <c>PA-019-2</c> of the owner): <c>evidenceSha256</c>, the hash of
    /// an attachment, is null, and the text enters through its commitment, salted as every note, so the chain proves it without letting it be guessed once
    /// it is suppressed. <c>evidenceCommitment</c> is not in the table of 06 §5.3: the change is proposed in the note of BLK-F1-019 (part 19g). The body is
    /// canonicalized as any other (JCS), so a new member changes no rule of <c>jornada-ledger/v1</c>. The address and the recent authentication of HR stay
    /// in the event (<c>IpCommitment</c>, <c>ReauthAtUtc</c>), which is append-only, as 06 §5.3 leaves them out of this body.
    /// </remarks>
    public static JsonObject ResolvedBody(PunchCorrectionEvent correctionEvent, byte[] justificationCommitment, byte[]? evidenceCommitment, Guid appliedPunchId)
    {
        ArgumentNullException.ThrowIfNull(correctionEvent);
        ArgumentNullException.ThrowIfNull(justificationCommitment);
        if (correctionEvent.EventType != nameof(CorrectionEventType.EmployerResolved) || correctionEvent.NoteId is null)
        {
            throw new ArgumentException("A resolution is the event EmployerResolved with the note of its justification.", nameof(correctionEvent));
        }

        if ((correctionEvent.EvidenceNoteId is null) != (evidenceCommitment is null))
        {
            throw new ArgumentException("A resolution with its evidence in a note carries the commitment of that note, and one without carries none.", nameof(evidenceCommitment));
        }

        return new JsonObject
        {
            ["correctionId"] = correctionEvent.CorrectionId.ToString("D"),
            ["resolution"] = correctionEvent.ToStatus,
            ["resolvedBy"] = correctionEvent.ActorUserId?.Value.ToString("D"),
            ["justificationCommitment"] = Base64Url.EncodeToString(justificationCommitment),
            ["evidenceSha256"] = null,
            ["evidenceCommitment"] = evidenceCommitment is null ? null : Base64Url.EncodeToString(evidenceCommitment),
            ["appliedPunchId"] = appliedPunchId.ToString("D"),
        };
    }

    /// <summary>The status of the events of integration (07 §5.2).</summary>
    public static CorrectionStatusCode CodeOf(CorrectionStatus status) => status switch
    {
        CorrectionStatus.PendingEmployee => CorrectionStatusCode.PendingEmployee,
        CorrectionStatus.PendingApproval => CorrectionStatusCode.PendingApproval,
        CorrectionStatus.Accepted => CorrectionStatusCode.Accepted,
        CorrectionStatus.Rejected => CorrectionStatusCode.Rejected,
        CorrectionStatus.NoResponse => CorrectionStatusCode.NoResponse,
        CorrectionStatus.EmployerResolved => CorrectionStatusCode.EmployerResolved,
        CorrectionStatus.Withdrawn => CorrectionStatusCode.Withdrawn,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "A status of RN-187."),
    };

    private static JsonObject Proposed(PunchCorrection correction) => new()
    {
        ["punchType"] = correction.ProposedPunchType,
        ["occurredAt"] = correction.ProposedOccurredAtUtc is { } at ? Instant(at) : null,
        ["workdayDate"] = correction.ProposedWorkdayDate is { } date ? Day(date) : null,
    };

    private static string Instant(DateTime utc) => PunchViews.InstantText.Format(NodaTime.Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    private static string Day(DateOnly date) => LocalDate.FromDateOnly(date).ToString("uuuu'-'MM'-'dd", System.Globalization.CultureInfo.InvariantCulture);
}
