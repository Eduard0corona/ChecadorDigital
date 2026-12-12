using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// <c>jornada-verify</c> and the reference verifier in Python run as processes, as a third party runs them (BLK-F1-031 part 31b-2; TST-045, TST-041). The
/// CLI is the one this project references: its <c>Jornada.Verifier.Cli.dll</c>, <c>.runtimeconfig.json</c> and <c>.deps.json</c> are copied to the output
/// of the tests, and the host <c>dotnet</c> that runs the tests runs it (<c>dotnet Jornada.Verifier.Cli.dll ...</c>), so no package and no tool install is
/// needed. Python runs with <c>-I</c>: without <c>python3</c> a developer machine skips the test, and CI (<c>CI=true</c>) fails it.
/// </summary>
internal static class VerifierProcesses
{
    private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(2);

    /// <summary><c>dotnet Jornada.Verifier.Cli.dll ...</c>: its exit code, standard output and standard error.</summary>
    public static Task<Run> CliAsync(params string[] arguments) =>
        RunAsync(DotnetHost(), [Path.Combine(AppContext.BaseDirectory, "Jornada.Verifier.Cli.dll"), .. arguments]);

    /// <summary><c>python3 -I jornada_ledger_ref.py verify ...</c>; skips the test without <c>python3</c> outside CI.</summary>
    public static async Task<Run> PythonVerifyAsync(params string[] arguments)
    {
        await RequirePythonAsync();
        return await RunAsync("python3", ["-I", Script, "verify", .. arguments]);
    }

    /// <summary>The same report from both, but for <c>tool</c>: the JSON of the CLI, parsed.</summary>
    public static JsonObject SameReport(Run cli, Run python)
    {
        (cli.Code, cli.Error).ShouldBe((python.Code, string.Empty), "the CLI writes no message when there is a report");
        python.Error.ShouldBeEmpty();
        var report = JsonNode.Parse(cli.Output).ShouldNotBeNull().AsObject();
        var reference = JsonNode.Parse(python.Output).ShouldNotBeNull().AsObject();
        report["tool"]!.GetValue<string>().ShouldStartWith("jornada-verify/");
        reference["tool"]!.GetValue<string>().ShouldBe("jornada_ledger_ref.py");
        report["tool"] = "*";
        reference["tool"] = "*";
        report.ToJsonString().ShouldBe(reference.ToJsonString(), "the CLI and the reference verifier give the same report but for tool");
        cli.Output.ShouldEndWith("\n");
        return report;
    }

    private static string Script { get; } = Path.Combine(RepoRoot(), "tests", "Jornada.Verifier.Tests", "python", "jornada_ledger_ref.py");

    // The host that runs the tests: the runtime is under <root>/shared/Microsoft.NETCore.App/<version>/, and dotnet is in <root>.
    private static string DotnetHost()
    {
        var root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        var host = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(host) ? host : "dotnet";
    }

    private static async Task RequirePythonAsync()
    {
        try
        {
            if ((await RunAsync("python3", ["-I", "-c", "import sys; sys.exit(0 if sys.version_info >= (3, 10) else 1)"])).Code == 0)
            {
                return;
            }
        }
        catch (Win32Exception)
        {
            // Not on the PATH.
        }

        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail("python3 (3.10 or later) is not on the PATH: CI runs the reference verifier (ci-backend.yml installs it).");
        }

        Assert.Skip("python3 (3.10 or later) is not on the PATH.");
    }

    private static async Task<Run> RunAsync(string program, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["PYTHONIOENCODING"] = "utf-8";
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{program} did not start.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(Deadline);
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output, deadline.Token);
        var error = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        await copy;
        return new Run(process.ExitCode, System.Text.Encoding.UTF8.GetString(output.ToArray()), await error);
    }

    private static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Jornada.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (Jornada.slnx) is not above the test output.");
    }

    /// <summary>What a process gave: its exit code, its standard output (UTF-8) and its standard error.</summary>
    internal sealed record Run(int Code, string Output, string Error);
}
