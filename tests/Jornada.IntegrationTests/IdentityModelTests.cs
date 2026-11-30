using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The model of <see cref="JornadaIdentityDbContext"/> is the one of its migrations however the context is built: registered for a host (which may never
/// configure Identity) or created by the migrator without a service provider. The stores of Identity read their schema version from the service provider;
/// a model without passkeys would leave the table of the migration unmapped. No database: the model is compared with the snapshot of the migrations. Each test
/// turns off the caching of the internal service provider of EF Core, so the model it checks is built by it and not taken from the cache of the process.
/// </summary>
public sealed class IdentityModelTests
{
    [Fact]
    public void The_context_registered_for_a_host_that_never_configured_identity_matches_the_migrations()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new SqlConnectionStringSource(() => "Server=model-only;Database=jornada"));
        services.AddJornadaIdentityStore();

        // Each context builds its own model: the internal service provider of EF Core, and its model cache, are otherwise shared by the process, and a model
        // built by another test with the right schema version would hide a wrong one here.
        services.ConfigureDbContext<JornadaIdentityDbContext>(options => options.EnableServiceProviderCaching(false));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<JornadaIdentityDbContext>();

        context.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)).ShouldNotBeNull("IdentitySchemaVersions.Version3: the users have passkeys");
        context.Database.HasPendingModelChanges().ShouldBeFalse("the model is the one of the migrations");
    }

    [Fact]
    public void The_context_the_migrator_creates_without_a_service_provider_matches_the_migrations()
    {
        using var context = new JornadaIdentityDbContext(new DbContextOptionsBuilder<JornadaIdentityDbContext>()
            .UseSqlServer("Server=model-only;Database=jornada")
            .EnableServiceProviderCaching(false)
            .Options);

        context.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)).ShouldNotBeNull("IdentitySchemaVersions.Version3: the users have passkeys");
        context.Database.HasPendingModelChanges().ShouldBeFalse("the model is the one of the migrations");
    }
}
