using Jornada.Modules.Organization.Domain.Geofences;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Geofences;

/// <summary>RN-142 for a geofence (03 §12, RF-VER-002), the two roundings of D34 and the geofences of a site against a reading (RF-ADM-004).</summary>
public sealed class GeofenceRuleTests
{
    // The defaults of P.Verification (03 §12.3): max_accuracy_m 100, margin_m 0.
    private static readonly GeofenceThresholds Defaults = new(100, 0);

    /// <summary>
    /// Every row of the table of RN-142 with <c>A</c> = 100 and <c>M</c> = 0 unless it says otherwise, and its limits, which count as inside:
    /// <c>s</c> the signed distance to the edge, <c>a</c> the accuracy.
    /// </summary>
    public static TheoryData<string, double, int, int, int, string> Table => new()
    {
        // RF-VER-002 CA1: a circle of 150 m, 120 m from its center with 20 m of accuracy.
        { "RF-VER-002 CA1", -30, 20, 100, 0, "Inside" },

        // RF-VER-002 CA2: 400 m from the center, 250 m from the edge.
        { "RF-VER-002 CA2", 250, 20, 100, 0, "Outside" },

        // CP-32: 3 km from the center of a geofence of 150 m, with 15 m of accuracy.
        { "CP-32", 2_850, 15, 100, 0, "Outside" },

        // s ≤ a + M, the limit included: outside the edge by less than the accuracy is inside.
        { "outside the edge within the accuracy", 15, 20, 100, 0, "Inside" },
        { "outside the edge within the accuracy and the margin", 25, 20, 100, 10, "Inside" },
        { "on the accuracy", 20, 20, 100, 0, "Inside" },
        { "past the accuracy", 20.001, 20, 100, 0, "Outside" },
        { "on the accuracy and the margin", 30, 20, 100, 10, "Inside" },
        { "past the accuracy and the margin", 30.001, 20, 100, 10, "Outside" },
        { "an exact reading on the edge", 0, 0, 100, 0, "Inside" },
        { "an exact reading off the edge", 0.001, 0, 100, 0, "Outside" },

        // a ≤ A, the limit included.
        { "as coarse as allowed, outside", 150, 100, 100, 0, "Outside" },
        { "as coarse as allowed, inside by its accuracy", 100, 100, 100, 0, "Inside" },
        { "coarser than allowed", 150, 101, 100, 0, "Indeterminate" },

        // RF-VER-001 CA2 and RN-142: a coarse reading whose whole circle fits is inside; otherwise it cannot tell.
        { "a coarse reading whose circle fits", -300, 300, 100, 0, "Inside" },
        { "a coarse reading whose circle almost fits", -299, 300, 100, 0, "Indeterminate" },
        { "RF-VER-001 CA2: a coarse reading inside whose circle does not fit", -30, 300, 100, 0, "Indeterminate" },
        { "a coarse reading deep inside", -400, 300, 100, 0, "Inside" },
        { "a coarse reading on the edge", 0, 300, 100, 0, "Indeterminate" },
        { "a coarse reading 5 km away", 5_000, 300, 100, 0, "Indeterminate" },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void RN_142_for_a_geofence(string row, double signedDistanceM, int accuracyM, int maxAccuracyM, int marginM, string verdict)
    {
        GeofenceRule.Evaluate(signedDistanceM, accuracyM, new GeofenceThresholds(maxAccuracyM, marginM)).ShouldBe(Enum.Parse<GeofenceVerdict>(verdict), row);
    }

    [Fact]
    public void A_negative_accuracy_or_a_distance_that_is_not_a_number_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => GeofenceRule.Evaluate(10, -1, Defaults));
        Should.Throw<ArgumentOutOfRangeException>(() => GeofenceRule.Evaluate(double.NaN, 10, Defaults));
    }

    [Fact]
    public void The_thresholds_are_checked()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new GeofenceThresholds(0, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => new GeofenceThresholds(100, -1));
        new GeofenceThresholds(1, 0).MaxAccuracyM.ShouldBe(1);
    }

    /// <summary>
    /// D34 and TST-083 (263 m are 260 m in <c>PunchLocation</c> and 300 m in <c>Punch</c>): to 10 m for the reviewer and to 100 m for the record, both from
    /// the distance as measured. 249.9 m is 250 m to the 10 m but 200 m to the 100 m:
    /// from the 250 it would be 300. A half goes away from zero (ADR-IMP-006).
    /// </summary>
    [Theory]
    [InlineData(263, 260, 300)]
    [InlineData(250, 250, 300)]
    [InlineData(249.9, 250, 200)]
    [InlineData(245, 250, 200)]
    [InlineData(2_850, 2_850, 2_900)]
    [InlineData(44, 40, 0)]
    [InlineData(4, 0, 0)]
    [InlineData(0, 0, 0)]
    [InlineData(-30, 0, 0)]
    public void D34_both_roundings_come_from_the_distance_as_measured(double signedDistanceM, int reviewerM, int recordM)
    {
        GeofenceDistances.Rounded(signedDistanceM, GeofenceDistances.ReviewerStepM).ShouldBe(reviewerM);
        GeofenceDistances.Rounded(signedDistanceM, GeofenceDistances.RecordStepM).ShouldBe(recordM);
    }

    // Two geofences of a site: the building, a circle of 150 m at (20.5, −100.5), and the parking lot, a circle of 60 m 200 m east of it.
    private static readonly Instant From = Instant.FromUtc(2026, 6, 1, 0, 0);
    private static readonly Instant Punch = Instant.FromUtc(2026, 6, 14, 15, 2);
    private static readonly Guid Building = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid BuildingV1 = Guid.Parse("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid Parking = Guid.Parse("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid ParkingV1 = Guid.Parse("00000000-0000-0000-0000-0000000000c1");

    private static readonly GeofenceVersionCandidate BuildingVersion = new(
        Building, BuildingV1, GeofenceShapes.Circle(new ShapePoint(20.5m, -100.5m), 150, out _)!, From, null);

    private static readonly GeofenceVersionCandidate ParkingVersion = new(
        Parking, ParkingV1, GeofenceShapes.Circle(new ShapePoint(20.5m, -100.498083m), 60, out _)!, From, null);

    /// <summary>RF-VER-002 CA1 through the whole evaluation: 120 m from the center of the building with 20 m of accuracy.</summary>
    [Fact]
    public void RF_VER_002_CA1_inside_the_building()
    {
        var check = GeofenceEvaluation.Evaluate([BuildingVersion], Punch, new GeoCoordinate(20.5010839070, -100.5), 20, Defaults);

        check.ShouldBe(new GeofenceCheck(GeofenceVerdict.Inside, BuildingV1, 0, 0));
    }

    /// <summary>RF-VER-002 CA2 through the whole evaluation: 400 m from the center of the building, <c>Outside(250 m del borde)</c>.</summary>
    [Fact]
    public void RF_VER_002_CA2_outside_by_250_m()
    {
        var check = GeofenceEvaluation.Evaluate([BuildingVersion], Punch, new GeoCoordinate(20.5036130230, -100.5), 20, Defaults);

        check.Verdict.ShouldBe(GeofenceVerdict.Outside);
        check.VersionId.ShouldBe(BuildingV1);
        check.ReviewerDistanceM.ShouldBe(250);
    }

    /// <summary>
    /// CP-32 through the whole evaluation: 3 km from the center of a geofence of 150 m with 15 m of accuracy, <c>Outside(2,850 m)</c>. The reading is a metre
    /// past the 3 km, so its record does not land exactly on the half of 2,850 m, where the last decimal of the ellipsoid would pick 2,800 or 2,900 (the
    /// half itself is in <see cref="D34_both_roundings_come_from_the_distance_as_measured"/>).
    /// </summary>
    [Fact]
    public void CP_32_outside_by_2850_m()
    {
        var check = GeofenceEvaluation.Evaluate([BuildingVersion], Punch, new GeoCoordinate(20.5271066681, -100.5), 15, Defaults);

        check.ShouldBe(new GeofenceCheck(GeofenceVerdict.Outside, BuildingV1, 2_850, 2_900));
    }

    /// <summary>
    /// Inside by the benefit of the doubt of RN-142 (MINOR of #206): 210 m from the center of the building, 60 m outside its edge, with 80 m of accuracy
    /// (<c>s ≤ a + M</c>). The punch and its entry keep 0 m (D34, TST-083: an <c>Inside</c> is never "a 100 m"); the reviewer sees the 60 m it really was
    /// outside the edge.
    /// </summary>
    [Fact]
    public void D34_inside_by_its_accuracy_keeps_0_m_in_the_punch_and_the_distance_outside_the_edge_for_the_reviewer()
    {
        var check = GeofenceEvaluation.Evaluate([BuildingVersion], Punch, new GeoCoordinate(20.5018968372, -100.5), 80, Defaults);

        check.ShouldBe(new GeofenceCheck(GeofenceVerdict.Inside, BuildingV1, 60, 0));
    }

    /// <summary>RF-ADM-004: several geofences per site. Inside the parking lot and outside the building is inside the site, naming the parking lot.</summary>
    [Fact]
    public void Inside_any_geofence_of_the_site_is_inside_naming_that_one()
    {
        var check = GeofenceEvaluation.Evaluate(
            [BuildingVersion, ParkingVersion], Punch, new GeoCoordinate(20.4999999894, -100.4980826880), 10, Defaults);

        check.ShouldBe(new GeofenceCheck(GeofenceVerdict.Inside, ParkingV1, 0, 0));
    }

    /// <summary>
    /// Inside both, the one the reading is deepest in: 100 m north-east of the center of the building is 50 m inside it, and 147 m from the center of a lot
    /// of 180 m, 33 m inside that one.
    /// </summary>
    [Fact]
    public void Inside_two_geofences_names_the_one_the_reading_is_deepest_in()
    {
        var wideParking = ParkingVersion with { Shape = GeofenceShapes.Circle(new ShapePoint(20.5m, -100.498083m), 180, out _)! };

        var check = GeofenceEvaluation.Evaluate(
            [wideParking, BuildingVersion], Punch, new GeoCoordinate(20.5006386970, -100.4993221250), 10, Defaults);

        check.Verdict.ShouldBe(GeofenceVerdict.Inside);
        check.VersionId.ShouldBe(BuildingV1);
    }

    /// <summary>Outside both: the verdict, the version and the distance of the nearest one (330 m east is 180 m from the building and 70 m from the lot).</summary>
    [Fact]
    public void Outside_every_geofence_names_the_nearest()
    {
        var check = GeofenceEvaluation.Evaluate(
            [BuildingVersion, ParkingVersion], Punch, new GeoCoordinate(20.4999999712, -100.4968364351), 10, Defaults);

        check.ShouldBe(new GeofenceCheck(GeofenceVerdict.Outside, ParkingV1, 70, 100));
    }

    [Fact]
    public void Too_coarse_a_reading_outside_every_geofence_is_indeterminate_naming_the_nearest()
    {
        var check = GeofenceEvaluation.Evaluate(
            [BuildingVersion, ParkingVersion], Punch, new GeoCoordinate(20.4999999712, -100.4968364351), 150, Defaults);

        check.Verdict.ShouldBe(GeofenceVerdict.Indeterminate);
        check.VersionId.ShouldBe(ParkingV1);
    }

    [Fact]
    public void A_tie_names_the_smallest_version_so_the_same_punch_always_names_the_same_one()
    {
        var twin = BuildingVersion with { GeofenceId = Parking, VersionId = Guid.Parse("00000000-0000-0000-0000-0000000000a1") };
        var point = new GeoCoordinate(20.5036130230, -100.5);

        GeofenceEvaluation.Evaluate([BuildingVersion, twin], Punch, point, 20, Defaults).VersionId.ShouldBe(twin.VersionId);
        GeofenceEvaluation.Evaluate([twin, BuildingVersion], Punch, point, 20, Defaults).VersionId.ShouldBe(twin.VersionId);
    }

    /// <summary>
    /// RF-VER-002 CA3 and RF-ADM-004 CA2: the radius grew from 150 to 300 m on the 14th at 15:00; a punch 200 m away is judged with the version of its own
    /// moment, the start of a version included and its end excluded.
    /// </summary>
    [Theory]
    [InlineData(-1, "Outside", "b1")]
    [InlineData(0, "Inside", "b2")]
    [InlineData(1, "Inside", "b2")]
    public void RF_VER_002_CA3_the_version_in_force_at_the_trusted_time(int secondsFromChange, string verdict, string version)
    {
        var change = Instant.FromUtc(2026, 6, 14, 15, 0);
        var first = BuildingVersion with { ValidTo = change };
        var second = BuildingVersion with
        {
            VersionId = Guid.Parse("00000000-0000-0000-0000-0000000000b2"),
            Shape = GeofenceShapes.Circle(new ShapePoint(20.5m, -100.5m), 300, out _)!,
            ValidFrom = change,
        };

        var check = GeofenceEvaluation.Evaluate(
            [first, second], change + Duration.FromSeconds(secondsFromChange), new GeoCoordinate(20.4999999894, -100.4980826880), 10, Defaults);

        check.Verdict.ShouldBe(Enum.Parse<GeofenceVerdict>(verdict));
        check.VersionId.ShouldBe(Guid.Parse($"00000000-0000-0000-0000-0000000000{version}"));
    }

    [Fact]
    public void Without_a_version_in_force_there_is_nothing_to_compare_with()
    {
        var future = BuildingVersion with { ValidFrom = Punch + Duration.FromMinutes(1) };
        var past = ParkingVersion with { ValidTo = Punch };

        GeofenceEvaluation.Evaluate([future, past], Punch, new GeoCoordinate(20.5, -100.5), 10, Defaults).ShouldBe(GeofenceCheck.NoGeofence);
        GeofenceEvaluation.Evaluate([], Punch, new GeoCoordinate(20.5, -100.5), 10, Defaults).ShouldBe(GeofenceCheck.NoGeofence);
        GeofenceCheck.NoGeofence.ShouldBe(new GeofenceCheck(GeofenceVerdict.Indeterminate, null, null, null));
    }
}
