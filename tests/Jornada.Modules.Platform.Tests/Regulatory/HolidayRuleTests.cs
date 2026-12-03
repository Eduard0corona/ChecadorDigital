using System.Text.Json;
using Jornada.Modules.Platform.Domain.Regulatory;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Regulatory;

/// <summary>The rules of the days of mandatory rest of art. 74 (RN-048, 01 §5.4), as the seed of the catalogue stores them.</summary>
public sealed class HolidayRuleTests
{
    /// <summary>The rules of 01 §5.4 with the values of <c>db/seed/plat/010_lft_2026_05.sql</c> (the integration test compares the seed with them).</summary>
    private static readonly (string Key, string Rule)[] Article74 =
    [
        ("holiday.new_year", """{"rule":"Fixed","month":1,"day":1}"""),
        ("holiday.constitution", """{"rule":"NthWeekday","month":2,"weekday":"Monday","n":1}"""),
        ("holiday.benito_juarez", """{"rule":"NthWeekday","month":3,"weekday":"Monday","n":3}"""),
        ("holiday.labor_day", """{"rule":"Fixed","month":5,"day":1}"""),
        ("holiday.independence", """{"rule":"Fixed","month":9,"day":16}"""),
        ("holiday.revolution", """{"rule":"NthWeekday","month":11,"weekday":"Monday","n":3}"""),
        ("holiday.executive_transfer", """{"rule":"Sexennial","month":10,"day":1,"fromYear":2024}"""),
        ("holiday.christmas", """{"rule":"Fixed","month":12,"day":25}"""),
        ("holiday.election", """{"rule":"Election"}"""),
    ];

    private static List<LocalDate> National(int year) =>
    [
        .. Article74
            .Select(rule => HolidayRule.Parse(JsonDocument.Parse(rule.Rule).RootElement).DateIn(year))
            .OfType<LocalDate>()
            .Order(),
    ];

    [Fact]
    [Trait("TST", "TST-079")]
    public void RF_TUR_009_CA1_the_national_calendar_of_2027_holds_the_seven_days_of_art_74()
    {
        National(2027).ShouldBe(
        [
            new LocalDate(2027, 1, 1),
            new LocalDate(2027, 2, 1),
            new LocalDate(2027, 3, 15),
            new LocalDate(2027, 5, 1),
            new LocalDate(2027, 9, 16),
            new LocalDate(2027, 11, 15),
            new LocalDate(2027, 12, 25),
        ]);
    }

    [Theory]
    // 06 §9.2: the days of mandatory rest of 2026–2030 (the elections are published, not computed).
    [InlineData(2026, "2026-01-01 2026-02-02 2026-03-16 2026-05-01 2026-09-16 2026-11-16 2026-12-25")]
    [InlineData(2028, "2028-01-01 2028-02-07 2028-03-20 2028-05-01 2028-09-16 2028-11-20 2028-12-25")]
    [InlineData(2029, "2029-01-01 2029-02-05 2029-03-19 2029-05-01 2029-09-16 2029-11-19 2029-12-25")]
    [InlineData(2030, "2030-01-01 2030-02-04 2030-03-18 2030-05-01 2030-09-16 2030-10-01 2030-11-18 2030-12-25")]
    public void The_rules_give_the_table_of_06(int year, string dates)
    {
        National(year).Select(static date => date.ToString("uuuu-MM-dd", null)).ShouldBe(dates.Split(' '));
    }

    [Theory]
    [InlineData(2024, true)]
    [InlineData(2027, false)]
    [InlineData(2030, true)]
    [InlineData(2036, true)]
    [InlineData(2018, false)]
    public void The_transmission_of_the_Executive_is_every_six_years_from_2024(int year, bool holiday)
    {
        var rule = HolidayRule.Parse(JsonDocument.Parse("""{"rule":"Sexennial","month":10,"day":1,"fromYear":2024}""").RootElement);

        (rule.DateIn(year) is not null).ShouldBe(holiday);
    }

    [Fact]
    public void An_election_has_no_computed_date()
    {
        HolidayRule.Parse(JsonDocument.Parse("""{"rule":"Election"}""").RootElement).DateIn(2027).ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"month":1,"day":1}""")]
    [InlineData("""{"rule":"Easter"}""")]
    [InlineData("""{"rule":"Fixed","month":1}""")]
    [InlineData("""{"rule":"NthWeekday","month":2,"weekday":"Lunes","n":1}""")]
    [InlineData("""[]""")]
    public void A_value_that_is_not_a_rule_of_RN_048_is_refused(string json)
    {
        Should.Throw<FormatException>(() => HolidayRule.Parse(JsonDocument.Parse(json).RootElement));
    }
}
