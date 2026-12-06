using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Attendance.Tests.Workdays.Calculations;
using static Jornada.Modules.Attendance.Tests.Workdays.Calendars;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// The part of TST-078 that BLK-F1-016 covers, over the twelve zones of Mexico (02 §4.3): the workday that crosses midnight, the nights the border
/// changes its offset, the hours that a change skips or repeats and a traveller from Tijuana to Mexico City. Its time is a difference of instants, so it
/// does not depend on the zone (Z2), and its date is the one of RN-004 in the zone of the workday (Z3, Z5, RN-149). The scheduled hours of every zone
/// are covered by BLK-F1-004 (Jornada.Modules.Scheduling.Tests); the export with offset and IANA name (RN-001, Z8) belongs to BLK-F2-006.
/// </summary>
public sealed class MexicanZonesTests
{
    /// <summary>The twelve zones of TST-078, in its order.</summary>
    public static readonly TheoryData<string> Zones = new(
        "America/Mexico_City", "America/Cancun", "America/Merida", "America/Monterrey", "America/Matamoros", "America/Chihuahua",
        "America/Ciudad_Juarez", "America/Ojinaga", "America/Hermosillo", "America/Mazatlan", "America/Bahia_Banderas", "America/Tijuana");

    private static readonly DateTimeZone Tijuana = DateTimeZoneProviders.Tzdb["America/Tijuana"];

    [Fact]
    [Trait("TST", "TST-078")]
    public void The_zones_of_TST_078_are_every_zone_of_Mexico_in_the_tzdb_in_use()
    {
        Zones.Select(static row => row.Data).Order(StringComparer.Ordinal).ShouldBe(MexicoTimeZones.All.Order(StringComparer.Ordinal));
    }

    [Theory]
    [Trait("TST", "TST-078")]
    [MemberData(nameof(Zones))]
    public void A_night_workday_that_crosses_midnight_is_of_the_date_of_its_entry_and_lasts_its_real_time_in_every_zone(string id)
    {
        var zone = DateTimeZoneProviders.Tzdb[id];
        var (start, mealStart, mealEnd, end) =
            (At("2027-01-15T22:00", zone), At("2027-01-16T02:00", zone), At("2027-01-16T02:30", zone), At("2027-01-16T06:00", zone));
        var shift = new ScheduledHours(
            [new Interval(start, end)], [new Interval(mealStart, mealEnd)], [new Interval(start, mealStart), new Interval(mealEnd, end)], Duration.FromMinutes(450), Continuous: false);
        var meal = new PlannedBreak(BreakKind.Meal, new Interval(mealStart, mealEnd), Duration.FromMinutes(30), PunchRequired: false, Computable: false);
        var days = Days(zone, "2027-01-14", "2027-01-17");
        days[1] = Plain(Day("2027-01-15"), zone, shift) with { PlannedBreaks = [meal] };

        var result = Calculate(
                days,
                At("2027-01-20T00:00", zone),
                Punch(PunchTypeCode.ClockIn, At("2027-01-15T21:50", zone)),
                Punch(PunchTypeCode.BreakStart, mealStart),
                Punch(PunchTypeCode.BreakEnd, mealEnd),
                Punch(PunchTypeCode.ClockOut, At("2027-01-16T06:05", zone)))
            .ShouldHaveSingleItem();

        result.WorkdayDate.ShouldBe(Day("2027-01-15"));
        result.ReferenceZone.ShouldBe(zone);
        result.Time.EffectiveMinutes.ShouldBe(465);
        result.ScheduledMinutes.ShouldBe(450);
        result.WorkdayType.ShouldBe(WorkdayType.Night);
        WorkdayMinutes.Of(result.Actual.Night).ShouldBe(460);
        result.DailyLimitMinutes.ShouldBe(420);
        result.FirstClockIn!.Value.InZone(zone).LocalDateTime.ShouldBe(new LocalDateTime(2027, 1, 15, 21, 50));
    }

    [Theory]
    [Trait("TST", "TST-078")]
    [InlineData("America/Tijuana", "2027-03-13", 7)]
    [InlineData("America/Tijuana", "2027-11-06", 9)]
    [InlineData("America/Ciudad_Juarez", "2027-03-13", 7)]
    [InlineData("America/Ciudad_Juarez", "2027-11-06", 9)]
    [InlineData("America/Ojinaga", "2027-11-06", 9)]
    [InlineData("America/Matamoros", "2027-03-13", 7)]
    [InlineData("America/Mexico_City", "2027-03-13", 8)]
    [InlineData("America/Chihuahua", "2027-11-06", 8)]
    [InlineData("America/Monterrey", "2027-11-06", 8)]
    public void On_the_nights_the_border_changes_its_offset_a_workday_of_22_to_06_is_of_its_saturday_and_lasts_the_real_hours(string id, string date, int hours)
    {
        var zone = DateTimeZoneProviders.Tzdb[id];
        var saturday = Day(date);
        var (start, end) = ($"{date}T22:00", $"{saturday.PlusDays(1):uuuu-MM-dd}T06:00");
        var days = Days(zone, saturday.PlusDays(-1).ToString("uuuu-MM-dd", null), saturday.PlusDays(2).ToString("uuuu-MM-dd", null));
        days[1] = Plain(saturday, zone, Shift(zone, (start, end)));

        var result = Calculate(days, At(end, zone) + Duration.FromDays(3), Punch(PunchTypeCode.ClockIn, At(start, zone)), Punch(PunchTypeCode.ClockOut, At(end, zone)))
            .ShouldHaveSingleItem();

        result.WorkdayDate.ShouldBe(saturday);
        result.Time.EffectiveMinutes.ShouldBe(hours * 60);
        result.ScheduledMinutes.ShouldBe(hours * 60);
        result.WorkdayType.ShouldBe(WorkdayType.Night);
    }

