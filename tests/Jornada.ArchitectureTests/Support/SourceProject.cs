namespace Jornada.ArchitectureTests.Support;

/// <summary>
/// A project of the repository: the simple name of its assembly (the repository names every project after its assembly) and the path of
/// its project file relative to the repository root, with <c>/</c> separators. Rules that reason about names and layout take these, so a
/// layout violation can be shown with a synthetic path as well as with a real project.
/// </summary>
/// <param name="AssemblyName">Simple assembly name (the name of the project file without extension).</param>
/// <param name="RelativePath">Path of the project file relative to the repository root, with <c>/</c> separators.</param>
internal sealed record SourceProject(string AssemblyName, string RelativePath)
{
    /// <summary>Absolute path of the folder that holds the project file.</summary>
    public string DirectoryPath => Path.GetDirectoryName(RepoRoot.PathOf(RelativePath.Split('/'))) ?? RepoRoot.Directory;

    /// <summary>The project for a project file given by its absolute path.</summary>
    public static SourceProject FromFile(string absolutePath) =>
        new(Path.GetFileNameWithoutExtension(absolutePath), Path.GetRelativePath(RepoRoot.Directory, absolutePath).Replace('\\', '/'));
}
