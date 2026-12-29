using System.Text.Json.Nodes;
using Jornada.DeviceKeys.Interop.Tests.Reference;
using Jornada.DeviceKeys.Interop.Tests.Vectors;
using Shouldly;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>
/// The identity of a punch does not depend on the bytes of its signature (owner resolution of PR #3, point 2, and 03 RN-023):
/// a malleated (high-s), re-signed or re-encoded signature of the same envelope verifies and resolves to the SAME punch, a
/// signature that is not strict DER is rejected before idempotency is consulted, and different content under the same
/// <c>ClientPunchId</c> is a conflict that reveals nothing of the original.
/// </summary>
[Trait("Block", "BLK-F0-002")]
public class PunchIdempotencyTests
{
    private const string Envelope =
        "{\"v\":1,\"clientPunchId\":\"0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15\",\"deviceSeq\":311,\"type\":\"ClockIn\","
        + "\"time\":{\"deviceWallClock\":\"2027-01-15T09:02:30.000-06:00\",\"monotonicNs\":\"812345678901234\",\"bootId\":\"57\",\"lastSync\":null},"
        + "\"evidence\":{\"location\":null,\"qr\":null},\"comment\":null}";

    private static readonly Guid TenantA = Guid.Parse("0193f2a9-0000-7000-8000-00000000000a");
    private static readonly Guid TenantB = Guid.Parse("0193f2a9-0000-7000-8000-00000000000b");
    private static readonly Guid Employee = Guid.Parse("0193f2a9-0000-7000-8000-0000000000e1");
    private static readonly Guid OtherEmployee = Guid.Parse("0193f2a9-0000-7000-8000-0000000000e2");
    private static readonly Guid Device = Guid.Parse("0193f2a9-0000-7000-8000-0000000000d1");
    private static readonly Guid OtherDevice = Guid.Parse("0193f2a9-0000-7000-8000-0000000000d2");
    private static readonly Guid ClientPunchId = Guid.Parse("0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15");

    private static byte[] SignDer(TestKey key, string envelopeJson) =>
        key.SignDer(RestrictedJcs.ToUtf8(RestrictedJcs.Canonicalize(envelopeJson)));

    /// <summary>Verifies like the server and, only if the signature is valid, hands the result to the idempotency check.</summary>
    private static (EnvelopeVerification Verification, IdempotencyDecision? Decision) Receive(
        PunchIdempotencyReference ledger, TestKey key, string envelopeJson, byte[] signatureDer, Guid tenant, Guid employee, Guid device)
    {
        var verification = EnvelopeSignatureVerifier.Verify(envelopeJson, Base64UrlStrict.Encode(signatureDer), key.PublicJwk);
        if (!verification.IsValid)
        {
            return (verification, null);
        }

        var submission = new PunchSubmission(new PunchIdempotencyKey(tenant, ClientPunchId), employee, device, verification.EnvelopeSha256!);
        return (verification, ledger.Submit(submission));
    }

    [Fact]
    public void The_high_s_twin_of_the_signature_of_the_same_envelope_is_a_retry_of_the_same_punch()
    {
        using var key = new TestKey();
        var ledger = new PunchIdempotencyReference();
        var original = SignDer(key, Envelope);
        var twin = SignatureForge.NegateS(original);

        var first = Receive(ledger, key, Envelope, original, TenantA, Employee, Device);
        var second = Receive(ledger, key, Envelope, twin, TenantA, Employee, Device);

        twin.ShouldNotBe(original, "the test is not vacuous: the signature bytes differ");
        first.Decision.ShouldNotBeNull().Outcome.ShouldBe(IdempotencyOutcome.NewPunch);
        second.Verification.Status.ShouldBe(VerificationStatus.Valid, "high-s is accepted (ADR-021 section 2)");
        second.Decision.ShouldNotBeNull().Outcome.ShouldBe(IdempotencyOutcome.Retry);
        second.Decision.PunchNumber.ShouldBe(first.Decision.PunchNumber);
        ledger.RecordedCount.ShouldBe(1);
    }

    [Fact]
    public void Re_signing_the_same_envelope_with_a_fresh_nonce_is_a_retry_of_the_same_punch()
    {
        // ECDSA is randomized: a client that loses the response and signs again sends different signature bytes.
        using var key = new TestKey();
        var ledger = new PunchIdempotencyReference();
        var first = SignDer(key, Envelope);
        var again = SignDer(key, Envelope);

        var a = Receive(ledger, key, Envelope, first, TenantA, Employee, Device);
        var b = Receive(ledger, key, Envelope, again, TenantA, Employee, Device);

        again.ShouldNotBe(first, "two ECDSA signatures with random nonces differ");
        b.Decision.ShouldNotBeNull().Outcome.ShouldBe(IdempotencyOutcome.Retry);
        b.Decision.PunchNumber.ShouldBe(a.Decision.ShouldNotBeNull().PunchNumber);
        ledger.RecordedCount.ShouldBe(1);
    }

