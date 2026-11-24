using System.Xml.Linq;
using Jornada.ArchitectureTests.Support;

namespace Jornada.ArchitectureTests.Rules;

internal static partial class ArchitectureRules
{
    /// <summary>Fragments that MSBuild expands before it reads an item: wildcards, properties, item lists and item metadata.</summary>
    private static readonly string[] MsBuildExpansionMarkers = ["*", "?", "$(", "@(", "%("];

    /// <summary>The only SDK a module project file may use (the real modules and contracts all use it).</summary>
    private static readonly string[] AllowedModuleSdks = ["Microsoft.NET.Sdk"];

    private static readonly string[] AncestorBuildFileNames = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    /// <summary>Property, item and metadata references: what they expand to is not in the text.</summary>
    private static readonly string[] MsBuildReferenceMarkers = ["$(", "@(", "%("];

    /// <summary>The items that bring a file into the build or the output of a project.</summary>
    private static readonly string[] FileItemTypes = ["Compile", "None", "Content"];

    /// <summary>A path that is absolute, climbs out with a <c>..</c> segment, or depends on a property, item or metadata reference (it can point anywhere).</summary>
    private static bool LeavesTheProjectFolder(string path)
    {
        var normalized = path.Replace('\\', '/');
        return Path.IsPathRooted(normalized)
            || normalized.Split('/').Any(segment => segment == "..")
            || MsBuildReferenceMarkers.Any(marker => normalized.Contains(marker, StringComparison.Ordinal));
    }

    /// <summary>
    /// Why the text of a module project file does not say, by itself, which projects the module references (rules 1 and 6, project-file level). The text of a
    /// <c>.csproj</c> is read as literal <c>ProjectReference Include</c> items; three things make that reading blind, and each one is reported (the rules fail
    /// closed instead of trusting what they cannot read):
    /// <list type="bullet">
    /// <item>a <c>ProjectReference</c> whose <c>Include</c> has a wildcard (<c>*</c>, <c>?</c>) or a property, item or metadata reference (<c>$(</c>, <c>@(</c>,
    /// <c>%(</c>): MSBuild expands it to projects whose names the text never shows (<c>..\..\Organization\*\*.csproj</c> references the internal project of another module
    /// and builds);</item>
    /// <item>any <c>&lt;Import&gt;</c>: the imported file can declare <c>ProjectReference</c> items (and any other item) that this file does not contain;</item>
    /// <item>an SDK other than <c>Microsoft.NET.Sdk</c> (the <c>Sdk</c> attribute of <c>Project</c> or of <c>Import</c>, or an <c>&lt;Sdk&gt;</c> element): an SDK is a bundle
    /// of imported props and targets;</item>
    /// <item>a <c>Compile</c>, <c>None</c> or <c>Content</c> item whose path leaves the folder of the project (absolute, a <c>..</c> segment, or a property, item or
    /// metadata reference): <c>&lt;Compile Include="..\..\Organization\...\Domain\Employee.cs" Link="..." /&gt;</c> builds the internal code of another module into
    /// this assembly without any project reference, and the folder rule never sees the linked file.</item>
    /// </list>
    /// The restore output (<see cref="ProjectAssets"/>) is the second witness for what these hide: it lists what MSBuild resolved, wildcards and imports included.
    /// </summary>
    /// <param name="project">The parsed project file.</param>
    /// <returns>Sentences that continue "the project file ...", one per problem, in the order they appear.</returns>
    public static IReadOnlyList<string> ProjectFileBlindSpots(XDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var reasons = new List<string>();

        foreach (var item in RepoFiles.ProjectReferenceItems(project).Where(item => MsBuildExpansionMarkers.Any(marker => item.Contains(marker, StringComparison.Ordinal))))
        {
            reasons.Add(
                $"declares <ProjectReference Include=\"{item}\">: a wildcard, property or item reference is expanded by MSBuild and is not the name of a project, so what it resolves to "
                + "is not read from the text; write the literal path of each project");
        }

        foreach (var import in project.Descendants().Where(e => e.Name.LocalName.Equals("Import", StringComparison.OrdinalIgnoreCase)))
        {
            var imported = AttributeValue(import, "Project") ?? AttributeValue(import, "Sdk") ?? "(no Project)";
            reasons.Add($"has <Import Project=\"{imported}\">: an imported file can declare ProjectReference items that this file does not show; a module project file imports nothing");
        }

        foreach (var element in project.Descendants().Where(e => FileItemTypes.Contains(e.Name.LocalName, StringComparer.OrdinalIgnoreCase)))
        {
            foreach (var path in RepoFiles.SplitItems(AttributeValue(element, "Include")).Where(LeavesTheProjectFolder))
            {
                reasons.Add(
                    $"declares <{element.Name.LocalName} Include=\"{path}\">: a file from outside the folder of the project is built into (or shipped with) this assembly "
                    + "without any project reference, and the folder rule does not read it; a module project file includes only its own files");
            }
        }

        foreach (var sdk in SdksOf(project).Where(sdk => !AllowedModuleSdks.Contains(sdk, StringComparer.OrdinalIgnoreCase)))
        {
            reasons.Add(
                $"uses the SDK '{sdk}': an SDK is a bundle of imported props and targets that can declare ProjectReference items; a module project file uses only "
                + string.Join(", ", AllowedModuleSdks));
        }

        return reasons;
    }

