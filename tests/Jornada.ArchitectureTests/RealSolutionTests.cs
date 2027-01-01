using System.Text.Json;
using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>
/// The architecture rules of 05 §3.4 (and the shape of 05 §3.3) applied to the real solution: every assembly under <c>src/**</c>
/// must have zero violations. (The plan calls these the "SobreLaSolucionReal" tests; <see cref="FixtureTests"/> are the "SobreFixtures"
/// ones, which prove that each rule fires.)
/// </summary>
public class RealSolutionTests
{
    private static readonly string[] CSharpExtensions = [".cs"];

    [Fact]
    public void Every_project_under_src_is_loaded_and_its_assembly_name_is_unique()
    {
        var names = RealSolution.ProjectNames;

        names.ShouldNotBeEmpty();
        names.Distinct(StringComparer.Ordinal).Count().ShouldBe(names.Count, "two projects under src/ share an assembly name");
        RealSolution.Subject.AssemblyNames.Order(StringComparer.Ordinal).ShouldBe(names);
    }

    [Fact]
    public void The_projects_the_rules_inspect_are_exactly_the_projects_jornada_slnx_lists_under_src()
    {
        // The list of inspected projects comes from a walk of src/ that skips bin, obj, node_modules... : the solution that the CI builds is the second witness of what is part of the product.
        // The rule first (its report names the project that differs), then the arithmetic that makes the check not vacuous.
        ArchitectureRules.InspectedProjectsMatchTheSolution(RealSolution.Projects, SolutionFile.Projects, "src/").ShouldBeNone("Inspection: the projects found under src/ and the ones Jornada.slnx lists");

        SolutionFile.Projects.Count(path => path.StartsWith("src/", StringComparison.Ordinal)).ShouldBeGreaterThan(20, "the solution lists the hosts, the building blocks and the twenty module projects");
        RealSolution.Projects.Count.ShouldBe(SolutionFile.Projects.Count(path => path.StartsWith("src/", StringComparison.Ordinal)));
    }

    [Fact]
    public void Every_project_that_a_project_under_src_references_is_one_of_the_inspected_projects()
    {
        // The projects MSBuild resolved for each project of src/ (obj/project.assets.json) are all projects of src/: no code is linked into the product that no rule reads
        // (a project of tools/, one in a folder the walk skips, one named like a building block but kept elsewhere).
        var host = RealSolution.Projects.Single(p => p.AssemblyName == "Jornada.Api");
        ProjectAssets.ResolvedProjectReferencePaths(RepoRoot.PathOf(host.RelativePath.Split('/'))).ShouldNotBeNull().Count.ShouldBeGreaterThan(2, "the Api references its modules and building blocks, so the check is not vacuous");

        ArchitectureRules.ProjectReferencesStayInspected(RealSolution.Projects).ShouldBeNone("Inspection: the projects that src/ references (05 §3.4 rules 1 to 9 read src/ only)");
    }

    [Fact]
    public void The_model_has_the_types_of_every_module_so_the_rules_are_not_vacuous()
    {
        foreach (var expected in ModuleCatalog.Expected)
        {
            var moduleName = $"Jornada.Modules.{expected.Name}.{expected.Name}Module";
            RealSolution.Subject.TypesOf($"Jornada.Modules.{expected.Name}")
                .Select(t => t.FullName)
                .ShouldContain(moduleName, $"the ArchUnitNET model does not contain {moduleName}");
        }
    }

    [Fact]
    public void The_solution_has_exactly_the_ten_modules_of_the_architecture_table_each_with_its_contracts()
    {
        ArchitectureRules.ExpectedModules(RealSolution.Subject, ModuleCatalog.Expected).ShouldBeNone("Expected modules (05 §3.2)");
        ModuleCatalog.Expected.Count.ShouldBe(10);
    }

