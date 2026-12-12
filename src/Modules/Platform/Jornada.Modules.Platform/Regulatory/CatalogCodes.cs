using Jornada.Modules.Platform.Contracts.Regulatory;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>The codes of the columns <c>Level</c> and <c>ImprovementDirection</c> (06 ENT-RegulatoryParameter) and their enumerations.</summary>
internal static class CatalogCodes
{
    /// <summary>The level of a code (<c>F</c>, <c>M</c>, <c>S</c>, <c>I</c>).</summary>
    public static LegalLevel Level(string code) => code switch
    {
        "F" => LegalLevel.Fixed,
        "M" => LegalLevel.Minimum,
        "S" => LegalLevel.Stps,
        "I" => LegalLevel.Informative,
        _ => throw new InvalidOperationException($"Unknown legal level '{code}' (01 §5: F, M, S, I)."),
    };

    /// <summary>The direction of a code (<c>Lower</c>, <c>Higher</c>, <c>None</c> or null).</summary>
    public static ImprovementDirection Direction(string? code) => code switch
    {
        null or "None" => ImprovementDirection.None,
        "Lower" => ImprovementDirection.Lower,
        "Higher" => ImprovementDirection.Higher,
        _ => throw new InvalidOperationException($"Unknown improvement direction '{code}' (06: Lower, Higher, None)."),
    };
}
