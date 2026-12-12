using System.Globalization;
using System.Text;
using Jornada.Modules.Platform.Geography;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Geography;

/// <summary>
/// The reading of the municipalities of the Marco Geoestadístico (05 §7.2, BLK-F1-010 part 10c-3): each line a municipality with its state, its zone and
/// its boundary valid and oriented as SQL Server reads the inside of a <c>geography</c>, and a file that is not what it should be rejected with the line
/// and never a value of it.
/// </summary>
public sealed class MunicipalityFileTests
{
    // A square around Culiacán, clockwise (as a shapefile keeps the exterior ring), and the same square counterclockwise.
    private const string Clockwise = "[[[-107.5,24.7],[-107.5,24.9],[-107.3,24.9],[-107.3,24.7],[-107.5,24.7]]]";
    private const string Counterclockwise = "[[[-107.5,24.7],[-107.3,24.7],[-107.3,24.9],[-107.5,24.9],[-107.5,24.7]]]";

    [Fact]
    public async Task Each_line_gives_the_municipality_with_the_abbreviation_and_the_zone_of_its_state_and_its_exterior_ring_counterclockwise()
    {
        var rows = await ReadAsync(
            Feature("25006", "Culiacán", "Polygon", Clockwise),
            Feature("05025", "Piedras Negras", "Polygon", "[[[-100.6,28.6],[-100.4,28.6],[-100.4,28.8],[-100.6,28.8],[-100.6,28.6]]]"));

        rows.Select(static row => $"{row.Code} {row.StateCode} {row.Name}, {row.StateAbbrev} {row.TimeZone}").ShouldBe([
            "25006 25 Culiacán, Sin. America/Mazatlan",
            "05025 05 Piedras Negras, Coah. America/Matamoros",
        ]);
        rows.ShouldAllBe(static row => ((Polygon)Boundary(row)).Shell.IsCCW, "geography reads the inside to the left: a clockwise ring would be the rest of the planet");
        Boundary(rows[0]).EnvelopeInternal.ShouldBe(new Envelope(-107.5, -107.3, 24.7, 24.9));
    }

    [Fact]
    public async Task A_multipolygon_keeps_its_parts_with_each_hole_clockwise()
    {
        // A municipality with an island and a hole (another municipality inside it), every ring in the opposite direction of the one it should have.
        var rows = await ReadAsync(Feature(
            "25006",
            "Culiacán",
            "MultiPolygon",
            "[[[[-107.5,24.7],[-107.5,24.9],[-107.3,24.9],[-107.3,24.7],[-107.5,24.7]],[[-107.45,24.75],[-107.35,24.75],[-107.35,24.85],[-107.45,24.85],[-107.45,24.75]]],"
            + "[[[-108.0,24.5],[-108.0,24.6],[-107.9,24.6],[-107.9,24.5],[-108.0,24.5]]]]"));

        var boundary = Boundary(rows.ShouldHaveSingleItem()).ShouldBeOfType<MultiPolygon>();
        boundary.NumGeometries.ShouldBe(2);
        boundary.IsValid.ShouldBeTrue();
        var withHole = (Polygon)boundary.GetGeometryN(0);
        withHole.Shell.IsCCW.ShouldBeTrue();
        withHole.Holes.ShouldHaveSingleItem().IsCCW.ShouldBeFalse();
        ((Polygon)boundary.GetGeometryN(1)).Shell.IsCCW.ShouldBeTrue();
    }

    [Fact]
    public async Task A_boundary_that_crosses_itself_is_repaired()
    {
        // A bow tie: the ring crosses itself in the middle.
        var rows = await ReadAsync(Feature("25006", "Culiacán", "Polygon", "[[[-107.5,24.7],[-107.3,24.9],[-107.3,24.7],[-107.5,24.9],[-107.5,24.7]]]"));

        var boundary = Boundary(rows.ShouldHaveSingleItem());
        boundary.IsValid.ShouldBeTrue();
        boundary.Area.ShouldBeGreaterThan(0);
        boundary.ShouldBeOfType<MultiPolygon>().Geometries.Cast<Polygon>().ShouldAllBe(static part => part.Shell.IsCCW);
    }

