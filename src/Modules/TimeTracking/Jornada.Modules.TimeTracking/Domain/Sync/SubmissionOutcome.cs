using Jornada.Modules.TimeTracking.Domain.Devices;
using Jornada.Modules.TimeTracking.Domain.Time;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>One element of <c>items</c> of a batch of <c>POST /sync/punches</c> (07 §4.2, <c>PunchSubmission</c>), exactly as it was received.</summary>
/// <param name="Envelope">The UTF-8 of <c>items[i].envelope</c> as it came (the raw JSON of the element), which <see cref="EnvelopeV1Reader"/> reads.</param>
/// <param name="Signature">07 <c>signature</c>: strict base64url of a strict DER (ADR-021 §1, proposed); null when absent.</param>
internal sealed record SyncItem(ReadOnlyMemory<byte> Envelope, string? Signature)
{
    /// <inheritdoc />
    public override string ToString() => nameof(SyncItem);
}

/// <summary>The values of the policies of the bound worker that the validation and RN-144 read (03 §12.3), resolved by the caller.</summary>
/// <param name="ClockSkewThreshold"><c>Verification.clock_skew_threshold_seconds</c> (RN-008; 300 s by default).</param>
/// <param name="OfflineMaxWindowHours"><c>Verification.offline_max_window_hours</c> (RN-008, D25; 72 by default, 1 to 168).</param>
/// <param name="ReviewThresholds"><c>Verification.review_min_severity</c> and <c>risk_score_threshold</c> (RN-144).</param>
internal sealed record SyncPolicy(Duration ClockSkewThreshold, int OfflineMaxWindowHours, ReviewThresholds ReviewThresholds);

/// <summary>
/// What the server holds of a device (06 ENT-EmployeeDevice, BLK-F1-011), loaded by the caller before the validation: one query for every device of a batch,
/// so the validation stays pure. It holds no personal data in clear, and its <see cref="ToString"/> writes only the name of the type.
/// </summary>
/// <param name="TenantId">
/// The tenant of the device. The caller loads only devices the tenant of the channel sees (RLS, never a privileged query of every tenant); one of another
/// tenant that still comes is taken for no device at all, before its key is used (§3 <c>SUPUESTO</c> 9 of the note).
/// </param>
/// <param name="EmployeeId">The worker the device is bound to: the worker of every punch it signs (10 BLK-F1-013 §3).</param>
/// <param name="PublicKeyX">The x coordinate of the registered key, 32 bytes big-endian (the <c>x</c> of <c>PublicKeyJwk</c>, decoded).</param>
/// <param name="PublicKeyY">The y coordinate of the registered key, 32 bytes big-endian.</param>
/// <param name="Status">06 <c>Status</c>.</param>
/// <param name="RevokedAt">06 <c>RevokedAtUtc</c>; null while it is active.</param>
/// <param name="Facts">What the binding left (<see cref="BoundDeviceFacts"/>, with <c>BoundAtUtc</c>).</param>
/// <param name="LastClockOffsetMs">06 <c>LastClockOffsetMs</c>, measured by the server; null when it never was.</param>
/// <param name="Policy">The values of the policies of the bound worker.</param>
internal sealed record DeviceSnapshot(
    Guid TenantId,
    Guid EmployeeId,
    ReadOnlyMemory<byte> PublicKeyX,
    ReadOnlyMemory<byte> PublicKeyY,
    DeviceStatus Status,
    Instant? RevokedAt,
    BoundDeviceFacts Facts,
    int? LastClockOffsetMs,
    SyncPolicy Policy)
{
    /// <inheritdoc />
    public override string ToString() => nameof(DeviceSnapshot);
}

/// <summary>
/// The sequence facts of the device of the batch, read and written by the caller inside the transaction of the punch, serialized per device (recommended
/// answer 4 of the note): one batch is one device (07 §4.2), and the caller refuses an envelope of another one before (<c>EmployeeDeviceMismatch</c>).
/// </summary>
/// <param name="LastDeviceSeq">06 <c>LastDeviceSeq</c>: the highest sequence observed, after the items of the batch already processed; null when none.</param>
/// <param name="UsedByAnotherPunch">
/// Whether a punch of the device with another <c>clientPunchId</c> (first argument: the sequence; second: the <c>clientPunchId</c> of the envelope) already
/// carries the sequence, among old captures and the earlier items of the batch. It answers from data the caller holds; it does no I/O.
/// </param>
internal sealed record DeviceSequenceFacts(long? LastDeviceSeq, Func<long, Guid, bool> UsedByAnotherPunch);

