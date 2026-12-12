using System.Xml.Linq;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>The building blocks that promise "no EF Core, ASP.NET Core or Azure SDK" in their project file (05 §3.4 rule 2).</summary>
    public static IReadOnlyList<string> PureBuildingBlocks { get; } = ["Jornada.SharedKernel", "Jornada.Application"];

    /// <summary>
    /// Rule 2 extended to the building blocks that every module references (05 §3.4): <c>Jornada.SharedKernel</c> and <c>Jornada.Application</c> do not
    /// depend on EF Core, ASP.NET Core or the Azure SDK (the same lists as <c>Domain/</c>). Their project files say so ("Sin EF Core, ASP.NET Core ni Azure
    /// SDK") and this rule makes the claim true. Two levels, because each one sees what the other cannot: the type dependencies of the compiled
    /// assembly, and the <c>PackageReference</c>, <c>FrameworkReference</c> and <c>ProjectReference</c> items of the project file (the compiler
    /// elides a reference that the code does not use, but it still ships and flows to every module). What they do use stays allowed: the
    /// metrics (<c>System.Diagnostics.Metrics</c>), the classification attributes (<c>Microsoft.Extensions.Compliance</c>), logging and DI abstractions.
    /// A building block that is not among the assemblies under inspection is reported: the rule would be vacuous.
    /// <para>
    /// The purity is also transitive through the projects a building block references: a block that references a host (<c>Jornada.ServiceDefaults</c>
    /// carries the ASP.NET Core framework and the Azure SDK) or a module is as impure as one that references those packages, and every module inherits
    /// it, yet no name of a package would show. So a building block may reference ONLY other building blocks (<paramref name="allowedBuildingBlocks"/>,
    /// the pure ones by default: <c>Infrastructure</c> is not among them because it will carry EF Core), checked on three levels: the
    /// <c>ProjectReference</c> items of the project file, the assembly references of the compiled assembly and its type dependencies. Hosts and modules
    /// are rejected by not being on the list.
    /// </para>
    /// </summary>
    /// <param name="subject">The assemblies to inspect.</param>
    /// <param name="buildingBlocks">The assemblies that must stay pure (<see cref="PureBuildingBlocks"/> for the real solution).</param>
    /// <param name="allowedBuildingBlocks">The projects a building block may reference (default: <see cref="PureBuildingBlocks"/>; itself is always fine).</param>
    public static IReadOnlyList<string> BuildingBlockPurity(
        ArchitectureSubject subject,
        IEnumerable<string> buildingBlocks,
        IEnumerable<string>? allowedBuildingBlocks = null)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(buildingBlocks);
        var allowed = (allowedBuildingBlocks ?? PureBuildingBlocks).ToList();
        var present = subject.AssemblyNames.ToHashSet(StringComparer.Ordinal);
        var violations = new List<string>();
        foreach (var name in buildingBlocks)
        {
            if (!present.Contains(name))
            {
                violations.Add($"R2 [building block] {name} is not among the assemblies under inspection, so its purity is not checked; rename it here and in the real-solution test (05 §3.4 rule 2).");
                continue;
            }

            foreach (var type in subject.TypesOf(name))
            {
                foreach (var dependency in type.Dependencies)
                {
                    if (ForbiddenDomainLabel(dependency.Target) is { } label)
                    {
                        violations.Add($"R2 [building block] {type.FullName} ({name}) depends on {label}: {dependency.Target.FullName} (05 §3.4 rule 2; the project of {name} promises none).");
                    }

                    var targetAssembly = ArchitectureSubject.SimpleAssemblyName(dependency.Target);
                    if (IsProjectOutsideBuildingBlocks(targetAssembly, name, allowed))
                    {
                        violations.Add(
                            $"R2 [building block, type dependency] {type.FullName} ({name}) depends on {dependency.Target.FullName} of {targetAssembly}: {NotABuildingBlockText(name, allowed)}");
                    }
                }
            }

            foreach (var reference in subject.Assemblies.Where(a => ArchitectureSubject.NameOf(a) == name).SelectMany(a => a.GetReferencedAssemblies()))
            {
                if (reference.Name is { } referenced && IsProjectOutsideBuildingBlocks(referenced, name, allowed))
                {
                    violations.Add($"R2 [building block, assembly reference] {name} references {referenced}: {NotABuildingBlockText(name, allowed)}");
                }
            }

            if (RepoFiles.FindProject(name) is { } projectPath)
            {
                violations.AddRange(BuildingBlockPurityOfProjectFile(name, XDocument.Load(projectPath), allowed));
            }
        }

        return Normalize(violations);
    }

    /// <summary>
    /// True for a first-party project (<c>Jornada.*</c>) that is neither <paramref name="self"/> nor one of the allowed building blocks. The prefix and the names are compared ignoring case:
    /// a reference spelled <c>jornada.api</c> builds the same project on a case-insensitive file system.
    /// </summary>
    internal static bool IsProjectOutsideBuildingBlocks(string? assemblyName, string self, IEnumerable<string> allowed) =>
        assemblyName is not null
        && assemblyName.StartsWith("Jornada.", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(assemblyName, self, StringComparison.OrdinalIgnoreCase)
        && !allowed.Contains(assemblyName, StringComparer.OrdinalIgnoreCase);

    private static string NotABuildingBlockText(string name, IEnumerable<string> allowed) =>
        $"a building block references only other building blocks ({string.Join(", ", allowed.Where(a => a != name))}); a host, a module or Infrastructure is not one, and "
        + "whatever it carries (ASP.NET Core, the Azure SDK, EF Core) flows to every module through the block (05 §3.4 rules 1 and 2).";

    /// <summary>The item types through which a project file brings a package, a framework or a project.</summary>
    private static readonly string[] BuildingBlockItemTypes = ["PackageReference", "FrameworkReference", "ProjectReference"];

    /// <summary>
    /// The same rule on the items of one project file (the level that also sees a reference the code never uses): no package, framework or project
    /// of EF Core, ASP.NET Core or the Azure SDK (names compared ignoring case, as NuGet and MSBuild do), and no <c>ProjectReference</c> to a project
    /// that is not one of the allowed building blocks.
    /// </summary>
    /// <param name="assemblyName">Assembly name of the building block.</param>
    /// <param name="project">The parsed project file.</param>
    /// <param name="allowedBuildingBlocks">The projects a building block may reference (default: <see cref="PureBuildingBlocks"/>).</param>
    public static IReadOnlyList<string> BuildingBlockPurityOfProjectFile(string assemblyName, XDocument project, IEnumerable<string>? allowedBuildingBlocks = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var allowed = (allowedBuildingBlocks ?? PureBuildingBlocks).ToList();
        var violations = new List<string>();
        foreach (var element in project.Descendants())
        {
            // MSBuild does not tell case in item types nor in attribute names (<frameworkreference include="..."> is a FrameworkReference), as R1 and R4 already read them.
            var kind = BuildingBlockItemTypes.FirstOrDefault(name => string.Equals(name, element.Name.LocalName, StringComparison.OrdinalIgnoreCase));
            if (kind is null)
            {
                continue;
            }

            // MSBuild reads a list in Include (Include="Foo;Azure.Core") and trims the spaces around each item.
            var includeAttribute = element.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, "Include", StringComparison.OrdinalIgnoreCase));
            foreach (var include in RepoFiles.SplitItems(includeAttribute?.Value))
            {
                var reference = kind == "ProjectReference" ? Path.GetFileNameWithoutExtension(include.Replace('\\', '/')) : include;
                if (ForbiddenLabel(reference, reference, StringComparison.OrdinalIgnoreCase) is { } label)
                {
                    violations.Add($"R2 [building block] the project of {assemblyName} declares <{kind}> {reference} ({label}); a building block promises none of EF Core, ASP.NET Core or Azure SDK (05 §3.4 rule 2).");
                }
                else if (kind == "ProjectReference" && !string.Equals(reference, assemblyName, StringComparison.OrdinalIgnoreCase) && !allowed.Contains(reference, StringComparer.OrdinalIgnoreCase))
                {
                    violations.Add($"R2 [building block] the project of {assemblyName} declares <ProjectReference> {reference}: {NotABuildingBlockText(assemblyName, allowed)}");
                }
            }
        }

        return Normalize(violations);
    }
}