    [Fact]
    [Trait("TST", "TST-078")]
    public void From_the_first_to_the_second_time_of_a_repeated_hour_is_one_hour_and_across_a_skipped_hour_is_the_real_time()
    {
        // 7-nov-2027 in Tijuana: 01:30 happens at 08:30 UTC (PDT) and again at 09:30 UTC (PST).
        var repeated = Calculate(
                Days(Tijuana, "2027-11-06", "2027-11-08"),
                Instant.FromUtc(2027, 11, 9, 0, 0),
                Punch(PunchTypeCode.ClockIn, Instant.FromUtc(2027, 11, 7, 8, 30)),
                Punch(PunchTypeCode.ClockOut, Instant.FromUtc(2027, 11, 7, 9, 30)))
            .ShouldHaveSingleItem();
        repeated.WorkdayDate.ShouldBe(Day("2027-11-07"));
        repeated.Time.EffectiveMinutes.ShouldBe(60);
        WorkdayMinutes.Of(repeated.Actual.Night).ShouldBe(60);
        repeated.WorkdayType.ShouldBe(WorkdayType.Night, "all of it is between 20:00 and 06:00 (RN-045: D = 0)");

        // 14-mar-2027 in Tijuana: from 01:45 PST (09:45 UTC) to 03:15 PDT (10:15 UTC) the clock says 1:30, but 30 minutes pass.
        var skipped = Calculate(
                Days(Tijuana, "2027-03-13", "2027-03-15"),
                Instant.FromUtc(2027, 3, 16, 0, 0),
                Punch(PunchTypeCode.ClockIn, At("2027-03-14T01:45", Tijuana)),
                Punch(PunchTypeCode.ClockOut, At("2027-03-14T03:15", Tijuana)))
            .ShouldHaveSingleItem();
        skipped.WorkdayDate.ShouldBe(Day("2027-03-14"));
        skipped.Time.EffectiveMinutes.ShouldBe(30);
        WorkdayMinutes.Of(skipped.Actual.Night).ShouldBe(30);
    }

    [Fact]
    [Trait("TST", "TST-078")]
    public void A_traveller_from_Tijuana_to_Mexico_City_keeps_the_zone_of_each_workday_from_its_entry_and_the_time_does_not_depend_on_it()
    {
        var mexicoCity = Punches.MexicoCity;

        // On a trip to Tijuana with local time until Tuesday (Z4); back in Mexico City from Wednesday.
        var travelling = Days(Tijuana, "2027-01-10", "2027-01-12").Concat(Days(mexicoCity, "2027-01-13", "2027-01-14")).ToList();
        WorkdayPunch[] punches =
        [
            Punch(PunchTypeCode.ClockIn, At("2027-01-11T09:00", Tijuana)),
            Punch(PunchTypeCode.ClockOut, At("2027-01-11T18:00", Tijuana)),

            // Tuesday from 16:00 in Tijuana; flies back and ends at 01:00 in Mexico City (23:00 in Tijuana).
            Punch(PunchTypeCode.ClockIn, At("2027-01-12T16:00", Tijuana)),
            Punch(PunchTypeCode.ClockOut, At("2027-01-13T01:00", mexicoCity)),
            Punch(PunchTypeCode.ClockIn, At("2027-01-13T09:00", mexicoCity)),
            Punch(PunchTypeCode.ClockOut, At("2027-01-13T18:00", mexicoCity)),
        ];

        var trip = Calculate(travelling, Instant.FromUtc(2027, 1, 20, 0, 0), punches);

        trip.Select(static result => (result.WorkdayDate, result.ReferenceZone.Id, result.Time.EffectiveMinutes, result.WorkdayType)).ShouldBe(
        [
            (Day("2027-01-11"), "America/Tijuana", 540, WorkdayType.Day),
            (Day("2027-01-12"), "America/Tijuana", 420, WorkdayType.Mixed),
            (Day("2027-01-13"), "America/Mexico_City", 540, WorkdayType.Day),
        ]);

        // Tuesday is classified in Tijuana, where its workday began (Z5, RN-149): 20:00 to 23:00 is night there, 180 minutes, and 300 in Mexico City.
        WorkdayMinutes.Of(trip[1].Actual.Night).ShouldBe(180);
        var atHome = Calculate(Days(mexicoCity, "2027-01-10", "2027-01-14"), Instant.FromUtc(2027, 1, 20, 0, 0), punches);
        WorkdayMinutes.Of(atHome[1].Actual.Night).ShouldBe(300);
        atHome[1].WorkdayType.ShouldBe(WorkdayType.Night);

        // Without a trip the same instants give the same times (Z2).
        atHome.Select(WorkdayCalculatorPropertyTests.Durations).ShouldBe(trip.Select(WorkdayCalculatorPropertyTests.Durations));
    }

