using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Geofences;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using NetTopologySuite.Geometries;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Organization.Geofences;

/// <summary>
/// A shape as the administrator drew it, checked (<see cref="GeofenceShapes"/>): the shape of the geometry and the degrees as they were written, so the
/// GeoJSON keeps them exactly. The ring of a polygon is open (the first vertex not repeated) and counter-clockwise.
/// </summary>
/// <param name="Shape">The shape for the arithmetic of the ellipsoid.</param>
/// <param name="Center">The center of a circle; null for a polygon.</param>
/// <param name="RadiusM">The radius of a circle; null for a polygon.</param>
/// <param name="Ring">The vertices of a polygon, counter-clockwise; null for a circle.</param>
internal sealed record DrawnShape(GeofenceShape Shape, ShapePoint? Center, int? RadiusM, IReadOnlyList<ShapePoint>? Ring);

/// <summary>
/// The shape of a geofence and its answers (RF-ADM-004, RF-VER-002): the draft read field by field, the row of a version, its GeoJSON and its view. No
/// message repeats a degree (PRV-015: the coordinates of a work site are not personal, but a message has no reason to carry them).
/// </summary>
internal static class GeofenceRules
{
    /// <summary>
    /// The name is already taken by another active geofence of the work site (409). <c>SUPUESTO</c> (BLK-F1-010 part 10b-1): 07 has no code for it; like
    /// <c>DuplicateWorkSiteCode</c>, it keeps the list of zones of a work site readable.
    /// </summary>
    public const string DuplicateGeofenceName = "DuplicateGeofenceName";

    public const string Circle = nameof(Circle);

    public const string Polygon = nameof(Polygon);

    private const string PointType = "Point";

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    private static readonly GeometryFactory Wgs84 = new(new PrecisionModel(PrecisionModels.Floating), OrganizationDbContext.Wgs84Srid);

    /// <summary>The problems of a draft, field by field, the shape included; empty when it is valid.</summary>
    public static List<Error> Errors(GeofenceDraft? draft)
    {
        List<Error> errors = [];
        _ = Draw(draft, errors);
        return errors;
    }

    /// <summary>The shape of a draft, or null with its problems added to <paramref name="errors"/> (the name is checked too).</summary>
    public static DrawnShape? Draw(GeofenceDraft? draft, List<Error> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (draft is null)
        {
            errors.Add(EmployerRules.Invalid("body", "Falta la geocerca."));
            return null;
        }

        EmployerRules.Text(errors, "name", draft.Name, OrganizationDbContext.GeofenceNameMaxLength, "El nombre", required: true);
        switch (draft.Shape)
        {
            case Circle:
                return DrawCircle(draft, errors);
            case Polygon:
                return DrawPolygon(draft, errors);
            default:
                errors.Add(EmployerRules.Invalid("shape", "La forma es Circle (círculo con centro y radio) o Polygon (polígono GeoJSON)."));
                return null;
        }
    }

