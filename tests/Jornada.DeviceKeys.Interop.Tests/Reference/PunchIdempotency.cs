namespace Jornada.DeviceKeys.Interop.Tests.Reference;

/// <summary>The idempotency key of a punch (RN-023): unique per tenant and client punch id, nothing else.</summary>
/// <param name="TenantId">The tenant that received the submission.</param>
/// <param name="ClientPunchId">The <c>clientPunchId</c> of the envelope (UUIDv7 generated on the device).</param>
public readonly record struct PunchIdempotencyKey(Guid TenantId, Guid ClientPunchId);

/// <summary>
/// What the idempotency check sees of a submission whose signature already verified. It has NO signature member on
/// purpose: the identity of a punch never depends on the bytes of its signature (owner resolution of PR #3, point 2).
/// </summary>
/// <param name="Key">Tenant and client punch id.</param>
/// <param name="EmployeeId">The employee the submission is for.</param>
/// <param name="DeviceId">The registered device (or kiosk) that signed it.</param>
/// <param name="EnvelopeSha256">Lowercase hex SHA-256 of the UTF-8 of JCS(envelope), as <see cref="EnvelopeSignatureVerifier"/> derives it.</param>
public sealed record PunchSubmission(PunchIdempotencyKey Key, Guid EmployeeId, Guid DeviceId, string EnvelopeSha256);

/// <summary>Outcome of submitting a punch to the idempotency check.</summary>
public enum IdempotencyOutcome
{
    /// <summary>First time this key is seen: a new punch is recorded.</summary>
    NewPunch,

    /// <summary>Same key, same employee, same device and same envelope hash: a legitimate retry, the original punch is returned.</summary>
    Retry,

    /// <summary>Same key but a different employee, device or envelope hash: <c>ClientPunchIdConflict</c> (409), nothing is recorded.</summary>
    ClientPunchIdConflict,
}

/// <summary>Decision of the idempotency check.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="PunchNumber">
/// The punch the submission resolves to for <see cref="IdempotencyOutcome.NewPunch"/> and <see cref="IdempotencyOutcome.Retry"/>;
/// null for a conflict, which must not reveal anything of the original punch (RN-023).
/// </param>
public sealed record IdempotencyDecision(IdempotencyOutcome Outcome, long? PunchNumber);

/// <summary>
/// Reference of the idempotency rule of 03 RN-023 for the interop tests of BLK-F0-002: unique key
/// <c>(TenantId, ClientPunchId)</c>; on a repeat, compare employee, device and <c>EnvelopeSha256</c>. Recorded entries are
/// append-only: nothing here updates or removes one.
/// </summary>
/// <remarks>
/// SUPUESTO: reference local to the spike, in memory and single-threaded; the definitive implementation (unique index,
/// <c>RejectedSubmission</c>, RLS) belongs to the punch ingestion blocks and must keep the same property the tests prove
/// here: an envelope whose signature is re-encoded (the high-s twin, a fresh nonce, a re-serialized JSON) is the SAME punch,
/// because neither the key nor the comparison reads the signature.
/// </remarks>
public sealed class PunchIdempotencyReference
{
    private readonly Dictionary<PunchIdempotencyKey, (PunchSubmission Submission, long PunchNumber)> recorded = [];

    /// <summary>Number of punches recorded (retries and conflicts add none).</summary>
    public int RecordedCount => recorded.Count;

    /// <summary>Applies RN-023 to a submission whose signature already verified.</summary>
    public IdempotencyDecision Submit(PunchSubmission submission)
    {
        ArgumentNullException.ThrowIfNull(submission);

        if (!recorded.TryGetValue(submission.Key, out var original))
        {
            var number = recorded.Count + 1L;
            recorded.Add(submission.Key, (submission, number));
            return new IdempotencyDecision(IdempotencyOutcome.NewPunch, number);
        }

        var same = original.Submission.EmployeeId == submission.EmployeeId
            && original.Submission.DeviceId == submission.DeviceId
            && string.Equals(original.Submission.EnvelopeSha256, submission.EnvelopeSha256, StringComparison.Ordinal);

        return same
            ? new IdempotencyDecision(IdempotencyOutcome.Retry, original.PunchNumber)
            : new IdempotencyDecision(IdempotencyOutcome.ClientPunchIdConflict, null);
    }

    /// <summary>The envelope hash recorded for a key, to prove the original is never overwritten.</summary>
    public string? RecordedEnvelopeSha256(PunchIdempotencyKey key) =>
        recorded.TryGetValue(key, out var entry) ? entry.Submission.EnvelopeSha256 : null;
}
