using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    // The policy of tools/check_banned_packages.py and tests/Jornada.Repo.Tests/BannedPackagePolicy.cs (05 §3.4 rule 4). Keep the three in sync.
    // MediatR, MassTransit, AutoMapper and FluentAssertions changed to commercial licenses in 2025: banned in any form. Polly is banned
    // only as a direct reference: it arrives transitively through Microsoft.Extensions.Http.Resilience.
    private static readonly string[] BannedEverywhereFamilies = ["MediatR", "MassTransit", "AutoMapper", "FluentAssertions"];

    private static readonly string[] DirectReferenceFamilies = ["Polly"];

    private static readonly string[] DirectReferenceExactNames = ["Microsoft.Extensions.Http.Polly"];

    // The only packages through which Polly may arrive (05 §3.4 rule 4, as _polly_outsiders of tools/check_banned_packages.py): Microsoft.Extensions.Http.Resilience,
    // the assemblies of Polly itself (Polly.Extensions references Polly.Core), and Microsoft.Extensions.Resilience only when Microsoft.Extensions.Http.Resilience is the
    // only assembly of the graph that references it (another package, or an assembly of this repository, that references it is another way in).
    private const string HttpResilience = "Microsoft.Extensions.Http.Resilience";

    private const string Resilience = "Microsoft.Extensions.Resilience";

    /// <summary>
    /// Rule 4 on assemblies (05 §3.4): no assembly of the graph references MediatR, MassTransit, AutoMapper or FluentAssertions, not
    /// even transitively; no first-party assembly references Polly; and a dependency references Polly only if it is
    /// <c>Microsoft.Extensions.Http.Resilience</c>, Polly itself, or <c>Microsoft.Extensions.Resilience</c> when only <c>Microsoft.Extensions.Http.Resilience</c>
    /// references it ("Polly solo transitivo vía <c>Microsoft.Extensions.Http.Resilience</c>").
    /// </summary>
    public static IReadOnlyList<string> BannedAssemblyReferences(AssemblyGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var violations = new List<string>();
        var resilienceOutsiders = graph.References
            .Where(pair => !pair.Key.Equals(HttpResilience, StringComparison.OrdinalIgnoreCase) && pair.Value.Contains(Resilience, StringComparer.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (var (assembly, references) in graph.References)
        {
            var isFirstParty = graph.FirstParty.Contains(assembly);
            foreach (var reference in references)
            {
                if (IsBannedEverywhere(reference))
                {
                    violations.Add(
                        $"R4 {(isFirstParty ? "first-party assembly" : "dependency")} {assembly} references banned assembly {reference}"
                        + $"{(isFirstParty ? string.Empty : " (transitive)")} (05 §3.4 rule 4).");
                }
                else if (isFirstParty && IsBannedAsDirectReference(reference))
                {
                    violations.Add($"R4 first-party assembly {assembly} references {reference} directly; Polly may only arrive transitively through Microsoft.Extensions.Http.Resilience (05 §3.4 rule 4).");
                }
                else if (!isFirstParty && IsBannedAsDirectReference(reference) && assembly.Equals(Resilience, StringComparison.OrdinalIgnoreCase) && resilienceOutsiders.Count > 0)
                {
                    violations.Add(
                        $"R4 dependency {assembly} references {reference}, and {string.Join(", ", resilienceOutsiders)} reference(s) {assembly}: it carries Polly only when "
                        + "Microsoft.Extensions.Http.Resilience is what references it (05 §3.4 rule 4, as tools/check_banned_packages.py).");
                }
                else if (!isFirstParty && IsBannedAsDirectReference(reference) && !IsPollyCarrier(assembly))
                {
                    violations.Add(
                        $"R4 dependency {assembly} references {reference}: Polly may only arrive transitively through Microsoft.Extensions.Http.Resilience (05 §3.4 rule 4, as "
                        + "tools/check_banned_packages.py), not through another package.");
                }
            }
        }

        return Normalize(violations);
    }

    /// <summary>
    /// Rule 4 on MSBuild files (05 §3.4): no <c>.csproj</c>, <c>.props</c> or <c>.targets</c> declares a banned package. The banned-everywhere
    /// packages are reported from <c>PackageReference</c>, <c>PackageVersion</c> and <c>GlobalPackageReference</c>; Polly only from a
    /// <c>PackageReference</c> or <c>GlobalPackageReference</c> with <c>Include</c> (a <c>PackageVersion</c> pin is not a reference: a
    /// security fix may need to pin a transitive version). MSBuild reads a list in <c>Include</c> or <c>Update</c> (<c>Include="Foo;MediatR"</c>), trims
    /// the spaces around each name and ignores the case of item and attribute names, so the rule does the same: a banned package cannot hide
    /// in a list or behind a space (<c>Include=" MediatR "</c>). The <c>Version</c> attribute is not a package name and is not read.
    /// </summary>
    public static IReadOnlyList<string> BannedPackageDeclarations(IEnumerable<MsBuildFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var violations = new List<string>();
        foreach (var file in files)
        {
            foreach (var element in file.Document.Descendants())
            {
                var kind = element.Name.LocalName;
                var isReferenceElement = kind.Equals("PackageReference", StringComparison.OrdinalIgnoreCase)
                    || kind.Equals("PackageVersion", StringComparison.OrdinalIgnoreCase)
                    || kind.Equals("GlobalPackageReference", StringComparison.OrdinalIgnoreCase);
                if (!isReferenceElement)
                {
                    continue;
                }

                var isDirectReferenceElement = !kind.Equals("PackageVersion", StringComparison.OrdinalIgnoreCase);
                foreach (var attribute in element.Attributes())
                {
                    var isInclude = attribute.Name.LocalName.Equals("Include", StringComparison.OrdinalIgnoreCase);
                    if (!isInclude && !attribute.Name.LocalName.Equals("Update", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (var id in attribute.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (IsBannedEverywhere(id) || (isInclude && isDirectReferenceElement && IsBannedAsDirectReference(id)))
                        {
                            violations.Add($"R4 {file.RelativePath} declares banned package {id} in <{kind}> (05 §3.4 rule 4).");
                        }
                    }
                }
            }
        }

        return Normalize(violations);
    }

    private static bool IsBannedEverywhere(string name) => IsInFamilies(name, BannedEverywhereFamilies);

    private static bool IsBannedAsDirectReference(string name) =>
        IsInFamilies(name, DirectReferenceFamilies) || DirectReferenceExactNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    // Microsoft.Extensions.Resilience is judged above, by who references it.
    private static bool IsPollyCarrier(string name) =>
        name.Equals(HttpResilience, StringComparison.OrdinalIgnoreCase) || name.Equals(Resilience, StringComparison.OrdinalIgnoreCase) || IsInFamilies(name, DirectReferenceFamilies);

    private static bool IsInFamilies(string name, string[] families) =>
        families.Any(family =>
            name.Equals(family, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(family + ".", StringComparison.OrdinalIgnoreCase));
}
