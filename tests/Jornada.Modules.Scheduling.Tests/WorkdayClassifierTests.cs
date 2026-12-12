using System.Text.Json;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using static Jornada.Modules.Scheduling.Tests.Fixtures;

namespace Jornada.Modules.Scheduling.Tests;

/// <summary>The classification of art. 60 (RN-045), shared with the calculation: CP-02 (TST-002), the examples of RN-045 and RF-TUR-005, and the property.</summary>
public sealed class WorkdayClassifierTests
{
    private static readonly LocalDate Monday = new(2027, 1, 11);

    /// <summary>The window of the seed, a narrower one across midnight and one that does not cross it.</summary>
    private static readonly NightWindow[] Windows = [Night, new(new LocalTime(22, 0), new LocalTime(5, 0)), new(new LocalTime(1, 0), new LocalTime(5, 0))];

    public static TheoryData<string, string, WorkdayType, int> Cp02() => new()
    {
        { "15:00", "22:30", WorkdayType.Mixed, 150 },
        { "17:00", "00:30", WorkdayType.Night, 270 },
        { "05:00", "13:00", WorkdayType.Mixed, 60 },
        { "22:00", "05:00", WorkdayType.Night, 420 },
    };

    [Theory]
    [Trait("TST", "TST-002")]
    [MemberData(nameof(Cp02))]
    public void CP_02_the_schedule_is_classified_by_its_night_minutes_in_every_zone_of_Mexico(string start, string end, WorkdayType expected, int nightMinutes)
    {
        // On a Monday of January no zone of Mexico changes its offset: the classification does not depend on the zone.
        foreach (var zone in MexicanZones)
        {
            var classification = Day(start, end).Resolve(Monday, Zone(zone)).Classify(Night, MixedThreshold);
            classification.Type.ShouldBe(expected, zone);
            classification.Night.ShouldBe(Duration.FromMinutes(nightMinutes), zone);
        }
    }

    [Theory]
    [Trait("TST", "TST-002")]
    [InlineData("06:00", "14:00", WorkdayType.Day, 0)]
    [InlineData("18:00", "01:00", WorkdayType.Night, 300)]
    [InlineData("20:00", "06:00", WorkdayType.Night, 600)]
    [InlineData("13:00", "20:00", WorkdayType.Day, 0)]
    [InlineData("13:00", "20:01", WorkdayType.Mixed, 1)]
    [InlineData("14:30", "00:00", WorkdayType.Mixed, 240 - 30 - 1)]
    public void The_examples_of_RN_045_and_RF_TUR_005_and_the_edges_of_the_window_and_of_the_threshold(string start, string end, WorkdayType expected, int nightMinutes)
    {
        // 14:30–00:00 has 240 night minutes; with a meal of 31 minutes at 20:00 that does not count, 209 remain: one less than the threshold, mixed.
        var breaks = start == "14:30" ? """{"type":"Meal","window":["20:00","20:31"],"expectedMinutes":31}""" : string.Empty;
        var classification = Day(start, end, breaks).Resolve(Monday, Zone("America/Mexico_City")).Classify(Night, MixedThreshold);
        classification.Type.ShouldBe(expected);
        classification.Night.ShouldBe(Duration.FromMinutes(nightMinutes));
        classification.Daytime.ShouldBe(classification.Worked - classification.Night);
    }

    [Fact]
    [Trait("TST", "TST-002")]
    public void Exactly_the_threshold_of_night_minutes_is_a_night_workday()
    {
        // 14:30–00:00 has 210 night minutes with a meal of 30 minutes at 20:00: N = 210 is not below 3.5 h.
        var day = Day("14:30", "00:00", """{"type":"Meal","window":["20:00","20:30"],"expectedMinutes":30}""");
        var classification = day.Resolve(Monday, Zone("America/Mexico_City")).Classify(Night, MixedThreshold);
        classification.Night.ShouldBe(MixedThreshold);
        classification.Type.ShouldBe(WorkdayType.Night);
    }

