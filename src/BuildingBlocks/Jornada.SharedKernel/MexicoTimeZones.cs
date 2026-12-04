using System.Collections.Frozen;
using NodaTime.TimeZones;

namespace Jornada.SharedKernel;

/// <summary>
/// The IANA zones of Mexico in the database of time zones in use (<see cref="JornadaTzdb"/>, <c>zone1970.tab</c>): the only zones of a work site
/// (RF-ADM-003) and of the default zone of a tenant (06 ENT-Tenant) in this product, whose employers operate in Mexico.
/// </summary>
public static class MexicoTimeZones
{
    /// <summary>The zones, by their IANA id.</summary>
    public static FrozenSet<string> All { get; } = Of(JornadaTzdb.Source);

    /// <summary>The zones <paramref name="source"/> places in Mexico: those of the database in use, or of a new one before it is loaded (TST-116).</summary>
    /// <param name="source">A database of time zones.</param>
    public static FrozenSet<string> Of(TzdbDateTimeZoneSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return (source.Zone1970Locations ?? [])
            .Where(static location => location.Countries.Any(static country => country.Code == "MX"))
            .Select(static location => location.ZoneId)
            .ToFrozenSet(StringComparer.Ordinal);
    }
}
