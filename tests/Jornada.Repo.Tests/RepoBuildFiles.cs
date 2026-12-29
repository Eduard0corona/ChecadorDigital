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

            var files = EnumerateSourceFiles(folder)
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
        EnumerateSourceFiles(RepoRoot.Directory)
            .Where(f => (f.EndsWith(".globalconfig", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(f).Equals(".editorconfig", StringComparison.OrdinalIgnoreCase))
                && !IsBuildOutput(f));

    /// <summary>
    /// Every file under <paramref name="folder"/>, without descending into <c>obj</c>, <c>bin</c> or <c>node_modules</c>:
    /// the same folders <see cref="IsBuildOutput"/> discards, pruned instead of filtered afterwards. pnpm links workspace
    /// packages with directory symlinks, and a package nested in another one that depends on it (BLK-F0-002: the harness
    /// packages/device-keys/example depends on packages/device-keys) turns node_modules into a symlink cycle that a full
    /// recursive enumeration never leaves ("Too many levels of symbolic links").
    /// </summary>
    private static IEnumerable<string> EnumerateSourceFiles(string folder)
    {
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                yield return file;
            }

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (Path.GetFileName(child) is not ("obj" or "bin" or "node_modules"))
                {
                    pending.Push(child);
                }
            }
        }
    }
}
