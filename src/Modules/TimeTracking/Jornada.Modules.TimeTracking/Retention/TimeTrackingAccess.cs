using Jornada.Modules.Compliance.Contracts.Retention;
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
/// </remarks>
internal static class TimeTrackingAccess
{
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

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Number(long? value) => value is { } number ? PersonalDataValue.WholeNumber(number) : PersonalDataValue.Null;

    private static PersonalDataValue Flag(bool? value) => value is { } flag ? PersonalDataValue.Boolean(flag) : PersonalDataValue.Null;

    private static PersonalDataValue Hex(byte[]? bytes) => PersonalDataValue.Text(bytes is null ? null : Convert.ToHexStringLower(bytes));
}
