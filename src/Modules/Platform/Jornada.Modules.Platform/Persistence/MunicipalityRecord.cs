using NetTopologySuite.Geometries;

namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A row of <c>plat.Municipality</c> (06 ENT-Municipality, 05 §7.2): a municipality of the Marco Geoestadístico of INEGI with its boundary, for the local
/// reverse geocoding (RF-VER-003) and its IANA zone. Global, without a tenant (06 §4.2), and without personal data: it is public geography. The load of
/// the Marco Geoestadístico (BLK-F1-010 part 10c-3) replaces every row at once; nothing else writes it.
/// </summary>
internal sealed class MunicipalityRecord
{
    /// <summary>The INEGI code: the state and the municipality, five digits (the key).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The INEGI code of the state: the first two digits of <see cref="Code"/>.</summary>
    public string StateCode { get; set; } = string.Empty;

    /// <summary>The name of the municipality.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The abbreviation of its state ("Sin.").</summary>
    public string StateAbbrev { get; set; } = string.Empty;

    /// <summary>Its IANA zone.</summary>
    public string TimeZone { get; set; } = string.Empty;

    /// <summary>Its boundary, a <c>geography</c> of WGS84 (SRID 4326): a polygon or a multipolygon (the islands of a municipality).</summary>
    public Geometry Boundary { get; set; } = null!;
}
