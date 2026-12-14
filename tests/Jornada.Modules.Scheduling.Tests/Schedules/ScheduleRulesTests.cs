using System.Text.Json;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Tests.Schedules;

/// <summary>The shape of a template and of a version (07 /work-schedules): what the validator refuses, by field, before anything is read or written.</summary>
public sealed class ScheduleRulesTests
{
    private const string Weekday = """{"segments":[{"start":"09:00","end":"18:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}]}""";

    private static readonly JsonElement Weekdays = Json("""{"days":{"Mon":""" + Weekday + ""","Tue":""" + Weekday + "}}");

    private static readonly JsonElement Band = Json("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon","Tue","Wed","Thu","Fri"]}}""");

    [Theory]
    [InlineData("Fixed")]
    [InlineData("WeeklyVariable")]
    public void A_template_with_hours_and_a_definition_that_reads_is_valid(string kind)
    {
        ScheduleRules.Errors(new WorkScheduleDraft("OFICINA-1", "Oficina", kind, "2027-01-04", Weekdays)).ShouldBeEmpty();
    }

    [Fact]
    public void A_template_without_hours_takes_no_definition()
    {
        ScheduleRules.Errors(new WorkScheduleDraft("SIN-HORARIO", "Sin horario", "Unscheduled", "2027-01-04", null)).ShouldBeEmpty();
        ScheduleRules.Errors(new WorkScheduleDraft("SIN-HORARIO", "Sin horario", "Unscheduled", "2027-01-04", Json("null"))).ShouldBeEmpty();
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("SIN-HORARIO", "Sin horario", "Unscheduled", "2027-01-04", Weekdays))).ShouldBe(["definition"]);
    }

    [Theory]
    [InlineData(null, "code")]
    [InlineData("oficina", "code")]
    [InlineData("-OFICINA", "code")]
    [InlineData("OFICINA CENTRAL", "code")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456", "code")]
    [InlineData("ABC\n", "code")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345\n", "code")]
    public void A_code_is_uppercase_letters_digits_dash_and_underscore_up_to_32(string? code, string field)
    {
        Fields(ScheduleRules.Errors(new WorkScheduleDraft(code, "Oficina", "Fixed", "2027-01-04", Weekdays))).ShouldBe([field]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" Oficina")]
    [InlineData("Oficina ")]
    public void A_name_has_no_spaces_at_its_ends(string? name)
    {
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", name, "Fixed", "2027-01-04", Weekdays))).ShouldBe(["name"]);
        ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", new string('n', 200), "Fixed", "2027-01-04", Weekdays)).ShouldBeEmpty();
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", new string('n', 201), "Fixed", "2027-01-04", Weekdays))).ShouldBe(["name"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("fixed")]
    [InlineData("Rotating")]
    [InlineData("flexible")]
    public void A_kind_is_fixed_weekly_variable_flexible_or_unscheduled(string? kind)
    {
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", kind, "2027-01-04", Weekdays))).ShouldBe(["kind"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2027-1-4")]
    [InlineData("2027-02-30")]
    [InlineData("04/01/2027")]
    [InlineData("1899-12-31")]
    [InlineData("9999-01-01")]
    [InlineData("2027-01-04T00:00")]
    public void A_first_day_is_an_iso_date_between_1900_and_9998(string? validFrom)
    {
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", "Fixed", validFrom, Weekdays))).ShouldBe(["validFrom"]);
        Fields(ScheduleRules.Errors(new WorkScheduleVersionDraft(validFrom, Weekdays))).ShouldBe(["validFrom"]);
    }

    [Fact]
    public void A_template_with_hours_needs_a_definition_and_a_fixed_one_has_the_same_hours_every_day()
    {
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", "Fixed", "2027-01-04", null))).ShouldBe(["definition"]);
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", "WeeklyVariable", "2027-01-04", Json("null")))).ShouldBe(["definition"]);

        var different = Json("""{"days":{"Mon":""" + Weekday + ""","Sat":{"segments":[{"start":"09:00","end":"13:00"}]}}}""");
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", "Fixed", "2027-01-04", different))).ShouldBe(["kind"]);
        ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", "WeeklyVariable", "2027-01-04", different)).ShouldBeEmpty();
    }

    [Fact]
    public void A_definition_that_does_not_read_is_refused_at_the_path_of_each_field()
    {
        var wrong = Json("""{"days":{"Mon":{"segments":[{"start":"9:00","end":"18:00"}]},"Lun":{"segments":[]}}}""");

        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", "WeeklyVariable", "2027-01-04", wrong)))
            .ShouldBe(["definition.days.Lun", "definition.days.Mon.segments[0].start"], ignoreOrder: true);
        Fields(ScheduleRules.Errors(new WorkScheduleVersionDraft("2027-02-01", wrong)))
            .ShouldBe(["definition.days.Lun", "definition.days.Mon.segments[0].start"], ignoreOrder: true);
        Fields(ScheduleRules.Errors(new WorkScheduleVersionDraft("2027-02-01", Json("[]")))).ShouldBe(["definition"]);
    }

    [Fact]
    public void A_flexible_template_takes_a_band_a_target_and_its_days_in_flex()
    {
        // BLK-F2-003 part 3g: the kind Flexible is saved, read by FlexibleScheduleJson (3c) with its errors at the path of each field.
        ScheduleRules.Errors(new WorkScheduleDraft("FLEX", "Flexible", "Flexible", "2027-01-04", Band)).ShouldBeEmpty();
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("FLEX", "Flexible", "Flexible", "2027-01-04", null))).ShouldBe(["definition"]);

        var wrong = Json("""{"flex":{"bandStart":"7:00","bandEnd":"10:00","targetDailyMinutes":480,"days":["Mon","Lun"]}}""");
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("FLEX", "Flexible", "Flexible", "2027-01-04", wrong)))
            .ShouldBe(["definition.flex.bandStart", "definition.flex.days[1]"], ignoreOrder: true);

        // Each kind reads its own shape: a flexible template has no segments by day, and a template of days has no flex.
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("FLEX", "Flexible", "Flexible", "2027-01-04", Weekdays)))
            .ShouldBe(["definition.flex", "definition.days"], ignoreOrder: true);
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", "Fixed", "2027-01-04", Band))).ShouldContain("definition.flex");
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("OFICINA", "Oficina", "WeeklyVariable", "2027-01-04", Band))).ShouldContain("definition.flex");
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("SIN-HORARIO", "Sin horario", "Unscheduled", "2027-01-04", Band))).ShouldBe(["definition"]);
    }

    [Fact]
    public void A_version_reads_its_definition_by_its_shape_and_its_template_by_its_kind()
    {
        ScheduleRules.Errors(new WorkScheduleVersionDraft("2027-02-01", Band)).ShouldBeEmpty();
        Fields(ScheduleRules.Errors(new WorkScheduleVersionDraft("2027-02-01", Json("""{"flex":{"bandStart":"07:00","bandEnd":"10:00","days":["Mon"]}}"""))))
            .ShouldBe(["definition.flex"]);

        ScheduleRules.DefinitionErrors("Flexible", Band).ShouldBeEmpty();
        ScheduleRules.DefinitionErrors("Flexible", null).Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(["definition"]);
        ScheduleRules.DefinitionErrors("Flexible", Weekdays).Select(static error => error.FieldErrors!.Keys.Single())
            .ShouldBe(["definition.flex", "definition.days"], ignoreOrder: true);
        ScheduleRules.DefinitionErrors("Fixed", Band).Select(static error => error.FieldErrors!.Keys.Single()).ShouldContain("definition.flex");
    }

    [Fact]
    public void A_flexible_definition_is_stored_in_its_canonical_form()
    {
        // SUPUESTO 22 and 36 of BLK-F2-003: what is stored is what FlexibleScheduleJson writes, whatever the order or the spaces of what came.
        var came = Json("""{ "flex": { "days": ["Fri","Mon"], "targetWeeklyMinutes": 900, "bandEnd": "10:00", "bandStart": "06:00" } }""");

        var definition = ScheduleRules.Definition("Flexible", came);

        definition.Days.ShouldBeNull();
        definition.WorksNoDay.ShouldBeFalse();
        definition.Json.ShouldBe(
            """{"flex":{"bandStart":"06:00","bandEnd":"10:00","coreStart":null,"coreEnd":null,"targetWeeklyMinutes":900,"days":["Mon","Fri"],"breaks":[]}}""");
        FlexibleScheduleJson.Canonical(FlexibleScheduleJson.Parse(definition.Json).Schedule!).ShouldBe(definition.Json);
        ScheduleRules.Definition("Unscheduled", null).WorksNoDay.ShouldBeTrue();
        ScheduleRules.Definition("Fixed", Weekdays).WorksNoDay.ShouldBeFalse();
    }

    [Fact]
    public void A_version_leaves_to_its_template_whether_a_definition_is_needed()
    {
        // The kind of the template decides (the handler, DefinitionErrors): the validator only reads what came.
        ScheduleRules.Errors(new WorkScheduleVersionDraft("2027-02-01", null)).ShouldBeEmpty();
        ScheduleRules.DefinitionErrors("Fixed", null).Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(["definition"]);
        ScheduleRules.DefinitionErrors("Unscheduled", Weekdays).Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(["definition"]);
        ScheduleRules.DefinitionErrors("Unscheduled", null).ShouldBeEmpty();
    }

    [Fact]
    public void Every_reason_comes_at_once()
    {
        Fields(ScheduleRules.Errors(new WorkScheduleDraft("x", "", "Rotating", "mañana", Weekdays))).ShouldBe(["code", "name", "kind", "validFrom"]);
        Fields(ScheduleRules.Errors((WorkScheduleDraft?)null)).ShouldBe(["body"]);
        Fields(ScheduleRules.Errors((WorkScheduleVersionDraft?)null)).ShouldBe(["body"]);
    }

    private static JsonElement Json(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static List<string> Fields(IEnumerable<Error> errors) => [.. errors.Select(static error => error.FieldErrors!.Keys.Single())];
}
