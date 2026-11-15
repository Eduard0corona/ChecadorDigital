extern alias DbMigrator;
extern alias Identity;
extern alias Worker;

using System.Net;
using DbMigrator::Jornada.DbMigrator;
using Jornada.Application;
using Worker::Jornada.Worker;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The other three hosts of BLK-F0-003 start and do what the block promises: Identity answers its probes, the Worker composes the
/// ten modules into a valid container, and the DbMigrator logs and ends by itself. They live in this project because the Api tests
/// already carry the host infrastructure.
/// </summary>
public sealed class HostsSmokeTests
{
    [Fact]
    public async Task Identity_answers_health_and_alive_with_200()
    {
        await using var factory = new WebApplicationFactory<Identity::Program>();
        using var client = factory.CreateClient();

        using var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        using var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        health.StatusCode.ShouldBe(HttpStatusCode.OK);
        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_Api_and_Identity_hosts_do_not_advertise_the_web_server_in_a_Server_header()
    {
        // The in-memory TestServer does not write the header, so the setting is what is checked: Kestrel adds "Server: Kestrel" in
        // the real host unless AddServerHeader is off.
        await using var api = new ApiFactory();
        using var apiClient = api.CreateClient();
        await using var identity = new WebApplicationFactory<Identity::Program>();
        using var identityClient = identity.CreateClient();

        api.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader.ShouldBeFalse("Api");
        identity.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader.ShouldBeFalse("Identity");
    }

    [Fact]
    public async Task The_worker_builds_a_valid_container_with_the_ten_modules_and_starts_and_stops()
    {
        var builder = WorkerHost.CreateBuilder(["--environment", "Development"]);
        builder.Logging.ClearProviders();

        // Development validates scopes and the whole dependency graph when the host is built, so a module that registers something
        // it cannot resolve fails here.
        using var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);

        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetService(typeof(IDispatcher)).ShouldNotBeNull("the application layer");
        scope.ServiceProvider.GetService(typeof(IClock)).ShouldNotBeNull("the time services (ADR-015)");
        scope.ServiceProvider.GetService(typeof(HealthCheckService)).ShouldNotBeNull("the service defaults (health checks)");

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_migrator_logs_that_there_is_nothing_to_migrate_and_ends_by_itself()
    {
        var logs = new CapturingLoggerProvider();
        var builder = MigratorHost.CreateBuilder([]);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);

        using var host = builder.Build();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        // RunAsync returns only when the host stops: the runner must stop it, otherwise the token above cancels and the test fails.
        await host.RunAsync(timeout.Token);

        timeout.IsCancellationRequested.ShouldBeFalse("the migrator must end by itself, not because the test gave up waiting");
        logs.Entries.ShouldContain(static e => e.Message == "Sin migraciones todavía (BLK-F0-004).");
    }
}
