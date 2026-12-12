using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Cli.Tests;

/// <summary>
/// TST-045 (part C, without network) at the level of the commands (BLK-F1-031 part 31b-1): <c>jornada-verify --json</c> in process and
/// <c>python3 -I jornada_ledger_ref.py verify --json</c> as a process give the same exit code and the same bytes but for <c>tool</c>, over ZIPs written
/// by .NET, over the folder, over packages with entries that cannot be read and over the ZIPs of the rules; and the reader of the CLI gives, on the bytes
/// that Python writes for its own cases of the rules (<c>_zip_rule_cases</c>), exactly what Python expects of them. Without <c>python3</c> the tests are
/// skipped on a developer machine and fail in CI.
/// </summary>
public sealed class PythonParityTests
{
    private static readonly string[] Cases =
    [
        "intact, with the published keys",
        "intact, without keys: the signature is not evaluated",
        "intact, its entries in the reverse order",
        "one byte of marcajes.csv changed (TST-045)",
        "a file extra with an accent",
        "a listed file twice",
        "manifest.json twice",
        "signed with another key under the kid of v1",
        "an entry of A changed (seq 4), listed and signed: seen at the leaf of 2027-01-15 (TST-041)",
        "the anchor of 2027-01-16 rewritten with another audit head, the proof of its day not",
        "an empty package",
    ];

    public static TheoryData<string> Names => [.. Cases];

    public static TheoryData<string> GoldenPackages => ["tramos", "sin-prueba", "segunda-razon-social"];

