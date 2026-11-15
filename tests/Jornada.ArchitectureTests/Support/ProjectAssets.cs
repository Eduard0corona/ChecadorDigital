using System.Text.Json;

namespace Jornada.ArchitectureTests.Support;

/// <summary>
/// The references that MSBuild actually resolved for a project, read from <c>obj/project.assets.json</c> (the output of <c>dotnet restore</c>) instead of
/// from the text of the project file. The text of a <c>.csproj</c> is a poor witness: a wildcard (<c>Include="..\*\*.csproj"</c>), a property, an
/// imported <c>.props</c> or a <c>Directory.Build.props</c> add <c>ProjectReference</c> items that no literal <c>Include</c> shows, and the compiler elides a
/// reference the code never uses, so neither the assembly metadata nor the type dependencies see it either. The restore evaluates the project the way
/// MSBuild does, so the list it writes is what the build will reference.
/// </summary>
internal static class ProjectAssets
{
    private const string RestoreSection = "restore";
    private const string FrameworksSection = "frameworks";
    private const string ProjectReferencesSection = "projectReferences";

    /// <summary>
    /// Simple names (the file name without extension, which is the assembly name by the convention of this repository) of the projects that MSBuild
    /// resolved as direct <c>ProjectReference</c> of the project, or <c>null</c> when the project has no <c>obj/project.assets.json</c> (it was not restored).
    /// </summary>
    /// <param name="projectPath">Absolute path of the project file.</param>
    public static IReadOnlyList<string>? ResolvedProjectReferences(string projectPath)
    {
        var assetsPath = Path.Combine(Path.GetDirectoryName(projectPath) ?? string.Empty, "obj", "project.assets.json");
        if (!File.Exists(assetsPath))
        {
            return null;
        }

        using var stream = File.OpenRead(assetsPath);
        using var assets = JsonDocument.Parse(stream);
        return ProjectReferencesOf(assets);
    }

    /// <summary>
    /// The direct project references of a parsed <c>project.assets.json</c>: the keys of <c>project.restore.frameworks.{tfm}.projectReferences</c> (absolute
    /// paths of the referenced project files, one entry per target framework; the names are collected over all of them, sorted and distinct).
    /// </summary>
    public static IReadOnlyList<string> ProjectReferencesOf(JsonDocument assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        if (assets.RootElement.TryGetProperty("project", out var project)
            && project.TryGetProperty(RestoreSection, out var restore)
            && restore.TryGetProperty(FrameworksSection, out var frameworks)
            && frameworks.ValueKind == JsonValueKind.Object)
        {
            foreach (var framework in frameworks.EnumerateObject())
            {
                if (framework.Value.TryGetProperty(ProjectReferencesSection, out var references) && references.ValueKind == JsonValueKind.Object)
                {
                    foreach (var reference in references.EnumerateObject())
                    {
                        // The keys are absolute paths written with the separators of the machine that restored (a Windows path has backslashes).
                        names.Add(Path.GetFileNameWithoutExtension(reference.Name.Replace('\\', '/')));
                    }
                }
            }
        }

        return [.. names];
    }
}
