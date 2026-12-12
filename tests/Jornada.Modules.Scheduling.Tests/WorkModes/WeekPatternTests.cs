using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.WorkModes;

/// <summary>
/// The hybrid calendar of a worker or a team (06 ENT-HybridPattern, RF-MOD-002): how <c>WeekPatternJson</c> is read and stored, and the mode of each day
/// under a pattern of one week or a cycle of two (weeks A and B from the ISO week of its first day, SUPUESTO).
/// </summary>
public sealed class WeekPatternTests
{
    private static readonly LocalDate Monday = new(2027, 2, 1);

    [Fact]
    public void Monday_and_friday_remote_is_remote_on_mondays_and_fridays_and_on_site_every_other_day()
    {
        // RF-MOD-002 CA1.
        var pattern = Read("""{"Mon":"Remote","Fri":"Remote"}""");

        Enumerable.Range(0, 14).Select(day => pattern.ModeOn(Monday.PlusDays(day), Monday)).ShouldBe(
        [
            DayWorkMode.Remote, DayWorkMode.OnSite, DayWorkMode.OnSite, DayWorkMode.OnSite, DayWorkMode.Remote, DayWorkMode.OnSite, DayWorkMode.OnSite,
            DayWorkMode.Remote, DayWorkMode.OnSite, DayWorkMode.OnSite, DayWorkMode.OnSite, DayWorkMode.Remote, DayWorkMode.OnSite, DayWorkMode.OnSite,
        ]);
    }

    [Fact]
    public void A_cycle_alternates_its_two_weeks_from_the_iso_week_of_its_first_day()
    {
        var pattern = Read("""{"weeks":[{"Mon":"Remote"},{"Thu":"Remote","Fri":"Remote"}]}""");
        var wednesday = Monday.PlusDays(2);

        pattern.ModeOn(Monday, wednesday).ShouldBe(DayWorkMode.Remote, "the monday before the first day is in week A too");
        pattern.ModeOn(Monday.PlusDays(3), wednesday).ShouldBe(DayWorkMode.OnSite, "thursday of week A");
        pattern.ModeOn(Monday.PlusDays(7), wednesday).ShouldBe(DayWorkMode.OnSite, "monday of week B");
        pattern.ModeOn(Monday.PlusDays(10), wednesday).ShouldBe(DayWorkMode.Remote, "thursday of week B");
        pattern.ModeOn(Monday.PlusDays(14), wednesday).ShouldBe(DayWorkMode.Remote, "week A again");
        pattern.ModeOn(Monday.PlusWeeks(52), wednesday).ShouldBe(DayWorkMode.Remote, "an even number of weeks later");
    }

    [Fact]
    public void Before_its_first_week_the_cycle_keeps_its_parity()
    {
        var pattern = Read("""{"weeks":[{"Mon":"Remote"},{"Tue":"Remote"}]}""");

        pattern.ModeOn(Monday.PlusDays(-7), Monday).ShouldBe(DayWorkMode.OnSite, "the monday of the week before is a monday of week B");
        pattern.ModeOn(Monday.PlusDays(-6), Monday).ShouldBe(DayWorkMode.Remote, "and its tuesday is remote");
        pattern.ModeOn(Monday.PlusDays(-14), Monday).ShouldBe(DayWorkMode.Remote, "two weeks before is week A");
        pattern.ModeOn(Monday.PlusDays(-1), Monday).ShouldBe(DayWorkMode.OnSite, "the sunday before is the end of week B");
    }

