extern alias Identity;

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Identity::Jornada.Identity;
using Identity::Jornada.Identity.Oidc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The signing and encryption certificates of the identity host (05 §8.1, ADR-008 point 8): from Key Vault through the configuration, several per section
/// for the rotation with overlap; only Development runs without them (development certificates) or without its public origin. No database.
/// </summary>
public sealed class OidcCredentialsTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Outside_development_the_host_refuses_to_start_without_its_certificates(string environment)
    {
        var exception = Should.Throw<InvalidOperationException>(() => Compose(environment, new Dictionary<string, string?> { [IdentityServerSetup.IssuerKey] = Issuer }));

        exception.Message.ShouldContain(OidcCredentials.SigningSection);
    }

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Staging", null)]
    [InlineData("Production", "http://id.jornada.test/")]
    [InlineData("Development", "id.jornada.test")]
    public void Outside_development_the_host_needs_its_public_https_origin_and_no_environment_takes_an_invalid_one(string environment, string? issuer)
    {
        // The origin of a request is whatever Host the client sent: the issuer of the tokens and the origin of the mailed links (a link to choose a new
        // password) come from the configuration.
        var settings = Certificates();
        settings[IdentityServerSetup.IssuerKey] = issuer;

        Should.Throw<InvalidOperationException>(() => Compose(environment, settings)).Message.ShouldContain(IdentityServerSetup.IssuerKey);
    }

    [Fact]
    public void Half_of_the_certificates_is_refused_even_in_development()
    {
        var settings = new Dictionary<string, string?> { [OidcCredentials.SigningSection + ":0"] = CreatePfx("CN=signing", X509KeyUsageFlags.DigitalSignature) };

        Should.Throw<InvalidOperationException>(() => Compose(Environments.Development, settings)).Message.ShouldContain(OidcCredentials.EncryptionSection);
    }

    [Fact]
    public void The_configured_certificates_sign_and_encrypt_the_tokens_and_every_signing_one_is_published_for_the_rotation()
    {
        var settings = Certificates();
        settings[OidcCredentials.SigningSection + ":1"] = CreatePfx("CN=signing-next", X509KeyUsageFlags.DigitalSignature);
        settings[IdentityServerSetup.IssuerKey] = Issuer;

        using var provider = Compose(Environments.Production, settings);
        var options = provider.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value;

        options.Issuer.ShouldBe(new Uri(Issuer));

        options.SigningCredentials.Select(static credentials => ((X509SecurityKey)credentials.Key).Certificate.Subject)
            .ShouldBe(["CN=signing-current", "CN=signing-next"], ignoreOrder: true);
        options.EncryptionCredentials.Select(static credentials => ((X509SecurityKey)credentials.Key).Certificate.Subject).ShouldBe(["CN=encryption"]);
    }

    private const string Issuer = "https://id.jornada.test/";

    private static Dictionary<string, string?> Certificates() => new()
    {
        [OidcCredentials.SigningSection + ":0"] = CreatePfx("CN=signing-current", X509KeyUsageFlags.DigitalSignature),
        [OidcCredentials.EncryptionSection + ":0"] = CreatePfx("CN=encryption", X509KeyUsageFlags.KeyEncipherment),
    };

    private static ServiceProvider Compose(string environment, Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJornadaIdentityServer(configuration, new HostingEnvironment { EnvironmentName = environment });
        return services.BuildServiceProvider();
    }

    private static string CreatePfx(string subject, X509KeyUsageFlags usage)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, critical: true));
        var now = TimeProvider.System.GetUtcNow();
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(90));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pfx));
    }
}