    [Fact]
    public async Task The_record_separator_of_RFC_8142_a_carriage_return_a_blank_line_and_a_last_line_without_newline_are_read()
    {
        var text = "\u001e" + Feature("25006", "  Culiacán ", "Polygon", Counterclockwise) + "\r\n \t\r\n\n"
            + Feature("25012", "Mazatla\u0301n", "Polygon", "[[[-106.5,23.1],[-106.3,23.1],[-106.3,23.3],[-106.5,23.3],[-106.5,23.1]]]");

        var rows = await ReadTextAsync(text);

        rows.Select(static row => row.Code).ShouldBe(["25006", "25012"]);
        rows[0].Name.ShouldBe("Culiacán", "the name is trimmed");
        rows[1].Name.ShouldBe("Mazatlán", "the name goes in its composed form (NFC)");
        rows[1].Name.Length.ShouldBe(8);
    }

    [Fact]
    public async Task A_line_longer_than_the_buffer_of_the_reader_is_read_whole()
    {
        // A boundary with 20,000 positions (about 600 KB) crosses many reads of 64 KiB.
        const int Positions = 20_000;
        var positions = Enumerable.Range(0, Positions)
            .Select(static i => 2 * Math.PI * i / Positions)
            .Select(static angle => string.Create(CultureInfo.InvariantCulture, $"[{-107.4 + (0.1 * Math.Cos(angle)):R},{24.8 + (0.1 * Math.Sin(angle)):R}]"))
            .ToList();
        var ring = $"[[{string.Join(',', positions)},{positions[0]}]]";
        var rows = await ReadAsync(Feature("25006", "Culiacán", "Polygon", ring), Feature("25012", "Mazatlán", "Polygon", Counterclockwise));

        rows.Select(static row => row.Code).ShouldBe(["25006", "25012"]);
        ((Polygon)Boundary(rows[0])).Shell.NumPoints.ShouldBe(Positions + 1);
    }

    [Theory]
    [InlineData("{\"type\":\"Feature\",", "it is not one JSON text in UTF-8")]
    [InlineData("[1,2]", "it is not a GeoJSON Feature")]
    [InlineData("{\"type\":\"FeatureCollection\",\"features\":[]}", "it is not a GeoJSON Feature")]
    [InlineData("{\"type\":\"Feature\",\"geometry\":null}", "the Feature has no properties")]
    public async Task A_line_that_is_not_a_feature_rejects_the_file_naming_the_line(string line, string reason)
    {
        var rejected = await RejectedAsync(Feature("25006", "Culiacán", "Polygon", Counterclockwise) + "\n" + line);

        rejected.ShouldBe($"Line 2 of the municipalities: {reason}.");
    }

    [Theory]
    [InlineData("25006", "Pe~a Colorada")]
    [InlineData("2500~", "Culiacán")]
    public async Task A_text_that_is_not_UTF_8_rejects_the_file_naming_the_line(string code, string name)
    {
        // A .dbf in Latin-1 converted without its encoding: the "ñ" stays as the lone byte 0xF1, which System.Text.Json reads only with the text.
        var bytes = Encoding.UTF8.GetBytes(Feature(code, name, "Polygon", Counterclockwise) + "\n");
        bytes[Array.IndexOf(bytes, (byte)'~')] = 0xF1;

        var rejected = await Should.ThrowAsync<InvalidDataException>(() => ReadBytesAsync(bytes));

        rejected.Message.ShouldBe("Line 1 of the municipalities: it is not one JSON text in UTF-8.");
    }

    [Fact]
    public async Task A_lone_surrogate_in_a_name_rejects_the_file_naming_the_line() =>
        (await RejectedAsync(Feature("25006", "Culiac\\uD800n", "Polygon", Counterclockwise)))
            .ShouldBe("Line 1 of the municipalities: it is not one JSON text in UTF-8.");

