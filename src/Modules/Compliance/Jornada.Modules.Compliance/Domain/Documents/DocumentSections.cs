using System.Text.RegularExpressions;

namespace Jornada.Modules.Compliance.Domain.Documents;

/// <summary>A mandatory section of a document: its key in the Markdown and its name in es-MX for the checklist of UX-097.</summary>
/// <param name="Key">The anchor of its heading (<c>## Título {#key}</c>).</param>
/// <param name="Name">What the checklist shows.</param>
internal sealed record DocumentSection(string Key, string Name);

/// <summary>Which mandatory sections a document has, as 06 <c>SectionsChecklistJson</c> keeps them.</summary>
/// <param name="Present">The keys detected with a body, in the order of the catalog.</param>
/// <param name="Missing">The keys of the catalog that are not there, or are there without a body, in the order of the catalog.</param>
internal sealed record SectionChecklist(IReadOnlyList<string> Present, IReadOnlyList<string> Missing)
{
    /// <summary>Whether every mandatory section is there: the condition to publish (NRM-015, PRV-004).</summary>
    public bool IsComplete => Missing.Count == 0;
}

/// <summary>
/// Detects the mandatory sections of a Markdown document (UX-097: "lista de secciones obligatorias que se marcan al detectarse"). A section is a heading of
/// level 2 that ends in the anchor of its key, <c>## Medio electrónico de registro {#medio-electronico}</c>, followed by some text before the next heading of
/// level 1 or 2.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the sections are detected by an explicit anchor and not by the words of the title. 01 NRM-015 and 09 UX-097 name what the document must
/// cover, not how to recognize it, and the title is free text the lawyer may rewrite (PA-02). The editor of UX-097 inserts each section with its anchor;
/// the anchor stays in the Markdown, and so in the exact document whose hash is the evidence (RN-161). A section with only its heading does not count: NRM-015
/// asks for its content.
/// </remarks>
internal static partial class DocumentSections
{
    /// <summary>
    /// The mandatory sections of the time recording agreement: the eight of 01 NRM-015 and the periodic confirmation of 09 UX-097, which the weekly summary
    /// active by default needs (RF-ADM-013, D21).
    /// </summary>
    public static readonly IReadOnlyList<DocumentSection> Agreement =
    [
        new("medio-electronico", "Medio electrónico de registro"),
        new("datos-registrados", "Datos que se registran"),
        new("registro-por-modalidad", "Forma de registro por modalidad"),
        new("errores-y-omisiones", "Procedimiento ante errores u omisiones"),
        new("validacion-de-correcciones", "Validación de correcciones"),
        new("conservacion", "Conservación del registro"),
        new("acceso-del-trabajador", "Acceso del trabajador a su registro"),
        new("efectos-probatorios", "Efectos probatorios"),
        new("confirmacion-periodica", "Confirmación periódica del registro"),
    ];

    /// <summary>
    /// The mandatory sections of the full privacy notice: the six fractions of art. 15 LFPDPPP that 08 PRV-004 names (identity and address of the
    /// controller, purposes, options to limit use or disclosure, means to exercise the ARCO rights, transfers and the procedure to change the notice).
    /// </summary>
    public static readonly IReadOnlyList<DocumentSection> FullPrivacyNotice =
    [
        new("responsable", "Identidad y domicilio del responsable"),
        new("finalidades", "Finalidades del tratamiento"),
        new("limitar-uso", "Opciones para limitar el uso o la divulgación"),
        new("derechos-arco", "Medios para ejercer los derechos ARCO"),
        new("transferencias", "Transferencias de datos"),
        new("cambios-al-aviso", "Procedimiento para comunicar cambios al aviso"),
    ];

    /// <summary>The sections of <paramref name="catalog"/> that <paramref name="markdown"/> has with a body, and the ones it lacks.</summary>
    /// <param name="markdown">The document.</param>
    /// <param name="catalog">Its mandatory sections.</param>
    public static SectionChecklist Check(string markdown, IReadOnlyList<DocumentSection> catalog)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(catalog);
        var withBody = WithBody(markdown);
        var present = new List<string>();
        var missing = new List<string>();
        foreach (var section in catalog)
        {
            (withBody.Contains(section.Key) ? present : missing).Add(section.Key);
        }

        return new(present, missing);
    }

    /// <summary>The keys of the anchored sections of level 2 that have some text before the next heading of level 1 or 2.</summary>
    private static HashSet<string> WithBody(string markdown)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        string? open = null;
        var hasBody = false;
        var fenced = false;
        foreach (var line in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            if (Fence().IsMatch(line))
            {
                fenced = !fenced;
            }
            else if (fenced)
            {
                hasBody |= open is not null && !string.IsNullOrWhiteSpace(line);
            }
            else if (TopHeading().IsMatch(line))
            {
                Close(found, open, hasBody);
                open = Anchored().Match(line) is { Success: true } match ? match.Groups["key"].Value : null;
                hasBody = false;
            }
            else if (open is not null && !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
            {
                hasBody = true;
            }
        }

        Close(found, open, hasBody);
        return found;
    }

    private static void Close(HashSet<string> found, string? key, bool hasBody)
    {
        if (key is not null && hasBody)
        {
            found.Add(key);
        }
    }

    /// <summary>The fence of a block of code, inside which a <c>#</c> is not a heading.</summary>
    [GeneratedRegex(@"^ {0,3}(?:`{3,}|~{3,})", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Fence();

    /// <summary>A heading of level 1 or 2 (ATX), which closes the section before it.</summary>
    [GeneratedRegex(@"^ {0,3}#{1,2}(?:[ \t]|$)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TopHeading();

    /// <summary>A heading of level 2 that ends in an anchor <c>{#key}</c>, with the key in lowercase kebab-case.</summary>
    [GeneratedRegex(@"^ {0,3}##[ \t]+.*?\{#(?<key>[a-z0-9]+(?:-[a-z0-9]+)*)\}[ \t]*#*[ \t]*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Anchored();
}
