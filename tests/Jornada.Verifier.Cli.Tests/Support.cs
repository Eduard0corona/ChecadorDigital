using System.Buffers.Text;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace Jornada.Verifier.Cli.Tests;

/// <summary>The CLI run in process, with its standard output and error.</summary>
internal static class Cli
{
    internal static (int Code, byte[] Output, string Error) Run(params string[] arguments)
    {
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        var code = VerifyCommand.Run(arguments, output, error);
        return (code, output.ToArray(), Encoding.UTF8.GetString(error.ToArray()));
    }

    internal static string Text(byte[] output) => Encoding.UTF8.GetString(output);
}

/// <summary>A folder of its own under the temporary folder, deleted with everything in it (folders without permissions included).</summary>
internal sealed class TempFolder : IDisposable
{
    internal TempFolder() => Path = Directory.CreateTempSubdirectory("jornada-cli-").FullName;

    internal string Path { get; }

    internal string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    internal string Write(string relative, byte[] content)
    {
        var target = Combine([.. relative.Split('/')]);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, content);
        return target;
    }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            foreach (var folder in Directory.EnumerateDirectories(Path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true }))
            {
                if (new DirectoryInfo(folder).LinkTarget is null)
                {
                    File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }
        }

        Directory.Delete(Path, recursive: true);
    }
}

/// <summary>The golden vectors of <c>verify-v1</c> (<c>tests/Jornada.Verifier.Tests/vectors/verify-v1/verify.json</c>, linked into the output).</summary>
internal static class Vectors
{
    private static readonly Lazy<JsonObject> Loaded = new(static () =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", "verify-v1", "verify.json")))!.AsObject());

    internal static JsonObject All => Loaded.Value;

    internal static string Tool => All["tool"]!.GetValue<string>();

    internal static JsonArray Cases => All["cases"]!.AsArray();

    internal static JsonObject Case(string name) => Cases.Single(vector => vector!["name"]!.GetValue<string>() == name)!.AsObject();

    internal static string Jwks(string name) => All["jwks"]![name]!.GetValue<string>();

    /// <summary>A case of <c>packages.json</c>, over the golden packages of the real writer (BLK-F1-031 part 31b-2).</summary>
    internal static JsonObject PackageCase(string name) => PackageCases.Value["cases"]!.AsArray()
        .Single(vector => vector!["name"]!.GetValue<string>() == name)!.AsObject();

    private static readonly Lazy<JsonObject> PackageCases = new(static () =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", "verify-v1", "packages.json")))!.AsObject());

    /// <summary>The entries of a case, as <c>VerifyVectors.Entries</c> of Jornada.Verifier.Tests gives them.</summary>
    internal static List<(string Path, byte[] Content)> Entries(JsonObject vector)
    {
        var removed = Strings(vector["remove"]!).ToHashSet(StringComparer.Ordinal);
        var replaced = Pairs(vector["replace"]!).ToDictionary(static entry => entry.Path, static entry => entry.Content, StringComparer.Ordinal);
        return
        [
            .. Pairs(All["package"]!)
                .Where(entry => !removed.Contains(entry.Path))
                .Select(entry => replaced.TryGetValue(entry.Path, out var content) ? (entry.Path, content) : entry),
            .. Pairs(vector["add"]!),
        ];
    }

    /// <summary>The report a case expects, with the <c>tool</c> of the CLI.</summary>
    internal static string Report(JsonObject vector, string tool)
    {
        var report = JsonNode.Parse(vector["expected"]!["report"]!.GetValue<string>())!.AsObject();
        report["tool"] = tool;
        return Encoding.UTF8.GetString(Jcs.Canonicalize(report));
    }

    /// <summary>A ZIP of the entries written by .NET (<see cref="ZipArchive"/>), as an exporter would.</summary>
    internal static byte[] Zip(IEnumerable<(string Path, byte[] Content)> entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                using var stream = archive.CreateEntry(path, CompressionLevel.Optimal).Open();
                stream.Write(content);
            }
        }

        return buffer.ToArray();
    }

    private static List<string> Strings(JsonNode list) => [.. list.AsArray().Select(static item => item!.GetValue<string>())];

    private static List<(string Path, byte[] Content)> Pairs(JsonNode list) =>
        [.. list.AsArray().Select(static entry => (entry![0]!.GetValue<string>(), Base64Url.DecodeFromChars(entry[1]!.GetValue<string>())))];
}

/// <summary>The reference verifier in Python (<c>jornada_ledger_ref.py</c>), run as a process with <c>python3 -I</c>.</summary>
internal static class Python
{
    internal const string Tool = "jornada_ledger_ref.py";

    internal static string Script { get; } = Path.Combine(RepoRoot(), "tests", "Jornada.Verifier.Tests", "python", "jornada_ledger_ref.py");

    /// <summary>Skips the test without <c>python3</c> on a developer machine; in CI (<c>CI=true</c>) its absence fails the test.</summary>
    internal static void RequireIt()
    {
        if (Run(["-I", "-c", "import sys; sys.exit(0 if sys.version_info >= (3, 10) else 1)"]).Code == 0)
        {
            return;
        }

        if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail("python3 (3.10 or later) is not on the PATH: CI runs the reference verifier (ci-backend.yml installs it).");
        }

        Assert.Skip("python3 (3.10 or later) is not on the PATH.");
    }

    /// <summary><c>python3 -I jornada_ledger_ref.py verify ...</c>: its exit code, standard output and standard error.</summary>
    internal static (int Code, byte[] Output, string Error) Verify(params string[] arguments) => Run(["-I", Script, "verify", .. arguments]);

    internal static (int Code, byte[] Output, string Error) Run(IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo("python3")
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
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("python3 did not start.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (-1, [], "python3 is not on the PATH.");
        }

        using (process)
        {
            using var output = new MemoryStream();
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
            var error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            copy.GetAwaiter().GetResult();
            return (process.ExitCode, output.ToArray(), error.GetAwaiter().GetResult());
        }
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
}

/// <summary>A named pipe of Unix (<c>mkfifo</c>): it has the attributes of a file and opening it for reading waits for a writer.</summary>
internal static class Fifo
{
    /// <summary>Creates the pipe in the folder; skips the test where there is no <c>mkfifo</c> (Windows).</summary>
    internal static async Task<string> CreateAsync(TempFolder folder, string name)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Named pipes of Unix (mkfifo).");
        }

        var path = folder.Combine(name);
        var start = new ProcessStartInfo("mkfifo") { UseShellExecute = false };
        start.ArgumentList.Add(path);
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("mkfifo did not start.");
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
            if (process.ExitCode != 0)
            {
                Assert.Skip("mkfifo could not create the pipe.");
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Skip("mkfifo is not on the PATH.");
        }

        return path;
    }

    /// <summary>Opens the pipe to write: it opens when a reader opens it (or one waits already).</summary>
    internal static FileStream Writer(string path) => new(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0);
}
