using System.Diagnostics;
using System.Text;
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
/// What it does not cover, and the static checks of <see cref="BannedSymbolsTests"/> do: <c>#pragma warning disable</c>
/// and <c>SuppressMessage</c> in another source file (they only affect that file), and an .editorconfig that only applies
/// to a subfolder of a project (<c>root = true</c> outside the repository root).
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
                        var (exitCode, output) =
                            await BuildWithProbeAsync(project, configuration, probeTargets, probeFile, cancellationToken);
                        var missing = symbolLines
                            .Where(pair => !ReportsRs0030At(output, pair.Line))
                            .Select(pair => pair.Symbol)
                            .ToList();
                        if (exitCode == 0 || missing.Count > 0)
                        {
                            var relative = Path.GetRelativePath(RepoRoot.Directory, project);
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
        </Project>
        """;

    private static bool ReportsRs0030At(string output, int line) =>
        output.Split('\n').Any(text =>
            text.Contains($"{ProbeFileName}({line},", StringComparison.Ordinal)
            && text.Contains("error RS0030", StringComparison.Ordinal));

    private static async Task<(int ExitCode, string Output)> BuildWithProbeAsync(
        string project, string configuration, string probeTargets, string probeFile, CancellationToken cancellationToken)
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
