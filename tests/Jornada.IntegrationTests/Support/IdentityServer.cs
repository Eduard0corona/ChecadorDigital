extern alias Identity;

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Identity::Jornada.Identity.Oidc;
using Jornada.DbMigrator;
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
/// tests of the protocol open the session with a test-only endpoint through <see cref="SessionSignIn"/>, as the sign-in pages do; the pages have their own tests.
/// </summary>
internal sealed class IdentityServer : IAsyncDisposable
{
    public static readonly Uri BffRedirectUri = new("https://bff.test/api/v1/bff/signin-oidc");
    public static readonly Uri BffPostLogoutRedirectUri = new("https://bff.test/api/v1/bff/signout-callback");
    public static readonly Uri MobileRedirectUri = new("https://app.test/auth/callback");

    /// <summary>The client address a test request comes from (test-only header).</summary>
    public const string ClientIpHeader = "X-Test-Client-Ip";

    private const string SignInPath = "/test/sign-in";

    private readonly TestDatabase _database;

    private readonly WebApplicationFactory<Identity::Program> _factory;

    private readonly string _connectionString;

    private readonly OidcClientsOptions _clients;

    private readonly string _login;

    private readonly bool _readCommittedSnapshot;

    /// <summary>
    /// Whether anything may have read or changed the database or started the host: any use of <see cref="Database"/>, <see cref="Factory"/> or
    /// <see cref="ConnectionString"/>, through which every instance method goes, or <see cref="TryMigrateUnusedAsync"/>.
    /// </summary>
    private bool _used;

    private IdentityServer(
        TestDatabase database, WebApplicationFactory<Identity::Program> factory, string bffSecret, string connectionString, string activationPepper, OidcClientsOptions clients,
        string login, bool readCommittedSnapshot)
    {
        _database = database;
        _factory = factory;
        BffSecret = bffSecret;
        _connectionString = connectionString;
        ActivationPepper = activationPepper;
        _clients = clients;
        _login = login;
        _readCommittedSnapshot = readCommittedSnapshot;
    }

    public TestDatabase Database
    {
        get
        {
            _used = true;
            return _database;
        }
    }

    public WebApplicationFactory<Identity::Program> Factory
    {
        get
        {
            _used = true;
            return _factory;
        }
    }

    public string BffSecret { get; }

    /// <summary>The connection of the host: a SQL login that only has <c>jornada_identity_role</c>.</summary>
    public string ConnectionString
    {
        get
        {
            _used = true;
            return _connectionString;
        }
    }

    /// <summary>The pepper of the activation codes of this host (<c>Activation:CodePepper</c>): the API of the same test issues its codes with it.</summary>
    public string ActivationPepper { get; }

