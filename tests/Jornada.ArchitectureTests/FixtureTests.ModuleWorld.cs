using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>The closed world of modules and the folder = namespace convention that rule 2 depends on (BLK-F0-003, finding R3 7.3 and 7.4).</summary>
public partial class FixtureTests
{
    // ---------------------------------------------------------------- Module world (05 §3.3)

    [Fact]
    public void Module_world_reports_a_third_project_named_like_a_module_that_every_module_rule_would_skip()
    {
        // The blind spot is real: the project does not parse as a module, so the rules that start from a module name ignore it.
        ModuleAssemblyName.TryParse(Fixtures.WorldViolator, out _).ShouldBeFalse();
        ArchitectureRules.ExpectedModules(Fixtures.Subject(Fixtures.WorldViolator), ModuleCatalog.Expected)
            .ShouldNotReport(Fixtures.WorldViolator);

        var violations = ArchitectureRules.ClosedModuleWorld(Fixtures.ProjectsOf(Fixtures.WorldViolator), "src/Modules/");

        violations.ShouldReport(
            Fixtures.WorldViolator,
            "neither Jornada.Modules.{X} nor Jornada.Modules.{X}.Contracts",
            "exempt from all of them");
        violations.Count.ShouldBe(1);
    }

    [Fact]
    public void Module_world_reports_a_project_under_the_modules_directory_that_is_not_named_like_a_module_or_sits_in_the_wrong_folder()
    {
        SourceProject[] projects =
        [
            new("Jornada.Foo", "src/Modules/Foo/Jornada.Foo/Jornada.Foo.csproj"),
            new("Jornada.Modules.Platform", "src/Modules/Platform/Impl/Jornada.Modules.Platform.csproj"),
            new("Jornada.Modules.Platform.Contracts", "src/Modules/Jornada.Modules.Platform.Contracts/Jornada.Modules.Platform.Contracts.csproj"),
        ];

        var violations = ArchitectureRules.ClosedModuleWorld(projects, "src/Modules/");

        violations.ShouldReport("src/Modules/Foo/Jornada.Foo/Jornada.Foo.csproj", "builds assembly Jornada.Foo", "Jornada.Modules.{X}");
        violations.ShouldReport(
            "Jornada.Modules.Platform",
            "must be at src/Modules/Platform/Jornada.Modules.Platform/Jornada.Modules.Platform.csproj");
        violations.ShouldReport(
            "Jornada.Modules.Platform.Contracts",
            "must be at src/Modules/Platform/Jornada.Modules.Platform.Contracts/Jornada.Modules.Platform.Contracts.csproj");
        violations.Count.ShouldBe(3);
    }

    [Fact]
    public void Module_world_accepts_modules_in_their_folders_and_projects_that_are_not_modules()
    {
        SourceProject[] projects =
        [
            new("Jornada.Modules.Platform", "src/Modules/Platform/Jornada.Modules.Platform/Jornada.Modules.Platform.csproj"),
            new("Jornada.Modules.Platform.Contracts", "src/Modules/Platform/Jornada.Modules.Platform.Contracts/Jornada.Modules.Platform.Contracts.csproj"),
            new("Jornada.SharedKernel", "src/BuildingBlocks/Jornada.SharedKernel/Jornada.SharedKernel.csproj"),
            new("Jornada.Api", "src/Hosts/Jornada.Api/Jornada.Api.csproj"),
            new("Jornada.Modules", "src/BuildingBlocks/Jornada.Modules/Jornada.Modules.csproj"),
        ];

        ArchitectureRules.ClosedModuleWorld(projects, "src/Modules/").ShouldBeNone("Module world on well-formed projects");
        ArchitectureRules.ClosedModuleWorld(Fixtures.ProjectsOf(Fixtures.Clean, Fixtures.CleanContracts), "src/Modules/")
            .ShouldBeNone("Module world on the clean fixture");
    }

    // ---------------------------------------------------------------- Folder = namespace (05 §3.3)

