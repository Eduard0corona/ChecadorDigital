using Jornada.Application;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>The Api host registers and maps the ten modules of 05 §3.2, each from its own assembly (10 §3.1, BLK-F0-003).</summary>
public sealed class ModuleCompositionTests
{
    // Written out on purpose (order of 05 §3.2): adding, dropping or renaming a module must change this list too.
    private static readonly string[] ExpectedModules =
    [
        "Platform",
        "Organization",
        "Compliance",
        "Scheduling",
        "TimeTracking",
        "Attendance",
        "Requests",
        "Reporting",
        "Notifications",
        "Integrity",
    ];

    [Fact]
    public void The_host_lists_exactly_the_ten_modules()
    {
        ModuleRegistration.Modules.Select(static m => m.Name).ShouldBe(ExpectedModules);
    }

    [Fact]
    public void Each_entry_points_to_the_assembly_of_its_own_module()
    {
        foreach (var module in ModuleRegistration.Modules)
        {
            module.Assembly.GetName().Name.ShouldBe($"Jornada.Modules.{module.Name}");
        }
    }

    [Fact]
    public void The_Api_references_no_Contracts_assembly_directly()
    {
        // Contracts are consumed by modules, not by hosts (05 §3.4): hosts reference the modules and the building blocks.
        typeof(Program).Assembly.GetReferencedAssemblies()
            .Select(static a => a.Name)
            .Where(static n => n!.EndsWith(".Contracts", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    [Fact]
    public void Registering_and_mapping_the_modules_returns_the_same_builders_for_chaining()
    {
        var services = new ServiceCollection();
        var routes = WebApplication.CreateBuilder().Build();

        services.AddJornadaModules().ShouldBeSameAs(services);
        ((IEndpointRouteBuilder)routes).MapJornadaModules().ShouldBeSameAs(routes);
    }

    [Fact]
    public async Task The_real_host_starts_with_the_ten_modules_registered_and_resolves_the_dispatcher()
    {
        await using var factory = new ApiFactory();

        using var scope = factory.Services.CreateScope();

        scope.ServiceProvider.GetService(typeof(IDispatcher)).ShouldNotBeNull();
    }
}
