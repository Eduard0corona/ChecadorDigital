using Jornada.DbMigrator;
using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Persistence;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using Shouldly;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.IntegrationTests;

/// <summary>
/// The registration of the OpenID Connect clients by the migrator (section <c>Identity:Clients</c>): created on the first deployment, updated on the next
/// ones (a rotated secret replaces the old one), Code + PKCE and refresh tokens only, and refused when a client would be unusable or open.
/// </summary>
public sealed class OidcClientRegistrationTests(SqlServerFixture sql)
{
    [Fact]
    public async Task The_migrator_registers_the_clients_of_the_deployment_and_updates_them_on_the_next_one()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        var first = Configuration(secret: "first-secret", redirect: "https://web.test/api/v1/bff/signin-oidc");

        await new OidcClientsMigration(first).ApplyAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        await using (var scope = Applications(database))
        {
            var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            var bff = (await applications.FindByClientIdAsync(JornadaOidc.BffClientId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
            (await applications.GetClientTypeAsync(bff, TestContext.Current.CancellationToken)).ShouldBe(ClientTypes.Confidential);
            (await applications.ValidateClientSecretAsync(bff, "first-secret", TestContext.Current.CancellationToken)).ShouldBeTrue("stored hashed, still verifiable");
            (await applications.GetPermissionsAsync(bff, TestContext.Current.CancellationToken)).ShouldBe(
                [
                    Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.EndSession, Permissions.Endpoints.Revocation,
                    Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken, Permissions.ResponseTypes.Code,
                    Permissions.Prefixes.Scope + JornadaOidc.ApiScope,
                ],
                ignoreOrder: true,
                "Code + PKCE and refresh tokens only: no implicit, no password, no client credentials");
            (await applications.GetRequirementsAsync(bff, TestContext.Current.CancellationToken)).ShouldBe([Requirements.Features.ProofKeyForCodeExchange]);

            var mobile = (await applications.FindByClientIdAsync(JornadaOidc.MobileClientId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
            (await applications.GetClientTypeAsync(mobile, TestContext.Current.CancellationToken)).ShouldBe(ClientTypes.Public);
            (await applications.GetRequirementsAsync(mobile, TestContext.Current.CancellationToken)).ShouldBe([Requirements.Features.ProofKeyForCodeExchange]);
        }

        var next = Configuration(secret: "rotated-secret", redirect: "https://web2.test/api/v1/bff/signin-oidc");
        await new OidcClientsMigration(next).ApplyAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        await using (var scope = Applications(database))
        {
            var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            var all = new List<object>();
            await foreach (var application in applications.ListAsync(count: null, offset: null, TestContext.Current.CancellationToken))
            {
                all.Add(application);
            }

            all.Count.ShouldBe(2, "updated, not duplicated");
            var bff = (await applications.FindByClientIdAsync(JornadaOidc.BffClientId, TestContext.Current.CancellationToken)).ShouldNotBeNull();
            (await applications.ValidateClientSecretAsync(bff, "rotated-secret", TestContext.Current.CancellationToken)).ShouldBeTrue();
            (await applications.ValidateClientSecretAsync(bff, "first-secret", TestContext.Current.CancellationToken)).ShouldBeFalse("the rotated secret replaces the old one");
            (await applications.GetRedirectUrisAsync(bff, TestContext.Current.CancellationToken)).ShouldBe(["https://web2.test/api/v1/bff/signin-oidc"]);
        }
    }

    [Fact]
    public async Task A_deployment_without_clients_registers_nothing()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);

        await new OidcClientsMigration(new ConfigurationBuilder().Build()).ApplyAsync(database.ConnectionString, TestContext.Current.CancellationToken);

        await using var scope = Applications(database);
        (await scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
    }

    [Fact]
    public void A_confidential_client_without_secret_or_a_client_without_redirect_uri_is_refused()
    {
        var withoutSecret = new OidcClientsOptions { Bff = new BffClientOptions() };
        withoutSecret.Bff.RedirectUris.Add(new Uri("https://web.test/api/v1/bff/signin-oidc"));
        Should.Throw<InvalidOperationException>(() => OidcClientRegistration.Describe(withoutSecret)).Message.ShouldContain("Secret");

        var withoutRedirect = new OidcClientsOptions { Mobile = new MobileClientOptions() };
        Should.Throw<InvalidOperationException>(() => OidcClientRegistration.Describe(withoutRedirect)).Message.ShouldContain("redirect URI");
    }

    [Fact]
    public void The_migrator_registers_the_clients_right_after_the_identity_schema()
    {
        var builder = MigratorHost.CreateBuilder(["--ConnectionStrings:Sql="]);
        using var host = builder.Build();

        var migrations = host.Services.GetServices<ISchemaMigration>().OrderBy(static migration => migration.Order).ToList();

        // 06 §9.1: plat → identity (and its clients right after) → org → compl → sched → time → att (and the backfill of the occurrence of its missing
        // punches right after, BLK-F1-017 part 17d-3a) → req (and the backfill of the frozen routes right after, off unless asked, BLK-F2-004 part 4i-2b) → notif → integ → rep → api/outbox, and Hangfire with them.
        migrations.Select(static migration => migration.GetType()).ShouldBe(
        [
            typeof(PlatformSchemaMigration),
            typeof(IdentitySchemaMigration),
            typeof(OidcClientsMigration),
            typeof(OrganizationSchemaMigration),
            typeof(ComplianceSchemaMigration),
            typeof(SchedulingSchemaMigration),
            typeof(TimeTrackingSchemaMigration),
            typeof(AttendanceSchemaMigration),
            typeof(MissingPunchOccurrencesMigration),
            typeof(RequestsSchemaMigration),
            typeof(ApprovalRouteBackfillMigration),
            typeof(NotificationsSchemaMigration),
            typeof(IntegritySchemaMigration),
            typeof(ReportingSchemaMigration),
            typeof(OutboxSchemaMigration),
            typeof(ApiSchemaMigration),
            typeof(HangfireSchemaMigration),
        ]);
    }

    private static IConfiguration Configuration(string secret, string redirect) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Identity:Clients:Bff:Secret"] = secret,
        ["Identity:Clients:Bff:RedirectUris:0"] = redirect,
        ["Identity:Clients:Bff:PostLogoutRedirectUris:0"] = "https://web.test/api/v1/bff/signout-callback",
        ["Identity:Clients:Mobile:RedirectUris:0"] = "https://app.test/auth/callback",
    }).Build();

    private static AsyncServiceScope Applications(TestDatabase database)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new SqlConnectionStringSource(() => database.ConnectionString));
        services.AddJornadaIdentityStore();
        services.AddOpenIddict().AddCore(core => core.UseEntityFrameworkCore().UseDbContext<JornadaIdentityDbContext>().ReplaceDefaultEntities<Guid>());
        return services.BuildServiceProvider().CreateAsyncScope();
    }
}
