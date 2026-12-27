using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Domain.Devices;
using Jornada.Modules.TimeTracking.Domain.Sync;
using Jornada.Modules.TimeTracking.Domain.Time;
using NodaTime;
using Shouldly;
using static Jornada.Modules.TimeTracking.Domain.Sync.SubmissionOutcome;

namespace Jornada.Modules.TimeTracking.Tests.Sync;

/// <summary>
/// The pure validation of a synced item (BLK-F1-013 part 13c, 10 §6 step 2) from envelopes signed for real with a P-256 key and anchors sealed with
/// <see cref="TimeToken.Seal"/>: the three rejections, a device of another tenant taken for none, the faults of the server, the token of another user, the
/// binding and the revocation told apart only by what the server observed or sealed, each signal of the steps, their order, the reviews that no threshold
/// lifts, and RN-144 through <see cref="SubmissionValidation.Decide"/>. The base case is CP-30 without its skew: the last sync at 08:00 local (14:00Z) with the
/// counter at 1,000,000 ms, the capture two hours later on the counter with the clock of the device at 10:00 local, received at 12:00 local.
/// </summary>
public sealed class SubmissionValidationTests
{
    private static readonly Guid TenantA = new("0193a000-0000-7000-8000-00000000000a");
    private static readonly Guid TenantB = new("0193b000-0000-7000-8000-00000000000b");
    private static readonly Guid Worker = new("0193f1c0-7a10-7c3e-8b21-5d4e9a6f1b02");
    private static readonly Guid OtherWorker = new("0193f1c0-7a10-7c3e-8b21-5d4e9a6f1b03");
    private static readonly Guid Device = new("0193f1c0-7a11-7d4f-9c32-6e5fab7f2c13");
    private static readonly Guid OtherDevice = new("0193f1c0-7a11-7d4f-9c32-6e5fab7f2c14");
    private static readonly Guid ClientPunch = new("0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15");

    private static readonly Instant BoundAt = Instant.FromUtc(2027, 1, 1, 0, 0);
    private static readonly Instant AnchorAt = Instant.FromUtc(2027, 1, 15, 14, 0);
    private static readonly Instant Ten = Instant.FromUtc(2027, 1, 15, 16, 0);
    private static readonly Instant Received = Instant.FromUtc(2027, 1, 15, 18, 0);

    // Test only: the bytes 0..31; never a key of Key Vault.
    private static readonly byte[] TokenKey = [.. Enumerable.Range(0, 32).Select(static i => (byte)i)];
    private static readonly byte[] OtherTokenKey = [.. Enumerable.Range(32, 32).Select(static i => (byte)i)];

    private static readonly TestDeviceKey DeviceKey = new();
    private static readonly TestDeviceKey OtherKey = new();

    private static readonly ReviewThresholds Defaults = new(Severity.Medium, 50, JustificationOnHigh: false);
    private static readonly RiskSignal SkewOffline = RiskSignals.ClockSkewExceeded(offline: true);

    private static readonly string Template = $$$"""
        {"v":1,"clientPunchId":"{{{ClientPunch}}}","employeeId":"{{{Worker}}}","deviceId":"{{{Device}}}","deviceSeq":311,"type":"ClockIn",
         "time":{"deviceWallClock":"2027-01-15T10:00:00.000-06:00","monotonicNs":"8200000000000","bootId":"57",
                 "lastSync":{"serverInstant":"2027-01-15T14:00:00.000Z","monotonicNs":"1000000000000","bootId":"57","timeToken":"{{{TimeToken.Seal(Device, AnchorAt, TokenKey)}}}"}},
         "captureTz":"America/Mexico_City","evidence":{}}
        """;

