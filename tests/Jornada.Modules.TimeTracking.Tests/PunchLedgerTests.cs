using System.Text.Json.Nodes;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>The canonical forms of a web punch: its envelope, hashed for RN-023, and the bodies of <c>PunchRecorded</c> and <c>PunchAttemptRecorded</c> (06 §5.3).</summary>
public sealed class PunchLedgerTests
{
    private static readonly Guid Key = Guid.Parse("0193F2A9-0A1B-7C2D-8E3F-405162738495");

    [Fact]
    public void The_envelope_has_every_field_the_endpoint_accepts_and_an_absent_optional_field_is_the_same_as_a_null_one()
    {
        var bare = new PunchEnvelope(1, Key, "ClockIn", new EnvelopeTime("2027-01-15T09:02:30.000-06:00"), "America/Mexico_City");

        PunchLedger.WebEnvelope(bare).ToJsonString().ShouldBe(
            """{"v":1,"clientPunchId":"0193f2a9-0a1b-7c2d-8e3f-405162738495","type":"ClockIn","time":{"deviceWallClock":"2027-01-15T09:02:30.000-06:00"},"captureTz":"America/Mexico_City"}""",
            "the id in its one canonical form, whatever its spelling in the request");
        var full = PunchLedger.WebEnvelope(bare with { Type = "BreakStart", BreakType = "Meal", AppVersion = "1.0.0" });
        ((string?)full["breakType"]).ShouldBe("Meal");
        ((string?)full["appVersion"]).ShouldBe("1.0.0");
        full.Count.ShouldBe(7);
    }

    [Fact]
    public void The_body_of_PunchRecorded_has_the_29_fields_of_06_read_from_the_columns_of_the_punch()
    {
        var punch = Canonical();
        var verification = PunchVerification.Of(new MethodRequirement([[VerificationMethod.WebIp]]), new Dictionary<VerificationMethod, MethodOutcome>());
        RiskSignal[] signals = [RiskSignals.ClockSkewExceeded(offline: false), RiskSignals.Of(RiskSignalCode.NearDuplicate), RiskSignals.Of(RiskSignalCode.OutOfSequence)];

        var body = PunchLedger.PunchRecordedBody(punch, verification, signals, ipCheck: null);

        body.Select(static field => field.Key).ShouldBe(
        [
            "punchType", "breakType", "segmentKind", "channel", "clientPunchId", "deviceId", "kioskId", "deviceSeq", "occurredAt", "occurredAtSource",
            "deviceWallClock", "receivedAt", "offline", "referenceTz", "captureTz", "workMode", "methods", "geofence", "qr", "ipCheck", "selfieSha256",
            "locationCommitment", "commentCommitment", "ipCommitment", "signals", "status", "envelopeSha256", "deviceSignature", "correctionId",
        ]);
        ((string?)body["punchType"]).ShouldBe("ClockIn");
        ((string?)body["channel"]).ShouldBe("Web");
        ((string?)body["clientPunchId"]).ShouldBe("0193f2a9-0a1b-7c2d-8e3f-405162738495");
        ((string?)body["occurredAt"]).ShouldBe("2027-01-15T15:02:11.482Z");
        ((string?)body["occurredAtSource"]).ShouldBe("ServerReceipt");
        ((string?)body["deviceWallClock"]).ShouldBe("2027-01-15T09:02:30.000-06:00", "the text of the envelope");
        ((string?)body["receivedAt"]).ShouldBe("2027-01-15T15:02:11.482Z");
        ((bool?)body["offline"]).ShouldBe(false);
        ((string?)body["referenceTz"]).ShouldBe("America/Monterrey");
        ((string?)body["captureTz"]).ShouldBe("America/Mexico_City");
        ((string?)body["workMode"]).ShouldBe("Remote");
        body["methods"]!.ToJsonString().ShouldBe("""["WebIp"]""");
        body["signals"]!.ToJsonString().ShouldBe("""["NearDuplicate","ClockSkewExceeded","OutOfSequence"]""", "in the order of the catalogue");
        ((string?)body["status"]).ShouldBe("UnderReview");
        ((string?)body["envelopeSha256"]).ShouldBe(new string('a', 64), "lowercase hex, as the golden vectors");
        foreach (var absent in new[] { "breakType", "segmentKind", "deviceId", "kioskId", "deviceSeq", "geofence", "qr", "ipCheck", "selfieSha256", "locationCommitment", "commentCommitment", "ipCommitment", "deviceSignature", "correctionId" })
        {
            body[absent].ShouldBeNull(absent);
        }
    }

    [Fact]
    public void A_punch_without_the_hash_of_its_envelope_has_no_body()
    {
        var punch = Canonical();
        punch.EnvelopeSha256 = null;

        Should.Throw<ArgumentException>(() => PunchLedger.PunchRecordedBody(punch, PunchVerification.Of(MethodRequirement.Nothing, new Dictionary<VerificationMethod, MethodOutcome>()), [], ipCheck: null));
    }

