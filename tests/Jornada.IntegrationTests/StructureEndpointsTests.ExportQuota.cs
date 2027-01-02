extern alias Api;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The quota <c>exports</c> of 07 §1.7 on <c>POST /exports/authority</c> (BLK-F1-029 part 29e-3): past the exports in progress of the tenant (waiting or
/// being generated) a 429 <c>RateLimited</c> with <c>Retry-After</c> that queues nothing and is not kept as the answer of its key; past the requests of
/// the hour, the 429 of the host with the policy; another tenant keeps its own room; simultaneous requests take turns under the lock of the tenant.
/// </summary>
public sealed partial class StructureEndpointsExportQuotaTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task Past_its_exports_in_progress_or_its_requests_of_the_hour_a_tenant_gets_429_RateLimited_and_another_tenant_does_not()
    {
        // Two exports in progress and five requests an hour, so both limits show within one test.
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, static services =>
        {
            services.Configure<Api::Jornada.Api.RateLimiting.ExportsLimits>(static limits => limits.RequestsPerHour = 5);
            services.Configure<ExportQueueLimits>(static limits => limits.InProgress = 2);
        });
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (employer, _) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var today = SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date;
        var (from, to) = (Iso(today.PlusDays(-30)), Iso(today));

        // Requests 1 and 2: two in progress, one waiting and one a worker already took (Running counts as well).
        var first = await QueuedExportAsync(hr, employer, from, to);
        var second = await QueuedExportAsync(hr, employer, from, to);
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE rep.ExportJob SET [Status] = 'Running', StartedAtUtc = SYSUTCDATETIME() WHERE Id = @id;";
            command.Parameters.Add(new SqlParameter("@id", Guid.Parse(second)));
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        // Request 3: no room. A 429 RateLimited that says when to retry, without the headers of the hourly policy, and nothing queued.
        var key = Guid.NewGuid().ToString();
        var draft = ExportDraft(employer, from, to);
        using (var full = await PostExportAsync(hr, draft, key))
        {
            var text = await full.Content.ReadAsStringAsync(Token);
            full.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, text);
            full.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
            ((string?)JsonNode.Parse(text)!["code"]).ShouldBe("RateLimited");
            full.Headers.GetValues("Retry-After").Single().ShouldBe("60");
            full.Headers.Contains("RateLimit-Policy").ShouldBeFalse();
        }

        (await ExportCountAsync(identity.Database)).ShouldBe(2);

        // Each accepted request queued its export through the outbox, in its own transaction (05 §9.1): one ExportRequestedV1 with its id and its tenant.
        // The 429 queued nothing.
        var tenantA = TestDatabase.TenantA.Value;
        (await ExportRequestsAsync(identity.Database)).ShouldBe([(tenantA, Guid.Parse(first)), (tenantA, Guid.Parse(second))], ignoreOrder: true);

        // The requester cancels the one still waiting: the same key now queues (its 429 was not kept as its answer).
        (await SendAsync(hr, HttpMethod.Post, $"/api/v1/exports/{first}/cancel")).Status.ShouldBe(HttpStatusCode.OK);
        var retried = await RequestExportAsync(hr, draft, key);
        retried.Status.ShouldBe(HttpStatusCode.Accepted, retried.Body.ToJsonString());
        (await ExportCountAsync(identity.Database)).ShouldBe(3);
        var third = Guid.Parse((string)retried.Body["exportId"]!);
        (await ExportRequestsAsync(identity.Database))
            .ShouldBe([(tenantA, Guid.Parse(first)), (tenantA, Guid.Parse(second)), (tenantA, third)], ignoreOrder: true);

        // Request 5: the running one and the retried one fill the room again (the queue answers, not the hour).
        using (var again = await PostExportAsync(hr, ExportDraft(employer, from, to), Guid.NewGuid().ToString()))
        {
            again.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            again.Headers.GetValues("Retry-After").Single().ShouldBe("60");
        }

        // Request 6: past the five of the hour, the host answers before the handler, with the policy and its quota, whoever of the tenant asks.
        using (var hourly = await PostExportAsync(admin, ExportDraft(employer, from, to), Guid.NewGuid().ToString()))
        {
            hourly.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            ((string?)JsonNode.Parse(await hourly.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("RateLimited");
            var seconds = int.Parse(hourly.Headers.GetValues("Retry-After").Single(), CultureInfo.InvariantCulture);
            seconds.ShouldBeInRange(1, 720);
            hourly.Headers.GetValues("RateLimit-Policy").Single().ShouldBe("\"exports\";q=5;w=3600");
        }

        (await ExportCountAsync(identity.Database)).ShouldBe(3);
        (await ExportRequestsAsync(identity.Database)).Count.ShouldBe(3, "neither 429 queued anything");

        // Another tenant has its own requests and its own exports in progress.
        using var tenantBAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        var (tenantBEmployer, _) = await StructureAsync(tenantBAdmin, "BBB990101AB1", "GDL-01");
        var tenantBExport = await RequestExportAsync(tenantBAdmin, ExportDraft(tenantBEmployer, from, to), Guid.NewGuid().ToString());
        tenantBExport.Status.ShouldBe(HttpStatusCode.Accepted);
        (await ExportRequestsAsync(identity.Database)).ShouldContain((TestDatabase.TenantB.Value, Guid.Parse((string)tenantBExport.Body["exportId"]!)));
    }
}

