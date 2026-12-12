using System.Text;
using Jornada.Modules.Compliance.Domain.Documents;

namespace Jornada.IntegrationTests.Support;

/// <summary>Drafts of the agreement of the electronic record for the tests (BLK-F1-020 part 20d): with every section of NRM-015, or without some.</summary>
internal static class AgreementDrafts
{
    /// <summary>A draft with every mandatory section, each with a body, in the order of the catalog, and whatever <paramref name="extra"/> adds at the end.</summary>
    public static string Complete(string extra = "") => Without([], extra);

    /// <summary>A draft with every mandatory section but those of <paramref name="missing"/>.</summary>
    public static string Without(IReadOnlyCollection<string> missing, string extra = "")
    {
        var text = new StringBuilder("# Convenio de registro electrónico de jornada\n\n");
        foreach (var section in DocumentSections.Agreement.Where(section => !missing.Contains(section.Key)))
        {
            text.Append("## ").Append(section.Name).Append(" {#").Append(section.Key).Append("}\n\n")
                .Append("Texto acordado sobre ").Append(section.Name.ToLowerInvariant()).Append(".\n\n");
        }

        return text.Append(extra).ToString();
    }
}
