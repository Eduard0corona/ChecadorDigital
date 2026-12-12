using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The issuer of Jornada.Identity whose access tokens the API accepts and the secret of the BFF client (05 §8.1–§8.2; BLK-F0-006 parts 3a and 3b): outside
/// Development both come from the configuration (the issuer as an absolute HTTPS URI), or the host does not start; in Development, without them, the
/// identity host of launchSettings and no web sign-in.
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

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Outside_development_the_api_refuses_to_start_without_the_secret_of_its_bff_client(string? secret)
    {
        using var factory = new ProductionApiFactory().WithWebHostBuilder(host => host.UseSetting("Identity:Bff:ClientSecret", secret));

        Should.Throw<Exception>(() => factory.CreateClient()).ToString().ShouldContain("Identity:Bff:ClientSecret");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://kv-jornada-test.vault.azure.net/")]
    public void Outside_development_the_api_refuses_to_start_without_the_key_vault_of_the_tenant_keys(string? vault)
    {
        // ADR-004: outside Development the KEK of every tenant lives in Key Vault; there are no local keys to fall back on.
        using var factory = new ProductionApiFactory().WithWebHostBuilder(host => host.UseSetting("Encryption:KeyVaultUri", vault));

        Should.Throw<Exception>(() => factory.CreateClient()).ToString().ShouldContain("Encryption:KeyVaultUri");
    }

    [Fact]
    public void The_production_host_starts_with_the_https_issuer()
    {
        using var factory = new ProductionApiFactory().WithWebHostBuilder(host => host.UseSetting("Identity:Authority", "https://id.jornada.test/"));

        Should.NotThrow(() => factory.CreateClient().Dispose());
    }
}
