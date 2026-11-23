using Jornada.ArchitectureTests.Rules;
using Jornada.ArchitectureTests.Support;
using Shouldly;

namespace Jornada.ArchitectureTests;

/// <summary>Purity of SharedKernel and Application: "Sin EF Core, ASP.NET Core ni Azure SDK" (BLK-F0-003, finding R3 7.8).</summary>
public partial class FixtureTests
{
    [Fact]
    public void R2_reports_a_building_block_that_uses_ef_core_and_asp_net_core_and_declares_the_azure_sdk_in_its_project_file()
    {
        var violations = ArchitectureRules.BuildingBlockPurity(Fixtures.Subject(Fixtures.BlockViolator), [Fixtures.BlockViolator]);

        // The code level: the compiled types.
        violations.ShouldReport("ImpureWithEfCore", "depends on EF Core", "Microsoft.EntityFrameworkCore.DbContext");
        violations.ShouldReport("ImpureWithAspNetCore", "depends on ASP.NET Core", "Microsoft.AspNetCore.Http.HttpContext");

        // The project file: what the compiler elides still ships. Azure.Core is never used by the code, so only this level sees it.
        violations.ShouldReport("the project of Jornada.FxBlockViolator declares <PackageReference> Azure.Core (Azure SDK)");
        violations.ShouldReport("the project of Jornada.FxBlockViolator declares <FrameworkReference> Microsoft.AspNetCore.App (ASP.NET Core)");
        violations.ShouldReport("the project of Jornada.FxBlockViolator declares <PackageReference> Microsoft.EntityFrameworkCore.Relational (EF Core)");
        violations.ShouldNotReport("depends on Azure SDK");

        // A host and a module: a building block references only other building blocks, and what a host carries (ASP.NET Core, the Azure SDK) flows through the block.
        violations.ShouldReport("[building block, type dependency]", "ImpureWithHost", "Jornada.ServiceDefaults.PseudonymizationOptions of Jornada.ServiceDefaults", "only other building blocks");
        violations.ShouldReport("[building block, assembly reference]", "Jornada.FxBlockViolator references Jornada.ServiceDefaults", "only other building blocks");
        violations.ShouldReport("the project of Jornada.FxBlockViolator declares <ProjectReference> Jornada.ServiceDefaults", "only other building blocks");
        violations.ShouldReport("the project of Jornada.FxBlockViolator declares <ProjectReference> Jornada.Modules.FxProvider", "only other building blocks");

        // The reference to the module is never used by the code, so the compiler elided it: only the project file level sees it.
        violations.ShouldNotReport("references Jornada.Modules.FxProvider");
        violations.ShouldNotReport("depends on Jornada.Modules.FxProvider");
    }

    [Fact]
    public void R2_accepts_a_building_block_that_uses_metrics_classification_logging_di_abstractions_and_nodatime()
    {
        var subject = Fixtures.Subject(Fixtures.BlockClean);

        // The allowed technologies are really used by the clean fixture (what SharedKernel and Application use).
        var targets = subject.TypesOf(Fixtures.BlockClean).SelectMany(t => t.Dependencies).Select(d => d.Target.FullName).ToList();
        targets.ShouldContain(name => name.StartsWith("System.Diagnostics.Metrics.Counter", StringComparison.Ordinal));
        targets.ShouldContain(name => name.StartsWith("Microsoft.Extensions.Logging.", StringComparison.Ordinal));
        targets.ShouldContain(name => name.StartsWith("Microsoft.Extensions.DependencyInjection.", StringComparison.Ordinal));
        targets.ShouldContain(name => name.StartsWith("Jornada.SharedKernel.Privacy.", StringComparison.Ordinal));
        targets.ShouldContain(name => name.StartsWith("NodaTime.", StringComparison.Ordinal));

        ArchitectureRules.BuildingBlockPurity(subject, [Fixtures.BlockClean]).ShouldBeNone("Purity of the clean building block");

        // Clean for R9 too: it uses the platform meter and creates none (a clean fixture that another rule reports would teach the wrong pattern).
        ArchitectureRules.TelemetryOwnership(subject).ShouldBeNone("Rule R9 on the clean building block");
    }

