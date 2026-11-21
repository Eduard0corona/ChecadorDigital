using System.Text.Json;
using Shouldly;

namespace Jornada.Repo.Tests;

/// <summary>Guards the build baseline described in 05 §3.3: Directory.Build.props, global.json and nuget.config.</summary>
public class BuildBaselineTests
{
    [Fact]
    public void Directory_build_props_pins_net10_csharp14_nullable_and_warnings_as_errors()
    {
        var props = MsBuildXml.Load(RepoRoot.PathOf("Directory.Build.props"));

        MsBuildXml.FirstValue(props, "TargetFramework").ShouldBe("net10.0");
        MsBuildXml.FirstValue(props, "LangVersion").ShouldBe("14");
        MsBuildXml.FirstValue(props, "Nullable").ShouldBe("enable");
        MsBuildXml.FirstValue(props, "TreatWarningsAsErrors").ShouldBe("true");
    }

    [Fact]
    public void Directory_build_props_enables_analyzers_and_code_style_enforcement()
    {
        var props = MsBuildXml.Load(RepoRoot.PathOf("Directory.Build.props"));

        MsBuildXml.FirstValue(props, "EnforceCodeStyleInBuild").ShouldBe("true");
        MsBuildXml.FirstValue(props, "AnalysisLevel").ShouldNotBeNullOrWhiteSpace();
        MsBuildXml.FirstValue(props, "AnalysisMode").ShouldNotBeNullOrWhiteSpace();
        MsBuildXml.FirstValue(props, "Deterministic").ShouldBe("true");
    }

    [Fact]
    public void Global_json_pins_dotnet_10_sdk_and_microsoft_testing_platform_runner()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(RepoRoot.PathOf("global.json")));
        var root = json.RootElement;

        var sdkVersion = root.GetProperty("sdk").GetProperty("version").GetString();
        sdkVersion.ShouldNotBeNull();
        sdkVersion.ShouldStartWith("10.0.", Case.Sensitive, "global.json debe fijar el SDK de .NET 10");
        Version.TryParse(sdkVersion, out _).ShouldBeTrue("la versión del SDK debe ser estable (sin sufijo de preliminar)");

        root.GetProperty("sdk").GetProperty("allowPrerelease").GetBoolean().ShouldBeFalse();
        root.GetProperty("test").GetProperty("runner").GetString().ShouldBe("Microsoft.Testing.Platform");
    }

    [Fact]
    public void Nuget_config_has_a_single_source_with_package_source_mapping()
    {
        var config = MsBuildXml.Load(RepoRoot.PathOf("nuget.config"));

        var packageSources = MsBuildXml.Elements(config, "packageSources").ToList();
        packageSources.Count.ShouldBe(1);
        packageSources[0].Elements().Select(e => e.Name.LocalName).First()
            .ShouldBe("clear", "<clear /> debe ir primero para descartar fuentes heredadas de otros nuget.config");

        var sources = packageSources[0].Elements().Where(e => e.Name.LocalName == "add").ToList();
        sources.Count.ShouldBe(1, "solo se admite nuget.org como fuente de paquetes");
        ((string?)sources[0].Attribute("key")).ShouldBe("nuget.org");
        ((string?)sources[0].Attribute("value")).ShouldBe("https://api.nuget.org/v3/index.json");

        MsBuildXml.Elements(config, "packageSourceMapping").ShouldNotBeEmpty("falta package source mapping");
    }
}
