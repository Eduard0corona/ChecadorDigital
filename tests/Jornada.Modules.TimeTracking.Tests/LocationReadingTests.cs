using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.TimeTracking.Domain;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// The reading of the phone when it punches (RF-VER-001, 07 <c>LocationEvidence</c>), its commitment with salt (05 §5.3, D34), the signals it raises
/// (RN-143) and the method <c>FreeLocation</c> (RN-142, RF-VER-003).
/// </summary>
public sealed class LocationReadingTests
{
    private const string Fix = "2027-01-15T15:01:55.000Z";

    // The salt 00 01 02 … 1f.
    private static readonly byte[] Salt = [.. Enumerable.Range(0, 32).Select(static value => (byte)value)];

    private static readonly ReviewThresholds Defaults = new(Severity.Medium, 50, JustificationOnHigh: false);

    private static LocationReading Reading(int accuracyM = 12, bool mocked = false, bool approximate = false) =>
        LocationReading.Parse("19.432608", "-99.133209", accuracyM, Fix, mocked, approximate, out _).ShouldNotBeNull();

    [Fact]
    public void A_reading_of_07_keeps_its_values_and_its_text()
    {
        var reading = LocationReading.Parse("19.432608", "-99.133209", 12, Fix, mocked: false, approximate: true, out var invalid).ShouldNotBeNull();

        invalid.ShouldBeEmpty();
        reading.Latitude.ShouldBe(19.432608m);
        reading.Longitude.ShouldBe(-99.133209m);
        reading.LatitudeText.ShouldBe("19.432608");
        reading.LongitudeText.ShouldBe("-99.133209");
        reading.AccuracyM.ShouldBe(12);
        reading.FixAt.ShouldBe(Instant.FromUtc(2027, 1, 15, 15, 1, 55));
        reading.Mocked.ShouldBeFalse();
        reading.Approximate.ShouldBeTrue();
    }

    /// <summary>The text is the one the phone wrote, trailing zeros included: it is what the commitment proves.</summary>
    [Fact]
    public void The_message_is_the_text_of_05_with_each_value_as_written()
    {
        var reading = LocationReading.Parse("19.4326080", "-99.13", 0, Fix, false, false, out _).ShouldNotBeNull();

        reading.Message.ShouldBe("lat=19.4326080|lon=-99.13|acc=0|fix=2027-01-15T15:01:55.000Z");
    }

    /// <summary>
    /// <c>HMAC-SHA256(salt, "lat=19.432608|lon=-99.133209|acc=12|fix=2027-01-15T15:01:55.000Z")</c> with the salt 00…1f, as Python's <c>hmac</c> gives it:
    /// the independent verifier recomputes it from the cipher and the salt.
    /// </summary>
    [Fact]
    public void The_commitment_is_the_HMAC_of_the_message_with_the_salt()
    {
        Convert.ToHexStringLower(Reading().Commitment(Salt)).ShouldBe("369956aeeba006b255c703b7109c54085bf3aa662f0770b977d3028f147efb9a");
    }

    [Fact]
    public void Another_salt_or_another_value_gives_another_commitment()
    {
        var commitment = Reading().Commitment(Salt);
        var otherSalt = Salt.Reverse().ToArray();

        Reading().Commitment(otherSalt).ShouldNotBe(commitment);
        Reading(accuracyM: 13).Commitment(Salt).ShouldNotBe(commitment);
        LocationReading.Parse("19.432609", "-99.133209", 12, Fix, false, false, out _)!.Commitment(Salt).ShouldNotBe(commitment);
        LocationReading.Parse("19.432608", "-99.133209", 12, "2027-01-15T15:01:55.001Z", false, false, out _)!.Commitment(Salt).ShouldNotBe(commitment);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(33)]
    public void A_salt_of_other_than_32_bytes_is_refused(int length)
    {
        Should.Throw<ArgumentException>(() => Reading().Commitment(new byte[length]));
    }