/// <summary>What the caller knows of the batch and its channel.</summary>
/// <param name="ChannelTenantId">The tenant of the authenticated token: the channel, not the identity of the punch (10 BLK-F1-013 §3).</param>
/// <param name="TokenEmployeeId">The worker of the user of the token; null when the user has no employee record.</param>
/// <param name="ServerReceivedAt">The receipt, taken once per batch and truncated to whole milliseconds (13a).</param>
/// <param name="TimeTokenKeys">
/// The keys of the <c>timeToken</c> in force (<c>time-token-v{n}</c>); empty only while no key exists, never because Key Vault failed (that is a <c>503</c>
/// of the batch).
/// </param>
/// <param name="Sequence">The sequence facts of the device of the batch.</param>
internal sealed record SubmissionContext(
    Guid ChannelTenantId,
    Guid? TokenEmployeeId,
    Instant ServerReceivedAt,
    IReadOnlyList<ReadOnlyMemory<byte>> TimeTokenKeys,
    DeviceSequenceFacts Sequence)
{
    /// <summary>Only the name: the tenant, the worker of the token and the keys never reach a log (invariant 9).</summary>
    public override string ToString() => nameof(SubmissionContext);
}

/// <summary>
/// The only reasons that reject an item (10 BLK-F1-013 §3: "Ningún otro motivo rechaza"); <c>ClientPunchIdConflict</c> is decided later (13e). A device of
/// another tenant is an <see cref="UnknownDevice"/>, with the same fields and effects as one that does not exist (§3 <c>SUPUESTO</c> 9).
/// </summary>
internal enum SubmissionRejection
{
    /// <summary>The envelope is not one of version 1 (07 §7), or is outside the profile of JCS.</summary>
    MalformedEnvelope,

    /// <summary>The envelope names no device, or one the tenant of the channel does not have.</summary>
    UnknownDevice,

    /// <summary>The signature is malformed or does not verify with the registered key (07 §4.4).</summary>
    SignatureInvalid,
}

/// <summary>Why the server cannot process an item now. The fault is the server's, never the sender's: never a rejection, and the item is not consumed.</summary>
internal enum SubmissionFault
{
    /// <summary>The registered key is not a point of P-256 (13b, recommended answer 16): an internal alert.</summary>
    MalformedKey,

    /// <summary>The envelope identifies a worker at a kiosk (<c>kioskIdentification</c>): the kiosk path does not exist yet.</summary>
    KioskSyncUnavailable,

    /// <summary>
    /// The binding is recorded after the receipt, although the registered key verified the signature: a snapshot or a clock the server cannot trust, to be
    /// retried, never an attempt nor a punch (§3 <c>SUPUESTO</c> 12).
    /// </summary>
    BindingAfterReceipt,
}

/// <summary>
/// Why a candidate goes to review whatever the thresholds of the tenant say (RN-144 is applied first; these only add). Each is a category 13e must keep
/// durable and visible with the punch, so a review never lacks a reason a person can read (§3 <c>SUPUESTO</c> 22).
/// </summary>
[Flags]
internal enum ReviewCause
{
    /// <summary>Nothing forces it.</summary>
    None = 0,

    /// <summary>The <c>employeeId</c> of the envelope is not the bound worker (10 BLK-F1-013 §10).</summary>
    EmployeeMismatch = 1,

    /// <summary>Only the estimate of the capture falls before the binding; the server does not prove it (recommended answer 10 of BLK-F1-011).</summary>
    EstimateBeforeBinding = 2,

    /// <summary>
    /// The device was revoked at or before the receipt and nothing the server observed or sealed places the capture on either side of the revocation: the
    /// estimate alone never decides it (RN-007, §3 <c>SUPUESTO</c> 12).
    /// </summary>
    RevokedBeforeReceipt = 4,

    /// <summary>A <c>breakType</c> on a punch that is not a <c>BreakStart</c> (question 14 of the note).</summary>
    BreakTypeMismatch = 8,

    /// <summary>The delay passes the offline window: RN-008 sends the punch to review (<c>OfflineDelayExceeded</c>).</summary>
    PastOfflineWindow = 16,

    /// <summary>No usable anchor: an unanchored time is never presented as certain (RN-007, CP-30; <c>TimeUnverifiable</c>).</summary>
    UnverifiableTime = 32,
}

/// <summary>
/// What the pure validation of a synced item says (10 BLK-F1-013 §6, step 2). Its <see cref="ToString"/> writes only the name of the outcome: no value of the
/// envelope reaches a log (invariant 9).
/// </summary>
internal abstract record SubmissionOutcome
{
    private SubmissionOutcome()
    {
    }

    /// <inheritdoc />
    public sealed override string ToString() => GetType().Name;

    /// <summary>
    /// Not attributable: no punch and no attempt, a <c>RejectedSubmission</c>. It carries the columns of 06 that are not personal data in clear; all of them
    /// are null for a malformed envelope, whose <c>clientPunchId</c> the caller takes from the text when it can (13b <c>SUPUESTO</c> 13).
    /// </summary>
    /// <param name="Reason">Why.</param>
    /// <param name="Refusal">For <see cref="SubmissionRejection.MalformedEnvelope"/>, the kind and the path (never a value); null otherwise.</param>
    /// <param name="ClientPunchId">The <c>clientPunchId</c> of the envelope.</param>
    /// <param name="ClaimedEmployeeId">06 <c>ClaimedEmployeeId</c>: the <c>employeeId</c> of the envelope.</param>
    /// <param name="ClaimedDeviceId">06 <c>ClaimedDeviceId</c>: the <c>deviceId</c> of the envelope.</param>
    /// <param name="EnvelopeSha256">06 <c>EnvelopeSha256</c>: SHA-256 of the JCS of the envelope.</param>
    internal sealed record Rejected(
        SubmissionRejection Reason,
        EnvelopeRefusal? Refusal,
        Guid? ClientPunchId,
        Guid? ClaimedEmployeeId,
        Guid? ClaimedDeviceId,
        ReadOnlyMemory<byte>? EnvelopeSha256) : SubmissionOutcome;

