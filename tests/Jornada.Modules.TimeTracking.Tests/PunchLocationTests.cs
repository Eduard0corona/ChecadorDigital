using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The location of the web envelope (07 <c>EnvelopeEvidence.location</c>, RF-VER-001; BLK-F1-010 part 10d-1): its shape, its place in the canonical
/// envelope (RN-023), the method <c>FreeLocation</c>, the row of <c>time.PunchLocation</c> with its commitment (05 §5.3, D34) and the commitment in the body
/// of <c>PunchRecorded</c>.
/// </summary>
public sealed class PunchLocationTests
{
    private static readonly Guid Key = Guid.Parse("0193F2A9-0A1B-7C2D-8E3F-405162738495");

    private static readonly LocationEvidence Culiacan = new("24.8090650", "-107.3940120", 12, "2027-01-15T15:01:55.000Z", Mocked: false, Approximate: false);

    [Fact]
    public void An_envelope_without_a_location_or_with_a_valid_one_is_valid()
    {
        Errors(null).ShouldBeEmpty();
        Errors(new EnvelopeEvidence()).ShouldBeEmpty();
        Errors(new EnvelopeEvidence(Culiacan)).ShouldBeEmpty();
        Errors(new EnvelopeEvidence(Culiacan with { Mocked = true, Approximate = true, AccuracyM = LocationReading.MaxAccuracyM })).ShouldBeEmpty(
            "a simulated, approximate or coarse reading is a reading: its signals send the punch to review, they do not refuse it (D18)");
    }

    [Fact]
    public void PRV_015_a_malformed_reading_names_each_field_and_never_repeats_what_came()
    {
        var malformed = new LocationEvidence("24.80906501", "-180.5", -1, "2027-01-15T15:01:55Z", Mocked: false, Approximate: false);

        var errors = Errors(new EnvelopeEvidence(malformed)).ToList();

        errors.Select(static error => error.Field).ShouldBe(
            ["envelope.evidence.location.lat", "envelope.evidence.location.lon", "envelope.evidence.location.accuracyM", "envelope.evidence.location.fixAt"]);
        foreach (var (field, message) in errors)
        {
            message.ShouldNotContain("24.809", Case.Sensitive, field);
            message.ShouldNotContain("180.5", Case.Sensitive, field);
        }

        Errors(new EnvelopeEvidence(Culiacan with { Lat = null!, Lon = null!, FixAt = null! })).Count().ShouldBe(3, "a string left out reads as null");
    }

    [Fact]
    public void The_location_enters_the_canonical_envelope_as_written_and_without_one_the_envelope_is_the_one_it_was()
    {
        var bare = Envelope(null);
        var before = PunchLedger.WebEnvelope(bare).ToJsonString();
        PunchLedger.WebEnvelope(bare with { Evidence = new EnvelopeEvidence() }).ToJsonString().ShouldBe(before, "an empty evidence is no location");
        PunchLedger.WebEnvelope(bare with { Evidence = new EnvelopeEvidence(Location: null) }).ToJsonString().ShouldBe(before);

        var located = PunchLedger.WebEnvelope(bare with { Evidence = new EnvelopeEvidence(Culiacan) });

        located["evidence"]!.ToJsonString().ShouldBe(
            """{"location":{"lat":"24.8090650","lon":"-107.3940120","accuracyM":12,"fixAt":"2027-01-15T15:01:55.000Z","mocked":false,"approximate":false}}""",
            "the degrees as the strings of 07, with their trailing zeros: another spelling is another envelope (RN-023 b)");
        PunchLedger.WebEnvelope(bare with { Evidence = new EnvelopeEvidence(Culiacan with { Lat = "24.809065" }) }).ToJsonString()
            .ShouldNotBe(located.ToJsonString());
    }

    [Fact]
    public async Task RN_142_the_method_FreeLocation_passes_with_a_reading_and_fails_without_one()
    {
        var evaluator = new FreeLocationEvaluator();
        evaluator.Method.ShouldBe(VerificationMethod.FreeLocation);

        (await OutcomeAsync(evaluator, Reading(Culiacan))).ShouldBe(MethodOutcome.Pass);
        (await OutcomeAsync(evaluator, Reading(Culiacan with { Mocked = true }))).ShouldBe(MethodOutcome.Pass, "RF-VER-003 CA2: its High signal sends it to review");
        (await OutcomeAsync(evaluator, null)).ShouldBe(MethodOutcome.Fail, "no reading: recorded \"en revisión\", never discarded (D18)");
    }

    [Fact]
    public async Task D34_the_row_keeps_the_reading_encrypted_with_its_salt_for_90_days_and_the_punch_keeps_its_commitment()
    {
        var punch = Guid.CreateVersion7();
        var capturedAt = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc);
        var reading = Reading(Culiacan with { Mocked = true, Approximate = true })!;
        var encryptor = new RecordingEncryptor();

        var (row, commitment) = await PunchLocations.NewAsync(encryptor, punch, reading, capturedAt, TestContext.Current.CancellationToken);