    [Fact]
    public void R2_does_not_see_a_domain_file_whose_namespace_is_not_domain_but_the_folder_rule_reports_it()
    {
        var subject = Fixtures.Subject(Fixtures.R2Evasion);

        // The evasion is real: the file under Domain/ depends on EF Core and rule 2, which finds Domain by namespace, never inspects it.
        subject.TypesOf(Fixtures.R2Evasion)
            .SelectMany(t => t.Dependencies)
            .ShouldContain(d => d.Target.FullName.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        ArchitectureRules.DomainPurity(subject).ShouldBeNone("Rule 2 (found by namespace) on the evasion fixture");

        var violations = ArchitectureRules.FolderNamespace(Fixtures.ProjectsOf(Fixtures.R2Evasion));

        violations.ShouldReport(
            "Domain/MisplacedEntity.cs",
            "declares namespace Jornada.Modules.FxR2Evasion.Infrastructure",
            "folder implies Jornada.Modules.FxR2Evasion.Domain");
        violations.Count.ShouldBe(1);
    }

    [Fact]
    public void R2_folder_rule_accepts_the_clean_module_whose_folders_match_its_namespaces()
    {
        // The clean module has files in the root, in Domain/, Application/ and Infrastructure/; its contracts have IntegrationEvents/.
        ArchitectureRules.FolderNamespace(Fixtures.ProjectsOf(Fixtures.Clean, Fixtures.CleanContracts, Fixtures.Provider, Fixtures.ProviderContracts))
            .ShouldBeNone("Folder = namespace on the clean fixtures");
    }

    [Fact]
    public void R2_folder_rule_reports_a_block_scoped_namespace_that_does_not_match_and_one_wrong_namespace_among_several()
    {
        var blockScoped = ArchitectureRules.FolderNamespaceOfSource(
            "Jornada.Modules.Attendance",
            "Domain/Overtime.cs",
            "namespace Jornada.Modules.Attendance.Application\n{\n    internal sealed class Overtime;\n}\n");
        blockScoped.ShouldReport("Domain/Overtime.cs", "declares namespace Jornada.Modules.Attendance.Application", "implies Jornada.Modules.Attendance.Domain");

        var several = ArchitectureRules.FolderNamespaceOfSource(
            "Jornada.Modules.Attendance",
            "Domain/Overtime.cs",
            "namespace Jornada.Modules.Attendance.Domain { internal sealed class A; }\nnamespace Jornada.Modules.Attendance.Infrastructure { internal sealed class B; }\n");
        several.Count.ShouldBe(1);
        several.ShouldReport("declares namespace Jornada.Modules.Attendance.Infrastructure");

        // A second declaration right after the closing brace of the first (not at the start of a line), and a name with spaces around a dot: both seen.
        var afterBrace = ArchitectureRules.FolderNamespaceOfSource(
            "Jornada.Modules.Attendance",
            "Domain/Overtime.cs",
            "namespace Jornada.Modules.Attendance.Domain\n{\n    internal sealed class A;\n} namespace Jornada.Modules.Attendance.Infrastructure\n{\n    internal sealed class B;\n}\n");
        afterBrace.ShouldReport("declares namespace Jornada.Modules.Attendance.Infrastructure");

        var spaced = ArchitectureRules.FolderNamespaceOfSource(
            "Jornada.Modules.Attendance",
            "Domain/Overtime.cs",
            "namespace Jornada .Modules.Attendance. Infrastructure;\ninternal sealed class B;\n");
        spaced.ShouldReport("declares namespace Jornada.Modules.Attendance.Infrastructure");

        ArchitectureRules.FolderNamespaceOfSource("Jornada.Modules.Attendance", "Domain/Overtime.cs", "namespace Jornada . Modules . Attendance . Domain;\ninternal sealed class A;\n")
            .ShouldBeNone("spaces around the dots of the right name are the right name");

        // A global attribute on the same line as the first declaration (with and without a space after its ']'), and a second, right one below it: the first is seen.
        foreach (var attribute in new[] { "[assembly: System.Reflection.AssemblyMetadata(\"a\", \"b\")] ", "[assembly: System.CLSCompliant(false)]" })
        {
            var afterAttribute = ArchitectureRules.FolderNamespaceOfSource(
                "Jornada.Modules.Attendance",
                "Domain/Overtime.cs",
                attribute + "namespace Jornada.Modules.Attendance.Infrastructure { internal sealed class B : DbContext { } }\nnamespace Jornada.Modules.Attendance.Domain { }\n");
            afterAttribute.Count.ShouldBe(1, attribute);
            afterAttribute.ShouldReport("declares namespace Jornada.Modules.Attendance.Infrastructure");
        }

        // A type whose name contains or is the word, followed by a variable: without the lookbehind "namespace value;" would read as a declaration of the namespace
        // "value". One case per character the lookbehind excludes (a letter, '_', a digit, '@'), and a verbatim name behind 'global::'.
        foreach (var field in new[] { "private mynamespace value;", "private my_namespace value;", "private v2namespace value;", "private @namespace value;", "private global::@namespace value;" })
        {
            ArchitectureRules.FolderNamespaceOfSource(
                    "Jornada.Modules.Attendance",
                    "Domain/Overtime.cs",
                    "namespace Jornada.Modules.Attendance.Domain;\ninternal sealed class A { " + field + " }\n")
                .ShouldBeNone($"'{field}' names a type, it declares no namespace");
        }
    }

    [Fact]
    public void R2_folder_rule_reads_every_file_the_sdk_compiles_including_bin_obj_and_test_results_below_the_root()
    {
        // Microsoft.NET.Sdk skips only bin/ and obj/ at the root of the project and folders whose name starts with a dot; Domain/TestResults/ and Domain/bin/ are compiled.
        var directory = Directory.CreateTempSubdirectory("jornada-folder-rule-");
        try
        {
            string[] files = ["Domain/TestResults/A.cs", "Domain/bin/B.cs", "Domain/node_modules/C.cs", "Domain/D.cs", "bin/E.cs", "obj/F.cs", ".hidden/G.cs", "Domain/.cache/H.cs"];
            foreach (var file in files)
            {
                var path = Path.Combine(directory.FullName, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "namespace X;\n");
            }

            ArchitectureRules.CompiledSourceFiles(directory.FullName)
                .Select(path => Path.GetRelativePath(directory.FullName, path).Replace('\\', '/'))
                .ShouldBe(["Domain/TestResults/A.cs", "Domain/bin/B.cs", "Domain/node_modules/C.cs", "Domain/D.cs"], ignoreOrder: true);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void R2_folder_rule_reports_a_file_that_declares_types_but_no_namespace_and_accepts_one_with_only_usings()
    {
        var withType = ArchitectureRules.FolderNamespaceOfSource("Jornada.Modules.Attendance", "Domain/Overtime.cs", "internal sealed class Overtime;\n");
        withType.ShouldReport("Domain/Overtime.cs", "declares types but no namespace", "Jornada.Modules.Attendance.Domain");

        ArchitectureRules.FolderNamespaceOfSource("Jornada.Modules.Attendance", "Usings.cs", "global using System;\nglobal using System.Linq;\n")
            .ShouldBeNone("A file with only usings declares no type");
    }

    [Fact]
    public void R2_folder_rule_ignores_a_namespace_that_appears_only_in_a_comment_or_in_a_string()
    {
        const string source = """
            // namespace Jornada.Modules.Attendance.Infrastructure;
            /* namespace Jornada.Modules.Attendance.Infrastructure { } */
            namespace Jornada.Modules.Attendance.Domain;

            internal static class Texts
            {
                public const string Plain = "namespace Jornada.Modules.Attendance.Application;";
                public const string Url = "http://example.invalid//namespace Jornada.Modules.Attendance.Application;";
                public const string Verbatim = @"
            namespace Jornada.Modules.Attendance.Application;
            ";
                public const char Quote = '"';
            }
            """;

        ArchitectureRules.FolderNamespaceOfSource("Jornada.Modules.Attendance", "Domain/Texts.cs", source)
            .ShouldBeNone("Namespaces that are only text do not count");
    }

    [Fact]
    public void R2_folder_rule_turns_invalid_folder_characters_into_underscores_like_the_compiler_does()
    {
        ArchitectureRules.FolderNamespaceOfSource("Jornada.Modules.Attendance", "Domain/Sub-Folder/Overtime.cs", "namespace Jornada.Modules.Attendance.Domain.Sub_Folder;\ninternal sealed class Overtime;\n")
            .ShouldBeNone("The IDE derives Sub_Folder from Sub-Folder");
        ArchitectureRules.FolderNamespaceOfSource("Jornada.Modules.Attendance", "Domain/domain/Overtime.cs", "namespace Jornada.Modules.Attendance.Domain.Domain;\ninternal sealed class Overtime;\n")
            .ShouldReport("implies Jornada.Modules.Attendance.Domain.domain");
    }
}
