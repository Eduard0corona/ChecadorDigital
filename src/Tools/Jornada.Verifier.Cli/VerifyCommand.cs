using System.Text;

namespace Jornada.Verifier.Cli;

/// <summary>
/// The command <c>jornada-verify</c> (BLK-F1-031 part 31b-1; ADR-IMP-012 points 10 and 14): it reads the arguments, the JWK Set and the package, runs
/// <see cref="PackageVerifierV1"/> without network and writes the report, in text (es-MX) or with <c>--json</c> its canonical bytes and a line feed,
/// the same bytes as <c>python3 -I jornada_ledger_ref.py verify --json</c> but for <c>tool</c>.
/// </summary>
/// <remarks>
/// Exit codes: the one of the report (0 intact, 1 mismatch, 3 incomplete); 2 for usage, a JWK Set that cannot be read or is not valid, and a package
/// path that does not exist, a file that cannot be opened or a folder that cannot be listed; 1 without a report for a file that is not a ZIP that can
/// be read; 3 for <c>--online</c> until part 31h. An entry that cannot be read inside the package is a finding of the report. Messages go to the
/// standard error, in es-MX; nothing is written to the standard output unless there is a report, a version or the help.
/// </remarks>
internal static class VerifyCommand
{
    /// <summary>Exit code of usage and of a path that cannot be read (ADR-IMP-012 point 10).</summary>
    internal const int UsageExitCode = 2;

    private const string JwksResource = "Jornada.Verifier.Cli.jwks.json";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>The version of the CLI: <c>major.minor.build</c> of its assembly.</summary>
    internal static string Version { get; } = typeof(VerifyCommand).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>The <c>tool</c> of its reports: <c>jornada-verify/{version}</c>.</summary>
    internal static string Tool { get; } = "jornada-verify/" + Version;

    /// <summary>Runs the command and gives its exit code.</summary>
    /// <param name="arguments">The arguments, without the name of the command.</param>
    /// <param name="output">The standard output: the report, the version or the help.</param>
    /// <param name="error">The standard error: why there is no report, in es-MX.</param>
    internal static int Run(IReadOnlyList<string> arguments, Stream output, Stream error)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        var (line, problem) = CommandLine.Parse(arguments);
        if (line is null)
        {
            Write(error, $"jornada-verify: {problem}\n\n{CommandLine.Usage}\n");
            return UsageExitCode;
        }

        if (line.Help)
        {
            Write(output, CommandLine.Usage + "\n");
            return 0;
        }

        if (line.Version)
        {
            Write(output, $"jornada-verify {Version} ({VerifyReportV1.Specification})\n");
            return 0;
        }

        if (line.Online)
        {
            // SUPUESTO 45 of the plan: until part 31h nothing is verified, so no report can be taken for the verification in line.
            Write(error, "jornada-verify: --online aún no está disponible; sin --online la verificación se hace sin red.\n");
            return VerifyReportV1.IncompleteExitCode;
        }

        var (jwks, jwksProblem) = ReadJwks(line.Jwks);
        if (jwks is null)
        {
            Write(error, $"jornada-verify: {jwksProblem}\n");
            return UsageExitCode;
        }

        var package = line.Package!;
        VerifyReportV1 report;
        if (Directory.Exists(package))
        {
            PackageSource source;
            try
            {
                source = PackageSource.FromDirectory(package);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Write(error, "jornada-verify: no se pudo leer la carpeta del paquete o una carpeta dentro de ella.\n");
                return UsageExitCode;
            }

            report = Verify(source, jwks);
        }
        else if (File.Exists(package))
        {
            FileStream archive;
            try
            {
                archive = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.RandomAccess);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Write(error, "jornada-verify: no se pudo abrir el paquete.\n");
                return UsageExitCode;
            }

            using (archive)
            {
                PackageSource source;
                try
                {
                    source = PackageSource.FromZip(archive);
                }
                catch (Exception exception) when (exception is InvalidDataException or IOException)
                {
                    // ADR-IMP-012 point 10: not the signed package, so a mismatch; there is no report, since there are no entries to report on.
                    Write(error, "jornada-verify: el archivo no es un ZIP que se pueda leer; no es un paquete probatorio íntegro.\n");
                    return VerifyReportV1.MismatchExitCode;
                }

                report = Verify(source, jwks);
            }
        }
        else
        {
            Write(error, "jornada-verify: el paquete no existe: no hay un archivo ni una carpeta en esa ruta.\n");
            return UsageExitCode;
        }

        if (line.Json)
        {
            output.Write(report.Canonicalize());
            output.WriteByte((byte)'\n');
            output.Flush();
        }
        else
        {
            Write(output, ReportText.Write(report, line.Jwks is not null));
        }

        return report.ExitCode;
    }

    /// <summary>The JWK Set of <c>--jwks</c>, or the one embedded in the CLI; or the reason in es-MX it cannot be used.</summary>
    internal static (JwksV1? Jwks, string? Problem) ReadJwks(string? path)
    {
        if (path is null)
        {
            return (Embedded(), null);
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return (null, "no se pudo leer el archivo de --jwks.");
        }

        var reading = JwksV1.Read(bytes);
        return reading.Jwks is { } jwks ? (jwks, null) : (null, $"el archivo de --jwks no es un JWKS válido ({reading.Error}).");
    }

    /// <summary>The JWK Set embedded in the CLI (empty until the keys of production are published: SUPUESTO 5 of the plan).</summary>
    internal static JwksV1 Embedded()
    {
        using var stream = typeof(VerifyCommand).Assembly.GetManifestResourceStream(JwksResource)
            ?? throw new InvalidOperationException("The CLI has no embedded JWK Set.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return JwksV1.Read(copy.ToArray()).Jwks ?? throw new InvalidOperationException("The embedded JWK Set is not valid.");
    }

    private static VerifyReportV1 Verify(PackageSource source, JwksV1 jwks) =>
        PackageVerifierV1.Verify(source, jwks, new PackageVerifierOptions { Tool = Tool });

    private static void Write(Stream stream, string text)
    {
        stream.Write(Utf8.GetBytes(text));
        stream.Flush();
    }
}