    /// <summary>
    /// Attributable but not a punch: a chained <c>PunchAttempt</c> (05 §7.1 step 1, 07 §4.4 <c>AttemptRecorded</c>). Only when a seal of the server in the
    /// envelope proves it was made at or after the revocation; an estimate alone never makes one (§3 <c>SUPUESTO</c> 12).
    /// </summary>
    /// <param name="Reason">Always <see cref="AttemptReason.DeviceRevokedBeforeCapture"/> here.</param>
    /// <param name="Envelope">The envelope, authenticated.</param>
    /// <param name="EmployeeId">The bound worker.</param>
    /// <param name="DeviceId">The device that signed it.</param>
    /// <param name="Time">The trusted time of the capture (06 <c>TrustedOccurredAtUtc</c>).</param>
    internal sealed record Attempt(AttemptReason Reason, EnvelopeV1 Envelope, Guid EmployeeId, Guid DeviceId, TrustedTimeResult Time) : SubmissionOutcome;

    /// <summary>
    /// Sent with the token of a user who is not the worker bound to the device (07 §4.3): the normal path is not open to whoever is authenticated in the
    /// tenant. Nothing is stored nor acknowledged as accepted, so the item stays in the queue of the device for the bound worker or an HR recovery, and the
    /// answer carries nothing of the bound worker (§3 <c>SUPUESTO</c> 11).
    /// </summary>
    /// <param name="ClientPunchId">The <c>clientPunchId</c> of the envelope.</param>
    /// <param name="DeviceId">The device of the batch.</param>
    /// <param name="EnvelopeSha256">SHA-256 of the JCS of the envelope.</param>
    internal sealed record NotFromBoundWorker(Guid ClientPunchId, Guid DeviceId, ReadOnlyMemory<byte> EnvelopeSha256) : SubmissionOutcome;

    /// <summary>A punch to record, once idempotency (RN-023) and the steps 4 to 7 of 05 §7.1 have run; its status comes from <see cref="SubmissionValidation.Decide"/>.</summary>
    /// <param name="Envelope">The envelope, authenticated, with its canonical forms (D50).</param>
    /// <param name="EmployeeId">The bound worker, who is also the user of the token: the worker of the punch.</param>
    /// <param name="DeviceId">The device that signed it.</param>
    /// <param name="Time">The trusted time (RN-007).</param>
    /// <param name="AtCapture">What the estimate says of the device at the capture (11a): never a proof; <see cref="ForcedReview"/> says what it decides.</param>
    /// <param name="Signals">The signals of the steps of the validation, each code once, in the order of the steps.</param>
    /// <param name="Sequence">The check of <c>deviceSeq</c>, with what the caller stores and whether it raises the security event.</param>
    /// <param name="ForcedReview">What sends it to review whatever the thresholds say.</param>
    /// <param name="EffectiveBreakType">The <c>breakType</c> to store: the one of the envelope, or null when it does not go with the type.</param>
    /// <param name="DeclaredCaptureTz">The <c>captureTz</c> of the envelope when the time-zone database knows it; null otherwise (RN-001 decides the zone).</param>
    /// <param name="Policy">The values of the policies used, for RN-144.</param>
    internal sealed record Candidate(
        EnvelopeV1 Envelope,
        Guid EmployeeId,
        Guid DeviceId,
        TrustedTimeResult Time,
        DeviceAtCapture AtCapture,
        IReadOnlyList<RiskSignal> Signals,
        DeviceSeqCheck Sequence,
        ReviewCause ForcedReview,
        string? EffectiveBreakType,
        string? DeclaredCaptureTz,
        SyncPolicy Policy) : SubmissionOutcome;

    /// <summary>The server cannot process the item now: the caller answers <c>RetryLater</c>, alerts and consumes nothing (13b, recommended answer 16).</summary>
    /// <param name="Fault">Why.</param>
    /// <param name="ClientPunchId">The <c>clientPunchId</c> of the envelope.</param>
    /// <param name="DeviceId">The <c>deviceId</c> of the envelope.</param>
    /// <param name="EnvelopeSha256">SHA-256 of the JCS of the envelope.</param>
    internal sealed record ServerFault(SubmissionFault Fault, Guid ClientPunchId, Guid? DeviceId, ReadOnlyMemory<byte> EnvelopeSha256) : SubmissionOutcome;
}

/// <summary>What RN-144 decides for a candidate, with the signals the punch keeps.</summary>
/// <param name="Decision">An attempt or a punch with its initial status.</param>
/// <param name="Signals">The signals of the validation and of the punch path together, each code once: its rows, its score and the entry of the chain.</param>
internal sealed record SyncDecision(PunchDecision Decision, IReadOnlyList<RiskSignal> Signals);
