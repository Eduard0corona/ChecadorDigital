using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.IO;

namespace Jornada.Modules.Platform.Geography;

/// <summary>A municipality of the file, as it goes into <c>plat.Municipality</c>.</summary>
/// <param name="Code">Its INEGI code (<c>CVEGEO</c>): five digits, the first two of its state.</param>
/// <param name="StateCode">The code of its state.</param>
/// <param name="Name">Its name (<c>NOMGEO</c>).</param>
/// <param name="StateAbbrev">The abbreviation of its state (<see cref="MexicanStates"/>).</param>
/// <param name="TimeZone">Its zone (<see cref="MexicoTimeZones.Suggest(string?, string?)"/>).</param>
/// <param name="Boundary">Its boundary in WKB (longitude, latitude; EPSG:4326): valid, each exterior ring counterclockwise and each hole clockwise.</param>
internal sealed record MunicipalityRow(string Code, string StateCode, string Name, string StateAbbrev, string TimeZone, byte[] Boundary);

/// <summary>
/// Reads the boundaries of the municipalities of the Marco Geoestadístico of INEGI (05 §7.2, BLK-F1-010 part 10c-3) from GeoJSON Text Sequences
/// (RFC 8142; also newline-delimited GeoJSON): one <c>Feature</c> per line, with the properties <c>CVEGEO</c> and <c>NOMGEO</c> of INEGI and a
/// <c>Polygon</c> or <c>MultiPolygon</c> in longitude and latitude (EPSG:4326). A line may start with the record separator of RFC 8142 and end in CRLF;
/// a blank line is skipped.
/// <para>
/// Each boundary leaves valid and oriented as SQL Server reads the inside of a <c>geography</c>: a ring in the other direction would be the complement of
/// the municipality, and it would hold almost the whole planet. An invalid boundary (a ring that crosses itself, parts that overlap) is repaired with
/// <see cref="GeometryFixer"/>. Anything else that is not what the file should be is an <see cref="InvalidDataException"/> that names the line and never
/// repeats a value of the file.
/// </para>
/// </summary>
internal static class MunicipalityFile
{
    /// <summary>The most a line may weigh (a municipality of the coast with its islands, at the full resolution of INEGI, weighs a few megabytes).</summary>
    public const int MaxLineBytes = 64 * 1024 * 1024;

    // Mexico, with a margin: from Isla Guadalupe (-118.3) to Cozumel (-86.7), and from Suchiate (14.5) to the border of Baja California (32.7). A file in
    // the projection of INEGI (Lambert, in meters) and not in degrees has every position out of it.
    private const double MinLongitude = -119.0;
    private const double MaxLongitude = -86.0;
    private const double MinLatitude = 14.0;
    private const double MaxLatitude = 33.0;

    private const int MaxNameLength = 150;

    private const byte RecordSeparator = 0x1E;

    private static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(PlatformDbContext.Wgs84);

    private static readonly JsonDocumentOptions Json = new() { MaxDepth = 16 };

