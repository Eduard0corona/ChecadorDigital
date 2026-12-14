using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Flexible;

/// <summary>
/// How <c>DefinitionJson</c> of a flexible schedule (06 ENT-WorkScheduleVersion <c>flex</c>; RN-043; <c>SUPUESTO</c> 10 and 22 of the note of the block) is
/// read, refused field by field and stored.
/// </summary>
public sealed class FlexibleScheduleJsonTests
{
    private const string Valid = "\"bandStart\":\"07:00\",\"bandEnd\":\"10:00\",\"targetDailyMinutes\":480,\"days\":[\"Mon\"]";

    [Fact]
    public void RN_043_a_flexible_definition_is_read_and_stored_in_one_form()
    {
        var reading = FlexibleScheduleJson.Parse("""
            {"flex":{"days":["Fri","Mon","Wed"],"targetDailyMinutes":480,"coreEnd":"15:00","coreStart":"10:00","bandEnd":"10:00","bandStart":"07:00",
            "breaks":[{"type":"Meal","window":["13:00","16:00"],"expectedMinutes":60,"punchRequired":true,"computable":false}]},"days":null}
            """);

        reading.Errors.ShouldBeEmpty();
        var schedule = reading.Schedule!;
        schedule.Band.ShouldBe(new WallSpan(7 * 60, 10 * 60));
        schedule.Core.ShouldBe(new WallSpan(10 * 60, 15 * 60));
        schedule.DailyTarget.ShouldBe(Duration.FromMinutes(480));
        schedule.WeeklyTarget.ShouldBeNull();
        schedule.Days.Order().ShouldBe([IsoDayOfWeek.Monday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Friday]);
        schedule.Breaks.ShouldBe([new ScheduledBreak(BreakType.Meal, new WallSpan(13 * 60, 16 * 60), 60, PunchRequired: true, Computable: false)]);

        const string Stored = """
            {"flex":{"bandStart":"07:00","bandEnd":"10:00","coreStart":"10:00","coreEnd":"15:00","targetDailyMinutes":480,"days":["Mon","Wed","Fri"],"breaks":[{"type":"Meal","window":["13:00","16:00"],"expectedMinutes":60,"punchRequired":true,"computable":false}]}}
            """;
        FlexibleScheduleJson.Canonical(schedule).ShouldBe(Stored);
        FlexibleScheduleJson.Canonical(FlexibleScheduleJson.Parse(Stored).Schedule!).ShouldBe(Stored);
    }

    [Fact]
    public void The_fields_of_the_example_of_06_and_a_weekly_target_are_read_with_their_nulls()
    {
        // 06 ENT-WorkScheduleVersion: "flex":{"bandStart":"07:00","bandEnd":"10:00","coreStart":null,"targetDailyMinutes":480}, with its days.
        var daily = Fixtures.Flex("""{"bandStart":"07:00","bandEnd":"10:00","coreStart":null,"targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri"]}""");

        daily.Core.ShouldBeNull();
        FlexibleScheduleJson.Canonical(daily).ShouldBe(
            """{"flex":{"bandStart":"07:00","bandEnd":"10:00","coreStart":null,"coreEnd":null,"targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri"],"breaks":[]}}""");

        var reading = FlexibleScheduleJson.Parse("""
            {"days":{},"flex":{"bandStart":"08:00","bandEnd":"11:00","coreStart":null,"coreEnd":null,"targetDailyMinutes":null,"targetWeeklyMinutes":2400,
            "days":["Sat","Mon"],"breaks":null}}
            """);
        reading.Errors.ShouldBeEmpty();
        reading.Schedule!.DailyTarget.ShouldBeNull();
        reading.Schedule.WeeklyTarget.ShouldBe(Duration.FromHours(40));
        FlexibleScheduleJson.Canonical(reading.Schedule).ShouldBe(
            """{"flex":{"bandStart":"08:00","bandEnd":"11:00","coreStart":null,"coreEnd":null,"targetWeeklyMinutes":2400,"days":["Mon","Sat"],"breaks":[]}}""");
    }

