using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain.Devices;
using Jornada.Modules.TimeTracking.Domain.Time;
using Jornada.SharedKernel;
using static Jornada.Modules.TimeTracking.Domain.Sync.SubmissionOutcome;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// The pure validation of a synced item (10 BLK-F1-013 §6, step 2: <c>ValidateSubmission</c>) and the decision of RN-144 for what it accepts. It composes
/// the parts 13a, 13b and 11a without repeating them: no EF, no clock, no log, no key store; the devices, the keys and the receipt come in.
/// </summary>
/// <remarks>
/// It must not be exposed while the reading of <c>lastSync</c> stays strict (13b, recommended answer 9): a malformed auxiliary member of the time is still a
/// <c>MalformedEnvelope</c> here, which D18 does not allow for a real punch.
/// </remarks>
internal static class SubmissionValidation
{
    /// <summary>
    /// The steps of 10 BLK-F1-013 §6 in their order, stopping at the first that decides: (1) the envelope; (2) the device; (3) the signature; (4) the identity
    /// and the tenant; (5) the trusted time; (6) the revocation; (7) the offline window and the signals of the device; (8) <c>deviceSeq</c>. Only 1 to 4
    /// reject; 2 and 3 may also find a fault of the server; 6 may make an attempt.
    /// </summary>
    /// <param name="item">The item as received.</param>
    /// <param name="devices">The devices of the batch by their id, whatever their tenant.</param>
    /// <param name="context">The channel, the receipt, the keys of the <c>timeToken</c> and the sequence facts.</param>
    /// <param name="canonicalJson">The canonicalizer of the ledger (13b <c>SUPUESTO</c> 1).</param>
    /// <exception cref="ArgumentException">A receipt that is not at whole milliseconds, or facts of a device that contradict themselves: faults of the caller.</exception>
    public static SubmissionOutcome Validate(
        SyncItem item,
        IReadOnlyDictionary<Guid, DeviceSnapshot> devices,
        SubmissionContext context,
        ICanonicalJson canonicalJson)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(context);

        // 1. The envelope (13b): a refusal carries a kind and a path, never a value.
        if (!EnvelopeV1Reader.TryRead(item.Envelope, canonicalJson, out var envelope, out var refusal))
        {
            return new Rejected(SubmissionRejection.MalformedEnvelope, refusal, null, null, null, null);
        }

        // 2. The device. A kiosk envelope names a kiosk and a worker the kiosk identified, not a phone and its owner: it never goes the way of a phone, and
        // it is not refused either (§3 SUPUESTO 5 of the note).
        var hash = envelope.Canonical.EnvelopeSha256;
        if (envelope.Evidence.KioskIdentification is not null)
        {
            return new ServerFault(SubmissionFault.KioskSyncUnavailable, envelope.ClientPunchId, envelope.DeviceId, hash);
        }

        if (envelope.DeviceId is not { } deviceId || !devices.TryGetValue(deviceId, out var device))
        {
            return Reject(SubmissionRejection.UnknownDevice, envelope);
        }

        // 3. The signature over the JCS of the tree received, with the registered key (13b).
        switch (EnvelopeSignature.Verify(envelope.Canonical.EnvelopeJcs.Span, item.Signature, device.PublicKeyX.Span, device.PublicKeyY.Span))
        {
            case EnvelopeSignatureVerdict.MalformedKey:
                return new ServerFault(SubmissionFault.MalformedKey, envelope.ClientPunchId, deviceId, hash);
            case EnvelopeSignatureVerdict.InvalidSignature or EnvelopeSignatureVerdict.MalformedSignature:
                return Reject(SubmissionRejection.SignatureInvalid, envelope);
        }

        // 4. The identity and the tenant: the worker is the one bound to the device; the token only authenticates the channel (10 BLK-F1-013 §3). Where 07
        // §4.3 wants the worker of the envelope and of the token to be that one, the punch is kept in review with DeviceMismatch (10 §10; §3 SUPUESTO 10, 11).
        if (device.TenantId != context.ChannelTenantId)
        {
            return Reject(SubmissionRejection.TenantMismatch, envelope);
        }

        var signals = new List<RiskSignal>();
        var review = ReviewCause.None;
        if (envelope.EmployeeId is { } claimed && claimed != device.EmployeeId)
        {
            review |= ReviewCause.EmployeeMismatch;
        }

        var anotherSender = context.TokenEmployeeId != device.EmployeeId;
        if (anotherSender)
        {
            review |= ReviewCause.SubmittedByAnotherWorker;
        }

        if (review != ReviewCause.None)
        {
            signals.Add(RiskSignals.Of(RiskSignalCode.DeviceMismatch));
        }

        // 5. The trusted time (13a), the seal checked for the device the signature authenticated (13b SUPUESTO 17).
        var token = Verdict(deviceId, envelope.Time.LastSync, context.TimeTokenKeys);
        var input = envelope.ToTrustedTimeInput(capturedOffline: true, token, device.LastClockOffsetMs, context.ServerReceivedAt);
        var time = TrustedTimeCalculator.Compute(input, TrustedTimeCalculator.PlatformMaxAnchorAge, device.Policy.ClockSkewThreshold);
        signals.AddRange(time.Signals);

