using Jornada.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>A Production host never starts with commands that would run without a transaction (BLK-F0-004, note of <see cref="IUnitOfWork"/>).</summary>
public sealed class UnitOfWorkStartupGuardTests
{
    [Theory]
    [InlineData("Production", false, false)]
    [InlineData("Production", true, true)]
    [InlineData("Development", true, false)]
    [InlineData("Staging", true, false)]
    public async Task A_production_host_with_the_pass_through_unit_of_work_does_not_start(string environment, bool passThroughAfter, bool refused)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        services.AddJornadaPersistence(new ConfigurationBuilder().Build());
        if (passThroughAfter)
        {
            services.RemoveAll<IUnitOfWork>();
            services.AddPassThroughUnitOfWork();
        }

        await using var provider = services.BuildServiceProvider();
        var guards = provider.GetServices<IHostedService>().ToList();
        guards.ShouldNotBeEmpty("AddJornadaPersistence registers the guard");

        var start = () => Task.WhenAll(guards.Select(guard => guard.StartAsync(TestContext.Current.CancellationToken)));
        if (refused)
        {
            (await Should.ThrowAsync<InvalidOperationException>(start)).Message.ShouldContain("without a transaction");
        }
        else
        {
            await start();
        }
    }
}
