using System.Collections.Frozen;

namespace Jornada.Modules.Organization.Structure;

/// <summary>
/// The IANA zone suggested for a work site by its municipality and its state (RF-ADM-003 CA1: "un domicilio en Hermosillo sugiere America/Hermosillo"),
/// from the zones of Mexico in the database of time zones (zone1970.tab): the zone of most of each state, except in the 31 municipalities whose zone
/// differs from it. Human resources may change it (the suggestion is a default, not a rule).
/// </summary>
/// <remarks>
/// The municipalities, by their INEGI code (Marco Geoestadístico), are those the database of time zones 2026f (file <c>northamerica</c>) names for each
/// zone, with its source: America/Matamoros for the border of Coahuila, Nuevo León and Tamaulipas (DOF of 28 October 2022, Ley del Sistema de Horario
/// en los Estados Unidos Mexicanos); America/Ciudad_Juarez and America/Ojinaga for the border of Chihuahua (Gaceta Parlamentaria of
/// 24 November 2022, the reform that took effect on 30 November 2022); and America/Bahia_Banderas for Bahía de Banderas, in Nayarit (DOF of
/// 31 January 2015). SUPUESTO: until <c>plat.Municipality</c> (06 ENT-Municipality) holds the zone of every municipality, this table is the source of
/// the suggestion by municipality; a work site without its municipality code gets the zone of its state, and the coordinates suggest nothing yet
/// (10c-2). It is a geographic fact, not a legal parameter (AI-01 §4 invariant 7).
/// </remarks>
internal static class MexicanTimeZones
{
    private static readonly string[] ByState =
    [
        "America/Mexico_City", // 01 Aguascalientes
        "America/Tijuana", // 02 Baja California
        "America/Mazatlan", // 03 Baja California Sur
        "America/Merida", // 04 Campeche
        "America/Monterrey", // 05 Coahuila
        "America/Mexico_City", // 06 Colima
        "America/Mexico_City", // 07 Chiapas
        "America/Chihuahua", // 08 Chihuahua
        "America/Mexico_City", // 09 Ciudad de México
        "America/Monterrey", // 10 Durango
        "America/Mexico_City", // 11 Guanajuato
        "America/Mexico_City", // 12 Guerrero
        "America/Mexico_City", // 13 Hidalgo
        "America/Mexico_City", // 14 Jalisco
        "America/Mexico_City", // 15 México
        "America/Mexico_City", // 16 Michoacán
        "America/Mexico_City", // 17 Morelos
        "America/Mazatlan", // 18 Nayarit
        "America/Monterrey", // 19 Nuevo León
        "America/Mexico_City", // 20 Oaxaca
        "America/Mexico_City", // 21 Puebla
        "America/Mexico_City", // 22 Querétaro
        "America/Cancun", // 23 Quintana Roo
        "America/Mexico_City", // 24 San Luis Potosí
        "America/Mazatlan", // 25 Sinaloa
        "America/Hermosillo", // 26 Sonora
        "America/Mexico_City", // 27 Tabasco
        "America/Monterrey", // 28 Tamaulipas
        "America/Mexico_City", // 29 Tlaxcala
        "America/Mexico_City", // 30 Veracruz
        "America/Merida", // 31 Yucatán
        "America/Mexico_City", // 32 Zacatecas
    ];

    private static readonly FrozenDictionary<string, string> ByMunicipality = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // America/Matamoros: Coahuila, Nuevo León and Tamaulipas near the border (the US rule of summer time).
        ["05002"] = "America/Matamoros", // Acuña
        ["05003"] = "America/Matamoros", // Allende
        ["05012"] = "America/Matamoros", // Guerrero
        ["05013"] = "America/Matamoros", // Hidalgo
        ["05014"] = "America/Matamoros", // Jiménez
        ["05019"] = "America/Matamoros", // Morelos
        ["05022"] = "America/Matamoros", // Nava
        ["05023"] = "America/Matamoros", // Ocampo
        ["05025"] = "America/Matamoros", // Piedras Negras
        ["05037"] = "America/Matamoros", // Villa Unión
        ["05038"] = "America/Matamoros", // Zaragoza
        ["19005"] = "America/Matamoros", // Anáhuac
        ["28007"] = "America/Matamoros", // Camargo
        ["28014"] = "America/Matamoros", // Guerrero
        ["28015"] = "America/Matamoros", // Gustavo Díaz Ordaz
        ["28022"] = "America/Matamoros", // Matamoros
        ["28024"] = "America/Matamoros", // Mier
        ["28025"] = "America/Matamoros", // Miguel Alemán
        ["28027"] = "America/Matamoros", // Nuevo Laredo
        ["28032"] = "America/Matamoros", // Reynosa
        ["28033"] = "America/Matamoros", // Río Bravo
        ["28040"] = "America/Matamoros", // Valle Hermoso

        // America/Ciudad_Juarez: Chihuahua near the border, western side (the zone of the mountains with the US rule of summer time).
        ["08005"] = "America/Ciudad_Juarez", // Ascensión
        ["08028"] = "America/Ciudad_Juarez", // Guadalupe
        ["08035"] = "America/Ciudad_Juarez", // Janos
        ["08037"] = "America/Ciudad_Juarez", // Juárez
        ["08053"] = "America/Ciudad_Juarez", // Praxedis G. Guerrero

        // America/Ojinaga: Chihuahua near the border, eastern side (the central zone with the US rule of summer time).
        ["08015"] = "America/Ojinaga", // Coyame del Sotol
        ["08042"] = "America/Ojinaga", // Manuel Benavides
        ["08052"] = "America/Ojinaga", // Ojinaga

        // America/Bahia_Banderas: the central zone in Nayarit, whose state follows the zone of the Pacific.
        ["18020"] = "America/Bahia_Banderas", // Bahía de Banderas
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The municipalities whose zone differs from the one of their state, by their INEGI code, with their zone.</summary>
    public static IReadOnlyDictionary<string, string> Exceptions => ByMunicipality;

    /// <summary>The zone suggested for a state (its INEGI code, "01" to "32"), or null for a code that is not one.</summary>
    public static string? Suggest(string? stateCode) => StructureVocabulary.State(stateCode) is { } state ? ByState[state - 1] : null;

    /// <summary>
    /// The zone suggested for a municipality of a state: its own when it is one of <see cref="Exceptions"/>, the one of the state otherwise (also without
    /// a municipality, or with one of another state); null for a state code that is not one.
    /// </summary>
    public static string? Suggest(string? stateCode, string? municipalityCode) =>
        Suggest(stateCode) is not { } byState ? null
        : municipalityCode is not null && municipalityCode.StartsWith(stateCode!, StringComparison.Ordinal) && ByMunicipality.TryGetValue(municipalityCode, out var own) ? own
        : byState;
}