    [Fact]
    public void A_band_core_hours_and_a_break_that_cross_midnight_are_read_at_their_next_occurrence()
    {
        var schedule = Fixtures.Flex("""
            {"bandStart":"22:00","bandEnd":"01:00","coreStart":"00:30","coreEnd":"06:00","targetDailyMinutes":420,"days":["Mon"],
            "breaks":[{"type":"Meal","window":["02:00","03:00"],"expectedMinutes":30,"computable":false}]}
            """);

        schedule.Band.ShouldBe(new WallSpan(22 * 60, 25 * 60));
        schedule.Core.ShouldBe(new WallSpan((24 * 60) + 30, 30 * 60));
        schedule.Breaks.ShouldHaveSingleItem().Window.ShouldBe(new WallSpan(26 * 60, 27 * 60));
        var stored = FlexibleScheduleJson.Canonical(schedule);
        stored.ShouldBe(
            """{"flex":{"bandStart":"22:00","bandEnd":"01:00","coreStart":"00:30","coreEnd":"06:00","targetDailyMinutes":420,"days":["Mon"],"breaks":[{"type":"Meal","window":["02:00","03:00"],"expectedMinutes":30,"punchRequired":false,"computable":false}]}}""");
        FlexibleScheduleJson.Parse(stored).Schedule!.Breaks.ShouldBe(schedule.Breaks);
    }

