using System.Net;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using Jornada.Api.RateLimiting;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The quota of the online punches (07 §1.7, <c>punch-online</c>; BLK-F1-006 part 6g-2): a token bucket for each person in each tenant, and a 429
/// <c>RateLimited</c> that says how long to wait. The real host with two punches a minute and a burst of two (<see cref="RateLimitedApiFactory"/>).
/// </summary>
public sealed class RateLimitingTests(RateLimitedApiFactory factory) : IClassFixture<RateLimitedApiFactory>
{
    private const string Path = TestEndpoints.Prefix + "/rate-limited";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_limits_by_default_are_those_of_07_a_bucket_of_six_that_gets_one_back_every_five_seconds_without_a_queue()
    {
        var limits = new PunchOnlineLimits();
        (limits.PermitsPerMinute, limits.Burst).ShouldBe((12, 6));
        limits.IsValid.ShouldBeTrue();

        var bucket = limits.ToTokenBucket();
        bucket.TokenLimit.ShouldBe(6);
        bucket.TokensPerPeriod.ShouldBe(1);
        bucket.ReplenishmentPeriod.ShouldBe(TimeSpan.FromSeconds(5));
        bucket.QueueLimit.ShouldBe(0);
        bucket.AutoReplenishment.ShouldBeTrue();

        // A bucket needs one punch a minute at least and one per millisecond at most, and room for one.
        new PunchOnlineLimits { PermitsPerMinute = 0 }.IsValid.ShouldBeFalse();
        new PunchOnlineLimits { PermitsPerMinute = 60_001 }.IsValid.ShouldBeFalse();
        new PunchOnlineLimits { Burst = 0 }.IsValid.ShouldBeFalse();
        new PunchOnlineLimits { Burst = 10_001 }.IsValid.ShouldBeFalse();
        new PunchOnlineLimits { PermitsPerMinute = 60_000, Burst = 10_000 }.ToTokenBucket().ReplenishmentPeriod.ShouldBe(TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public void Each_person_in_each_tenant_has_a_bucket_and_a_request_without_a_person_has_none()
    {
        var tenant = Guid.CreateVersion7().ToString();
        var other = Guid.CreateVersion7().ToString();
        var subject = Guid.CreateVersion7().ToString();

        PunchOnlinePolicy.PartitionOf(Person(tenant, subject)).ShouldBe(tenant + "|" + subject);
        PunchOnlinePolicy.PartitionOf(Person(other, subject)).ShouldBe(other + "|" + subject);
        PunchOnlinePolicy.PartitionOf(Person(tenant: null, subject)).ShouldBe("-|" + subject);

        // Without a session, or a session that names nobody: nothing to count (the operation answers 401 before).
        PunchOnlinePolicy.PartitionOf(new ClaimsPrincipal(new ClaimsIdentity())).ShouldBeNull();
        PunchOnlinePolicy.PartitionOf(new ClaimsPrincipal(new ClaimsIdentity([new Claim(JornadaOidc.SubjectClaim, subject)]))).ShouldBeNull();
        PunchOnlinePolicy.PartitionOf(new ClaimsPrincipal(new ClaimsIdentity([new Claim(JornadaOidc.TenantIdClaim, tenant)], "Test"))).ShouldBeNull();
    }

    [Fact]
    public void The_429_says_in_whole_seconds_when_to_retry_and_the_policy_with_its_quota()
    {
        // The limiter says 4.2 s: the client waits 5, never less than what it was told.
        var context = new DefaultHttpContext();
        RateLimitResponse.Reject(context, new Lease(TimeSpan.FromSeconds(4.2)), "punch-online", 12, TimeSpan.FromMinutes(1));
        context.Response.Headers.RetryAfter.ToString().ShouldBe("5");
        context.Response.Headers[RateLimitResponse.PolicyHeader].ToString().ShouldBe("\"punch-online\";q=12;w=60");
        context.Response.Headers[RateLimitResponse.LimitHeader].ToString().ShouldBe("\"punch-online\";r=0;t=5");

        // Without the time from the limiter, one permit of the window; and never less than one second (07: minimum 1).
        var unknown = new DefaultHttpContext();
        RateLimitResponse.Reject(unknown, new Lease(retryAfter: null), "punch-online", 12, TimeSpan.FromMinutes(1));
        unknown.Response.Headers.RetryAfter.ToString().ShouldBe("5");
        var soon = new DefaultHttpContext();
        RateLimitResponse.Reject(soon, new Lease(TimeSpan.FromMilliseconds(1)), "punch-online", 12, TimeSpan.FromMinutes(1));
        soon.Response.Headers.RetryAfter.ToString().ShouldBe("1");
        soon.Response.Headers[RateLimitResponse.LimitHeader].ToString().ShouldBe("\"punch-online\";r=0;t=1");
    }

    [Fact]
    public async Task Past_the_burst_a_person_gets_429_RateLimited_with_Retry_After_and_another_person_or_tenant_does_not()
    {
        var tenant = Guid.CreateVersion7().ToString();
        var person = tenant + "|" + Guid.CreateVersion7();
        using var client = factory.CreateClient();

        (await GetAsync(client, person)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, person)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // The third in the same minute: the bucket of two is empty, and it gets one back every 30 seconds.
        using var rejected = await GetAsync(client, person);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = JsonNode.Parse(await rejected.Content.ReadAsStringAsync(Token))!;
        ((string?)problem["code"]).ShouldBe("RateLimited");
        ((int?)problem["status"]).ShouldBe(429);
        var seconds = int.Parse(rejected.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture);
        seconds.ShouldBeInRange(1, 30);
        rejected.Headers.GetValues(RateLimitResponse.PolicyHeader).Single().ShouldBe("\"punch-online\";q=2;w=60");
        rejected.Headers.GetValues(RateLimitResponse.LimitHeader).Single().ShouldBe($"\"punch-online\";r=0;t={seconds}");

        // Another person of the same tenant, the same person in another tenant, and a session without a tenant: each has its own bucket.
        (await GetAsync(client, tenant + "|" + Guid.CreateVersion7())).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, Guid.CreateVersion7() + person[person.IndexOf('|', StringComparison.Ordinal)..])).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, person[person.IndexOf('|', StringComparison.Ordinal)..])).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_request_without_a_person_is_not_counted()
    {
        // The real operation requires a session and answers 401 before the limiter; here the endpoint is anonymous, to see that nothing is counted.
        using var client = factory.CreateClient();
        for (var request = 0; request < 4; request++)
        {
            (await GetAsync(client, person: null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    [Fact]
    public void The_host_reads_the_limits_from_its_configuration()
    {
        var limits = factory.Services.GetRequiredService<IOptions<PunchOnlineLimits>>().Value;
        (limits.PermitsPerMinute, limits.Burst).ShouldBe((2, 2));
    }

    [Fact]
    public void Wrong_limits_stop_the_host_before_the_first_punch()
    {
        using var wrong = new WrongLimitsApiFactory();
        Should.Throw<OptionsValidationException>(() => wrong.CreateClient()).Message.ShouldContain("RateLimiting:PunchOnline");
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string? person)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        if (person is not null)
        {
            request.Headers.Add(TestEndpoints.TestPersonHeader, person);
        }

        return await client.SendAsync(request, Token);
    }

    private static ClaimsPrincipal Person(string? tenant, string subject)
    {
        List<Claim> claims = [new(JornadaOidc.SubjectClaim, subject)];
        if (tenant is not null)
        {
            claims.Add(new(JornadaOidc.TenantIdClaim, tenant));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    private sealed class Lease(TimeSpan? retryAfter) : RateLimitLease
    {
        public override bool IsAcquired => false;

        public override IEnumerable<string> MetadataNames => retryAfter is null ? [] : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = retryAfter;
            return retryAfter is not null && metadataName == MetadataName.RetryAfter.Name;
        }
    }

    private sealed class WrongLimitsApiFactory : RateLimitedApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(PunchOnlineLimits.Section + ":Burst", "0");
        }
    }
}
