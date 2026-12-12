namespace Jornada.Modules.Platform.Geography;

/// <summary>
/// The abbreviation of each state of Mexico, by its INEGI code, for the readable reference of a municipality ("Culiacán, Sin.", 05 §7.2): the
/// abbreviations of the Catálogo Único de Claves de Áreas Geoestadísticas Estatales, Municipales y Localidades of INEGI, since the Marco Geoestadístico
/// does not carry them.
/// </summary>
internal static class MexicanStates
{
    private static readonly string[] Abbreviations =
    [
        "Ags.", // 01 Aguascalientes
        "BC", // 02 Baja California
        "BCS", // 03 Baja California Sur
        "Camp.", // 04 Campeche
        "Coah.", // 05 Coahuila de Zaragoza
        "Col.", // 06 Colima
        "Chis.", // 07 Chiapas
        "Chih.", // 08 Chihuahua
        "CDMX", // 09 Ciudad de México
        "Dgo.", // 10 Durango
        "Gto.", // 11 Guanajuato
        "Gro.", // 12 Guerrero
        "Hgo.", // 13 Hidalgo
        "Jal.", // 14 Jalisco
        "Mex.", // 15 México
        "Mich.", // 16 Michoacán de Ocampo
        "Mor.", // 17 Morelos
        "Nay.", // 18 Nayarit
        "NL", // 19 Nuevo León
        "Oax.", // 20 Oaxaca
        "Pue.", // 21 Puebla
        "Qro.", // 22 Querétaro
        "Q. Roo", // 23 Quintana Roo
        "SLP", // 24 San Luis Potosí
        "Sin.", // 25 Sinaloa
        "Son.", // 26 Sonora
        "Tab.", // 27 Tabasco
        "Tamps.", // 28 Tamaulipas
        "Tlax.", // 29 Tlaxcala
        "Ver.", // 30 Veracruz de Ignacio de la Llave
        "Yuc.", // 31 Yucatán
        "Zac.", // 32 Zacatecas
    ];

    /// <summary>The abbreviation of a state ("25" → "Sin."), or null for a code that is not one ("01" to "32").</summary>
    /// <param name="stateCode">The INEGI code of the state: two digits.</param>
    public static string? Abbreviation(string? stateCode) =>
        stateCode is [>= '0' and <= '9', >= '0' and <= '9'] && (stateCode[0] - '0') * 10 + (stateCode[1] - '0') is >= 1 and <= 32 and var state
            ? Abbreviations[state - 1]
            : null;
}
