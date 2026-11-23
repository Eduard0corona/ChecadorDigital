namespace Jornada.Api.Tests;

/// <summary>Finds the repository root (the folder that holds Jornada.slnx) from the test output folder.</summary>
internal static class RepoRoot
{
    internal static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Jornada.slnx was not found above the test output folder.");
    }
}
