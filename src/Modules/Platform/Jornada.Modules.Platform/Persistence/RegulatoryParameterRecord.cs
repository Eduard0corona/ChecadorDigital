namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A row of the catalogue in the format of 01 §5 (06 ENT-RegulatoryParameter): <c>key</c>, value as JSON, the half-open validity <c>[ValidFrom,
/// ValidTo)</c> of RN-222, level, direction of improvement and legal basis. Rows are never edited: a change is a new set (RN-222 reproducibility).
/// </summary>
internal sealed class RegulatoryParameterRecord
{
    /// <summary>The id; a result computed with the row keeps it.</summary>
    public Guid Id { get; set; }

    /// <summary>The set it belongs to.</summary>
    public Guid ParameterSetId { get; set; }

    /// <summary>The key (<c>weekly_max_ordinary_hours</c>…).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The value as JSON.</summary>
    public string ValueJson { get; set; } = "null";

    /// <summary>The first day of the version.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day after the version; null while open.</summary>
    public DateOnly? ValidTo { get; set; }

    /// <summary><c>F</c>, <c>M</c>, <c>S</c> or <c>I</c>.</summary>
    public string Level { get; set; } = string.Empty;

    /// <summary><c>Lower</c>, <c>Higher</c> or <c>None</c>; null when the key has none.</summary>
    public string? ImprovementDirection { get; set; }

    /// <summary>The article or instrument (<c>LFT 59; T2</c>).</summary>
    public string LegalBasis { get; set; } = string.Empty;

    /// <summary>The source of the value (DOF, publication).</summary>
    public string SourceRef { get; set; } = string.Empty;
}
