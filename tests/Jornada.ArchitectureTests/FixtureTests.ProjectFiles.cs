using System.Text.Json;
using System.Xml.Linq;
using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// Rules 1 and 6 at the level of the project file (ronda 3, V2-ARCH 0): the text of a <c>.csproj</c> is read as literal <c>ProjectReference Include</c> items, and a
/// wildcard, an <c>&lt;Import&gt;</c> or a <c>Directory.Build.props</c> add references that no literal item shows. The rules fail closed on what they cannot read and
/// read what MSBuild resolved (<c>obj/project.assets.json</c>).
/// </summary>
public partial class FixtureTests
{
    [Fact]
    public void R1_reports_a_project_reference_behind_a_wildcard_by_what_it_is_and_by_what_msbuild_resolved()
    {
        var subject = Fixtures.Subject(Fixtures.R1Wildcard);

        // The blind spot is real: the text has no project name, the compiler elided the unused references, so neither the assembly nor the types show them.
        RepoFiles.ProjectReferencesOf(RepoFiles.FindProject(Fixtures.R1Wildcard)!).ShouldBe(["*", "*"]);
        subject.Assemblies.Single().GetReferencedAssemblies().Select(r => r.Name).ShouldNotContain(Fixtures.Provider);
        ProjectAssets.ResolvedProjectReferences(RepoFiles.FindProject(Fixtures.R1Wildcard)!)!.ShouldBe([Fixtures.CleanContracts, Fixtures.Provider]);

        var violations = ArchitectureRules.ModuleBoundaries(subject);

        violations.ShouldReport("R1 [project file]", Fixtures.R1Wildcard, "<ProjectReference Include=\"..\\Jornada.Modules.FxProvider\\*.csproj\">", "wildcard");
        violations.ShouldReport("R1 [project file]", Fixtures.R1Wildcard, "<ProjectReference Include=\"..\\Jornada.Modules.FxClean.Contracts\\*.csproj\">", "write the literal path");
        violations.ShouldReport("R1 [resolved project reference]", Fixtures.R1Wildcard, $"references {Fixtures.Provider} (resolved by MSBuild", "internal project of module FxProvider");
        violations.ShouldNotReport($"references {Fixtures.CleanContracts}");
        violations.ShouldNotReport("[assembly reference]");
        violations.ShouldNotReport("[type dependency]");
        violations.ShouldNotReport("[build file]");
        violations.Count.ShouldBe(3, "two wildcards (one report each) and the one internal project they resolve to; the contracts are allowed by rule 1");
    }

