using System.Reflection;
using System.Xml.Linq;
using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// Every rule against the fixtures of <c>tests/ArchitectureFixtures</c>: a project that violates the rule on purpose (the rule must report
/// it) and the clean project (the rule must report nothing, so it cannot pass by flagging everything). The plan calls these the
/// "SobreFixtures" tests: "las pruebas de arquitectura pasan y fallan con un fixture que viola cada regla" (10 §3.1, BLK-F0-003).
/// </summary>
public partial class FixtureTests
{
    // ---------------------------------------------------------------- Rule 1

    [Fact]
    public void R1_reports_a_module_that_references_the_internal_project_of_another_module_on_three_levels()
    {
        var violations = ArchitectureRules.ModuleBoundaries(Fixtures.Subject(Fixtures.R1Violator));

        violations.ShouldReport("R1 [project reference]", Fixtures.R1Violator, "internal project of module FxProvider");
        violations.ShouldReport("R1 [assembly reference]", Fixtures.R1Violator, Fixtures.Provider);
        violations.ShouldReport("R1 [type dependency]", "InternalConsumer", "FxProviderInternalService");
    }

    [Fact]
    public void R1_reports_a_project_reference_that_the_code_never_uses_because_the_compiler_elides_it()
    {
        var project = Project("""<ProjectReference Include="..\Jornada.Modules.Organization\Jornada.Modules.Organization.csproj" />""");

        var violations = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Scheduling", project);

        violations.ShouldReport("R1 [project reference]", "Jornada.Modules.Scheduling", "internal project of module Organization");
    }

    [Fact]
    public void R1_reports_a_module_that_references_a_host_or_another_project_of_the_repository()
    {
        var project = Project(
            """
            <ProjectReference Include="..\..\..\Hosts\Jornada.Api\Jornada.Api.csproj" />
            <ProjectReference Include="..\..\..\Hosts\Jornada.ServiceDefaults\Jornada.ServiceDefaults.csproj" />
            """);

        var violations = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.TimeTracking", project);

        violations.ShouldReport("Jornada.Api", "only SharedKernel, Application, Infrastructure and *.Contracts");
        violations.ShouldReport("Jornada.ServiceDefaults", "only SharedKernel, Application, Infrastructure and *.Contracts");
    }

    [Fact]
    public void R1_reports_a_contracts_project_that_references_its_own_implementation()
    {
        var project = Project("""<ProjectReference Include="..\Jornada.Modules.Attendance\Jornada.Modules.Attendance.csproj" />""");

        var violations = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Attendance.Contracts", project);

        violations.ShouldReport("Jornada.Modules.Attendance.Contracts", "internal project of module Attendance");
    }

    [Fact]
    public void R1_accepts_building_blocks_infrastructure_and_the_contracts_of_other_modules()
    {
        var project = Project(
            """
            <ProjectReference Include="..\..\..\BuildingBlocks\Jornada.SharedKernel\Jornada.SharedKernel.csproj" />
            <ProjectReference Include="..\..\..\BuildingBlocks\Jornada.Application\Jornada.Application.csproj" />
            <ProjectReference Include="..\..\..\BuildingBlocks\Jornada.Infrastructure\Jornada.Infrastructure.csproj" />
            <ProjectReference Include="..\Jornada.Modules.Organization.Contracts\Jornada.Modules.Organization.Contracts.csproj" />
            <ProjectReference Include="..\Jornada.Modules.Scheduling.Contracts\Jornada.Modules.Scheduling.Contracts.csproj" />
            """);

        ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.TimeTracking", project).ShouldBeNone("Rule 1 on a clean project file");
        ArchitectureRules.ModuleBoundaries(Fixtures.Subject(Fixtures.Clean, Fixtures.CleanContracts)).ShouldBeNone("Rule 1 on the clean fixture");
    }

    [Fact]
    public void R1_reports_a_forbidden_project_reference_hidden_in_a_list_of_include_that_no_assembly_reference_shows()
    {
        var subject = Fixtures.Subject(Fixtures.ProjectList);

        // The blind spot is real: the code uses none of the three listed projects, so the compiler elided them and only the project file knows.
        subject.Assemblies.Single().GetReferencedAssemblies().Select(r => r.Name).ShouldNotContain(Fixtures.Provider);
        RepoFiles.ProjectReferencesOf(RepoFiles.FindProject(Fixtures.ProjectList)!).ShouldBe([Fixtures.Provider, Fixtures.CleanContracts, "Jornada.SharedKernel"]);

        var violations = ArchitectureRules.ModuleBoundaries(subject);

        violations.ShouldReport("R1 [project reference]", Fixtures.ProjectList, $"references {Fixtures.Provider}:", "internal project of module FxProvider");
        violations.ShouldNotReport("[assembly reference]");
        violations.ShouldNotReport("[type dependency]");
        violations.ShouldNotReport("FxClean");
        violations.ShouldNotReport("SharedKernel");

        // The restore output says the same thing from the other side (the references MSBuild resolved): one report from the text and one from the resolved list.
        violations.ShouldReport("R1 [resolved project reference]", Fixtures.ProjectList, $"references {Fixtures.Provider} (resolved by MSBuild", "internal project of module FxProvider");
        violations.ShouldNotReport("[project file]");
        violations.Count.ShouldBe(2);
    }

    [Fact]
    public void R1_reads_every_item_of_a_list_in_include_trimmed_and_ignoring_the_case_of_names()
    {
        // MSBuild splits Include on ';' and trims each item; the item type and the names of projects do not distinguish case on a case-insensitive file system.
        var project = Project(
            """
            <ProjectReference Include="..\Jornada.Modules.Organization\Jornada.Modules.Organization.csproj; ..\..\..\Hosts\Jornada.Api\Jornada.Api.csproj ;..\Jornada.Modules.Platform.Contracts\Jornada.Modules.Platform.Contracts.csproj" />
            <projectreference include="..\jornada.modules.requests\JORNADA.MODULES.REQUESTS.csproj" />
            <ProjectReference Include="..\..\..\BuildingBlocks\JORNADA.SHAREDKERNEL\jornada.sharedkernel.csproj" />
            """);

        var violations = ArchitectureRules.ModuleBoundariesOfProjectFile("Jornada.Modules.Scheduling", project);

        violations.ShouldReport("R1 [project reference]", "references Jornada.Modules.Organization:", "internal project of module Organization");
        violations.ShouldReport("references Jornada.Api:", "only SharedKernel, Application, Infrastructure and *.Contracts");
        violations.ShouldReport("references JORNADA.MODULES.REQUESTS:", "internal project of module REQUESTS");
        violations.ShouldNotReport("Platform.Contracts");
        violations.ShouldNotReport("SHAREDKERNEL");
        violations.Count.ShouldBe(3);
    }

