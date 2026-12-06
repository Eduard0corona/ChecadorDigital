using Jornada.Modules.Attendance.Domain.Workdays;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Attendance.Tests.LegalCases;

/// <summary>The reader of the fixtures is strict: what it cannot read exactly is an error, so a fixture never passes by what the runner ignores.</summary>
public sealed class LegalFixtureTests
{
    private const string Valid = """
        id: CP-99
        title: Caso de prueba
        rules: [RN-004]
        docs: "{{DOCS_TAG}}"
        context:
          referenceTimeZone: America/Tijuana
        schedule:
          - date: 2027-01-18
            start: "22:00"
            end: "05:00"
            breaks: [{ start: "01:00", end: "01:30", countsAsWork: false }]
        punches:
          - { type: ClockIn,  local: "2027-01-18T22:00" }
          - { type: ClockOut, local: "2027-01-19T05:00" }
        expect:
          workedMinutes: 390
        variants:
          - name: otra
            patch: { "schedule[0].breaks[0].countsAsWork": true }
            expect: { workedMinutes: 420 }
        """;

    [Fact]
    public void A_valid_fixture_has_its_case_and_its_variant_each_with_its_own_copy_of_the_schedule()
    {
        var fixture = LegalFixture.Parse(Valid, "valid");

        fixture.Scenarios.Select(static scenario => scenario.Name).ShouldBe([LegalFixture.CaseName, "otra"]);
        Scheduled(fixture.Scenarios[0]).ShouldBe(Duration.FromMinutes(390));
        Scheduled(fixture.Scenarios[1]).ShouldBe(Duration.FromMinutes(420));
    }

    [Fact]
    public void A_break_at_or_after_the_start_of_its_shift_is_of_its_date_and_one_before_it_is_of_the_next_day()
    {
        var zone = DateTimeZoneProviders.Tzdb["America/Tijuana"];
        var day = LegalFixture.Parse(Valid, "valid").Scenarios[0].Inputs.Days.Single(static day => day.Scheduled is not null);

        day.PlannedBreaks.Single().Window.Start.InZone(zone).LocalDateTime.ShouldBe(new LocalDateTime(2027, 1, 19, 1, 0));
        day.Scheduled!.ExpectedEnd.InZone(zone).LocalDateTime.ShouldBe(new LocalDateTime(2027, 1, 19, 5, 0));
    }

    [Fact]
    public void The_days_go_from_the_day_before_the_first_date_to_the_day_after_the_last_and_follow_the_week_of_03()
    {
        var days = LegalFixture.Parse(Valid, "valid").Scenarios[0].Inputs.Days;

        days.Select(static day => day.Date).ShouldBe([new LocalDate(2027, 1, 17), new LocalDate(2027, 1, 18), new LocalDate(2027, 1, 19), new LocalDate(2027, 1, 20)]);
        days.Select(static day => day.Kind).ShouldBe([DayKind.RestDay, DayKind.Workday, DayKind.Workday, DayKind.Workday]);
        days.Select(static day => day.PlannedBreaks.Count).ShouldBe([0, 1, 0, 0]);
        LegalFixture.Parse(Valid.Replace("2027-01-18", "2027-01-16", StringComparison.Ordinal).Replace("2027-01-19", "2027-01-17", StringComparison.Ordinal), "weekend")
            .Scenarios[0].Inputs.Days.Select(static day => day.Kind)
            .ShouldBe([DayKind.Workday, DayKind.Workday, DayKind.RestDay, DayKind.Workday]);
    }

    [Theory]
    [InlineData("expect:\n  workedMinutes: 390", "colour: blue\nexpect:\n  workedMinutes: 390", "no key 'colour'")]
    [InlineData("docs: \"{{DOCS_TAG}}\"\n", "", "'docs' is missing")]
    [InlineData("{ type: ClockIn,  local: \"2027-01-18T22:00\" }", "{ type: ClockIn,  local: \"2027-01-18T22:00\", breakType: Meal }", "only a BreakStart")]
    [InlineData("{ type: ClockIn, ", "{ type: Clockin, ", "is not one of")]
    [InlineData("{ type: ClockIn, ", "{ type: 0, ", "is not one of")]
    [InlineData("countsAsWork: false", "countsAsWork: no", "is not true or false")]
    [InlineData("start: \"01:00\", end: \"01:30\"", "start: \"05:00\", end: \"05:30\"", "within its shift")]
    [InlineData("referenceTimeZone: America/Tijuana", "referenceTimeZone: America/Atlantis", "not a zone")]
    [InlineData("referenceTimeZone: America/Tijuana", "referenceTimeZone: America/Tijuana\n  policies: { Attendance.color: 1 }", "does not know the policy")]
    [InlineData("\"schedule[0].breaks[0].countsAsWork\"", "\"schedule[0].breaks[1].countsAsWork\"", "does not exist")]
    [InlineData("\"schedule[0].breaks[0].countsAsWork\"", "\"schedule[0].pauses\"", "does not exist")]
    [InlineData("\"schedule[0].breaks[0].countsAsWork\"", "\"expect.workedMinutes\"", "not 'expect.workedMinutes'")]
    [InlineData("\"schedule[0].breaks[0].countsAsWork\"", "\"schedule.0\"", "not a path")]
    [InlineData("name: otra", "name: caso", "is unique")]
    public void What_the_format_does_not_say_exactly_is_an_error(string from, string to, string message)
    {
        Valid.ShouldContain(from);
        var exception = Should.Throw<InvalidDataException>(() => LegalFixture.Parse(Valid.Replace(from, to, StringComparison.Ordinal), "broken"));
        exception.Message.ShouldContain(message);
    }

    [Theory]
    [InlineData("2027-11-07T01:30", "happens twice")]
    [InlineData("2027-03-14T02:30", "does not exist")]
    public void A_punch_at_a_local_time_that_a_change_of_offset_repeats_or_skips_is_an_error_because_it_is_not_one_instant(string local, string message)
    {
        var text = Valid.Replace("2027-01-19T05:00", local, StringComparison.Ordinal);
        Should.Throw<InvalidDataException>(() => LegalFixture.Parse(text, "broken")).Message.ShouldContain(message);
    }

    [Fact]
    public void The_policies_of_the_engine_change_its_rules_and_those_of_other_blocks_do_not()
    {
        var text = Valid.Replace(
            "referenceTimeZone: America/Tijuana",
            "referenceTimeZone: America/Tijuana\n  policies: { Attendance.early_arrival_counts: false, Attendance.break_overrun_grace_minutes: 5, Attendance.grace_in_minutes: 10 }",
            StringComparison.Ordinal);

        LegalFixture.Parse(text, "policies").Scenarios[0].RuleSet.WorkedTime.ShouldBe(new WorkedTimeRules(Duration.FromMinutes(5), EarlyArrivalCounts: false));
    }

    private static Duration Scheduled(LegalScenario scenario) => scenario.Inputs.Days.Single(static day => day.Scheduled is not null).Scheduled!.Scheduled;
}
