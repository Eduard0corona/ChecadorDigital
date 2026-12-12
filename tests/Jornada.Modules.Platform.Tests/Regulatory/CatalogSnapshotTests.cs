using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using NodaTime;
using Shouldly;
using static Jornada.Modules.Platform.Tests.Regulatory.CatalogFixtures;

namespace Jornada.Modules.Platform.Tests.Regulatory;

/// <summary>The version in force on a date (RN-222, TST-079) and the weekly values of RN-006 over the catalogue.</summary>
public sealed class CatalogSnapshotTests
{
    private static readonly CatalogSnapshot Catalog = new(Lft202605(), []);

    [Theory]
    [Trait("TST", "TST-079")]
    // RN-222: the workday of 31-dic-2026 uses 48 h; the one of 4-ene-2027, 46 h.
    [InlineData(2026, 12, 31, 48)]
    [InlineData(2027, 1, 4, 46)]
    [InlineData(2027, 1, 1, 46)]
    [InlineData(2028, 6, 15, 44)]
    [InlineData(2029, 12, 31, 42)]
    [InlineData(2030, 1, 1, 40)]
    [InlineData(2040, 1, 1, 40)]
    public void RF_TUR_012_the_weekly_maximum_comes_from_the_year_of_the_workday(int year, int month, int day, int hours)
    {
        Catalog.Find(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(year, month, day))!.ToValue().AsDecimal().ShouldBe(hours);
    }

    [Theory]
    [Trait("TST", "TST-079")]
    [InlineData(2026, 9)]
    [InlineData(2027, 9)]
    [InlineData(2028, 10)]
    [InlineData(2029, 11)]
    [InlineData(2030, 12)]
    public void The_cap_of_double_overtime_follows_the_year_of_01(int year, int hours)
    {
        Catalog.Find(LegalParameterKeys.OvertimeDoubleWeeklyCapHours, new LocalDate(year, 7, 1))!.ToValue().AsDecimal().ShouldBe(hours);
    }

    [Fact]
    public void The_validity_is_half_open_and_the_reform_of_1_may_2026_starts_that_day()
    {
        Catalog.Find("overtime_max_hours_per_day", new LocalDate(2026, 4, 30))!.ToValue().AsDecimal().ShouldBe(3);
        Catalog.Find("overtime_max_hours_per_day", new LocalDate(2026, 5, 1))!.ToValue().AsDecimal().ShouldBe(4);
    }

