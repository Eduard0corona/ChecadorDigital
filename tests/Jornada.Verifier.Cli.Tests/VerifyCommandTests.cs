using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Verifier.Cli.Tests;

/// <summary>
/// The command <c>jornada-verify</c> over a package (BLK-F1-031 part 31b-1; ADR-IMP-012 point 10): the report with <c>--json</c> is the one of the golden
/// vectors but for <c>tool</c>, from a ZIP and from a folder; the exit codes of the plan (the same as the command <c>verify</c> of the reference verifier):
/// a JWK Set that does not exist or is not valid is 2, a package that does not exist or cannot be opened is 2, a file that is not a ZIP is 1 without a
/// report, an entry that cannot be read inside the package is a finding (<see cref="ZipRuleTests"/>); and the embedded JWK Set, empty until production.
/// </summary>
public sealed class VerifyCommandTests
{
    private static readonly JsonObject Intact = Vectors.Case("intact, with the published keys");

    [Fact]
    public void The_report_of_an_intact_ZIP_is_the_one_of_the_vectors_with_the_tool_of_the_CLI_and_exit_code_3()
    {
        using var folder = new TempFolder();
        var package = folder.Write("paquete.zip", Vectors.Zip(Vectors.Entries(Intact)));
        var jwks = folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks("published")));

        var (code, output, error) = Cli.Run(package, "--json", "--jwks", jwks);

        (code, error).ShouldBe((3, string.Empty));
        Cli.Text(output).ShouldBe(Vectors.Report(Intact, VerifyCommand.Tool) + "\n");
        Cli.Text(output).ShouldContain($"\"tool\":\"jornada-verify/{VerifyCommand.Version}\"");
    }

    [Fact]
    public void The_report_of_the_intact_package_in_a_folder_is_the_same()
    {
        using var folder = new TempFolder();
        foreach (var (path, content) in Vectors.Entries(Intact))
        {
            folder.Write("paquete/" + path, content);
        }

        var jwks = folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks("published")));

        var (code, output, error) = Cli.Run("--jwks", jwks, "--json", folder.Combine("paquete"));

        (code, error).ShouldBe((3, string.Empty));
        Cli.Text(output).ShouldBe(Vectors.Report(Intact, VerifyCommand.Tool) + "\n");
    }

    [Fact]
    public void Without_jwks_the_embedded_key_set_is_used_and_it_is_empty_until_production_so_the_signature_is_not_evaluated()
    {
        VerifyCommand.Embedded().Kids.ShouldBeEmpty("the embedded JWK Set is empty until the keys of production are published (SUPUESTO 5 of the plan)");
        using var folder = new TempFolder();
        var package = folder.Write("paquete.zip", Vectors.Zip(Vectors.Entries(Intact)));

        var (code, output, error) = Cli.Run(package, "--json");

        (code, error).ShouldBe((3, string.Empty));
        Cli.Text(output).ShouldBe(Vectors.Report(Vectors.Case("intact, with an empty key set"), VerifyCommand.Tool) + "\n");
    }

    [Fact]
    public void A_mismatch_is_exit_code_1_with_its_report()
    {
        var vector = Vectors.Case("one byte of marcajes.csv changed (TST-045)");
        using var folder = new TempFolder();
        var package = folder.Write("paquete.zip", Vectors.Zip(Vectors.Entries(vector)));
        var jwks = folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks("published")));

        var (code, output, error) = Cli.Run(package, "--jwks", jwks, "--json");

        (code, error).ShouldBe((1, string.Empty));
        Cli.Text(output).ShouldBe(Vectors.Report(vector, VerifyCommand.Tool) + "\n");
    }

    [Fact]
    public void A_key_set_that_cannot_be_read_or_is_not_valid_is_exit_code_2_without_a_report()
    {
        using var folder = new TempFolder();
        var package = folder.Write("paquete.zip", Vectors.Zip(Vectors.Entries(Intact)));
        foreach (var (jwks, message) in new[]
        {
            (folder.Combine("no-existe.json"), "no se pudo leer el archivo de --jwks"),
            (folder.Combine(), "no se pudo leer el archivo de --jwks"),
            (folder.Write("vacio.json", []), "no es un JWKS válido (InvalidJson)"),
            (folder.Write("otro.json", "{}"u8.ToArray()), "no es un JWKS válido (Malformed)"),
            (folder.Write("doble.json", Encoding.UTF8.GetBytes(DuplicateKid())), "no es un JWKS válido (DuplicateKid)"),
        })
        {
            var (code, output, error) = Cli.Run(package, "--jwks", jwks);

            (code, output.Length).ShouldBe((2, 0), jwks);
            error.ShouldContain(message, Case.Sensitive, jwks);
        }
    }

    [Fact]
    public void A_package_that_does_not_exist_is_exit_code_2_with_or_without_jwks()
    {
        using var folder = new TempFolder();
        var jwks = folder.Write("jwks.json", Encoding.UTF8.GetBytes(Vectors.Jwks("published")));
        foreach (var arguments in new[] { new[] { folder.Combine("no-existe.zip") }, [folder.Combine("no-existe.zip"), "--jwks", jwks] })
        {
            var (code, output, error) = Cli.Run(arguments);

            (code, output.Length).ShouldBe((2, 0));
            error.ShouldContain("el paquete no existe");
        }
    }

    [Fact]
    public void A_package_that_cannot_be_opened_is_exit_code_2()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix permissions.");
            return;
        }

        using var folder = new TempFolder();
        var package = folder.Write("paquete.zip", Vectors.Zip(Vectors.Entries(Intact)));
        File.SetUnixFileMode(package, UnixFileMode.None);
        if (CanRead(package))
        {
            Assert.Skip("This user reads files without permission (root).");
        }

        var (code, output, error) = Cli.Run(package);

        (code, output.Length).ShouldBe((2, 0));
        error.ShouldContain("no se pudo abrir el paquete");
    }

    [Theory]
    [InlineData(new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x20, 0x6E, 0x6F })]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x7B, 0x7D })]
    public void A_file_that_is_not_a_ZIP_is_exit_code_1_without_a_report(byte[] content)
    {
        using var folder = new TempFolder();
        var package = folder.Write("danado.zip", content);

        foreach (var arguments in new[] { new[] { package }, [package, "--json"] })
        {
            var (code, output, error) = Cli.Run(arguments);

            (code, output.Length).ShouldBe((1, 0));
            error.ShouldContain("el archivo no es un ZIP que se pueda leer");
        }
    }

    [Fact]
    public void The_ZIP_of_the_vectors_cut_in_half_is_not_a_ZIP()
    {
        using var folder = new TempFolder();
        var zip = Vectors.Zip(Vectors.Entries(Intact));
        var package = folder.Write("cortado.zip", zip[..(zip.Length / 2)]);

        Cli.Run(package).Code.ShouldBe(1);
    }

    private static bool CanRead(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string DuplicateKid()
    {
        var jwks = JsonNode.Parse(Vectors.Jwks("published"))!.AsObject();
        var first = jwks["keys"]!.AsArray()[0]!.DeepClone();
        jwks["keys"]!.AsArray().Add(first);
        return jwks.ToJsonString();
    }
}