    // ---- TST-030 (CP-30) ------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("TST", "TST-030")]
    public void RF_MAR_007_CA1_CP_30_the_counter_gives_ten_and_the_clock_half_an_hour_ahead_sends_the_signed_punch_to_review()
    {
        var candidate = Accept(Item(tree => tree["time"]!["deviceWallClock"] = "2027-01-15T10:30:00.000-06:00"));

        candidate.Time.TrustedAt.ShouldBe(Ten);
        candidate.Time.Source.ShouldBe(TrustedTimeSource.MonotonicEstimate);
        candidate.Time.Status.ShouldBe(TimeEvidenceStatus.AnchoredEstimate);
        candidate.Time.Bound.ShouldBe(new TrustedTimeBound(AnchorAt, Received));
        candidate.Time.ClockSkewSeconds.ShouldBe(1_800);
        candidate.Signals.ShouldBe([SkewOffline]);
        Decide(candidate).Decision.ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 30, Severity.Medium));
    }

    [Fact]
    [Trait("TST", "TST-030")]
    public void CP_30_with_a_reboot_in_between_the_signed_punch_is_unverifiable_and_goes_to_review()
    {
        var candidate = Accept(Item(tree =>
        {
            tree["time"]!["deviceWallClock"] = "2027-01-15T10:30:00.000-06:00";
            tree["time"]!["bootId"] = "58";
        }));

        candidate.Time.Source.ShouldBe(TrustedTimeSource.Unverifiable);
        candidate.Time.Status.ShouldBe(TimeEvidenceStatus.UnanchoredEstimate);
        candidate.Time.AnchorFailure.ShouldBe(AnchorFailure.Reboot);
        candidate.Time.TrustedAt.ShouldBe(Instant.FromUtc(2027, 1, 15, 16, 30));
        candidate.Signals.ShouldBe([RiskSignals.Of(RiskSignalCode.TimeUnverifiable)]);
        Decide(candidate).Decision.ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview);
    }

    // ---- The accepted case ----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_signed_punch_of_the_bound_worker_with_nothing_wrong_is_a_valid_candidate()
    {
        var candidate = Accept(Item());

        candidate.EmployeeId.ShouldBe(Worker);
        candidate.DeviceId.ShouldBe(Device);
        candidate.Envelope.ClientPunchId.ShouldBe(ClientPunch);
        candidate.AtCapture.ShouldBe(DeviceAtCapture.Active);
        candidate.Time.TrustedAt.ShouldBe(Ten);
        candidate.Signals.ShouldBeEmpty();
        candidate.Sequence.ShouldBe(new DeviceSeqCheck(DeviceSeqVerdict.Next, 0, 311));
        candidate.ForcedReview.ShouldBe(ReviewCause.None);
        candidate.EffectiveBreakType.ShouldBeNull();
        candidate.DeclaredCaptureTz.ShouldBe("America/Mexico_City");
        var decision = Decide(candidate);
        decision.Decision.ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 0, null));
        decision.Signals.ShouldBeEmpty();
    }

    [Fact]
    public void The_inputs_and_the_outcomes_write_only_their_name_so_no_tenant_worker_key_or_envelope_reaches_a_log()
    {
        Item().ToString().ShouldBe(nameof(SyncItem));
        Snapshot().ToString().ShouldBe(nameof(DeviceSnapshot));
        Context().ToString().ShouldBe(nameof(SubmissionContext));
        Accept(Item()).ToString().ShouldBe(nameof(Candidate));
    }

    // ---- Rejections: only three -----------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"v":2}""")]
    [InlineData("""{"v":1,"clientPunchId":"x"}""")]
    public void An_envelope_that_is_not_one_of_version_1_is_rejected_with_its_refusal_and_nothing_of_it(string json)
    {
        var rejected = Outcome(new SyncItem(Encoding.UTF8.GetBytes(json), "MEUCIQ")).ShouldBeOfType<Rejected>();

        rejected.Reason.ShouldBe(SubmissionRejection.MalformedEnvelope);
        rejected.Refusal.ShouldNotBeNull();
        (rejected.ClientPunchId, rejected.ClaimedEmployeeId, rejected.ClaimedDeviceId, rejected.EnvelopeSha256).ShouldBe((null, null, null, null));
    }

    [Fact]
    public void A_device_the_server_does_not_know_or_none_at_all_is_rejected_with_the_claimed_ids_and_the_hash()
    {
        var unknown = Outcome(Item(), devices: new Dictionary<Guid, DeviceSnapshot>()).ShouldBeOfType<Rejected>();
        var none = Outcome(Item(tree => tree["deviceId"] = null)).ShouldBeOfType<Rejected>();

        unknown.Reason.ShouldBe(SubmissionRejection.UnknownDevice);
        unknown.Refusal.ShouldBeNull();
        (unknown.ClientPunchId, unknown.ClaimedEmployeeId, unknown.ClaimedDeviceId).ShouldBe((ClientPunch, Worker, Device));
        unknown.EnvelopeSha256!.Value.ToArray().ShouldBe(Envelopes.Read(Item().Envelope.ToArray()).Canonical.EnvelopeSha256.ToArray());
        none.Reason.ShouldBe(SubmissionRejection.UnknownDevice);
        none.ClaimedDeviceId.ShouldBeNull();
    }

    public static TheoryData<string> BadSignatures() => new() { "another key", "a changed member", "P1363", "not base64url", "absent" };

    [Theory]
    [MemberData(nameof(BadSignatures))]
    public void A_signature_that_is_malformed_or_does_not_verify_with_the_registered_key_is_rejected(string bad)
    {
        var good = Item();
        var item = bad switch
        {
            "another key" => Item(signer: OtherKey),
            "a changed member" => good with { Envelope = Encoding.UTF8.GetBytes(Write(Tree(tree => tree["deviceSeq"] = 312))) },
            "P1363" => good with { Signature = Base64Url.EncodeToString(DeviceKey.SignP1363(Envelopes.JcsOf(Write(Tree())))) },
            "not base64url" => good with { Signature = "MEUC+IQ=" },
            _ => good with { Signature = null },
        };

        var rejected = Outcome(item).ShouldBeOfType<Rejected>();

        rejected.Reason.ShouldBe(SubmissionRejection.SignatureInvalid);
        rejected.ClaimedDeviceId.ShouldBe(Device);
    }

    [Theory]
    [InlineData("a genuine signature")]
    [InlineData("another key")]
    [InlineData("a key off the curve")]
    public void A_device_of_another_tenant_is_taken_for_none_at_all_before_its_key_is_used(string case_)
    {
        var foreign = Snapshot() with { TenantId = TenantB };
        var (item, device) = case_ switch
        {
            "a genuine signature" => (Item(), foreign),
            "another key" => (Item(signer: OtherKey), foreign),
            _ => (Item(), foreign with { PublicKeyX = new byte[32], PublicKeyY = new byte[32] }),
        };

        var rejected = Outcome(item, Devices(device)).ShouldBeOfType<Rejected>();
        var none = Outcome(item, new Dictionary<Guid, DeviceSnapshot>()).ShouldBeOfType<Rejected>();

        Public(rejected).ShouldBe(Public(none));
        rejected.Reason.ShouldBe(SubmissionRejection.UnknownDevice);
    }

    // ---- Faults of the server: never a rejection ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_registered_key_off_the_curve_of_a_device_of_the_tenant_is_a_fault_of_the_server_whatever_the_signature()
    {
        var broken = Snapshot() with { PublicKeyX = new byte[32], PublicKeyY = new byte[32] };
        var devices = new Dictionary<Guid, DeviceSnapshot> { [Device] = broken };

        foreach (var item in new[] { Item(), Item(signer: OtherKey), Item() with { Signature = null } })
        {
            var fault = Outcome(item, devices).ShouldBeOfType<ServerFault>();
            (fault.Fault, fault.ClientPunchId, fault.DeviceId).ShouldBe((SubmissionFault.MalformedKey, ClientPunch, Device));
        }
    }

    [Fact]
    public void An_envelope_of_a_kiosk_is_never_rejected_nor_taken_for_a_phone_while_the_kiosk_path_does_not_exist()
    {
        static void Kiosk(JsonObject tree) => tree["evidence"]!["kioskIdentification"] = new JsonObject { ["method"] = "Pin", ["employeeNumber"] = "E-1001" };

        foreach (var outcome in new[]
                 {
                     Outcome(Item(Kiosk)),
                     Outcome(Item(Kiosk, signer: OtherKey), devices: new Dictionary<Guid, DeviceSnapshot>()),
                     Outcome(Item(tree => { Kiosk(tree); tree["deviceId"] = null; })),
                 })
        {
            outcome.ShouldBeOfType<ServerFault>().Fault.ShouldBe(SubmissionFault.KioskSyncUnavailable);
        }
    }

    // ---- The order of the steps -----------------------------------------------------------------------------------------------------------------------------

    public static TheoryData<string, string> SeveralFailures() => new()
    {
        { "malformed, unknown device", "MalformedEnvelope" },
        { "unknown device, bad signature", "UnknownDevice" },
        { "other tenant, bad signature", "UnknownDevice" },
        { "bad signature, another sender", "SignatureInvalid" },
        { "another sender, sealed after revocation", "NotFromBoundWorker" },
        { "binding after receipt, sealed after revocation", "ServerFault" },
    };

    [Theory]
    [MemberData(nameof(SeveralFailures))]
    public void An_envelope_that_fails_several_checks_gets_the_first_one_in_the_order_of_10(string failures, string expected)
    {
        var sealedAfter = Snapshot() with { Status = DeviceStatus.Revoked, RevokedAt = AnchorAt - Duration.FromHours(1) };
        var another = Context() with { TokenEmployeeId = OtherWorker };
        var outcome = failures switch
        {
            "malformed, unknown device" => Outcome(new SyncItem(Encoding.UTF8.GetBytes("""{"v":1}"""), null), new Dictionary<Guid, DeviceSnapshot>()),
            "unknown device, bad signature" => Outcome(Item(signer: OtherKey), new Dictionary<Guid, DeviceSnapshot>()),
            "other tenant, bad signature" => Outcome(Item(signer: OtherKey), Devices(Snapshot() with { TenantId = TenantB })),
            "bad signature, another sender" => Outcome(Item(signer: OtherKey), context: another),
            "another sender, sealed after revocation" => Outcome(Item(), Devices(sealedAfter), another),
            _ => Outcome(
                Item(),
                Devices(sealedAfter with { Facts = Facts() with { BoundAt = AnchorAt - Duration.FromHours(2) } }),
                Context() with { ServerReceivedAt = AnchorAt - Duration.FromHours(3) }),
        };

        (outcome switch { Rejected rejected => rejected.Reason.ToString(), _ => outcome.ToString() }).ShouldBe(expected);
    }

    // ---- The revocation and the binding: only what the server observed or sealed decides (RN-007, RN-151, 11a question 10) ---------------------------------

    [Theory]
    [InlineData(0, "2027-01-15T10:00:00.000-06:00")]
    [InlineData(-1, "2027-01-15T10:00:00.000-06:00")]
    [InlineData(0, "2027-01-15T07:00:00.000-06:00")]
    public void An_anchor_sealed_at_or_after_the_revocation_does_not_prove_when_the_capture_happened_so_the_punch_is_kept_in_review_with_its_cause(
        int millisecondsFromAnchor,
        string claimedWallClock)
    {
        var revoked = Snapshot() with
        {
            Status = DeviceStatus.Replaced,
            RevokedAt = AnchorAt + Duration.FromMilliseconds(millisecondsFromAnchor),
            Policy = Lenient(),
        };

        var candidate = Accept(Item(tree => tree["time"]!["deviceWallClock"] = claimedWallClock), Devices(revoked));

        candidate.ForcedReview.ShouldBe(ReviewCause.RevokedBeforeReceipt | ReviewCause.AnchorAfterRevocation);
        candidate.Signals.Select(static signal => signal.Code).ShouldNotContain(RiskSignalCode.DeviceRevokedAfterCapture);
        (candidate.EmployeeId, candidate.DeviceId, candidate.Time.TrustedAt).ShouldBe((Worker, Device, Ten));
        Decide(candidate).Decision.ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2 * 3_600_000)]
    [InlineData(4 * 3_600_000)]
    public void An_estimate_alone_never_places_the_capture_on_a_side_of_a_revocation_before_the_receipt_the_punch_is_kept_in_review(int millisecondsFromAnchor)
    {
        var revoked = Snapshot() with
        {
            Status = DeviceStatus.Revoked,
            RevokedAt = AnchorAt + Duration.FromMilliseconds(millisecondsFromAnchor),
            Policy = Lenient(),
        };

        var candidate = Accept(Item(), Devices(revoked));

        candidate.ForcedReview.ShouldBe(ReviewCause.RevokedBeforeReceipt);
        RiskSignal[] expected = revoked.RevokedAt > Ten ? [RiskSignals.Of(RiskSignalCode.DeviceRevokedAfterCapture)] : [];
        candidate.Signals.ShouldBe(expected);
        candidate.Time.TrustedAt.ShouldBe(Ten);
        Decide(candidate).Decision.ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview);
    }

    [Fact]
    public void RF_VER_013_CA2_an_envelope_received_before_the_revocation_is_kept_with_DeviceRevokedAfterCapture()
    {
        var revoked = Snapshot() with { Status = DeviceStatus.Revoked, RevokedAt = Received + Duration.FromMilliseconds(1) };

        var candidate = Accept(Item(), Devices(revoked));

        candidate.AtCapture.ShouldBe(DeviceAtCapture.RevokedAfterCapture);
        candidate.Signals.ShouldBe([RiskSignals.Of(RiskSignalCode.DeviceRevokedAfterCapture)]);
        candidate.ForcedReview.ShouldBe(ReviewCause.None);
        Decide(candidate).Decision.ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void A_binding_recorded_after_the_receipt_is_a_fault_of_the_server_never_an_attempt_and_one_at_the_receipt_is_not(int millisecondsFromReceipt)
    {
        var bound = Snapshot() with { Facts = Facts() with { BoundAt = Received + Duration.FromMilliseconds(millisecondsFromReceipt) } };

        var outcome = Outcome(Item(), Devices(bound));

        if (millisecondsFromReceipt > 0)
        {
            var fault = outcome.ShouldBeOfType<ServerFault>();
            (fault.Fault, fault.ClientPunchId, fault.DeviceId).ShouldBe((SubmissionFault.BindingAfterReceipt, ClientPunch, Device));
        }
        else
        {
            outcome.ShouldBeOfType<Candidate>().ForcedReview.ShouldBe(ReviewCause.EstimateBeforeBinding);
        }
    }

    [Fact]
    public void An_estimate_alone_before_the_binding_keeps_the_punch_in_review_whatever_the_thresholds_without_a_signal_nor_a_new_time()
    {
        var bound = Snapshot() with { Facts = Facts() with { BoundAt = Received }, Policy = Lenient() };

        var candidate = Accept(Item(), Devices(bound));

        candidate.AtCapture.ShouldBe(DeviceAtCapture.BeforeBinding);
        candidate.ForcedReview.ShouldBe(ReviewCause.EstimateBeforeBinding);
        candidate.Signals.ShouldBeEmpty();
        candidate.Time.TrustedAt.ShouldBe(Ten);
        Decide(candidate).Decision.ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 0, null));
    }

    // ---- The identity (07 §4.3) -----------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_token_of_a_user_who_is_not_the_bound_worker_stores_and_acknowledges_nothing_so_the_queue_keeps_the_item(bool otherIsAnEmployee)
    {
        var another = Context() with { TokenEmployeeId = otherIsAnEmployee ? OtherWorker : null };

        var held = Outcome(Item(), context: another).ShouldBeOfType<NotFromBoundWorker>();
        var claimingTheSender = Outcome(Item(tree => tree["employeeId"] = OtherWorker.ToString()), context: another);

        (held.ClientPunchId, held.DeviceId).ShouldBe((ClientPunch, Device));
        held.EnvelopeSha256.ToArray().ShouldBe(Envelopes.Read(Item().Envelope.ToArray()).Canonical.EnvelopeSha256.ToArray());
        claimingTheSender.ShouldBeOfType<NotFromBoundWorker>();
    }

    [Fact]
    public void An_employeeId_of_another_worker_in_the_envelope_is_kept_for_the_bound_worker_with_DeviceMismatch_and_always_in_review()
    {
        var lenient = Snapshot() with { Policy = Lenient() };

        var candidate = Accept(Item(tree => tree["employeeId"] = OtherWorker.ToString()), Devices(lenient));
        var withoutOne = Accept(Item(tree => tree["employeeId"] = null));

        candidate.EmployeeId.ShouldBe(Worker);
        candidate.Signals.ShouldBe([RiskSignals.Of(RiskSignalCode.DeviceMismatch)]);
        candidate.ForcedReview.ShouldBe(ReviewCause.EmployeeMismatch);
        var record = Decide(candidate).Decision.ShouldBeOfType<PunchDecision.Record>();
        (record.Status, record.MaxSeverity).ShouldBe((PunchStatus.UnderReview, Severity.Medium));
        (withoutOne.Signals.Count, withoutOne.ForcedReview).ShouldBe((0, ReviewCause.None));
    }

    // ---- The trusted time -----------------------------------------------------------------------------------------------------------------------------------

    public static TheoryData<string, string> Anchors() => new()
    {
        { "no lastSync", "TokenMissing" },
        { "null token", "TokenMissing" },
        { "sealed with a retired key", "TokenInvalid" },
        { "sealed for another device", "TokenInvalid" },
        { "no key in force", "TokenInvalid" },
        { "no key in force, null token", "TokenMissing" },
        { "two keys in force", "None" },
    };

    [Theory]
    [MemberData(nameof(Anchors))]
    public void The_seal_of_the_anchor_is_checked_for_the_authenticated_device_with_the_keys_in_force(string anchor, string reason)
    {
        var item = anchor switch
        {
            "no lastSync" => Item(tree => tree["time"]!.AsObject().Remove("lastSync")),
            "null token" or "no key in force, null token" => Item(tree => tree["time"]!["lastSync"]!["timeToken"] = null),
            "sealed with a retired key" => Item(tree => tree["time"]!["lastSync"]!["timeToken"] = TimeToken.Seal(Device, AnchorAt, OtherTokenKey)),
            "sealed for another device" => Item(tree => tree["time"]!["lastSync"]!["timeToken"] = TimeToken.Seal(OtherDevice, AnchorAt, TokenKey)),
            _ => Item(),
        };
        IReadOnlyList<ReadOnlyMemory<byte>> keys = anchor switch
        {
            "no key in force" or "no key in force, null token" => [],
            "two keys in force" => [OtherTokenKey, TokenKey],
            _ => [TokenKey],
        };

        var candidate = Accept(item, context: Context() with { TimeTokenKeys = keys });

        candidate.Time.UncertaintyReason.ShouldBe(reason);
        candidate.Signals.Contains(RiskSignals.Of(RiskSignalCode.TimeUnverifiable)).ShouldBe(reason != "None");
    }

    [Fact]
    public void Without_an_anchor_the_offset_the_server_measured_corrects_the_clock_and_the_estimate_past_the_receipt_is_clamped()
    {
        var corrected = Accept(Item(tree => tree["time"]!.AsObject().Remove("lastSync")), Devices(Snapshot() with { LastClockOffsetMs = 60_000 }));
        var ahead = Accept(Item(tree =>
        {
            tree["time"]!.AsObject().Remove("lastSync");
            tree["time"]!["deviceWallClock"] = "2027-01-15T13:00:00.000-06:00";
        }));

        (corrected.Time.Source, corrected.Time.TrustedAt).ShouldBe((TrustedTimeSource.DeviceClockCorrected, Ten - Duration.FromMinutes(1)));
        (ahead.Time.ClampedToReceipt, ahead.Time.TrustedAt).ShouldBe((true, Received));
        ahead.Signals.ShouldBe([RiskSignals.Of(RiskSignalCode.TimeUnverifiable), SkewOffline]);
    }

    // ---- The offline window and the device (D25, 05 §6.6, 06 §3.6.1) ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("StrongBox", 72, 72 * 3_600_000L, false)]
    [InlineData("StrongBox", 72, (72 * 3_600_000L) + 1, true)]
    [InlineData("TEE", 168, 80 * 3_600_000L, false)]
    [InlineData("TEE", 168, (168 * 3_600_000L) + 1, true)]
    [InlineData("Software", 72, 24 * 3_600_000L, false)]
    [InlineData("Software", 72, 30 * 3_600_000L, true)]
    [InlineData("Software", 12, 13 * 3_600_000L, true)]
    public void The_delay_passes_the_offline_window_of_the_device(string storage, int windowHours, long delayMs, bool exceeded)
    {
        var device = Snapshot() with
        {
            Facts = Facts() with { TrustedKeyStorage = Enum.Parse<DeviceKeyStorage>(storage) },
            Policy = Policy() with { OfflineMaxWindowHours = windowHours },
        };

        var candidate = Accept(Item(), Devices(device), Context() with { ServerReceivedAt = Ten + Duration.FromMilliseconds(delayMs) });

        candidate.Signals.Contains(RiskSignals.Of(RiskSignalCode.OfflineDelayExceeded)).ShouldBe(exceeded);
        candidate.Signals.Contains(RiskSignals.Of(RiskSignalCode.WeakKeyStorage)).ShouldBe(storage == "Software");
    }

    [Fact]
    public void RF_MAR_006_CA2_a_signed_punch_of_80_hours_ago_with_a_window_of_72_is_kept_in_review_with_OfflineDelayExceeded()
    {
        var candidate = Accept(Item(), context: Context() with { ServerReceivedAt = Ten + Duration.FromHours(80) });

        candidate.Signals.ShouldBe([RiskSignals.Of(RiskSignalCode.OfflineDelayExceeded)]);
        Decide(candidate).Decision.ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview);
    }

    [Fact]
    public void RN_008_and_CP_30_a_late_or_an_unanchored_punch_stays_in_review_even_when_the_tenant_raises_the_thresholds()
    {
        var lenient = Devices(Snapshot() with { Policy = Lenient() });

        var late = Accept(Item(), lenient, Context() with { ServerReceivedAt = Ten + Duration.FromHours(80) });
        var unanchored = Accept(Item(tree => tree["time"]!["bootId"] = "58"), lenient);
        var onTime = Accept(Item(), lenient);

        late.ForcedReview.ShouldBe(ReviewCause.PastOfflineWindow);
        unanchored.ForcedReview.ShouldBe(ReviewCause.UnverifiableTime);
        Decide(late).Decision.ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 30, Severity.Medium));
        Decide(unanchored).Decision.ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 30, Severity.Medium));
        Decide(onTime).Decision.ShouldBe(new PunchDecision.Record(PunchStatus.Valid, false, 0, null));
    }

    [Fact]
    public void The_signals_of_the_steps_come_in_their_order_each_once()
    {
        var device = Snapshot() with
        {
            Status = DeviceStatus.Revoked,
            RevokedAt = Ten + Duration.FromHours(1),
            Facts = new(DeviceKeyStorage.Software, AttestationResult.Failed, Ten - Duration.FromHours(1), IsChange: true, RequiresHrApproval: false, null),
        };
        var item = Item(tree =>
        {
            tree["employeeId"] = OtherWorker.ToString();
            tree["time"]!["bootId"] = "58";
            tree["deviceSeq"] = 320;
        });

        var candidate = Accept(item, Devices(device), Context() with { ServerReceivedAt = Ten + Duration.FromHours(30) });

        candidate.Signals.Select(static signal => signal.Code).ShouldBe(
        [
            RiskSignalCode.DeviceMismatch, RiskSignalCode.TimeUnverifiable, RiskSignalCode.DeviceRevokedAfterCapture, RiskSignalCode.OfflineDelayExceeded,
            RiskSignalCode.WeakKeyStorage, RiskSignalCode.DeviceIntegrityFailed, RiskSignalCode.NewDevice, RiskSignalCode.SequenceGap,
        ]);
    }

    // ---- deviceSeq (05 §6.2, 08 F08) ------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(310L, 311L, false, "Next", false)]
    [InlineData(300L, 311L, false, "Gap", true)]
    [InlineData(320L, 311L, false, "Behind", true)]
    [InlineData(311L, 311L, false, "Behind", true)]
    [InlineData(320L, 311L, true, "Repeat", true)]
    [InlineData(null, 311L, false, "First", false)]
    [InlineData(310L, null, false, "Absent", false)]
    public void The_sequence_is_checked_against_the_facts_the_caller_serialized(long? last, long? seq, bool repeated, string verdict, bool signal)
    {
        (long Seq, Guid Punch)? asked = null;
        var facts = new DeviceSequenceFacts(last, (sequence, punch) =>
        {
            asked = (sequence, punch);
            return repeated;
        });

        var candidate = Accept(Item(tree => tree["deviceSeq"] = seq), context: Context() with { Sequence = facts });

        candidate.Sequence.Verdict.ShouldBe(Enum.Parse<DeviceSeqVerdict>(verdict));
        candidate.Sequence.RaisesSecurityEvent.ShouldBe(verdict == "Repeat");
        candidate.Signals.Contains(RiskSignals.Of(RiskSignalCode.SequenceGap)).ShouldBe(signal);
        asked.ShouldBe(seq is { } s ? ((long, Guid)?)(s, ClientPunch) : null);
    }

    // ---- What the punch stores ------------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ClockIn", "Meal", null, true)]
    [InlineData("ClockOut", "Rest", null, true)]
    [InlineData("BreakStart", "Meal", "Meal", false)]
    [InlineData("BreakStart", null, null, false)]
    [InlineData("BreakEnd", null, null, false)]
    public void A_breakType_goes_only_with_a_BreakStart_otherwise_none_is_stored_and_the_punch_goes_to_review(
        string type,
        string? breakType,
        string? stored,
        bool review)
    {
        var candidate = Accept(Item(tree =>
        {
            tree["type"] = type;
            tree["breakType"] = breakType;
        }));

        candidate.EffectiveBreakType.ShouldBe(stored);
        candidate.Envelope.BreakType.ShouldBe(breakType);
        candidate.ForcedReview.HasFlag(ReviewCause.BreakTypeMismatch).ShouldBe(review);
    }

    [Theory]
    [InlineData("America/Tijuana", "America/Tijuana")]
    [InlineData("Mars/Olympus_Mons", null)]
    [InlineData("america/mexico_city", null)]
    public void A_declared_zone_is_kept_only_when_the_time_zone_database_knows_it(string declared, string? kept)
    {
        var candidate = Accept(Item(tree => tree["captureTz"] = declared));

        candidate.DeclaredCaptureTz.ShouldBe(kept);
        candidate.Envelope.CaptureTz.ShouldBe(declared);
    }

    // ---- RN-144 ---------------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void RN_144_joins_the_signals_of_the_path_each_code_once_and_keeps_its_attempts_and_rejects()
    {
        var candidate = Accept(Item(tree => tree["time"]!["deviceWallClock"] = "2027-01-15T10:30:00.000-06:00"));
        RiskSignal[] path = [RiskSignals.Of(RiskSignalCode.LowLocationAccuracy), RiskSignals.ClockSkewExceeded(offline: false)];

        var joined = SubmissionValidation.Decide(candidate, null, true, VerificationOutcome.Pass, false, path);
        var inactive = SubmissionValidation.Decide(candidate with { ForcedReview = ReviewCause.EmployeeMismatch }, null, false, VerificationOutcome.Pass, false, []);
        var falseQr = SubmissionValidation.Decide(candidate, AttemptReason.QrSignatureInvalid, true, VerificationOutcome.Pass, false, []);
        var failed = SubmissionValidation.Decide(Accept(Item()), null, true, VerificationOutcome.Fail, false, []);

        joined.Signals.ShouldBe([SkewOffline, RiskSignals.Of(RiskSignalCode.LowLocationAccuracy)]);
        joined.Decision.ShouldBe(new PunchDecision.Record(PunchStatus.UnderReview, false, 40, Severity.Medium));
        inactive.Decision.ShouldBe(new PunchDecision.Attempt(AttemptReason.InactiveEmployment));
        falseQr.Decision.ShouldBe(new PunchDecision.Attempt(AttemptReason.QrSignatureInvalid));
        failed.Decision.ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview);
    }

    // ---- Invariant 9 ----------------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_outcome_and_what_comes_in_write_only_the_name_of_their_type()
    {
        var item = Item(tree => tree["comment"] = "Juana Pérez, CURP PEXJ800101");
        var outcomes = new SubmissionOutcome[]
        {
            Outcome(item),
            Outcome(item, new Dictionary<Guid, DeviceSnapshot>()),
            Outcome(item, context: Context() with { TokenEmployeeId = OtherWorker }),
        };

        outcomes.Select(static outcome => outcome.ToString()).ShouldBe(["Candidate", "Rejected", "NotFromBoundWorker"]);
        (item.ToString(), Snapshot().ToString()).ShouldBe(("SyncItem", "DeviceSnapshot"));
    }

    // ---- Fixtures -------------------------------------------------------------------------------------------------------------------------------------------

    private static JsonObject Tree(Action<JsonObject>? change = null)
    {
        var tree = JsonNode.Parse(Template)!.AsObject();
        change?.Invoke(tree);
        return tree;
    }

    private static string Write(JsonObject tree) => tree.ToJsonString();

    // Signed for real: ES256 in DER over the JCS of the text sent, as the device does (07 §4.3).
    private static SyncItem Item(Action<JsonObject>? change = null, TestDeviceKey? signer = null)
    {
        var json = Write(Tree(change));
        return new SyncItem(Encoding.UTF8.GetBytes(json), Base64Url.EncodeToString((signer ?? DeviceKey).SignDer(Envelopes.JcsOf(json))));
    }

    private static BoundDeviceFacts Facts() => new(DeviceKeyStorage.StrongBox, AttestationResult.Verified, BoundAt, IsChange: false, RequiresHrApproval: false, null);

    private static SyncPolicy Policy() => new(Duration.FromSeconds(300), 72, Defaults);

    // A tenant that raised both thresholds: only a forced review sends a punch to review.
    private static SyncPolicy Lenient() => Policy() with { ReviewThresholds = new(Severity.High, 100, false) };

    // What a rejection shows outside: its reason and the claimed columns, the hash as hex.
    private static (SubmissionRejection, Guid?, Guid?, Guid?, string?) Public(Rejected rejected) => (
        rejected.Reason,
        rejected.ClientPunchId,
        rejected.ClaimedEmployeeId,
        rejected.ClaimedDeviceId,
        rejected.EnvelopeSha256 is { } hash ? Convert.ToHexString(hash.Span) : null);

    // The key as 11a reads the JWK the device registered.
    private static DeviceSnapshot Snapshot()
    {
        var jwk = $$"""{"kty":"EC","crv":"P-256","x":"{{Base64Url.EncodeToString(DeviceKey.X)}}","y":"{{Base64Url.EncodeToString(DeviceKey.Y)}}"}""";
        using var document = JsonDocument.Parse(jwk);
        DevicePublicKey.TryRead(document.RootElement, out var key).ShouldBeNull();
        return new(TenantA, Worker, key!.X.ToArray(), key.Y.ToArray(), DeviceStatus.Active, null, Facts(), null, Policy());
    }

    private static Dictionary<Guid, DeviceSnapshot> Devices(DeviceSnapshot device) => new() { [Device] = device };

    private static SubmissionContext Context() => new(TenantA, Worker, Received, [TokenKey], new DeviceSequenceFacts(310, static (_, _) => false));

    private static SubmissionOutcome Outcome(SyncItem item, IReadOnlyDictionary<Guid, DeviceSnapshot>? devices = null, SubmissionContext? context = null) =>
        SubmissionValidation.Validate(item, devices ?? Devices(Snapshot()), context ?? Context(), JcsCanonicalJson.Instance);

    private static Candidate Accept(SyncItem item, IReadOnlyDictionary<Guid, DeviceSnapshot>? devices = null, SubmissionContext? context = null) =>
        Outcome(item, devices, context).ShouldBeOfType<Candidate>();

    private static SyncDecision Decide(Candidate candidate) => SubmissionValidation.Decide(candidate, null, true, VerificationOutcome.Pass, false, []);
}