    [Theory]
    [InlineData("90.0", "180.0", 0)]
    [InlineData("-90.0", "-180.0", 100_000)]
    [InlineData("0.1234567", "-0.1234567", 5)]
    [InlineData("-0.0", "0.0", 5)]
    public void The_limits_of_07_are_valid(string latitude, string longitude, int accuracyM)
    {
        LocationReading.Parse(latitude, longitude, accuracyM, Fix, false, false, out var invalid).ShouldNotBeNull();
        invalid.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("90.0000001")] // beyond the pole
    [InlineData("-91.0")]
    [InlineData("19")] // no decimals
    [InlineData("19.")]
    [InlineData("19.12345678")] // eight decimals
    [InlineData("+19.5")] // a sign 07 does not allow
    [InlineData(" 19.5")]
    [InlineData("19.5\n")] // a final line break
    [InlineData("19,5")]
    [InlineData("١٩.٥")] // digits of another script
    [InlineData("")]
    [InlineData(null)]
    public void A_latitude_that_does_not_follow_07_is_refused(string? latitude)
    {
        LocationReading.Parse(latitude, "-99.133209", 12, Fix, false, false, out var invalid).ShouldBeNull();

        invalid.ShouldBe(["lat"]);
    }

    [Theory]
    [InlineData("180.0000001")]
    [InlineData("-181.0")]
    [InlineData("1000.0")]
    [InlineData("-99")]
    [InlineData(null)]
    public void A_longitude_that_does_not_follow_07_is_refused(string? longitude)
    {
        LocationReading.Parse("19.432608", longitude, 12, Fix, false, false, out var invalid).ShouldBeNull();

        invalid.ShouldBe(["lon"]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100_001)]
    public void An_accuracy_outside_0_to_100000_is_refused(int accuracyM)
    {
        LocationReading.Parse("19.432608", "-99.133209", accuracyM, Fix, false, false, out var invalid).ShouldBeNull();

        invalid.ShouldBe(["accuracyM"]);
    }

    [Theory]
    [InlineData("2027-01-15T15:01:55Z")] // without milliseconds
    [InlineData("2027-01-15T15:01:55.0000Z")]
    [InlineData("2027-01-15T09:01:55.000-06:00")] // not UTC
    [InlineData("2027-01-15 15:01:55.000Z")]
    [InlineData("2027-02-30T15:01:55.000Z")]
    [InlineData("-2027-01-15T15:01:55.000Z")] // NodaTime reads the sign of uuuu; 07 does not
    [InlineData("0001-01-15T15:01:55.000Z")] // a year out of 2 to 9998, as the time of the envelope
    [InlineData("9999-01-15T15:01:55.000Z")]
    [InlineData("")]
    [InlineData(null)]
    public void A_fix_that_is_not_an_instant_of_07_is_refused(string? fixAt)
    {
        LocationReading.Parse("19.432608", "-99.133209", 12, fixAt, false, false, out var invalid).ShouldBeNull();

        invalid.ShouldBe(["fixAt"]);
    }

    [Theory]
    [InlineData("0002-01-15T15:01:55.000Z")] // the first year and the last one that the time of the envelope accepts too
    [InlineData("9998-12-31T23:59:59.999Z")]
    public void A_fix_at_the_edges_of_the_years_is_an_instant_of_07(string fixAt)
    {
        var reading = LocationReading.Parse("19.432608", "-99.133209", 12, fixAt, false, false, out var invalid).ShouldNotBeNull();

        invalid.ShouldBeEmpty();
        reading.FixAt.ShouldBe(InstantPattern.ExtendedIso.Parse(fixAt).Value);
    }

    [Fact]
    public void Every_field_that_does_not_follow_07_is_named_in_its_order()
    {
        LocationReading.Parse("91.0", "181.0", -1, "ayer", false, false, out var invalid).ShouldBeNull();

        invalid.ShouldBe(["lat", "lon", "accuracyM", "fixAt"]);
    }

    [Fact]
    public void The_text_of_a_reading_never_shows_its_degrees()
    {
        Reading().ToString().ShouldBe("LocationReading");
        $"{Reading()}".ShouldNotContain("19.43");
    }

