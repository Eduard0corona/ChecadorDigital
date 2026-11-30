extern alias Identity;

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Identity::Jornada.Identity.Oidc;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Shouldly;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The real <c>Jornada.Identity</c> host over a fresh database (identity schema migrated, permissions applied, both clients registered as the migrator
/// does), connected as a SQL login that only has <c>jornada_identity_role</c>: what the host does here, it can do with the permissions of 05 §4.4. The
/// sign-in pages arrive in part 2 of BLK-F0-006; until then a test-only endpoint opens the session through <see cref="SessionSignIn"/>, as they will.
/// </summary>
internal sealed class IdentityServer : IAsyncDisposable
{
    public static readonly Uri BffRedirectUri = new("https://bff.test/bff/signin-oidc");
    public static readonly Uri BffPostLogoutRedirectUri = new("https://bff.test/bff/signout-callback");
    public static readonly Uri MobileRedirectUri = new("https://app.test/auth/callback");

    private const string SignInPath = "/test/sign-in";

    private IdentityServer(TestDatabase database, WebApplicationFactory<Identity::Program> factory, string bffSecret)
    {
        Database = database;
        Factory = factory;
        BffSecret = bffSecret;
    }

    public TestDatabase Database { get; }

    public WebApplicationFactory<Identity::Program> Factory { get; }

    public string BffSecret { get; }

    public static async Task<IdentityServer> StartAsync(SqlServerFixture sql, Action<IServiceCollection>? configure = null)
    {
        var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        var bffSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var clients = new OidcClientsOptions { Bff = new BffClientOptions { Secret = bffSecret }, Mobile = new MobileClientOptions() };
        clients.Bff.RedirectUris.Add(BffRedirectUri);
        clients.Bff.PostLogoutRedirectUris.Add(BffPostLogoutRedirectUri);
        clients.Mobile.RedirectUris.Add(MobileRedirectUri);
        (await OidcClientRegistration.ApplyAsync(database.ConnectionString, clients, TestContext.Current.CancellationToken)).ShouldBe(2);

        var hostConnectionString = await CreateIdentityLoginAsync(database);
        var factory = new WebApplicationFactory<Identity::Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:Sql", hostConnectionString);
            host.ConfigureServices(services =>
            {
                services.AddTransient<IStartupFilter, TestSignInEndpoint>();
                configure?.Invoke(services);
            });
        });
        return new IdentityServer(database, factory, bffSecret);
    }

    /// <summary>A browser: HTTPS (OpenIddict refuses plain HTTP), cookies kept, redirects not followed.</summary>
    public HttpClient CreateBrowser() => Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    public async Task<Guid> CreateUserAsync(UserStatus status = UserStatus.Active)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var id = Guid.CreateVersion7();
        var result = await users.CreateAsync(new JornadaUser { Id = id, UserName = "u" + id.ToString("N"), DisplayName = "Persona de prueba", Status = status });
        result.Succeeded.ShouldBeTrue(string.Join("; ", result.Errors.Select(static error => error.Code)));
        return id;
    }

    public async Task AddMembershipAsync(Guid userId, Guid tenantId, MembershipStatus status = MembershipStatus.Active)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JornadaIdentityDbContext>();
        db.Memberships.Add(new TenantMembership { UserId = userId, TenantId = tenantId, Status = status });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async Task SetMembershipStatusAsync(Guid userId, Guid tenantId, MembershipStatus status)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JornadaIdentityDbContext>();
        var membership = await db.Memberships.FindAsync([userId, tenantId], TestContext.Current.CancellationToken);
        membership.ShouldNotBeNull().Status = status;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async Task SetUserStatusAsync(Guid userId, UserStatus status)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var user = (await users.FindByIdAsync(userId.ToString())).ShouldNotBeNull();
        user.Status = status;
        (await users.UpdateAsync(user)).Succeeded.ShouldBeTrue();
    }

    public async Task UpdateSecurityStampAsync(Guid userId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        (await users.UpdateSecurityStampAsync((await users.FindByIdAsync(userId.ToString())).ShouldNotBeNull())).Succeeded.ShouldBeTrue();
    }

    public static async Task SignInAsync(HttpClient browser, Guid userId)
    {
        using var response = await browser.PostAsync(SignInPath + "?user=" + userId, content: null, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    /// <summary>An authorization request of <paramref name="client"/> with PKCE (S256 unless told otherwise).</summary>
    public static string AuthorizeUrl(AuthorizationRequest client, IDictionary<string, string?>? extra = null)
    {
        var parameters = new Dictionary<string, string?>
        {
            ["client_id"] = client.ClientId,
            ["redirect_uri"] = client.RedirectUri.ToString(),
            ["response_type"] = "code",
            ["scope"] = "openid offline_access api",
            ["state"] = "state-123",
            ["nonce"] = "nonce-123",
            ["code_challenge"] = client.CodeChallenge,
            ["code_challenge_method"] = client.CodeChallenge is null ? null : "S256",
        };
        foreach (var (key, value) in extra ?? new Dictionary<string, string?>())
        {
            parameters[key] = value;
        }

        return QueryHelpers.AddQueryString("/connect/authorize", parameters.Where(static pair => pair.Value is not null));
    }

    /// <summary>Follows an authorization request up to the redirect URI of the client and returns its query (code or error).</summary>
    public static async Task<Dictionary<string, string>> AuthorizeAsync(HttpClient browser, AuthorizationRequest client, IDictionary<string, string?>? extra = null)
    {
        using var response = await browser.GetAsync(AuthorizeUrl(client, extra), TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var location = response.Headers.Location.ShouldNotBeNull();
        location.GetLeftPart(UriPartial.Path).ShouldBe(client.RedirectUri.ToString(), $"the response goes back to the client, not to {location}");
        return QueryHelpers.ParseQuery(location.Query).ToDictionary(static pair => pair.Key, static pair => pair.Value.ToString());
    }

    /// <summary>An authorization request OpenIddict refuses before trusting its redirect URI: answered here (400), never sent to the client.</summary>
    public static async Task<string> RefusedAuthorizationAsync(HttpClient browser, string url)
    {
        using var response = await browser.GetAsync(url, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, body);
        response.Headers.Location.ShouldBeNull();
        return body;
    }

    public static async Task<TokenResponse> ExchangeCodeAsync(HttpClient browser, AuthorizationRequest client, string code, string? verifier = null) =>
        await RequestTokenAsync(browser, client, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = client.RedirectUri.ToString(),
            ["code_verifier"] = verifier ?? client.CodeVerifier,
        });

    public static async Task<TokenResponse> RefreshAsync(HttpClient browser, AuthorizationRequest client, string refreshToken) =>
        await RequestTokenAsync(browser, client, new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken });

    /// <summary>A session and a full Code + PKCE flow: the tokens of <paramref name="userId"/>.</summary>
    public static async Task<TokenResponse> SignInAndGetTokensAsync(HttpClient browser, AuthorizationRequest client, Guid userId, IDictionary<string, string?>? extra = null)
    {
        await SignInAsync(browser, userId);
        var callback = await AuthorizeAsync(browser, client, extra);
        callback.ShouldContainKey("code", string.Join("; ", callback.Select(static pair => pair.Key + "=" + pair.Value)));
        callback["state"].ShouldBe("state-123");
        var tokens = await ExchangeCodeAsync(browser, client, callback["code"]);
        tokens.Error.ShouldBeNull(tokens.ErrorDescription);
        return tokens;
    }

    public AuthorizationRequest Bff() => new(JornadaOidc.BffClientId, BffRedirectUri, BffSecret);

    public static AuthorizationRequest Mobile() => new(JornadaOidc.MobileClientId, MobileRedirectUri, Secret: null);

    public static JsonWebToken Read(string token) => new JsonWebTokenHandler().ReadJsonWebToken(token);

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Database.DisposeAsync();
    }

    private static async Task<TokenResponse> RequestTokenAsync(HttpClient browser, AuthorizationRequest client, Dictionary<string, string> form)
    {
        form["client_id"] = client.ClientId;
        if (client.Secret is not null)
        {
            form["client_secret"] = client.Secret;
        }

        using var content = new FormUrlEncodedContent(form);
        using var response = await browser.PostAsync("/connect/token", content, TestContext.Current.CancellationToken);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var body = JsonSerializer.Deserialize<JsonElement>(json);
        string? Get(string name) => body.TryGetProperty(name, out var value) ? value.ToString() : null;
        return new TokenResponse(
            response.StatusCode,
            Get("access_token"),
            Get("refresh_token"),
            Get("id_token"),
            Get("expires_in") is { } expiresIn ? int.Parse(expiresIn, System.Globalization.CultureInfo.InvariantCulture) : null,
            Get("token_type"),
            Get("error"),
            Get("error_description"));
    }

    // A server login (SQL authentication) whose database user is only in jornada_identity_role.
    private static async Task<string> CreateIdentityLoginAsync(TestDatabase database)
    {
        var login = "identity_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE jornada_identity_role ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    private sealed class TestSignInEndpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map(SignInPath, branch => branch.Run(async context =>
            {
                var users = context.RequestServices.GetRequiredService<UserManager<JornadaUser>>();
                var user = await users.FindByIdAsync(context.Request.Query["user"].ToString()) ?? throw new InvalidOperationException("Unknown test user.");
                await context.RequestServices.GetRequiredService<SessionSignIn>().SignInAsync(user, "pwd");
                context.Response.StatusCode = StatusCodes.Status204NoContent;
            }));
            next(app);
        };
    }
}

/// <summary>A client of the flow with its PKCE pair.</summary>
internal sealed record AuthorizationRequest(string ClientId, Uri RedirectUri, string? Secret)
{
    public string CodeVerifier { get; init; } = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public string? CodeChallenge => CodeVerifier is { Length: > 0 } verifier ? Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))) : null;

    private static string Base64UrlEncode(byte[] bytes) => WebEncoders.Base64UrlEncode(bytes);
}

/// <summary>The answer of the token endpoint.</summary>
internal sealed record TokenResponse(
    HttpStatusCode Status,
    string? AccessToken,
    string? RefreshToken,
    string? IdentityToken,
    int? ExpiresIn,
    string? TokenType,
    string? Error,
    string? ErrorDescription);