    /// <summary>The row of a new version of <paramref name="geofenceId"/> with the shape, starting at <paramref name="validFromUtc"/>.</summary>
    public static GeofenceVersion Version(Guid id, Guid geofenceId, DrawnShape drawn, DateTime validFromUtc, UserId author)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        return new GeofenceVersion
        {
            Id = id,
            GeofenceId = geofenceId,
            Shape = drawn.Center is null ? Polygon : Circle,
            CenterLatitude = drawn.Center?.Latitude,
            CenterLongitude = drawn.Center?.Longitude,
            RadiusM = drawn.RadiusM,
            Area = Area(drawn),
            GeoJson = Feature(drawn),
            ValidFromUtc = validFromUtc,
            CreatedAtUtc = validFromUtc,
            CreatedByUserId = author,
        };
    }

    /// <summary>Whether a version already has exactly this shape (a <c>PUT</c> that repeats it writes no version).</summary>
    public static bool SameShape(GeofenceVersion version, DrawnShape drawn)
    {
        ArgumentNullException.ThrowIfNull(version);
        return string.Equals(version.GeoJson, Feature(drawn), StringComparison.Ordinal);
    }

    /// <summary>The moment of a change, to the millisecond of the store (<c>datetime2(3)</c>), so the version answers what it saved.</summary>
    public static DateTime Moment(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
    }

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "La geocerca no existe.");

    public static Error Duplicate() =>
        Error.Conflict(DuplicateGeofenceName, "Otra geocerca activa del centro de trabajo ya tiene ese nombre: usa otro o desactívala antes.");

    public static Error Inactive() =>
        Error.Conflict(StructureVocabulary.ReferenceInactive, "La geocerca está inactiva: no se le agregan versiones. Crea una nueva.");

    public static GeofenceView View(Geofence geofence, GeofenceVersion? current) => new(
        geofence.Id, geofence.WorkSiteId, geofence.Name, geofence.Status, current is null ? null : View(current), EntityTags.Format(geofence.RowVersion));

    public static GeofenceVersionView View(GeofenceVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.Shape == Circle
            ? new(version.Id, Circle, Point(version.CenterLatitude!.Value, version.CenterLongitude!.Value), version.RadiusM, null, Text(version.ValidFromUtc), Text(version.ValidToUtc))
            : new(version.Id, Polygon, null, null, new GeoJsonPolygon(Polygon, [RingOf(version.GeoJson)]), Text(version.ValidFromUtc), Text(version.ValidToUtc));
    }

    /// <summary>A version as the punch context of the app reads it (<see cref="GeofenceInForce"/>): the degrees as GeoJSON writes them, its period as instants.</summary>
    public static GeofenceInForce InForce(string name, GeofenceVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var from = Instant.FromDateTimeUtc(DateTime.SpecifyKind(version.ValidFromUtc, DateTimeKind.Utc));
        Instant? to = version.ValidToUtc is { } end ? Instant.FromDateTimeUtc(DateTime.SpecifyKind(end, DateTimeKind.Utc)) : null;
        return version.Shape == Circle
            ? new(version.GeofenceId, version.Id, name, Circle, Point(version.CenterLatitude!.Value, version.CenterLongitude!.Value).Coordinates, version.RadiusM, null, from, to)
            : new(version.GeofenceId, version.Id, name, Polygon, null, null, RingOf(version.GeoJson), from, to);
    }

    /// <summary>An instant of the store (UTC) in RFC 3339 with milliseconds.</summary>
    public static string Text(DateTime utc) => Rfc3339.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    /// <summary>An instant of the store (UTC) in RFC 3339 with milliseconds; null for null.</summary>
    public static string? Text(DateTime? utc) => utc is { } value ? Text(value) : null;

    /// <summary>
    /// A version as the audit log keeps it (SEC-045: "valor anterior y nuevo"; 08 F17): its id, shape, degrees and period. The degrees go as text, as
    /// every decimal of <c>jornada-audit/v1</c>; a vertex is <c>[latitude, longitude]</c>.
    /// </summary>
    public static JsonObject AuditVersion(GeofenceVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var node = new JsonObject
        {
            ["id"] = AuditValues.Node(version.Id),
            ["shape"] = version.Shape,
        };
        if (version.Shape == Circle)
        {
            node["center"] = new JsonArray(AuditValues.Node(Normalized(version.CenterLatitude!.Value)), AuditValues.Node(Normalized(version.CenterLongitude!.Value)));
            node["radiusM"] = version.RadiusM;
        }
        else
        {
            var ring = RingOf(version.GeoJson);
            node["vertices"] = new JsonArray([.. ring.Take(ring.Count - 1).Select(static position => (JsonNode?)new JsonArray(AuditValues.Node(position[1]), AuditValues.Node(position[0])))]);
        }

        node["validFrom"] = AuditValues.Node(version.ValidFromUtc);
        node["validTo"] = AuditValues.Node(version.ValidToUtc);
        return node;
    }

    /// <summary>The field <c>version</c> of an entry: the version before and after the change (null for none).</summary>
    public static AuditChange AuditChangeOf(JsonObject? before, JsonObject? after) => AuditChange.Plain("version", before, after);

    /// <summary>
    /// The shape of a stored version for the evaluation (RN-142): a circle from its center and radius, a polygon from the ring of its GeoJSON. A version
    /// was checked when it was written, so it rebuilds; one that does not is a fault of the store, never a verdict.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stored version is not a valid shape (the message never repeats a degree).</exception>
    public static GeofenceShape ShapeOf(string shape, decimal? centerLatitude, decimal? centerLongitude, int? radiusM, string geoJson)
    {
        var rebuilt = shape switch
        {
            Circle when centerLatitude is { } latitude && centerLongitude is { } longitude && radiusM is { } radius =>
                (GeofenceShape?)GeofenceShapes.Circle(new ShapePoint(latitude, longitude), radius, out _),
            Polygon => GeofenceShapes.Polygon([.. RingOf(geoJson).SkipLast(1).Select(static position => new ShapePoint(position[1], position[0]))], out _),
            _ => null,
        };
        return rebuilt ?? throw new InvalidOperationException("A stored version of a geofence is not a valid shape.");
    }

    /// <summary>
    /// The problems of a simulation (07 <c>POST /geofences/evaluate</c>), field by field; empty when it can be evaluated. No message repeats a value.
    /// </summary>
    public static List<Error> SimulationErrors(GeofenceSimulation? simulation)
    {
        List<Error> errors = [];
        if (simulation is null)
        {
            errors.Add(EmployerRules.Invalid("body", "Falta el punto a simular."));
            return errors;
        }

        if (simulation.WorkSiteId is null || simulation.WorkSiteId == Guid.Empty)
        {
            errors.Add(EmployerRules.Invalid("workSiteId", "Falta el centro de trabajo."));
        }

        if (simulation.Lat is not (>= -90 and <= 90))
        {
            errors.Add(EmployerRules.Invalid("lat", "La latitud es un número de -90 a 90 grados."));
        }

        if (simulation.Lon is not (>= -180 and <= 180))
        {
            errors.Add(EmployerRules.Invalid("lon", "La longitud es un número de -180 a 180 grados."));
        }

        if (simulation.AccuracyM is not (>= 0 and <= GeofenceReading.MaxAccuracyM))
        {
            errors.Add(EmployerRules.Invalid("accuracyM", "La precisión es un número entero de 0 a 100,000 metros."));
        }

        if (simulation.At is { } at && ParseInstant(at) is null)
        {
            errors.Add(EmployerRules.Invalid("at", "La hora es un instante en UTC con milisegundos, de los años 2 a 9998, como 2027-01-15T15:01:55.000Z."));
        }

        return errors;
    }

    /// <summary>
    /// An instant of 07 (<c>Instant</c>: RFC 3339 in UTC with milliseconds) of the years 2 to 9998, or null when the text is not one. The years at the
    /// edges are refused like <c>fixAt</c> (<c>LocationReading</c>): the store reads the instant as a <see cref="DateTime"/> with a slack of a
    /// millisecond on each side, and the date of its day as a <see cref="DateOnly"/>, which a year 0 or a last millisecond of 9999 cannot hold.
    /// </summary>
    public static Instant? ParseInstant(string text) =>
        Rfc3339.Parse(text) is { Success: true } parsed && parsed.Value.InUtc().Year is >= 2 and <= 9998 ? parsed.Value : null;

    /// <summary>An instant as 07 writes it (<c>Instant</c>).</summary>
    public static string Text(Instant instant) => Rfc3339.Format(instant);

    private static DrawnShape? DrawCircle(GeofenceDraft draft, List<Error> errors)
    {
        if (draft.Polygon is not null)
        {
            errors.Add(EmployerRules.Invalid("polygon", "Un círculo no lleva polígono."));
        }

        ShapePoint? center = null;
        if (draft.Center is not { } point)
        {
            errors.Add(EmployerRules.Invalid("center", "Falta el centro del círculo: un Point de GeoJSON con [longitud, latitud]."));
        }
        else if (point.Type != PointType || point.Coordinates is not { Count: 2 } position)
        {
            errors.Add(EmployerRules.Invalid("center", "El centro es un Point de GeoJSON con dos números: [longitud, latitud]."));
        }
        else
        {
            center = new ShapePoint(position[1], position[0]);
        }

        if (draft.RadiusM is not { } radius)
        {
            errors.Add(EmployerRules.Invalid("radiusM", "Falta el radio del círculo, en metros."));
            return null;
        }

        if (center is not { } given)
        {
            return null;
        }

        var circle = GeofenceShapes.Circle(given, radius, out var problems);
        errors.AddRange(problems.Select(static problem => EmployerRules.Invalid(problem.Field, problem.Message)));
        return circle is null || errors.Count > 0 ? null : new DrawnShape(circle, given, radius, null);
    }

    private static DrawnShape? DrawPolygon(GeofenceDraft draft, List<Error> errors)
    {
        if (draft.Center is not null)
        {
            errors.Add(EmployerRules.Invalid("center", "Un polígono no lleva centro."));
        }

        if (draft.RadiusM is not null)
        {
            errors.Add(EmployerRules.Invalid("radiusM", "Un polígono no lleva radio."));
        }

        if (draft.Polygon is not { } polygon)
        {
            errors.Add(EmployerRules.Invalid("polygon", "Falta el polígono: un Polygon de GeoJSON."));
            return null;
        }

        if (polygon.Type != Polygon || polygon.Coordinates is not { Count: 1 } rings || rings[0] is not { } ring)
        {
            errors.Add(EmployerRules.Invalid("polygon", "El polígono es un Polygon de GeoJSON con un solo anillo, sin huecos."));
            return null;
        }

        List<ShapePoint> vertices = [];
        for (var index = 0; index < ring.Count; index++)
        {
            if (ring[index] is not { Count: 2 } position)
            {
                errors.Add(EmployerRules.Invalid(VertexField(index), $"El vértice {index + 1} lleva dos números: [longitud, latitud]."));
                continue;
            }

            vertices.Add(new ShapePoint(position[1], position[0]));
        }

        if (errors.Count > 0)
        {
            return null;
        }

        var shape = GeofenceShapes.Polygon(vertices, out var problems);
        errors.AddRange(problems.Select(static problem => EmployerRules.Invalid(PolygonField(problem.Field), problem.Message)));
        if (shape is null || errors.Count > 0)
        {
            return null;
        }

        // GeofenceShapes keeps the ring counter-clockwise: the degrees as written, in its order.
        var open = vertices.Count > 1 && vertices[^1] == vertices[0] ? vertices.Take(vertices.Count - 1).ToList() : vertices;
        var asGiven = open.Select(static vertex => vertex.ToCoordinate()).SequenceEqual(shape.Vertices);
        return new DrawnShape(shape, null, null, asGiven ? open : Enumerable.Reverse(open).ToList());
    }

    private static string VertexField(int index) => $"polygon.coordinates[0][{index.ToString(CultureInfo.InvariantCulture)}]";

    // GeofenceShapes names the vertices of the open ring; the indexes are the same in the ring of the GeoJSON.
    private static string PolygonField(string field) => field switch
    {
        "vertices" => "polygon",
        _ when field.StartsWith("vertices[", StringComparison.Ordinal) => "polygon.coordinates[0][" + field["vertices[".Length..],
        _ => field,
    };

    private static Geometry Area(DrawnShape drawn)
    {
        if (drawn.Center is { } center)
        {
            return Wgs84.CreatePoint(new Coordinate((double)center.Longitude, (double)center.Latitude));
        }

        var ring = drawn.Ring!.Select(static vertex => new Coordinate((double)vertex.Longitude, (double)vertex.Latitude)).ToList();
        ring.Add(ring[0].Copy());
        return Wgs84.CreatePolygon(ring.ToArray());
    }

    /// <summary>
    /// The RFC 7946 Feature of the shape, always written the same way (so two equal shapes give the same text): the degrees without trailing zeros,
    /// longitude first; the ring of a polygon closed.
    /// </summary>
    private static string Feature(DrawnShape drawn)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "Feature");
            writer.WriteStartObject("geometry");
            if (drawn.Center is { } center)
            {
                writer.WriteString("type", PointType);
                writer.WriteStartArray("coordinates");
                Position(writer, center);
                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteStartObject("properties");
                writer.WriteString("shape", Circle);
                writer.WriteNumber("radiusM", drawn.RadiusM!.Value);
            }
            else
            {
                writer.WriteString("type", Polygon);
                writer.WriteStartArray("coordinates");
                writer.WriteStartArray();
                foreach (var vertex in drawn.Ring!.Append(drawn.Ring![0]))
                {
                    writer.WriteStartArray();
                    Position(writer, vertex);
                    writer.WriteEndArray();
                }

                writer.WriteEndArray();
                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteStartObject("properties");
                writer.WriteString("shape", Polygon);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Position(Utf8JsonWriter writer, ShapePoint point)
    {
        writer.WriteNumberValue(Normalized(point.Longitude));
        writer.WriteNumberValue(Normalized(point.Latitude));
    }

    private static GeoJsonPoint Point(decimal latitude, decimal longitude) => new(PointType, [Normalized(longitude), Normalized(latitude)]);

    /// <summary>The closed ring of the polygon of a stored Feature, as <c>[longitude, latitude]</c> decimals.</summary>
    private static IReadOnlyList<IReadOnlyList<decimal>> RingOf(string geoJson)
    {
        using var document = JsonDocument.Parse(geoJson);
        var ring = document.RootElement.GetProperty("geometry").GetProperty("coordinates")[0];
        return [.. ring.EnumerateArray().Select(static position => (IReadOnlyList<decimal>)[position[0].GetDecimal(), position[1].GetDecimal()])];
    }

    // 19.432600 and 19.4326 are the same degree: the text keeps no trailing zeros (the scale of decimal(9,6) would add them).
    private static decimal Normalized(decimal value) => value / 1.000000000000000000000000000000000m;
}