    [Fact]
    public void The_world_of_modules_is_closed_no_project_is_named_like_a_module_without_being_one()
    {
        // A project that starts with Jornada.Modules. but is not a module or its contracts (a third "Infrastructure" project) would be exempt from every module rule.
        ArchitectureRules.ClosedModuleWorld(RealSolution.Projects, "src/Modules/").ShouldBeNone("Module world (05 §3.3)");
        RealSolution.Projects.Count(p => p.RelativePath.StartsWith("src/Modules/", StringComparison.Ordinal)).ShouldBe(2 * ModuleCatalog.Expected.Count);
    }

    [Fact]
    public void Each_module_exposes_only_its_module_class_with_Add_Map_and_the_schema_of_the_table()
    {
        ArchitectureRules.ModuleSurface(RealSolution.Subject, ModuleCatalog.Expected).ShouldBeNone("Module surface (05 §3.3)");
    }

    [Fact]
    public void R1_a_module_references_only_building_blocks_and_contracts_never_the_internals_of_another_module()
    {
        ArchitectureRules.ModuleBoundaries(RealSolution.Subject).ShouldBeNone("Rule 1 (05 §3.4)");
    }

    [Fact]
    public void R1_the_exceptions_are_integrity_and_reporting_and_the_library_of_the_ledger_which_reaches_no_other_project_of_the_repository()
    {
        // ADR-IMP-002 (propuesto): the exception is closed (Integrity, which seals the ledger, and Reporting, which writes the evidence package of BLK-F1-030
        // part 30d-1; one library), and the library adds no path to another module: no project reference in its project file nor in what MSBuild resolved for
        // it (a Directory.Build.props, an Import or a wildcard the text does not show, and that the metadata omits when nothing uses it), and no Jornada.*
        // assembly in its metadata (LedgerSpecificationTests also checks it references only the framework). Without the restore output, or without its
        // projectReferences section, the test fails closed: "empty" counts only after the section was read.
        ArchitectureRules.ModuleLibraries.Select(entry => $"{entry.Key} -> {string.Join(", ", entry.Value)}")
            .ShouldBe(["Integrity -> Jornada.Verifier", "Reporting -> Jornada.Verifier"]);

        var project = RepoFiles.FindProject("Jornada.Verifier").ShouldNotBeNull("the library of jornada-ledger/v1 and jornada-audit/v1 lives under src/");
        RepoFiles.ProjectReferencesOf(project).ShouldBeEmpty();
        ProjectAssets.ReadProjectReferences(project).ShouldNotBeNull("Jornada.Verifier has no restore output, or it has no projectReferences section to read")
            .ShouldBeEmpty();
        var library = RealSolution.Subject.Assemblies.Single(assembly => ArchitectureSubject.NameOf(assembly) == "Jornada.Verifier");
        library.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => name is not null && name.StartsWith("Jornada.", StringComparison.OrdinalIgnoreCase))
            .ShouldBeEmpty();
    }

    [Fact]
    public void R1_the_cli_jornada_verify_reaches_only_the_library_of_the_ledger_and_no_module_host_or_building_block()
    {
        // BLK-F1-031 part 31b-1: jornada-verify is what a third party runs without the platform (SEC-009, RF-AUT-004), so it reaches the library that
        // verifies (Jornada.Verifier) and the base library of .NET, and nothing else of the repository: in its project file, in what MSBuild resolved for
        // it (fails closed without the restore output) and in the metadata of its assembly. The library itself reaches no project (the test above).
        var project = RepoFiles.FindProject("Jornada.Verifier.Cli").ShouldNotBeNull("the CLI jornada-verify lives under src/Tools/");
        RepoFiles.ProjectReferencesOf(project).ShouldBe(["Jornada.Verifier"]);
        ProjectAssets.ReadProjectReferences(project).ShouldNotBeNull("Jornada.Verifier.Cli has no restore output, or it has no projectReferences section to read")
            .ShouldBe(["Jornada.Verifier"]);
        var cli = RealSolution.Subject.Assemblies.Single(assembly => ArchitectureSubject.NameOf(assembly) == "Jornada.Verifier.Cli");
        cli.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => name is not null && name.StartsWith("Jornada.", StringComparison.OrdinalIgnoreCase))
            .ShouldBe(["Jornada.Verifier"]);

        // Every assembly the CLI references, not only those of the repository (review of #361): the library and the base library of .NET, so that no
        // package reaches the CLI through a transitive reference that the filter above would not see.
        cli.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .ShouldAllBe(name => name == "Jornada.Verifier" || name == "System" || name == "netstandard" || name.StartsWith("System.", StringComparison.Ordinal));

        // And what NuGet resolved for it (SEC-053 keeps a lockfile per project): the project of the library and the analyzer that Directory.Build.props
        // gives every project, nothing else.
        using var lockFile = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(project)!, "packages.lock.json")));
        var framework = lockFile.RootElement.GetProperty("dependencies").EnumerateObject().ShouldHaveSingleItem("the CLI targets one framework");
        framework.Value.EnumerateObject()
            .Select(dependency => $"{dependency.Name}: {dependency.Value.GetProperty("type").GetString()}")
            .ShouldBe(["Microsoft.CodeAnalysis.BannedApiAnalyzers: Direct", "jornada.verifier: Project"]);
        RepoFiles.MsBuild.Single(file => file.RelativePath == "Directory.Build.props").Document
            .Descendants("PackageReference")
            .Select(reference => (string?)reference.Attribute("Include"))
            .ShouldBe(["Microsoft.CodeAnalysis.BannedApiAnalyzers"], "the analyzer every project gets is the only package Directory.Build.props adds");
    }

    [Fact]
    public void R1_no_props_or_targets_file_lives_under_src_modules_and_no_build_props_sits_between_it_and_the_root()
    {
        // A props or targets file under src/Modules/ (or a Directory.Build.props above it, below the root) is imported by the projects of modules and can add references
        // that no project file shows. The rule first (its report names the file), then what makes the check not vacuous: the files of the repository are read from disk, the root
        // Directory.Build.props is among them and so are the twenty project files of the modules.
        ArchitectureRules.ModuleBuildFiles(RepoFiles.MsBuild, "src/Modules/").ShouldBeNone("Rule 1: MSBuild files that every module imports without saying so (05 §3.4)");

        RepoFiles.MsBuild.Select(file => file.RelativePath).ShouldContain("Directory.Build.props");
        RepoFiles.MsBuild.Count(file => file.RelativePath.StartsWith("src/Modules/", StringComparison.Ordinal)).ShouldBe(2 * ModuleCatalog.Expected.Count);
    }

    [Fact]
    public void R1_every_module_project_was_restored_and_what_msbuild_resolved_for_it_is_what_its_project_file_says()
    {
        // The references MSBuild resolved (obj/project.assets.json) are the second witness of rules 1 and 6; the real modules must have it, and for them it agrees with the text.
        var modules = RealSolution.Projects.Where(p => ModuleAssemblyName.TryParse(p.AssemblyName, out _)).ToList();
        modules.Count.ShouldBe(2 * ModuleCatalog.Expected.Count);
        foreach (var project in modules)
        {
            ModuleAssemblyName.TryParse(project.AssemblyName, out var module).ShouldBeTrue();
            var path = RepoFiles.FindProject(project.AssemblyName).ShouldNotBeNull();
            var resolved = ProjectAssets.ResolvedProjectReferences(path).ShouldNotBeNull($"{project.AssemblyName} has no restore output");
            resolved.ShouldBe([.. RepoFiles.ProjectReferencesOf(path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], $"{project.AssemblyName}: resolved references and literal ProjectReference items");
            if (!module.IsContracts)
            {
                resolved.ShouldContain(module.ContractsName);
                resolved.ShouldContain("Jornada.SharedKernel");
            }
        }
    }

    [Fact]
    public void R2_domain_does_not_depend_on_ef_core_asp_net_core_or_the_azure_sdk()
    {
        ArchitectureRules.DomainPurity(RealSolution.Subject).ShouldBeNone("Rule 2 (05 §3.4)");
    }

    [Fact]
    public void R2_every_file_of_a_module_declares_the_namespace_of_its_folder_so_domain_is_found_by_namespace()
    {
        // Rule 2 finds Domain/ by the namespace {assembly}.Domain.; this is what makes folder and namespace the same thing (05 §3.3).
        var moduleProjects = RealSolution.Projects.Where(p => ModuleAssemblyName.TryParse(p.AssemblyName, out _)).ToList();
        moduleProjects.Count.ShouldBe(2 * ModuleCatalog.Expected.Count);
        moduleProjects.Where(p => !RepoFiles.Walk(p.DirectoryPath, CSharpExtensions).Any())
            .ShouldBeEmpty("every module project has source files, so the check is not vacuous");

        ArchitectureRules.FolderNamespace(RealSolution.Projects).ShouldBeNone("Folder = namespace in modules (05 §3.3, rule 2)");
    }

    [Fact]
    public void R2_shared_kernel_and_application_do_not_depend_on_ef_core_asp_net_core_or_the_azure_sdk()
    {
        // Their project files promise it ("Sin EF Core, ASP.NET Core ni Azure SDK"); SharedKernel uses Microsoft.Extensions.Compliance and
        // System.Diagnostics.Metrics, which stay allowed.
        ArchitectureRules.BuildingBlockPurity(RealSolution.Subject, ArchitectureRules.PureBuildingBlocks).ShouldBeNone("Purity of the building blocks (05 §3.4 rule 2)");
    }

    [Fact]
    public void R3_no_dbcontext_of_a_module_maps_tables_of_another_schema()
    {
        // The module contexts derive from TenantDbContext (BLK-F0-004), whose constructor takes an ITenantContext: the factory gives it a double. No module has
        // a DbContext yet (each block adds its own); the fixtures prove the rule builds one on TenantDbContext and fires.
        ArchitectureRules.SchemaOwnership(RealSolution.Subject, TenantContexts.Create).ShouldBeNone("Rule 3 (05 §3.4)");
    }

    [Fact]
    public void R4_the_assembly_graph_has_no_banned_library_and_no_direct_polly()
    {
        ArchitectureRules.BannedAssemblyReferences(RealSolution.Graph).ShouldBeNone("Rule 4 on assemblies (05 §3.4)");
    }

    [Fact]
    public void R4_no_project_or_props_file_declares_a_banned_package()
    {
        RepoFiles.MsBuild.ShouldNotBeEmpty();
        ArchitectureRules.BannedPackageDeclarations(RepoFiles.MsBuild).ShouldBeNone("Rule 4 on MSBuild files (05 §3.4)");
    }

    [Fact]
    public void R5_raw_sql_is_only_called_from_reader_classes()
    {
        ArchitectureRules.RawSql(RealSolution.Subject).ShouldBeNone("Rule 5 (05 §3.4)");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_the_contract_graph_matches_the_table_and_has_no_cycles()
    {
        ArchitectureRules.ContractGraph(RealSolution.Subject, ContractWhitelist.Official).ShouldBeNone("Rule 6 (05 §3.4, TST-089)");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_the_table_of_allowed_edges_is_itself_acyclic_and_never_lets_integrity_or_platform_consume_modules()
    {
        ArchitectureRules.CyclesOf(ContractWhitelist.Official).ShouldBeNone("Rule 6 table (05 §3.4)");
        ContractWhitelist.Official.All.Where(e => e.Consumer is "Integrity" or "Platform").ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_the_modules_that_chain_facts_reach_integrity_only_through_the_ledger_port()
    {
        // 05 §3.4 draws TimeTracking, Compliance and Attendance using IIntegrityLedger, and Reporting ("manifiestos") reaches the ledger (the cut) and the
        // evidence of the package (BLK-F1-030 part 30c); Organization ("bitácora") stays transversal until its contract exists (SUPUESTO in
        // ContractWhitelist.Official).
        var toIntegrity = ContractWhitelist.Official.All.Where(e => e.Provider == "Integrity" && e.Consumer != "Notifications").ToList();
        toIntegrity.Where(e => e.Edge.Kind == ContractEdgeKind.Port)
            .Select(e => $"{e.Consumer} -> {string.Join(", ", e.Edge.PortNamespaces)}")
            .Order(StringComparer.Ordinal)
            .ShouldBe(["Attendance -> Ledger", "Compliance -> Ledger", "Reporting -> Ledger, Evidence", "TimeTracking -> Ledger"]);
        toIntegrity.Where(e => e.Edge.Kind == ContractEdgeKind.Transversal).Select(e => e.Consumer).Order(StringComparer.Ordinal).ShouldBe(["Organization"]);
        toIntegrity.ShouldNotContain(e => e.Edge.Kind == ContractEdgeKind.Core, "Integrity is never an arrow of the acyclic graph");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_notifications_reaches_the_modules_only_through_their_events_and_they_reach_it_only_through_its_requests()
    {
        // 05 §3.4: Notifications consumes "Eventos de todos" and the recipient queries of Organization; "nadie depende de él salvo por INotificationRequests".
        var table = ContractWhitelist.Official;
        foreach (var (consumer, provider, edge) in table.All.Where(e => e.Consumer == "Notifications"))
        {
            if (provider == "Platform")
            {
                edge.Kind.ShouldBe(ContractEdgeKind.Core, "Platform.Contracts is consumable by every module");
                continue;
            }

            edge.Kind.ShouldBe(ContractEdgeKind.Port, $"{consumer} -> {provider}");
            edge.PortNamespaces.ShouldContain("IntegrationEvents", $"{consumer} -> {provider}");
            // Besides the events: the recipients of Organization, the retention part of Compliance, and the escalated occurrences of Attendance that the
            // notice of an escalated missing punch revalidates (03 RN-025; BLK-F1-021 part 21g-1).
            string[] extra = provider switch
            {
                "Organization" => ["Recipients"],
                "Compliance" => ["Retention"],
                "Attendance" => [.. ContractWhitelist.EscalatedOccurrencesOfAttendance],
                _ => [],
            };
            edge.PortNamespaces.ShouldBe(["IntegrationEvents", .. extra], ignoreOrder: true, $"{consumer} -> {provider}");
        }

        table.All.Count(e => e.Consumer == "Notifications").ShouldBe(9, "the other nine modules, each through its events (and Platform whole)");
        foreach (var (consumer, _, edge) in table.All.Where(e => e.Provider == "Notifications"))
        {
            edge.Kind.ShouldBe(ContractEdgeKind.Port, $"{consumer} -> Notifications");
            edge.PortNamespaces.ShouldBe(["NotificationRequests"], $"{consumer} -> Notifications");
        }

        table.All.Count(e => e.Provider == "Notifications").ShouldBe(7, "every business module (not Platform nor Integrity, which consume nothing)");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_of_the_queries_of_attendance_notifications_calls_only_the_two_of_the_escalated_occurrences()
    {
        // Review of #442 (thread 4958576360): the port names IAttendanceQueries whole, so the check of its types alone would let Notifications call the
        // attendance days or the workdays of an export. The port narrows the interface to two methods (R6_the_contract_graph_matches_the_table_… checks
        // every call against it); here, the calls of Notifications themselves, from the bodies of its async methods too.
        ContractWhitelist.Official.Find("Notifications", "Attendance")!.PortMethods.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            narrowed => narrowed.Key.ShouldBe("IAttendanceQueries"),
            narrowed => narrowed.Value.ShouldBe(["GetEscalatedOccurrenceAsync", "ListEscalatedOccurrencesAsync"]));

        const string Queries = "Jornada.Modules.Attendance.Contracts.IAttendanceQueries";
        var called = RealSolution.Subject.TypesOf("Jornada.Modules.Notifications")
            .SelectMany(static type => type.Dependencies.OfType<MethodCallDependency>())
            .Where(static call => call.TargetMember.DeclaringType.FullName == Queries)
            .Select(static call => call.TargetMember.Name[..call.TargetMember.Name.IndexOf('(', StringComparison.Ordinal)])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        called.ShouldBe(ContractWhitelist.AttendanceQueriesOfNotifications, "the revalidation of a notice (21g-1) and the reconciliation (21g-2)");
    }

    [Fact]
    [Trait("TST", "TST-089")]
    public void R6_requests_reaches_scheduling_only_through_the_calendar_of_the_approver_which_says_nothing_else_of_scheduling()
    {
        // ADR-020 §2 and §6 (e), 05 §3.4 (resolution of PA-F2-004-4; BLK-F2-004 part 4j-1): the engine of approvals reads of Scheduling only the calendar of
        // the approver, by a narrow contract that gives nothing of the subject. R6_the_contract_graph_matches_the_table_… checks every type Requests uses
        // against the port; here, that the port is that one namespace and that the namespace stays narrow.
        var edge = ContractWhitelist.Official.Find("Requests", "Scheduling").ShouldNotBeNull();
        edge.Kind.ShouldBe(ContractEdgeKind.Port, "Requests is no arrow of the whole contracts of Scheduling");
        edge.PortNamespaces.ShouldBe([ContractWhitelist.ApproverCalendarOfScheduling]);
        edge.PortMethods.ShouldBeEmpty();

        const string Port = "Jornada.Modules.Scheduling.Contracts.Approvers";
        typeof(Jornada.Modules.Scheduling.Contracts.Approvers.IApproverCalendar).Namespace.ShouldBe(Port, "the port names the namespace of the contract");
        var types = typeof(Jornada.Modules.Scheduling.Contracts.SchedulingContracts).Assembly.GetExportedTypes()
            .Where(static type => type.Namespace == Port || (type.Namespace?.StartsWith(Port + ".", StringComparison.Ordinal) ?? false))
            .ToList();
        types.Select(static type => type.Name).Order(StringComparer.Ordinal).ToList()
            .ShouldBe(
                ["ApproverCalendarLimits", "ApproverCalendarResult", "ApproverCalendarStatus", "ApproverDay", "ApproverDayKind", "IApproverCalendar"],
                "the narrow contract, and nothing else of Scheduling");

        // What the types of the port expose reaches no other type of Scheduling.Contracts (the context of a day, its work mode or its schedule).
        var exposed = types
            .SelectMany(static type => type.GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            .SelectMany(static member => member switch
            {
                System.Reflection.PropertyInfo property => [property.PropertyType],
                System.Reflection.FieldInfo field => [field.FieldType],
                System.Reflection.MethodInfo method => [method.ReturnType, .. method.GetParameters().Select(static parameter => parameter.ParameterType)],
                System.Reflection.ConstructorInfo constructor => constructor.GetParameters().Select(static parameter => parameter.ParameterType),
                System.Reflection.EventInfo @event => [@event.EventHandlerType!],
                _ => [],
            })
            // What a type of the port inherits is exposed too: its base and its interfaces (with their generic arguments, as IEquatable<T>), so a base
            // of Scheduling.Contracts outside the port cannot carry the context of a day in by inheritance (hallazgo 5114168802 de la revisión de #606).
            .Concat(types.SelectMany(static type => type.GetInterfaces().Prepend(type.BaseType).OfType<Type>()))
            .SelectMany(Unwrap)
            .Where(static type => type.Assembly == typeof(Jornada.Modules.Scheduling.Contracts.SchedulingContracts).Assembly)
            .Select(static type => type.FullName)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        exposed.ShouldAllBe(name => name != null && name.StartsWith(Port + ".", StringComparison.Ordinal), string.Join(", ", exposed));

        static IEnumerable<Type> Unwrap(Type type) =>
            type.HasElementType ? Unwrap(type.GetElementType()!) : [type, .. type.GenericTypeArguments.SelectMany(Unwrap)];
    }

    [Fact]
    public void R6_every_module_that_reaches_the_retention_part_of_compliance_reaches_the_events_of_the_legal_hold_too()
    {
        // 05 §3.4: the retention part of Compliance.Contracts (ILegalHoldQueries and the events LegalHoldPlacedV1/LegalHoldReleasedV1) is consumable by
        // every module; 07 §5.2 puts the events under IntegrationEvents, so the port names the two records besides the namespace Retention, and the enum
        // LegalHoldScopeCode, the type of the scopeType of LegalHoldPlacedV1, which a consumer names as soon as it keeps that value in a local.
        string[] retentionPart =
            ["Retention", "IntegrationEvents.LegalHoldPlacedV1", "IntegrationEvents.LegalHoldReleasedV1", "IntegrationEvents.LegalHoldScopeCode"];
        var toCompliance = ContractWhitelist.Official.All.Where(e => e.Provider == "Compliance").ToList();

        foreach (var (consumer, _, edge) in toCompliance.Where(e => e.Edge.Kind == ContractEdgeKind.Port))
        {
            edge.PortNamespaces.ShouldBeSubsetOf(
                consumer == "Notifications" ? ["IntegrationEvents", "Retention"] : retentionPart, $"{consumer} -> Compliance");
            if (consumer != "Notifications")
            {
                edge.PortNamespaces.ShouldBe(retentionPart, ignoreOrder: true, $"{consumer} -> Compliance");
            }
        }

        // Every module but Platform and Integrity, which consume nothing.
        toCompliance.Select(e => e.Consumer).Order(StringComparer.Ordinal)
            .ShouldBe(["Attendance", "Notifications", "Organization", "Reporting", "Requests", "Scheduling", "TimeTracking"]);
        toCompliance.Single(e => e.Consumer == "Attendance").Edge.Kind.ShouldBe(ContractEdgeKind.Core, "Attendance consumes the whole contracts of Compliance");
        typeof(Jornada.Modules.Compliance.Contracts.IntegrationEvents.LegalHoldPlacedV1).FullName
            .ShouldBe("Jornada.Modules.Compliance.Contracts.IntegrationEvents.LegalHoldPlacedV1", "the port names the record by its namespace and name");
        typeof(Jornada.Modules.Compliance.Contracts.IntegrationEvents.LegalHoldReleasedV1).FullName
            .ShouldBe("Jornada.Modules.Compliance.Contracts.IntegrationEvents.LegalHoldReleasedV1");
        typeof(Jornada.Modules.Compliance.Contracts.IntegrationEvents.LegalHoldScopeCode).FullName
            .ShouldBe("Jornada.Modules.Compliance.Contracts.IntegrationEvents.LegalHoldScopeCode");
        typeof(Jornada.Modules.Compliance.Contracts.IntegrationEvents.LegalHoldPlacedV1).GetProperty("ScopeType")!.PropertyType
            .ShouldBe(typeof(Jornada.Modules.Compliance.Contracts.IntegrationEvents.LegalHoldScopeCode), "the event carries the enum, so the port names it");
    }

    [Fact]
    public void R10_handlers_of_personal_data_use_only_the_connection_and_the_transaction_of_their_scope()
    {
        // No module implements a handler yet (33g-1 onwards): the rule runs over every assembly of src/ so that the first one is checked when it arrives.
        ArchitectureRules.PersonalDataHandlers(RealSolution.Subject).ShouldBeNone("Rule 10 (D28, BLK-F1-033 part 33c-2b)");
    }

    [Fact]
    public void R11_no_code_of_src_drops_the_tenant_filter_of_ef_core()
    {
        // CLAUDE.md invariant 1: a tenant table has row-level security and the named filter "Tenant" of TenantDbContext; IgnoreQueryFilters would leave only the first.
        ArchitectureRules.QueryFilterBypass(RealSolution.Subject).ShouldBeNone("Rule 11 (BLK-F0-004)");
    }

    [Fact]
    public void R11_is_not_vacuous_the_queries_of_the_modules_use_the_queryable_extensions_of_ef_core_and_no_use_is_reviewed()
    {
        // The rule looks for one method of EntityFrameworkQueryableExtensions; TimeTracking, where a mutation of BLK-F1-022 part 22a-2 put IgnoreQueryFilters and
        // passed every other test, calls others of that class (ToListAsync, AsNoTracking...), so the rule reads those calls in the real assemblies.
        RealSolution.Subject.TypesOf("Jornada.Modules.TimeTracking")
            .SelectMany(type => type.Dependencies.OfType<MethodCallDependency>())
            .Where(call => call.TargetMember.DeclaringType.FullName == "Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions")
            .ShouldNotBeEmpty();

        // The reviewed list starts empty: an entry is a decision, so it changes this test too.
        ReviewedQueryFilterBypasses.Official.ShouldBeEmpty();
    }

    [Fact]
    public void R7_integration_events_carry_only_ids_and_enumerations()
    {
        ArchitectureRules.IntegrationEvents(RealSolution.Subject).ShouldBeNone("Rule 7 (05 §3.5)");
    }

    [Fact]
    public void SEC_047_R8_log_parameters_that_can_identify_a_person_are_classified_or_reviewed()
    {
        // R8 (SEC-047): the building blocks, the hosts and the modules declare logs; a parameter that is neither classified nor of a closed type is in
        // ReviewedLogParameters, with the reason why it cannot identify a person.
        ArchitectureRules.LogClassification(RealSolution.Subject).ShouldBeNone("Rule R8 (SEC-047)");
    }

    [Fact]
    public void PRV_002_R9_only_shared_kernel_creates_meters_and_activity_sources()
    {
        // SUPUESTO R9 (PRV-002): the platform has one meter and one activity source (JornadaTelemetry); a second one would not pass through the closed list of tags.
        ArchitectureRules.TelemetryOwnership(RealSolution.Subject).ShouldBeNone("Rule R9 (PRV-002)");
    }

    [Fact]
    public void PRV_002_R9_is_not_vacuous_shared_kernel_does_create_the_one_meter_and_the_one_activity_source()
    {
        // With an empty allow list the rule sees what SharedKernel creates, and nothing else in src/ creates a meter: the rule can fail on the real assemblies.
        var violations = ArchitectureRules.TelemetryOwnership(RealSolution.Subject, []);

        violations.ShouldReport("Jornada.SharedKernel.Telemetry.JornadaTelemetry", "creates a Meter");
        violations.ShouldReport("Jornada.SharedKernel.Telemetry.JornadaTelemetry", "creates an ActivitySource");
        violations.ShouldAllBe(v => v.Contains(" in Jornada.SharedKernel:", StringComparison.Ordinal));
        ArchitectureRules.TelemetryOwners.ShouldBe(["Jornada.SharedKernel"]);
    }

    [Fact]
    public void The_hosts_are_part_of_the_inspected_solution()
    {
        // Rules 4 and 5 apply to the hosts too: they must be among the assemblies under inspection.
        RealSolution.Subject.AssemblyNames.ShouldContain("Jornada.Api");
        RealSolution.Subject.AssemblyNames.ShouldContain("Jornada.Worker");
        RealSolution.Subject.AssemblyNames.ShouldContain("Jornada.ServiceDefaults");
        RealSolution.Subject.AssemblyNames.ShouldContain("Jornada.SharedKernel");
        RealSolution.Subject.Architecture.Types.OfType<Class>().ShouldNotBeEmpty();
    }
}
