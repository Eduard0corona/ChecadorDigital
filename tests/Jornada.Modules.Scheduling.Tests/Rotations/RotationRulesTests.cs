using System.Text.Json;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Scheduling.Domain;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Rotations;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Rotations;

/// <summary>
/// The shape of a rotation, of its change and of the filters of its list (07 /shift-rotations, BLK-F2-003 part 3e): what the validators refuse, by field,
/// before anything is read; and how its shifts are checked against the versions they name (each version exists in the tenant and works that day).
/// </summary>
public sealed class RotationRulesTests
{
    private static readonly Guid Morning = Guid.Parse("0193c2a4-1111-7000-8000-000000000001");

    private static readonly Guid Night = Guid.Parse("0193c2a4-2222-7000-8000-000000000002");

    private const string Weekdays = """{"days":{"Mon":{"segments":[{"start":"06:00","end":"14:00"}]},"Tue":{"segments":[{"start":"06:00","end":"14:00"}]}}}""";

    private static readonly IReadOnlyList<ShiftRotationCrewDraft?> TwoCrews = [new("A", 0), new("B", 2)];

    [Fact]
    public void A_rotation_has_a_name_an_anchor_its_positions_and_its_crews_each_with_an_offset_shorter_than_the_cycle()
    {
        RotationRules.Errors(Draft()).ShouldBeEmpty();
        RotationRules.Errors(Draft(crews: [new("A", 0), new("B_2", 3), new("7", 1)])).ShouldBeEmpty("an offset goes from 0 to N − 1 (SUPUESTO 4 of the block)");
        RotationRules.Errors(Draft() with { AcceptWarnings = true }).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" Planta")]
    [InlineData("Planta ")]
    public void The_name_is_required_without_spaces_at_its_ends(string? name) =>
        Fields(RotationRules.Errors(Draft() with { Name = name })).ShouldBe(["name"]);

    [Fact]
    public void The_name_takes_at_most_200_characters() =>
        Fields(RotationRules.Errors(Draft() with { Name = new string('x', RotationRules.NameMaxLength + 1) })).ShouldBe(["name"]);

    [Theory]
    [InlineData(null)]
    [InlineData("2027-1-4")]
    [InlineData("2027-02-30")]
    [InlineData("04/01/2027")]
    public void The_anchor_is_an_iso_date(string? anchor) =>
        Fields(RotationRules.Errors(Draft() with { AnchorDate = anchor })).ShouldBe(["anchorDate"]);

    [Fact]
    public void The_positions_are_required_and_refused_by_the_path_of_each_one()
    {
        Fields(RotationRules.Errors(Draft() with { Positions = null })).ShouldBe(["positions"]);
        Fields(RotationRules.Errors(Draft() with { Positions = Json("null") })).ShouldBe(["positions"]);
        Fields(RotationRules.Errors(Draft() with { Positions = Json("""["Rest","Rest"]""") })).ShouldBe(["positions"], "a cycle without shifts is not a rotation");
        Fields(RotationRules.Errors(Draft() with { Positions = Json($$"""[{"workScheduleVersionId":"{{Morning}}","day":"Lun"},"Rest"]""") }))
            .ShouldBe(["positions[0].day"]);
    }

    [Fact]
    public void A_rotation_takes_from_one_crew_to_the_most_and_each_code_once()
    {
        Fields(RotationRules.Errors(Draft(crews: null))).ShouldBe(["crews"]);
        Fields(RotationRules.Errors(Draft(crews: []))).ShouldBe(["crews"]);
        Fields(RotationRules.Errors(Draft(crews: [.. Enumerable.Range(0, RotationRules.MaxCrews + 1).Select(static index => new ShiftRotationCrewDraft("C" + index, 0))])))
            .ShouldBe(["crews"]);
        Fields(RotationRules.Errors(Draft(crews: [new("A", 0), new("A", 1)]))).ShouldBe(["crews[1].crewCode"]);
        Fields(RotationRules.Errors(Draft(crews: [new("A", 0), null]))).ShouldBe(["crews[1]"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("_A")]
    [InlineData("A-1")]
    [InlineData("TURNO MAÑANA")]
    [InlineData("ABCDEFGHIJKLMNOPQ")]
    public void The_code_of_a_crew_is_1_to_16_uppercase_letters_digits_or_underscores_and_names_its_field_in_the_audit_log(string? code)
    {
        Fields(RotationRules.Errors(Draft(crews: [new(code, 0)]))).ShouldBe(["crews[0].crewCode"]);
        RotationRules.CrewCode().IsMatch("ABCDEFGHIJKLMNOP").ShouldBeTrue("16 characters, the vc(16) of 06");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    [InlineData(4)]
    [InlineData(366)]
    public void The_offset_of_a_crew_goes_from_0_to_the_length_of_the_cycle_minus_1(int? offset) =>
        Fields(RotationRules.Errors(Draft(crews: [new("A", offset)]))).ShouldBe(["crews[0].offsetDays"]);

    [Fact]
    public void Every_field_is_refused_at_once_and_a_missing_body_on_its_own()
    {
        Fields(RotationRules.Errors(new ShiftRotationDraft(null, null, null, null))).ShouldBe(["name", "anchorDate", "positions", "crews"]);
        Fields(RotationRules.Errors((ShiftRotationDraft?)null)).ShouldBe(["body"]);
    }

    [Fact]
    public void A_change_names_the_rotation_its_status_and_all_its_crews_and_checks_each_offset_against_the_longest_cycle_until_the_row_is_read()
    {
        RotationRules.Errors(new ShiftRotationEdit("Planta", "Active", TwoCrews)).ShouldBeEmpty();
        RotationRules.Errors(new ShiftRotationEdit("Planta", "Inactive", [new("A", ShiftRotationCycle.MaxLength - 1)])).ShouldBeEmpty();

        Fields(RotationRules.Errors(new ShiftRotationEdit("Planta", "Activa", TwoCrews))).ShouldBe(["status"]);
        Fields(RotationRules.Errors(new ShiftRotationEdit("Planta", null, TwoCrews))).ShouldBe(["status"]);
        Fields(RotationRules.Errors(new ShiftRotationEdit("Planta", "Active", [new("A", ShiftRotationCycle.MaxLength)]))).ShouldBe(["crews[0].offsetDays"]);
        Fields(RotationRules.Errors(new ShiftRotationEdit(null, null, null))).ShouldBe(["name", "status", "crews"]);
        Fields(RotationRules.Errors((ShiftRotationEdit?)null)).ShouldBe(["body"]);
    }

    [Fact]
    public void The_list_filters_by_a_status_and_takes_a_page_whose_cursor_only_serves_the_filters_that_made_it()
    {
        RotationRules.Errors(new ListShiftRotationsQuery(null, null, null)).ShouldBeEmpty();
        RotationRules.Errors(new ListShiftRotationsQuery("Inactive", 200, null)).ShouldBeEmpty();
        Fields(RotationRules.Errors(new ListShiftRotationsQuery("active", null, null))).ShouldBe(["status"]);
        Fields(RotationRules.Errors(new ListShiftRotationsQuery(null, 0, null))).ShouldBe(["limit"]);
        Fields(RotationRules.Errors(new ListShiftRotationsQuery(null, 201, null))).ShouldBe(["limit"]);
        Fields(RotationRules.Errors(new ListShiftRotationsQuery(null, null, "no-es-un-cursor"))).ShouldBe(["cursor"]);

        var active = new ListShiftRotationsQuery("Active", 10, null);
        var cursor = new NameCursor("Planta", Morning).Encode(ListShiftRotationsHandler.Filters(active));
        RotationRules.Errors(active with { Cursor = cursor }).ShouldBeEmpty();
        Fields(RotationRules.Errors(active with { Status = "Inactive", Cursor = cursor })).ShouldBe(["cursor"], "another status is another query (07 §1.5)");
    }

    [Fact]
    public void A_shift_that_names_a_version_not_in_the_tenant_is_a_404_that_says_which_day_of_the_cycle()
    {
        var shifts = RotationRules.Shifts(Positions(Morning, Night), Versions(Version(Morning)));

        var error = shifts.Error.ShouldNotBeNull();
        error.Type.ShouldBe(ErrorType.NotFound);
        error.Message.ShouldBe("La versión de plantilla del día 3 del ciclo no existe.");
    }

    [Fact]
    public void A_shift_is_a_day_with_segments_of_an_active_fixed_or_weekly_template_and_each_one_that_is_not_is_refused_by_its_path()
    {
        var versions = Versions(Version(Morning), Version(Night, kind: "WeeklyVariable"));
        var shifts = RotationRules.Shifts(Positions(Morning, Night), versions);
        shifts.IsSuccess.ShouldBeTrue();
        shifts.Value.Keys.Order().ShouldBe(new[] { Morning, Night }.Order());

        Fields(RotationRules.Shifts(Positions(Morning, Night), Versions(Version(Morning), Version(Night, kind: "Flexible")))).ShouldBe(["positions[2].workScheduleVersionId"]);
        Fields(RotationRules.Shifts(Positions(Morning, Night), Versions(Version(Morning), Version(Night, kind: "Unscheduled")))).ShouldBe(["positions[2].workScheduleVersionId"]);
        Fields(RotationRules.Shifts(Positions(Morning, Night), Versions(Version(Morning, status: "Inactive"), Version(Night)))).ShouldBe(["positions[0].workScheduleVersionId"]);

        // The version works Monday and Tuesday: a shift on its Wednesday has no segments.
        var wednesday = new List<RotationPosition> { RotationPosition.Of(Morning, IsoDayOfWeek.Wednesday), RotationPosition.Rest };
        Fields(RotationRules.Shifts(wednesday, Versions(Version(Morning)))).ShouldBe(["positions[0].day"]);
    }

    [Fact]
    public void A_stored_rotation_reads_back_as_its_cycle_and_its_view_with_the_crews_in_order_and_without_warnings()
    {
        var rotation = new ShiftRotation
        {
            Id = Guid.CreateVersion7(),
            Name = "Planta",
            CycleLengthDays = 4,
            AnchorDate = new DateOnly(2027, 1, 1),
            PositionsJson = ShiftRotationJson.Canonical(Positions(Morning, Night)),
            Status = "Active",
            RowVersion = [0, 0, 0, 0, 0, 0, 0, 7],
        };

        var cycle = RotationRules.Cycle(rotation);
        cycle.Anchor.ShouldBe(new LocalDate(2027, 1, 1));
        cycle.Positions.ShouldBe(Positions(Morning, Night));

        var view = RotationRules.View(
            rotation, [new ShiftRotationCrew { CrewCode = "B", OffsetDays = 2 }, new ShiftRotationCrew { CrewCode = "A", OffsetDays = 0 }], warnings: null);
        view.AnchorDate.ShouldBe("2027-01-01");
        view.CycleLengthDays.ShouldBe(4);
        view.Crews.ShouldBe([new ShiftRotationCrewView("A", 0), new ShiftRotationCrewView("B", 2)]);
        view.Positions.GetRawText().ShouldBe(rotation.PositionsJson);
        view.Warnings.ShouldBeNull();
        view.Etag.ShouldBe(EntityTags.Format(rotation.RowVersion));
    }

    /// <summary>A cycle of four days: Monday of <paramref name="first"/>, rest, Monday of <paramref name="second"/>, rest.</summary>
    private static List<RotationPosition> Positions(Guid first, Guid second) =>
        [RotationPosition.Of(first, IsoDayOfWeek.Monday), RotationPosition.Rest, RotationPosition.Of(second, IsoDayOfWeek.Monday), RotationPosition.Rest];

    private static ShiftRotationDraft Draft() => Draft(TwoCrews);

    private static ShiftRotationDraft Draft(IReadOnlyList<ShiftRotationCrewDraft?>? crews) =>
        new("Planta", "2027-01-01", Json(ShiftRotationJson.Canonical(Positions(Morning, Night))), crews);

    private static ShiftVersion Version(Guid id, string kind = "Fixed", string status = "Active") => new(id, Guid.CreateVersion7(), 1, kind, status, Weekdays);

    private static Dictionary<Guid, ShiftVersion> Versions(params ShiftVersion[] versions) => versions.ToDictionary(static version => version.Id);

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static List<string> Fields(IEnumerable<Error> errors) => [.. errors.Select(static error => error.FieldErrors!.Keys.Single())];

    private static List<string> Fields(Result result) => [.. result.Error.ShouldNotBeNull().FieldErrors.ShouldNotBeNull().Keys];
}
