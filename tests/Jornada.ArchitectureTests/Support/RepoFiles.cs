using System.Xml.Linq;

namespace Jornada.ArchitectureTests.Support;

/// <summary>An MSBuild file (<c>.csproj</c>, <c>.props</c>, <c>.targets</c>) read from the repository, with its path relative to the root.</summary>
internal sealed record MsBuildFile(string RelativePath, XDocument Document);

/// <summary>
/// Reads the repository files the architecture rules inspect: project files and MSBuild props. The walk skips build output and
/// dependency folders (<c>node_modules</c> is huge and never holds .NET projects of this repository).
/// </summary>
internal static class RepoFiles
{
    private static readonly string[] SkippedDirectories = ["node_modules", "bin", "obj", ".git", "TestResults", ".vs", ".idea"];

    private static readonly string[] MsBuildExtensions = [".csproj", ".props", ".targets"];

    private static readonly Lazy<IReadOnlyList<MsBuildFile>> AllMsBuildFiles = new(ReadAllMsBuildFiles);

    private static readonly Lazy<IReadOnlyDictionary<string, string>> ProjectIndex = new(IndexProjects);

    /// <summary>Every <c>.csproj</c>, <c>.props</c> and <c>.targets</c> file of the repository (including the architecture fixtures).</summary>
    public static IReadOnlyList<MsBuildFile> MsBuild => AllMsBuildFiles.Value;

    /// <summary>
    /// Absolute path of the project file whose name is the assembly name (the convention of this repository: one project per
    /// assembly, named after it), or <c>null</c> when there is none.
    /// </summary>
    public static string? FindProject(string assemblyName) =>
        ProjectIndex.Value.TryGetValue(assemblyName, out var path) ? path : null;

    /// <summary>Simple names of the projects a project file references with <c>ProjectReference</c> (the file name without extension).</summary>
    public static IReadOnlyList<string> ProjectReferencesOf(string projectPath) =>
        ProjectReferencesOf(XDocument.Load(projectPath));

    /// <summary>
    /// Simple names of the projects a project document references with <c>ProjectReference</c>. MSBuild reads <c>Include</c> as a list
    /// (<c>Include="..\A\A.csproj;..\B\B.csproj"</c>, also across several lines) and trims each item, so each item is one reference: a
    /// forbidden project cannot hide in a list (it used to, when the whole string was taken for one path and only the last item survived).
    /// The names of the element and the attribute are compared ignoring case, like the item type of MSBuild.
    /// </summary>
    public static IReadOnlyList<string> ProjectReferencesOf(XDocument project) =>
    [
        .. ProjectReferenceItems(project).Select(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/'))),
    ];

    /// <summary>
    /// The raw items of the <c>Include</c> of every <c>ProjectReference</c> of a project document (split on <c>;</c> and trimmed, not reduced to names): what the
    /// text of the file says, wildcards and property references included. The rules that must not trust a name (a <c>*</c> in a path is not a project) read these.
    /// </summary>
    public static IReadOnlyList<string> ProjectReferenceItems(XDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return
        [
            .. project.Descendants()
                .Where(e => e.Name.LocalName.Equals("ProjectReference", StringComparison.OrdinalIgnoreCase))
                .SelectMany(e => e.Attributes().Where(a => a.Name.LocalName.Equals("Include", StringComparison.OrdinalIgnoreCase)))
                .SelectMany(a => SplitItems(a.Value)),
        ];
    }

    /// <summary>
    /// The items of an MSBuild list attribute (<c>Include="Foo; Bar;"</c>): split on <c>;</c>, each item trimmed and empty ones dropped,
    /// which is what MSBuild does before it reads the items.
    /// </summary>
    public static string[] SplitItems(string? value) =>
        (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Absolute paths of every file under <paramref name="directory"/> with one of the extensions, skipping build output.</summary>
    public static IEnumerable<string> Walk(string directory, IReadOnlyCollection<string> extensions)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var file in Directory.EnumerateFiles(current))
            {
                if (extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }

            foreach (var child in Directory.EnumerateDirectories(current))
            {
                if (!SkippedDirectories.Contains(Path.GetFileName(child), StringComparer.Ordinal))
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static IReadOnlyList<MsBuildFile> ReadAllMsBuildFiles() =>
    [
        .. Walk(RepoRoot.Directory, MsBuildExtensions)
            .Order(StringComparer.Ordinal)
            .Select(path => new MsBuildFile(Path.GetRelativePath(RepoRoot.Directory, path).Replace('\\', '/'), XDocument.Load(path))),
    ];

    private static Dictionary<string, string> IndexProjects()
    {
        var index = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in new[] { "src", "tests" })
        {
            foreach (var path in Walk(RepoRoot.PathOf(folder), [".csproj"]))
            {
                // The first project found wins; assembly names are unique in this repository (checked by the real-solution tests).
                index.TryAdd(Path.GetFileNameWithoutExtension(path), path);
            }
        }

        return index;
    }
}