    [Fact]
    public void Reordered_members_with_a_re_encoded_signature_are_still_the_same_punch()
    {
        using var key = new TestKey();
        var ledger = new PunchIdempotencyReference();
        var original = SignDer(key, Envelope);
        var reordered = ReverseMembers(JsonNode.Parse(Envelope)!).ToJsonString();

        var a = Receive(ledger, key, Envelope, original, TenantA, Employee, Device);
        var b = Receive(ledger, key, reordered, SignatureForge.NegateS(original), TenantA, Employee, Device);

        reordered.ShouldNotBe(Envelope);
        b.Verification.EnvelopeSha256.ShouldBe(a.Verification.EnvelopeSha256);
        b.Decision.ShouldNotBeNull().Outcome.ShouldBe(IdempotencyOutcome.Retry);
        b.Decision.PunchNumber.ShouldBe(a.Decision.ShouldNotBeNull().PunchNumber);
    }

    [Fact]
    public void A_non_strict_DER_re_encoding_of_a_valid_signature_is_rejected_and_never_reaches_idempotency()
    {
        // The same (r, s) with a redundant leading zero is valid BER but not strict DER: it is rejected outright, so it can
        // neither create a second punch nor be mistaken for a retry. The nonce is random, so sign until r has no sign byte
        // (only then can a redundant leading zero be added).
        using var key = new TestKey();
        var ledger = new PunchIdempotencyReference();
        var original = key.SignDerUntil(
            RestrictedJcs.ToUtf8(RestrictedJcs.Canonicalize(Envelope)),
            candidate => SignatureForge.Split(candidate).R.ToByteArray(isUnsigned: true, isBigEndian: true)[0] < 0x80);
        Receive(ledger, key, Envelope, original, TenantA, Employee, Device);

        var nonStrict = Receive(ledger, key, Envelope, SignatureForge.WithNonMinimalR(original), TenantA, Employee, Device);

        nonStrict.Verification.Status.ShouldBe(VerificationStatus.MalformedSignature);
        nonStrict.Decision.ShouldBeNull();
        ledger.RecordedCount.ShouldBe(1);
    }

    [Fact]
    public void Changed_content_under_the_same_ClientPunchId_is_a_conflict_that_reveals_nothing_and_keeps_the_original()
    {
        using var key = new TestKey();
        var ledger = new PunchIdempotencyReference();
        var changed = Envelope.Replace("\"deviceSeq\":311", "\"deviceSeq\":312", StringComparison.Ordinal);

        var a = Receive(ledger, key, Envelope, SignDer(key, Envelope), TenantA, Employee, Device);
        var b = Receive(ledger, key, changed, SignDer(key, changed), TenantA, Employee, Device);

        changed.ShouldNotBe(Envelope);
        b.Verification.Status.ShouldBe(VerificationStatus.Valid);
        b.Decision.ShouldNotBeNull().Outcome.ShouldBe(IdempotencyOutcome.ClientPunchIdConflict);
        b.Decision.PunchNumber.ShouldBeNull("a conflict must not point at the original punch");
        ledger.RecordedCount.ShouldBe(1);
        ledger.RecordedEnvelopeSha256(new PunchIdempotencyKey(TenantA, ClientPunchId)).ShouldBe(a.Verification.EnvelopeSha256);
    }

    [Fact]
    public void The_same_envelope_for_another_employee_or_from_another_device_is_a_conflict()
    {
        using var key = new TestKey();
        var ledger = new PunchIdempotencyReference();
        var signature = SignDer(key, Envelope);
        Receive(ledger, key, Envelope, signature, TenantA, Employee, Device);

        Receive(ledger, key, Envelope, signature, TenantA, OtherEmployee, Device).Decision.ShouldNotBeNull()
            .Outcome.ShouldBe(IdempotencyOutcome.ClientPunchIdConflict);
        Receive(ledger, key, Envelope, signature, TenantA, Employee, OtherDevice).Decision.ShouldNotBeNull()
            .Outcome.ShouldBe(IdempotencyOutcome.ClientPunchIdConflict);
        ledger.RecordedCount.ShouldBe(1);
    }

    [Fact]
    public void The_same_ClientPunchId_in_another_tenant_is_a_different_key()
    {
        using var key = new TestKey();
        var ledger = new PunchIdempotencyReference();
        var signature = SignDer(key, Envelope);

        var a = Receive(ledger, key, Envelope, signature, TenantA, Employee, Device);
        var b = Receive(ledger, key, Envelope, signature, TenantB, Employee, Device);

        b.Decision.ShouldNotBeNull().Outcome.ShouldBe(IdempotencyOutcome.NewPunch);
        b.Decision.PunchNumber.ShouldNotBe(a.Decision.ShouldNotBeNull().PunchNumber);
        ledger.RecordedCount.ShouldBe(2);
    }

    [Fact]
    public void The_submission_seen_by_the_idempotency_check_has_no_signature_member()
    {
        // Structural guard: if someone adds the signature to the identity, this fails before any behavior changes.
        var members = typeof(PunchSubmission).GetProperties().Select(p => p.Name).ToArray();

        members.ShouldBe(["Key", "EmployeeId", "DeviceId", "EnvelopeSha256"], ignoreOrder: true);
        typeof(PunchIdempotencyKey).GetProperties().Select(p => p.Name).ShouldBe(["TenantId", "ClientPunchId"], ignoreOrder: true);
    }

    private static JsonNode ReverseMembers(JsonNode node) =>
        node switch
        {
            JsonObject obj => new JsonObject(obj.Reverse().Select(p => new KeyValuePair<string, JsonNode?>(p.Key, p.Value is null ? null : ReverseMembers(p.Value)))),
            JsonArray array => new JsonArray(array.Select(item => item is null ? null : ReverseMembers(item)).ToArray()),
            _ => node.DeepClone(),
        };
}
