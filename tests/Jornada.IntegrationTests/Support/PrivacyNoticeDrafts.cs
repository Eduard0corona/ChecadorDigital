using System.Text;
using Jornada.Modules.Compliance.Domain.Documents;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// Drafts of the privacy notices for the tests (BLK-F1-020 part 20e): the full one with the six sections of art. 15 of the LFPDPPP, or without some, and the
/// simplified one. Both use only the variables the server resolves (the legal name of the employer and the data contact), so they can be published as they are.
/// </summary>
internal static class PrivacyNoticeDrafts
{
    /// <summary>A full notice with every section, each with a body, in the order of the catalog, and whatever <paramref name="extra"/> adds at the end.</summary>
    public static string Full(string extra = "") => FullWithout([], extra);

    /// <summary>A full notice with every section but those of <paramref name="missing"/>.</summary>
    public static string FullWithout(IReadOnlyCollection<string> missing, string extra = "")
    {
        var text = new StringBuilder("# Aviso de privacidad integral\n\n{razon_social} trata los datos del registro de jornada. Contacto: {contacto_de_datos}.\n\n");
        foreach (var section in DocumentSections.FullPrivacyNotice.Where(section => !missing.Contains(section.Key)))
        {
            text.Append("## ").Append(section.Name).Append(" {#").Append(section.Key).Append("}\n\n")
                .Append("Texto del aviso sobre ").Append(section.Name.ToLowerInvariant()).Append(".\n\n");
        }

        return text.Append(extra).ToString();
    }

    /// <summary>A simplified notice that names the controller and the data contact.</summary>
    public static string Simplified(string extra = "") =>
        "# Aviso de privacidad simplificado\n\n{razon_social} trata los datos del registro de jornada. Consulta el aviso integral con {contacto_de_datos}.\n\n" + extra;
}
