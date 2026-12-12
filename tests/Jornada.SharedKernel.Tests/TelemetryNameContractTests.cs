using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Jornada.SharedKernel.Telemetry;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// PRV-002 / SEC-047 / TST-076, review finding V3-PRIV 5 (round 4): the NAME of a span (<c>JornadaSpans.Start</c>) and the name of a tag (<c>JornadaSpans.WithTag</c>) are the one thing that the
/// pipeline cannot filter or check, so the only control is that they are never built at run time, and that control is <c>[ConstantExpected]</c> (the analyzer CA1857 is an error: the
/// repository compiles with warnings as errors). Nothing demanded the attribute: removing it from either parameter failed no test and no rule. These tests demand it, by reflection on the whole public
/// API of the namespace and by compiling a caller that builds a name from data.
/// </summary>
public sealed class TelemetryNameContractTests
{
    private const string ConstantExpected = "System.Diagnostics.CodeAnalysis.ConstantExpectedAttribute";

    /// <summary>
    /// The string parameters of the public API of <c>Jornada.SharedKernel.Telemetry</c> that are NOT names that reach a span, a tag or an instrument, each with its reason. Every other string
    /// parameter must be <c>[ConstantExpected]</c>: a new public method with a name parameter fails the test until it has the attribute or a reviewer lists it here.
    /// </summary>
    private static readonly (string Parameter, string Reason)[] ReviewedStringParameters =
    [
        ("JornadaTelemetry.IsValidTagValue(tagName)", "Only compared with the closed list of names (the host pipeline calls it with the name of whatever tag a span carries): it never reaches a span, a tag or an instrument."),
        ("JornadaSpans.WithTag(value)", "The VALUE of an allowed tag: shape-checked for the closed-value tags and free text of the emitter for the others (see the remarks of JornadaTelemetry); never a name."),
    ];

    private static IEnumerable<(string Id, Type Type, MethodBase Method, ParameterInfo Parameter)> StringParametersOfThePublicApi()
    {
        var types = typeof(JornadaSpans).Assembly.GetTypes().Where(type => type.Namespace == "Jornada.SharedKernel.Telemetry" && (type.IsPublic || type.IsNestedPublic));
        foreach (var type in types)
        {
            var members = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Cast<MethodBase>()
                .Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
            foreach (var method in members)
            {
                foreach (var parameter in method.GetParameters().Where(parameter => parameter.ParameterType == typeof(string)))
                {
                    yield return ($"{type.Name}.{method.Name}({parameter.Name})", type, method, parameter);
                }
            }
        }
    }

    private static bool IsConstantExpected(ParameterInfo parameter) =>
        parameter.CustomAttributes.Any(attribute => attribute.AttributeType.FullName == ConstantExpected);

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_EveryStringParameterOfTheTelemetryApiIsConstantExpectedOrReviewed()
    {
        var all = StringParametersOfThePublicApi().ToList();
        all.ShouldNotBeEmpty("the reflection found no string parameter: the namespace moved");

        // The two that this finding is about, by name, so that the failure says which control was removed.
        Of(all, "JornadaSpans.Start(name)").ShouldBeTrue("[ConstantExpected] on the name of JornadaSpans.Start is the only control on the name of a span (the pipeline cannot filter it): CA1857 makes the build fail when it is built from data");
        Of(all, "JornadaSpans.WithTag(tagName)").ShouldBeTrue("[ConstantExpected] on the tag name of JornadaSpans.WithTag is the control on the name of a tag that is outside the closed list");

        var reviewed = ReviewedStringParameters.Select(item => item.Parameter).ToList();
        ReviewedStringParameters.ShouldAllBe(item => item.Reason.Length > 40, "each review says why the parameter is not a name");
        reviewed.Except(all.Select(item => item.Id)).ShouldBeEmpty("a reviewed parameter that no method has any more: remove it from the list");

        var unprotected = all.Where(item => !IsConstantExpected(item.Parameter) && !reviewed.Contains(item.Id)).Select(item => item.Id).ToList();
        unprotected.ShouldBeEmpty("string parameter of the public telemetry API that is neither [ConstantExpected] nor reviewed (does its text reach a span, a tag or an instrument?)");
    }

    private static bool Of(List<(string Id, Type Type, MethodBase Method, ParameterInfo Parameter)> all, string id) =>
        IsConstantExpected(all.Single(item => item.Id == id).Parameter);