    [Fact]
    public void R1_reports_a_project_reference_that_an_imported_props_file_declares_and_the_import_itself()
    {
        var subject = Fixtures.Subject(Fixtures.R1Import);

        // The project file has no ProjectReference at all: the references are in the imported file and only MSBuild's evaluation shows them.
        RepoFiles.ProjectReferencesOf(RepoFiles.FindProject(Fixtures.R1Import)!).ShouldBeEmpty();
        ProjectAssets.ResolvedProjectReferences(RepoFiles.FindProject(Fixtures.R1Import)!)!.ShouldBe([Fixtures.CleanContracts, Fixtures.Provider]);

        var violations = ArchitectureRules.ModuleBoundaries(subject);

        violations.ShouldReport("R1 [project file]", Fixtures.R1Import, "has <Import Project=\"references.props\">", "imports nothing");
        violations.ShouldReport("R1 [resolved project reference]", Fixtures.R1Import, $"references {Fixtures.Provider} (resolved by MSBuild", "internal project of module FxProvider");
        violations.ShouldNotReport("wildcard");
        violations.ShouldNotReport("[assembly reference]");
        violations.ShouldNotReport("[type dependency]");
        violations.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_reports_the_contracts_edge_that_a_wildcard_or_an_import_hides_and_the_blind_spot_itself()
    {
        var table = new ContractWhitelist();

        var wildcard = ArchitectureRules.ContractGraph(Fixtures.Subject(Fixtures.R1Wildcard), table);
        wildcard.ShouldReport("module FxR1Wildcard references FxClean.Contracts", "does not allow", $"resolved project reference of {Fixtures.R1Wildcard}");
        wildcard.ShouldReport("R6 the project file of", Fixtures.R1Wildcard, "wildcard", "cannot be compared with the table of 05 §3.4");

        var imported = ArchitectureRules.ContractGraph(Fixtures.Subject(Fixtures.R1Import), table);
        imported.ShouldReport("module FxR1Import references FxClean.Contracts", "does not allow", $"resolved project reference of {Fixtures.R1Import}");
        imported.ShouldReport("R6 the project file of", Fixtures.R1Import, "has <Import Project=\"references.props\">");

        // The edge is allowed by a table that lists it, and the blind spot is still reported (the rules do not accept what they cannot read).
        var allowed = ArchitectureRules.ContractGraph(Fixtures.Subject(Fixtures.R1Wildcard), new ContractWhitelist().Core("FxR1Wildcard", "FxClean"));
        allowed.ShouldNotReport("does not allow");
        allowed.ShouldReport("R6 the project file of", "wildcard");
    }

    [Fact]
    public void R1_reports_a_wildcard_a_property_and_an_item_list_in_include_but_not_a_literal_path()
    {
        var project = Project(
            """
            <ProjectReference Include="..\..\Organization\*\*.csproj" />
            <ProjectReference Include="..\Jornada.Modules.Organization.Contract?\Jornada.Modules.Organization.Contracts.csproj" />
            <ProjectReference Include="$(OrganizationProject)" />
            <ProjectReference Include="@(ExtraProjects)" />
            <ProjectReference Include="..\X\%(Filename).csproj" />
            <ProjectReference Include="..\Jornada.Modules.Organization.Contracts\Jornada.Modules.Organization.Contracts.csproj; ..\*\Jornada.Modules.Platform.csproj" />
            """);

        var violations = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Scheduling", project);

        violations.ShouldReport("R1 [project file]", "Include=\"..\\..\\Organization\\*\\*.csproj\"", "wildcard, property or item reference");
        violations.ShouldReport("R1 [project file]", "Contract?\\Jornada.Modules.Organization.Contracts.csproj\"");
        violations.ShouldReport("R1 [project file]", "Include=\"$(OrganizationProject)\"");
        violations.ShouldReport("R1 [project file]", "Include=\"@(ExtraProjects)\"");
        violations.ShouldReport("R1 [project file]", "Include=\"..\\X\\%(Filename).csproj\"");
        violations.ShouldReport("R1 [project file]", "Include=\"..\\*\\Jornada.Modules.Platform.csproj\"");

        // The wildcard in the last one still names the project, which is the internal project of another module: the text-level rule reports that too.
        violations.ShouldReport("R1 [project reference]", "references Jornada.Modules.Platform:", "internal project of module Platform");

        // The literal item of the allowed contracts, in the same list as a wildcard, is read as its own item and is not reported.
        violations.ShouldNotReport("Include=\"..\\Jornada.Modules.Organization.Contracts\\Jornada.Modules.Organization.Contracts.csproj\"");
        violations.Count(v => v.Contains("R1 [project file]", StringComparison.Ordinal)).ShouldBe(6);
        violations.Count(v => v.Contains("R1 [project reference]", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void R1_reports_every_import_and_every_sdk_other_than_microsoft_net_sdk_in_a_module_project_file()
    {
        var withImports = XDocument.Parse(
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <Import Project="extra.props" />
              <ImportGroup><Import Project="$(MSBuildThisFileDirectory)more.targets" /></ImportGroup>
              <Import Project="Sdk.props" Sdk="Some.Custom.Sdk/1.0.0" />
            </Project>
            """);
        var withSdks = XDocument.Parse(
            """
            <Project Sdk="Microsoft.NET.Sdk.Web;Another.Sdk/2.0">
              <Sdk Name="Third.Sdk" />
            </Project>
            """);
        var clean = XDocument.Parse("""<Project Sdk="Microsoft.NET.Sdk/10.0.100"><PropertyGroup><IsPackable>false</IsPackable></PropertyGroup></Project>""");

        var imports = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Scheduling", withImports);
        imports.ShouldReport("R1 [project file]", "has <Import Project=\"extra.props\">", "imports nothing");
        imports.ShouldReport("has <Import Project=\"$(MSBuildThisFileDirectory)more.targets\">");
        imports.ShouldReport("has <Import Project=\"Sdk.props\">");
        imports.ShouldReport("uses the SDK 'Some.Custom.Sdk'", "bundle of imported props and targets", "only Microsoft.NET.Sdk");
        imports.Count.ShouldBe(4);

        var sdks = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Scheduling.Contracts", withSdks);
        sdks.ShouldReport("uses the SDK 'Microsoft.NET.Sdk.Web'");
        sdks.ShouldReport("uses the SDK 'Another.Sdk'");
        sdks.ShouldReport("uses the SDK 'Third.Sdk'");
        sdks.Count.ShouldBe(3);

        ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Scheduling", clean).ShouldBeNone("a module project file with the allowed SDK, a version and nothing imported");
    }

    [Fact]
    public void R1_accepts_the_project_files_and_the_resolved_references_of_the_clean_fixtures()
    {
        // No false positives: a literal project reference, the allowed SDK and no import (the shape of every real module, which the real-solution tests cover).
        foreach (var name in new[] { Fixtures.Clean, Fixtures.CleanContracts, Fixtures.Provider, Fixtures.ProviderContracts })
        {
            ArchitectureRules.ProjectFileBlindSpots(XDocument.Load(RepoFiles.FindProject(name)!)).ShouldBeEmpty($"the project file of {name}");
        }

        ArchitectureRules.ModuleBoundaries(Fixtures.Subject(Fixtures.Clean, Fixtures.CleanContracts)).ShouldBeNone("Rule 1 on the clean fixture, with the resolved references");
    }

    [Fact]
    public void R1_reports_the_references_msbuild_resolved_with_the_same_table_as_the_text()
    {
        var violations = ArchitectureRules.ModuleBoundariesOfResolvedReferences(
            "Jornada.Modules.TimeTracking",
            ["Jornada.SharedKernel", "Jornada.Application", "Jornada.Modules.Organization.Contracts", "Jornada.Modules.Organization", "Jornada.ServiceDefaults", "Some.Package.Project"]);

        violations.ShouldReport("R1 [resolved project reference]", "references Jornada.Modules.Organization (resolved by MSBuild", "internal project of module Organization");
        violations.ShouldReport("references Jornada.ServiceDefaults", "only SharedKernel, Application, Infrastructure and *.Contracts");
        violations.Count.ShouldBe(2, "the building blocks, the contracts of another module and a name that is not a Jornada project are allowed");
        ArchitectureRules.ModuleBoundariesOfResolvedReferences("Jornada.Api", ["Jornada.Modules.Organization"]).ShouldBeNone("a host may reference modules (05 §3.4)");
    }

    [Fact]
    public void R1_and_R6_fail_closed_for_a_module_whose_project_was_not_restored_instead_of_skipping_it()
    {
        // The resolver finds no restore output (a project that was never restored): the rules cannot read what MSBuild resolved and say so; they do not skip.
        static IReadOnlyList<string>? NotRestored(string projectPath) => null;
        var subject = Fixtures.Subject(Fixtures.Clean, Fixtures.CleanContracts);

        var r1 = ArchitectureRules.ModuleBoundaries(subject, NotRestored);
        r1.ShouldReport("R1 [resolved project reference]", Fixtures.Clean, "has no obj/project.assets.json", "the rule fails closed", "dotnet restore");
        r1.ShouldReport("R1 [resolved project reference]", Fixtures.CleanContracts, "has no obj/project.assets.json");
        r1.Count.ShouldBe(2);

        var r6 = ArchitectureRules.ContractGraph(subject, new ContractWhitelist().Core("FxClean", "FxProvider"), NotRestored);
        r6.ShouldReport("R6 [resolved project reference]", Fixtures.Clean, "has no obj/project.assets.json", "the rule fails closed");
        r6.ShouldReport("R6 [resolved project reference]", Fixtures.CleanContracts, "has no obj/project.assets.json");

        // A project that has a restore output reads it: here it is missing only for a project that was copied without obj/.
        var directory = Path.Combine(Path.GetTempPath(), "jornada-arch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var projectPath = Path.Combine(directory, "Jornada.Modules.FxNotRestored.csproj");
            File.WriteAllText(projectPath, "<Project Sdk=\"Microsoft.NET.Sdk\" />");

            ProjectAssets.ResolvedProjectReferences(projectPath).ShouldBeNull();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void R1_and_R6_read_the_references_from_the_resolver_they_are_given_so_a_wildcard_is_judged_by_its_target()
    {
        // A module that references nothing (the raw SQL fixture), with a resolver that says what MSBuild would resolve for a wildcard: the contracts of another module.
        static IReadOnlyList<string>? ResolvesToContracts(string projectPath) => ["Jornada.SharedKernel", "Jornada.Modules.FxProvider.Contracts"];
        var subject = Fixtures.Subject(Fixtures.R5Violator);

        ArchitectureRules.ModuleBoundaries(subject, ResolvesToContracts).ShouldBeNone("Rule 1: building blocks and contracts are allowed");
        var violations = ArchitectureRules.ContractGraph(subject, new ContractWhitelist(), ResolvesToContracts);

        violations.ShouldReport("module FxR5Violator references FxProvider.Contracts", "does not allow", "resolved project reference of Jornada.Modules.FxR5Violator");
        ArchitectureRules.ContractGraph(subject, new ContractWhitelist().Core("FxR5Violator", "FxProvider"), ResolvesToContracts).ShouldBeNone("Rule 6 when the table allows the edge");
    }

    [Fact]
    public void R1_reads_the_direct_project_references_of_a_restore_output_whatever_the_separators_and_target_frameworks()
    {
        using var assets = JsonDocument.Parse(
            """
            {
              "version": 3,
              "libraries": { "Jornada.Transitive/1.0.0": { "type": "project", "path": "../x/Jornada.Transitive.csproj" } },
              "project": {
                "restore": {
                  "frameworks": {
                    "net10.0": {
                      "projectReferences": {
                        "/repo/src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj": { "projectPath": "/repo/src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj" },
                        "C:\\repo\\src\\Modules\\Organization\\Jornada.Modules.Organization\\Jornada.Modules.Organization.csproj": { "projectPath": "C:\\repo\\x.csproj" }
                      }
                    },
                    "net9.0": {
                      "projectReferences": { "/repo/src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj": { } }
                    },
                    "net8.0": { "targetAlias": "net8.0" }
                  }
                }
              }
            }
            """);
        using var empty = JsonDocument.Parse("""{ "version": 3, "project": { "restore": { "projectName": "X" } } }""");

        ProjectAssets.ProjectReferencesOf(assets).ShouldBe(["Jornada.Modules.Organization", "Jornada.SharedKernel"]);
        ProjectAssets.ProjectReferencesOf(empty).ShouldBeEmpty();
    }

    [Fact]
    public void R1_reports_props_and_targets_files_under_the_modules_directory_and_the_ones_that_would_replace_the_root_build_props()
    {
        var files = new[]
        {
            EmptyMsbuild("Directory.Build.props"),
            EmptyMsbuild("Directory.Packages.props"),
            EmptyMsbuild("src/Modules/Organization/Jornada.Modules.Organization/Jornada.Modules.Organization.csproj"),
            EmptyMsbuild("src/Modules/Directory.Build.props"),
            EmptyMsbuild("src/Modules/Organization/shared.targets"),
            EmptyMsbuild("src/Modules/Organization/Jornada.Modules.Organization/Extra.PROPS"),
            EmptyMsbuild("src/Directory.Build.targets"),
            EmptyMsbuild("src/Directory.Packages.props"),
            EmptyMsbuild("src/Hosts/Directory.Build.props"),
            EmptyMsbuild("src/Hosts/Jornada.Api/Jornada.Api.csproj"),
            EmptyMsbuild("tests/Directory.Build.props"),
        };

        var violations = ArchitectureRules.ModuleBuildFiles(files, "src/Modules/");

        violations.ShouldReport("R1 [build file]", "src/Modules/Directory.Build.props", "props or targets file under src/Modules/");
        violations.ShouldReport("src/Modules/Organization/shared.targets", "under src/Modules/");
        violations.ShouldReport("src/Modules/Organization/Jornada.Modules.Organization/Extra.PROPS", "under src/Modules/");
        violations.ShouldReport("src/Directory.Build.targets", "sits between src/Modules/ and the repository root", "replaces the Directory.Build.props of the root");
        violations.ShouldReport("src/Directory.Packages.props", "sits between src/Modules/ and the repository root");
        violations.ShouldNotReport("Jornada.Modules.Organization.csproj");
        violations.ShouldNotReport("src/Hosts");
        violations.ShouldNotReport("tests/Directory.Build.props");
        violations.ShouldNotReport("R1 [build file] Directory.Build.props ");
        violations.ShouldNotReport("R1 [build file] Directory.Packages.props ");
        violations.Count.ShouldBe(5, "three under the modules directory (any name, any case of the extension) and the two that sit between it and the root");
    }

    [Fact]
    public void R1_reports_the_props_file_that_a_module_fixture_imports_and_nothing_at_the_repository_root()
    {
        var folder = "tests/ArchitectureFixtures/Jornada.Modules.FxR1Import/";

        var violations = ArchitectureRules.ModuleBuildFiles(RepoFiles.MsBuild, folder);

        violations.ShouldReport("R1 [build file]", $"{folder}references.props", $"under {folder}");
        violations.Count.ShouldBe(1, "the Directory.Build.props and Directory.Packages.props of the root are the shared settings and are not reported");
        RepoFiles.MsBuild.Select(f => f.RelativePath).ShouldContain("Directory.Build.props");
    }

    private static MsBuildFile EmptyMsbuild(string path) => new(path, XDocument.Parse("<Project />"));
}
