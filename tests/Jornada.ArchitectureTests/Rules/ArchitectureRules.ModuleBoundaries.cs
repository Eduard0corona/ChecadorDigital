using System.Xml.Linq;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    private static readonly string[] AllowedBuildingBlocks = ["Jornada.SharedKernel", "Jornada.Application", "Jornada.Infrastructure"];

    /// <summary>
    /// The projects that the implementation of one module (never its contracts) may reference besides the building blocks. Integrity seals the entries of
    /// jornada-ledger/v1 with the library that verifies them (<c>Jornada.Verifier</c>: JCS, envelope, hashes), so the bytes it writes are, by construction, the
    /// ones the verifier reads (05 §5.3, §5.7). SUPUESTO (ADR-IMP-002, propuesto): 05 §3.4 rule 1 lists only the building blocks; the library references nothing
    /// but the framework (<c>LedgerSpecificationTests</c>), so the exception adds no path to another module. Every other module, and every contracts project,
    /// still may not reference it.
    /// <para>
    /// Reporting writes the evidence package of the authority export (BLK-F1-030 part 30d-1) with the same library: the manifest
    /// (<c>jornada-manifest/v1</c>), the paths and the ledger lines of the package (<c>PackageV1</c>) and the signature that <c>IManifestSigner</c> gives
    /// (<c>jornada-signature/v1</c>), so the package it writes is, by construction, the one <c>jornada-verify</c> reads. SUPUESTO (as ADR-IMP-002, plan note
    /// BLK-F1-030 §3: "un módulo que nombre ManifestSignatureV1 o JwksV1 necesitará su excepción en ModuleLibraries"): the same argument, the library
    /// reaches no module; what Reporting reads of Integrity still goes through <c>Integrity.Contracts.Ledger</c> and <c>Integrity.Contracts.Evidence</c>
    /// only (<see cref="ContractWhitelist"/>).
    /// </para>
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string[]> ModuleLibraries = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Integrity"] = ["Jornada.Verifier"],
        ["Reporting"] = ["Jornada.Verifier"],
    };

    /// <summary>
    /// Rule 1 (05 §3.4): a module references only <c>SharedKernel</c>, <c>Application</c>, <c>Infrastructure</c> (it does not exist yet, but
    /// the name is allowed) and the <c>*.Contracts</c> projects of other modules; never the internal project of another module. The one exception is
    /// <see cref="ModuleLibraries"/> (Integrity and Reporting, and the library of jornada-ledger/v1 and of the package). It is
    /// checked on four levels because each one catches what the others miss: the <c>ProjectReference</c> items of the project file
    /// (an unused reference is elided by the compiler), the references MSBuild resolved (what no literal item shows), the assembly references in the metadata, and the
    /// type dependencies.
    /// The rule applies to module and contracts assemblies; the hosts may reference modules (05 §3.4).
    /// <para>
    /// The text of a project file is not the whole truth (a wildcard, an <c>&lt;Import&gt;</c> or a <c>Directory.Build.props</c> add references no literal
    /// <c>Include</c> shows), so the rule fails closed on them (<see cref="ProjectFileBlindSpots"/>, <see cref="ModuleBuildFiles"/>) and also reads the direct project
    /// references that MSBuild resolved, from <c>obj/project.assets.json</c> (<see cref="ProjectAssets"/>), and compares them with the same table as the text.
    /// A module whose project was not restored fails the rule: the references that MSBuild resolves cannot be read.
    /// </para>
    /// </summary>
    /// <param name="subject">The assemblies to inspect.</param>
    /// <param name="resolveProjectReferences">
    /// How to read the direct project references that MSBuild resolved for a project file, given its absolute path; <c>null</c> when they cannot be read.
    /// Default: <see cref="ProjectAssets.ResolvedProjectReferences"/> (<c>obj/project.assets.json</c>). A test passes its own to prove the rule fails closed.
    /// </param>
    public static IReadOnlyList<string> ModuleBoundaries(ArchitectureSubject subject, Func<string, IReadOnlyList<string>?>? resolveProjectReferences = null)
    {
        var resolveReferences = resolveProjectReferences ?? ProjectAssets.ResolvedProjectReferences;
        var violations = new List<string>();
        foreach (var assembly in subject.Assemblies)
        {
            var name = ArchitectureSubject.NameOf(assembly);
            if (!ModuleAssemblyName.TryParse(name, out var source))
            {
                continue;
            }

            if (RepoFiles.FindProject(name) is { } projectPath)
            {
                violations.AddRange(ModuleBoundariesOfProjectFile(name, XDocument.Load(projectPath)));
                if (resolveReferences(projectPath) is { } resolved)
                {
                    violations.AddRange(ModuleBoundariesOfResolvedReferences(name, resolved));
                }
                else
                {
                    violations.Add(NotRestoredText("R1", name, projectPath));
                }
            }

            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (ForbiddenReference(name, source, reference.Name) is { } reason)
                {
                    violations.Add($"R1 [assembly reference] {name} references {reference.Name}: {reason}.");
                }
            }

            foreach (var type in subject.TypesOf(name))
            {
                foreach (var dependency in type.Dependencies)
                {
                    var target = ArchitectureSubject.SimpleAssemblyName(dependency.Target);
                    if (ForbiddenReference(name, source, target) is { } reason)
                    {
                        violations.Add($"R1 [type dependency] {type.FullName} depends on {dependency.Target.FullName} ({target}): {reason}.");
                    }
                }
            }
        }

        return Normalize(violations);
    }

    /// <summary>
    /// Rule 1 on the <c>ProjectReference</c> items of one project file (the level that also sees references the code never uses), and on what makes that text
    /// unreadable: a wildcard or property in an <c>Include</c>, an <c>&lt;Import&gt;</c> and an SDK other than <c>Microsoft.NET.Sdk</c> (<see cref="ProjectFileBlindSpots"/>).
    /// </summary>
    /// <param name="assemblyName">Assembly name of the project (the name of its project file).</param>
    /// <param name="project">The parsed project file.</param>
    public static IReadOnlyList<string> ModuleBoundariesOfProjectFile(string assemblyName, XDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!ModuleAssemblyName.TryParse(assemblyName, out var source))
        {
            return [];
        }

        var forbidden = RepoFiles.ProjectReferencesOf(project)
            .Select(reference => ForbiddenProjectReference(assemblyName, source, reference) is { } reason
                ? $"R1 [project reference] {assemblyName} references {reference}: {reason}."
                : null);
        var unreadable = ProjectFileBlindSpots(project)
            .Select(reason => $"R1 [project file] the project file of {assemblyName} {reason} (05 §3.4 rule 1: what the rule cannot read, it does not accept).");
        return Normalize(forbidden.Concat(unreadable));
    }

    /// <summary>
    /// Why <paramref name="source"/> may not reference the ASSEMBLY or the type of <paramref name="target"/> (rule 1), or <c>null</c> when it may. Only the names that start with
    /// <c>Jornada.</c> are judged: at the level of the assembly metadata a name that does not is a package or the framework (rules 2 and 4 judge those), because the
    /// metadata cannot tell a third-party assembly from a project of this repository. A <c>ProjectReference</c> can: it is always code of the repository, see
    /// <see cref="ForbiddenProjectReference"/>. Names are compared ignoring case: a reference that spells <c>jornada.modules.x</c> builds the same project on a case-insensitive file system.
    /// </summary>
    internal static string? ForbiddenReference(string sourceName, ModuleAssemblyName source, string? target) =>
        target is not null && target.StartsWith("Jornada.", StringComparison.OrdinalIgnoreCase)
            ? ForbiddenProject(sourceName, source, target)
            : null;

    /// <summary>
    /// Why <paramref name="source"/> may not reference the PROJECT named <paramref name="target"/> (rule 1), or <c>null</c> when it may. A project reference is first-party code
    /// whatever it is called and wherever its file is (<c>tools/Evil/Evil.csproj</c> builds into the product like <c>Jornada.Api</c> does), so every project is judged, not only
    /// the ones whose name starts with <c>Jornada.</c>: it is allowed only when it is a building block or a <c>*.Contracts</c> project. A name that is still an MSBuild expression
    /// (a wildcard, a property: <see cref="MsBuildExpansionMarkers"/>) is not the name of a project and is reported by <see cref="ProjectFileBlindSpots"/> instead.
    /// </summary>
    internal static string? ForbiddenProjectReference(string sourceName, ModuleAssemblyName source, string? target) =>
        target is null || MsBuildExpansionMarkers.Any(marker => target.Contains(marker, StringComparison.Ordinal))
            ? null
            : ForbiddenProject(sourceName, source, target);

    private static string? ForbiddenProject(string sourceName, ModuleAssemblyName source, string target)
    {
        if (string.Equals(target, sourceName, StringComparison.OrdinalIgnoreCase) || AllowedBuildingBlocks.Contains(target, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!source.IsContracts && ModuleLibraries.TryGetValue(source.Module, out var libraries) && libraries.Contains(target, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        if (ModuleAssemblyName.TryParse(target, out var other))
        {
            return other.IsContracts
                ? null
                : $"it is the internal project of module {other.Module}; only {other.ContractsName} may be referenced (05 §3.4 rule 1)";
        }

        return $"only SharedKernel, Application, Infrastructure and *.Contracts projects may be referenced by {(source.IsContracts ? "a contracts project" : "a module")} (05 §3.4 rule 1)";
    }

    /// <summary>Drops nulls and duplicates and sorts, so a report is stable and each violation appears once.</summary>
    private static IReadOnlyList<string> Normalize(IEnumerable<string?> violations) =>
        [.. violations.OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