    [Fact]
    public void R2_accepts_a_building_block_that_references_only_other_building_blocks()
    {
        var subject = Fixtures.Subject(Fixtures.BlockClean);

        // The allowed reference is real, at the three levels: the project file, the assembly and the types it uses.
        RepoFiles.ProjectReferencesOf(RepoFiles.FindProject(Fixtures.BlockClean)!).ShouldContain("Jornada.SharedKernel");
        subject.Assemblies.Single().GetReferencedAssemblies().Select(r => r.Name).ShouldContain("Jornada.SharedKernel");
        subject.TypesOf(Fixtures.BlockClean).SelectMany(t => t.Dependencies).ShouldContain(d => ArchitectureSubject.SimpleAssemblyName(d.Target) == "Jornada.SharedKernel");

        ArchitectureRules.BuildingBlockPurity(subject, [Fixtures.BlockClean]).ShouldBeNone("Purity of the clean building block");
    }

    [Fact]
    public void R2_building_block_may_reference_only_the_building_blocks_of_the_list_it_is_given()
    {
        // The same clean block with another list: SharedKernel is no longer a building block here, so the reference is reported at the three levels.
        var violations = ArchitectureRules.BuildingBlockPurity(Fixtures.Subject(Fixtures.BlockClean), [Fixtures.BlockClean], allowedBuildingBlocks: ["Jornada.Other"]);

        violations.ShouldReport("[building block, type dependency]", "Jornada.SharedKernel", "only other building blocks (Jornada.Other)");
        violations.ShouldReport("[building block, assembly reference]", "references Jornada.SharedKernel");
        violations.ShouldReport("declares <ProjectReference> Jornada.SharedKernel");
    }

    [Fact]
    public void R2_building_block_project_file_references_only_other_building_blocks_even_in_a_list_and_ignores_the_case_of_names()
    {
        var violations = ArchitectureRules.BuildingBlockPurityOfProjectFile(
            "Jornada.Application",
            Project(
                """
                <ProjectReference Include="..\Jornada.SharedKernel\Jornada.SharedKernel.csproj" />
                <ProjectReference Include="..\..\Hosts\Jornada.ServiceDefaults\Jornada.ServiceDefaults.csproj;
                                           ..\..\Modules\Organization\Jornada.Modules.Organization\Jornada.Modules.Organization.csproj" />
                <ProjectReference Include="..\Jornada.Infrastructure\Jornada.Infrastructure.csproj" />
                <ProjectReference Include="..\..\Tools\Other.Helper\Other.Helper.csproj" />
                <ProjectReference Include="..\JORNADA.SHAREDKERNEL\jornada.sharedkernel.csproj" />
                <PackageReference Include="azure.core" />
                <PackageReference Include="MICROSOFT.EntityFrameworkCore.SqlServer" />
                """));

        const string only = "a building block references only other building blocks (Jornada.SharedKernel)";
        violations.ShouldReport("declares <ProjectReference> Jornada.ServiceDefaults", only);
        violations.ShouldReport("declares <ProjectReference> Jornada.Modules.Organization", only);
        violations.ShouldReport("declares <ProjectReference> Jornada.Infrastructure", only, "Infrastructure is not one");
        violations.ShouldReport("declares <ProjectReference> Other.Helper", only);
        violations.ShouldReport("<PackageReference> azure.core (Azure SDK)");
        violations.ShouldReport("<PackageReference> MICROSOFT.EntityFrameworkCore.SqlServer (EF Core)");
        violations.ShouldNotReport("SharedKernel>");
        violations.ShouldNotReport("SHAREDKERNEL");
        violations.Count.ShouldBe(6);
    }

    [Fact]
    public void R2_reports_a_building_block_that_is_not_among_the_inspected_assemblies_instead_of_passing_vacuously()
    {
        var violations = ArchitectureRules.BuildingBlockPurity(Fixtures.Subject(Fixtures.BlockClean), ["Jornada.Renamed"]);

        violations.ShouldReport("Jornada.Renamed", "is not among the assemblies under inspection");
    }