    /// <summary>TST-061 (unit): a simulated reading inside the geofence carries <c>MockLocationDetected</c> (High), and the punch goes to review.</summary>
    [Fact]
    public void TST_061_a_simulated_location_is_high_and_sends_the_punch_to_review()
    {
        var signal = SyncDetectors.MockLocationDetected(Reading(mocked: true)).ShouldNotBeNull();

        signal.ShouldBe(new RiskSignal(RiskSignalCode.MockLocationDetected, Severity.High));
        var decision = InitialStatus.Decide(null, true, VerificationOutcome.Pass, false, [signal], Defaults);
        decision.ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview);
    }

    [Fact]
    public void A_real_location_or_none_raises_no_simulated_location()
    {
        SyncDetectors.MockLocationDetected(Reading()).ShouldBeNull();
        SyncDetectors.MockLocationDetected(null).ShouldBeNull();
    }

    /// <summary>RF-VER-001 CA2: a reading of 300 m with a threshold of 100 m carries <c>LowLocationAccuracy</c> (Low); one of 100 m does not.</summary>
    [Theory]
    [InlineData(300, true)]
    [InlineData(101, true)]
    [InlineData(100, false)]
    [InlineData(0, false)]
    public void RF_VER_001_CA2_a_reading_coarser_than_the_threshold_is_low_accuracy(int accuracyM, bool signal)
    {
        var low = SyncDetectors.LowLocationAccuracy(Reading(accuracyM), maxAccuracyM: 100);

        if (signal)
        {
            low.ShouldBe(new RiskSignal(RiskSignalCode.LowLocationAccuracy, Severity.Low));
        }
        else
        {
            low.ShouldBeNull();
        }

        SyncDetectors.LowLocationAccuracy(null, 100).ShouldBeNull();
    }

    [Fact]
    public void An_approximate_location_is_low()
    {
        SyncDetectors.ApproximateLocationOnly(Reading(approximate: true)).ShouldBe(new RiskSignal(RiskSignalCode.ApproximateLocationOnly, Severity.Low));
        SyncDetectors.ApproximateLocationOnly(Reading()).ShouldBeNull();
        SyncDetectors.ApproximateLocationOnly(null).ShouldBeNull();
    }

    /// <summary>
    /// An approximate reading of 1,500 m carries both Low signals: 20 points, under the threshold of 50, and the method of a free location passes, so the
    /// punch stays valid; with a geofence, its <c>Indeterminate</c> sends it to review (BLK-F1-010 part 10d-2).
    /// </summary>
    [Fact]
    public void An_approximate_and_coarse_reading_adds_both_low_signals()
    {
        var reading = Reading(accuracyM: 1_500, approximate: true);
        RiskSignal[] signals = [SyncDetectors.LowLocationAccuracy(reading, 100)!, SyncDetectors.ApproximateLocationOnly(reading)!];

        RiskScore.Of(signals).ShouldBe(20);
        InitialStatus.Decide(null, true, VerificationOutcome.Pass, false, signals, Defaults)
            .ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.Valid);
    }

    /// <summary>RN-142 "Ubicación libre" and RF-VER-001 CA2: a reading passes, however coarse; without one (the permission denied) the method fails.</summary>
    [Fact]
    public void RN_142_a_free_location_passes_with_any_reading_and_fails_without_one()
    {
        FreeLocation.Outcome(Reading()).ShouldBe(MethodOutcome.Pass);
        FreeLocation.Outcome(Reading(accuracyM: 300)).ShouldBe(MethodOutcome.Pass);
        FreeLocation.Outcome(null).ShouldBe(MethodOutcome.Fail);
    }

    /// <summary>RF-VER-003 CA2: a simulated free location passes the method, and its signal sends the punch to review.</summary>
    [Fact]
    public void RF_VER_003_CA2_a_simulated_free_location_passes_and_goes_to_review()
    {
        var reading = Reading(mocked: true);

        FreeLocation.Outcome(reading).ShouldBe(MethodOutcome.Pass);
        InitialStatus.Decide(null, true, VerificationOutcome.Pass, false, [SyncDetectors.MockLocationDetected(reading)!], Defaults)
            .ShouldBeOfType<PunchDecision.Record>().Status.ShouldBe(PunchStatus.UnderReview);
    }
}
