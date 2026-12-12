using NodaTime;
using NodaTime.TimeZones;

namespace Jornada.Modules.Scheduling.Contracts.Workdays;

/// <summary>
/// A scheduled hour, local in the reference zone, as an instant (RN-003): with the tzdb of that date; an hour that does not exist (the jump of spring)
/// takes the first valid instant after it, and an ambiguous hour (the return of autumn) takes its first occurrence. Every duration is then a difference of
/// UTC instants.
/// </summary>
public static class ReferenceTime
{
    /// <summary>
    /// The resolver of RN-003. Not <see cref="Resolvers.LenientResolver"/>: that one shifts a skipped hour forward by the length of the gap (02:30 → 03:30),
    /// and RN-003 asks for the first valid instant after it (03:00).
    /// </summary>
    private static readonly ZoneLocalMappingResolver Resolver = Resolvers.CreateMappingResolver(Resolvers.ReturnEarlier, Resolvers.ReturnStartOfIntervalAfter);

    /// <summary>The local date and time in the zone, resolved as RN-003 says.</summary>
    public static ZonedDateTime InZone(LocalDateTime local, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return zone.ResolveLocal(local, Resolver);
    }
}
