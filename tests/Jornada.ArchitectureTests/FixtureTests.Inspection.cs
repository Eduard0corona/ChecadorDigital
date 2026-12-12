using System.Xml.Linq;
using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// What the rules inspect (ronda 4, V3-ARCH 3): rule 1 judges every <c>ProjectReference</c> of a module, not only the ones named <c>Jornada.*</c>, and a project that a project of
/// <c>src/</c> references and that no rule reads (outside <c>src/</c>, in a folder the walk skips, or named like a building block but kept elsewhere) fails the inspection rule.
/// </summary>
public partial class FixtureTests
{
    // ---------------------------------------------------------------- Rule 1: a project reference is first-party code whatever its name

    [Fact]
    public void R1_reports_a_module_that_references_a_project_of_the_repository_whose_name_has_no_jornada_prefix()
    {
        var subject = Fixtures.Subject(Fixtures.R1Foreign);

        // The evasion is real: the compiler kept the reference (the module uses a type of it), and the levels of the compiled assembly see a name without the prefix, which they take for a
        // package or the framework: only the project levels can tell it is code of the repository.
        subject.Assemblies.Single().GetReferencedAssemblies().Select(r => r.Name).ShouldContain(Fixtures.ForeignLib);
        RepoFiles.ProjectReferencesOf(RepoFiles.FindProject(Fixtures.R1Foreign)!).ShouldBe([Fixtures.ForeignLib]);
        ProjectAssets.ResolvedProjectReferences(RepoFiles.FindProject(Fixtures.R1Foreign)!)!.ShouldBe([Fixtures.ForeignLib]);

        var violations = ArchitectureRules.ModuleBoundaries(subject);

        violations.ShouldReport("R1 [project reference]", Fixtures.R1Foreign, $"references {Fixtures.ForeignLib}:", "only SharedKernel, Application, Infrastructure and *.Contracts projects may be referenced by a module");
        violations.ShouldReport("R1 [resolved project reference]", Fixtures.R1Foreign, $"references {Fixtures.ForeignLib} (resolved by MSBuild", "only SharedKernel, Application, Infrastructure and *.Contracts");
        violations.ShouldNotReport("[assembly reference]");
        violations.ShouldNotReport("[type dependency]");
        violations.ShouldNotReport("[project file]");
        violations.Count.ShouldBe(2);
    }

