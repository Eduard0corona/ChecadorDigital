using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The time of the server (BLK-F1-006 part 6g-1; 07 API-System <c>GET /time</c> and <c>ServerTime</c>, RN-007, 05 §6.5): the instant with milliseconds,
/// never from a cache, with the threshold of the clock and the offline window that apply to the person (03 §12.3, RN-008, D25, RN-220).
/// </summary>
public sealed class ServerTimeTests(SqlServerFixture sql)
{
    // Friday 15 January 2027, 09:00:04.2105678 in Mexico City (UTC−6): the answer keeps the milliseconds and cuts the rest.
    private static readonly Instant Now = Instant.FromUtc(2027, 1, 15, 15, 0, 4) + Duration.FromTicks(2_105_678);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_time_of_the_server_has_milliseconds_never_goes_to_a_cache_and_carries_the_values_of_the_person()
    {
        var clock = new FieldEncryptionTests.MutableClock(Now);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, worker) = await WorkerAsync(identity, api);
        using var admin = await PersonAsync(identity, api, "TenantAdmin");

        // Without values of the tenant: the defaults of 03 §12.3, for the worker and for a person without an employee record.
        (await TimeAsync(worker)).ShouldBe(Expected(300, 72));
        (await TimeAsync(admin)).ShouldBe(Expected(300, 72));

        // The tenant sets both values, and the worker has their own: each person gets the most specific level that names them (RN-220). The worker gets
        // theirs, as a punch of theirs reads them; the administrator, who has no employee record, the level of the tenant. A change of a policy needs a
        // recent authentication (05 §8.3), measured against the clock of the API: the changes are made at the real time of the sign-in.
        clock.Now = SystemClock.Instance.GetCurrentInstant();
        await SaveAsync(admin, "clock_skew_threshold_seconds", "Tenant", null, 200);
        await SaveAsync(admin, "offline_max_window_hours", "Tenant", null, 48);
        await SaveAsync(admin, "clock_skew_threshold_seconds", "Employee", employee, 120);
        await SaveAsync(admin, "offline_max_window_hours", "Employee", employee, 24);
        clock.Now = Now;
        (await TimeAsync(worker)).ShouldBe(Expected(120, 24));
        (await TimeAsync(admin)).ShouldBe(Expected(200, 48));

        // The level of the tenant is of the tenant of the request only. Every session names a tenant, so outside one (a job of the platform) it is read
        // with the contract itself: the filter of EF and the RLS find no row of tenant A, and the values are the defaults.
        await using (var scope = api.Factory.Services.CreateAsyncScope())
        {
            var organization = scope.ServiceProvider.GetRequiredService<IOrganizationQueries>();
            var outside = await organization.GetTenantPunchPoliciesAsync(Now, Token);
            (outside.ClockSkewThreshold, outside.OfflineMaxWindow).ShouldBe((Duration.FromSeconds(300), Duration.FromHours(72)));
            using (TenantScope.Begin(TestDatabase.TenantA))
            {
                var inside = await organization.GetTenantPunchPoliciesAsync(Now, Token);
                (inside.ClockSkewThreshold, inside.OfflineMaxWindow).ShouldBe((Duration.FromSeconds(200), Duration.FromHours(48)));
            }
        }

        // Without a session: 401, as any other operation of the API.
        using var anonymous = api.CreateClient();
        using var refused = await anonymous.GetAsync(new Uri("/api/v1/time", UriKind.Relative), Token);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static string Expected(int skewSeconds, int windowHours) => new JsonObject
    {
        ["serverInstant"] = "2027-01-15T15:00:04.210Z",
        ["maxClockSkewSeconds"] = skewSeconds,
        ["offlineMaxWindowHours"] = windowHours,
        ["timeToken"] = null,
    }.ToJsonString();

    /// <summary>The answer of <c>GET /time</c> as its JSON text, after checking that it is a 200 that no cache keeps (07 §3: <c>Cache-Control: no-store</c>).</summary>
    private static async Task<string> TimeAsync(HttpClient client)
    {
        using var response = await client.GetAsync(new Uri("/api/v1/time", UriKind.Relative), Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        response.Headers.CacheControl.ShouldNotBeNull().NoStore.ShouldBeTrue();
        return JsonNode.Parse(text)!.ToJsonString();
    }

    private static async Task SaveAsync(HttpClient admin, string key, string scopeType, Guid? scopeId, int value)
    {
        var draft = new JsonObject { ["scopeType"] = scopeType, ["validFrom"] = "2026-01-01", ["value"] = value, ["changeReason"] = "Acuerdo con el comité" };
        if (scopeId is { } id)
        {
            draft["scopeId"] = id.ToString();
        }

        using var response = await admin.PutAsJsonAsync(new Uri($"/api/v1/policies/Verification/{key}", UriKind.Relative), draft, Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Token));
    }

    /// <summary>A person of tenant A with one role over the whole tenant, signed in with a second factor.</summary>
    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, string role)
    {
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, role, "Tenant");
        return api.CreateClient(await TokenAsync(identity, person));
    }
}
