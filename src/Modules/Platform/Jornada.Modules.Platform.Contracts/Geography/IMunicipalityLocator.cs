namespace Jornada.Modules.Platform.Contracts.Geography;

/// <summary>
/// The local reverse geocoding (05 §7.2, RF-VER-003): the municipality of Mexico that contains a point, from the boundaries of the Marco Geoestadístico of
/// INEGI loaded in <c>plat.Municipality</c>. It answers from the database: no service outside receives the coordinates of a worker (PRV-015).
/// </summary>
public interface IMunicipalityLocator
{
    /// <summary>
    /// The municipality that contains the point, or null when none does (the sea, abroad, or a base still empty). A point on the boundary of two
    /// municipalities is in the one of the smaller code, the same every time.
    /// </summary>
    /// <param name="latitude">The latitude, in degrees of WGS84 (-90 to 90).</param>
    /// <param name="longitude">The longitude, in degrees of WGS84 (-180 to 180).</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate out of its range (the message never repeats it: the coordinates are personal data).</exception>
    ValueTask<MunicipalityReference?> LocateAsync(decimal latitude, decimal longitude, CancellationToken cancellationToken);

    /// <summary>
    /// The municipalities of the codes given, by code, for the legible reference of a punch already recorded (RF-VER-003 CA1, "Culiacán, Sin."). A code
    /// the base no longer has is left out: the punch keeps its code, and its reference reads as unknown.
    /// </summary>
    /// <param name="codes">INEGI codes of five digits.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    ValueTask<IReadOnlyDictionary<string, MunicipalityReference>> FindAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken);
}

/// <summary>A municipality of Mexico (06 ENT-Municipality), without its boundary.</summary>
/// <param name="Code">Its INEGI code: the two digits of its state and the three of the municipality (<c>25006</c>).</param>
/// <param name="StateCode">The INEGI code of its state (<c>25</c>).</param>
/// <param name="Name">Its name (<c>Culiacán</c>).</param>
/// <param name="StateAbbrev">The abbreviation of its state (<c>Sin.</c>).</param>
/// <param name="TimeZone">Its IANA zone (<c>America/Mazatlan</c>).</param>
public sealed record MunicipalityReference(string Code, string StateCode, string Name, string StateAbbrev, string TimeZone)
{
    /// <summary>The legible reference of RF-VER-003: the municipality and the abbreviation of its state ("Culiacán, Sin.").</summary>
    public string Label => $"{Name}, {StateAbbrev}";
}
