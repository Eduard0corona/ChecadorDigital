using System.Text.Json;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Overrides;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.ShiftOverrides;

/// <summary>
/// The shape of a change of shift and of the filters of its list (07 <c>/employees/{employeeId}/shift-overrides</c>, BLK-F2-003 part 3f): what the
/// validators refuse, by field, before anything is read; and how <c>DefinitionJson</c> (06 ENT-ShiftOverride) is read and stored.
/// </summary>
public sealed class OverrideRulesTests
{
    private const string Morning = "0193c2a4-1111-7000-8000-000000000001";

    private static readonly EmployeeScope Everyone = EmployeeScope.WholeTenant;

    [Fact]
    public void A_change_has_a_date_and_a_shift_or_rest_and_may_designate_a_holiday_and_give_a_reason()
    {
        OverrideRules.Errors(Draft()).ShouldBeEmpty();
        OverrideRules.Errors(Draft() with { Definition = Json("\"Rest\"") }).ShouldBeEmpty();
        OverrideRules.Errors(Draft() with { IsHolidayWorkDesignation = true, Reason = "Inventario anual", AcceptWarnings = true }).ShouldBeEmpty();
        OverrideRules.Errors(Draft() with { IsHolidayWorkDesignation = false, Reason = new string('x', OverrideRules.ReasonMaxLength) }).ShouldBeEmpty();
    }

    [Fact]
    public void A_change_without_a_body_is_refused() =>
        Fields(OverrideRules.Errors((ShiftOverrideDraft?)null)).ShouldBe(["body"]);

    [Theory]
    [InlineData(null)]
    [InlineData("2027-1-4")]
    [InlineData("2027-02-30")]
    [InlineData("04/01/2027")]
    public void The_date_is_an_iso_date(string? date) =>
        Fields(OverrideRules.Errors(Draft() with { WorkdayDate = date })).ShouldBe(["workdayDate"]);

    [Theory]
    [InlineData("null", "definition")]
    [InlineData("\"rest\"", "definition")]
    [InlineData("1", "definition")]
    [InlineData("[\"Rest\"]", "definition")]
    [InlineData("""{"day":"Mon"}""", "definition.workScheduleVersionId")]
    [InlineData("""{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001"}""", "definition.day")]
    [InlineData("""{"workScheduleVersionId":"turno-a","day":"Mon"}""", "definition.workScheduleVersionId")]
    [InlineData("""{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001","day":"Lun"}""", "definition.day")]
    public void The_day_is_rest_or_the_shift_of_a_day_of_a_version_refused_by_its_path(string definition, string field) =>
        Fields(OverrideRules.Errors(Draft() with { Definition = Json(definition) })).ShouldBe([field]);

    [Fact]
    public void The_day_is_required() =>
        Fields(OverrideRules.Errors(Draft() with { Definition = null })).ShouldBe(["definition"]);