    [Fact]
    [Trait("TST", "TST-076")]
    public void PRV_002_ANameBuiltAtRunTimeBreaksTheBuildOfTheCaller()
    {
        // The control behind the control: a project that references this assembly and is compiled with the analyzer. The first method of the caller uses constants (it must compile clean, so
        // the build is not failing for another reason); the second builds the name of a span and the name of a tag from data, as "punch " + employee.Email would: CA1857 must reject exactly those
        // two lines. It compiles in a temporary folder with the SDK that runs the tests (no package is added: a library with no PackageReference restores offline).
        var directory = Path.Combine(Path.GetTempPath(), "jornada-constant-expected-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var assembly = typeof(JornadaSpans).Assembly.Location;
            File.WriteAllText(
                Path.Combine(directory, "Caller.csproj"),
                $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Library</OutputType>
                    <TargetFramework>net10.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <AnalysisLevel>10.0</AnalysisLevel>
                    <AnalysisMode>Recommended</AnalysisMode>
                    <EnableNETAnalyzers>true</EnableNETAnalyzers>
                    <NuGetAudit>false</NuGetAudit>
                    <WarningsAsErrors>CA1857</WarningsAsErrors>
                  </PropertyGroup>
                  <ItemGroup>
                    <Reference Include="Jornada.SharedKernel"><HintPath>{{assembly}}</HintPath></Reference>
                  </ItemGroup>
                </Project>
                """);
            var source =
                """
                using System.Diagnostics;
                using Jornada.SharedKernel.Telemetry;

                namespace Probe;

                public static class Caller
                {
                    public static void Constants(Activity? span)
                    {
                        JornadaSpans.Start("punch.record");
                        span.WithTag("channel", "mobile");
                    }

                    public static void BuiltFromData(string email, Activity? span)
                    {
                        JornadaSpans.Start("punch " + email);
                        span.WithTag("status" + email, "mobile");
                    }
                }
                """;
            File.WriteAllText(Path.Combine(directory, "Caller.cs"), source);
            var linesBuiltFromData = source.Split('\n').Select((line, index) => (line, number: index + 1)).Where(item => item.line.Contains("+ email", StringComparison.Ordinal)).Select(item => item.number).ToList();
            linesBuiltFromData.Count.ShouldBe(2, "the probe has two names built from data");

            var output = Build(directory);

            var errors = output.Split('\n').Where(line => line.Contains(" error ", StringComparison.Ordinal)).ToList();
            var constantErrors = errors.Where(line => line.Contains("CA1857", StringComparison.Ordinal)).Select(line => line[..line.IndexOf(')', StringComparison.Ordinal)]).Distinct(StringComparer.Ordinal).ToList();
            constantErrors.Count.ShouldBe(2, $"CA1857 must reject the two names built from data and nothing else (the calls with constants compile clean):\n{output}");
            foreach (var number in linesBuiltFromData)
            {
                constantErrors.ShouldContain(error => error.Contains($"Caller.cs({number},", StringComparison.Ordinal), $"CA1857 did not reject the name built from data at line {number}:\n{output}");
            }

            errors.ShouldAllBe(line => line.Contains("CA1857", StringComparison.Ordinal), $"the build failed for a reason that is not the names:\n{output}");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Runs <c>dotnet build</c> in <paramref name="directory"/> with the SDK of the machine and returns what it printed (standard output and error).</summary>
    private static string Build(string directory)
    {
        var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "dotnet.exe" : "dotnet"));
        if (!File.Exists(dotnet))
        {
            dotnet = "dotnet"; // not an installation layout we know: the one on the PATH
        }

        var start = new ProcessStartInfo(dotnet)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "build", "--nologo", "-nodeReuse:false", "-p:UseSharedCompilation=false", "-v:minimal" })
        {
            start.ArgumentList.Add(argument);
        }

        // The tests run inside a `dotnet test`: its MSBuild settings must not leak into this unrelated build.
        foreach (var name in start.Environment.Keys.Where(name => name.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase) || name.StartsWith("MSBuild", StringComparison.Ordinal)).ToList())
        {
            start.Environment.Remove(name);
        }

        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("dotnet build of the CA1857 control took more than 3 minutes");
        }

        return standardOutput.GetAwaiter().GetResult() + standardError.GetAwaiter().GetResult();
    }
}