    [Fact]
    public void R1_reports_a_project_reference_to_a_project_outside_src_in_the_text_of_the_project_file()
    {
        var project = Project(
            """
            <ProjectReference Include="..\..\..\..\tools\Evil\Evil.csproj" />
            <ProjectReference Include="..\..\..\..\tools\Jornada\Not.Mine.csproj" />
            <ProjectReference Include="..\..\..\BuildingBlocks\Jornada.SharedKernel\Jornada.SharedKernel.csproj" />
            """);

        var violations = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Platform", project);

        violations.ShouldReport("R1 [project reference]", "Jornada.Modules.Platform references Evil:", "only SharedKernel, Application, Infrastructure and *.Contracts projects may be referenced by a module");
        violations.ShouldReport("Jornada.Modules.Platform references Not.Mine:", "only SharedKernel, Application, Infrastructure and *.Contracts");
        violations.ShouldNotReport("references Jornada.SharedKernel");
        violations.Count.ShouldBe(2);

        // A contracts project is judged the same way, and says so.
        ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Platform.Contracts", Project("""<ProjectReference Include="..\Evil\Evil.csproj" />"""))
            .ShouldReport("Jornada.Modules.Platform.Contracts references Evil:", "may be referenced by a contracts project");
    }

    [Fact]
    public void R1_does_not_report_twice_a_wildcard_or_property_that_is_not_the_name_of_a_project_and_still_judges_a_project_whose_wildcard_is_in_the_folder()
    {
        // An Include that is still an MSBuild expression is not a project name: the project-file rule reports it, and the project rule has nothing to say about "*" or "$(X)".
        var violations = ArchitectureRules.ModuleBoundariesOfProjectFile(
            "Jornada.Modules.Scheduling",
            Project(
                """
                <ProjectReference Include="..\..\*\*.csproj" />
                <ProjectReference Include="$(OrganizationProject)" />
                <ProjectReference Include="..\*\Evil.csproj" />
                """));

        violations.ShouldReport("R1 [project file]", "Include=\"..\\..\\*\\*.csproj\"");
        violations.ShouldReport("R1 [project file]", "Include=\"$(OrganizationProject)\"");
        violations.ShouldNotReport("references *:");
        violations.ShouldNotReport("references $(");

        // The folder is a wildcard but the file name is a project name: it is judged as one.
        violations.ShouldReport("R1 [project reference]", "references Evil:", "only SharedKernel, Application, Infrastructure and *.Contracts");
        violations.Count.ShouldBe(4, "three blind spots and the project named Evil");
    }

    [Fact]
    public void R1_still_ignores_names_without_the_jornada_prefix_at_the_levels_of_the_assembly_and_the_types_where_they_are_packages_and_the_framework()
    {
        // No false positives at the levels that cannot tell a package from a project: the clean fixture uses NodaTime, Microsoft.* and System.* and is reported by none of them.
        var violations = ArchitectureRules.ModuleBoundaries(Fixtures.Subject(Fixtures.Clean, Fixtures.CleanContracts));

        violations.ShouldBeNone("Rule 1 on the clean fixture: third-party and framework assemblies are not judged by name");
        Fixtures.Subject(Fixtures.Clean).Assemblies.Single().GetReferencedAssemblies().Select(r => r.Name)
            .ShouldContain(name => name != null && name.StartsWith("System.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Jornada.Modules.Organization", true, "internal project of module Organization")]
    [InlineData("jornada.modules.organization", true, "internal project of module organization")]
    [InlineData("JORNADA.API", true, "only SharedKernel, Application, Infrastructure and *.Contracts")]
    [InlineData("Jornada.ServiceDefaults", true, "only SharedKernel, Application, Infrastructure and *.Contracts")]
    [InlineData("Jornada.Modules.Organization.Contracts", false, null)]
    [InlineData("jornada.modules.organization.CONTRACTS", false, null)]
    [InlineData("Jornada.SharedKernel", false, null)]
    [InlineData("JORNADA.APPLICATION", false, null)]
    [InlineData("jornada.infrastructure", false, null)]
    [InlineData("Jornada.Modules.Scheduling", false, null)]
    [InlineData("jornada.modules.scheduling", false, null)]
    [InlineData("NodaTime", false, null)]
    [InlineData("System.Runtime", false, null)]
    [InlineData("Jornadax.Api", false, null)]
    [InlineData(null, false, null)]
    public void R1_judges_an_assembly_or_type_reference_only_when_its_name_starts_with_jornada_ignoring_case_and_a_project_reference_whatever_its_name(string? target, bool forbidden, string? why)
    {
        ModuleAssemblyName.TryParse("Jornada.Modules.Scheduling", out var source).ShouldBeTrue();

        // The levels of the compiled assembly (assembly references and type dependencies): a name without the prefix is a package or the framework; the prefix and the names are compared ignoring case;
        // a module may refer to itself (every type of an assembly depends on types of the same assembly).
        var reason = ArchitectureRules.ForbiddenReference("Jornada.Modules.Scheduling", source, target);
        if (forbidden)
        {
            reason.ShouldNotBeNull().ShouldContain(why!);
        }
        else
        {
            reason.ShouldBeNull();
        }

        // The levels of the project: the same answer for a name that starts with Jornada., and a name that does not is judged too (it is a project of the repository).
        var projectReason = ArchitectureRules.ForbiddenProjectReference("Jornada.Modules.Scheduling", source, target);
        if (target is not null && !target.StartsWith("Jornada.", StringComparison.OrdinalIgnoreCase))
        {
            if (target is "NodaTime" or "System.Runtime" or "Jornadax.Api")
            {
                projectReason.ShouldNotBeNull().ShouldContain("only SharedKernel, Application, Infrastructure and *.Contracts");
            }
            else
            {
                projectReason.ShouldBeNull();
            }
        }
        else
        {
            projectReason.ShouldBe(reason);
        }
    }

    [Theory]
    [InlineData("Jornada.Modules.Integrity", "Jornada.Verifier", null)]
    [InlineData("jornada.modules.INTEGRITY", "JORNADA.VERIFIER", null)]
    [InlineData("Jornada.Modules.Reporting", "Jornada.Verifier", null)]
    [InlineData("Jornada.Modules.Integrity.Contracts", "Jornada.Verifier", "may be referenced by a contracts project")]
    [InlineData("Jornada.Modules.Reporting.Contracts", "Jornada.Verifier", "may be referenced by a contracts project")]
    [InlineData("Jornada.Modules.TimeTracking", "Jornada.Verifier", "may be referenced by a module")]
    [InlineData("Jornada.Modules.Reporting", "Jornada.Verifier.Tests", "may be referenced by a module")]
    [InlineData("Jornada.Modules.Platform.Contracts", "Jornada.Verifier", "may be referenced by a contracts project")]
    [InlineData("Jornada.Modules.Integrity", "Jornada.Verifier.Tests", "may be referenced by a module")]
    [InlineData("Jornada.Modules.Integrity", "Jornada.ServiceDefaults", "may be referenced by a module")]
    [InlineData("Jornada.Modules.Integrity", "Jornada.Modules.TimeTracking", "internal project of module TimeTracking")]
    public void R1_only_the_implementations_of_integrity_and_reporting_may_reference_the_library_of_the_ledger_and_nothing_else_outside_the_building_blocks(string sourceName, string target, string? why)
    {
        // ADR-IMP-002 (propuesto): Integrity seals entries with the library that verifies them and Reporting writes the evidence package with it (BLK-F1-030
        // part 30d-1); their contracts, the other modules, and any other project stay under rule 1.
        ModuleAssemblyName.TryParse(sourceName, out var source).ShouldBeTrue();

        foreach (var reason in new[] { ArchitectureRules.ForbiddenReference(sourceName, source, target), ArchitectureRules.ForbiddenProjectReference(sourceName, source, target) })
        {
            if (why is null)
            {
                reason.ShouldBeNull();
            }
            else
            {
                reason.ShouldNotBeNull().ShouldContain(why);
            }
        }
    }

    // ---------------------------------------------------------------- Inspection: what the rules read is what the product is made of

    [Fact]
    public void Inspection_reports_a_project_that_a_project_of_src_references_and_that_no_rule_inspects()
    {
        // FxR1Foreign stands for a module of src/; FxForeignLib is not among the inspected projects (it is not listed), so its code would reach the product unread.
        var projects = Fixtures.ProjectsOf(Fixtures.R1Foreign);

        var violations = ArchitectureRules.ProjectReferencesStayInspected(projects);

        violations.ShouldReport("R1 [inspection]", Fixtures.R1Foreign, "tests/ArchitectureFixtures/FxForeignLib/FxForeignLib.csproj", "not one of the projects that the architecture rules inspect", "no rule reads it");
        violations.Count.ShouldBe(1);
    }

    [Fact]
    public void Inspection_accepts_projects_that_reference_only_each_other_and_the_real_projects_of_src()
    {
        // The same fixtures with the referenced project in the list: no violation (a project may reference what is inspected).
        ArchitectureRules.ProjectReferencesStayInspected(Fixtures.ProjectsOf(Fixtures.R1Foreign, Fixtures.ForeignLib)).ShouldBeNone("the referenced project is inspected too");

        // And a fixture module whose references are the real building block of src/ and the contracts of other fixtures: everything it references is in the list.
        var withSrc = RealSolution.Projects.Concat(Fixtures.ProjectsOf(Fixtures.Clean, Fixtures.CleanContracts, Fixtures.ProviderContracts)).ToList();
        ArchitectureRules.ProjectReferencesStayInspected(withSrc).ShouldBeNone("the clean fixture references SharedKernel and the contracts of two modules");
    }

    [Fact]
    public void Inspection_judges_a_reference_by_its_path_so_a_project_called_like_a_building_block_but_kept_elsewhere_is_reported_and_one_in_a_skipped_folder_too()
    {
        SourceProject[] projects =
        [
            new("Jornada.Modules.Platform", "src/Modules/Platform/Jornada.Modules.Platform/Jornada.Modules.Platform.csproj"),
            new("Jornada.SharedKernel", "src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj"),
            new("Jornada.Worker", "src/Hosts/Jornada.Worker/Jornada.Worker.csproj"),
        ];
        static string Absolute(string relative) => RepoRoot.PathOf(relative.Split('/')).Replace('\\', '/');
        IReadOnlyList<string>? Resolve(string projectPath) => Path.GetFileNameWithoutExtension(projectPath) switch
        {
            // The module references a project with the NAME of the building block, in tools/ (the name matches, the path does not).
            "Jornada.Modules.Platform" => [Absolute("tools/Jornada.SharedKernel/Jornada.SharedKernel.csproj"), Absolute("src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj")],
            // The host references a project in an obj/ folder (the walk skips it, so it is not in the list) and a project outside the repository.
            "Jornada.Worker" => [Absolute("src/BuildingBlocks/obj/Jornada.Hidden/Jornada.Hidden.csproj"), Absolute("src/Modules/Platform/Jornada.Modules.Platform/Jornada.Modules.Platform.csproj"), "/elsewhere/Outside/Outside.csproj"],
            _ => [],
        };

        var violations = ArchitectureRules.ProjectReferencesStayInspected(projects, Resolve);

        violations.ShouldReport("R1 [inspection]", "Jornada.Modules.Platform references the project tools/Jornada.SharedKernel/Jornada.SharedKernel.csproj", "no rule reads it");
        violations.ShouldReport("Jornada.Worker references the project src/BuildingBlocks/obj/Jornada.Hidden/Jornada.Hidden.csproj");
        violations.ShouldReport("Jornada.Worker references the project ", "Outside/Outside.csproj");
        violations.ShouldNotReport("references the project src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj");
        violations.ShouldNotReport("references the project src/Modules/Platform/Jornada.Modules.Platform/Jornada.Modules.Platform.csproj");
        violations.Count.ShouldBe(3);
    }

    [Fact]
    public void Inspection_compares_paths_ignoring_case_as_a_case_insensitive_file_system_does_and_fails_closed_for_a_project_that_was_not_restored()
    {
        SourceProject[] projects =
        [
            new("Jornada.Modules.Platform", "src/Modules/Platform/Jornada.Modules.Platform/Jornada.Modules.Platform.csproj"),
            new("Jornada.SharedKernel", "src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj"),
        ];
        static string Absolute(string relative) => RepoRoot.PathOf(relative.Split('/')).Replace('\\', '/');

        // The same project spelled with other capitals (an Include written by hand on a case-insensitive file system) is the inspected project.
        ArchitectureRules.ProjectReferencesStayInspected(
            projects,
            projectPath => Path.GetFileNameWithoutExtension(projectPath) == "Jornada.Modules.Platform"
                ? [Absolute("SRC/buildingblocks/JORNADA.SharedKernel/Jornada.SharedKernel.csproj")]
                : [])
            .ShouldBeNone("the same file, other capitals");

        // A project with no restore output is reported (the references cannot be read), not skipped.
        var notRestored = ArchitectureRules.ProjectReferencesStayInspected(projects, projectPath => Path.GetFileNameWithoutExtension(projectPath) == "Jornada.SharedKernel" ? null : []);
        notRestored.ShouldReport("R1 [inspection]", "src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj has no obj/project.assets.json", "the rule fails closed", "dotnet restore");
        notRestored.Count.ShouldBe(1);
    }

    [Fact]
    public void Inspection_reports_a_project_the_solution_lists_and_the_walk_does_not_find_and_one_the_walk_finds_and_the_solution_does_not_list()
    {
        SourceProject[] found =
        [
            new("Jornada.Api", "src/Hosts/Jornada.Api/Jornada.Api.csproj"),
            new("Jornada.Unlisted", "src/Hosts/Jornada.Unlisted/Jornada.Unlisted.csproj"),
        ];
        string[] listed =
        [
            "src/Hosts/Jornada.Api/Jornada.Api.csproj",
            "src/BuildingBlocks/obj/Jornada.Hidden/Jornada.Hidden.csproj",
            "tests/Jornada.Api.Tests/Jornada.Api.Tests.csproj",
        ];

        var violations = ArchitectureRules.InspectedProjectsMatchTheSolution(found, listed, "src/");

        violations.ShouldReport("R1 [inspection]", "src/BuildingBlocks/obj/Jornada.Hidden/Jornada.Hidden.csproj is listed in Jornada.slnx under src/", "the walk of src/ does not find it", "bin, obj", "no architecture rule reads it");
        violations.ShouldReport("src/Hosts/Jornada.Unlisted/Jornada.Unlisted.csproj is under src/ but Jornada.slnx does not list it", "add it to Jornada.slnx");
        violations.ShouldNotReport("Jornada.Api.Tests");
        violations.ShouldNotReport("src/Hosts/Jornada.Api/Jornada.Api.csproj");
        violations.Count.ShouldBe(2, "tests/ is outside the directory under inspection");
    }

    [Fact]
    public void Inspection_matches_the_walk_and_the_solution_ignoring_case_and_accepts_equal_lists()
    {
        SourceProject[] found = [new("Jornada.Api", "src/Hosts/Jornada.Api/Jornada.Api.csproj")];

        ArchitectureRules.InspectedProjectsMatchTheSolution(found, ["SRC/hosts/jornada.api/Jornada.Api.csproj", "tests/X/X.csproj"], "src/").ShouldBeNone("the same project, other capitals");
        ArchitectureRules.InspectedProjectsMatchTheSolution(found, ["src/Hosts/Jornada.Api/Jornada.Api.csproj"], "src/").ShouldBeNone("equal lists");
        ArchitectureRules.InspectedProjectsMatchTheSolution([], ["tests/X/X.csproj"], "src/").ShouldBeNone("nothing under src/ on either side");
    }

    [Fact]
    public void The_solution_file_lists_its_projects_at_any_depth_with_slash_separators_and_nothing_else()
    {
        var solution = XDocument.Parse(
            """
            <Solution>
              <Folder Name="/Solution Items/"><File Path="global.json" /></Folder>
              <Folder Name="/src/">
                <Project Path="src\Hosts\Jornada.Api\Jornada.Api.csproj" />
                <Folder Name="/src/Modules/"><Project Path=" src/Modules/Platform/Jornada.Modules.Platform.csproj " /></Folder>
              </Folder>
              <project path="ignored.csproj" />
              <Project />
              <Project Path="" />
            </Solution>
            """);

        SolutionFile.ProjectPathsOf(solution).ShouldBe(["src/Hosts/Jornada.Api/Jornada.Api.csproj", "src/Modules/Platform/Jornada.Modules.Platform.csproj"]);

        // The real file lists the projects (the check below would be vacuous otherwise) and every entry is a project file of the repository.
        SolutionFile.Projects.ShouldContain("src/Hosts/Jornada.Api/Jornada.Api.csproj");
        SolutionFile.Projects.ShouldAllBe(path => path.EndsWith(".csproj", StringComparison.Ordinal) && File.Exists(RepoRoot.PathOf(path.Split('/'))));
    }
}