    [Theory]
    [InlineData("2506")]
    [InlineData("250061")]
    [InlineData("33001")]
    [InlineData("00001")]
    [InlineData("25O06")]
    [InlineData("\uFF12\uFF15\uFF10\uFF10\uFF16")] // in full-width digits
    public async Task A_code_that_is_not_the_one_of_a_municipality_rejects_the_file_without_repeating_it(string code)
    {
        var rejected = await RejectedAsync(Feature(code, "Culiacán", "Polygon", Counterclockwise));

        rejected.ShouldStartWith("Line 1 of the municipalities: CVEGEO is not the code of a municipality");
        rejected.ShouldNotContain(code);
    }

    [Fact]
    public async Task A_code_that_is_a_number_and_not_a_text_rejects_the_file() =>
        (await RejectedAsync($"{{\"type\":\"Feature\",\"properties\":{{\"CVEGEO\":25006,\"NOMGEO\":\"Culiacán\"}},\"geometry\":{{\"type\":\"Polygon\",\"coordinates\":{Counterclockwise}}}}}"))
            .ShouldStartWith("Line 1 of the municipalities: CVEGEO is not the code of a municipality");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Culia\\u0007cán")]
    public async Task A_name_that_is_not_one_rejects_the_file(string name) =>
        (await RejectedAsync(Feature("25006", name, "Polygon", Counterclockwise)))
            .ShouldBe("Line 1 of the municipalities: NOMGEO is not the name of a municipality: from 1 to 150 characters, without control characters.");

    [Fact]
    public async Task A_name_longer_than_the_column_rejects_the_file() =>
        (await RejectedAsync(Feature("25006", new string('a', 151), "Polygon", Counterclockwise)))
            .ShouldStartWith("Line 1 of the municipalities: NOMGEO is not the name of a municipality");

    [Fact]
    public async Task A_repeated_code_rejects_the_file()
    {
        var rejected = await RejectedAsync(
            Feature("25006", "Culiacán", "Polygon", Counterclockwise),
            Feature("25012", "Mazatlán", "Polygon", Counterclockwise),
            Feature("25006", "Culiacán", "Polygon", Counterclockwise));

        rejected.ShouldBe("Line 3 of the municipalities: the municipality 25006 is repeated.");
    }

    [Theory]
    [InlineData("Point", "[-107.4,24.8]", "the geometry is not a Polygon or a MultiPolygon")]
    [InlineData("LineString", "[[-107.5,24.7],[-107.3,24.9]]", "the geometry is not a Polygon or a MultiPolygon")]
    [InlineData("MultiPolygon", "[]", "the geometry is not a Polygon or a MultiPolygon")]
    [InlineData("Polygon", "[]", "a polygon of the geometry has no rings")]
    [InlineData("Polygon", "[[[-107.5,24.7],[-107.3,24.7],[-107.5,24.7]]]", "a ring of the geometry has fewer than 4 positions")]
    [InlineData("Polygon", "[[[-107.5,24.7],[-107.3,24.7],[-107.3,24.9],[-107.5,24.9]]]", "a ring of the geometry does not close: its last position is not its first")]
    [InlineData("Polygon", "[[[-107.5,24.7],[-107.3,24.7],[\"-107.3\",24.9],[-107.5,24.7]]]", "a position of the geometry is not a longitude and a latitude of Mexico in degrees (EPSG:4326)")]
    [InlineData("Polygon", "[[[24.7,-107.5],[24.7,-107.3],[24.9,-107.3],[24.7,-107.5]]]", "a position of the geometry is not a longitude and a latitude of Mexico in degrees (EPSG:4326)")]
    [InlineData("Polygon", "[[[2400000,1000000],[2500000,1000000],[2500000,1100000],[2400000,1000000]]]", "a position of the geometry is not a longitude and a latitude of Mexico in degrees (EPSG:4326)")]
    [InlineData("Polygon", "[[[-107.5,24.7],[-107.3,24.7],[-107.1,24.7],[-107.5,24.7]]]", "the geometry encloses no area, not even once repaired")]
    public async Task A_geometry_that_is_not_the_boundary_of_a_municipality_of_Mexico_rejects_the_file(string type, string coordinates, string reason) =>
        (await RejectedAsync(Feature("25006", "Culiacán", type, coordinates))).ShouldBe($"Line 1 of the municipalities: {reason}.");