    /// <summary>
    /// Rule 1 (and 6) on the MSBuild files that every module project imports without saying so: no <c>.props</c> or <c>.targets</c> file lives under the modules
    /// directory (an import or a <c>Directory.Build.props</c> there adds items to the projects of modules), and no <c>Directory.Build.props</c>,
    /// <c>Directory.Build.targets</c> or <c>Directory.Packages.props</c> sits between the modules directory and the repository root (MSBuild picks the nearest one, so
    /// it would replace the root one for every module). The <c>Directory.Build.props</c> of the repository root is the one place for shared settings and is not reported.
    /// </summary>
    /// <param name="files">The MSBuild files of the repository (<see cref="RepoFiles.MsBuild"/>).</param>
    /// <param name="modulesDirectory">Directory that holds the modules, relative to the repository root and ending in <c>/</c> (<c>src/Modules/</c>).</param>
    public static IReadOnlyList<string> ModuleBuildFiles(IEnumerable<MsBuildFile> files, string modulesDirectory)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrEmpty(modulesDirectory);
        var violations = new List<string>();
        foreach (var file in files)
        {
            var path = file.RelativePath;
            var slash = path.LastIndexOf('/');
            var directory = slash < 0 ? string.Empty : path[..slash];
            var name = path[(slash + 1)..];
            var extension = Path.GetExtension(name);
            var isPropsOrTargets = extension.Equals(".props", StringComparison.OrdinalIgnoreCase) || extension.Equals(".targets", StringComparison.OrdinalIgnoreCase);

            if (isPropsOrTargets && path.StartsWith(modulesDirectory, StringComparison.Ordinal))
            {
                violations.Add(
                    $"R1 [build file] {path} is a props or targets file under {modulesDirectory}: the projects of modules import it (an <Import> or a Directory.Build.props) and it can add "
                    + "ProjectReference items that no project file shows; modules take their shared settings from the Directory.Build.props of the repository root (05 §3.4 rule 1).");
            }
            else if (isPropsOrTargets
                && directory.Length > 0
                && AncestorBuildFileNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                && modulesDirectory.StartsWith(directory + "/", StringComparison.Ordinal))
            {
                violations.Add(
                    $"R1 [build file] {path} sits between {modulesDirectory} and the repository root: MSBuild imports the nearest one for every project of a module, so it replaces the "
                    + "Directory.Build.props of the root and can add ProjectReference items that no project file shows (05 §3.4 rule 1).");
            }
        }

        return Normalize(violations);
    }

    /// <summary>Rule 1 on the direct <c>ProjectReference</c> items MSBuild resolved for a module (from <c>obj/project.assets.json</c>): the references the text of the project file does not show.</summary>
    /// <param name="assemblyName">Assembly name of the project.</param>
    /// <param name="resolvedProjectNames">Simple names of the projects MSBuild resolved (<see cref="ProjectAssets.ResolvedProjectReferences"/>).</param>
    public static IReadOnlyList<string> ModuleBoundariesOfResolvedReferences(string assemblyName, IEnumerable<string> resolvedProjectNames)
    {
        ArgumentNullException.ThrowIfNull(resolvedProjectNames);
        if (!ModuleAssemblyName.TryParse(assemblyName, out var source))
        {
            return [];
        }

        return Normalize(
            resolvedProjectNames.Select(reference => ForbiddenProjectReference(assemblyName, source, reference) is { } reason
                ? $"R1 [resolved project reference] {assemblyName} references {reference} (resolved by MSBuild, read from obj/project.assets.json): {reason}."
                : null));
    }

    /// <summary>The sentence for a module whose project has not been restored: its resolved references cannot be read, so the rules fail closed.</summary>
    private static string NotRestoredText(string rule, string assemblyName, string projectPath) =>
        $"{rule} [resolved project reference] {assemblyName} has no obj/project.assets.json next to {Path.GetRelativePath(RepoRoot.Directory, projectPath).Replace('\\', '/')}: the project was not restored, "
        + "so the references that MSBuild resolves (wildcards, imports, Directory.Build.props) cannot be read and the rule fails closed; run dotnet restore (a build does it) before the tests.";

    private static IEnumerable<string> SdksOf(XDocument project)
    {
        var declared = new List<string?>
        {
            project.Root is { } root && root.Name.LocalName.Equals("Project", StringComparison.OrdinalIgnoreCase) ? AttributeValue(root, "Sdk") : null,
        };
        declared.AddRange(project.Descendants().Where(e => e.Name.LocalName.Equals("Import", StringComparison.OrdinalIgnoreCase)).Select(e => AttributeValue(e, "Sdk")));
        declared.AddRange(project.Descendants().Where(e => e.Name.LocalName.Equals("Sdk", StringComparison.OrdinalIgnoreCase)).Select(e => AttributeValue(e, "Name")));

        // "Microsoft.NET.Sdk/10.0.100" pins a version; "A;B" lists several SDKs.
        return declared
            .SelectMany(RepoFiles.SplitItems)
            .Select(sdk => sdk.Split('/', 2)[0].Trim())
            .Where(sdk => sdk.Length > 0);
    }

    private static string? AttributeValue(XElement element, string name) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
}
