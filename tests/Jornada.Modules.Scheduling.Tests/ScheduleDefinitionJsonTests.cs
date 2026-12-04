using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests;

/// <summary>The definition of a schedule (<c>DefinitionJson</c> of 06): what it reads and every reason why it refuses one, with its path.</summary>
public sealed class ScheduleDefinitionJsonTests
{
    [Fact]
    public void The_example_of_06_is_read_with_its_two_segments_its_meal_and_the_other_days_free()
    {
        var definition = Fixtures.Definition("""
            {"days":{"Mon":{"segments":[{"start":"09:00","end":"14:00"},{"start":"16:00","end":"20:00"}],
            "breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}],"continuous":false}},
            "flex":{}}
            """);
        definition.Days.Keys.ShouldBe([IsoDayOfWeek.Monday]);
        var monday = definition.Days[IsoDayOfWeek.Monday];
        monday.Segments.ShouldBe([new WallSpan(540, 840), new WallSpan(960, 1200)]);
        monday.Breaks.ShouldBe([new ScheduledBreak(BreakType.Meal, new WallSpan(840, 900), 60, PunchRequired: false, Computable: false)]);
        monday.Continuous.ShouldBeFalse();
    }

    [Fact]
    public void Breaks_and_continuous_are_optional_and_a_nursing_break_counts_without_saying_so()
    {
        var definition = Fixtures.Definition("""
            {"days":{"Sat":{"segments":[{"start":"09:00","end":"13:00"}]},
            "Tue":{"segments":[{"start":"08:00","end":"16:00"}],"breaks":[{"type":"Lactation","window":["10:00","11:00"],"expectedMinutes":60,"punchRequired":true}],"continuous":true}}}
            """);
        definition.Days[IsoDayOfWeek.Saturday].Breaks.ShouldBeEmpty();
        definition.Days[IsoDayOfWeek.Saturday].Continuous.ShouldBeFalse();
        definition.Days[IsoDayOfWeek.Tuesday].Breaks.Single().ShouldBe(new ScheduledBreak(BreakType.Lactation, new WallSpan(600, 660), 60, PunchRequired: true, Computable: true));
        definition.Days[IsoDayOfWeek.Tuesday].Continuous.ShouldBeTrue();
    }

