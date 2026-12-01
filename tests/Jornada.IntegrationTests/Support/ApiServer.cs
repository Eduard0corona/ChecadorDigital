extern alias Api;

using System.Net.Http.Headers;
using System.Security.Cryptography;
using Jornada.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The real Jornada.Api host next to a real Jornada.Identity (<see cref="IdentityServer"/>): it validates the access tokens of that provider, reading its
/// discovery document and keys through the provider's in-memory server, and reads SQL with a login that only has <c>jornada_app_role</c>.
/// </summary>
internal sealed class ApiServer : IAsyncDisposable
{
    /// <summary>A test endpoint that answers the tenant scope of the request, to see what the pipeline chose (TST-053).</summary>
    public const string TenantProbePath = "/test/tenant-scope";

    private ApiServer(WebApplicationFactory<Api::Program> factory) => Factory = factory;

    public WebApplicationFactory<Api::Program> Factory { get; }

    public static async Task<ApiServer> StartAsync(IdentityServer identity, Action<IServiceCollection>? configure = null)
    {
        var connectionString = await CreateAppLoginAsync(identity.Database);
        var factory = new WebApplicationFactory<Api::Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:Sql", connectionString);

            // The issuer of the identity host in the tests (Development without Identity:Issuer: the origin of its requests), and the secret of the BFF
            // client it registered.
            host.UseSetting("Identity:Authority", "https://localhost/");
            host.UseSetting(Api::Jornada.Api.Auth.BffAuthentication.ClientSecretKey, identity.BffSecret);
            host.ConfigureServices(services =>
            {
                services.AddHttpClient(Api::Jornada.Api.Auth.IdentityProviderDocumentRetriever.ClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => identity.Factory.Server.CreateHandler());
                services.Configure<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>(
                    Api::Jornada.Api.Auth.BffAuthentication.OidcScheme,
                    options => options.BackchannelHttpHandler = identity.Factory.Server.CreateHandler());
                services.AddTransient<IStartupFilter, TenantProbe>();
                configure?.Invoke(services);
            });
        });
        return new ApiServer(factory);
    }

    /// <summary>A client of the API with the access token as Bearer (or none).</summary>
    public HttpClient CreateClient(string? accessToken = null)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        if (accessToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return client;
    }

    /// <summary>A browser on the origin of the BFF registered at the identity host (<c>https://bff.test</c>): cookies kept, redirects not followed.</summary>
    /// <summary>A browser of the web: HTTPS, redirects not followed, and the cookies of each answer applied at once (<see cref="BrowserCookies"/>).</summary>
    public HttpClient CreateBrowser() => Factory.CreateDefaultClient(new Uri("https://bff.test"), BrowserCookies.Create());

    public ValueTask DisposeAsync() => Factory.DisposeAsync();

    private static async Task<string> CreateAppLoginAsync(TestDatabase database)
    {
        var login = "api_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE jornada_app_role ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    // After the whole pipeline of the host: a request no endpoint matched falls through to it, still inside the authentication and the tenant scope the
    // pipeline opened, and it answers that scope.
    private sealed class TenantProbe : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Map(TenantProbePath, static branch => branch.Run(static context => context.Response.WriteAsync(TenantScope.Current?.ToString() ?? "none")));
        };
    }
}