public abstract partial class StructureEndpointsTests
{
    // The ExportRequestedV1 of the outbox, with the tenant of each message and the export it names (owner connection: every tenant).
    private protected static async Task<List<(Guid Tenant, Guid Export)>> ExportRequestsAsync(TestDatabase database) =>
        [.. (await PunchPipelineTests.EventsAsync(database))
            .Where(static message => message.Type == nameof(ExportRequestedV1))
            .Select(static message => (message.TenantId, PunchPipelineTests.Read<ExportRequestedV1>(message).ExportId))];
}

public sealed partial class StructureEndpointsExportQuotaTests
{
    [Fact]
    public async Task Simultaneous_requests_of_a_tenant_with_room_for_one_take_turns_under_its_lock_and_only_one_is_queued()
    {
        // Room for one export in progress: without the lock of the tenant (sp_getapplock held to the end of the transaction), every request would count
        // none in progress and all of them would be queued.
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, static services => services.Configure<ExportQueueLimits>(static limits => limits.InProgress = 1));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (employer, _) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var today = SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date;
        var (from, to) = (Iso(today.PlusDays(-30)), Iso(today));

        const int Requests = 5;
        var responses = await Task.WhenAll(Enumerable.Range(0, Requests)
            .Select(_ => PostExportAsync(hr, ExportDraft(employer, from, to), Guid.NewGuid().ToString())));
        try
        {
            var statuses = responses.Select(static response => response.StatusCode).ToArray();
            statuses.Count(static status => status == HttpStatusCode.Accepted).ShouldBe(1, string.Join(", ", statuses));
            statuses.Count(static status => status == HttpStatusCode.TooManyRequests).ShouldBe(Requests - 1, string.Join(", ", statuses));
            foreach (var refused in responses.Where(static response => response.StatusCode == HttpStatusCode.TooManyRequests))
            {
                ((string?)JsonNode.Parse(await refused.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("RateLimited");
                refused.Headers.GetValues("Retry-After").Single().ShouldBe("60");
            }
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        (await ExportCountAsync(identity.Database)).ShouldBe(1);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Requests an export with the given <c>Idempotency-Key</c> and returns the whole response, headers included.</summary>
    private protected static async Task<HttpResponseMessage> PostExportAsync(HttpClient client, JsonObject draft, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthorityExports) { Content = JsonContent.Create(draft) };
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request, Token);
    }
}
