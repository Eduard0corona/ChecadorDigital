namespace Jornada.Modules.Organization.Geofences;

/// <summary>A GeoJSON <c>Point</c> (RFC 7946 §3.1.2): the center of a circle.</summary>
/// <param name="Type"><c>Point</c>.</param>
/// <param name="Coordinates">Longitude and latitude, in that order (RFC 7946 §3.1.1), in degrees with at most six decimals.</param>
internal sealed record GeoJsonPoint(string? Type, IReadOnlyList<decimal>? Coordinates);

/// <summary>A GeoJSON <c>Polygon</c> (RFC 7946 §3.1.6) without holes: the shape of a polygonal geofence.</summary>
/// <param name="Type"><c>Polygon</c>.</param>
/// <param name="Coordinates">
/// One ring: 3 to 50 distinct positions <c>[longitude, latitude]</c>, the first one repeated at the end (RFC 7946) or not. The answer gives it closed and
/// counter-clockwise.
/// </param>
internal sealed record GeoJsonPolygon(string? Type, IReadOnlyList<IReadOnlyList<IReadOnlyList<decimal>>>? Coordinates);

/// <summary>
/// A geofence as the administrator draws it (RF-ADM-004, RF-VER-002, 07 API-Geofences): its name and its shape, a circle or a GeoJSON polygon. The same
/// body creates it (<c>POST</c>) and gives it a new version (<c>PUT</c>).
/// </summary>
/// <param name="Name">What the zone is, for people (<c>Edificio</c>), 1 to 100 characters; unique among the active geofences of the work site.</param>
/// <param name="Shape"><c>Circle</c> or <c>Polygon</c>.</param>
/// <param name="Center">For <c>Circle</c>: its center, inside Mexico; absent for <c>Polygon</c>.</param>
/// <param name="RadiusM">For <c>Circle</c>: its radius, 50 to 2,000 m; absent for <c>Polygon</c>.</param>
/// <param name="Polygon">For <c>Polygon</c>: a simple polygon inside Mexico, at most 10 km around the center of its vertices; absent for <c>Circle</c>.</param>
internal sealed record GeofenceDraft(string? Name, string? Shape, GeoJsonPoint? Center = null, int? RadiusM = null, GeoJsonPolygon? Polygon = null);

/// <summary>A version of a geofence: one shape over a period (06 ENT-GeofenceVersion). A punch evaluated with it keeps its id (06 ENT-Punch).</summary>
/// <param name="Id">The version.</param>
/// <param name="Shape"><c>Circle</c> or <c>Polygon</c>.</param>
/// <param name="Center">The center of a circle; null for a polygon.</param>
/// <param name="RadiusM">The radius of a circle, in metres; null for a polygon.</param>
/// <param name="Polygon">The polygon, its ring closed and counter-clockwise; null for a circle.</param>
/// <param name="ValidFrom">When it started to count (RFC 3339, UTC, milliseconds).</param>
/// <param name="ValidTo">When the next version replaced it or the geofence was deactivated; null while in force.</param>
internal sealed record GeofenceVersionView(
    Guid Id, string Shape, GeoJsonPoint? Center, int? RadiusM, GeoJsonPolygon? Polygon, string ValidFrom, string? ValidTo);

/// <summary>A geofence of a work site.</summary>
/// <param name="Id">The geofence.</param>
/// <param name="WorkSiteId">Its work site.</param>
/// <param name="Name">What the zone is.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>.</param>
/// <param name="CurrentVersion">The version in force; null once deactivated (its versions stay in <c>/geofences/{id}/versions</c>).</param>
/// <param name="Etag">Its version, for the <c>If-Match</c> of a new version or of its deactivation.</param>
internal sealed record GeofenceView(Guid Id, Guid WorkSiteId, string Name, string Status, GeofenceVersionView? CurrentVersion, string Etag);

/// <summary>A page of the geofences of a work site, by name (07 §1.5).</summary>
/// <param name="Items">The geofences.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record GeofencePage(IReadOnlyList<GeofenceView> Items, string? NextCursor);

/// <summary>A page of the versions of a geofence, the newest first (07 §1.5).</summary>
/// <param name="Items">The versions.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record GeofenceVersionPage(IReadOnlyList<GeofenceVersionView> Items, string? NextCursor);

/// <summary>A point of a work site to simulate a punch at (07 <c>POST /geofences/evaluate</c>, RF-ADM-004 "simular marcaje en este punto").</summary>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="Lat">The latitude, from −90 to 90 degrees.</param>
/// <param name="Lon">The longitude, from −180 to 180 degrees.</param>
/// <param name="AccuracyM">The accuracy the punch would claim, from 0 to 100,000 m.</param>
/// <param name="At">The instant whose versions count (07 <c>Instant</c>: RFC 3339 in UTC with milliseconds); now when absent.</param>
internal sealed record GeofenceSimulation(Guid? WorkSiteId, decimal? Lat, decimal? Lon, int? AccuracyM, string? At);

/// <summary>
/// What a punch at that point would get from the geofences of the work site (RN-142): the result, the geofence and the version that decide it, the
/// distance to its edge, and the thresholds used. Nothing is recorded.
/// </summary>
/// <param name="Result"><c>Inside</c>, <c>Outside</c> or <c>Indeterminate</c>.</param>
/// <param name="GeofenceId">The geofence that decides it; null when no geofence of the work site was in force at <paramref name="At"/>.</param>
/// <param name="GeofenceName">Its name; null without a geofence.</param>
/// <param name="VersionId">Its version in force at <paramref name="At"/>; null without a geofence.</param>
/// <param name="DistanceM">
/// The distance outside its edge rounded to 10 m, as a reviewer sees it (D34): 0 inside or on the edge, positive outside ("Fuera, a 120 m del
/// borde"). Null without a geofence.
/// </param>
/// <param name="At">The instant evaluated (07 <c>Instant</c>).</param>
/// <param name="MaxAccuracyM"><c>Verification.max_accuracy_m</c> used: of the work site, of the organization or the default (RN-220).</param>
/// <param name="MarginM"><c>Verification.margin_m</c> used, the same way.</param>
internal sealed record GeofenceSimulationView(
    string Result, Guid? GeofenceId, string? GeofenceName, Guid? VersionId, int? DistanceM, string At, int MaxAccuracyM, int MarginM);