    public static TheoryData<string, string> Refused() => new()
    {
        { "no es JSON", "" },
        { "[]", "" },
        { "{}", "days" },
        { """{"days":[]}""", "days" },
        { """{"days":{}}""", "days" },
        { """{"days":{"Lun":{"segments":[{"start":"09:00","end":"18:00"}]}}}""", "days.Lun" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}]}},"kind":"Fixed"}""", "kind" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}]}},"flex":{"bandStart":"07:00"}}""", "flex" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}]},"Mon":{"segments":[{"start":"10:00","end":"18:00"}]}}}""", "days.Mon" },
        { """{"days":{"Mon":{}}}""", "days.Mon.segments" },
        { """{"days":{"Mon":{"segments":[]}}}""", "days.Mon.segments" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00"}]}}}""", "days.Mon.segments[0].end" },
        { """{"days":{"Mon":{"segments":[{"start":"9:00","end":"18:00"}]}}}""", "days.Mon.segments[0].start" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"24:00"}]}}}""", "days.Mon.segments[0].end" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"09:00"}]}}}""", "days.Mon.segments[0]" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00","site":"MTY"}]}}}""", "days.Mon.segments[0].site" },
        { """{"days":{"Mon":{"segments":[{"start":"06:00","end":"18:00"},{"start":"20:00","end":"07:00"}]}}}""", "days.Mon.segments" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"continuous":"no"}}}""", "days.Mon.continuous" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Siesta","window":["14:00","15:00"],"expectedMinutes":60}]}}}""", "days.Mon.breaks[0].type" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00"],"expectedMinutes":60}]}}}""", "days.Mon.breaks[0].window" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":61}]}}}""", "days.Mon.breaks[0].expectedMinutes" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":0}]}}}""", "days.Mon.breaks[0].expectedMinutes" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":30.5}]}}}""", "days.Mon.breaks[0].expectedMinutes" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["19:00","20:00"],"expectedMinutes":60}]}}}""", "days.Mon.breaks[0].window" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Lactation","window":["11:00","12:00"],"expectedMinutes":60,"computable":false}]}}}""", "days.Mon.breaks[0].computable" },
        { """{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"paid":true}]}}}""", "days.Mon.breaks[0].paid" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_definition_that_cannot_be_read_is_refused_with_the_path_of_its_field(string json, string path)
    {
        var reading = ScheduleDefinitionJson.Parse(json);
        reading.Definition.ShouldBeNull();
        reading.Errors.Select(static error => error.Path).ShouldContain(path, string.Join("; ", reading.Errors.Select(static error => $"{error.Path}: {error.Message}")));
        reading.Errors.ShouldAllBe(static error => error.Message.Length > 0);
    }

    [Fact]
    public void Every_reason_is_reported_at_once_and_too_many_segments_or_breaks_are_refused()
    {
        var reading = ScheduleDefinitionJson.Parse("""{"days":{"Mon":{"segments":[{"start":"25:00","end":"18:00"}]},"Tue":{"segments":[{"start":"09:00"}]}}}""");
        reading.Errors.Select(static error => error.Path).ShouldBe(["days.Mon.segments[0].start", "days.Tue.segments[0].end"], ignoreOrder: true);

        var segments = string.Join(',', Enumerable.Range(0, ScheduleDefinitionJson.MaxSegmentsPerDay + 1).Select(static hour => $$"""{"start":"{{hour:00}}:00","end":"{{hour:00}}:30"}"""));
        ScheduleDefinitionJson.Parse("""{"days":{"Mon":{"segments":[""" + segments + "]}}}").Errors.Single().Path.ShouldBe("days.Mon.segments");
        var breaks = string.Join(',', Enumerable.Range(0, ScheduleDefinitionJson.MaxBreaksPerDay + 1).Select(static hour => $$"""{"type":"Rest","window":["{{hour + 9:00}}:00","{{hour + 9:00}}:10"],"expectedMinutes":10}"""));
        ScheduleDefinitionJson.Parse("""{"days":{"Mon":{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[""" + breaks + "]}}}").Errors.Single().Path.ShouldBe("days.Mon.breaks");
    }

    private static readonly string[] Week = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    [Theory]
    [InlineData("""{"days":{"Mon":{"segments":[{"start":"22:00","end":"06:00"}]},"Tue":{"segments":[{"start":"05:00","end":"13:00"}]}}}""", "days.Tue")]
    [InlineData("""{"days":{"Sun":{"segments":[{"start":"22:00","end":"06:00"}]},"Mon":{"segments":[{"start":"05:00","end":"13:00"}]}}}""", "days.Mon")]
    [InlineData("""{"days":{"Fri":{"segments":[{"start":"08:00","end":"07:00"}]},"Sat":{"segments":[{"start":"06:00","end":"07:00"}]}}}""", "days.Sat")]
    [InlineData("""{"days":{"Wed":{"segments":[{"start":"20:00","end":"22:00"},{"start":"04:00","end":"06:00"}]},"Thu":{"segments":[{"start":"01:00","end":"02:00"}]}}}""", "days.Thu")]
    public void Days_that_overlap_one_another_are_refused_sunday_to_monday_included(string json, string path)
    {
        var reading = ScheduleDefinitionJson.Parse(json);
        reading.Definition.ShouldBeNull();
        reading.Errors.Select(static error => error.Path).ShouldBe([path]);
    }

    [Fact]
    public void A_night_shift_may_end_when_the_next_day_starts_and_every_day_of_the_week_may_be_worked()
    {
        var nights = string.Join(',', Week.Select(static day => $$"""
            "{{day}}":{"segments":[{"start":"22:00","end":"06:00"}]}
            """));
        ScheduleDefinitionJson.Parse("{\"days\":{" + nights + "}}").Errors.ShouldBeEmpty("from Sunday at 22:00 to Monday at 06:00 touches no other night");
        ScheduleDefinitionJson.Parse("""{"days":{"Mon":{"segments":[{"start":"22:00","end":"06:00"}]},"Tue":{"segments":[{"start":"06:00","end":"14:00"}]}}}""")
            .Errors.ShouldBeEmpty("a shift that starts when the night before ends shares no minute with it");
        ScheduleDefinitionJson.Parse("""{"days":{"Sun":{"segments":[{"start":"18:00","end":"06:00"}]},"Mon":{"segments":[{"start":"06:00","end":"18:00"}]}}}""")
            .Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Exactly_24_hours_of_segments_are_read_and_a_day_that_crosses_midnight_ends_the_next_day()
    {
        var day = Fixtures.Definition("""{"days":{"Sun":{"segments":[{"start":"08:00","end":"20:00"},{"start":"20:00","end":"08:00"}]}}}""").Days[IsoDayOfWeek.Sunday];
        day.Segments.ShouldBe([new WallSpan(480, 1200), new WallSpan(1200, 1920)]);
        day.Resolve(new LocalDate(2027, 1, 17), DateTimeZone.Utc).Scheduled.ShouldBe(Duration.FromHours(24));
    }
}
