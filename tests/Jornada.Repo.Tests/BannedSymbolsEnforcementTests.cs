using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Shouldly;

namespace Jornada.Repo.Tests;

/// <summary>
/// Proof by effect of ADR-015 (no wall-clock APIs; AI-01 §4 invariant 8). Every C# project of the repository is compiled
/// with one extra file that reads <c>DateTime.Now/UtcNow/Today</c> and <c>DateTimeOffset.Now/UtcNow</c>, and every one of
/// those reads must fail the compilation with RS0030, in <c>Debug</c> and in <c>Release</c> (the configuration CI builds),
/// so a condition on <c>$(Configuration)</c> is evaluated as in the real build.
/// What it covers, because the build itself is the check with each project's own evaluation: NoWarn, WarningsNotAsErrors,
/// RunAnalyzers/RunAnalyzersDuringBuild=false, removing BannedSymbols.txt from AdditionalFiles, a .globalconfig, and any
/// .editorconfig in the project folder or above it (the probe file is written in <c>obj/Rs0030ProbeSource/</c>, inside the
/// project folder and outside the default globs).
/// It also reads the compiler's SARIF log of the project under test and fails on any RS0030 diagnostic that a suppression
/// in source silenced, in any file of the project: <c>#pragma warning disable</c>, <c>SuppressMessage</c> or
/// <c>UnconditionalSuppressMessage</c> written in any syntax (raw or escaped literals, aliases, comments between the
/// arguments...). The compiler decides what is suppressed, so no C# is parsed with regular expressions here.
/// What it does not cover, and the static checks of <see cref="BannedSymbolsTests"/> do: an .editorconfig that only
/// applies to a subfolder of a project (<c>root = true</c> outside the repository root) with severity <c>none</c>, where
/// the compiler does not even compute the diagnostic.
/// The project files are not modified: the probe is injected with <c>CustomAfterMicrosoftCommonTargets</c> only into the
/// project under test, the outputs go to <c>bin/Rs0030Probe/&lt;cfg&gt;</c> and <c>obj/Rs0030Probe/&lt;cfg&gt;</c> (same restore,
/// nothing of the normal build is touched) and the probe file is deleted after each build. Requires a prior
/// <c>dotnet restore</c> (CI and <c>dotnet test</c> already do it).
/// </summary>
public class BannedSymbolsEnforcementTests
{
    private const string ProbeFileName = "Rs0030Probe.cs";

    // Release es la configuración del CI (ci-backend.yml); Debug, la de un `dotnet build` local.
    private static readonly string[] Configurations = ["Debug", "Release"];

    private static readonly string[] ProbedSymbols =
        ["DateTime.Now", "DateTime.UtcNow", "DateTime.Today", "DateTimeOffset.Now", "DateTimeOffset.UtcNow"];

    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task Every_csharp_project_fails_to_compile_when_it_reads_the_wall_clock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var projects = RepoBuildFiles.All()
            .Where(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath)
            .Order(StringComparer.Ordinal)
            .ToList();
        projects.ShouldNotBeEmpty("no se encontraron proyectos C#: la prueba no comprobaría nada");