    [Fact]
    public void On_the_return_of_autumn_the_repeated_night_hour_counts_twice_and_on_the_jump_of_spring_the_skipped_hour_does_not_exist()
    {
        var juarez = Zone("America/Ciudad_Juarez");

        // 6-nov-2027 22:00 MDT (04:00Z) to 7-nov 05:00 MST (12:00Z): 8 real hours, all of them night (01:00–02:00 happens twice).
        var autumn = Day("22:00", "05:00").Resolve(new LocalDate(2027, 11, 6), juarez).Classify(Night, MixedThreshold);
        autumn.Worked.ShouldBe(Duration.FromHours(8));
        autumn.Night.ShouldBe(Duration.FromHours(8));
        autumn.Type.ShouldBe(WorkdayType.Night);

        // 13-mar-2027 22:00 MST (05:00Z) to 14-mar 05:00 MDT (11:00Z): 6 real hours.
        var spring = Day("22:00", "05:00").Resolve(new LocalDate(2027, 3, 13), juarez).Classify(Night, MixedThreshold);
        spring.Worked.ShouldBe(Duration.FromHours(6));
        spring.Night.ShouldBe(Duration.FromHours(6));

        // A day shift that ends at 20:30 on the day the clocks go back keeps its 30 night minutes.
        var dayShift = Day("12:30", "20:30").Resolve(new LocalDate(2027, 11, 7), juarez).Classify(Night, MixedThreshold);
        dayShift.Night.ShouldBe(Duration.FromMinutes(30));
        dayShift.Type.ShouldBe(WorkdayType.Mixed);
    }

    [Fact]
    public void The_real_intervals_of_the_calculation_are_classified_to_the_second_and_with_nothing_worked_the_day_is_diurnal()
    {
        var zone = Zone("America/Tijuana");
        var start = Instant.FromUtc(2027, 1, 16, 2, 30, 15); // 15-ene 18:30:15 PST.
        var worked = new Interval(start, start + Duration.FromSeconds((2 * 3600) + 7)); // to 20:30:22: 30 min 22 s of night.
        var classification = WorkdayClassifier.Classify([worked], zone, Night, MixedThreshold);
        classification.Night.ShouldBe(Duration.FromSeconds((30 * 60) + 22));
        classification.Type.ShouldBe(WorkdayType.Mixed);

        WorkdayClassifier.Classify([], zone, Night, MixedThreshold).ShouldBe(new WorkdayClassification(WorkdayType.Day, Duration.Zero, Duration.Zero));
    }

    [Fact]
    public void Intervals_out_of_order_overlapping_or_open_and_a_threshold_that_is_not_positive_are_refused()
    {
        var zone = Zone("America/Mexico_City");
        var at = Instant.FromUtc(2027, 1, 11, 15, 0);
        Should.Throw<ArgumentException>(() => WorkdayClassifier.Classify([new Interval(at, at + Duration.FromHours(2)), new Interval(at + Duration.FromHours(1), at + Duration.FromHours(3))], zone, Night, MixedThreshold));
        Should.Throw<ArgumentException>(() => WorkdayClassifier.Classify([new Interval(at + Duration.FromHours(2), at + Duration.FromHours(3)), new Interval(at, at + Duration.FromHours(1))], zone, Night, MixedThreshold));
        Should.Throw<ArgumentException>(() => WorkdayClassifier.Classify([new Interval(at, null)], zone, Night, MixedThreshold));
        Should.Throw<ArgumentException>(() => WorkdayClassifier.Classify([], zone, Night, Duration.Zero));
    }

    [Theory]
    [InlineData("""{"from":"20:00"}""")]
    [InlineData("""{"from":"20:00","to":"20:00"}""")]
    [InlineData("""{"from":"8 pm","to":"06:00"}""")]
    [InlineData("""["20:00","06:00"]""")]
    public void A_night_window_that_is_not_two_different_hours_is_refused(string json)
    {
        Should.Throw<FormatException>(() => NightWindow.FromParameter(JsonDocument.Parse(json).RootElement));
    }

    [Fact]
    public void A_window_that_does_not_cross_midnight_is_also_read()
    {
        var window = new NightWindow(new LocalTime(1, 0), new LocalTime(5, 0));
        window.Contains(new LocalTime(0, 59)).ShouldBeFalse();
        window.Contains(new LocalTime(1, 0)).ShouldBeTrue();
        window.Contains(new LocalTime(5, 0)).ShouldBeFalse();
        Night.Contains(new LocalTime(5, 59)).ShouldBeTrue();
        Night.Contains(new LocalTime(6, 0)).ShouldBeFalse();
        Night.Contains(new LocalTime(20, 0)).ShouldBeTrue();
    }