    [Fact]
    public void Before_its_first_version_a_key_has_no_value()
    {
        Catalog.Find(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2025, 12, 31)).ShouldBeNull();
        Catalog.Find("unknown_key", new LocalDate(2027, 1, 1)).ShouldBeNull();
    }

    [Fact]
    public void Of_two_published_sets_with_a_version_for_the_day_the_later_wins()
    {
        // A correction of the catalogue is a new set, never an edit of the old rows (RN-222).
        var correction = Version(
            LegalParameterKeys.WeeklyMaxOrdinaryHours, "45", new LocalDate(2027, 1, 1), new LocalDate(2028, 1, 1), set: "LFT-2027-FIX", published: SeedPublished.Plus(Duration.FromDays(30)));
        var catalog = new CatalogSnapshot(Lft202605().Append(correction), []);

        var found = catalog.Find(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2027, 6, 1))!.ToValue();
        found.AsDecimal().ShouldBe(45);
        found.ParameterSetCode.ShouldBe("LFT-2027-FIX");
        catalog.Find(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2026, 6, 1))!.ToValue().AsDecimal().ShouldBe(48);
    }

    [Fact]
    public void The_next_change_of_a_key_is_where_another_version_is_in_force()
    {
        var weekly = LegalParameterKeys.WeeklyMaxOrdinaryHours;
        Catalog.NextChange(weekly, new LocalDate(2026, 12, 7)).ShouldBe(new LocalDate(2027, 1, 1));
        Catalog.NextChange(weekly, new LocalDate(2026, 12, 31)).ShouldBe(new LocalDate(2027, 1, 1));
        Catalog.NextChange(weekly, new LocalDate(2027, 1, 1)).ShouldBe(new LocalDate(2028, 1, 1));
        Catalog.NextChange(weekly, new LocalDate(2025, 6, 1)).ShouldBe(new LocalDate(2026, 1, 1), "the first version is a change from none");
        Catalog.NextChange(weekly, new LocalDate(2030, 1, 1)).ShouldBeNull("40 h is open");
        Catalog.NextChange("overtime_max_hours_per_day", new LocalDate(2026, 4, 30)).ShouldBe(new LocalDate(2026, 5, 1));
        Catalog.NextChange("unknown_key", new LocalDate(2027, 1, 1)).ShouldBeNull();

        var ending = new CatalogSnapshot([Version("ending_key", "1", Open, new LocalDate(2027, 3, 1))], []);
        ending.NextChange("ending_key", new LocalDate(2027, 1, 15)).ShouldBe(new LocalDate(2027, 3, 1), "a version that ends without another is a change to none");
        ending.NextChange("ending_key", new LocalDate(2027, 3, 1)).ShouldBeNull();
    }

    [Fact]
    public void A_set_published_later_that_opens_inside_a_version_in_force_is_its_next_change()
    {
        // MAJOR of #126: the version of 2026-05-01 is open, so its ValidTo says nothing of a reform published later from 1-mar-2027.
        var reform = Version("overtime_max_hours_per_day", "5", new LocalDate(2027, 3, 1), set: "REFORMA-2027", published: SeedPublished.Plus(Duration.FromDays(30)));
        var catalog = new CatalogSnapshot(Lft202605().Append(reform), []);

        catalog.NextChange("overtime_max_hours_per_day", new LocalDate(2027, 1, 15)).ShouldBe(new LocalDate(2027, 3, 1));
        catalog.Find("overtime_max_hours_per_day", new LocalDate(2027, 3, 1))!.ToValue().AsDecimal().ShouldBe(5);
        catalog.NextChange("overtime_max_hours_per_day", new LocalDate(2027, 3, 1)).ShouldBeNull();
    }

    [Fact]
    public void A_bound_of_a_version_that_a_later_set_covers_is_no_change_and_the_end_of_the_correction_is_one()
    {
        // A correction published later of 47 h from 1-jun-2026 to 1-jun-2027 covers the change 48 -> 46 of 1-jan-2027: from 7-dic-2026 the next change
        // is the end of the correction, back to the 46 h of 2027.
        var weekly = LegalParameterKeys.WeeklyMaxOrdinaryHours;
        var correction = Version(weekly, "47", new LocalDate(2026, 6, 1), new LocalDate(2027, 6, 1), set: "LFT-2026-FIX", published: SeedPublished.Plus(Duration.FromDays(30)));
        var catalog = new CatalogSnapshot(Lft202605().Append(correction), []);

        catalog.NextChange(weekly, new LocalDate(2026, 3, 1)).ShouldBe(new LocalDate(2026, 6, 1));
        catalog.NextChange(weekly, new LocalDate(2026, 12, 7)).ShouldBe(new LocalDate(2027, 6, 1));
        catalog.Find(weekly, new LocalDate(2027, 6, 1))!.ToValue().AsDecimal().ShouldBe(46);
        catalog.NextChange(weekly, new LocalDate(2027, 6, 1)).ShouldBe(new LocalDate(2028, 1, 1));
    }

    [Theory]
    [Trait("TST", "TST-017")]
    [InlineData(WeekCrossingRule.MostFavorable, 2_640)]
    [InlineData(WeekCrossingRule.WeekStart, 2_760)]
    [InlineData(WeekCrossingRule.Prorate, 2_725)]
    public void CP_17_the_week_of_27_dec_2027_over_the_catalogue(WeekCrossingRule rule, long minutes)
    {
        var week = Catalog.Weekly(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2027, 12, 27), rule);

        week.Minutes.ShouldBe(minutes);
        week.Rule.ShouldBe(rule);
        // NRM-025 CA: the weekly result keeps the versions used.
        week.VersionsUsed.Select(static version => version.AsDecimal()).ShouldBe([46m, 44m]);
    }

    [Fact]
    public void The_week_of_the_reform_has_a_triple_cap_only_from_friday()
    {
        var week = Catalog.Weekly(LegalParameterKeys.OvertimeTripleWeeklyCapHours, new LocalDate(2026, 4, 27), WeekCrossingRule.MostFavorable);

        week.Minutes.ShouldBe(240);
        week.VersionsUsed.Count.ShouldBe(2);
    }

    [Fact]
    public void A_week_with_a_day_out_of_the_catalogue_is_an_error()
    {
        Should.Throw<InvalidOperationException>(() => Catalog.Weekly(LegalParameterKeys.WeeklyMaxOrdinaryHours, new LocalDate(2025, 12, 29), WeekCrossingRule.WeekStart));
    }

    private static HolidayVersion Day(int year, int month, int day, string key, string? state = null, bool election = false, string set = "LFT-2026-05", Instant? published = null) =>
        new(new StatutoryHoliday(new LocalDate(year, month, day), key, state, election, "LFT 74"), set, published ?? SeedPublished);

    [Fact]
    public void The_holidays_of_a_year_are_in_the_order_of_their_dates()
    {
        var catalog = new CatalogSnapshot([], [
            Day(2027, 12, 25, "holiday.christmas"),
            Day(2027, 1, 1, "holiday.new_year"),
            Day(2028, 1, 1, "holiday.new_year"),
        ]);

        catalog.Holidays(2027).Select(static holiday => holiday.Key).ShouldBe(["holiday.new_year", "holiday.christmas"]);
        catalog.Holidays(2031).ShouldBeEmpty();
    }

    [Fact]
    public void A_later_set_replaces_the_days_of_its_year_key_and_state_instead_of_adding_others()
    {
        // MAJOR of #98: the INE moves the federal election of 2027 to 13-jun; a correction set publishes the new date. Only that date is a day of rest;
        // the other days of 2027, the elections of other states and the election of 2030 stay as they were.
        var correction = SeedPublished.Plus(Duration.FromDays(60));
        var catalog = new CatalogSnapshot([], [
            Day(2027, 1, 1, "holiday.new_year"),
            Day(2027, 6, 6, "holiday.election", election: true),
            Day(2027, 6, 6, "holiday.election", state: "NL", election: true),
            Day(2030, 6, 2, "holiday.election", election: true),
            Day(2027, 6, 13, "holiday.election", election: true, set: "LFT-2027-ELECCION", published: correction),
        ]);

        catalog.Holidays(2027).Select(static holiday => (holiday.Date, holiday.StateCode)).ShouldBe([
            (new LocalDate(2027, 1, 1), null),
            (new LocalDate(2027, 6, 6), "NL"),
            (new LocalDate(2027, 6, 13), null),
        ]);
        catalog.Holidays(2030).ShouldHaveSingleItem().Date.ShouldBe(new LocalDate(2030, 6, 2));
    }
}