        var probeDirectory = Directory.CreateTempSubdirectory("jornada-rs0030-");
        try
        {
            var (source, symbolLines) = ProbeSource();
            var probeTargets = Path.Combine(probeDirectory.FullName, "Rs0030Probe.targets");
            await File.WriteAllTextAsync(probeTargets, ProbeTargets, cancellationToken);

            var failures = new List<string>();
            foreach (var project in projects)
            {
                // Dentro de la carpeta del proyecto: el .editorconfig se resuelve por la ruta del archivo fuente.
                var probeSourceDirectory = Path.Combine(Path.GetDirectoryName(project)!, "obj", "Rs0030ProbeSource");
                var probeFile = Path.Combine(probeSourceDirectory, ProbeFileName);
                Directory.CreateDirectory(probeSourceDirectory);
                await File.WriteAllTextAsync(probeFile, source, cancellationToken);
                try
                {
                    foreach (var configuration in Configurations)
                    {
                        var errorLog = Path.Combine(
                            probeDirectory.FullName, $"{Path.GetFileNameWithoutExtension(project)}-{configuration}.sarif");
                        var (exitCode, output) = await BuildWithProbeAsync(
                            project, configuration, probeTargets, probeFile, errorLog, cancellationToken);
                        var relative = Path.GetRelativePath(RepoRoot.Directory, project);
                        failures.AddRange(SuppressedRs0030(errorLog).Select(s => $"{relative} ({configuration}): {s}"));
                        var missing = symbolLines
                            .Where(pair => !ReportsRs0030At(output, pair.Line))
                            .Select(pair => pair.Symbol)
                            .ToList();
                        if (exitCode == 0 || missing.Count > 0)
                        {
                            failures.Add(
                                $"{relative} ({configuration}): compiló (código {exitCode}) sin error RS0030 para "
                                + $"{string.Join(", ", missing)}.\n" + Tail(output, 40));
                        }
                    }
                }
                finally
                {
                    Directory.Delete(probeSourceDirectory, recursive: true);
                }
            }

            failures.ShouldBeEmpty(
                "algún proyecto puede leer el reloj del sistema: RS0030 (BannedSymbols.txt, ADR-015) está apagado o degradado");
        }
        finally
        {
            probeDirectory.Delete(recursive: true);
        }
    }

    private static (string Source, List<(string Symbol, int Line)> SymbolLines) ProbeSource()
    {
        var lines = new List<string>
        {
            "namespace Jornada.Rs0030Probe;",
            string.Empty,
            "internal static class Rs0030Probe",
            "{",
            "    internal static object[] Read() =>",
            "    [",
        };
        var symbolLines = new List<(string Symbol, int Line)>();
        foreach (var symbol in ProbedSymbols)
        {
            lines.Add($"        System.{symbol},");
            symbolLines.Add((symbol, lines.Count));
        }

        lines.Add("    ];");
        lines.Add("}");
        return (string.Join('\n', lines) + "\n", symbolLines);
    }

    private const string ProbeTargets =
        """
        <Project>
          <!-- Solo en el proyecto bajo prueba; sus ProjectReference compilan sin la sonda. -->
          <ItemGroup Condition="'$(MSBuildProjectFullPath)' == '$(JornadaRs0030ProbeProject)'">
            <Compile Include="$(JornadaRs0030ProbeFile)" />
          </ItemGroup>
          <!-- Registro SARIF del compilador, solo del proyecto bajo prueba: incluye los diagnósticos suprimidos en el
               código (#pragma, SuppressMessage en cualquier sintaxis o alias) marcados en "suppressions". -->
          <PropertyGroup Condition="'$(MSBuildProjectFullPath)' == '$(JornadaRs0030ProbeProject)'">
            <ErrorLog>$(JornadaRs0030ProbeErrorLog),version=2.1</ErrorLog>
          </PropertyGroup>
        </Project>
        """;

    /// <summary>
    /// RS0030 diagnostics that the compiler computed but that a suppression in source silenced (<c>#pragma warning
    /// disable</c>, <c>SuppressMessage</c>/<c>UnconditionalSuppressMessage</c> in any syntax, through an alias...), read
    /// from the compiler's SARIF log. A missing log fails closed.
    /// </summary>
    private static List<string> SuppressedRs0030(string errorLog)
    {
        if (!File.Exists(errorLog))
        {
            return ["el compilador no escribió el registro SARIF: no se pueden verificar las supresiones de RS0030"];
        }

        using var sarif = JsonDocument.Parse(File.ReadAllText(errorLog));
        var found = new List<string>();
        foreach (var run in sarif.RootElement.GetProperty("runs").EnumerateArray())
        {
            if (!run.TryGetProperty("results", out var results))
            {
                continue;
            }

            foreach (var result in results.EnumerateArray())
            {
                var isRs0030 = result.TryGetProperty("ruleId", out var ruleId) && ruleId.GetString() == "RS0030";
                var isSuppressed = result.TryGetProperty("suppressions", out var suppressions) && suppressions.GetArrayLength() > 0;
                if (isRs0030 && isSuppressed)
                {
                    found.Add($"RS0030 suprimido en el código ({Describe(suppressions)}) en {Where(result)}");
                }
            }
        }

        return found;
    }

    private static string Describe(JsonElement suppressions) =>
        string.Join(", ", suppressions.EnumerateArray().Select(s =>
            s.TryGetProperty("properties", out var props) && props.TryGetProperty("suppressionType", out var type)
                ? type.GetString()
                : s.TryGetProperty("kind", out var kind) ? kind.GetString() : "supresión"));

    private static string Where(JsonElement result)
    {
        if (!result.TryGetProperty("locations", out var locations) || locations.GetArrayLength() == 0)
        {
            return "ubicación desconocida";
        }

        var physical = locations[0].GetProperty("physicalLocation");
        var uri = physical.GetProperty("artifactLocation").GetProperty("uri").GetString() ?? string.Empty;
        var path = Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile ? parsed.LocalPath : uri;
        var line = physical.TryGetProperty("region", out var region) && region.TryGetProperty("startLine", out var start)
            ? start.GetInt32()
            : 0;
        return $"{Path.GetRelativePath(RepoRoot.Directory, path)}:{line}";
    }

    private static bool ReportsRs0030At(string output, int line) =>
        output.Split('\n').Any(text =>
            text.Contains($"{ProbeFileName}({line},", StringComparison.Ordinal)
            && text.Contains("error RS0030", StringComparison.Ordinal));

    private static async Task<(int ExitCode, string Output)> BuildWithProbeAsync(
        string project,
        string configuration,
        string probeTargets,
        string probeFile,
        string errorLog,
        CancellationToken cancellationToken)
    {
        var dotnetHost = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        var startInfo = new ProcessStartInfo(File.Exists(dotnetHost) ? dotnetHost : "dotnet")
        {
            WorkingDirectory = RepoRoot.Directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[]
                 {
                     "build", project, "--no-restore", "--disable-build-servers", "-nologo", "-v:q",
                     // Configuración real (para que cuenten las condiciones por $(Configuration)) con salidas aparte:
                     // como propiedades globales tienen prioridad sobre las de la SDK y reutilizan el mismo restore.
                     "-c", configuration,
                     $"-p:OutputPath=bin/Rs0030Probe/{configuration}/",
                     $"-p:IntermediateOutputPath=obj/Rs0030Probe/{configuration}/",
                     $"-p:CustomAfterMicrosoftCommonTargets={probeTargets}",
                     $"-p:JornadaRs0030ProbeProject={project}",
                     $"-p:JornadaRs0030ProbeFile={probeFile}",
                     $"-p:JornadaRs0030ProbeErrorLog={errorLog}",
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        // El proceso de pruebas puede heredar variables de MSBuild del `dotnet test` que lo lanzó; el build de la sonda
        // debe evaluarse como un build normal desde la raíz del repositorio (global.json).
        foreach (var key in startInfo.Environment.Keys.Where(k => k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            startInfo.Environment.Remove(key);
        }

        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(BuildTimeout);
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("no se pudo iniciar `dotnet build`");
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var output = new StringBuilder().Append(await stdout).Append('\n').Append(await stderr).ToString();
            return (process.ExitCode, output.Replace("\r", string.Empty, StringComparison.Ordinal));
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static string Tail(string output, int lines)
    {
        var all = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return string.Join('\n', all.Skip(Math.Max(0, all.Length - lines)));
    }
}