    // ---------------------------------------------------------------- Rule 2

    [Fact]
    public void R2_reports_domain_types_that_depend_on_ef_core_asp_net_core_and_the_azure_sdk()
    {
        var violations = ArchitectureRules.DomainPurity(Fixtures.Subject(Fixtures.R2Violator));

        violations.ShouldReport("PersistenceAwareEntity", "depends on EF Core", "Microsoft.EntityFrameworkCore.DbContext");
        violations.ShouldReport("HttpAwareService", "depends on ASP.NET Core", "Microsoft.AspNetCore.Http.IHttpContextAccessor");
        violations.ShouldReport("CloudAwareService", "depends on Azure SDK", "Azure.Core.TokenCredential");

        // The older libraries of the Azure SDK live in the namespace Microsoft.Azure, not in Azure (a local type stands in for one: the package is not in the repository).
        violations.ShouldReport("MicrosoftAzureAwareService", "depends on Azure SDK", "Microsoft.Azure.Storage.StandInBlobClient");
    }

    [Fact]
    public void R2_accepts_a_pure_domain_and_does_not_look_at_infrastructure_that_uses_ef_core()
    {
        var subject = Fixtures.Subject(Fixtures.Clean);

        // The negative case is real: Infrastructure/ of the clean fixture does depend on EF Core, and the rule leaves it alone.
        subject.TypesOf(Fixtures.Clean)
            .Where(t => t.FullName.Contains(".Infrastructure.", StringComparison.Ordinal))
            .SelectMany(t => t.Dependencies)
            .ShouldContain(d => d.Target.FullName.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        subject.TypesOf(Fixtures.Clean).ShouldContain(t => t.FullName == "Jornada.Modules.FxClean.Domain.Widget");

        ArchitectureRules.DomainPurity(subject).ShouldBeNone("Rule 2 on the clean fixture");
    }

    [Fact]
    public void R2_reports_a_domain_folder_and_namespace_written_in_lower_case_that_the_folder_rule_cannot_see()
    {
        var subject = Fixtures.Subject(Fixtures.R2Lowercase);

        // The evasion is real: folder and namespace agree ("domain"), so no other rule notices, and the type is in the model under that namespace.
        ArchitectureRules.FolderNamespace(Fixtures.ProjectsOf(Fixtures.R2Lowercase)).ShouldBeNone("Folder = namespace on the lower-case fixture");
        subject.TypesOf(Fixtures.R2Lowercase).ShouldContain(t => t.FullName == "Jornada.Modules.FxR2Lowercase.domain.LowercaseEntity");

        ArchitectureRules.DomainPurity(subject).ShouldReport("LowercaseEntity", "depends on EF Core", "Microsoft.EntityFrameworkCore.DbContext");
    }

    // ---------------------------------------------------------------- Rule 3

    [Fact]
    public void R3_reports_tables_of_another_modules_schema_and_tables_with_no_schema()
    {
        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3Violator));

        violations.ShouldReport("ForeignSchemaRow", "'people'", "schema 'org'", "owned by module Organization");
        violations.ShouldReport("UnscopedRow", "'unscoped_rows'", "'dbo' (no schema configured)");

        // The schema of another module written in capitals is the same schema (names are not case sensitive in the default collation of SQL Server) and still has its owner.
        violations.ShouldReport("UpperSchemaRow", "to table 'people_upper' in schema 'ORG'", "owned by module Organization");