    /// <summary>
    /// The property of TST-078 for the workday: for random punches and two random calendars of zones of Mexico that change from day to day (travellers
    /// and borders, around the changes of offset of 2027), without schedules, the workdays have the same punches, segments, anomalies, flags and times;
    /// only their dates and their classification move. Each workday takes the zone of its date.
    /// </summary>
    [Fact]
    [Trait("TST", "TST-078")]
    public void Property_the_zones_of_the_days_change_the_dates_and_the_classification_of_the_workdays_never_their_times()
    {
        var random = new Random(20_270_161);
        var ids = Zones.Select(static row => row.Data).ToArray();
        LocalDate[] firsts = [new(2027, 1, 10), new(2027, 3, 10), new(2027, 11, 3)];
        var (datesDiffer, typesDiffer, seen) = (0, 0, new HashSet<string>(StringComparer.Ordinal));
        for (var i = 0; i < 2_000; i++)
        {
            var first = firsts[random.Next(firsts.Length)];
            var calendars = Enumerable.Range(0, 2).Select(_ => Travel(random, first, ids)).ToArray();
            var low = Instant.Max(Start(calendars[0][2]), Start(calendars[1][2]));
            var high = Instant.Min(End(calendars[0][6]), End(calendars[1][6]));
            var punches = WorkdayCalculatorPropertyTests.DrawPunches(random, low, high);
            var asOf = WorkdayCalculatorPropertyTests.DrawAsOf(random, low, high);

            var results = calendars.Select(days => WorkdayCalculator.Calculate(new WorkdayInputs(punches, days, asOf), RuleSet)).ToArray();

            results[0].Select(WorkdayCalculatorPropertyTests.Durations).ShouldBe(results[1].Select(WorkdayCalculatorPropertyTests.Durations), $"case {i}");
            for (var c = 0; c < 2; c++)
            {
                var zoneOf = calendars[c].ToDictionary(static day => day.Date, static day => day.Zone);
                foreach (var result in results[c])
                {
                    result.ReferenceZone.ShouldBe(zoneOf[result.WorkdayDate], $"case {i}");
                    seen.Add(result.ReferenceZone.Id);
                }
            }

            datesDiffer += results[0].Zip(results[1]).Count(static pair => pair.First.WorkdayDate != pair.Second.WorkdayDate);
            typesDiffer += results[0].Zip(results[1]).Count(static pair => pair.First.WorkdayType != pair.Second.WorkdayType);
        }

        // The property is not empty: every zone gets workdays, and the zones do move dates and classifications.
        seen.Count.ShouldBe(12);
        datesDiffer.ShouldBeGreaterThan(0);
        typesDiffer.ShouldBeGreaterThan(0);
    }

    /// <summary>Nine days from a date, in a zone that changes one day in three.</summary>
    private static List<WorkdayDay> Travel(Random random, LocalDate first, string[] ids)
    {
        var zone = DateTimeZoneProviders.Tzdb[ids[random.Next(ids.Length)]];
        var days = new List<WorkdayDay>();
        for (var i = 0; i < 9; i++)
        {
            zone = random.Next(3) == 0 ? DateTimeZoneProviders.Tzdb[ids[random.Next(ids.Length)]] : zone;
            days.Add(Plain(first.PlusDays(i), zone));
        }

        return days;
    }

    /// <summary>The days of a zone from one date to another, both included, without shifts.</summary>
    private static List<WorkdayDay> Days(DateTimeZone zone, string first, string last)
    {
        var days = new List<WorkdayDay>();
        for (var date = Day(first); date <= Day(last); date = date.PlusDays(1))
        {
            days.Add(Plain(date, zone));
        }

        return days;
    }

    private static WorkdayPunch Punch(PunchTypeCode type, Instant at) =>
        new(Punches.NewId(), type, at, at, PunchStatusCode.Valid, BreakType: type == PunchTypeCode.BreakStart ? BreakKind.Meal : null);

    private static Instant Start(WorkdayDay day) => day.Date.AtStartOfDayInZone(day.Zone).ToInstant();

    private static Instant End(WorkdayDay day) => day.Date.PlusDays(1).AtStartOfDayInZone(day.Zone).ToInstant();
}
