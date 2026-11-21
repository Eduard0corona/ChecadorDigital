using System.Xml.Linq;
using Shouldly;

namespace Jornada.Repo.Tests;

/// <summary>Package policy of 05 §3.4 rule 4: central versions only, no banned packages, nothing "just in case".</summary>
public class PackagePolicyTests
{
    [Fact]
    public void Directory_packages_props_enables_central_package_management()
    {
        var packages = MsBuildXml.Load(RepoRoot.PathOf("Directory.Packages.props"));

        MsBuildXml.FirstValue(packages, "ManagePackageVersionsCentrally").ShouldBe("true");
    }

    [Fact]
    public void Directory_packages_props_has_no_banned_packages()
    {
        var packages = MsBuildXml.Load(RepoRoot.PathOf("Directory.Packages.props"));

        BannedPackagePolicy.FindBanned(packages).ShouldBeEmpty(
            "Directory.Packages.props contiene paquetes prohibidos por 05 §3.4 regla 4 "
            + "(MediatR, MassTransit, AutoMapper, FluentAssertions; Polly solo como dependencia transitiva); agregarlos exige un ADR");
    }

    [Fact]
    public void Project_and_props_files_have_no_banned_package_references()
    {
        var offenders = new List<string>();
        var files = BuildFilesUnderRepo().ToList();
        files.Select(f => Path.GetRelativePath(RepoRoot.Directory, f).Replace('\\', '/'))
            .ShouldContain("tests/Jornada.Repo.Tests/Jornada.Repo.Tests.csproj", "el recorrido no encontró los proyectos: la prueba no revisaría nada");
        foreach (var path in files)
        {
            var banned = BannedPackagePolicy.FindBanned(MsBuildXml.Load(path));
            offenders.AddRange(banned.Select(id => $"{Path.GetRelativePath(RepoRoot.Directory, path)}: {id}"));
        }

        offenders.ShouldBeEmpty("hay referencias a paquetes prohibidos por 05 §3.4 regla 4");
    }

    [Fact]
    public void Banned_package_detector_flags_every_family_in_a_central_versions_file()
    {
        var packages = XDocument.Parse(
            """
            <Project>
              <ItemGroup>
                <PackageVersion Include="MediatR" Version="1.0.0" />
                <PackageVersion Include="MassTransit.RabbitMQ" Version="1.0.0" />
                <PackageVersion Include="AutoMapper" Version="1.0.0" />
                <PackageVersion Include="FluentAssertions" Version="1.0.0" />
                <GlobalPackageReference Include="mediatr.extensions.microsoft.dependencyinjection" Version="1.0.0" />
                <GlobalPackageReference Include="Polly" Version="1.0.0" />
                <PackageReference Update="AutoMapper.Extensions.Microsoft.DependencyInjection" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """);

        BannedPackagePolicy.FindBanned(packages).ShouldBe(
            [
                "MediatR",
                "MassTransit.RabbitMQ",
                "AutoMapper",
                "FluentAssertions",
                "mediatr.extensions.microsoft.dependencyinjection",
                "Polly",
                "AutoMapper.Extensions.Microsoft.DependencyInjection",
            ]);
    }

    [Fact]
    public void Banned_package_detector_flags_direct_polly_references_in_a_project_file()
    {
        var project = XDocument.Parse(
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Polly" />
                <PackageReference Include="Polly.Core" />
                <PackageReference Include="Microsoft.Extensions.Http.Polly" />
                <PackageReference Include="Microsoft.Extensions.Http.Resilience" />
              </ItemGroup>
            </Project>
            """);

        BannedPackagePolicy.FindBanned(project).ShouldBe(["Polly", "Polly.Core", "Microsoft.Extensions.Http.Polly"]);
    }

    [Fact]
    public void Banned_package_detector_accepts_allowed_packages_lookalike_names_and_transitive_polly_pins()
    {
        var packages = XDocument.Parse(
            """
            <Project>
              <ItemGroup>
                <PackageVersion Include="xunit.v3" Version="1.0.0" />
                <PackageVersion Include="Shouldly" Version="1.0.0" />
                <PackageVersion Include="Microsoft.Extensions.Http.Resilience" Version="1.0.0" />
                <PackageVersion Include="Mapster" Version="1.0.0" />
                <PackageVersion Include="PollyLookalike" Version="1.0.0" />
                <PackageVersion Include="Polly.Core" Version="1.0.0" />
              </ItemGroup>
            </Project>
            """);

        BannedPackagePolicy.FindBanned(packages).ShouldBeEmpty();
    }

    [Fact]
    public void Banned_package_detector_flags_semicolon_lists_and_ignores_element_name_casing()
    {
        var project = XDocument.Parse(
            """
            <Project>
              <ItemGroup>
                <PackageReference Include="Shouldly;MediatR" />
                <packagereference Include="Polly" />
                <PACKAGEVERSION Update="xunit.v3; AutoMapper" />
              </ItemGroup>
            </Project>
            """);

        BannedPackagePolicy.FindBanned(project).ShouldBe(["MediatR", "Polly", "AutoMapper"]);
    }

    private static IEnumerable<string> BuildFilesUnderRepo()
    {
        foreach (var root in new[] { "src", "tests" })
        {
            var folder = RepoRoot.PathOf(root);
            if (!Directory.Exists(folder))
            {
                continue;
            }

            var files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
                .Where(f => !IsBuildOutput(f));
            foreach (var file in files)
            {
                yield return file;
            }
        }

        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets" })
        {
            var path = RepoRoot.PathOf(name);
            if (File.Exists(path))
            {
                yield return path;
            }
        }
    }

    private static bool IsBuildOutput(string path)
    {
        // Solo cuentan las carpetas dentro del repositorio: clonarlo en ~/bin/... no debe descartar todo.
        var parts = Path.GetRelativePath(RepoRoot.Directory, path).Split(Path.DirectorySeparatorChar);
        return parts.Contains("obj") || parts.Contains("bin") || parts.Contains("node_modules");
    }
}
