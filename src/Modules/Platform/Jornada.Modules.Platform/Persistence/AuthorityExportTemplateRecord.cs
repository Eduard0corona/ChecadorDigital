namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A versioned template of the export for the authority (06 ENT-AuthorityExportTemplate, RF-AUT-006, RN-242). The table arrives with the catalogue;
/// its templates and their publication arrive with BLK-F1-029 (with <c>authority_export_format = null</c>, the export uses the own format).
/// </summary>
internal sealed class AuthorityExportTemplateRecord
{
    /// <summary>The id.</summary>
    public Guid Id { get; set; }

    /// <summary>The code (<c>JORNADA-PROPIA</c>, <c>STPS-prueba</c>).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The version of the code.</summary>
    public int Version { get; set; }

    /// <summary>Files, columns, order, names and format, as JSON.</summary>
    public string DefinitionJson { get; set; } = "{}";

    /// <summary>The first day it applies.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day after it; null while open.</summary>
    public DateOnly? ValidTo { get; set; }

    /// <summary><c>Draft</c>, <c>Published</c> or <c>Retired</c>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The set it came with.</summary>
    public Guid ParameterSetId { get; set; }
}