    /// <summary>The municipalities of the file, in its order.</summary>
    /// <param name="utf8">The text of the file in UTF-8 (already decompressed); it stays open.</param>
    /// <param name="maxLineBytes">The most a line may weigh (<see cref="MaxLineBytes"/>; the tests lower it).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="InvalidDataException">A line is not a municipality, a code is repeated, or a line weighs more than <paramref name="maxLineBytes"/>.</exception>
    public static async IAsyncEnumerable<MunicipalityRow> ReadAsync(Stream utf8, int maxLineBytes, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        var reader = PipeReader.Create(utf8, new StreamPipeReaderOptions(bufferSize: 64 * 1024, leaveOpen: true));
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var line = 0;
        try
        {
            while (true)
            {
                var result = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                var buffer = result.Buffer;
                var rows = new List<MunicipalityRow>();
                while (buffer.PositionOf((byte)'\n') is { } end)
                {
                    var text = buffer.Slice(0, end);
                    line++;
                    if (text.Length > maxLineBytes)
                    {
                        throw TooLong(line, maxLineBytes);
                    }

                    if (Read(text, line, codes) is { } row)
                    {
                        rows.Add(row);
                    }

                    buffer = buffer.Slice(buffer.GetPosition(1, end));
                }

                if (buffer.Length > maxLineBytes)
                {
                    throw TooLong(line + 1, maxLineBytes);
                }

                if (result.IsCompleted && buffer.Length > 0 && Read(buffer, ++line, codes) is { } last)
                {
                    rows.Add(last);
                }

                reader.AdvanceTo(result.IsCompleted ? buffer.End : buffer.Start, buffer.End);
                foreach (var row in rows)
                {
                    yield return row;
                }

                if (result.IsCompleted)
                {
                    yield break;
                }
            }
        }
        finally
        {
            await reader.CompleteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The municipality of one line, or null for a blank one.</summary>
    private static MunicipalityRow? Read(ReadOnlySequence<byte> text, int line, HashSet<string> codes)
    {
        if (text.Length > 0 && text.FirstSpan[0] == RecordSeparator)
        {
            text = text.Slice(1);
        }

        if (text.Length > 0 && text.Slice(text.Length - 1).FirstSpan[0] == (byte)'\r')
        {
            text = text.Slice(0, text.Length - 1);
        }

        if (IsBlank(text))
        {
            return null;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, Json);
        }
        catch (JsonException)
        {
            // The message of System.Text.Json quotes the text; this one does not.
            throw Invalid(line, "it is not one JSON text in UTF-8");
        }

        using (document)
        {
            var feature = document.RootElement;
            if (feature.ValueKind != JsonValueKind.Object || !feature.TryGetProperty("type", out var type) || !type.ValueEquals("Feature"))
            {
                throw Invalid(line, "it is not a GeoJSON Feature");
            }

            if (!feature.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object)
            {
                throw Invalid(line, "the Feature has no properties");
            }

            var code = Code(properties, line);
            var stateCode = code[..2];
            if (!codes.Add(code))
            {
                throw Invalid(line, $"the municipality {code} is repeated");
            }

            return new MunicipalityRow(
                code,
                stateCode,
                Name(properties, line),
                MexicanStates.Abbreviation(stateCode)!,
                MexicoTimeZones.Suggest(stateCode, code)!,
                new WKBWriter(ByteOrder.LittleEndian, handleSRID: false, emitZ: false, emitM: false).Write(Boundary(feature, line)));
        }
    }

    private static bool IsBlank(ReadOnlySequence<byte> text)
    {
        foreach (var segment in text)
        {
            foreach (var value in segment.Span)
            {
                if (value is not ((byte)' ' or (byte)'\t'))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// The text of a string of the line. <see cref="JsonDocument"/> checks neither the bytes of a string (UTF-8) nor its escapes (a lone <c>\uD800</c>) until
    /// the text is read, and then throws <see cref="InvalidOperationException"/>: here it is the same rejection as a line that is not JSON in UTF-8, with the
    /// alert, instead of a failure of the job (a <c>.dbf</c> in Latin-1 converted without its encoding leaves an "ñ" as the lone byte <c>0xF1</c>).
    /// </summary>
    private static string? Text(JsonElement value, int line)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            // The message of System.Text.Json does not quote the text, but this one names only the line, as the others.
            throw Invalid(line, "it is not one JSON text in UTF-8");
        }
    }

    /// <summary>CVEGEO: five digits, the first two of a state from 01 to 32.</summary>
    private static string Code(JsonElement properties, int line)
    {
        var code = properties.TryGetProperty("CVEGEO", out var value) && value.ValueKind == JsonValueKind.String ? Text(value, line) : null;
        return code is { Length: 5 } && code.All(char.IsAsciiDigit) && MexicanStates.Abbreviation(code[..2]) is not null
            ? code
            : throw Invalid(line, "CVEGEO is not the code of a municipality: five digits, the first two of a state from 01 to 32");
    }

    /// <summary>NOMGEO: a name of up to 150 characters, without control characters, in its composed form.</summary>
    private static string Name(JsonElement properties, int line)
    {
        var name = properties.TryGetProperty("NOMGEO", out var value) && value.ValueKind == JsonValueKind.String ? Text(value, line)?.Trim() : null;
        return name is { Length: > 0 and <= MaxNameLength } && !name.Any(char.IsControl)
            ? name.Normalize(NormalizationForm.FormC)
            : throw Invalid(line, $"NOMGEO is not the name of a municipality: from 1 to {MaxNameLength} characters, without control characters");
    }

    /// <summary>The geometry: a Polygon or a MultiPolygon of Mexico, valid and oriented.</summary>
    private static Geometry Boundary(JsonElement feature, int line)
    {
        if (!feature.TryGetProperty("geometry", out var geometry) || geometry.ValueKind != JsonValueKind.Object
            || !geometry.TryGetProperty("type", out var type) || !geometry.TryGetProperty("coordinates", out var coordinates)
            || coordinates.ValueKind != JsonValueKind.Array)
        {
            throw Invalid(line, "the Feature has no geometry with coordinates");
        }

        Polygon[] polygons;
        if (type.ValueEquals("Polygon"))
        {
            polygons = [Polygon(coordinates, line)];
        }
        else if (type.ValueEquals("MultiPolygon") && coordinates.GetArrayLength() > 0)
        {
            polygons = [.. coordinates.EnumerateArray().Select(polygon => Polygon(polygon, line))];
        }
        else
        {
            throw Invalid(line, "the geometry is not a Polygon or a MultiPolygon");
        }

        Geometry boundary = polygons.Length == 1 ? polygons[0] : Factory.CreateMultiPolygon(polygons);
        if (!boundary.IsValid)
        {
            boundary = GeometryFixer.Fix(boundary);
        }

        return boundary switch
        {
            Polygon { IsEmpty: false } polygon => Oriented(polygon),
            MultiPolygon { IsEmpty: false } multiple => Factory.CreateMultiPolygon([.. multiple.Geometries.Cast<Polygon>().Select(Oriented)]),
            _ => throw Invalid(line, "the geometry encloses no area, not even once repaired"),
        };
    }

    /// <summary>A polygon: its exterior ring and its holes, each with 4 or more positions and closed.</summary>
    private static Polygon Polygon(JsonElement rings, int line)
    {
        if (rings.ValueKind != JsonValueKind.Array || rings.GetArrayLength() == 0)
        {
            throw Invalid(line, "a polygon of the geometry has no rings");
        }

        var all = rings.EnumerateArray().Select(ring => Ring(ring, line)).ToArray();
        return Factory.CreatePolygon(all[0], all[1..]);
    }

    private static LinearRing Ring(JsonElement positions, int line)
    {
        if (positions.ValueKind != JsonValueKind.Array || positions.GetArrayLength() < 4)
        {
            throw Invalid(line, "a ring of the geometry has fewer than 4 positions");
        }

        var coordinates = new Coordinate[positions.GetArrayLength()];
        var index = 0;
        foreach (var position in positions.EnumerateArray())
        {
            coordinates[index++] = Position(position, line);
        }

        return coordinates[0].Equals2D(coordinates[^1])
            ? Factory.CreateLinearRing(coordinates)
            : throw Invalid(line, "a ring of the geometry does not close: its last position is not its first");
    }

    /// <summary>A position: a longitude and a latitude of Mexico in degrees (an altitude, if any, is ignored).</summary>
    private static Coordinate Position(JsonElement position, int line)
    {
        if (position.ValueKind == JsonValueKind.Array && position.GetArrayLength() >= 2
            && position[0].ValueKind == JsonValueKind.Number && position[0].TryGetDouble(out var longitude)
            && position[1].ValueKind == JsonValueKind.Number && position[1].TryGetDouble(out var latitude)
            && longitude is >= MinLongitude and <= MaxLongitude && latitude is >= MinLatitude and <= MaxLatitude)
        {
            return new Coordinate(longitude, latitude);
        }

        throw Invalid(line, "a position of the geometry is not a longitude and a latitude of Mexico in degrees (EPSG:4326)");
    }

    /// <summary>The exterior ring counterclockwise and each hole clockwise, as <c>geography</c> and RFC 7946 read the inside.</summary>
    private static Polygon Oriented(Polygon polygon)
    {
        var shell = polygon.Shell.IsCCW ? polygon.Shell : (LinearRing)polygon.Shell.Reverse();
        var holes = polygon.Holes.Select(static hole => hole.IsCCW ? (LinearRing)hole.Reverse() : hole).ToArray();
        return Factory.CreatePolygon(shell, holes);
    }

    private static InvalidDataException Invalid(int line, string reason) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Line {line} of the municipalities: {reason}."));

    private static InvalidDataException TooLong(int line, int maxLineBytes) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Line {line} of the municipalities weighs more than {maxLineBytes} bytes."));
}
