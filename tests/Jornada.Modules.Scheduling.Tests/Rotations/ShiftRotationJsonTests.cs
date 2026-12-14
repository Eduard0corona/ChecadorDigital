using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests.Rotations;

/// <summary>
/// How <c>PositionsJson</c> of a rotation (06 ENT-ShiftRotation: "posición → <c>WorkScheduleVersionId</c> + día o <c>Rest</c>") is read, refused field by
/// field and stored.
/// </summary>
public sealed class ShiftRotationJsonTests
{
    private const string Morning = "0193c2a4-1111-7000-8000-000000000001";

    private const string Night = "0193c2a4-2222-7000-8000-000000000002";

    [Fact]
    public void The_positions_are_read_in_order_from_position_0_and_stored_in_one_form()
    {
        var reading = ShiftRotationJson.Parse($$"""
            [{"workScheduleVersionId":"{{Morning}}","day":"Mon"},{"day":"Sun","workScheduleVersionId":"{{Night.ToUpperInvariant()}}"},"Rest","Rest"]
            """);

        reading.Errors.ShouldBeEmpty();
        reading.Positions.ShouldBe(
        [
            RotationPosition.Of(new Guid(Morning), IsoDayOfWeek.Monday),
            RotationPosition.Of(new Guid(Night), IsoDayOfWeek.Sunday),
            RotationPosition.Rest,
            RotationPosition.Rest,
        ]);
        ShiftRotationJson.Canonical(reading.Positions!).ShouldBe(
            $$"""[{"workScheduleVersionId":"{{Morning}}","day":"Mon"},{"workScheduleVersionId":"{{Night}}","day":"Sun"},"Rest","Rest"]""");
        ShiftRotationJson.Parse(ShiftRotationJson.Canonical(reading.Positions!)).Positions.ShouldBe(reading.Positions);
    }

    [Fact]
    public void A_cycle_of_two_days_and_one_of_366_days_are_read()
    {
        ShiftRotationJson.Parse($$"""[{"workScheduleVersionId":"{{Morning}}","day":"Tue"},"Rest"]""").Positions!.Count.ShouldBe(2);

        var year = "[" + string.Join(',', Enumerable.Repeat($$"""{"workScheduleVersionId":"{{Morning}}","day":"Wed"}""", ShiftRotationCycle.MaxLength)) + "]";
        ShiftRotationJson.Parse(year).Positions!.Count.ShouldBe(366);
    }

    [Theory]
    [InlineData("[", "", "no son un JSON válido")]
    [InlineData("""{"positions":[]}""", "", "son un arreglo")]
    [InlineData("""["Rest"]""", "", "de 2 a 366 días")]
    [InlineData("""["Rest","Rest"]""", "", "al menos un turno")]
    [InlineData("""[1,"Rest"]""", "[0]", "\"Rest\" o un turno")]
    [InlineData("""["rest","Rest"]""", "[0]", "\"Rest\" o un turno")]
    [InlineData("""[null,"Rest"]""", "[0]", "\"Rest\" o un turno")]
    [InlineData("""["Rest",{"day":"Mon"}]""", "[1].workScheduleVersionId", "Falta la versión")]
    [InlineData("""["Rest",{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001"}]""", "[1].day", "Falta el día")]
    [InlineData("""["Rest",{"workScheduleVersionId":"turno-a","day":"Mon"}]""", "[1].workScheduleVersionId", "UUID")]
    [InlineData("""["Rest",{"workScheduleVersionId":"00000000-0000-0000-0000-000000000000","day":"Mon"}]""", "[1].workScheduleVersionId", "UUID")]
    [InlineData("""["Rest",{"workScheduleVersionId":"{0193c2a4-1111-7000-8000-000000000001}","day":"Mon"}]""", "[1].workScheduleVersionId", "UUID")]
    [InlineData("""["Rest",{"workScheduleVersionId":1,"day":"Mon"}]""", "[1].workScheduleVersionId", "UUID")]
    [InlineData("""["Rest",{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001","day":"Monday"}]""", "[1].day", "Mon, Tue")]
    [InlineData("""["Rest",{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001","day":1}]""", "[1].day", "Mon, Tue")]
    [InlineData("""["Rest",{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001","day":"Mon","crew":"B"}]""", "[1].crew", "Campo desconocido")]
    [InlineData("""["Rest",{"workScheduleVersionId":"0193c2a4-1111-7000-8000-000000000001","day":"Mon","day":"Tue"}]""", "[1].day", "Campo repetido")]
    [InlineData("""["Rest",{"workScheduleVersionId":{"id":{"value":{}}},"day":"Mon"}]""", "", "no son un JSON válido")]
    public void Positions_are_refused_with_the_path_of_their_field(string json, string path, string message)
    {
        var reading = ShiftRotationJson.Parse(json);

        reading.Positions.ShouldBeNull();
        var error = reading.Errors.ShouldHaveSingleItem();
        error.Path.ShouldBe(path);
        error.Message.ShouldContain(message);
    }

    [Fact]
    public void Every_reason_comes_at_once_and_a_cycle_too_long_is_refused_with_its_positions()
    {
        var reading = ShiftRotationJson.Parse("""[1,{"day":"Someday"},"Rest"]""");

        reading.Positions.ShouldBeNull();
        reading.Errors.Select(static error => error.Path).ShouldBe(["[0]", "[1].day", "[1].workScheduleVersionId"]);

        var tooLong = "[" + string.Join(',', Enumerable.Repeat("\"Rest\"", ShiftRotationCycle.MaxLength)) + ",true]";
        ShiftRotationJson.Parse(tooLong).Errors.Select(static error => error.Path).ShouldBe(["", "[366]"]);
    }
}
