using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The issuer of Jornada.Identity whose access tokens the API accepts (05 §8.1; BLK-F0-006 part 3a): outside Development it comes from the configuration, as
/// an absolute HTTPS URI, or the host does not start; in Development, without it, the identity host of launchSettings.
/// </summary>
public sealed class IdentityAuthorityTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://id.jornada.test/")]
    [InlineData("id.jornada.test")]
    public void Outside_development_the_api_refuses_to_start_without_the_https_issuer_of_the_identity_provider(string? authority)
    {
        using var factory = new ProductionApiFactory().WithWebHostBuilder(host => host.UseSetting("Identity:Authority", authority));

        Should.Throw<Exception>(() => factory.CreateClient()).ToString().ShouldContain("Identity:Authority");
    }

    [Fact]
    public void The_production_host_starts_with_the_https_issuer()
    {
        using var factory = new ProductionApiFactory().WithWebHostBuilder(host => host.UseSetting("Identity:Authority", "https://id.jornada.test/"));

        Should.NotThrow(() => factory.CreateClient().Dispose());
    }
}
