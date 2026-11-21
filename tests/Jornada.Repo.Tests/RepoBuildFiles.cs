namespace Jornada.Repo.Tests;

/// <summary>MSBuild files of the repository (projects, props, targets) outside build output, relative to the repo root.</summary>
internal static class RepoBuildFiles
{

    public static IEnumerable<string> All()
    {
        foreach (var root in new[] { "src", "tests" })
        {
            var folder = RepoRoot.PathOf(root);
            if (!Directory.Exists(folder))
            {
                continue;
            }

            var files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
                .Where(f => !IsBuildOutput(f));
            foreach (var file in files)
            {
                yield return file;
            }
        }

        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets" })
        {
            var path = RepoRoot.PathOf(name);
            if (File.Exists(path))
            {
                yield return path;
            }
        }
    }

    private static bool IsBuildOutput(string path)
    {
        // Solo cuentan las carpetas dentro del repositorio: clonarlo en ~/bin/... no debe descartar todo.
        var parts = Path.GetRelativePath(RepoRoot.Directory, path).Split(Path.DirectorySeparatorChar);
        return parts.Contains("obj") || parts.Contains("bin") || parts.Contains("node_modules");
    }

    /// <summary>Analyzer config files that can change diagnostic severities (<c>*.globalconfig</c>, <c>.editorconfig</c>).</summary>
    public static IEnumerable<string> AnalyzerConfigs() =>
        Directory.EnumerateFiles(RepoRoot.Directory, "*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".globalconfig", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(f).Equals(".editorconfig", StringComparison.OrdinalIgnoreCase))
                && !IsBuildOutput(f));
}
