using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Api.Idempotency;
using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// <c>Idempotency-Key</c> through the real pipeline (07 §1.4; BLK-F0-005, «Terminado cuando»): 428 without it, the same response with <c>Idempotent-Replayed</c> and a single
/// effect for the same key and body, 422 for another body, 409 while the first request runs, and a 5xx or an exception that forgets the key. The store is an
/// in-memory double here; <c>IdempotencyStoreTests</c> runs the SQL store under row-level security.
/// </summary>
public sealed class IdempotencyKeyTests(IdempotencyApiFactory factory) : IClassFixture<IdempotencyApiFactory>
{
    private const string Path = TestEndpoints.Prefix + "/idempotent";

    [Fact]
    public async Task A_post_that_creates_a_resource_without_the_header_is_refused_with_428()
    {
        using var client = factory.CreateTenantClient();

        using var response = await client.PostAsJsonAsync(Path, new { name = "sin-clave" }, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);
        var problem = await ReadProblemAsync(response);
        problem["code"]!.GetValue<string>().ShouldBe("IdempotencyKeyRequired");
        problem["type"]!.GetValue<string>().ShouldBe("https://errors.jornada.mx/IdempotencyKeyRequired");
        problem["traceId"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task The_same_key_and_body_repeat_the_first_response_with_the_replay_header_and_a_single_effect()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();

        using var first = await PostAsync(client, Path, key, """{"name":"alta"}""");
        using var second = await PostAsync(client, Path, key, """{"name":"alta"}""");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        first.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeFalse();
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.Headers.GetValues(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBe(["true"]);
        second.Headers.Location.ShouldBe(first.Headers.Location);
        second.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        (await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .ShouldBe(await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "the endpoint ran once: the replay carries the number of that run");
    }

    [Fact]
    public async Task The_same_json_with_other_member_order_and_spacing_is_the_same_request()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();

        using var first = await PostAsync(client, Path, key, """{"name":"orden","extra":[1,{"b":2,"a":1}]}""");
        using var second = await PostAsync(client, Path, key, """ { "extra" : [ 1, { "a": 1, "b": 2 } ], "name" : "orden" } """);

        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeTrue();
        second.Headers.Location.ShouldBe(first.Headers.Location);
    }

    [Fact]
    public async Task A_json_body_with_a_lone_surrogate_is_hashed_as_it_came_and_refused_by_the_binding_never_a_500()
    {
        using var client = factory.CreateTenantClient();

        // JsonDocument parses the escape, but its string cannot be written back as UTF-8 (MINOR of #163 for the punch, found again in BLK-F1-019 part 19c-2).
        using var response = await PostAsync(client, Path, Guid.NewGuid(), """{"name":"antes \uD83D después"}""");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain("antes");
    }

    [Fact]
    public async Task The_same_key_with_another_body_or_on_another_endpoint_is_refused_with_422()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();
        using var first = await PostAsync(client, Path, key, """{"name":"uno","extra":[1,2]}""");

        using var otherBody = await PostAsync(client, Path, key, """{"name":"dos","extra":[1,2]}""");
        using var otherEndpoint = await PostAsync(client, Path + "/other", key, """{"name":"uno","extra":[1,2]}""");

        // The order of an array is content (the order of the punches of a batch, for one): only the members of an object are sorted.
        using var reorderedArray = await PostAsync(client, Path, key, """{"name":"uno","extra":[2,1]}""");

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        foreach (var refused in new[] { otherBody, otherEndpoint, reorderedArray })
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await ReadProblemAsync(refused))["code"]!.GetValue<string>().ShouldBe("IdempotencyKeyReused");
        }
    }

    [Fact]
    public async Task A_key_that_is_not_a_uuid_is_a_validation_error_on_the_header()
    {
        using var client = factory.CreateTenantClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Path) { Content = Json("""{"name":"x"}""") };
        request.Headers.TryAddWithoutValidation(IdempotencyKeyMiddleware.HeaderName, "no-es-un-uuid");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblemAsync(response);
        problem["code"]!.GetValue<string>().ShouldBe("ValidationFailed");
        problem["errors"]!.AsObject().Select(static field => field.Key).ShouldBe([IdempotencyKeyMiddleware.HeaderName]);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task A_server_error_forgets_the_key_so_the_retry_runs_and_is_then_replayed()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();
        var body = $$"""{"name":"falla-{{key:N}}"}""";

        using var failed = await PostAsync(client, Path + "/fail-once", key, body);
        using var retried = await PostAsync(client, Path + "/fail-once", key, body);
        using var replayed = await PostAsync(client, Path + "/fail-once", key, body);

        failed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        retried.StatusCode.ShouldBe(HttpStatusCode.Created);
        retried.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeFalse("a 5xx is not stored: the retry runs");
        replayed.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeTrue();
        replayed.Headers.Location.ShouldBe(retried.Headers.Location);
    }

    [Fact]
    public async Task A_rate_limited_response_forgets_the_key_so_the_retry_after_its_delay_runs()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();
        var body = $$"""{"name":"limite-{{key:N}}"}""";

        using var limited = await PostAsync(client, Path + "/rate-limited-once", key, body);
        using var retried = await PostAsync(client, Path + "/rate-limited-once", key, body);

        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.ShouldNotBeNull();
        retried.StatusCode.ShouldBe(HttpStatusCode.Created, "a 429 had no effect: repeating it would block the retry for 24 h");
        retried.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeFalse();
    }

    [Fact]
    public async Task A_replay_carries_the_headers_of_the_contract_of_the_original_response()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();

        using var first = await PostAsync(client, Path + "/with-etag", key, """{"name":"etag"}""");
        using var second = await PostAsync(client, Path + "/with-etag", key, """{"name":"etag"}""");

        first.Headers.ETag.ShouldNotBeNull();
        second.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeTrue();
        second.Headers.ETag.ShouldBe(first.Headers.ETag, "07 §1.6: the client sends it in the If-Match of its next change");
        second.Content.Headers.LastModified.ShouldBe(first.Content.Headers.LastModified);
        second.Headers.Location.ShouldBe(first.Headers.Location);
    }

    [Fact]
    public async Task A_request_that_failed_after_its_commit_is_never_run_again_and_its_retry_is_told_to_read_the_resource()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();
        var body = $$"""{"name":"aplicada-{{key:N}}"}""";

        using var failed = await PostAsync(client, Path + "/commit-then-fail", key, body);
        using var retried = await PostAsync(client, Path + "/commit-then-fail", key, body);

        failed.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        retried.StatusCode.ShouldBe(HttpStatusCode.Conflict, "the effect happened: running it again would repeat it");
        retried.Headers.RetryAfter.ShouldBeNull("the response is gone for good: waiting would not bring it back");
        var problem = await ReadProblemAsync(retried);
        problem["code"]!.GetValue<string>().ShouldBe("Conflict");
        problem["detail"]!.GetValue<string>().ShouldContain("ya se aplicó");
    }

    [Fact]
    public async Task An_exception_forgets_the_key_so_the_retry_runs()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();
        var body = $$"""{"name":"excepcion-{{key:N}}"}""";

        using var failed = await PostAsync(client, Path + "/throw-once", key, body);
        using var retried = await PostAsync(client, Path + "/throw-once", key, body);

        failed.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        (await ReadProblemAsync(failed))["code"]!.GetValue<string>().ShouldBe("InternalError");
        retried.StatusCode.ShouldBe(HttpStatusCode.Created);
        retried.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeFalse();
    }

    [Fact]
    public async Task The_same_key_while_the_first_request_runs_is_a_409_and_the_endpoint_runs_once()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();
        var name = $"espera-{key:N}";
        var body = $$"""{"name":"{{name}}"}""";
        var gate = TestEndpoints.Gates.GetOrAdd(name, static _ => new TestEndpoints.Gate());

        var running = PostAsync(client, Path + "/wait", key, body);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        HttpResponseMessage concurrent;
        try
        {
            // A timeout, not a hang, when the second request enters the endpoint too and waits on the same gate.
            concurrent = await PostAsync(client, Path + "/wait", key, body).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            gate.Release.TrySetResult();
        }

        using var first = await running;
        using var after = await PostAsync(client, Path + "/wait", key, body);

        using (concurrent)
        {
            concurrent.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            concurrent.Headers.RetryAfter.ShouldNotBeNull("still running: retry in a few seconds");
            (await ReadProblemAsync(concurrent))["code"]!.GetValue<string>().ShouldBe("Conflict");
        }

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        after.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeTrue();
        after.Headers.Location.ShouldBe(first.Headers.Location);
    }

    [Fact]
    public async Task Each_tenant_has_its_own_keys()
    {
        using var tenantA = factory.CreateTenantClient();
        using var tenantB = factory.CreateTenantClient();
        var key = Guid.NewGuid();

        using var fromA = await PostAsync(tenantA, Path, key, """{"name":"a"}""");
        using var fromB = await PostAsync(tenantB, Path, key, """{"name":"b"}""");

        fromB.StatusCode.ShouldBe(HttpStatusCode.Created, "the key of another tenant is neither a replay nor a mismatch");
        fromB.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeFalse();
        fromB.Headers.Location.ShouldNotBe(fromA.Headers.Location);
    }

    [Fact]
    public async Task Another_user_of_the_tenant_with_the_same_key_gets_422_and_never_the_response_of_the_first()
    {
        var tenant = Guid.CreateVersion7();
        using var ana = factory.CreateClientFor(tenant, Guid.CreateVersion7());
        using var luis = factory.CreateClientFor(tenant, Guid.CreateVersion7());
        var key = Guid.NewGuid();

        using var fromAna = await PostAsync(ana, Path, key, """{"name":"compartida"}""");
        using var fromLuis = await PostAsync(luis, Path, key, """{"name":"compartida"}""");
        using var againFromAna = await PostAsync(ana, Path, key, """{"name":"compartida"}""");

        fromAna.StatusCode.ShouldBe(HttpStatusCode.Created);
        fromLuis.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, "the key of Ana is not Luis's: no replay, and the endpoint authorizes Luis on its own");
        (await ReadProblemAsync(fromLuis))["code"]!.GetValue<string>().ShouldBe("IdempotencyKeyReused");
        againFromAna.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeTrue("control: Ana still gets her response");
    }

    [Fact]
    public async Task Two_principals_whose_subject_is_not_a_uuid_never_share_a_key()
    {
        var tenant = Guid.CreateVersion7();
        using var integrationA = factory.CreateClientFor(tenant, "integracion-nomina");
        using var integrationB = factory.CreateClientFor(tenant, "integracion-erp");
        var key = Guid.NewGuid();

        using var fromA = await PostAsync(integrationA, Path, key, """{"name":"cliente"}""");
        using var fromB = await PostAsync(integrationB, Path, key, """{"name":"cliente"}""");
        using var againFromA = await PostAsync(integrationA, Path, key, """{"name":"cliente"}""");

        fromA.StatusCode.ShouldBe(HttpStatusCode.Created);
        fromB.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, "a subject that is not a UUID is still a subject, never \"no subject\"");
        againFromA.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeTrue("control: the same client_id is the same subject");
    }

    [Fact]
    public async Task An_authenticated_principal_without_a_subject_is_refused_instead_of_sharing_keys()
    {
        using var client = factory.CreateClientWithoutSubject(Guid.CreateVersion7());

        using var response = await PostAsync(client, Path, Guid.NewGuid(), """{"name":"sin-sujeto"}""");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ReadProblemAsync(response))["code"]!.GetValue<string>().ShouldBe("Forbidden");
    }

    [Fact]
    public async Task A_transition_action_accepts_a_request_without_the_header_and_an_endpoint_without_the_metadata_ignores_it()
    {
        using var client = factory.CreateTenantClient();
        var key = Guid.NewGuid();

        using var optional = await client.PostAsJsonAsync(Path + "/optional", new { name = "transicion" }, TestContext.Current.CancellationToken);
        using var echoOne = await PostAsync(client, TestEndpoints.Prefix + "/echo", key, """{"name":"uno"}""");
        using var echoTwo = await PostAsync(client, TestEndpoints.Prefix + "/echo", key, """{"name":"dos"}""");

        optional.StatusCode.ShouldBe(HttpStatusCode.Created);
        echoOne.StatusCode.ShouldBe(HttpStatusCode.OK);
        echoTwo.StatusCode.ShouldBe(HttpStatusCode.OK, "no metadata: the key means nothing to this endpoint");
    }

    [Fact]
    public async Task Only_a_post_takes_the_key_a_put_goes_by_If_Match()
    {
        using var client = factory.CreateTenantClient();

        using var put = await client.PutAsJsonAsync(Path + "/put-too", new { name = "put" }, TestContext.Current.CancellationToken);
        using var post = await client.PostAsJsonAsync(Path + "/put-too", new { name = "post" }, TestContext.Current.CancellationToken);

        put.StatusCode.ShouldBe(HttpStatusCode.Created, "07 §1.4: Idempotency-Key is for the POSTs; a PUT is idempotent by itself and goes by If-Match");
        post.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);
    }

    [Fact]
    public async Task Without_a_tenant_the_key_is_not_looked_up()
    {
        // SUPUESTO of the middleware: without a tenant the request is not authenticated and its authorization refuses it (BLK-F0-006).
        using var client = factory.CreateClient();
        var key = Guid.NewGuid();

        using var first = await PostAsync(client, Path, key, """{"name":"anonimo"}""");
        using var second = await PostAsync(client, Path, key, """{"name":"anonimo"}""");

        second.Headers.Contains(IdempotencyKeyMiddleware.ReplayedHeaderName).ShouldBeFalse();
        second.Headers.Location.ShouldNotBe(first.Headers.Location);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, Guid key, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Json(json) };
        request.Headers.Add(IdempotencyKeyMiddleware.HeaderName, key.ToString("D"));
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonObject> ReadProblemAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!;
}

