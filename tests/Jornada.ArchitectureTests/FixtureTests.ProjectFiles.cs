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
    public void R1_reports_a_file_item_that_brings_code_from_outside_the_folder_of_the_module_project()
    {
        // The code of another module linked into this assembly: no project reference, no assembly reference and no file in the folder of the project.
        var linked = XDocument.Parse(
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <Compile Include="..\..\Organization\Jornada.Modules.Organization\Domain\Employee.cs" Link="Domain\Employee.cs" />
                <compile include="/abs/path/Other.cs" />
                <None Include="$(SolutionDir)secrets.json" />
                <Content Include="Assets/**/*.json; ../Shared/x.json" />
                <Compile Include="Generated\**\*.cs" />
                <None Include="README.md" />
              </ItemGroup>
            </Project>
            """);

        var violations = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.TimeTracking", linked);

        violations.ShouldReport("R1 [project file]", "declares <Compile Include=\"..\\..\\Organization\\Jornada.Modules.Organization\\Domain\\Employee.cs\">", "includes only its own files");
        violations.ShouldReport("declares <compile Include=\"/abs/path/Other.cs\">");
        violations.ShouldReport("declares <None Include=\"$(SolutionDir)secrets.json\">");
        violations.ShouldReport("declares <Content Include=\"../Shared/x.json\">");

        // Files inside the folder of the project, wildcards included, are not reported.
        violations.ShouldNotReport("Generated");
        violations.ShouldNotReport("README.md");
        violations.ShouldNotReport("Assets/");
        violations.Count.ShouldBe(4);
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

        // A resolved PROJECT reference is first-party code whatever its name: one without the Jornada. prefix is judged like the rest (the metadata levels cannot tell a package from a project).
        violations.ShouldReport("references Some.Package.Project (resolved by MSBuild", "only SharedKernel, Application, Infrastructure and *.Contracts");
        violations.Count.ShouldBe(3, "the building blocks and the contracts of another module are allowed");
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
            ProjectAssets.ReadProjectReferences(projectPath).ShouldBeNull();

            // A restore output without the section reads as no references for the lenient read, and as nothing read for the strict one.
            Directory.CreateDirectory(Path.Combine(directory, "obj"));
            File.WriteAllText(Path.Combine(directory, "obj", "project.assets.json"), """{ "version": 3, "project": { "restore": { "projectName": "X" } } }""");
            ProjectAssets.ResolvedProjectReferences(projectPath).ShouldNotBeNull().ShouldBeEmpty();
            ProjectAssets.ReadProjectReferences(projectPath).ShouldBeNull();
            File.WriteAllText(Path.Combine(directory, "obj", "project.assets.json"), """{ "project": { "restore": { "frameworks": { "net10.0": { "projectReferences": { } } } } } }""");
            ProjectAssets.ReadProjectReferences(projectPath).ShouldNotBeNull().ShouldBeEmpty();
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
                        "C:\\repo\\src\\Modules\\Organization\\Jornada.Modules.Organization\\Jornada.Modules.Organization.csproj": { "projectPath": "C:\\repo\\x.csproj" },
                        "/repo/tools/Jornada.SharedKernel/Jornada.SharedKernel.csproj": { }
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

        // The names are distinct (two projects with the same file name in different folders give one name), and the paths keep both: a name does not say where the project is.
        ProjectAssets.ProjectReferencesOf(assets).ShouldBe(["Jornada.Modules.Organization", "Jornada.SharedKernel"]);
        ProjectAssets.ProjectReferencePathsOf(assets).ShouldBe(
            [
                "/repo/src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj",
                "/repo/tools/Jornada.SharedKernel/Jornada.SharedKernel.csproj",
                "C:/repo/src/Modules/Organization/Jornada.Modules.Organization/Jornada.Modules.Organization.csproj",
            ]);
        ProjectAssets.ProjectReferencesOf(empty).ShouldBeEmpty();
        ProjectAssets.ProjectReferencePathsOf(empty).ShouldBeEmpty();

        // "Empty" is an answer only once the section was read: every target framework with its projectReferences object, even an empty one.
        using var none = JsonDocument.Parse("""{ "project": { "restore": { "frameworks": { "net10.0": { "projectReferences": { } } } } } }""");
        using var noFrameworks = JsonDocument.Parse("""{ "project": { "restore": { "frameworks": { } } } }""");
        ProjectAssets.HasProjectReferencesSection(none).ShouldBeTrue();
        ProjectAssets.HasProjectReferencesSection(assets).ShouldBeFalse("net8.0 has no projectReferences");
        ProjectAssets.HasProjectReferencesSection(empty).ShouldBeFalse("there is no frameworks section");
        ProjectAssets.HasProjectReferencesSection(noFrameworks).ShouldBeFalse("there is no target framework");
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
            EmptyMsbuild("src/Directory.Build.props"),
            EmptyMsbuild("src/DIRECTORY.build.PROPS"),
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

        // The Directory.Build.props of src/ is the one that MSBuild would pick for every module instead of the one of the root, which is the file that matters most; and the names of the
        // MSBuild files of a directory are compared ignoring case (a case-insensitive file system picks DIRECTORY.build.PROPS too).
        violations.ShouldReport("R1 [build file] src/Directory.Build.props sits between src/Modules/ and the repository root", "replaces the Directory.Build.props of the root");
        violations.ShouldReport("R1 [build file] src/DIRECTORY.build.PROPS sits between src/Modules/ and the repository root");
        violations.ShouldNotReport("Jornada.Modules.Organization.csproj");
        violations.ShouldNotReport("src/Hosts");
        violations.ShouldNotReport("tests/Directory.Build.props");
        violations.ShouldNotReport("R1 [build file] Directory.Build.props ");
        violations.ShouldNotReport("R1 [build file] Directory.Packages.props ");
        violations.Count.ShouldBe(7, "three under the modules directory (any name, any case of the extension) and the four that sit between it and the root");
    }

    [Fact]
    public void R1_reports_the_props_file_that_a_module_fixture_imports_and_nothing_at_the_repository_root()
    {
        var folder = "tests/ArchitectureFixtures/Jornada.Modules.FxR1Import/";

        var violations = ArchitectureRules.ModuleBuildFiles(RepoFiles.MsBuild, folder);

        violations.ShouldReport("R1 [build file]", $"{folder}references.props", $"under {folder}");

        // The folder holds a .targets file and a file whose extension is in capitals too: the files of the repository are read by their extension ignoring case, and .targets is one of them.
        violations.ShouldReport("R1 [build file]", $"{folder}shared.targets", $"under {folder}");
        violations.ShouldReport("R1 [build file]", $"{folder}Extra.PROPS", $"under {folder}");
        violations.Count.ShouldBe(3, "the Directory.Build.props and Directory.Packages.props of the root are the shared settings and are not reported");
        RepoFiles.MsBuild.Select(f => f.RelativePath).ShouldContain("Directory.Build.props");
    }

    [Fact]
    public void The_msbuild_files_of_the_repository_are_found_by_their_extension_ignoring_case_skipping_build_output_and_reading_every_kind()
    {
        var directory = Path.Combine(Path.GetTempPath(), "jornada-arch-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var path in new[]
            {
                "a/One.csproj", "a/Two.PROPS", "a/b/Three.Targets", "a/b/four.props", "a/b/skip.txt",
                "node_modules/x/Hidden.csproj", "a/bin/Hidden.props", "a/obj/Hidden.targets", ".git/Hidden.props", "TestResults/Hidden.csproj", ".vs/Hidden.props", ".idea/Hidden.targets",
                "Bin/Visible.props",
            })
            {
                var full = Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, "<Project />");
            }

            var found = RepoFiles.Walk(directory, [".csproj", ".props", ".targets"])
                .Select(path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)
                .ToList();

            // The extensions are compared ignoring case; the folders named like build output or dependencies are skipped (their names are compared exactly: "Bin" is another folder).
            found.ShouldBe(["Bin/Visible.props", "a/One.csproj", "a/Two.PROPS", "a/b/Three.Targets", "a/b/four.props"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        // The repository read reads the three kinds (the real files include the .props of the root and the ones of a fixture, and a .targets file of a fixture).
        var kinds = RepoFiles.MsBuild.Select(f => Path.GetExtension(f.RelativePath).ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal).ToList();
        kinds.ShouldBe([".csproj", ".props", ".targets"]);
    }

    [Fact]
    public void The_items_of_an_msbuild_list_are_split_on_semicolons_trimmed_and_the_empty_ones_dropped()
    {
        RepoFiles.SplitItems("Foo;; Bar ; ;").ShouldBe(["Foo", "Bar"]);
        RepoFiles.SplitItems(";").ShouldBeEmpty();
        RepoFiles.SplitItems("  ").ShouldBeEmpty();
        RepoFiles.SplitItems("").ShouldBeEmpty();
        RepoFiles.SplitItems(null).ShouldBeEmpty();
        RepoFiles.SplitItems("One").ShouldBe(["One"]);
        RepoFiles.SplitItems("A;B\nC").ShouldBe(["A", "B\nC"]);
        RepoFiles.SplitItems("..\\A\\A.csproj;\n   ..\\B\\B.csproj;\n").ShouldBe(["..\\A\\A.csproj", "..\\B\\B.csproj"], "several lines, as an Include of several lines is written");

        // An empty item never becomes the name of a project that nobody references.
        RepoFiles.ProjectReferencesOf(Project("""<ProjectReference Include=";..\A\A.csproj;;" />""")).ShouldBe(["A"]);
    }

    [Theory]
    [InlineData("Jornada.Modules.Platform", "Platform", false)]
    [InlineData("Jornada.Modules.Platform.Contracts", "Platform", true)]
    [InlineData("jornada.modules.Platform", "Platform", false)]
    [InlineData("JORNADA.MODULES.x", "x", false)]
    [InlineData("jornada.modules.x.contracts", "x", true)]
    [InlineData("Jornada.Modules.Platform.CONTRACTS", "Platform", true)]
    [InlineData("Jornada.Modules.TimeTracking.cOnTrAcTs", "TimeTracking", true)]
    public void A_module_or_contracts_assembly_name_is_recognised_ignoring_the_case_of_the_prefix_and_of_the_contracts_suffix_and_the_module_keeps_its_case(string assemblyName, string module, bool contracts)
    {
        ModuleAssemblyName.TryParse(assemblyName, out var parsed).ShouldBeTrue();
        parsed.Module.ShouldBe(module);
        parsed.IsContracts.ShouldBe(contracts);
    }

    [Theory]
    [InlineData("Jornada.Modules.")]
    [InlineData("Jornada.Modules.X.Y")]
    [InlineData("Jornada.Modules.X.Y.Contracts")]
    [InlineData("Jornada.Modules.1")]
    [InlineData("Jornada.Modules.Platform.Infrastructure")]
    [InlineData("Jornada.Platform")]
    [InlineData("Other.Modules.Platform")]
    [InlineData(null)]
    public void An_assembly_name_that_is_not_a_module_or_a_contracts_assembly_is_not_parsed(string? assemblyName)
    {
        ModuleAssemblyName.TryParse(assemblyName, out _).ShouldBeFalse();
    }

    private static MsBuildFile EmptyMsbuild(string path) => new(path, XDocument.Parse("<Project />"));
}