        encryptor.Calls.ShouldHaveSingleItem().ShouldBe(("time.PunchLocation|CoordinatesCipher", punch, "lat=24.8090650|lon=-107.3940120|acc=12|fix=2027-01-15T15:01:55.000Z"));
        row.PunchId.ShouldBe(punch);
        row.CapturedAtUtc.ShouldBe(capturedAt);
        row.CoordinatesCipher.ShouldBe(encryptor.Cipher);
        row.KeyVersion.ShouldBe(7, "the version in the header of the cipher");
        row.AccuracyM.ShouldBe(12);
        row.IsMocked.ShouldBeTrue();
        row.IsApproximate.ShouldBeTrue();
        row.DistanceToGeofenceM.ShouldBeNull("the evaluation of the geofences fills it (part 10d-2)");
        row.RetainUntilUtc.ShouldBe(capturedAt.AddDays(90), "R-GEO by default (D34)");
        row.SuppressedAtUtc.ShouldBeNull();
        row.Salt.ShouldNotBeNull().Length.ShouldBe(32);
        commitment.ShouldBe(HMACSHA256.HashData(row.Salt, Encoding.UTF8.GetBytes(reading.Message)), "05 §5.3: the commitment of the text the cipher keeps");

        var (other, _) = await PunchLocations.NewAsync(encryptor, punch, reading, capturedAt, TestContext.Current.CancellationToken);
        other.Salt.ShouldNotBe(row.Salt, "a new random salt for every reading");
    }

    [Fact]
    public void The_version_of_the_key_is_read_from_the_header_of_the_cipher_and_anything_else_is_refused()
    {
        EncryptedValues.KeyVersionOf(RecordingEncryptor.Header(2027, 513)).ShouldBe(513, "big endian, after the format and the year");
        Should.Throw<ArgumentException>(() => EncryptedValues.KeyVersionOf(new byte[5]));
        Should.Throw<ArgumentException>(() => EncryptedValues.KeyVersionOf([0x02, 0x07, 0xEB, 0x00, 0x07, 0x00]));
    }

    [Fact]
    public void The_body_of_PunchRecorded_carries_the_commitment_of_the_location_in_base64url_without_padding()
    {
        var commitment = Enumerable.Range(0, 32).Select(static value => (byte)(value * 7)).ToArray();
        var punch = new Punch
        {
            Id = Guid.CreateVersion7(),
            EmployeeId = EmployeeId.From(Guid.CreateVersion7()),
            ClientPunchId = Key,
            PunchType = "ClockIn",
            Channel = "Web",
            TrustedOccurredAtUtc = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc),
            TrustedTimeSource = "ServerReceipt",
            ReceivedAtUtc = new DateTime(2027, 1, 15, 15, 2, 11, 482, DateTimeKind.Utc),
            TimeEvidenceStatus = "ServerObserved",
            CaptureTimeZone = "America/Mazatlan",
            ReferenceTimeZone = "America/Mazatlan",
            WorkMode = "Field",
            InitialStatus = "Valid",
            EnvelopeSha256 = new byte[32],
            LocationCommitment = commitment,
            MunicipalityCode = "25006",
        };
        var verification = PunchVerification.Of(
            new MethodRequirement([[VerificationMethod.FreeLocation]]),
            new Dictionary<VerificationMethod, MethodOutcome> { [VerificationMethod.FreeLocation] = MethodOutcome.Pass });

        var body = PunchLedger.PunchRecordedBody(punch, verification, [], ipCheck: null);

        ((string?)body["locationCommitment"]).ShouldBe(Base64Url.EncodeToString(commitment), "base64url without padding, as the other commitments");
        ((string?)body["captureTz"]).ShouldBe("America/Mazatlan");
        body.ContainsKey("municipalityCode").ShouldBeFalse("06 §5.3 has no municipality in PunchRecorded: the punch keeps it");
    }

    private static PunchEnvelope Envelope(EnvelopeEvidence? evidence) =>
        new(1, Key, "ClockIn", new EnvelopeTime("2027-01-15T09:02:30.000-06:00"), "America/Mexico_City", AppVersion: "1.0.0", Evidence: evidence);

    private static IEnumerable<(string Field, string Message)> Errors(EnvelopeEvidence? evidence) =>
        new RecordPunchValidator()
            .Validate(new RecordPunchCommand(UserId.From(Guid.CreateVersion7()), new PunchSubmission(Envelope(evidence), null), ClientNetwork.Unknown))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));

    private static LocationReading? Reading(LocationEvidence location) => RecordPunchValidator.Reading(location, out _);

    private static async Task<MethodOutcome> OutcomeAsync(FreeLocationEvaluator evaluator, LocationReading? reading)
    {
        var facts = new PunchFacts(
            EmployeeId.From(Guid.CreateVersion7()), PunchChannel.Web, PunchType.ClockIn, default, null, null!, null, WorkState.Off, null, reading);
        return (await evaluator.EvaluateAsync(facts, TestContext.Current.CancellationToken)).Outcome;
    }

    /// <summary>Records what it is asked to encrypt and answers a value with the header of 06 §6 and the version 7 of the key.</summary>
    private sealed class RecordingEncryptor : IFieldEncryptor
    {
        public List<(string Column, Guid Row, string Value)> Calls { get; } = [];

        public byte[] Cipher { get; } = [.. Header(2027, 7), .. new byte[12 + 16 + 40]];

        public static byte[] Header(int year, int version)
        {
            var header = new byte[6];
            header[0] = 0x01;
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(1, 2), (ushort)year);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(3, 2), (ushort)version);
            return header;
        }

        public Task<byte[]> EncryptAsync(EncryptedColumn column, Guid rowId, string value, CancellationToken cancellationToken)
        {
            Calls.Add(($"{column.Schema}.{column.Table}|{column.Column}", rowId, value));
            return Task.FromResult(Cipher);
        }

        public Task<string> DecryptAsync(EncryptedColumn column, Guid rowId, byte[] value, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<byte[]> BlindIndexAsync(EncryptedColumn indexColumn, string normalizedValue, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
