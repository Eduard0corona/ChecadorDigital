using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.Modules.Platform.Persistence;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace Jornada.Modules.Platform.Geography;

/// <summary>
/// <see cref="IMunicipalityLocator"/> over <c>plat.Municipality</c>, with the context of the scope: one query with <c>STIntersects</c> over the spatial index
/// of the boundaries. The point travels as a parameter of the query to the database of the tenant, in Mexico; nothing else sees it.
/// </summary>
/// <param name="context">The context of the <c>plat</c> schema.</param>
internal sealed class SqlMunicipalityLocator(PlatformDbContext context) : IMunicipalityLocator
{
    /// <summary>The factory of the points: WGS84 (SRID 4326), the datum of the GPS and of the boundaries.</summary>
    private static readonly GeometryFactory Points = NtsGeometryServices.Instance.CreateGeometryFactory(PlatformDbContext.Wgs84);

    /// <inheritdoc />
    public async ValueTask<MunicipalityReference?> LocateAsync(decimal latitude, decimal longitude, CancellationToken cancellationToken)
    {
        // The message names the parameter, never its value (PRV-015).
        if (latitude is < -90 or > 90)
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), "La latitud va de -90 a 90.");
        }

        if (longitude is < -180 or > 180)
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), "La longitud va de -180 a 180.");
        }

        // NetTopologySuite puts the longitude in X and the latitude in Y; the provider writes them in the order of geography.
        var point = Points.CreatePoint(new Coordinate((double)longitude, (double)latitude));
        return await context.Municipalities.AsNoTracking()
            .Where(municipality => municipality.Boundary.Intersects(point))
            .OrderBy(static municipality => municipality.Code)
            .Select(static municipality => new MunicipalityReference(
                municipality.Code, municipality.StateCode, municipality.Name, municipality.StateAbbrev, municipality.TimeZone))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyDictionary<string, MunicipalityReference>> FindAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(codes);
        if (codes.Count == 0)
        {
            return new Dictionary<string, MunicipalityReference>(StringComparer.Ordinal);
        }

        string[] wanted = [.. codes.Distinct(StringComparer.Ordinal)];
        return await context.Municipalities.AsNoTracking()
            .Where(municipality => wanted.Contains(municipality.Code))
            .Select(static municipality => new MunicipalityReference(
                municipality.Code, municipality.StateCode, municipality.Name, municipality.StateAbbrev, municipality.TimeZone))
            .ToDictionaryAsync(static municipality => municipality.Code, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
    }
}
