namespace Jornada.Modules.Organization.Structure;

/// <summary>
/// The IANA zone suggested for a work site by its state (RF-ADM-003 CA1: "un domicilio en Hermosillo sugiere America/Hermosillo"), from the zones of
/// Mexico in the database of time zones (zone1970.tab): the zone of most of each state. Human resources may change it (the suggestion is a default, not a
/// rule).
/// </summary>
/// <remarks>
/// SUPUESTO: the municipalities of the border that follow the zone of the United States (America/Matamoros in Coahuila, Nuevo León and Tamaulipas;
/// America/Ciudad_Juarez and America/Ojinaga in Chihuahua) and Bahía de Banderas (America/Bahia_Banderas in Nayarit) get the zone of their state here: the
/// suggestion by municipality comes with <c>plat.Municipality</c> (06 ENT-Municipality, the Marco Geoestadístico of INEGI with the zone of each
/// municipality), which arrives with its block. It is a geographic fact, not a legal parameter (AI-01 §4 invariant 7).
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

    /// <summary>The zone suggested for a state (its INEGI code, "01" to "32"), or null for a code that is not one.</summary>
    public static string? Suggest(string? stateCode) => StructureVocabulary.State(stateCode) is { } state ? ByState[state - 1] : null;
}