        // The primary VIEW of an entity (ToView, not a fragment of a split entity) is read like its primary table.
        violations.ShouldReport("ForeignViewRow", "to view 'people_view' in schema 'org'", "owned by module Organization");
        violations.ShouldNotReport("OwnRow");
        violations.Count.ShouldBe(4);
    }

    [Fact]
    public void R3_reports_the_second_table_of_a_split_entity_the_second_view_and_the_history_table_of_a_temporal_table_in_another_schema()
    {
        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3Split));

        violations.ShouldReport("SplitRow", "split table 'split_rows_extra'", "schema 'org'", "owned by module Organization");
        violations.ShouldReport("ViewSplitRow", "split view 'view_rows_extra'", "schema 'org'", "owned by module Organization");
        violations.ShouldReport("TemporalRow", "temporal history table 'temporal_rows_history'", "schema 'org'", "owned by module Organization");
        violations.ShouldNotReport("OwnRow");
        violations.Count.ShouldBe(3, "every primary table and view is in the schema of the module: only the second fragments and the history table are reported");
    }

    [Fact]
    public void R3_accepts_a_dbcontext_that_maps_only_the_schema_of_its_module()
    {
        var subject = Fixtures.Subject(Fixtures.Clean);

        // The clean fixture uses every form that puts a second store object on an entity, inside the schema of the module (the violator puts them in "org").
        var entityTypes = subject.Assemblies.Single().GetTypes().Select(t => t.FullName).ToList();
        entityTypes.ShouldContain("Jornada.Modules.FxClean.Infrastructure.TemporalRow");
        entityTypes.ShouldContain("Jornada.Modules.FxClean.Infrastructure.DefaultHistoryRow");
        entityTypes.ShouldContain("Jornada.Modules.FxClean.Infrastructure.SplitRow");
        entityTypes.ShouldContain("Jornada.Modules.FxClean.Infrastructure.ViewSplitRow");

        // The schema of the module written in capitals or mixed case is the same schema, for a table, a view, a sequence and a function.
        entityTypes.ShouldContain("Jornada.Modules.FxClean.Infrastructure.UpperRow");
        entityTypes.ShouldContain("Jornada.Modules.FxClean.Infrastructure.MixedViewRow");

        // An abstract context that is not generic (a base for the real one) is not built: it has no instance to build and its concrete subclass is the one that is checked.
        var contexts = subject.Assemblies.Single().GetTypes().Where(t => typeof(DbContext).IsAssignableFrom(t)).ToList();
        contexts.Where(t => t.IsAbstract).Select(t => t.Name).ShouldBe(["FxCleanBaseDbContext"]);
        contexts.Where(t => t.IsAbstract).ShouldAllBe(t => !t.IsGenericTypeDefinition);

        ArchitectureRules.SchemaOwnership(subject).ShouldBeNone("Rule 3 on the clean fixture");
    }

    [Fact]
    public void R3_reports_entities_mapped_with_a_raw_query_a_function_or_a_stored_procedure_because_their_sql_cannot_be_compared_with_the_schema()
    {
        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3QueryViolator));

        violations.ShouldReport("QueryRow", "ToSqlQuery", "SELECT Id FROM org.people", "cannot be compared with the schema of the module");
        violations.ShouldReport("FunctionRow", "ToFunction", "fn_people_of_other_schema");
        violations.ShouldReport("ProcedureRow", "InsertStoredProcedure", "sp_insert_procedure_row");
        violations.ShouldReport("UpdateProcedureRow", "UpdateStoredProcedure", "sp_update_procedure_row");
        violations.ShouldReport("DeleteProcedureRow", "DeleteStoredProcedure", "sp_delete_procedure_row");
        violations.ShouldNotReport("OwnRow");
        violations.Count.ShouldBe(5, "the tables of the procedure rows are in the schema of the module: only the three stored procedures (insert, update, delete) are reported");
    }

    [Fact]
    public void R3_accepts_a_query_mapping_that_is_in_the_reviewed_list_and_only_that_exact_one()
    {
        const string context = "Jornada.Modules.FxR3Query.FxR3QueryDbContext";
        var reviewed = new[]
        {
            new ReviewedQueryMapping(context, "QueryRow", ReviewedQueryMappings.ToSqlQuery, "reads only the schema of the module (fixture)"),
            // Same context and entity names with another kind do not excuse the function.
            new ReviewedQueryMapping(context, "FunctionRow", ReviewedQueryMappings.ToSqlQuery, "wrong kind on purpose (fixture)"),
            // Same context and kind with another entity do not excuse it either, nor does the right entity and kind in another context.
            new ReviewedQueryMapping(context, "SomebodyElse", ReviewedQueryMappings.ToFunction, "wrong entity on purpose (fixture)"),
            new ReviewedQueryMapping("Jornada.Modules.Other.OtherDbContext", "FunctionRow", ReviewedQueryMappings.ToFunction, "wrong context on purpose (fixture)"),
            // The update and the delete procedure are reviewed one by one: accepting the update one says nothing of the delete one.
            new ReviewedQueryMapping(context, "UpdateProcedureRow", ReviewedQueryMappings.UpdateStoredProcedure, "the procedure touches only the schema of the module (fixture)"),
        };

        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3QueryViolator), reviewedQueryMappings: reviewed);

        violations.ShouldNotReport("QueryRow");
        violations.ShouldReport("FunctionRow", "ToFunction");
        violations.ShouldReport("ProcedureRow", "InsertStoredProcedure");
        violations.ShouldNotReport("UpdateProcedureRow");
        violations.ShouldReport("DeleteProcedureRow", "DeleteStoredProcedure");
        ReviewedQueryMappings.Official.ShouldBeEmpty("no DbContext exists yet: nothing has been reviewed");
    }

    [Fact]
    public void R3_reports_a_module_with_a_dbcontext_and_no_schema_constant_instead_of_skipping_it()
    {
        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.R3NoSchema));

        violations.ShouldReport(Fixtures.R3NoSchema, "has DbContexts but no constant", "FxR3NoSchemaModule.Schema");
        violations.Count.ShouldBe(1);
    }

    [Fact]
    public void R3_fails_closed_when_a_dbcontext_cannot_be_built()
    {
        static DbContext CannotBuild(Type type, DbContextOptions options) => throw new InvalidOperationException("no tenant context");

        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.Clean), CannotBuild);

        violations.ShouldReport("FxCleanDbContext", "could not be built", "no tenant context");
    }

    [Theory]
    [InlineData(nameof(InvalidOperationException))]
    [InlineData(nameof(ArgumentException))]
    [InlineData(nameof(TargetInvocationException))]
    [InlineData(nameof(NotSupportedException))]
    [InlineData(nameof(MissingMethodException))]
    public void R3_reports_every_failure_to_build_a_context_that_the_construction_of_a_model_can_raise_and_does_not_skip_the_context(string failure)
    {
        // The ways a context fails to build: a service is missing (InvalidOperationException), an argument is wrong (ArgumentException), the constructor throws
        // (TargetInvocationException), the model uses something the provider does not support (NotSupportedException) or a member is missing (MissingMethodException).
        // The rule says so for each one; it never lets the exception end the run or skips the context.
        Exception Fail() => failure switch
        {
            nameof(InvalidOperationException) => new InvalidOperationException("the context failed"),
            nameof(ArgumentException) => new ArgumentException("the context failed"),
            nameof(TargetInvocationException) => new TargetInvocationException("the context failed", new InvalidOperationException("inner")),
            nameof(NotSupportedException) => new NotSupportedException("the context failed"),
            nameof(MissingMethodException) => new MissingMethodException("the context failed"),
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "Not a failure of the theory."),
        };
        DbContext CannotBuild(Type type, DbContextOptions options) => throw Fail();

        var violations = ArchitectureRules.SchemaOwnership(Fixtures.Subject(Fixtures.Clean), CannotBuild);

        violations.ShouldReport("R3", "FxCleanDbContext", "could not be built to read its EF model", $"{failure}: the context failed");
        violations.Count.ShouldBe(1);
    }

    // ---------------------------------------------------------------- Rule 4

    [Fact]
    public void R4_reports_banned_assemblies_even_transitively_and_polly_referenced_directly()
    {
        // SUPUESTO: a banned package cannot be added to the repository to prove the rule, so the fixture is a synthetic reference graph.
        var graph = Graph(
            firstParty: ["Jornada.Fx"],
            ("Jornada.Fx", ["MediatR", "AutoMapper", "Polly.Core", "System.Runtime"]),
            ("Some.Library", ["MassTransit.Abstractions", "FluentAssertions.Core", "Polly.Core"]),
            ("Microsoft.Extensions.Http.Resilience", ["Polly.Extensions", "Polly.RateLimiting"]),
            ("Microsoft.Extensions.Resilience", ["Polly.Core"]),
            ("Polly.Extensions", ["Polly.Core"]));

        var violations = ArchitectureRules.BannedAssemblyReferences(graph);

        violations.ShouldReport("first-party assembly Jornada.Fx", "banned assembly MediatR");
        violations.ShouldReport("first-party assembly Jornada.Fx", "banned assembly AutoMapper");
        violations.ShouldReport("Jornada.Fx", "Polly.Core", "directly");
        violations.ShouldReport("Some.Library", "banned assembly MassTransit.Abstractions", "(transitive)");
        violations.ShouldReport("Some.Library", "banned assembly FluentAssertions.Core", "(transitive)");

        // Polly arrives only through Microsoft.Extensions.Http.Resilience (and the Resilience it builds on, when nothing else references it, and Polly itself), as
        // tools/check_banned_packages.py says.
        violations.ShouldReport("dependency Some.Library references Polly.Core", "only arrive transitively through Microsoft.Extensions.Http.Resilience");
        violations.ShouldNotReport("Microsoft.Extensions.Http.Resilience references");
        violations.ShouldNotReport("Microsoft.Extensions.Resilience references");
        violations.ShouldNotReport("Polly.Extensions references");
        violations.ShouldNotReport("System.Runtime");
    }

    [Fact]
    public void R4_counts_microsoft_extensions_resilience_as_a_way_for_polly_only_when_only_http_resilience_references_it()
    {
        // Another package that references Microsoft.Extensions.Resilience brings Polly in through it, as tools/check_banned_packages.py (_polly_outsiders) says.
        var throughAnotherPackage = Graph(
            firstParty: ["Jornada.Fx"],
            ("Jornada.Fx", ["Microsoft.Extensions.Http.Resilience", "Some.Library"]),
            ("Some.Library", ["Microsoft.Extensions.Resilience"]),
            ("Microsoft.Extensions.Http.Resilience", ["Microsoft.Extensions.Resilience", "Polly.Extensions"]),
            ("Microsoft.Extensions.Resilience", ["Polly.Core"]),
            ("Polly.Extensions", ["Polly.Core"]));
        var viaPackage = ArchitectureRules.BannedAssemblyReferences(throughAnotherPackage);
        viaPackage.Count.ShouldBe(1);
        viaPackage.ShouldReport("dependency Microsoft.Extensions.Resilience references Polly.Core", "Some.Library reference(s) Microsoft.Extensions.Resilience");

        // So does an assembly of this repository that references it directly.
        var direct = ArchitectureRules.BannedAssemblyReferences(Graph(
            firstParty: ["Jornada.Fx"],
            ("Jornada.Fx", ["Microsoft.Extensions.Resilience"]),
            ("Microsoft.Extensions.Resilience", ["Polly.Core"])));
        direct.Count.ShouldBe(1);
        direct.ShouldReport("dependency Microsoft.Extensions.Resilience references Polly.Core", "Jornada.Fx reference(s) Microsoft.Extensions.Resilience");

        // Control: the graph of the hosts, where only Microsoft.Extensions.Http.Resilience references it.
        ArchitectureRules.BannedAssemblyReferences(Graph(
                firstParty: ["Jornada.Fx"],
                ("Jornada.Fx", ["Microsoft.Extensions.Http.Resilience"]),
                ("Microsoft.Extensions.Http.Resilience", ["Microsoft.Extensions.Resilience", "Polly.Extensions"]),
                ("Microsoft.Extensions.Resilience", ["Polly.Core"]),
                ("Polly.Extensions", ["Polly.Core"])))
            .ShouldBeNone("Rule 4 when Polly arrives through Microsoft.Extensions.Http.Resilience and the Resilience it builds on");
    }

    [Fact]
    public void R4_accepts_polly_that_arrives_transitively_and_unrelated_names_that_share_a_prefix()
    {
        var graph = Graph(
            firstParty: ["Jornada.Fx"],
            ("Jornada.Fx", ["Microsoft.Extensions.Http.Resilience", "MediatRx.Other", "Pollyanna"]),
            ("Microsoft.Extensions.Http.Resilience", ["Polly.Core", "Polly.Extensions"]));

        ArchitectureRules.BannedAssemblyReferences(graph).ShouldBeNone("Rule 4 on a graph with a transitive Polly");
    }

    [Fact]
    public void R4_reports_banned_packages_declared_in_project_and_props_files()
    {
        var files = new[]
        {
            Msbuild("src/Fx/Fx.csproj", """<PackageReference Include="MediatR" />"""),
            Msbuild("Directory.Packages.props", """<PackageVersion Include="MassTransit.RabbitMQ" Version="1.0.0" />"""),
            Msbuild("tests/Fx.Tests/Fx.Tests.csproj", """<PackageReference Include="FluentAssertions" /><PackageReference Include="AutoMapper.Extensions.Microsoft.DependencyInjection" />"""),
            Msbuild("src/Fx2/Fx2.csproj", """<PackageReference Include="Polly.Core" />"""),
            Msbuild("src/Fx3/Fx3.csproj", """<PackageReference Include="Microsoft.Extensions.Http.Polly" />"""),
            Msbuild("Directory.Build.targets", """<GlobalPackageReference Include="mediatr" />"""),
        };

        var violations = ArchitectureRules.BannedPackageDeclarations(files);

        violations.ShouldReport("src/Fx/Fx.csproj", "MediatR");
        violations.ShouldReport("Directory.Packages.props", "MassTransit.RabbitMQ", "PackageVersion");
        violations.ShouldReport("tests/Fx.Tests/Fx.Tests.csproj", "FluentAssertions");
        violations.ShouldReport("tests/Fx.Tests/Fx.Tests.csproj", "AutoMapper.Extensions.Microsoft.DependencyInjection");
        violations.ShouldReport("src/Fx2/Fx2.csproj", "Polly.Core");
        violations.ShouldReport("src/Fx3/Fx3.csproj", "Microsoft.Extensions.Http.Polly");
        violations.ShouldReport("Directory.Build.targets", "mediatr");
    }

    [Fact]
    public void R4_reports_a_banned_package_hidden_in_a_list_behind_spaces_or_in_another_case()
    {
        // MSBuild reads Include="Foo;MediatR" as two items, trims the spaces around each and ignores the case of names.
        var files = new[]
        {
            Msbuild("src/Fx/Fx.csproj", """<PackageReference Include="Foo;MediatR" />"""),
            Msbuild("src/Fx2/Fx2.csproj", """<PackageReference Include=" MediatR " />"""),
            Msbuild("Directory.Packages.props", """<PackageVersion Update="Foo ; MassTransit.RabbitMQ ;" Version="1.0.0" />"""),
            Msbuild("src/Fx3/Fx3.csproj", """<packagereference include="FLUENTASSERTIONS" />"""),
            Msbuild("src/Fx4/Fx4.csproj", """<GlobalPackageReference Include="Foo;Polly.Core" />"""),
        };

        var violations = ArchitectureRules.BannedPackageDeclarations(files);

        violations.ShouldReport("src/Fx/Fx.csproj", "banned package MediatR in <PackageReference>");
        violations.ShouldReport("src/Fx2/Fx2.csproj", "banned package MediatR in <PackageReference>");
        violations.ShouldReport("Directory.Packages.props", "banned package MassTransit.RabbitMQ in <PackageVersion>");
        violations.ShouldReport("src/Fx3/Fx3.csproj", "banned package FLUENTASSERTIONS in <packagereference>");
        violations.ShouldReport("src/Fx4/Fx4.csproj", "banned package Polly.Core in <GlobalPackageReference>");
        violations.ShouldNotReport("banned package Foo");
        violations.Count.ShouldBe(5);
    }

    [Fact]
    public void R4_accepts_lists_with_spaces_when_every_package_in_them_is_allowed()
    {
        var files = new[]
        {
            Msbuild("src/Fx/Fx.csproj", """<PackageReference Include="NodaTime; Shouldly ;" />"""),
            Msbuild("Directory.Packages.props", """<PackageVersion Update=" Polly.Core ; Shouldly" Version="8.0.0" />"""),
        };

        ArchitectureRules.BannedPackageDeclarations(files).ShouldBeNone("Rule 4 on lists of allowed packages");
    }

    [Fact]
    public void R4_accepts_a_version_pin_of_polly_and_packages_that_are_allowed()
    {
        var files = new[]
        {
            Msbuild("Directory.Packages.props", """<PackageVersion Include="Polly.Core" Version="8.0.0" /><PackageVersion Include="Shouldly" Version="4.3.0" />"""),
            Msbuild("src/Fx/Fx.csproj", """<PackageReference Include="Microsoft.Extensions.Http.Resilience" /><PackageReference Include="NodaTime" />"""),
        };

        ArchitectureRules.BannedPackageDeclarations(files).ShouldBeNone("Rule 4 on allowed files");
    }

    // ---------------------------------------------------------------- Rule 5

    [Fact]
    public void R5_reports_raw_sql_calls_outside_reader_classes()
    {
        var violations = ArchitectureRules.RawSql(Fixtures.Subject(Fixtures.R5Violator));

        violations.ShouldReport("RawSqlCaller.FromRaw", "FromSqlRaw");
        violations.ShouldReport("RawSqlCaller.ExecuteRaw", "ExecuteSqlRaw");
        violations.ShouldReport("RawSqlCaller.QueryRaw", "SqlQueryRaw");
        violations.ShouldReport("RawSqlCaller.Deferred", "ExecuteSqlRaw");
        violations.ShouldReport("RawSqlCaller.ExecuteAsync", "ExecuteSqlRawAsync");
    }

    [Fact]
    public void R5_accepts_parametrized_sql_everywhere_and_raw_sql_inside_a_reader_including_its_async_state_machine()
    {
        var subject = Fixtures.Subject(Fixtures.Clean);

        // The exemption is exercised: the Reader really calls ExecuteSqlRaw and ExecuteSqlRawAsync from the three places that move code out
        // of a method (async state machine, lambda closure, nested type).
        var readerCalls = subject.TypesOf(Fixtures.Clean)
            .Where(t => t.FullName.StartsWith("Jornada.Modules.FxClean.Infrastructure.FxCleanReader", StringComparison.Ordinal))
            .SelectMany(t => t.Dependencies.OfType<MethodCallDependency>())
            .Select(c => $"{c.OriginMember.DeclaringType.FullName}::{c.TargetMember.Name}")
            .ToList();
        readerCalls.ShouldContain(call => call.Contains("::ExecuteSqlRawAsync", StringComparison.Ordinal));
        readerCalls.ShouldContain(call => call.Contains("FxCleanReader::ExecuteSqlRaw(", StringComparison.Ordinal));
        readerCalls.ShouldContain(call => call.Contains("FxCleanReader+Batch::ExecuteSqlRaw(", StringComparison.Ordinal));

        ArchitectureRules.RawSql(subject).ShouldBeNone("Rule 5 on the clean fixture");
    }

    // ---------------------------------------------------------------- Rule 6

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_reports_a_cycle_between_the_contracts_of_two_modules()
    {
        var table = new ContractWhitelist()
            .Core("FxR6CycleA", "FxR6CycleB")
            .Core("FxR6CycleB", "FxR6CycleA");

        var violations = ArchitectureRules.ContractGraph(RealCycleSubject(), table);

        violations.ShouldReport("modules FxR6CycleA, FxR6CycleB", "cycle");
        violations.ShouldNotReport("does not allow");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_reports_an_edge_that_the_table_does_not_allow()
    {
        var violations = ArchitectureRules.ContractGraph(RealCycleSubject(), new ContractWhitelist());

        violations.ShouldReport("module FxR6CycleA references FxR6CycleB.Contracts", "does not allow");
        violations.ShouldReport("module FxR6CycleB references FxR6CycleA.Contracts", "does not allow");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_reports_a_consumer_that_may_use_only_a_port_but_references_types_outside_it_and_accepts_one_that_stays_inside()
    {
        var table = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "Approvals")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");

        var violations = ArchitectureRules.ContractGraph(RealCycleSubject(), table);

        violations.ShouldReport("CycleAConsumer", "IFxR6CycleBQueries", "may use only the types under Jornada.Modules.FxR6CycleB.Contracts.Approvals");
        violations.ShouldNotReport("CycleBConsumer");
        violations.ShouldNotReport("does not allow");
        violations.ShouldNotReport("cycle");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_a_port_may_name_several_namespaces_and_a_type_outside_all_of_them_is_still_reported()
    {
        // A uses B's Approvals and B's Queries: with both in the port nothing is reported; with Approvals and another namespace, Queries is.
        var both = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "Approvals", "Queries")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        ArchitectureRules.ContractGraph(RealCycleSubject(), both).ShouldNotReport("CycleAConsumer");

        var other = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "IntegrationEvents", "Approvals")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        ArchitectureRules.ContractGraph(RealCycleSubject(), other).ShouldReport(
            "CycleAConsumer",
            "IFxR6CycleBQueries",
            "may use only the types under Jornada.Modules.FxR6CycleB.Contracts.IntegrationEvents or Jornada.Modules.FxR6CycleB.Contracts.Approvals");

        // A port with no namespace (or an empty one) would allow the whole contracts: refused when the table is built.
        Should.Throw<ArgumentException>(() => new ContractWhitelist().Port("A", "B"));
        Should.Throw<ArgumentException>(() => new ContractWhitelist().Port("A", "B", " "));
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_a_port_that_names_a_type_accepts_that_type_and_reports_a_sibling_and_a_type_whose_name_only_starts_the_same()
    {
        // A reads three records of B's Holds; the port names one of them by its type. The prefix is the full name itself or the full name followed by a
        // dot, so FxR6HoldPlacedV10 (same start, another type) and FxR6HoldMovedV1 (same namespace) stay outside.
        var table = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "Approvals", "Queries", "Holds.FxR6HoldPlacedV1", "Holds.FxR6HoldScopeCode")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");

        var violations = ArchitectureRules.ContractGraph(RealCycleSubject(), table);

        violations.ShouldNotReport("uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldPlacedV1,");
        violations.ShouldNotReport("uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldScopeCode,");
        violations.ShouldReport("HoldConsumer", "uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldMovedV1,");
        violations.ShouldReport("HoldConsumer", "uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldPlacedV10,");
        violations.ShouldNotReport("CycleAConsumer");
        violations.ShouldNotReport("cycle");

        // The port of the review of 33c-2b: just the record. It is accepted and its two neighbours are still reported.
        var record = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "Holds.FxR6HoldPlacedV1")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        var onlyRecord = ArchitectureRules.ContractGraph(RealCycleSubject(), record);
        onlyRecord.ShouldNotReport("uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldPlacedV1,");
        onlyRecord.ShouldReport(
            "HoldConsumer",
            "uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldMovedV1,",
            "may use only the types under Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldPlacedV1 of");
        onlyRecord.ShouldReport("HoldConsumer", "uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldPlacedV10,");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_a_consumer_that_passes_the_enumeration_of_an_event_to_a_method_needs_the_enumeration_in_the_port()
    {
        // HoldConsumer passes the scope of FxR6HoldPlacedV1 to methods whose signatures name the enumeration, and keeps it in a local and an array: the
        // enumeration is a dependency of its own, as LegalHoldScopeCode is for a consumer of LegalHoldPlacedV1 (review of 33c-2b), so a port with the
        // record alone reports it. The case of a local alone, without a signature that names it, is the next test (review of #410).
        var withoutEnum = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "Approvals", "Queries", "Holds.FxR6HoldPlacedV1", "Holds.FxR6HoldMovedV1", "Holds.FxR6HoldPlacedV10")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        var violations = ArchitectureRules.ContractGraph(RealCycleSubject(), withoutEnum);
        violations.ShouldReport("HoldConsumer", "uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldScopeCode,");
        violations.ShouldNotReport("uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldPlacedV1,");

        var withEnum = new ContractWhitelist()
            .Port(
                "FxR6CycleA",
                "FxR6CycleB",
                "Approvals",
                "Queries",
                "Holds.FxR6HoldPlacedV1",
                "Holds.FxR6HoldMovedV1",
                "Holds.FxR6HoldPlacedV10",
                "Holds.FxR6HoldScopeCode")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        ArchitectureRules.ContractGraph(RealCycleSubject(), withEnum).ShouldNotReport("(module FxR6CycleA)");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_a_consumer_that_keeps_the_enumeration_of_an_event_only_in_a_local_needs_the_enumeration_in_the_port()
    {
        // HoldLocalConsumer names FxR6HoldScopeCode only in a local of a method body (review of #410, thread 4913041908): first, that no signature, field
        // or property of it names the enumeration, so what R6 reports comes from the body of the method compiled in Release.
        var consumer = Fixtures.Subject(Fixtures.R6CycleA).Assemblies.Single().GetType("Jornada.Modules.FxR6CycleA.HoldLocalConsumer", throwOnError: true)!;
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var enumeration = typeof(Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldScopeCode);
        consumer.GetMethods(Declared)
            .SelectMany(static method => method.GetParameters().Select(static parameter => parameter.ParameterType).Append(method.ReturnType))
            .Concat(consumer.GetFields(Declared).Select(static field => field.FieldType))
            .Concat(consumer.GetProperties(Declared).Select(static property => property.PropertyType))
            .ShouldNotContain(enumeration);
        consumer.GetMethod("CountWide", Declared)!.GetMethodBody()!.LocalVariables.Select(static local => local.LocalType).ShouldContain(enumeration);

        var withoutEnum = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "Approvals", "Queries", "Holds.FxR6HoldPlacedV1", "Holds.FxR6HoldMovedV1", "Holds.FxR6HoldPlacedV10")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        var violations = ArchitectureRules.ContractGraph(RealCycleSubject(), withoutEnum);
        violations.ShouldReport(
            "Jornada.Modules.FxR6CycleA.HoldLocalConsumer (module FxR6CycleA)",
            "uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldScopeCode,");
        violations.ShouldNotReport("HoldLocalConsumer (module FxR6CycleA) uses Jornada.Modules.FxR6CycleB.Contracts.Holds.FxR6HoldPlacedV1,");

        var withEnum = new ContractWhitelist()
            .Port(
                "FxR6CycleA",
                "FxR6CycleB",
                "Approvals",
                "Queries",
                "Holds.FxR6HoldPlacedV1",
                "Holds.FxR6HoldMovedV1",
                "Holds.FxR6HoldPlacedV10",
                "Holds.FxR6HoldScopeCode")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        ArchitectureRules.ContractGraph(RealCycleSubject(), withEnum).ShouldNotReport("HoldLocalConsumer");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_a_port_that_narrows_an_interface_to_some_methods_reports_a_call_to_another_and_accepts_the_calls_to_those()
    {
        // Review of #442 (thread 4958576360): a port that names an interface lets the consumer call any of its methods, because the type check sees only
        // the type. OccurrenceExportConsumer calls Export from the body of an async method, from a lambda and as a method group, besides Find;
        // OccurrencePortConsumer calls Find and List only, in the same three ways.
        var whole = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "Approvals", "Queries", "Holds")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        ArchitectureRules.ContractGraph(RealCycleSubject(), whole).ShouldBeNone("Rule 6 with the interface in the port and every method of it allowed");

        var narrowed = new ContractWhitelist()
            .Port("FxR6CycleA", "FxR6CycleB", "Approvals", "Queries", "Holds")
            .PortMethods("FxR6CycleA", "FxR6CycleB", "Queries.IFxR6CycleBOccurrences", "Find", "List")
            .Port("FxR6CycleB", "FxR6CycleA", "Approvals");
        var violations = ArchitectureRules.ContractGraph(RealCycleSubject(), narrowed);

        foreach (var origin in new[] { "ExportOpenAsync", "ExportSizes", "ExportLater" })
        {
            violations.ShouldReport(
                $"R6 Jornada.Modules.FxR6CycleA.OccurrenceExportConsumer.{origin} (module FxR6CycleA) calls "
                    + "Jornada.Modules.FxR6CycleB.Contracts.Queries.IFxR6CycleBOccurrences.Export,",
                "may call only Find, List of it");
        }

        violations.ShouldNotReport("OccurrencePortConsumer");
        violations.ShouldNotReport("IFxR6CycleBOccurrences.Find,");
        violations.ShouldNotReport("IFxR6CycleBQueries");
        violations.Count.ShouldBe(3);

        // Only a type inside a port can be narrowed, to at least one method.
        Should.Throw<ArgumentException>(() => new ContractWhitelist().Port("A", "B", "Queries").PortMethods("A", "B", "Other.IQueries", "Find"));
        Should.Throw<ArgumentException>(() => new ContractWhitelist().Core("A", "B").PortMethods("A", "B", "Queries", "Find"));
        Should.Throw<ArgumentException>(() => new ContractWhitelist().Port("A", "B", "Queries").PortMethods("A", "B", "Queries"));
        Should.Throw<ArgumentException>(() => new ContractWhitelist().Port("A", "B", "Queries").PortMethods("A", "B", "Queries", " "));
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_accepts_an_allowed_acyclic_edge()
    {
        var table = new ContractWhitelist().Core("FxClean", "FxProvider");

        ArchitectureRules.ContractGraph(Fixtures.Subject(Fixtures.Clean, Fixtures.CleanContracts), table).ShouldBeNone("Rule 6 on the clean fixture");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_reads_a_contracts_edge_hidden_in_a_list_of_include()
    {
        var subject = Fixtures.Subject(Fixtures.ProjectList);

        // The edge is in the project file only (the code never uses the contracts, so the assembly has no reference to them) and it is not the last item of the list.
        subject.Assemblies.Single().GetReferencedAssemblies().Select(r => r.Name).ShouldNotContain(Fixtures.CleanContracts);

        var violations = ArchitectureRules.ContractGraph(subject, new ContractWhitelist());

        violations.ShouldReport("module FxProjectList references FxClean.Contracts", "does not allow", $"project reference of {Fixtures.ProjectList}");
        violations.ShouldNotReport("FxProvider");
        violations.Count.ShouldBe(1);

        ArchitectureRules.ContractGraph(subject, new ContractWhitelist().Core("FxProjectList", "FxClean")).ShouldBeNone("Rule 6 when the table allows the listed edge");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_reports_a_cycle_inside_a_table_of_allowed_edges()
    {
        var table = new ContractWhitelist().Core("A", "B").Core("B", "C").Core("C", "A").Transversal("D", "A");

        var violations = ArchitectureRules.CyclesOf(table);

        violations.ShouldReport("modules A, B, C");
        violations.Count.ShouldBe(1);
    }

    // ---------------------------------------------------------------- Rule 7

    [Fact]
    public void R7_reports_an_integration_event_with_a_string_an_object_and_a_collection_of_strings()
    {
        var violations = ArchitectureRules.IntegrationEvents(Fixtures.Subject(Fixtures.R7ViolatorContracts));

        violations.ShouldReport("FxUserRegisteredV1.Email", "String", "personal data");
        violations.ShouldReport("FxUserRegisteredV1.Address", "FxAddress");
        violations.ShouldReport("FxUserRegisteredV1.Aliases", "personal data");
        violations.ShouldNotReport("FxUserRegisteredV1.UserId");
    }

    [Fact]
    public void PRV_002_R7_reports_sequences_of_bytes_in_an_integration_event_but_not_a_single_byte()
    {
        var violations = ArchitectureRules.IntegrationEvents(Fixtures.Subject(Fixtures.R7ViolatorContracts));

        violations.ShouldReport("FxPhotoUploadedV1.Photo", "Byte[]", "sequence of bytes");
        violations.ShouldReport("FxPhotoUploadedV1.Thumbnail", "ReadOnlyMemory", "sequence of bytes");
        violations.ShouldReport("FxPhotoUploadedV1.Signature", "sequence of bytes");
        violations.ShouldNotReport("FxPhotoUploadedV1.Priority");
        violations.ShouldNotReport("FxPhotoUploadedV1.UserId");
    }

    [Fact]
    public void PRV_002_R7_reports_personal_data_that_an_integration_event_inherits_from_a_base_record_outside_the_events_namespace()
    {
        var violations = ArchitectureRules.IntegrationEvents(Fixtures.Subject(Fixtures.R7ViolatorContracts));

        const string inheritedFrom = "inherited from Jornada.Modules.FxR7Violator.Contracts.Bases.FxPersonBase";
        violations.ShouldReport("FxInheritedPersonalDataV1.FullName", inheritedFrom, "personal data");
        violations.ShouldReport("FxInheritedPersonalDataV1.Phone", inheritedFrom, "personal data");
        violations.ShouldNotReport("FxInheritedPersonalDataV1.UserId");
        violations.ShouldNotReport("EqualityContract");
    }

    [Fact]
    public void PRV_002_R7_reports_floating_and_decimal_numbers_and_accepts_integers()
    {
        var violations = ArchitectureRules.IntegrationEvents(Fixtures.Subject(Fixtures.R7ViolatorContracts));

        violations.ShouldReport("FxPunchLocatedV1.Latitude", "Double", "coordinate of a punch");
        violations.ShouldReport("FxPunchLocatedV1.Longitude", "Decimal", "coordinate of a punch");
        violations.ShouldReport("FxPunchLocatedV1.Accuracy", "Single", "coordinate of a punch");
        violations.ShouldNotReport("FxPunchLocatedV1.Revision");
        violations.ShouldNotReport("FxPunchLocatedV1.PunchId");
    }

    [Fact]
    public void PRV_002_R7_reports_a_strongly_typed_id_that_carries_more_than_its_guid()
    {
        var subject = Fixtures.Subject(Fixtures.R7ViolatorContracts);

        // The evasion is real: the type does implement IStronglyTypedId<>, so the rule cannot accept it by the interface alone.
        var worker = subject.Assemblies.Single().GetType("Jornada.Modules.FxR7Violator.Contracts.Ids.FxWorkerRef").ShouldNotBeNull();
        worker.GetInterfaces().ShouldContain(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(Jornada.SharedKernel.IStronglyTypedId<>));

        var violations = ArchitectureRules.IntegrationEvents(subject);
        violations.ShouldReport("FxWorkerHiredV1.Worker", "FxWorkerRef", "a strongly typed id holds only its Guid", "Curp (String)");
    }

    [Fact]
    public void PRV_002_R7_reports_types_that_borrow_the_names_of_NodaTime_and_the_types_of_NodaTime_outside_the_list()
    {
        var subject = Fixtures.Subject(Fixtures.R7ViolatorContracts);

        // The evasion is real: the borrowed types have the full names the rule used to accept, and they are not NodaTime's (MINOR of #128).
        var fixture = subject.Assemblies.Single();
        fixture.GetType("NodaTime.LocalDate").ShouldNotBeNull().ShouldNotBe(typeof(NodaTime.LocalDate));
        fixture.GetType("NodaTime.Instant").ShouldNotBeNull().ShouldNotBe(typeof(NodaTime.Instant));

        var violations = ArchitectureRules.IntegrationEvents(subject);
        violations.ShouldReport("FxBirthdayRecordedV1.Birthday", "is LocalDate");
        violations.ShouldReport("FxBirthdayRecordedV1.SeenAt", "is Instant");
        violations.ShouldReport("FxBirthdayRecordedV1.ClockedAt", "is LocalDateTime");
        violations.ShouldNotReport("FxBirthdayRecordedV1.EmployeeId");
    }

    [Fact]
    public void PRV_002_R7_reports_an_integration_event_whose_folder_and_namespace_are_written_in_lower_case()
    {
        var subject = Fixtures.Subject(Fixtures.R7LowercaseContracts);

        // The evasion is real: folder and namespace agree ("integrationevents"), so the folder rule says nothing, and the event is in the model under that namespace.
        ArchitectureRules.FolderNamespace(Fixtures.ProjectsOf(Fixtures.R7LowercaseContracts)).ShouldBeNone("Folder = namespace on the lower-case fixture");
        subject.TypesOf(Fixtures.R7LowercaseContracts).ShouldContain(t => t.FullName == "Jornada.Modules.FxR7Lowercase.Contracts.integrationevents.FxLowercaseRegisteredV1");

        var violations = ArchitectureRules.IntegrationEvents(subject);
        violations.ShouldReport("FxLowercaseRegisteredV1.Curp", "String", "personal data");
        violations.ShouldNotReport("FxLowercaseRegisteredV1.UserId");
    }

    [Fact]
    public void R7_accepts_ids_enumerations_instants_booleans_integers_and_collections_of_those()
    {
        ArchitectureRules.IntegrationEvents(Fixtures.Subject(Fixtures.CleanContracts)).ShouldBeNone("Rule 7 on the clean fixture");
    }

    [Fact]
    public void PRV_002_R7_accepts_an_event_that_inherits_only_ids_numbers_and_enumerations_from_its_base()
    {
        var subject = Fixtures.Subject(Fixtures.CleanContracts);

        // The inheritance is real: the clean event derives from a base record that carries a strongly typed id and a byte.
        var removed = subject.Assemblies.Single().GetType("Jornada.Modules.FxClean.Contracts.IntegrationEvents.FxThingRemovedV1");
        removed.ShouldNotBeNull().BaseType.ShouldNotBeNull().Name.ShouldBe("FxThingEventBase");

        ArchitectureRules.IntegrationEvents(subject).ShouldBeNone("Rule 7 on a clean event with a clean base");
    }

    // ---------------------------------------------------------------- Shape of a module

    [Fact]
    public void Module_surface_reports_a_public_type_besides_the_module_class()
    {
        var violations = ArchitectureRules.ModuleSurface(Fixtures.Subject(Fixtures.Provider), ModuleCatalog.Expected);

        violations.ShouldReport(Fixtures.Provider, "public type Jornada.Modules.FxProvider.FxProviderInternalService");
        violations.Count.ShouldBe(1);
    }

    [Fact]
    public void Module_surface_accepts_the_clean_module_and_reports_a_schema_that_differs_from_the_table()
    {
        var subject = Fixtures.Subject(Fixtures.Clean, Fixtures.CleanContracts);

        ArchitectureRules.ModuleSurface(subject, ModuleCatalog.Expected).ShouldBeNone("Module surface on the clean fixture");

        // The same module declared in the table with another schema: the rule compares them.
        var wrongTable = new[] { new ExpectedModule("FxClean", "other") };
        ArchitectureRules.ModuleSurface(subject, wrongTable).ShouldReport("FxCleanModule.Schema is 'fxclean'", "assigns 'other'");
    }

    [Fact]
    public void Expected_modules_reports_a_missing_module_and_one_that_is_not_in_the_table()
    {
        var subject = Fixtures.Subject(Fixtures.Clean, Fixtures.CleanContracts);

        var violations = ArchitectureRules.ExpectedModules(subject, ModuleCatalog.Expected);

        violations.ShouldReport("Module FxClean is not in the table of 05 §3.2");
        violations.ShouldReport("Module Platform", "has no implementation assembly");
        violations.ShouldReport("Module Integrity", "has no contracts assembly");
    }

    // ---------------------------------------------------------------- Helpers

    private static ArchitectureSubject RealCycleSubject() =>
        Fixtures.Subject(Fixtures.R6CycleA, Fixtures.R6CycleAContracts, Fixtures.R6CycleB, Fixtures.R6CycleBContracts);

    private static XDocument Project(string items) =>
        XDocument.Parse($"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{items}</ItemGroup></Project>");

    private static MsBuildFile Msbuild(string path, string items) => new(path, Project(items));

    private static AssemblyGraph Graph(string[] firstParty, params (string Assembly, string[] References)[] entries) =>
        new(
            entries.ToDictionary(e => e.Assembly, e => (IReadOnlyList<string>)e.References, StringComparer.Ordinal),
            new HashSet<string>(firstParty, StringComparer.Ordinal));
}
