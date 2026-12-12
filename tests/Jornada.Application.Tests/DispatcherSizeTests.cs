using Shouldly;

namespace Jornada.Application.Tests;

/// <summary>
/// Guards the risk note of BLK-F0-003 (10 §3.1): the own dispatcher must stay around 150 lines, so that it never grows into a
/// MediatR clone. The decorators live in their own files.
/// </summary>
public class DispatcherSizeTests
{
    private const int MaxLines = 150;

    [Fact]
    public void The_dispatcher_source_stays_within_about_150_lines()
    {
        var path = Path.Combine(RepoRoot(), "src", "BuildingBlocks", "Jornada.Application", "Dispatcher.cs");

        var lines = File.ReadAllLines(path).Length;

        lines.ShouldBeLessThanOrEqualTo(MaxLines, "the dispatcher is meant to be small (05 §3.5); move behaviour into a decorator file instead of growing it");
        lines.ShouldBeGreaterThan(20, "the guard must be reading the real dispatcher");
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Jornada.slnx was not found above the test binaries.");
    }
}
