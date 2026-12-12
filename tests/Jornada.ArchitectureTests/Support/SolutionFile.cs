using System.Xml.Linq;

namespace Jornada.ArchitectureTests.Support;

/// <summary>
/// Reads <c>Jornada.slnx</c>, the solution that the CI builds and tests: the list of the projects it holds, independent of any walk of the file system. The architecture rules
/// inspect the projects they find under <c>src/</c> (<see cref="RealSolution.Projects"/>); this list is the second witness of what is part of the product.
/// </summary>
internal static class SolutionFile
{
    private static readonly Lazy<IReadOnlyList<string>> LazyProjects = new(() => ProjectPathsOf(XDocument.Load(RepoRoot.PathOf("Jornada.slnx"))));

    /// <summary>The paths of the projects of <c>Jornada.slnx</c>, relative to the repository root, with <c>/</c> separators.</summary>
    public static IReadOnlyList<string> Projects => LazyProjects.Value;

    /// <summary>
    /// The <c>Path</c> of every <c>&lt;Project&gt;</c> element of a <c>.slnx</c> document (any folder depth), trimmed and with <c>/</c> separators; the elements that are not projects
    /// (<c>Folder</c>, <c>File</c>, <c>Configurations</c>) have no place in the list.
    /// </summary>
    public static IReadOnlyList<string> ProjectPathsOf(XDocument solution)
    {
        ArgumentNullException.ThrowIfNull(solution);
        return
        [
            .. solution.Descendants()
                .Where(e => e.Name.LocalName.Equals("Project", StringComparison.OrdinalIgnoreCase))
                .Select(e => (string?)e.Attribute("Path"))
                .OfType<string>()
                .Select(path => path.Trim().Replace('\\', '/'))
                .Where(path => path.Length > 0),
        ];
    }
}
