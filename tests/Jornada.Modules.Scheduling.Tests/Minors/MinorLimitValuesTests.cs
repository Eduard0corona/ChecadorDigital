using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Minors;

/// <summary>
/// The values of the rules of minors read from the catalogue (AI-01 §4, invariant 7; 01 §5.1): the keys <c>minors_*</c> and <c>week_start_day</c> of the
/// seed <c>LFT-2026-05</c> (<c>db/seed/plat/010_lft_2026_05.sql</c>), and a change of one of them changes what blocks.
/// </summary>
public sealed class MinorLimitValuesTests
{
    private static readonly LocalDate From = new(2027, 1, 1);

    private static readonly ScheduleLimits Schedule = new(
        From, Fixtures.Night, Fixtures.MixedThreshold, Duration.FromHours(8), Duration.FromHours(7), Duration.FromMinutes(450), Duration.FromHours(46), 30, 1);

    [Fact]
    public void The_values_of_minors_are_the_minors_parameters_of_the_catalogue()
    {
        LegalValues.MinorKeys.ShouldBe(
        [
            "week_start_day", "minors_overtime_allowed", "minors_sunday_holiday_work_allowed", "minors_u16_daily_max_hours", "minors_u16_max_period_hours",
            "minors_u16_min_rest_hours",
        ]);

        var limits = LegalValues.Minors(Schedule, Seed());

        limits.Schedule.ShouldBe(Schedule);
        limits.From.ShouldBe(From);
        limits.WeekStart.ShouldBe(IsoDayOfWeek.Monday);
        limits.OvertimeAllowed.ShouldBeFalse();
        limits.SundayHolidayWorkAllowed.ShouldBeFalse();
        limits.Under16DailyMax.ShouldBe(Duration.FromHours(6));
        limits.Under16MaxPeriod.ShouldBe(Duration.FromHours(3));
        limits.Under16MinRest.ShouldBe(Duration.FromHours(1));
    }

    [Fact]
    public void A_change_of_a_minors_parameter_in_the_catalogue_changes_what_blocks()
    {
        // A period of 3.5 h of a worker under 16 is over the 3 h of the seed, and within a catalogue that says 4.
        var day = Fixtures.Day("09:00", "12:30").Resolve(new LocalDate(2027, 1, 4), DateTimeZone.Utc);
        var fifteen = new MinorDates(new LocalDate(2028, 3, 1), new LocalDate(2030, 3, 1));

        MinorScheduleRules.Of(fifteen, [day], new HashSet<LocalDate>(), [LegalValues.Minors(Schedule, Seed())]).Select(static finding => finding.Code)
            .ShouldBe([MinorScheduleRules.MinorPeriodWithoutRest]);
        MinorScheduleRules.Of(fifteen, [day], new HashSet<LocalDate>(), [LegalValues.Minors(Schedule, Seed((LegalParameterKeys.MinorsUnder16MaxPeriodHours, "4")))])
            .ShouldBeEmpty();
    }

    [Fact]
    public void A_value_of_another_kind_or_a_key_not_given_is_refused_and_never_defaulted()
    {
        Should.Throw<InvalidOperationException>(() => LegalValues.Minors(Schedule, Seed((LegalParameterKeys.MinorsOvertimeAllowed, "0"))));
        Should.Throw<InvalidOperationException>(() => LegalValues.Minors(Schedule, Seed((LegalParameterKeys.MinorsSundayHolidayWorkAllowed, "\"false\""))));
        Should.Throw<InvalidOperationException>(() => LegalValues.Minors(Schedule, Seed((LegalParameterKeys.MinorsUnder16MinRestHours, "true"))));

        var missing = Seed();
        missing.Remove(LegalParameterKeys.MinorsUnder16DailyMaxHours);
        Should.Throw<ArgumentException>(() => LegalValues.Minors(Schedule, missing));
    }

    /// <summary>The values of the seed for <see cref="LegalValues.MinorKeys"/>, with <paramref name="changes"/> (key, JSON) on top.</summary>
    private static Dictionary<string, LegalParameterValue> Seed(params (string Key, string Json)[] changes)
    {
        Dictionary<string, string> json = new(StringComparer.Ordinal)
        {
            [LegalParameterKeys.WeekStartDay] = "\"Monday\"",
            [LegalParameterKeys.MinorsOvertimeAllowed] = "false",
            [LegalParameterKeys.MinorsSundayHolidayWorkAllowed] = "false",
            [LegalParameterKeys.MinorsUnder16DailyMaxHours] = "6",
            [LegalParameterKeys.MinorsUnder16MaxPeriodHours] = "3",
            [LegalParameterKeys.MinorsUnder16MinRestHours] = "1",
        };
        foreach (var (key, value) in changes)
        {
            json[key] = value;
        }

        return json.ToDictionary(
            static pair => pair.Key,
            static pair => new LegalParameterValue(
                Guid.CreateVersion7(), pair.Key, JsonDocument.Parse(pair.Value).RootElement.Clone(), new LocalDate(1970, 1, 1), null, LegalLevel.Fixed, ImprovementDirection.None, "LFT 177", "LFT-2026-05"),
            StringComparer.Ordinal);
    }
}
