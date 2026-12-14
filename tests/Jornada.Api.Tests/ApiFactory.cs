using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jornada.Api.Tests;

/// <summary>
/// The real <c>Jornada.Api</c> host (its own <c>Program</c>, all ten modules) running in memory. Nothing is replaced: what these
/// tests exercise is what ships. Development is the default environment, which gives the host its ephemeral pseudonymization key;
/// no key is ever written in the repository (a Production host gets a random one generated here, in memory).
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _environment;
    private readonly bool _withTestEndpoints;
    private readonly string? _pseudonymizationKey;

    // The telemetry settings of the machine are neutralized for the whole assembly by TelemetryIsolation (an assembly fixture), before any host is built.

    /// <summary>The real host as it is in Development, without any test endpoint.</summary>
    public ApiFactory()
        : this("Development", withTestEndpoints: false, pseudonymizationKey: null)
    {
    }

    /// <param name="environment">Hosting environment of the host.</param>
    /// <param name="withTestEndpoints">Whether <see cref="TestEndpoints"/> are mapped behind the real pipeline.</param>
    /// <param name="pseudonymizationKey">Base 64 key for <c>Telemetry:Pseudonymization:Key</c>, or <c>null</c> to leave it unset.</param>
    protected ApiFactory(string environment, bool withTestEndpoints, string? pseudonymizationKey)
    {
        _environment = environment;
        _withTestEndpoints = withTestEndpoints;
        _pseudonymizationKey = pseudonymizationKey;
    }

    /// <summary>
    /// Whether a host outside Development gets a pepper of the activation codes (<c>Activation:CodePepper</c>, BLK-F1-009), a random value of this run;
    /// Development makes its own in memory.
    /// </summary>
    protected virtual bool WithActivationPepper => true;

    /// <summary>
    /// Whether a host outside Development gets a key of the download links of the exports (<c>Exports:DownloadLinkKey</c>, BLK-F1-029 part 29i-1), a
    /// random value of this run; Development makes its own in memory.
    /// </summary>
    protected virtual bool WithDownloadLinkKey => true;

    /// <summary>
    /// Whether a host outside Development gets the container of the files of the exports (<c>Exports:ContainerUri</c>, BLK-F1-029 part 29i-2), an
    /// account that nothing here reaches: the client is built at the start, and it only connects when a file is downloaded.
    /// </summary>
    protected virtual bool WithExportsContainer => true;

    /// <summary>Puts files in the web root of the host before it starts (none by default).</summary>
    protected virtual void PrepareWebRoot(string webRoot)
    {
    }

    /// <summary>Everything the logging pipeline of the host handed to a provider.</summary>
    internal CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(_environment);
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));

        // The files of the web app (the build of apps/web in wwwroot) are output, not code: each factory has its own folder, empty unless it puts files
        // there, so whether the web was built on this machine never changes what the host answers in these tests.
        var webRoot = Directory.CreateTempSubdirectory("jornada-webroot-").FullName;
        PrepareWebRoot(webRoot);
        builder.ConfigureServices(services =>
            services.Configure<Jornada.Api.Web.WebAppOptions>(options => options.FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(webRoot)));

        if (_pseudonymizationKey is not null)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Telemetry:Pseudonymization:Key"] = _pseudonymizationKey,
                ["Telemetry:Pseudonymization:KeyId"] = "1",
            }));
        }

        // Outside Development the host needs the issuer of Jornada.Identity, the secret of its BFF client, the Key Vault of the KEKs of the tenants and the
        // keys of the signature of the manifests (BLK-F1-030 part 30b); nothing here calls the provider (its documents are read at the first token or
        // sign-in) nor the vault (it is reached at the first value encrypted, or at the first read of /.well-known/jwks.json). The secret is a random value
        // of this run, never a real one.
        if (_environment != "Development")
        {
            builder.UseSetting("Identity:Authority", "https://id.jornada.test/");
            builder.UseSetting("Identity:Bff:ClientSecret", Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)));
            builder.UseSetting("Encryption:KeyVaultUri", "https://kv-jornada-test.vault.azure.net/");
            builder.UseSetting("Exports:Signing:KeyVaultUri", "https://kv-jornada-test.vault.azure.net/");
            builder.UseSetting("Exports:Signing:ActiveKey", "export-signing-v1");
            builder.UseSetting("Exports:Signing:PublishedKeys:0", "export-signing-v1");
            if (WithActivationPepper)
            {
                builder.UseSetting("Activation:CodePepper", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            }

            if (WithDownloadLinkKey)
            {
                builder.UseSetting("Exports:DownloadLinkKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            }

            if (WithExportsContainer)
            {
                builder.UseSetting("Exports:ContainerUri", "https://stjornadatest.blob.core.windows.net/exports");
            }
        }

        if (_withTestEndpoints)
        {
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestEndpoints.StartupFilter>());
        }
    }
}