    public static async Task<IdentityServer> StartAsync(
        SqlServerFixture sql, Action<IServiceCollection>? configure = null, IDictionary<string, string?>? configuration = null, string? environment = null,
        bool readCommittedSnapshot = false)
    {
        var database = await TestDatabase.CreateAsync(sql, withIdentity: true, readCommittedSnapshot: readCommittedSnapshot);
        var bffSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var clients = new OidcClientsOptions { Bff = new BffClientOptions { Secret = bffSecret }, Mobile = new MobileClientOptions() };
        clients.Bff.RedirectUris.Add(BffRedirectUri);
        clients.Bff.PostLogoutRedirectUris.Add(BffPostLogoutRedirectUri);
        clients.Mobile.RedirectUris.Add(MobileRedirectUri);
        (await OidcClientRegistration.ApplyAsync(database.ConnectionString, clients, TestContext.Current.CancellationToken)).ShouldBe(2);

        var (login, hostConnectionString) = await CreateIdentityLoginAsync(database);
        var activationPepper = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var factory = new WebApplicationFactory<Identity::Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:Sql", hostConnectionString);

            // The same pepper as the API of the test (ApiServer), as the two deployed hosts read it from the same secret: a code issued there is found here.
            host.UseSetting("Activation:CodePepper", activationPepper);
            if (environment is not null)
            {
                host.UseEnvironment(environment);
            }

            foreach (var (key, value) in configuration ?? new Dictionary<string, string?>())
            {
                host.UseSetting(key, value);
            }

            host.ConfigureServices(services =>
            {
                services.AddTransient<IStartupFilter, TestSignInEndpoint>();
                configure?.Invoke(services);
            });
        });
        return new IdentityServer(database, factory, bffSecret, hostConnectionString, activationPepper, clients, login, readCommittedSnapshot);
    }

    /// <summary>
    /// When nothing has used this server yet (<see cref="_used"/>), gives its database the schemas of <paramref name="migrations"/> next to those of the
    /// identity and returns true; otherwise does nothing and returns false, and the caller migrates the database in place. For <see cref="ApiServer"/>
    /// started right after <see cref="StartAsync"/>: instead of running the migrator again on this database (since BLK-F1-033 each run makes the
    /// certificates of <c>retention</c> again, some 10 s), the database becomes the copy of the template of the identity with those migrations
    /// (<see cref="TestDatabase.ReplaceWithTemplateAsync"/>), with the clients and the user of the login of the host again, as <see cref="StartAsync"/> left
    /// them: what a deployment that migrates every module before any host starts gives (06 §9.1). A test that used the server first (as SEC-024 does,
    /// which asks the identity alone, without the schema of the organization) keeps its database and the migration in place.
    /// </summary>
    internal async Task<bool> TryMigrateUnusedAsync(IReadOnlyList<ISchemaMigration> migrations)
    {
        if (_used)
        {
            return false;
        }

        _used = true;
        await _database.ReplaceWithTemplateAsync([new IdentitySchemaMigration(), .. migrations.Where(static migration => migration is not IdentitySchemaMigration)], _readCommittedSnapshot);
        (await OidcClientRegistration.ApplyAsync(_database.ConnectionString, _clients, TestContext.Current.CancellationToken)).ShouldBe(2);
        await CreateIdentityUserAsync(_database, _login);
        return true;
    }

    /// <summary>
    /// What the host needs outside Development (Production, Staging): its public origin, its signing and encryption certificates and the key of the
    /// pseudonymization of its telemetry; all of this run, never real ones.
    /// </summary>
    public static Dictionary<string, string?> OutsideDevelopmentSettings() => new()
    {
        [Identity::Jornada.Identity.IdentityServerSetup.IssuerKey] = "https://id.jornada.test/",
        [OidcCredentials.SigningSection + ":0"] = TestCertificates.CreatePfx("CN=signing", System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.DigitalSignature),
        [OidcCredentials.EncryptionSection + ":0"] = TestCertificates.CreatePfx("CN=encryption", System.Security.Cryptography.X509Certificates.X509KeyUsageFlags.KeyEncipherment),
        ["Telemetry:Pseudonymization:Key"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        ["Telemetry:Pseudonymization:KeyId"] = "1",
    };

    /// <summary>A browser: HTTPS (OpenIddict refuses plain HTTP), cookies kept, redirects not followed; on localhost unless another origin is given.</summary>
    public HttpClient CreateBrowser(Uri? origin = null) => Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = origin ?? new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    /// <summary>Creates an account; <paramref name="confirmed"/> marks its e-mail and mobile as proven (as the activation will, BLK-F1-009).</summary>
    public async Task<Guid> CreateUserAsync(
        UserStatus status = UserStatus.Active,
        string? email = null,
        string? password = null,
        string? phoneNumber = null,
        bool confirmed = false,
        string displayName = "Persona de prueba")
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var id = Guid.CreateVersion7();
        var user = new JornadaUser
        {
            Id = id,
            UserName = "u" + id.ToString("N"),
            Email = email,
            PhoneNumber = phoneNumber,
            EmailConfirmed = confirmed && email is not null,
            PhoneNumberConfirmed = confirmed && phoneNumber is not null,
            DisplayName = displayName,
            Status = status,
        };
        var result = password is null ? await users.CreateAsync(user) : await users.CreateAsync(user, password);
        result.Succeeded.ShouldBeTrue(string.Join("; ", result.Errors.Select(static error => error.Code)));
        return id;
    }

    /// <summary>Turns on the second factor of the account with a new authenticator key, which it returns (base32, as the app would scan it).</summary>
    public async Task<string> EnableAuthenticatorAsync(Guid userId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var user = (await users.FindByIdAsync(userId.ToString())).ShouldNotBeNull();
        (await users.ResetAuthenticatorKeyAsync(user)).Succeeded.ShouldBeTrue();
        (await users.SetTwoFactorEnabledAsync(user, enabled: true)).Succeeded.ShouldBeTrue();
        return (await users.GetAuthenticatorKeyAsync(user)).ShouldNotBeNull();
    }

    public async Task<DateTimeOffset?> LockoutEndAsync(Guid userId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        return await users.GetLockoutEndDateAsync((await users.FindByIdAsync(userId.ToString())).ShouldNotBeNull());
    }

    /// <summary>The policy of the second factor for accounts that need none (a role without access to data of others, SEC-024).</summary>
    public static void WithoutRequiredMfa(IServiceCollection services) => services.AddSingleton<Identity::Jornada.Identity.Security.IMfaPolicy, MfaNotRequired>();

    /// <summary>The code an authenticator app shows for <paramref name="base32Key"/> now (RFC 6238: HMAC-SHA1, 30-second steps, 6 digits).</summary>
    public static string Totp(string base32Key, long stepOffset = 0)
    {
        var step = (TimeProvider.System.GetUtcNow().ToUnixTimeSeconds() / 30) + stepOffset;
        var counter = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
#pragma warning disable CA5350 // RFC 6238 is HMAC-SHA1: what the authenticator apps compute.
        var hash = HMACSHA1.HashData(Base32(base32Key), counter);
#pragma warning restore CA5350
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Gets a page and its antiforgery token.</summary>
    public static async Task<(HttpStatusCode Status, string Body, string? Token)> GetPageAsync(HttpClient browser, string url)
    {
        using var response = await browser.GetAsync(url, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var match = System.Text.RegularExpressions.Regex.Match(body, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"");
        return (response.StatusCode, body, match.Success ? match.Groups[1].Value : null);
    }

    /// <summary>Gets the form of a page and posts it with <paramref name="fields"/>, as a browser would.</summary>
    public static async Task<HttpResponseMessage> SubmitAsync(HttpClient browser, string url, IDictionary<string, string> fields)
    {
        var (_, body, token) = await GetPageAsync(browser, url);
        token.ShouldNotBeNull("the form carries its antiforgery token: " + body);
        var form = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        using var content = new FormUrlEncodedContent(form);
        return await browser.PostAsync(url, content, TestContext.Current.CancellationToken);
    }

    private static byte[] Base32(string value)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = 0;
        var buffer = 0;
        var bytes = new List<byte>();
        foreach (var character in value.TrimEnd('=').ToUpperInvariant())
        {
            buffer = (buffer << 5) | alphabet.IndexOf(character, StringComparison.Ordinal);
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
            }
        }

        return [.. bytes];
    }

    /// <summary>Adds a membership of the account in the tenant, linked to its worker there when <paramref name="employeeId"/> is given.</summary>
    public async Task AddMembershipAsync(Guid userId, Guid tenantId, MembershipStatus status = MembershipStatus.Active, Guid? employeeId = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JornadaIdentityDbContext>();
        db.Memberships.Add(new TenantMembership { UserId = userId, TenantId = tenantId, Status = status, EmployeeId = employeeId });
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

    /// <summary>Opens a session as the sign-in pages do, by default after a second factor (<c>amr</c> = <c>pwd</c>, <c>otp</c>, <c>mfa</c>).</summary>
    public static async Task SignInAsync(HttpClient browser, Guid userId, string methods = "pwd,otp,mfa")
    {
        using var response = await browser.PostAsync(SignInPath + "?user=" + userId + "&methods=" + methods, content: null, TestContext.Current.CancellationToken);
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
    public static async Task<TokenResponse> SignInAndGetTokensAsync(
        HttpClient browser, AuthorizationRequest client, Guid userId, IDictionary<string, string?>? extra = null, string methods = "pwd,otp,mfa")
    {
        await SignInAsync(browser, userId, methods);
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
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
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
    private static async Task<(string Login, string ConnectionString)> CreateIdentityLoginAsync(TestDatabase database)
    {
        var login = "identity_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
        }

        await CreateIdentityUserAsync(database, login);
        return (login, new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString);
    }

    private static async Task CreateIdentityUserAsync(TestDatabase database, string login)
    {
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE jornada_identity_role ADD MEMBER [{login}];");
    }

    private sealed class TestSignInEndpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            // TestServer gives every request the same (empty) client address: a test chooses one with this header to tell per-IP limits from global ones.
            app.Use(static (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(ClientIpHeader, out var ip) && IPAddress.TryParse(ip.ToString(), out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                return nextMiddleware(context);
            });
            app.Map(SignInPath, branch => branch.Run(async context =>
            {
                var users = context.RequestServices.GetRequiredService<UserManager<JornadaUser>>();
                var user = await users.FindByIdAsync(context.Request.Query["user"].ToString()) ?? throw new InvalidOperationException("Unknown test user.");
                await context.RequestServices.GetRequiredService<SessionSignIn>().SignInAsync(user, context.Request.Query["methods"].ToString().Split(','));
                context.Response.StatusCode = StatusCodes.Status204NoContent;
            }));
            next(app);
        };
    }
}

internal sealed class MfaNotRequired : Identity::Jornada.Identity.Security.IMfaPolicy
{
    public Task<bool> IsRequiredAsync(JornadaUser user, CancellationToken cancellationToken) => Task.FromResult(false);
}

/// <summary>The policy of the second factor with staff and workers: only the accounts added to <see cref="Staff"/> must have one.</summary>
internal sealed class MfaRequiredForStaff : Identity::Jornada.Identity.Security.IMfaPolicy
{
    public System.Collections.Concurrent.ConcurrentDictionary<Guid, bool> Staff { get; } = new();

    public Task<bool> IsRequiredAsync(JornadaUser user, CancellationToken cancellationToken) => Task.FromResult(Staff.ContainsKey(user.Id));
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