    [Theory]
    [InlineData("[", "", "no es un JSON válido")]
    [InlineData("[]", "", "objeto con \"flex\"")]
    [InlineData("{}", "flex", "Falta \"flex\"")]
    [InlineData("""{"flex":[]}""", "flex", "\"flex\" es un objeto")]
    [InlineData("""{"flex":{"bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}}""", "flex.bandStart", "Falta \"bandStart\"")]
    [InlineData("""{"flex":{"bandStart":"07:00","targetDailyMinutes":480,"days":["Mon"]}}""", "flex.bandEnd", "Falta \"bandEnd\"")]
    [InlineData("""{"flex":{"bandStart":"25:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}}""", "flex.bandStart", "\"HH:mm\"")]
    [InlineData("""{"flex":{"bandStart":null,"bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon"]}}""", "flex.bandStart", "\"HH:mm\"")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"07:00","targetDailyMinutes":480,"days":["Mon"]}}""", "flex.bandEnd", "distinta")]
    [InlineData("""{"flex":{"coreStart":"09:00",""" + Valid + "}}", "flex.coreEnd", "o ninguna de las dos")]
    [InlineData("""{"flex":{"coreEnd":"15:00",""" + Valid + "}}", "flex.coreStart", "o ninguna de las dos")]
    [InlineData("""{"flex":{"coreStart":"09:00","coreEnd":null,""" + Valid + "}}", "flex.coreEnd", "o ninguna de las dos")]
    [InlineData("""{"flex":{"coreStart":"06:59","coreEnd":"15:00",""" + Valid + "}}", "flex.coreStart", "dentro de la banda")]
    [InlineData("""{"flex":{"coreStart":"10:01","coreEnd":"15:00",""" + Valid + "}}", "flex.coreStart", "dentro de la banda")]
    [InlineData("""{"flex":{"coreStart":"09:00","coreEnd":"09:00",""" + Valid + "}}", "flex.coreEnd", "distinta")]
    [InlineData("""{"flex":{"coreStart":"9","coreEnd":"15:00",""" + Valid + "}}", "flex.coreStart", "\"HH:mm\"")]
    [InlineData("""{"flex":{"targetWeeklyMinutes":2400,""" + Valid + "}}", "flex", "un solo objetivo")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","days":["Mon"]}}""", "flex", "Falta el objetivo")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":null,"targetWeeklyMinutes":null,"days":["Mon"]}}""", "flex", "Falta el objetivo")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":0,"days":["Mon"]}}""", "flex.targetDailyMinutes", "de 1 a 1,440")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":1441,"days":["Mon"]}}""", "flex.targetDailyMinutes", "de 1 a 1,440")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480.5,"days":["Mon"]}}""", "flex.targetDailyMinutes", "número entero")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":"480","days":["Mon"]}}""", "flex.targetDailyMinutes", "número entero")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetWeeklyMinutes":0,"days":["Mon"]}}""", "flex.targetWeeklyMinutes", "de 1 a 10,080")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetWeeklyMinutes":10081,"days":["Mon"]}}""", "flex.targetWeeklyMinutes", "de 1 a 10,080")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480}}""", "flex.days", "Falta \"days\"")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":[]}}""", "flex.days", "de 1 a 7 días")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":"Mon"}}""", "flex.days", "de 1 a 7 días")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri","Sat","Sun","Mon"]}}""", "flex.days", "de 1 a 7 días")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Lun"]}}""", "flex.days[0]", "Mon, Tue")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon",1]}}""", "flex.days[1]", "Mon, Tue")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon","Mon"]}}""", "flex.days[1]", "Día repetido")]
    [InlineData("""{"flex":{"breaks":{},""" + Valid + "}}", "flex.breaks", "a lo más 6 pausas")]
    [InlineData("""{"flex":{"breaks":[{"type":"Lunch","window":["13:00","14:00"],"expectedMinutes":60}],""" + Valid + "}}", "flex.breaks[0].type", "Meal, Rest")]
    [InlineData("""{"flex":{"breaks":[{"type":"Meal","window":["13:00","14:00"],"expectedMinutes":61}],""" + Valid + "}}", "flex.breaks[0].expectedMinutes", "lo que dura su ventana")]
    [InlineData("""{"flex":{"breaks":[{"type":"Lactation","window":["12:00","13:00"],"expectedMinutes":60,"computable":false}],""" + Valid + "}}", "flex.breaks[0].computable", "art. 170")]
    [InlineData("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":1400,"days":["Mon"],"breaks":[{"type":"Meal","window":["13:00","14:00"],"expectedMinutes":60,"computable":false}]}}""", "flex.breaks", "a lo más 24 horas")]
    [InlineData("""{"flex":{"lateRef":"10:00",""" + Valid + "}}", "flex.lateRef", "Campo desconocido")]
    [InlineData("""{"flex":{"bandStart":"06:00",""" + Valid + "}}", "flex.bandStart", "Campo repetido")]
    [InlineData("""{"kind":"Flexible","flex":{""" + Valid + "}}", "kind", "Campo desconocido")]
    [InlineData("""{"days":{"Mon":{"segments":[{"start":"09:00","end":"17:00"}]}},"flex":{""" + Valid + "}}", "days", "\"flex.days\"")]
    [InlineData("""{"flex":{"breaks":[{"window":[[["07:00"]]]}]}}""", "", "no es un JSON válido")]
    public void A_flexible_definition_is_refused_with_the_path_of_its_field(string json, string path, string message)
    {
        var reading = FlexibleScheduleJson.Parse(json);

        reading.Schedule.ShouldBeNull();
        var error = reading.Errors.ShouldHaveSingleItem();
        error.Path.ShouldBe(path);
        error.Message.ShouldContain(message);
    }

    [Fact]
    public void Every_reason_comes_at_once()
    {
        var reading = FlexibleScheduleJson.Parse("""{"flex":{"bandStart":"x","coreStart":"09:00","days":["Mon","Mon"],"extra":1},"other":2}""");

        reading.Schedule.ShouldBeNull();
        reading.Errors.Select(static error => error.Path).ShouldBe(["flex.extra", "flex.bandStart", "flex.bandEnd", "flex.coreEnd", "flex", "flex.days[1]", "other"]);
    }

    [Fact]
    public void A_fixed_definition_is_not_a_flexible_one_and_a_flexible_one_is_not_fixed()
    {
        const string Fixed = """{"days":{"Mon":{"segments":[{"start":"09:00","end":"17:00"}]}}}""";
        const string Flexible = """{"flex":{""" + Valid + "}}";

        FlexibleScheduleJson.Parse(Fixed).Errors.Select(static error => error.Path).ShouldBe(["flex", "days"]);
        ScheduleDefinitionJson.Parse(Flexible).Errors.Select(static error => error.Path).ShouldBe(["days", "flex"]);
    }
}
