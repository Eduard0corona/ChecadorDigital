using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>time</c> (BLK-F1-033 part 33i-1b-1; 08 §4.10: the access to the record of the workday "Procede:
/// extracto JSON + PDF con folios y hashes"): every column of the row as it is stored, except what is not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: who recorded a punch or made an event of the chain (<c>RecordedByUserId</c>, <c>ActorUserId</c>, <c>OnBehalfOfUserId</c>: a user, often
/// of another person, a supervisor, a reviewer or a delegate; <see cref="DataCategory.Audit"/>, §2, part 33i-1e); the tenant and the id of the titular,
/// which the package names; the version of a row (<c>RowVersion</c>). Whether a person or the system made an event (<c>actorKind</c>) is delivered: it says
/// whether a human reviewed the punch (LFPDPPP; 08 §4.6), not who. The structure of the tenant around the titular (employer, work site, allowed range of
/// addresses, version of a geofence) goes by its id only, as in part 33i-1c-1.
/// </para>
/// <para>
/// The score of a punch and the greatest severity of its signals (RN-143: <c>InitialRiskScore</c>, <c>RiskScore</c>, <c>MaxSeverity</c>) are withheld, and
/// the record says so (<c>riskWithheld</c>, on a punch true only when it has a score): 08 §4.6 lets the worker see that a punch is under review and the category of its reason, "sin detalles de la
/// heurística", and the score of each punch, read over many, gives away the weights. Its status and the category of its reason are delivered. Whether the
/// access delivers them is the open question 50 of the note; withholding them can be undone, delivering them cannot.
/// </para>
/// <para>
/// Each value is the stored one: the instants in UTC to the millisecond, the clock of the device as the client sent it, with its offset (RFC 3339, as the
/// receipt and the chain write it), the whole numbers as whole numbers, the ids as ids, the hashes and commitments as their lower-case hexadecimal text,
/// and the results of the methods as their JSON text, which holds no coordinate (06 ENT-Punch). The time of a punch is never delivered alone: its source
/// and the status of its evidence go with it (RN-007: <c>ServerObserved</c>, or <c>UnanchoredEstimate</c> for a time agreed in a correction, which is never
/// certified), and the package derives nothing from them. Nothing of it reaches a log.
/// </para>
/// <para>
/// What another person wrote or brought is withheld, and the record says so (part 33i-1b-2): the text of a note that is neither the titular's nor addressed to
/// them by the norm (<c>textWithheld</c>), the device, the commitment of the address and the reauthentication of another actor in an event of a correction
/// (<c>actorEvidenceWithheld</c>), and the signal, severity, weight and detail of a risk signal (<c>riskWithheld</c>). The salt of a note is never
/// delivered: it is the secret of its commitment.
/// </para>
/// </remarks>
internal static class TimeTrackingAccess
{
    // The notes whose text is the titular's (D30: theirs) or addressed to them by the norm (RN-160, RN-161, RN-164, RN-187): the comment of their punch,
    // their annotation, the reason of a correction of their record (committed in the content they accept), the answer to a correction (their own rejection,
    // or the answer of the approver to their request) and the justification of HR, which RN-164 notifies to them. Every other kind is withheld.
    private static readonly HashSet<string> DeliveredNoteKinds = new(StringComparer.Ordinal)
    {
        PunchNoteKinds.PunchComment,
        PunchNoteKinds.PunchAnnotation,
        PunchNoteKinds.CorrectionReason,
        PunchNoteKinds.CorrectionResponse,
        PunchNoteKinds.EmployerResolution,
    };

    private static readonly string TitularRole = nameof(CorrectionActors.AffectedEmployee);

    /// <summary>
    /// A punch of the titular (06 ENT-Punch), by its id, whatever its status (D18): its type, channel and time with the evidence of that time (RN-007), its
    /// folio, the context of the day, its verification, its initial status (RN-144) with its score withheld (RN-143, 08 §4.6), its place in the chain with the hash of its envelope
    /// and its commitments, what the location left (municipality, result and distance of the geofence) and the correction that created it, if any.
    /// </summary>
    public static PersonalDataRecord Record(Punch row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("employerId", PersonalDataValue.Id(row.EmployerId)),
            ("workSiteId", PersonalDataValue.Id(row.WorkSiteId)),
            ("clientPunchId", PersonalDataValue.Id(row.ClientPunchId)),
            ("punchType", PersonalDataValue.Text(row.PunchType)),
            ("breakType", PersonalDataValue.Text(row.BreakType)),
            ("channel", PersonalDataValue.Text(row.Channel)),
            ("capturedOffline", PersonalDataValue.Boolean(row.CapturedOffline)),
            ("trustedOccurredAt", Utc(row.TrustedOccurredAtUtc)),
            ("trustedTimeSource", PersonalDataValue.Text(row.TrustedTimeSource)),
            ("timeEvidenceStatus", PersonalDataValue.Text(row.TimeEvidenceStatus)),
            ("receivedAt", Utc(row.ReceivedAtUtc)),
            ("deviceWallClock", PersonalDataValue.Text(row.DeviceWallClock is { } clock ? RecordPunchValidator.FormatWallClock(clock) : null)),
            ("clockSkewSeconds", Number(row.ClockSkewSeconds)),
            ("syncDelaySeconds", Number(row.SyncDelaySeconds)),
            ("captureTimeZone", PersonalDataValue.Text(row.CaptureTimeZone)),
            ("isCaptureTimeZoneInferred", Flag(row.IsCaptureTimeZoneInferred)),
            ("referenceTimeZone", PersonalDataValue.Text(row.ReferenceTimeZone)),
            ("appVersion", PersonalDataValue.Text(row.AppVersion)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("folio", PersonalDataValue.Text(row.Folio)),
            ("workMode", PersonalDataValue.Text(row.WorkMode)),
            ("verificationOutcome", PersonalDataValue.Text(row.VerificationOutcome)),
            ("methodResults", PersonalDataValue.Text(row.MethodResultsJson)),
            ("initialStatus", PersonalDataValue.Text(row.InitialStatus)),
            ("riskWithheld", PersonalDataValue.Boolean(row.InitialRiskScore is not null)),
            ("justificationRequired", Flag(row.JustificationRequired)),
            ("ledgerSeq", Number(row.LedgerSeq)),
            ("envelopeSha256", Hex(row.EnvelopeSha256)),
            ("commentCommitment", Hex(row.CommentCommitment)),
            ("allowedIpRangeId", PersonalDataValue.Id(row.AllowedIpRangeId)),
            ("ipCommitment", Hex(row.IpCommitment)),
            ("locationCommitment", Hex(row.LocationCommitment)),
            ("municipalityCode", PersonalDataValue.Text(row.MunicipalityCode)),
            ("geofenceResult", PersonalDataValue.Text(row.GeofenceResult)),
            ("geofenceDistanceM", Number(row.GeofenceDistanceM)),
            ("geofenceVersionId", PersonalDataValue.Id(row.GeofenceVersionId)),
            ("correctionId", PersonalDataValue.Id(row.CorrectionId))));
    }

    /// <summary>
    /// An attempt of the titular that is not a punch (06 ENT-PunchAttempt, RN-144), by its id: its type, channel and time, why it is not a punch, its place
    /// in the chain with the hash of its envelope, and whether a person, a kiosk or the system sent it.
    /// </summary>
    public static PersonalDataRecord Record(PunchAttempt row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("clientPunchId", PersonalDataValue.Id(row.ClientPunchId)),
            ("punchType", PersonalDataValue.Text(row.PunchType)),
            ("channel", PersonalDataValue.Text(row.Channel)),
            ("trustedOccurredAt", Utc(row.TrustedOccurredAtUtc)),
            ("reason", PersonalDataValue.Text(row.Reason)),
            ("envelopeSha256", Hex(row.EnvelopeSha256)),
            ("ledgerSeq", PersonalDataValue.WholeNumber(row.LedgerSeq)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// An annotation of the titular on one of their punches (06 ENT-PunchAnnotation, D30), by its id: the punch, its note by id with its commitment, and its
    /// place in the chain. The text lives in <c>time.PunchNote</c>, whose handler is of part 33i-1b-2.
    /// </summary>
    public static PersonalDataRecord Record(PunchAnnotation row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("punchId", PersonalDataValue.Id(row.PunchId)),
            ("noteId", PersonalDataValue.Id(row.NoteId)),
            ("commitment", Hex(row.Commitment)),
            ("ledgerSeq", PersonalDataValue.WholeNumber(row.LedgerSeq)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// A change of the status of a punch of the titular (06 ENT-PunchStatusChange, RN-180), by its id: the punch, the statuses before and after, its reason
    /// (a code), what caused it and its note by id, its place in the chain, and whether a person or the system made it. The text of the note is of part
    /// 33i-1b-2; who made it is <see cref="DataCategory.Audit"/>.
    /// </summary>
    public static PersonalDataRecord Record(PunchStatusChange row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("punchId", PersonalDataValue.Id(row.PunchId)),
            ("fromStatus", PersonalDataValue.Text(row.FromStatus)),
            ("toStatus", PersonalDataValue.Text(row.ToStatus)),
            ("reason", PersonalDataValue.Text(row.Reason)),
            ("referenceId", PersonalDataValue.Id(row.ReferenceId)),
            ("noteId", PersonalDataValue.Id(row.NoteId)),
            ("ledgerSeq", PersonalDataValue.WholeNumber(row.LedgerSeq)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// The state of the sequence of the titular (06 ENT-EmployeePunchState), by the id of the worker (one row each): their last punch, its type and time,
    /// where the sequence of RN-022 stands and when the open workday closes without its exit (RN-005).
    /// </summary>
    public static PersonalDataRecord Record(EmployeePunchState row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.EmployeeId.Value.ToString("D"), Fields(
            ("lastPunchId", PersonalDataValue.Id(row.LastPunchId)),
            ("lastPunchType", PersonalDataValue.Text(row.LastPunchType)),
            ("lastTrustedOccurredAt", Utc(row.LastTrustedOccurredAtUtc)),
            ("workState", PersonalDataValue.Text(row.WorkState)),
            ("openWorkdayExpiresAt", Utc(row.OpenWorkdayExpiresAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// The status in force of a punch of the titular (06 ENT-PunchView), by the id of the punch: its original and effective time and type, its workday, its
    /// status with the category of its reason (08 §4.6) with its score and highest severity withheld (RN-143, <c>riskWithheld</c>), whether it was
    /// corrected or is disputed, the correction open on it and whether it has evidence.
    /// </summary>
    public static PersonalDataRecord Record(PunchView row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.PunchId.ToString("D"), Fields(
            ("originalOccurredAt", Utc(row.OriginalOccurredAtUtc)),
            ("effectiveOccurredAt", Utc(row.EffectiveOccurredAtUtc)),
            ("effectivePunchType", PersonalDataValue.Text(row.EffectivePunchType)),
            ("workdayDate", PersonalDataValue.Date(row.WorkdayDate is { } day ? LocalDate.FromDateOnly(day) : null)),
            ("currentStatus", PersonalDataValue.Text(row.CurrentStatus)),
            ("statusReasonCode", PersonalDataValue.Text(row.StatusReasonCode)),
            ("riskWithheld", PersonalDataValue.Boolean(true)),
            ("isCorrected", PersonalDataValue.Boolean(row.IsCorrected)),
            ("isDisputed", PersonalDataValue.Boolean(row.IsDisputed)),
            ("openCorrectionId", PersonalDataValue.Id(row.OpenCorrectionId)),
            ("hasEvidence", PersonalDataValue.Boolean(row.HasEvidence)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// A correction of the record of the titular (06 ENT-PunchCorrection; RN-160, RN-161, RN-187), by its id, whoever proposed it: what it changes (its kind,
    /// the punch it targets, whose original value is that punch in <c>time.Punch</c>, and the proposed type, time and date), the proposed time with the
    /// evidence of that time (RN-007: a time a person declares is an estimate without an anchor, <c>Unverifiable</c> and <c>UnanchoredEstimate</c>, never
    /// certified, as <c>CorrectionApplier</c> records it once applied), its reason (a code, and its note by id), its origin, its place in a chain of
    /// counterproposals, the hash of the content the titular accepts or rejects, its status with its deadline, when it was applied and the punch it created.
    /// Never who proposed it (<c>ProposedByUserId</c>, <see cref="DataCategory.Audit"/>).
    /// </summary>
    public static PersonalDataRecord Record(PunchCorrection row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var proposedTime = row.ProposedOccurredAtUtc is not null;
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("workdayDate", Day(row.WorkdayDate)),
            ("kind", PersonalDataValue.Text(row.Kind)),
            ("targetPunchId", PersonalDataValue.Id(row.TargetPunchId)),
            ("proposedPunchType", PersonalDataValue.Text(row.ProposedPunchType)),
            ("proposedOccurredAt", Utc(row.ProposedOccurredAtUtc)),
            ("proposedTimeSource", PersonalDataValue.Text(proposedTime ? PunchVocabulary.Unverifiable : null)),
            ("proposedTimeEvidenceStatus", PersonalDataValue.Text(proposedTime ? PunchVocabulary.UnanchoredEstimate : null)),
            ("proposedWorkdayDate", Day(row.ProposedWorkdayDate)),
            ("reasonCode", PersonalDataValue.Text(row.ReasonCode)),
            ("reasonNoteId", PersonalDataValue.Id(row.ReasonNoteId)),
            ("origin", PersonalDataValue.Text(row.Origin)),
            ("proposedAt", Utc(row.ProposedAtUtc)),
            ("parentCorrectionId", PersonalDataValue.Id(row.ParentCorrectionId)),
            ("batchId", PersonalDataValue.Id(row.BatchId)),
            ("objectionCaseId", PersonalDataValue.Id(row.ObjectionCaseId)),
            ("objectionOperationId", PersonalDataValue.Id(row.ObjectionOperationId)),
            ("isExtemporaneous", PersonalDataValue.Boolean(row.IsExtemporaneous)),
            ("contentSha256", Hex(row.ContentSha256)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("statusChangedAt", Utc(row.StatusChangedAtUtc)),
            ("responseDueAt", Utc(row.ResponseDueAtUtc)),
            ("appliedAt", Utc(row.AppliedAtUtc)),
            ("createdPunchId", PersonalDataValue.Id(row.CreatedPunchId))));
    }

    /// <summary>
    /// A step in the life of a correction of the titular (06 ENT-PunchCorrectionEvent, RN-187), by its id: the correction, what happened, the statuses before
    /// and after, the part its actor played (never who), the hash of the content it saw, its note and its evidence by id, its place in the chain and whether a
    /// person or the system made it. The evidence of the act (device, commitment of the address, reauthentication; RN-161) is delivered when the titular
    /// made it (<c>AffectedEmployee</c>, their acceptance); of another actor (HR who resolves) it is withheld, and <c>actorEvidenceWithheld</c> says so.
    /// </summary>
    public static PersonalDataRecord Record(PunchCorrectionEvent row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var titular = string.Equals(row.ActorRole, TitularRole, StringComparison.Ordinal);
        var evidence = row.DeviceId is not null || row.IpCommitment is not null || row.ReauthAtUtc is not null;
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("correctionId", PersonalDataValue.Id(row.CorrectionId)),
            ("eventType", PersonalDataValue.Text(row.EventType)),
            ("fromStatus", PersonalDataValue.Text(row.FromStatus)),
            ("toStatus", PersonalDataValue.Text(row.ToStatus)),
            ("actorRole", PersonalDataValue.Text(row.ActorRole)),
            ("contentSha256", Hex(row.ContentSha256)),
            ("deviceId", PersonalDataValue.Id(titular ? row.DeviceId : null)),
            ("ipCommitment", Hex(titular ? row.IpCommitment : null)),
            ("reauthAt", Utc(titular ? row.ReauthAtUtc : null)),
            ("actorEvidenceWithheld", PersonalDataValue.Boolean(!titular && evidence)),
            ("noteId", PersonalDataValue.Id(row.NoteId)),
            ("evidenceAttachmentId", PersonalDataValue.Id(row.EvidenceAttachmentId)),
            ("evidenceNoteId", PersonalDataValue.Id(row.EvidenceNoteId)),
            ("ledgerSeq", PersonalDataValue.WholeNumber(row.LedgerSeq)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// The outcome of an operation of the port of the objection about a correction of the titular (06 ENT-PunchCorrectionOperationOutcome, ADR-IMP-014
    /// step 6.2), by its id: the operation, whether it created the correction (and which) or refused it (and by which code of 07 §1.3), when it decided and
    /// when it was saved, and whether a person or the system made the call. Never who (<see cref="DataCategory.Audit"/>), nor the hash of what the port
    /// received (<c>RequestSha256</c>): an internal value of the idempotency, a SHA-256 without a key that links and anonymizes nothing.
    /// </summary>
    public static PersonalDataRecord Record(PunchCorrectionOperationOutcome row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("objectionOperationId", PersonalDataValue.Id(row.ObjectionOperationId)),
            ("outcome", PersonalDataValue.Text(row.Outcome)),
            ("correctionId", PersonalDataValue.Id(row.CorrectionId)),
            ("rejectionCode", PersonalDataValue.Text(row.RejectionCode)),
            ("decidedAt", Utc(row.DecidedAtUtc)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// A note about a punch or a correction of the titular (06 ENT-PunchNote), by its id: its kind, what it is about, its commitment (the one the chain or the
    /// content of a correction holds), its text when it is the titular's or addressed to them (<see cref="DeliveredNoteKinds"/>), when it was written and
    /// when the retention suppresses or suppressed it. The text of a review comment, of the evidence of a resolution and of any other kind is withheld, and
    /// <c>textWithheld</c> says so (true only when there is a text); a suppressed note has no text to deliver. Never its salt, nor who wrote it.
    /// </summary>
    public static PersonalDataRecord Record(PunchNote row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var delivered = DeliveredNoteKinds.Contains(row.Kind);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("kind", PersonalDataValue.Text(row.Kind)),
            ("subjectId", PersonalDataValue.Id(row.SubjectId)),
            ("commitment", Hex(row.Commitment)),
            ("text", PersonalDataValue.Text(delivered ? row.Text : null)),
            ("textWithheld", PersonalDataValue.Boolean(!delivered && row.Text is not null)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("retainUntil", Utc(row.RetainUntilUtc)),
            ("suppressedAt", Utc(row.SuppressedAtUtc))));
    }

    /// <summary>
    /// A risk signal of a punch of the titular (06 ENT-RiskSignal, RN-143), by its id: that it exists on the punch and the category of its reason, as the
    /// worker sees a punch under review (08 §4.6, "sin detalles de la heurística"; 07 <c>StatusReasonCategory</c>, by <see cref="ReviewCategory"/>), when
    /// it was detected and its entry in the chain, if any. The signal, its severity, its weight and what the detector measured are withheld
    /// (<c>riskWithheld</c>, always true): read over many punches they give away the method (open question 50 of the note). A name outside the catalogue,
    /// which the database refuses, has no category.
    /// </summary>
    public static PersonalDataRecord Record(PunchRiskSignal row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("punchId", PersonalDataValue.Id(row.PunchId)),
            ("reasonCategory", PersonalDataValue.Text(CategoryOf(row.SignalCode))),
            ("detectedBy", PersonalDataValue.Text(row.DetectedBy)),
            ("ledgerSeq", Number(row.LedgerSeq)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind)),
            ("riskWithheld", PersonalDataValue.Boolean(true))));
    }

    /// <summary>
    /// The location of a punch of the titular (06 ENT-PunchLocation; 08 §4.10, "Evidencia de verificación: coordenadas e IP": access "Procede"), by the id
    /// of its punch (1:1): the coordinates as the device read them, decrypted (<c>lat=…|lon=…|acc=…|fix=…</c>, the text its commitment covers), what the
    /// device said of them, the distance to the edge of the geofence and until when it is kept. The salt is never delivered: it is the secret of the
    /// commitment of the punch.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="coordinates">Its coordinates, decrypted; null when the row has none.</param>
    public static PersonalDataRecord Record(PunchLocation row, string? coordinates)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.PunchId.ToString("D"), Fields(
            ("punchId", PersonalDataValue.Id(row.PunchId)),
            ("capturedAt", Utc(row.CapturedAtUtc)),
            ("coordinates", PersonalDataValue.Text(coordinates)),
            ("accuracyM", Number(row.AccuracyM)),
            ("isMocked", PersonalDataValue.Boolean(row.IsMocked)),
            ("isApproximate", PersonalDataValue.Boolean(row.IsApproximate)),
            ("distanceToGeofenceM", Number(row.DistanceToGeofenceM)),
            ("retainUntil", Utc(row.RetainUntilUtc)),
            ("suppressedAt", Utc(row.SuppressedAtUtc))));
    }

    /// <summary>
    /// The network of a web punch of the titular (06 ENT-PunchNetwork; 08 §4.10: access "Procede"), by the id of its punch (1:1): the address of the
    /// client as its text (IPv4 or IPv6), the user agent, whether the address is of an anonymizer and until when it is kept. The salt is never delivered:
    /// it is the secret of the commitment of the punch.
    /// </summary>
    public static PersonalDataRecord Record(PunchNetwork row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.PunchId.ToString("D"), Fields(
            ("punchId", PersonalDataValue.Id(row.PunchId)),
            ("capturedAt", Utc(row.CapturedAtUtc)),
            ("ipAddress", PersonalDataValue.Text(row.IpAddress.Length is 4 or 16 ? new System.Net.IPAddress(row.IpAddress).ToString() : null)),
            ("userAgent", PersonalDataValue.Text(row.UserAgent)),
            ("isAnonymizer", PersonalDataValue.Boolean(row.IsAnonymizer)),
            ("retainUntil", Utc(row.RetainUntilUtc))));
    }

    /// <summary>
    /// A submission rejected that claimed to be of the titular (06 ENT-RejectedSubmission, 05 §7.1 step 1), by its id: when it was received, why it was
    /// rejected, the key of idempotency it carried and the hash of its envelope. On the web the claimed worker is the authenticated person, never the one of
    /// the original (RN-023 b), so nothing of another person is in it.
    /// </summary>
    public static PersonalDataRecord Record(RejectedSubmission row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("receivedAt", Utc(row.ReceivedAtUtc)),
            ("reason", PersonalDataValue.Text(row.Reason)),
            ("clientPunchId", PersonalDataValue.Id(row.ClientPunchId)),
            ("envelopeSha256", Hex(row.EnvelopeSha256))));
    }

    private static string? CategoryOf(string signalCode) =>
        RiskSignalVocabulary.Codes.Contains(signalCode, StringComparer.Ordinal) ? ReviewCategory.Of(Enum.Parse<RiskSignalCode>(signalCode)).ToString() : null;

    private static PersonalDataValue Day(DateOnly? day) => PersonalDataValue.Date(day is { } value ? LocalDate.FromDateOnly(value) : null);

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Number(long? value) => value is { } number ? PersonalDataValue.WholeNumber(number) : PersonalDataValue.Null;

    private static PersonalDataValue Flag(bool? value) => value is { } flag ? PersonalDataValue.Boolean(flag) : PersonalDataValue.Null;

    private static PersonalDataValue Hex(byte[]? bytes) => PersonalDataValue.Text(bytes is null ? null : Convert.ToHexStringLower(bytes));
}