    [Fact]
    public void RF_VER_009_the_body_of_a_web_punch_has_the_check_of_its_address_with_the_range_of_the_punch_and_the_commitment_of_the_address()
    {
        var range = Guid.Parse("0193F2A9-0A1B-7C2D-8E3F-4051627384AA");
        var webIp = PunchVerification.Of(
            new MethodRequirement([[VerificationMethod.WebIp]]), new Dictionary<VerificationMethod, MethodOutcome> { [VerificationMethod.WebIp] = MethodOutcome.Pass });
        var punch = Canonical();
        punch.AllowedIpRangeId = range;
        punch.IpCommitment = [.. Enumerable.Range(224, 32).Select(static value => (byte)value)];

        var body = PunchLedger.PunchRecordedBody(punch, webIp, [], IpCheck.Allowed(range));

        body["ipCheck"]!.ToJsonString().ShouldBe("""{"result":"Pass","rangeId":"0193f2a9-0a1b-7c2d-8e3f-4051627384aa"}""");
        ((string?)body["ipCommitment"]).ShouldBe("4OHi4-Tl5ufo6err7O3u7_Dx8vP09fb3-Pn6-_z9_v8", "base64url without padding (05 §5.3)");

        // Out of every range, and without an address: the check names no range; a rule without WebIp has no check, but the address is still committed.
        punch.AllowedIpRangeId = null;
        PunchLedger.PunchRecordedBody(punch, webIp, [], IpCheck.NotAllowed)["ipCheck"]!.ToJsonString().ShouldBe("""{"result":"IpNotAllowed","rangeId":null}""");
        PunchLedger.PunchRecordedBody(punch, webIp, [], IpCheck.NoAddress)["ipCheck"]!.ToJsonString().ShouldBe("""{"result":"Indeterminate","rangeId":null}""");
        var withoutWebIp = PunchLedger.PunchRecordedBody(punch, PunchVerification.Of(MethodRequirement.Nothing, new Dictionary<VerificationMethod, MethodOutcome>()), [], ipCheck: null);
        withoutWebIp["ipCheck"].ShouldBeNull();
        ((string?)withoutWebIp["ipCommitment"]).ShouldNotBeNull();
    }

    [Fact]
    public void A_punch_whose_range_is_not_the_one_of_its_check_has_no_body()
    {
        var punch = Canonical();
        punch.AllowedIpRangeId = Guid.CreateVersion7();
        var nothing = PunchVerification.Of(MethodRequirement.Nothing, new Dictionary<VerificationMethod, MethodOutcome>());

        Should.Throw<ArgumentException>(() => PunchLedger.PunchRecordedBody(punch, nothing, [], IpCheck.Allowed(Guid.CreateVersion7())));
        Should.Throw<ArgumentException>(() => PunchLedger.PunchRecordedBody(punch, nothing, [], IpCheck.NotAllowed));
        Should.Throw<ArgumentException>(() => PunchLedger.PunchRecordedBody(punch, nothing, [], ipCheck: null));
    }

    [Fact]
    public void The_body_of_PunchAttemptRecorded_has_the_6_fields_of_06_read_from_the_columns_of_the_attempt()
    {
        var attempt = new PunchAttempt
        {
            Id = Guid.CreateVersion7(),
            EmployeeId = EmployeeId.From(Guid.CreateVersion7()),
            ClientPunchId = Key,
            PunchType = "ClockOut",
            Channel = "Web",
            TrustedOccurredAtUtc = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc),
            Reason = "InactiveEmployment",
            EnvelopeSha256 = Enumerable.Repeat((byte)0xAB, 32).ToArray(),
            LedgerSeq = 3,
            RecordedAtUtc = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc),
            ActorKind = "User",
        };

        var hash = string.Concat(Enumerable.Repeat("ab", 32));
        PunchLedger.PunchAttemptRecordedBody(attempt).ToJsonString().ShouldBe(
            $$"""{"clientPunchId":"0193f2a9-0a1b-7c2d-8e3f-405162738495","punchType":"ClockOut","channel":"Web","occurredAt":"2027-01-15T15:02:11.482Z","reason":"InactiveEmployment","envelopeSha256":"{{hash}}"}""",
            "06 §5.3: the six fields, the hash in lowercase hex as in PunchRecorded");
    }

    private static Punch Canonical() => new()
    {
        Id = Guid.CreateVersion7(),
        EmployeeId = EmployeeId.From(Guid.CreateVersion7()),
        ClientPunchId = Key,
        PunchType = "ClockIn",
        Channel = "Web",
        CapturedOffline = false,
        TrustedOccurredAtUtc = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc),
        TrustedTimeSource = "ServerReceipt",
        ReceivedAtUtc = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc),
        DeviceWallClock = new DateTimeOffset(2027, 1, 15, 9, 2, 30, TimeSpan.FromHours(-6)),
        TimeEvidenceStatus = "ServerObserved",
        CaptureTimeZone = "America/Mexico_City",
        ReferenceTimeZone = "America/Monterrey",
        WorkMode = "Remote",
        InitialStatus = "UnderReview",
        EnvelopeSha256 = Convert.FromHexString(new string('a', 64)),
    };
}