    [Fact]
    public void R2_building_block_project_file_reports_forbidden_items_hidden_in_a_list_and_accepts_the_allowed_ones()
    {
        var violations = ArchitectureRules.BuildingBlockPurityOfProjectFile(
            "Jornada.SharedKernel",
            Project(
                """
                <PackageReference Include="NodaTime; Microsoft.EntityFrameworkCore" />
                <PackageReference Include="Microsoft.Extensions.Compliance.Abstractions" />
                <PackageReference Include="Azure.Identity" />
                <FrameworkReference Include="Microsoft.AspNetCore.App" />
                <ProjectReference Include="..\Microsoft.AspNetCore.Fake\Microsoft.AspNetCore.Fake.csproj" />
                <frameworkreference include="Microsoft.AspNetCore.App.Lower" />
                <PACKAGEREFERENCE INCLUDE="Azure.Storage.Blobs" />
                """));

        violations.ShouldReport("<PackageReference> Microsoft.EntityFrameworkCore (EF Core)");
        violations.ShouldReport("<PackageReference> Azure.Identity (Azure SDK)");
        violations.ShouldReport("<FrameworkReference> Microsoft.AspNetCore.App (ASP.NET Core)");
        violations.ShouldReport("<ProjectReference> Microsoft.AspNetCore.Fake (ASP.NET Core)");

        // MSBuild does not tell case in item types nor in attribute names: these are a FrameworkReference and a PackageReference all the same.
        violations.ShouldReport("<FrameworkReference> Microsoft.AspNetCore.App.Lower (ASP.NET Core)");
        violations.ShouldReport("<PackageReference> Azure.Storage.Blobs (Azure SDK)");
        violations.ShouldNotReport("NodaTime");
        violations.ShouldNotReport("Compliance");
        violations.Count.ShouldBe(6);
    }

    [Fact]
    public void R2_building_block_tells_a_first_party_project_from_the_allowed_ones_ignoring_case_in_the_prefix_the_name_and_the_list()
    {
        string[] allowed = ["Jornada.SharedKernel", "Jornada.Application"];

        // A project of the repository that is not an allowed building block, whatever the capitals of its name (an assembly reference or a project spelled by hand).
        ArchitectureRules.IsProjectOutsideBuildingBlocks("Jornada.Api", "Jornada.SharedKernel", allowed).ShouldBeTrue();
        ArchitectureRules.IsProjectOutsideBuildingBlocks("jornada.api", "Jornada.SharedKernel", allowed).ShouldBeTrue("the prefix is compared ignoring case");
        ArchitectureRules.IsProjectOutsideBuildingBlocks("JORNADA.MODULES.PLATFORM", "Jornada.SharedKernel", allowed).ShouldBeTrue();
        ArchitectureRules.IsProjectOutsideBuildingBlocks("Jornada.Infrastructure", "Jornada.SharedKernel", allowed).ShouldBeTrue("Infrastructure carries EF Core and is not an allowed block");

        // The allowed building blocks, itself, and what is not a project of the repository: not outside.
        ArchitectureRules.IsProjectOutsideBuildingBlocks("Jornada.Application", "Jornada.SharedKernel", allowed).ShouldBeFalse();
        ArchitectureRules.IsProjectOutsideBuildingBlocks("JORNADA.APPLICATION", "Jornada.SharedKernel", allowed).ShouldBeFalse("the list is compared ignoring case");
        ArchitectureRules.IsProjectOutsideBuildingBlocks("jornada.sharedkernel", "Jornada.SharedKernel", allowed).ShouldBeFalse("itself, whatever the capitals");
        ArchitectureRules.IsProjectOutsideBuildingBlocks("NodaTime", "Jornada.SharedKernel", allowed).ShouldBeFalse("a package is not a project of the repository");
        ArchitectureRules.IsProjectOutsideBuildingBlocks("Jornadax", "Jornada.SharedKernel", allowed).ShouldBeFalse("the prefix has its dot");
        ArchitectureRules.IsProjectOutsideBuildingBlocks(null, "Jornada.SharedKernel", allowed).ShouldBeFalse();
    }
}
