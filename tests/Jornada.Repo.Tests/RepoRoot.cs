namespace Jornada.Repo.Tests;

/// <summary>
/// Locates the repository root by walking up from the test binaries until <c>Jornada.slnx</c> is found.
/// Never uses absolute paths, so the tests behave the same on a laptop and on a CI runner.
/// </summary>
internal static class RepoRoot
{
    private const string SolutionFileName = "Jornada.slnx";

    private static readonly Lazy<string> Located = new(Locate);

    /// <summary>Absolute path of the repository root.</summary>
    public static string Directory => Located.Value;

    /// <summary>Absolute path of a file or folder given relative to the repository root.</summary>
    public static string PathOf(params string[] relativeSegments) =>
        Path.Combine([Directory, .. relativeSegments]);

    private static string Locate()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, SolutionFileName)))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException(
            $"No se encontró {SolutionFileName} subiendo desde {AppContext.BaseDirectory}. "
            + "Las pruebas deben ejecutarse desde un clon completo del repositorio.");
    }
}
