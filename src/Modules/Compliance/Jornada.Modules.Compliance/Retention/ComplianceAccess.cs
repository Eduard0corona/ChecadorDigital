using System.Text.Json.Nodes;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;
using Jornada.Modules.Compliance.Persistence;
using NodaTime;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// What the access of a titular delivers of each row of <c>compl</c> (BLK-F1-033 part 33i-1e-1; 08 §4.10: the access to the record of the workday, to
/// the requests and to the account "Procede"): every column of the row as it is stored, except what is not the titular's.
/// </summary>
/// <remarks>
/// <para>
/// Never delivered: who acted, on whose behalf, decided or ran a measure (<c>ActorUserId</c>, <c>OnBehalfOfUserId</c>, <c>DecidedByUserId</c>,
/// <c>OperatorUserId</c>, <c>CreatedByUserId</c>, <c>UpdatedByUserId</c>): users of other people, or of the titular as the author of an act, which are
/// <see cref="DataCategory.Audit"/> (§2); the type of actor is delivered (<c>actorKind</c>), which says whether a person, a kiosk or support acted, not
/// who. Neither the tenant nor the id of the titular, which the package names, nor the version of the row (<c>RowVersion</c>).
/// </para>
/// <para>
/// Withheld, with a field that says so: what someone else wrote or left about an act of the titular. The reference of human resources to the clause or the
/// paper of an acceptance (<c>externalReferenceWithheld</c>; free text that may name someone, which is why it never enters the chain either) and the
/// commitment of the address of the person of human resources who registered it (<c>ipCommitmentWithheld</c>); the reason of the extension of an ARCO
/// request, which the responsible writes (<c>extensionReasonWithheld</c>); the note of a request the titular did not file in the portal themselves
/// (<c>requestNoteWithheld</c>); and who decided a resolution, without whom its SHA-256 cannot be recomputed (<c>decidedByWithheld</c>). Each mark is true
/// only when there was something to withhold.
/// </para>
/// <para>
/// Each value is the stored one: instants in UTC to the millisecond, days as dates, counts and sequences as whole numbers, ids as ids, hashes and
/// commitments as their lower-case hexadecimal text, and the decisions of a resolution as their JSON text. Nothing of it reaches a log.
/// </para>
/// </remarks>
internal static class ComplianceAccess
{
    /// <summary>
    /// An act of the titular before the agreement of an employer (06 ENT-AgreementAcceptance, RN-189): the version, accepted or declined, by which channel,
    /// the hash of the exact text, the device, the reauthentication, the scan of the paper and its place in the chain.
    /// </summary>
    public static PersonalDataRecord Record(AgreementAcceptance row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var byHumanResources = AgreementAcceptances.ChannelOf(row.Channel) is not null;
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("agreementVersionId", PersonalDataValue.Id(row.AgreementVersionId)),
            ("action", PersonalDataValue.Text(row.Action)),
            ("channel", PersonalDataValue.Text(row.Channel)),
            ("contentSha256", Hex(row.ContentSha256)),
            ("deviceId", PersonalDataValue.Id(row.DeviceId)),
            ("ipCommitment", byHumanResources ? PersonalDataValue.Null : Hex(row.IpCommitment)),
            ("ipCommitmentWithheld", PersonalDataValue.Boolean(byHumanResources && row.IpCommitment is not null)),
            ("reauthAt", Utc(row.ReauthAtUtc)),
            ("evidenceAttachmentId", PersonalDataValue.Id(row.EvidenceAttachmentId)),
            ("externalReferenceWithheld", PersonalDataValue.Boolean(row.ExternalReference is not null)),
            ("ledgerSeq", PersonalDataValue.WholeNumber(row.LedgerSeq)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// The standing of the titular before the agreement of one employer (06 ENT-EmployeeAgreementStatus, RN-168), by the id of the employer: the last
    /// version accepted and the one pending.
    /// </summary>
    public static PersonalDataRecord Record(EmployeeAgreementProjection row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.EmployerId.ToString("D"), Fields(
            ("employerId", PersonalDataValue.Id(row.EmployerId)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("acceptedVersionId", PersonalDataValue.Id(row.AcceptedVersionId)),
            ("pendingVersionId", PersonalDataValue.Id(row.PendingVersionId)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>
    /// A consent of the titular, its revocation or the notice shown to them (06 ENT-ConsentEvent, PRV-006/008): the purpose, the version of the notice, the
    /// hash of its text, the device (the kiosk that showed it) and its place in the chain.
    /// </summary>
    public static PersonalDataRecord Record(ConsentEvent row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("purpose", PersonalDataValue.Text(row.Purpose)),
            ("action", PersonalDataValue.Text(row.Action)),
            ("privacyNoticeVersionId", PersonalDataValue.Id(row.PrivacyNoticeVersionId)),
            ("contentSha256", Hex(row.ContentSha256)),
            ("deviceId", PersonalDataValue.Id(row.DeviceId)),
            ("ledgerSeq", PersonalDataValue.WholeNumber(row.LedgerSeq)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// A data processing agreement the titular accepted for the tenant (06 ENT-DpaAcceptance, PRV-001): its version, the hash of its text and the name and
    /// role with which they signed it.
    /// </summary>
    public static PersonalDataRecord Record(DpaAcceptance row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("dpaVersion", PersonalDataValue.Text(row.DpaVersion)),
            ("contentSha256", Hex(row.ContentSha256)),
            ("signatoryName", PersonalDataValue.Text(row.SignatoryName)),
            ("signatoryRole", PersonalDataValue.Text(row.SignatoryRole)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// An ARCO request about the titular (06 ENT-ArcoRequest, PRV-018…021): its folio, the right, who received it and by which channel, its terms, its
    /// status, its answer and its closing, and the export that delivers its access. Its note only when the titular filed it in the portal.
    /// </summary>
    public static PersonalDataRecord Record(ArcoRequestRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var ownNote = row.Intake == nameof(ArcoIntake.SubjectPortal) && row.RequesterIsSubject;
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("folio", PersonalDataValue.Text(row.Folio)),
            ("folioNumber", PersonalDataValue.WholeNumber(row.FolioNumber)),
            ("kind", PersonalDataValue.Text(row.Kind)),
            ("controller", PersonalDataValue.Text(row.Controller)),
            ("intake", PersonalDataValue.Text(row.Intake)),
            ("channel", PersonalDataValue.Text(row.Channel)),
            ("requesterIsSubject", PersonalDataValue.Boolean(row.RequesterIsSubject)),
            ("receivedAt", Utc(row.ReceivedAtUtc)),
            ("receivedDate", Day(row.ReceivedDate)),
            ("status", PersonalDataValue.Text(row.Status)),
            ("forwardDueDate", Day(row.ForwardDueDate)),
            ("forwardedAt", Utc(row.ForwardedAtUtc)),
            ("preventiveAlertDate", Day(row.PreventiveAlertDate)),
            ("responseDueDate", Day(row.ResponseDueDate)),
            ("extendedAt", Utc(row.ExtendedAtUtc)),
            ("extensionReasonWithheld", PersonalDataValue.Boolean(row.ExtensionReason is not null)),
            ("answeredAt", Utc(row.AnsweredAtUtc)),
            ("outcomeCode", PersonalDataValue.Text(row.OutcomeCode)),
            ("effectDueDate", Day(row.EffectDueDate)),
            ("rejectionReasonCode", PersonalDataValue.Text(row.RejectionReasonCode)),
            ("closedAt", Utc(row.ClosedAtUtc)),
            ("requestNote", PersonalDataValue.Text(ownNote ? row.RequestNoteText : null)),
            ("requestNoteWithheld", PersonalDataValue.Boolean(!ownNote && row.RequestNoteText is not null)),
            ("responseExportJobId", PersonalDataValue.Id(row.ResponseExportJobId)),
            ("createdAt", Utc(row.CreatedAtUtc)),
            ("updatedAt", Utc(row.UpdatedAtUtc))));
    }

    /// <summary>An act of the life of an ARCO request about the titular (06 <c>ArcoRequestEvent</c>): what was done, the states and the part that acted.</summary>
    public static PersonalDataRecord Record(ArcoRequestEventRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("arcoRequestId", PersonalDataValue.Id(row.ArcoRequestId)),
            ("act", PersonalDataValue.Text(row.Act)),
            ("fromStatus", PersonalDataValue.Text(row.FromStatus)),
            ("toStatus", PersonalDataValue.Text(row.ToStatus)),
            ("actedAs", PersonalDataValue.Text(row.ActedAs)),
            ("recordedAt", Utc(row.RecordedAtUtc)),
            ("actorKind", PersonalDataValue.Text(row.ActorKind))));
    }

    /// <summary>
    /// The authorized resolution of an ARCO request about the titular (06 <c>ArcoResolution</c>), by the id of its request: when it was decided, what it
    /// amounts to, its decisions by category with their grounds, and its SHA-256.
    /// </summary>
    /// <exception cref="InvalidOperationException">Its canonical content cannot be read: nothing of it is delivered.</exception>
    public static PersonalDataRecord Record(ArcoResolutionRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var decisions = PersonalDataPipeline.Parse(row.CanonicalJson)?["decisions"] as JsonArray
            ?? throw new InvalidOperationException("The canonical content of a resolution of compl.ArcoResolution cannot be read: nothing is delivered.");
        return new PersonalDataRecord(row.ArcoRequestId.ToString("D"), Fields(
            ("canonicalVersion", PersonalDataValue.WholeNumber(row.CanonicalVersion)),
            ("decidedAt", Utc(row.DecidedAtUtc)),
            ("decidedByWithheld", PersonalDataValue.Boolean(true)),
            ("outcomeCode", PersonalDataValue.Text(row.OutcomeCode)),
            ("decisions", PersonalDataValue.Text(decisions.ToJsonString())),
            ("resolutionSha256", Hex(row.ResolutionSha256))));
    }

    /// <summary>
    /// A run of a measure of an ARCO request about the titular (06 <c>ArcoCommandRun</c>; 08 §4.10 step 5, "la salida del comando con su hash"): the
    /// measure, the category, whether it was a simulation, when, how many items it touched and a legal hold kept, and the SHA-256 of its output.
    /// </summary>
    public static PersonalDataRecord Record(ArcoCommandRun row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PersonalDataRecord(row.Id.ToString("D"), Fields(
            ("arcoRequestId", PersonalDataValue.Id(row.ArcoRequestId)),
            ("resolutionSha256", Hex(row.ResolutionSha256)),
            ("measure", PersonalDataValue.Text(row.Measure)),
            ("dataCategory", PersonalDataValue.Text(row.DataCategory)),
            ("isDryRun", PersonalDataValue.Boolean(row.IsDryRun)),
            ("startedAt", Utc(row.StartedAtUtc)),
            ("completedAt", Utc(row.CompletedAtUtc)),
            ("itemCount", PersonalDataValue.WholeNumber(row.ItemCount)),
            ("heldCount", PersonalDataValue.WholeNumber(row.HeldCount)),
            ("outputSha256", Hex(row.OutputSha256))));
    }

    private static Dictionary<string, PersonalDataValue> Fields(params (string Name, PersonalDataValue Value)[] fields) =>
        fields.ToDictionary(static field => field.Name, static field => field.Value, StringComparer.Ordinal);

    private static PersonalDataValue Hex(byte[]? bytes) => PersonalDataValue.Text(bytes is null ? null : Convert.ToHexStringLower(bytes));

    private static PersonalDataValue Utc(DateTime? utc) =>
        PersonalDataValue.Instant(utc is { } value ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : null);

    private static PersonalDataValue Day(DateOnly? day) => PersonalDataValue.Date(day is { } value ? LocalDate.FromDateOnly(value) : null);
}