    [Theory]
    [InlineData("""{"Mon":"Remote","Tue":"OnSite"}""")]
    [InlineData("""{"Sat":"Remote"}""")]
    [InlineData("""{"Mon":"Remote","Tue":"Remote","Wed":"Remote","Thu":"Remote","Fri":"Remote","Sat":"Remote"}""")]
    [InlineData("""{"weeks":[{"Mon":"Remote"},{}]}""")]
    [InlineData("""{"weeks":[{"Mon":"Remote","Tue":"Remote","Wed":"Remote","Thu":"Remote","Fri":"Remote","Sat":"Remote","Sun":"Remote"},{}]}""")]
    public void A_pattern_has_at_least_one_remote_day_and_one_on_site_in_its_cycle(string json)
    {
        WeekPatternJson.Parse(json).Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"Mon":"OnSite"}""")]
    [InlineData("""{"Mon":"Remote","Tue":"Remote","Wed":"Remote","Thu":"Remote","Fri":"Remote","Sat":"Remote","Sun":"Remote"}""")]
    [InlineData("""{"weeks":[{},{}]}""")]
    public void A_pattern_that_is_all_remote_or_all_on_site_is_the_mode_of_the_worker_not_a_hybrid_calendar(string json)
    {
        Paths(WeekPatternJson.Parse(json)).ShouldBe([""]);
    }

    [Theory]
    [InlineData("""{"Monday":"Remote"}""", "Monday")]
    [InlineData("""{"mon":"Remote"}""", "mon")]
    [InlineData("""{"Mon":"remote"}""", "Mon")]
    [InlineData("""{"Mon":"Hybrid"}""", "Mon")]
    [InlineData("""{"Mon":"Field"}""", "Mon")]
    [InlineData("""{"Mon":1}""", "Mon")]
    [InlineData("""{"Mon":"0"}""", "Mon")]
    [InlineData("""{"Mon":null}""", "Mon")]
    [InlineData("""{"Mon":"Remote","Mon":"OnSite"}""", "Mon")]
    [InlineData("""{"weeks":[{"Mon":"Remote"},{"Fri":"Remot"}]}""", "weeks[1].Fri")]
    [InlineData("""{"weeks":[{"Mon":"Remote"},[]]}""", "weeks[1]")]
    [InlineData("""{"weeks":[{"Mon":"Remote"}]}""", "weeks")]
    [InlineData("""{"weeks":[{"Mon":"Remote"},{},{}]}""", "weeks")]
    [InlineData("""{"weeks":{"Mon":"Remote"}}""", "weeks")]
    [InlineData("""{"weeks":[{"Mon":"Remote"},{}],"Fri":"Remote"}""", "Fri")]
    [InlineData("""{"weeks":[{"Mon":"Remote"},{}],"weeks":[{"Mon":"Remote"},{}]}""", "weeks")]
    public void Unknown_days_and_values_and_misshapen_cycles_are_refused_with_their_path(string json, string path)
    {
        Paths(WeekPatternJson.Parse(json)).ShouldBe([path]);
    }

    [Theory]
    [InlineData("""["Mon"]""")]
    [InlineData("\"Remote\"")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("""{"weeks":[{"Mon":{"a":{"b":1}}},{}]}""")]
    public void Anything_but_an_object_of_days_is_refused_as_a_whole(string json)
    {
        var reading = WeekPatternJson.Parse(json);

        reading.Pattern.ShouldBeNull();
        reading.Errors.ShouldNotBeEmpty();
    }

    [Fact]
    public void The_stored_text_lists_the_days_from_monday_and_keeps_weeks_only_for_a_cycle()
    {
        WeekPatternJson.Canonical(Read("""{"Fri":"Remote","Tue":"OnSite","Mon":"Remote"}""")).ShouldBe("""{"Mon":"Remote","Tue":"OnSite","Fri":"Remote"}""");
        WeekPatternJson.Canonical(Read("""{"weeks":[{"Sun":"OnSite","Mon":"Remote"},{"Thu":"Remote"}]}"""))
            .ShouldBe("""{"weeks":[{"Mon":"Remote","Sun":"OnSite"},{"Thu":"Remote"}]}""");
    }

    [Fact]
    public void The_stored_text_reads_back_as_the_same_pattern()
    {
        var pattern = Read("""{"weeks":[{"Wed":"Remote"},{"Mon":"Remote","Fri":"Remote"}]}""");
        var again = Read(WeekPatternJson.Canonical(pattern));

        Enumerable.Range(0, 28).Select(day => again.ModeOn(Monday.PlusDays(day), Monday))
            .ShouldBe(Enumerable.Range(0, 28).Select(day => pattern.ModeOn(Monday.PlusDays(day), Monday)));
    }

    private static WeekPattern Read(string json)
    {
        var reading = WeekPatternJson.Parse(json);
        reading.Errors.ShouldBeEmpty();
        return reading.Pattern.ShouldNotBeNull();
    }

    private static List<string> Paths(WeekPatternReading reading)
    {
        reading.Pattern.ShouldBeNull();
        return [.. reading.Errors.Select(static error => error.Path)];
    }
}
