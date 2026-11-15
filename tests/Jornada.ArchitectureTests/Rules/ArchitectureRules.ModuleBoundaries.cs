using System.Xml.Linq;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    private static readonly string[] AllowedBuildingBlocks = ["Jornada.SharedKernel", "Jornada.Application", "Jornada.Infrastructure"];

    /// <summary>
    /// Rule 1 (05 §3.4): a module references only <c>SharedKernel</c>, <c>Application</c>, <c>Infrastructure</c> (it does not exist yet, but
    /// the name is allowed) and the <c>*.Contracts</c> projects of other modules; never the internal project of another module. It is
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
            .Select(reference => ForbiddenReference(assemblyName, source, reference) is { } reason
                ? $"R1 [project reference] {assemblyName} references {reference}: {reason}."
                : null);
        var unreadable = ProjectFileBlindSpots(project)
            .Select(reason => $"R1 [project file] the project file of {assemblyName} {reason} (05 §3.4 rule 1: what the rule cannot read, it does not accept).");
        return Normalize(forbidden.Concat(unreadable));
    }

    /// <summary>
    /// Why <paramref name="source"/> may not reference <paramref name="target"/> (rule 1), or <c>null</c> when it may. Names are compared
    /// ignoring case: a project reference that spells <c>jornada.modules.x</c> builds the same project on a case-insensitive file system.
    /// </summary>
    private static string? ForbiddenReference(string sourceName, ModuleAssemblyName source, string? target)
    {
        if (target is null || string.Equals(target, sourceName, StringComparison.OrdinalIgnoreCase) || !target.StartsWith("Jornada.", StringComparison.OrdinalIgnoreCase))
        {
            // Not a Jornada assembly: third-party and framework dependencies are the business of rules 2 and 4.
            return null;
        }

        if (AllowedBuildingBlocks.Contains(target, StringComparer.OrdinalIgnoreCase))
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
