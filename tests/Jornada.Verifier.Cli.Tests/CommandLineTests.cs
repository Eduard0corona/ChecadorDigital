using System.Text;
using Shouldly;

namespace Jornada.Verifier.Cli.Tests;

/// <summary>
/// The arguments of <c>jornada-verify</c> (BLK-F1-031 part 31b-1): the options of the plan, each once and in any order, <c>--</c> before a package
/// whose name starts with <c>-</c>, <c>--version</c> and <c>--ayuda</c> alone; anything else is usage, exit code 2 with the usage in es-MX on the
/// standard error and nothing on the standard output.
/// </summary>
public sealed class CommandLineTests
{
    [Theory]
    [InlineData(new[] { "paquete.zip" }, "paquete.zip", false, null, false)]
    [InlineData(new[] { "--json", "paquete.zip" }, "paquete.zip", true, null, false)]
    [InlineData(new[] { "paquete.zip", "--jwks", "llaves.json", "--json" }, "paquete.zip", true, "llaves.json", false)]
    [InlineData(new[] { "--jwks", "-llaves.json", "paquete" }, "paquete", false, "-llaves.json", false)]
    [InlineData(new[] { "--json", "--", "-paquete.zip" }, "-paquete.zip", true, null, false)]
    [InlineData(new[] { "--", "--json" }, "--json", false, null, false)]
    [InlineData(new[] { "-" }, "-", false, null, false)]
    [InlineData(new[] { "--online", "paquete.zip" }, "paquete.zip", false, null, true)]
    public void A_command_line_of_the_plan_is_read(string[] arguments, string package, bool json, string? jwks, bool online)
    {
        var (line, error) = CommandLine.Parse(arguments);

        error.ShouldBeNull();
        line.ShouldNotBeNull();
        (line.Package, line.Json, line.Jwks, line.Online, line.Server, line.Version, line.Help).ShouldBe((package, json, jwks, online, null, false, false));
    }

    [Fact]
    public void The_server_goes_with_online_and_is_an_https_address()
    {
        var (line, _) = CommandLine.Parse(["paquete.zip", "--online", "--servidor", "https://verify.example/"]);

        line.ShouldNotBeNull().Server.ShouldBe(new Uri("https://verify.example/"));
    }

    [Theory]
    [InlineData(new[] { "--version" }, true, false)]
    [InlineData(new[] { "--ayuda" }, false, true)]
    public void Version_and_help_go_alone(string[] arguments, bool version, bool help)
    {
        var (line, error) = CommandLine.Parse(arguments);

        error.ShouldBeNull();
        (line!.Version, line.Help, line.Package).ShouldBe((version, help, null));
    }

    [Theory]
    [InlineData(new string[0], "falta el paquete")]
    [InlineData(new[] { "--json" }, "falta el paquete")]
    [InlineData(new[] { "a.zip", "b.zip" }, "más de un paquete")]
    [InlineData(new[] { "a.zip", "--", "b.zip" }, "más de un paquete")]
    [InlineData(new[] { "a.zip", "--otra" }, "opción desconocida: --otra")]
    [InlineData(new[] { "a.zip", "-j" }, "opción desconocida: -j")]
    [InlineData(new[] { "a.zip", "--JSON" }, "opción desconocida: --JSON")]
    [InlineData(new[] { "a.zip", "--jwks=llaves.json" }, "opción desconocida")]
    [InlineData(new[] { "a.zip", "--help" }, "opción desconocida: --help")]
    [InlineData(new[] { "a.zip", "--json", "--json" }, "--json va una sola vez")]
    [InlineData(new[] { "a.zip", "--jwks", "a", "--jwks", "b" }, "--jwks va una sola vez")]
    [InlineData(new[] { "a.zip", "--jwks" }, "falta el valor de --jwks")]
    [InlineData(new[] { "a.zip", "--online", "--servidor" }, "falta el valor de --servidor")]
    [InlineData(new[] { "a.zip", "--servidor", "https://verify.example/" }, "--servidor solo va con --online")]
    [InlineData(new[] { "a.zip", "--online", "--servidor", "http://verify.example/" }, "https://")]
    [InlineData(new[] { "a.zip", "--online", "--servidor", "verify.example" }, "https://")]
    [InlineData(new[] { "a.zip", "--online", "--servidor", "https://usuario:clave@verify.example/" }, "sin usuario")]
    [InlineData(new[] { "--version", "a.zip" }, "--version va sola")]
    [InlineData(new[] { "--ayuda", "--json" }, "--ayuda va sola")]
    [InlineData(new[] { "" }, "una ruta vacía")]
    [InlineData(new[] { "a.zip", "--jwks", "" }, "una ruta vacía")]
    public void Anything_else_is_usage_with_exit_code_2_and_the_usage_on_the_standard_error(string[] arguments, string message)
    {
        CommandLine.Parse(arguments).Error.ShouldNotBeNull().ShouldContain(message);

        var (code, output, error) = Cli.Run(arguments);

        (code, output.Length).ShouldBe((2, 0));
        error.ShouldStartWith("jornada-verify: ");
        error.ShouldContain(message);
        error.ShouldContain("Uso: jornada-verify <paquete.zip|carpeta> [--json] [--jwks archivo] [--online] [--servidor url]");
    }

    [Fact]
    public void An_unknown_option_is_shown_escaped_and_cut()
    {
        var (_, _, error) = Cli.Run("a.zip", "--\u001b[31mrojo" + new string('x', 100));

        error.ShouldContain("opción desconocida: --\\u{001B}[31mrojo");
        error.ShouldNotContain("\u001b");
        error.ShouldContain("x…");
    }

    [Fact]
    public void Help_and_version_go_to_the_standard_output_with_exit_code_0()
    {
        var help = Cli.Run("--ayuda");
        (help.Code, help.Error).ShouldBe((0, string.Empty));
        Cli.Text(help.Output).ShouldBe(CommandLine.Usage + "\n");
        foreach (var option in new[] { "--json", "--jwks archivo", "--online", "--servidor url", "--version", "--ayuda" })
        {
            Cli.Text(help.Output).ShouldContain(option);
        }

        var version = Cli.Run("--version");
        (version.Code, version.Error).ShouldBe((0, string.Empty));
        Cli.Text(version.Output).ShouldBe($"jornada-verify {VerifyCommand.Version} (jornada-verify-report/v1)\n");
        VerifyCommand.Tool.ShouldBe($"jornada-verify/{VerifyCommand.Version}");
        VerifyReportV1.IsTool(VerifyCommand.Tool).ShouldBeTrue();
    }

    [Fact]
    public void Online_answers_3_not_available_yet_without_reading_the_package()
    {
        // SUPUESTO 45 of the plan: until part 31h, --online verifies nothing, so not even a package that does not exist is read.
        foreach (var arguments in new[] { new[] { "--online", "no-existe.zip" }, ["no-existe.zip", "--online", "--json", "--servidor", "https://verify.example/"] })
        {
            var (code, output, error) = Cli.Run(arguments);

            (code, output.Length).ShouldBe((3, 0));
            error.ShouldContain("--online aún no está disponible");
        }
    }

    [Fact]
    public void The_usage_is_es_MX_text_in_UTF_8()
    {
        var (_, _, error) = Cli.Run();

        Encoding.UTF8.GetBytes(error).ShouldContain((byte)0xC3); // "ó" of "opción", "í" of "íntegro": UTF-8 on every system.
        error.ShouldContain("0 íntegro, 1 no coincide, 2 uso o una ruta que no se puede leer, 3 incompleto");
        error.ShouldNotContain("\r");
    }
}
