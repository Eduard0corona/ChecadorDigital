using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Geofences;
using Jornada.Modules.Organization.Persistence;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Geofences;

/// <summary>
/// The geofences of a work site against a reading (RN-142, BLK-F1-010 part 10b-2): the versions in force at the instant, read from the store, and the
/// evaluation of part 10a-1 (<see cref="GeofenceEvaluation"/>). The punch (<see cref="IOrganizationQueries.EvaluateGeofencesAsync"/>) and the simulation
/// (<c>POST /geofences/evaluate</c>) share it, so the simulation says what a punch would get.
/// </summary>
internal static class GeofenceChecks
{
    // The store keeps milliseconds (datetime2(3)) and may round a parameter to them; the read is a little wider and the evaluation decides on the instant.
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(1);

    /// <summary>The outcome of RN-142 for the versions of the geofences of <paramref name="workSite"/> in force at <paramref name="at"/>.</summary>
    /// <param name="context">The store, in the tenant of the request.</param>
    /// <param name="workSite">The work site.</param>
    /// <param name="at">The instant.</param>
    /// <param name="reading">The reading.</param>
    /// <param name="thresholds">The values of the policies.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<GeofenceOutcome> EvaluateAsync(
        OrganizationDbContext context, Guid workSite, Instant at, GeofenceReading reading, GeofenceThresholds thresholds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(thresholds);
        var moment = at.ToDateTimeUtc();
        var latest = moment + Slack;
        var earliest = moment - Slack;

        // Of an active geofence or of one deactivated later: the deactivation ends the version, so its period says whether it was in force.
        var rows = await (
                from version in context.GeofenceVersions.AsNoTracking()
                join geofence in context.Geofences.AsNoTracking() on version.GeofenceId equals geofence.Id
                where geofence.WorkSiteId == workSite && version.ValidFromUtc <= latest && (version.ValidToUtc == null || earliest < version.ValidToUtc)
                select new
                {
                    version.Id,
                    version.GeofenceId,
                    version.Shape,
                    version.CenterLatitude,
                    version.CenterLongitude,
                    version.RadiusM,
                    version.GeoJson,
                    version.ValidFromUtc,
                    version.ValidToUtc,
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var candidates = rows
            .Select(row => new GeofenceVersionCandidate(
                row.GeofenceId,
                row.Id,
                GeofenceRules.ShapeOf(row.Shape, row.CenterLatitude, row.CenterLongitude, row.RadiusM, row.GeoJson),
                Utc(row.ValidFromUtc),
                row.ValidToUtc is { } to ? Utc(to) : null))
            .ToList();
        var check = GeofenceEvaluation.Evaluate(candidates, at, new GeoCoordinate(reading.Latitude, reading.Longitude), reading.AccuracyM, thresholds);
        var geofenceId = check.VersionId is { } id ? candidates.First(candidate => candidate.VersionId == id).GeofenceId : (Guid?)null;
        return new GeofenceOutcome(Result(check.Verdict), geofenceId, check.VersionId, check.ReviewerDistanceM, check.RecordDistanceM);
    }

    /// <summary>The versions of the geofences of <paramref name="workSite"/> in force at <paramref name="at"/>, by name and then by version.</summary>
    /// <param name="context">The store, in the tenant of the request.</param>
    /// <param name="workSite">The work site.</param>
    /// <param name="at">The instant.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<IReadOnlyList<GeofenceInForce>> InForceAsync(
        OrganizationDbContext context, Guid workSite, Instant at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var moment = at.ToDateTimeUtc();
        var latest = moment + Slack;
        var earliest = moment - Slack;
        var rows = await (
                from version in context.GeofenceVersions.AsNoTracking()
                join geofence in context.Geofences.AsNoTracking() on version.GeofenceId equals geofence.Id
                where geofence.WorkSiteId == workSite && version.ValidFromUtc <= latest && (version.ValidToUtc == null || earliest < version.ValidToUtc)
                select new { geofence.Name, Version = version })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return
        [
            .. rows
                .Select(static row => GeofenceRules.InForce(row.Name, row.Version))
                .Where(version => version.ValidFrom <= at && (version.ValidTo is not { } to || at < to))
                .OrderBy(static version => version.Name, StringComparer.Ordinal)
                .ThenBy(static version => version.VersionId),
        ];
    }

    private static Instant Utc(DateTime value) => Instant.FromDateTimeUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static string Result(GeofenceVerdict verdict) => verdict switch
    {
        GeofenceVerdict.Inside => GeofenceResults.Inside,
        GeofenceVerdict.Outside => GeofenceResults.Outside,
        _ => GeofenceResults.Indeterminate,
    };
}
