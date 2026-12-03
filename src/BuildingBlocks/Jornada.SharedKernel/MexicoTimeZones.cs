using System.Collections.Frozen;
using NodaTime.TimeZones;

namespace Jornada.SharedKernel;

/// <summary>
/// The IANA zones of Mexico in the database of time zones of NodaTime (zone1970.tab): the only zones of a work site (RF-ADM-003) and of the default zone
/// of a tenant (06 ENT-Tenant) in this product, whose employers operate in Mexico.
/// </summary>
public static class MexicoTimeZones
{
    /// <summary>The zones, by their IANA id.</summary>
    public static FrozenSet<string> All { get; } = (TzdbDateTimeZoneSource.Default.Zone1970Locations ?? [])
        .Where(static location => location.Countries.Any(static country => country.Code == "MX"))
        .Select(static location => location.ZoneId)
        .ToFrozenSet(StringComparer.Ordinal);
}
