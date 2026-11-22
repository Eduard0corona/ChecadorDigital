using System.Xml.Linq;

namespace Jornada.Repo.Tests;

/// <summary>
/// Package ids forbidden by 05 §3.4 rule 4. MediatR, MassTransit, AutoMapper and FluentAssertions changed to commercial
/// licenses in 2025 and are banned in any form. Polly is banned only as a direct reference: it may arrive transitively
/// through Microsoft.Extensions.Http.Resilience. Keep in sync with <c>tools/check_banned_packages.py</c>.
/// </summary>
internal static class BannedPackagePolicy
{
    private static readonly string[] BannedEverywhereFamilies = ["MediatR", "MassTransit", "AutoMapper", "FluentAssertions"];

    private static readonly string[] DirectReferenceFamilies = ["Polly"];

    private static readonly string[] DirectReferenceExactIds = ["Microsoft.Extensions.Http.Polly"];

    /// <summary>True when the id is banned in any form (<c>Family</c> or <c>Family.*</c>).</summary>
    public static bool IsBannedEverywhere(string packageId) => IsInFamilies(packageId, BannedEverywhereFamilies);

    /// <summary>True when the id is banned as a direct reference (Polly and its legacy Microsoft integration).</summary>
    public static bool IsBannedAsDirectReference(string packageId) =>
        IsInFamilies(packageId, DirectReferenceFamilies)
        || DirectReferenceExactIds.Contains(packageId, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ids of banned packages declared in an MSBuild file. Packages banned everywhere are reported from
    /// <c>PackageReference</c>, <c>PackageVersion</c>, <c>GlobalPackageReference</c>, <c>PackageDownload</c>,
    /// <c>DotNetCliToolReference</c> and <c>Reference</c> (strong name suffix ignored) (<c>Include</c> or <c>Update</c>, names and attributes case-insensitive like MSBuild).
    /// Polly is reported only from a <c>PackageReference</c> or <c>GlobalPackageReference</c> with <c>Include</c>: a
    /// <c>PackageVersion</c> pin is not a reference, and security fixes may need to pin a transitive version.
    /// </summary>
    public static IReadOnlyList<string> FindBanned(XDocument document)
    {
        var found = new List<string>();
        foreach (var element in document.Descendants())
        {
            // MSBuild trata los nombres de elemento sin distinguir mayúsculas y admite varios ids separados por ';'.
            var kind = element.Name.LocalName;
            var include = AttributeIgnoringCase(element, "Include");
            var update = AttributeIgnoringCase(element, "Update");
            var isReferenceElement = IsKind(
                kind, "PackageReference", "PackageVersion", "GlobalPackageReference", "PackageDownload", "DotNetCliToolReference",
                "Reference");
            var isDirectElement = IsKind(
                kind, "PackageReference", "GlobalPackageReference", "PackageDownload", "DotNetCliToolReference", "Reference");
            var isAssemblyReference = IsKind(kind, "Reference");

            foreach (var id in SplitIds(include ?? update, isAssemblyReference))
            {
                var isDirectReference = include is not null && isDirectElement;
                if ((isReferenceElement && IsBannedEverywhere(id)) || (isDirectReference && IsBannedAsDirectReference(id)))
                {
                    found.Add(id);
                }
            }
        }

        return found;
    }

    private static string? AttributeIgnoringCase(XElement element, string name) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    private static bool IsKind(string kind, params string[] names) =>
        names.Any(name => name.Equals(kind, StringComparison.OrdinalIgnoreCase));

    // En <Reference> el Include puede llevar el nombre fuerte ("MediatR, Version=12.0.0.0, Culture=neutral"): cuenta lo
    // que va antes de la primera coma, igual que tools/check_banned_packages.py.
    private static string[] SplitIds(string? value, bool isAssemblyReference) =>
        (value ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(id => isAssemblyReference ? id.Split(',')[0].Trim() : id)
            .Where(id => id.Length > 0)
            .ToArray();

    private static bool IsInFamilies(string packageId, string[] families) =>
        families.Any(family =>
            packageId.Equals(family, StringComparison.OrdinalIgnoreCase)
            || packageId.StartsWith(family + ".", StringComparison.OrdinalIgnoreCase));
}