    [Fact]
    public async Task An_altitude_after_the_latitude_is_ignored()
    {
        var rows = await ReadAsync(Feature("25006", "Culiacán", "Polygon", "[[[-107.5,24.7,40],[-107.3,24.7,41.5],[-107.3,24.9,38],[-107.5,24.9,40],[-107.5,24.7,40]]]"));

        var boundary = (Polygon)Boundary(rows.ShouldHaveSingleItem());
        boundary.Coordinates.ShouldAllBe(static position => double.IsNaN(position.Z));
        boundary.Shell.IsCCW.ShouldBeTrue();
    }

    [Fact]
    public async Task A_feature_without_geometry_rejects_the_file() =>
        (await RejectedAsync("{\"type\":\"Feature\",\"properties\":{\"CVEGEO\":\"25006\",\"NOMGEO\":\"Culiacán\"},\"geometry\":null}"))
            .ShouldBe("Line 1 of the municipalities: the Feature has no geometry with coordinates.");

    [Fact]
    public async Task A_line_heavier_than_the_limit_rejects_the_file_even_without_its_newline()
    {
        var line = Feature("25006", "Culiacán", "Polygon", Counterclockwise);

        (await RejectedAsync(1024, line + "\n" + line.Replace("25006", "25012", StringComparison.Ordinal) + new string(' ', 1024) + "\n"))
            .ShouldBe("Line 2 of the municipalities weighs more than 1024 bytes.");
        (await RejectedAsync(1024, line + "\n" + new string(' ', 2048)))
            .ShouldBe("Line 2 of the municipalities weighs more than 1024 bytes.");
    }

    private static string Feature(string code, string name, string type, string coordinates) =>
        $"{{\"type\":\"Feature\",\"properties\":{{\"CVEGEO\":\"{code}\",\"CVE_ENT\":\"{code[..Math.Min(2, code.Length)]}\",\"NOMGEO\":\"{name}\"}},"
        + $"\"geometry\":{{\"type\":\"{type}\",\"coordinates\":{coordinates}}}}}";

    private static Geometry Boundary(MunicipalityRow row) => new WKBReader().Read(row.Boundary);

    private static Task<List<MunicipalityRow>> ReadAsync(params string[] lines) => ReadTextAsync(string.Join('\n', lines) + "\n");

    private static Task<List<MunicipalityRow>> ReadTextAsync(string text, int maxLineBytes = MunicipalityFile.MaxLineBytes) =>
        ReadBytesAsync(Encoding.UTF8.GetBytes(text), maxLineBytes);

    private static async Task<List<MunicipalityRow>> ReadBytesAsync(byte[] bytes, int maxLineBytes = MunicipalityFile.MaxLineBytes)
    {
        using var utf8 = new MemoryStream(bytes);
        var rows = new List<MunicipalityRow>();
        await foreach (var row in MunicipalityFile.ReadAsync(utf8, maxLineBytes, TestContext.Current.CancellationToken))
        {
            rows.Add(row);
        }

        return rows;
    }

    private static Task<string> RejectedAsync(params string[] lines) => RejectedAsync(MunicipalityFile.MaxLineBytes, string.Join('\n', lines) + "\n");

    private static async Task<string> RejectedAsync(int maxLineBytes, string text) =>
        (await Should.ThrowAsync<InvalidDataException>(() => ReadTextAsync(text, maxLineBytes))).Message;
}