/// <summary>The real host in Development plus <see cref="TestEndpoints"/>, mapped through the host's own pipeline so every middleware applies.</summary>
public sealed class TestEndpointsApiFactory : ApiFactory
{
    public TestEndpointsApiFactory()
        : base("Development", withTestEndpoints: true, pseudonymizationKey: null)
    {
    }
}

/// <summary>The real host as in Production (not Development) with a configured key, plus <see cref="TestEndpoints"/>.</summary>
public sealed class ProductionApiFactory : ApiFactory
{
    public ProductionApiFactory()
        : base("Production", withTestEndpoints: true, pseudonymizationKey: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
    {
    }
}

/// <summary>
/// The real host as in staging and prod (ADR-IMP-001): Production, behind the front end of App Service and Application Gateway (<c>snet-agw</c>
/// 10.40.0.0/24, infra/modules/network.bicep), plus <see cref="TestEndpoints"/>.
/// </summary>
public sealed class BehindGatewayApiFactory : ApiFactory
{
    public BehindGatewayApiFactory()
        : base("Production", withTestEndpoints: true, pseudonymizationKey: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
    {
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ClientAddress:FrontEnd", "AppService");
        builder.UseSetting("ClientAddress:GatewayNetworks:0", "10.40.0.0/24");
    }
}

/// <summary>The real host as in Production with NO pseudonymization key: it must refuse to start.</summary>
public sealed class ProductionWithoutKeyApiFactory : ApiFactory
{
    public ProductionWithoutKeyApiFactory()
        : base("Production", withTestEndpoints: false, pseudonymizationKey: null)
    {
    }
}

/// <summary>The real host as in Production with its pseudonymization key but NO pepper of the activation codes: it must refuse to start.</summary>
public sealed class ProductionWithoutActivationPepperApiFactory : ApiFactory
{
    public ProductionWithoutActivationPepperApiFactory()
        : base("Production", withTestEndpoints: false, pseudonymizationKey: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
    {
    }

    protected override bool WithActivationPepper => false;
}

/// <summary>The real host as in Production with its pseudonymization key and its pepper but NO key of the download links: it must refuse to start.</summary>
public sealed class ProductionWithoutDownloadLinkKeyApiFactory : ApiFactory
{
    public ProductionWithoutDownloadLinkKeyApiFactory()
        : base("Production", withTestEndpoints: false, pseudonymizationKey: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
    {
    }

    protected override bool WithDownloadLinkKey => false;
}

/// <summary>The real host as in Production with every key but NO container of the files of the exports: it must refuse to start.</summary>
public sealed class ProductionWithoutExportsContainerApiFactory : ApiFactory
{
    public ProductionWithoutExportsContainerApiFactory()
        : base("Production", withTestEndpoints: false, pseudonymizationKey: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
    {
    }

    protected override bool WithExportsContainer => false;
}

/// <summary>
/// The real host in Development plus <see cref="TestEndpoints"/>, with a quota of the online punches of two a minute and a burst of two, and of the requests
/// of exports of two an hour, of the reads of reports of two a minute, and of the reads of a person of two a minute.
/// </summary>
public class RateLimitedApiFactory : ApiFactory
{
    public RateLimitedApiFactory()
        : base("Development", withTestEndpoints: true, pseudonymizationKey: null)
    {
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("RateLimiting:PunchOnline:PermitsPerMinute", "2");
        builder.UseSetting("RateLimiting:PunchOnline:Burst", "2");
        builder.UseSetting("RateLimiting:Exports:RequestsPerHour", "2");
        builder.UseSetting("RateLimiting:Reports:RequestsPerMinute", "2");
        builder.UseSetting("RateLimiting:Read:RequestsPerMinute", "2");
        builder.UseSetting("RateLimiting:AuthSensitive:Requests", "3");
        builder.UseSetting("RateLimiting:AuthSensitive:WindowMinutes", "5");
    }
}