    [Fact]
    public void The_threshold_and_the_window_are_the_ones_given_by_the_catalog_and_not_constants()
    {
        // 15:00 to 22:30 has 150 night minutes: mixed under the 3.5 h of the seed, night under a threshold of 2 h.
        var afternoon = Day("15:00", "22:30").Resolve(Monday, Zone("America/Mexico_City"));
        afternoon.Classify(Night, MixedThreshold).Type.ShouldBe(WorkdayType.Mixed);
        afternoon.Classify(Night, Duration.FromHours(2)).ShouldBe(new WorkdayClassification(WorkdayType.Night, Duration.FromMinutes(450), Duration.FromMinutes(150)));

        // A window of 22:00 to 05:00: 18:00 to 01:00 has 180 night minutes instead of 300 (mixed, not night) and 05:00 to 13:00 none instead of 60.
        var window = new NightWindow(new LocalTime(22, 0), new LocalTime(5, 0));
        var evening = Day("18:00", "01:00").Resolve(Monday, Zone("America/Mexico_City"));
        evening.Classify(Night, MixedThreshold).ShouldBe(new WorkdayClassification(WorkdayType.Night, Duration.FromHours(7), Duration.FromMinutes(300)));
        evening.Classify(window, MixedThreshold).ShouldBe(new WorkdayClassification(WorkdayType.Mixed, Duration.FromHours(7), Duration.FromMinutes(180)));
        var morning = Day("05:00", "13:00").Resolve(Monday, Zone("America/Mexico_City"));
        morning.Classify(Night, MixedThreshold).Type.ShouldBe(WorkdayType.Mixed);
        morning.Classify(window, MixedThreshold).ShouldBe(new WorkdayClassification(WorkdayType.Day, Duration.FromHours(8), Duration.Zero));
    }

    /// <summary>
    /// The property: for random intervals in every zone of Mexico, many of them around the changes of offset of 2026 to 2030, the sweep counts exactly what
    /// a count minute by minute counts (each real minute labelled by its local hour), and the kind follows from those two numbers. The window and the
    /// threshold are drawn too, so that neither can be a constant of the code.
    /// </summary>
    [Fact]
    [Trait("TST", "TST-002")]
    public void Property_the_sweep_counts_the_same_night_minutes_as_labelling_each_real_minute_by_its_local_hour()
    {
        var random = new Random(20_270_313);
        var transitions = MexicanZones.ToDictionary(static id => id, static id => Zone(id)
            .GetZoneIntervals(Instant.FromUtc(2026, 1, 1, 0, 0), Instant.FromUtc(2031, 1, 1, 0, 0))
            .Where(static interval => interval.HasStart && interval.Start > Instant.FromUtc(2026, 1, 1, 0, 0))
            .Select(static interval => interval.Start)
            .ToArray());
        for (var trial = 0; trial < 2_000; trial++)
        {
            var id = MexicanZones[random.Next(MexicanZones.Length)];
            var zone = Zone(id);
            var near = transitions[id];
            var origin = near.Length > 0 && random.Next(2) == 0
                ? near[random.Next(near.Length)] - Duration.FromMinutes(random.Next(0, 18 * 60))
                : Instant.FromUtc(2026, 1, 1, 0, 0) + Duration.FromMinutes(random.Next(0, 5 * 365 * 24 * 60));
            List<Interval> intervals = [];
            var cursor = origin;
            for (var piece = random.Next(1, 4); piece > 0; piece--)
            {
                var end = cursor + Duration.FromMinutes(random.Next(1, 9 * 60));
                intervals.Add(new Interval(cursor, end));
                cursor = end + Duration.FromMinutes(random.Next(0, 3 * 60));
            }

            var window = Windows[random.Next(Windows.Length)];
            var threshold = Duration.FromMinutes(random.Next(1, 8 * 60));
            var counted = WorkdayClassifier.Classify(intervals, zone, window, threshold);
            var minutes = intervals.SelectMany(static interval => Enumerable.Range(0, (int)interval.Duration.TotalMinutes).Select(minute => interval.Start + Duration.FromMinutes(minute))).ToList();
            var night = minutes.Count(minute => window.Contains(minute.InZone(zone).TimeOfDay));
            var context = $"{id} {window} {threshold} {string.Join(", ", intervals)}";
            counted.Worked.ShouldBe(Duration.FromMinutes(minutes.Count), context);
            counted.Night.ShouldBe(Duration.FromMinutes(night), context);
            counted.Type.ShouldBe(
                night == 0 ? WorkdayType.Day : night == minutes.Count ? WorkdayType.Night : night < threshold.TotalMinutes ? WorkdayType.Mixed : WorkdayType.Night,
                context);
        }
    }
}