    [Theory]
    [MemberData(nameof(GoldenPackages))]
    public void TST_045_the_CLI_and_the_reference_verifier_give_the_same_report_of_a_golden_package_of_the_real_writer(string name)
    {
        // BLK-F1-031 part 31b-2: the ZIP as the writer of Reporting wrote it (not written again by .NET), the report of its intact case in packages.json.
        var package = Path.Combine(AppContext.BaseDirectory, "vectors", "verify-v1", "packages", name + ".zip");
        using var folder = new TempFolder();
        var jwks = folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks("published")));
        var (code, output, error) = Cli.Run(package, "--json", "--jwks", jwks);
        var vector = Vectors.PackageCase($"{name}: intact, with the published keys");
        (code, error).ShouldBe((vector["expected"]!["exitCode"]!.GetValue<int>(), string.Empty));
        Cli.Text(output).ShouldBe(Vectors.Report(vector, VerifyCommand.Tool) + "\n");

        Python.RequireIt();
        Same([package, "--json", "--jwks", jwks]);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void TST_045_the_CLI_and_the_reference_verifier_give_the_same_report_of_a_ZIP_written_by_dotnet(string name)
    {
        Python.RequireIt();
        var vector = Vectors.Case(name);
        using var folder = new TempFolder();
        var package = folder.Write("paquete.zip", Vectors.Zip(Vectors.Entries(vector)));
        List<string> arguments = [package, "--json"];
        if (vector["jwks"]?.GetValue<string>() is { } keys)
        {
            arguments.AddRange(["--jwks", folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks(keys)))]);
        }

        Same(arguments);
        Cli.Run([.. arguments]).Code.ShouldBe(vector["expected"]!["exitCode"]!.GetValue<int>());
    }

    [Fact]
    public void TST_045_the_CLI_and_the_reference_verifier_give_the_same_report_of_the_folder_with_a_symbolic_link()
    {
        Python.RequireIt();
        using var folder = new TempFolder();
        foreach (var (path, content) in Vectors.Entries(Vectors.Case("intact, with the published keys")))
        {
            folder.Write("paquete/" + path, content);
        }

        folder.Write("paquete/.oculto/nota.txt", "x"u8.ToArray());
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(folder.Combine("paquete", "enlace.txt"), folder.Combine("paquete", "manifest.json"));
        }

        Same([folder.Combine("paquete"), "--json", "--jwks", folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks("published")))]);
    }

    [Fact]
    public void TST_045_the_CLI_and_the_reference_verifier_give_the_same_report_with_entries_that_cannot_be_read()
    {
        Python.RequireIt();
        var entries = Vectors.Entries(Vectors.Case("intact, with the published keys")).Select(static item => new ZipEntry(Encoding.UTF8.GetBytes(item.Path), item.Content) switch
        {
            { } entry when item.Path == "manifest.json" => entry with { Crc = ZipBuilder.Crc32(item.Content) ^ 1 },
            { } entry when item.Path.StartsWith("ledger/", StringComparison.Ordinal) => entry with { Flags = 1 },
            { } entry when item.Path.StartsWith("pruebas/", StringComparison.Ordinal) => entry with { Method = 12 },
            { } entry when item.Path == "datos/marcajes.csv" => entry with { Size = item.Content.Length + 1 },
            { } entry => entry,
        }).ToList();
        using var folder = new TempFolder();

        Same([folder.Write("paquete.zip", ZipBuilder.Build(entries)), "--json"]);
        Same([folder.Write("paquete64.zip", ZipBuilder.Build(entries, zip64: true)), "--json"]);
    }

    [Fact]
    public void TST_045_a_damaged_end_of_an_entry_is_counted_after_all_its_bytes_in_both()
    {
        // The error of a damaged end (a CRC-32 that does not match) comes in the read after the last byte, whatever the size of the reads: the
        // ledger file of A, with the size it lists, cannot be read (UnreadableEntry); the one of B, one line longer than it lists, is SizeMismatch in
        // step 1 for both implementations, although the step that reads it whole meets the error.
        Python.RequireIt();
        var ledgers = Vectors.Entries(Vectors.Case("intact, with the published keys")).Where(static item => item.Path.StartsWith("ledger/", StringComparison.Ordinal)).Select(static item => item.Path).Order(StringComparer.Ordinal).ToList();
        ledgers.Count.ShouldBeGreaterThanOrEqualTo(2);
        var entries = Vectors.Entries(Vectors.Case("intact, with the published keys")).Select(item => new ZipEntry(Encoding.UTF8.GetBytes(item.Path), item.Content) switch
        {
            { } entry when item.Path == ledgers[0] => entry with { Crc = ZipBuilder.Crc32(item.Content) ^ 1 },
            { } entry when item.Path == ledgers[1] => entry with { Data = [.. item.Content, .. item.Content.AsSpan(0, item.Content.AsSpan().IndexOf((byte)'\n') + 1)], Crc = 0 },
            { } entry => entry,
        }).ToList();
        using var folder = new TempFolder();
        var package = folder.Write("paquete.zip", ZipBuilder.Build(entries));

        Same([package, "--json"]);
        var files = JsonNode.Parse(Cli.Run(package, "--json").Output)!["steps"]![0]!["findings"]!.AsArray().Select(static item => item!.ToJsonString()).ToList();
        files.ShouldContain($$"""{"code":"UnreadableEntry","path":"{{ledgers[0]}}"}""");
        files.ShouldContain($$"""{"code":"SizeMismatch","path":"{{ledgers[1]}}"}""");
    }

    [Theory]
    [MemberData(nameof(ZipRuleNames))]
    public void TST_045_the_CLI_and_the_reference_verifier_agree_on_each_ZIP_of_the_rules(string name)
    {
        Python.RequireIt();
        using var folder = new TempFolder();
        var zip = ZipRuleTests.Cases().Single(item => item.Name == name).Zip;

        Same([folder.Write("caso.zip", zip), "--json"]);
    }

    public static TheoryData<string> ZipRuleNames => ZipRuleTests.Names;

    [Fact]
    public void The_reader_of_the_CLI_gives_on_the_bytes_of_the_rules_of_Python_what_Python_expects()
    {
        Python.RequireIt();
        const string export =
            """
            import base64, importlib.util, json, sys
            spec = importlib.util.spec_from_file_location("jornada_ledger_ref", sys.argv[1])
            ref = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(ref)
            def b64(data):
                return base64.b64encode(data).decode("ascii")
            print(json.dumps([
                [name, b64(data), None if expected is None else [[path, None if content is None else b64(content)] for path, content in expected]]
                for name, data, expected in ref._zip_rule_cases()
            ]))
            """;
        // -B: importing the module writes no __pycache__ next to it.
        var (code, output, error) = Python.Run(["-I", "-B", "-c", export, Python.Script]);
        code.ShouldBe(0, error);
        var cases = JsonNode.Parse(output)!.AsArray();

        cases.Select(static item => item![0]!.GetValue<string>()).ShouldBe(ZipRuleTests.Cases().Select(static item => item.Name), "the cases of C# and Python are the same, in the same order");
        foreach (var item in cases)
        {
            var name = item![0]!.GetValue<string>();
            var expected = item[2] is JsonArray entries
                ? string.Join("; ", entries.Select(static entry => $"{entry![0]!.GetValue<string>()} = {(entry[1] is null ? "unreadable" : Convert.ToHexString(Convert.FromBase64String(entry[1]!.GetValue<string>())))}"))
                : "not a ZIP";
            var found = ZipRuleTests.Read(Convert.FromBase64String(item[1]!.GetValue<string>())) is { } read
                ? string.Join("; ", read.Select(static entry => $"{entry.Path} = {(entry.Content is null ? "unreadable" : Convert.ToHexString(entry.Content))}"))
                : "not a ZIP";
            found.ShouldBe(expected, name);
        }
    }

    // Both commands over the same arguments: the same exit code, the same report but for "tool" (or no report from either), and an error message
    // exactly when there is no report.
    private static void Same(List<string> arguments)
    {
        var (code, output, error) = Cli.Run([.. arguments]);
        var python = Python.Verify([.. arguments]);
        var label = string.Join(' ', arguments.Select(Path.GetFileName));

        python.Code.ShouldBe(code, $"{label}: {python.Error}");
        Normalized(python.Output, Python.Tool).ShouldBe(Normalized(output, VerifyCommand.Tool), label);
        (python.Error.Length > 0).ShouldBe(error.Length > 0, label);
        (output.Length > 0).ShouldBe(error.Length == 0, label);
    }

    private static string Normalized(byte[] output, string tool)
    {
        if (output.Length == 0)
        {
            return string.Empty;
        }

        var text = Encoding.UTF8.GetString(output);
        var marker = $"\"tool\":\"{tool}\"";
        text.ShouldContain(marker);
        return text.Replace(marker, "\"tool\":\"*\"", StringComparison.Ordinal);
    }
}