    [Fact]
    public void Only_a_shift_designates_a_holiday_to_be_worked() =>
        Fields(OverrideRules.Errors(Draft() with { Definition = Json("\"Rest\""), IsHolidayWorkDesignation = true })).ShouldBe(["isHolidayWorkDesignation"]);

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("Turno\nextra")]
    [InlineData("Turno\textra")]
    public void A_reason_has_text_without_control_characters(string reason) =>
        Fields(OverrideRules.Errors(Draft() with { Reason = reason })).ShouldBe(["reason"]);

    [Fact]
    public void A_reason_takes_at_most_200_characters() =>
        Fields(OverrideRules.Errors(Draft() with { Reason = new string('x', OverrideRules.ReasonMaxLength + 1) })).ShouldBe(["reason"]);

    [Fact]
    public void Every_field_is_refused_at_once() =>
        Fields(OverrideRules.Errors(new ShiftOverrideDraft("4-ene", Json("\"Rest\""), true, " "))).ShouldBe(["workdayDate", "isHolidayWorkDesignation", "reason"]);

    [Fact]
    public void The_list_takes_an_optional_range_of_days_both_included_and_a_page_of_1_to_200()
    {
        OverrideRules.Errors(Query()).ShouldBeEmpty();
        OverrideRules.Errors(Query(from: "2027-01-04", to: "2027-01-04", limit: 200)).ShouldBeEmpty("from and to are included (07 §1.5): one day is a range");
        OverrideRules.Errors(Query(from: "2027-01-04")).ShouldBeEmpty();
        OverrideRules.Errors(Query(to: "2027-01-04", limit: 1)).ShouldBeEmpty();

        Fields(OverrideRules.Errors(Query(from: "2027-1-4"))).ShouldBe(["from"]);
        Fields(OverrideRules.Errors(Query(to: "mañana"))).ShouldBe(["to"]);
        Fields(OverrideRules.Errors(Query(from: "2027-01-05", to: "2027-01-04"))).ShouldBe(["to"]);
        Fields(OverrideRules.Errors(Query(limit: 0))).ShouldBe(["limit"]);
        Fields(OverrideRules.Errors(Query(limit: 201))).ShouldBe(["limit"]);
        Fields(OverrideRules.Errors(Query(cursor: "no-es-un-cursor"))).ShouldBe(["cursor"]);
    }

    [Fact]
    public void A_cursor_belongs_to_the_worker_and_the_range_it_was_given_for()
    {
        var query = Query(from: "2027-01-01", to: "2027-01-31");
        var cursor = new NameCursor("2027-01-04", Guid.Parse("0193c2a4-aaaa-7000-8000-000000000001")).Encode(ListShiftOverridesHandler.Filters(query));

        OverrideRules.Errors(query with { Cursor = cursor }).ShouldBeEmpty();
        OverrideRules.Cursor(cursor, ListShiftOverridesHandler.Filters(query)).ShouldBe((new DateOnly(2027, 1, 4), Guid.Parse("0193c2a4-aaaa-7000-8000-000000000001")));

        Fields(OverrideRules.Errors(query with { Cursor = cursor, To = "2027-02-28" })).ShouldBe(["cursor"]);
        Fields(OverrideRules.Errors(query with { Cursor = cursor, EmployeeId = Guid.CreateVersion7() })).ShouldBe(["cursor"]);
    }

    [Fact]
    public void The_day_is_stored_in_one_form_and_read_back()
    {
        var shift = ShiftOverrideJson.Read(Json($$"""{"day":"Sun","workScheduleVersionId":"{{Morning.ToUpperInvariant()}}"}"""), "definition");

        shift.Errors.ShouldBeEmpty();
        shift.Day.ShouldBe(RotationPosition.Of(new Guid(Morning), IsoDayOfWeek.Sunday));
        ShiftOverrideJson.Canonical(shift.Day!.Value).ShouldBe($$"""{"workScheduleVersionId":"{{Morning}}","day":"Sun"}""");
        ShiftOverrideJson.Parse(ShiftOverrideJson.Canonical(shift.Day.Value)).ShouldBe(shift.Day.Value);

        var rest = ShiftOverrideJson.Read(Json("\"Rest\""), "definition");
        rest.Day.ShouldBe(RotationPosition.Rest);
        ShiftOverrideJson.Canonical(RotationPosition.Rest).ShouldBe("\"Rest\"");
        ShiftOverrideJson.Parse("\"Rest\"").IsRest.ShouldBeTrue();
    }

    [Theory]
    [InlineData("""{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001","day":"Mon","extra":1}""")]
    [InlineData("""{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001","day":"Mon","day":"Tue"}""")]
    [InlineData("""{"workScheduleVersionId":"00000000-0000-0000-0000-000000000000","day":"Mon"}""")]
    public void A_shift_with_other_fields_repeated_fields_or_an_empty_version_is_refused(string definition) =>
        ShiftOverrideJson.Read(Json(definition), "definition").Errors.ShouldNotBeEmpty();

    [Theory]
    [InlineData("\"Descanso\"")]
    [InlineData("{}")]
    [InlineData("[")]
    public void A_stored_day_the_module_does_not_read_is_a_broken_row(string json) =>
        Should.Throw<Exception>(() => ShiftOverrideJson.Parse(json));

    private static ShiftOverrideDraft Draft() => new("2027-01-04", Json($$"""{"workScheduleVersionId":"{{Morning}}","day":"Mon"}"""));

    private static ListShiftOverridesQuery Query(string? from = null, string? to = null, int? limit = null, string? cursor = null) =>
        new(Everyone, Guid.Parse("0193c2a4-eeee-7000-8000-000000000001"), from, to, limit, cursor);

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static List<string> Fields(IEnumerable<Error> errors) => [.. errors.Select(static error => error.FieldErrors!.Keys.Single())];
}