        // 6. The revocation at the trusted instant (11a), literally: revoked at or before it, an attempt; after it, the signal.
        var atCapture = DeviceStatusMachine.AtCapture(device.Status, device.Facts.BoundAt, device.RevokedAt, time.TrustedAt);
        switch (atCapture)
        {
            case DeviceAtCapture.RevokedBeforeCapture:
                return new Attempt(AttemptReason.DeviceRevokedBeforeCapture, envelope, device.EmployeeId, deviceId, time);

            // Only what the server observed proves it: the receipt is the upper bound of every capture (RN-007), so a receipt before the binding is a capture
            // outside it. An estimate alone never decides; the punch is kept, in review (recommended answer 10 of BLK-F1-011).
            case DeviceAtCapture.BeforeBinding when time.Bound.NotAfter < device.Facts.BoundAt:
                return new NotBoundAtCapture(envelope, device.EmployeeId, deviceId, time);
            case DeviceAtCapture.BeforeBinding:
                review |= ReviewCause.EstimateBeforeBinding;
                break;
            case DeviceAtCapture.RevokedAfterCapture:
                signals.Add(RiskSignals.Of(RiskSignalCode.DeviceRevokedAfterCapture));
                break;
        }

        // 7. The offline window of the device (24 h for a software key, 11a) on the exact delay (13a), and the signals of the bound device (11a).
        var window = DeviceAttestation.OfflineWindow(device.Facts.TrustedKeyStorage, device.Policy.OfflineMaxWindowHours);
        if (OfflineDetectors.OfflineDelayExceeded(time.SyncDelay, window) is { } late)
        {
            signals.Add(late);
        }

        signals.AddRange(DeviceBinding.Signals(device.Facts, time.TrustedAt));

        // 8. deviceSeq against the facts the caller serialized; an absent one gives nothing (13a).
        var sequence = OfflineDetectors.DeviceSequence(
            context.Sequence.LastDeviceSeq,
            envelope.DeviceSeq,
            envelope.DeviceSeq is { } seq && context.Sequence.UsedByAnotherPunch(seq, envelope.ClientPunchId));
        if (sequence.Signal is { } gap)
        {
            signals.Add(gap);
        }

        // The CHECK of 06 keeps a breakType only on a BreakStart: another type keeps its envelope and its hash, but stores none and goes to review
        // (§3 SUPUESTO 14).
        var breakType = envelope.BreakType;
        if (breakType is not null && envelope.Type != nameof(PunchType.BreakStart))
        {
            breakType = null;
            review |= ReviewCause.BreakTypeMismatch;
        }

        // RN-001: a declared zone the database does not know is never stored as if it were one (§3 SUPUESTO 13).
        var zone = JornadaTzdb.Provider.GetZoneOrNull(envelope.CaptureTz) is null ? null : envelope.CaptureTz;

        return new Candidate(
            envelope,
            device.EmployeeId,
            deviceId,
            time,
            atCapture,
            RiskSignals.OnePerCode(signals),
            anotherSender,
            sequence,
            review,
            breakType,
            zone,
            device.Policy);
    }

    /// <summary>
    /// RN-144 for a candidate (13e calls it with what the punch path of BLK-F1-006 evaluated): the signals of the validation and of the path together, each
    /// code once, then <see cref="InitialStatus.Decide"/>; a punch that it records <c>Valid</c> goes to review when <see cref="Candidate.ForcedReview"/> says.
    /// </summary>
    /// <param name="candidate">What <see cref="Validate"/> accepted.</param>
    /// <param name="reject">An attributable <c>Reject</c> of the path (a false QR, a channel the rule does not allow), if any.</param>
    /// <param name="employmentInForce">Whether the employment of the bound worker was in force at the trusted time.</param>
    /// <param name="verification">The result of the rule (RN-141).</param>
    /// <param name="pendingOverdue">Whether the result has been <c>Pending</c> more than 24 h.</param>
    /// <param name="pathSignals">The signals of the detectors and evaluators of the path (not its online skew: the trusted time already gave it).</param>
    public static SyncDecision Decide(
        Candidate candidate,
        AttemptReason? reject,
        bool employmentInForce,
        VerificationOutcome verification,
        bool pendingOverdue,
        IReadOnlyCollection<RiskSignal> pathSignals)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(pathSignals);
        var signals = RiskSignals.OnePerCode([.. candidate.Signals, .. pathSignals]);
        var decision = InitialStatus.Decide(reject, employmentInForce, verification, pendingOverdue, signals, candidate.Policy.ReviewThresholds);
        if (candidate.ForcedReview != ReviewCause.None && decision is PunchDecision.Record { Status: PunchStatus.Valid } valid)
        {
            decision = valid with { Status = PunchStatus.UnderReview };
        }

        return new SyncDecision(decision, signals);
    }

    // RN-007 reads the verdict only with a lastSync. Without a key in force nothing the server sealed can verify: a present seal is Invalid (an unanchored
    // estimate in review), never a rejection nor a fault (§3 SUPUESTO 8).
    private static TimeTokenVerdict Verdict(Guid deviceId, EnvelopeV1LastSync? anchor, IReadOnlyList<ReadOnlyMemory<byte>> keys) => anchor switch
    {
        null or { TimeToken: null } => TimeTokenVerdict.Missing,
        _ when keys.Count == 0 => TimeTokenVerdict.Invalid,
        _ => TimeToken.Verify(deviceId, anchor.ServerInstant, anchor.TimeToken, keys),
    };

    private static Rejected Reject(SubmissionRejection reason, EnvelopeV1 envelope) =>
        new(reason, null, envelope.ClientPunchId, envelope.EmployeeId, envelope.DeviceId, envelope.Canonical.EnvelopeSha256);
}