/// <summary>
/// The real host with <see cref="TestEndpoints"/>, an in-memory <see cref="IIdempotencyStore"/> and a tenant taken from <see cref="TenantHeader"/>. ONLY here:
/// the real host takes the tenant from the validated token (05 §4.3), never from a header.
/// </summary>
public sealed class IdempotencyApiFactory : ApiFactory
{
    internal const string TenantHeader = "X-Test-Tenant";

    internal const string UserHeader = "X-Test-User";

    internal const string WithoutSubjectHeader = "X-Test-Principal-Without-Subject";

    public IdempotencyApiFactory()
        : base("Development", withTestEndpoints: true, pseudonymizationKey: null)
    {
    }

    /// <summary>A client of a new tenant.</summary>
    internal HttpClient CreateTenantClient() => CreateClientFor(Guid.CreateVersion7(), user: null);

    /// <summary>A client of a tenant and, optionally, an authenticated user of it.</summary>
    internal HttpClient CreateClientFor(Guid tenant, Guid? user) => CreateClientFor(tenant, user?.ToString("D"));

    /// <summary>A client of a tenant and, optionally, a principal whose subject is any text (a client_id, for one).</summary>
    internal HttpClient CreateClientFor(Guid tenant, string? subject)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TenantHeader, tenant.ToString("D"));
        if (subject is not null)
        {
            client.DefaultRequestHeaders.Add(UserHeader, subject);
        }

        return client;
    }

    /// <summary>A client of a tenant whose principal is authenticated but has no subject.</summary>
    internal HttpClient CreateClientWithoutSubject(Guid tenant)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TenantHeader, tenant.ToString("D"));
        client.DefaultRequestHeaders.Add(WithoutSubjectHeader, "1");
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IIdempotencyStore>();
            services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
            services.AddSingleton<IStartupFilter, TenantFromHeader>();
        });
    }

    private sealed class TenantFromHeader : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                // The subject the token validation of BLK-F0-006 will set ("sub").
                if (context.Request.Headers.TryGetValue(UserHeader, out var user))
                {
                    context.User = new System.Security.Claims.ClaimsPrincipal(
                        new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sub", user.ToString())], authenticationType: "Test"));
                }
                else if (context.Request.Headers.ContainsKey(WithoutSubjectHeader))
                {
                    context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(authenticationType: "Test"));
                }

                if (context.Request.Headers.TryGetValue(TenantHeader, out var value) && TenantId.TryParse(value.ToString(), out var tenant))
                {
                    using (TenantScope.Begin(tenant))
                    {
                        await nextMiddleware(context);
                    }

                    return;
                }

                await nextMiddleware(context);
            });
            next(app);
        };
    }

    /// <summary>The store with the semantics of <c>SqlIdempotencyStore</c>, keyed by tenant and key, in memory.</summary>
    private sealed class InMemoryIdempotencyStore(ITenantContext tenantContext) : IIdempotencyStore, TestEndpoints.ICommitSimulator
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<(TenantId, Guid), (byte[] Hash, StoredResponse? Response, Guid? Subject, DateTime StartedAtUtc)> _records = [];
        private readonly HashSet<(TenantId, Guid)> _committed = [];
        private long _starts;

        // What IdempotencyCommitParticipant does in the transaction of a command.
        public void MarkCommitted(Guid key)
        {
            lock (_gate)
            {
                _committed.Add(Id(key));
            }
        }

        public Task<IdempotencyBegin> BeginAsync(Guid key, byte[] requestHash, Guid? subject, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var id = Id(key);
                if (!_records.TryGetValue(id, out var record))
                {
                    // A distinct identity per record, as the CreatedAtUtc of SqlIdempotencyStore: Complete and Abandon must get it back.
                    var startedAtUtc = new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(++_starts);
                    _records[id] = (requestHash, null, subject, startedAtUtc);
                    return Task.FromResult(new IdempotencyBegin(IdempotencyOutcome.Started, StartedAtUtc: startedAtUtc));
                }

                return Task.FromResult(
                    record.Subject != subject || !record.Hash.AsSpan().SequenceEqual(requestHash) ? new IdempotencyBegin(IdempotencyOutcome.Mismatch)
                    : record.Response is not null ? new IdempotencyBegin(IdempotencyOutcome.Replay, record.Response)
                    : _committed.Contains(id) ? new IdempotencyBegin(IdempotencyOutcome.AppliedWithoutResponse)
                    : new IdempotencyBegin(IdempotencyOutcome.InProgress));
            }
        }

        public Task CompleteAsync(Guid key, DateTime startedAtUtc, StoredResponse response, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                // The test endpoints commit nothing: an error response is forgotten, as SqlIdempotencyStore does without a committed command.
                var id = Id(key);
                if (!_records.TryGetValue(id, out var record) || record.StartedAtUtc != startedAtUtc)
                {
                    return Task.CompletedTask;
                }

                if (response.Status >= 400 && !_committed.Contains(id))
                {
                    _records.Remove(id);
                }
                else
                {
                    _records[id] = record with { Response = response };
                }
            }

            return Task.CompletedTask;
        }

        public Task AbandonAsync(Guid key, DateTime startedAtUtc, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                // Only its own record, and only before a commit, as SqlIdempotencyStore.
                var id = Id(key);
                if (!_committed.Contains(id) && _records.TryGetValue(id, out var record) && record.StartedAtUtc == startedAtUtc)
                {
                    _records.Remove(id);
                }
            }

            return Task.CompletedTask;
        }

        private (TenantId, Guid) Id(Guid key) => (tenantContext.TenantId ?? throw new InvalidOperationException("No tenant."), key);
    }
}
