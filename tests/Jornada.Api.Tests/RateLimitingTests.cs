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
/// The quotas of 07 §1.7 that the host counts: the online punches (<c>punch-online</c>; BLK-F1-006 part 6g-2), a token bucket for each person in each
/// tenant, and the requests of exports (<c>exports</c>; BLK-F1-029 part 29e-3), one for each tenant; past them, a 429 <c>RateLimited</c> that says how long
/// to wait. The real host with two punches a minute and a burst of two, and two requests of exports an hour (<see cref="RateLimitedApiFactory"/>).
/// </summary>
public sealed class RateLimitingTests(RateLimitedApiFactory factory) : IClassFixture<RateLimitedApiFactory>
{
    private const string Path = TestEndpoints.Prefix + "/rate-limited";

    private const string ExportsPath = TestEndpoints.Prefix + "/rate-limited-exports";

    private const string ReportsPath = TestEndpoints.Prefix + "/rate-limited-reports";

    private const string ReadPath = TestEndpoints.Prefix + "/rate-limited-reads";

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

    [Fact]
    public void The_limit_of_the_exports_by_default_is_that_of_07_a_bucket_of_twenty_that_gets_one_back_every_three_minutes_without_a_queue()
    {
        var limits = new ExportsLimits();
        limits.RequestsPerHour.ShouldBe(20);
        limits.IsValid.ShouldBeTrue();

        var bucket = limits.ToTokenBucket();
        bucket.TokenLimit.ShouldBe(20);
        bucket.TokensPerPeriod.ShouldBe(1);
        bucket.ReplenishmentPeriod.ShouldBe(TimeSpan.FromMinutes(3));
        bucket.QueueLimit.ShouldBe(0);
        bucket.AutoReplenishment.ShouldBeTrue();

        // From one request an hour to one every 36 ms.
        new ExportsLimits { RequestsPerHour = 0 }.IsValid.ShouldBeFalse();
        new ExportsLimits { RequestsPerHour = 100_001 }.IsValid.ShouldBeFalse();
        new ExportsLimits { RequestsPerHour = 100_000 }.ToTokenBucket().ReplenishmentPeriod.ShouldBe(TimeSpan.FromMilliseconds(36));
    }

    [Fact]
    public void Each_tenant_has_a_bucket_of_exports_shared_by_its_people_and_a_request_without_a_tenant_has_none()
    {
        var tenant = Guid.CreateVersion7().ToString();
        var other = Guid.CreateVersion7().ToString();

        ExportsPolicy.PartitionOf(Person(tenant, Guid.CreateVersion7().ToString())).ShouldBe(tenant);
        ExportsPolicy.PartitionOf(Person(tenant, Guid.CreateVersion7().ToString())).ShouldBe(tenant);
        ExportsPolicy.PartitionOf(Person(other, Guid.CreateVersion7().ToString())).ShouldBe(other);

        // The platform has no exports of a tenant, and a request without a session answers 401 before.
        ExportsPolicy.PartitionOf(Person(tenant: null, Guid.CreateVersion7().ToString())).ShouldBeNull();
        ExportsPolicy.PartitionOf(new ClaimsPrincipal(new ClaimsIdentity([new Claim(JornadaOidc.TenantIdClaim, tenant)]))).ShouldBeNull();
    }

    [Fact]
    public async Task Past_its_requests_of_the_hour_a_tenant_gets_429_RateLimited_with_the_policy_exports_and_another_tenant_does_not()
    {
        var tenant = Guid.CreateVersion7().ToString();
        using var client = factory.CreateClient();

        (await GetAsync(client, tenant + "|" + Guid.CreateVersion7(), ExportsPath)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, tenant + "|" + Guid.CreateVersion7(), ExportsPath)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // The third of the tenant in the same hour, by a third person: the bucket of the tenant is empty, and it gets one back every 30 minutes.
        using var rejected = await GetAsync(client, tenant + "|" + Guid.CreateVersion7(), ExportsPath);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        ((string?)JsonNode.Parse(await rejected.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("RateLimited");
        var seconds = int.Parse(rejected.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture);
        seconds.ShouldBeInRange(1, 1_800);
        rejected.Headers.GetValues(RateLimitResponse.PolicyHeader).Single().ShouldBe("\"exports\";q=2;w=3600");
        rejected.Headers.GetValues(RateLimitResponse.LimitHeader).Single().ShouldBe($"\"exports\";r=0;t={seconds}");

        // Another tenant has its own bucket; the online punches of the tenant are another policy.
        (await GetAsync(client, Guid.CreateVersion7() + "|" + Guid.CreateVersion7(), ExportsPath)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, tenant + "|" + Guid.CreateVersion7())).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void The_host_reads_the_limit_of_the_exports_from_its_configuration()
    {
        factory.Services.GetRequiredService<IOptions<ExportsLimits>>().Value.RequestsPerHour.ShouldBe(2);
    }

    [Fact]
    public void A_wrong_limit_of_the_exports_stops_the_host()
    {
        using var wrong = new WrongExportsLimitsApiFactory();
        Should.Throw<OptionsValidationException>(() => wrong.CreateClient()).Message.ShouldContain("RateLimiting:Exports");
    }

    [Fact]
    public void The_limit_of_the_reports_by_default_is_that_of_07_a_bucket_of_120_that_gets_one_back_every_half_second_without_a_queue()
    {
        var limits = new ReportsLimits();
        limits.RequestsPerMinute.ShouldBe(120);
        limits.IsValid.ShouldBeTrue();

        var bucket = limits.ToTokenBucket();
        bucket.TokenLimit.ShouldBe(120);
        bucket.TokensPerPeriod.ShouldBe(1);
        bucket.ReplenishmentPeriod.ShouldBe(TimeSpan.FromMilliseconds(500));
        bucket.QueueLimit.ShouldBe(0);
        bucket.AutoReplenishment.ShouldBeTrue();

        // From one read a minute to one every 0.6 ms.
        new ReportsLimits { RequestsPerMinute = 0 }.IsValid.ShouldBeFalse();
        new ReportsLimits { RequestsPerMinute = 100_001 }.IsValid.ShouldBeFalse();
        new ReportsLimits { RequestsPerMinute = 100_000 }.ToTokenBucket().ReplenishmentPeriod.ShouldBe(TimeSpan.FromTicks(6_000));
    }

    [Fact]
    public async Task Past_its_reads_of_the_minute_a_tenant_gets_429_RateLimited_with_the_policy_reports_and_another_tenant_does_not()
    {
        var tenant = Guid.CreateVersion7().ToString();
        using var client = factory.CreateClient();

        (await GetAsync(client, tenant + "|" + Guid.CreateVersion7(), ReportsPath)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, tenant + "|" + Guid.CreateVersion7(), ReportsPath)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // The third of the tenant in the same minute, by a third person: the bucket of the tenant is empty, and it gets one back every 30 seconds.
        using var rejected = await GetAsync(client, tenant + "|" + Guid.CreateVersion7(), ReportsPath);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        ((string?)JsonNode.Parse(await rejected.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("RateLimited");
        var seconds = int.Parse(rejected.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture);
        seconds.ShouldBeInRange(1, 30);
        rejected.Headers.GetValues(RateLimitResponse.PolicyHeader).Single().ShouldBe("\"reports\";q=2;w=60");
        rejected.Headers.GetValues(RateLimitResponse.LimitHeader).Single().ShouldBe($"\"reports\";r=0;t={seconds}");

        // Another tenant has its own bucket; the exports of the tenant are another policy.
        (await GetAsync(client, Guid.CreateVersion7() + "|" + Guid.CreateVersion7(), ReportsPath)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, tenant + "|" + Guid.CreateVersion7(), ExportsPath)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void The_host_reads_the_limit_of_the_reports_from_its_configuration_and_a_wrong_one_stops_it()
    {
        factory.Services.GetRequiredService<IOptions<ReportsLimits>>().Value.RequestsPerMinute.ShouldBe(2);

        using var wrong = new WrongReportsLimitsApiFactory();
        Should.Throw<OptionsValidationException>(() => wrong.CreateClient()).Message.ShouldContain("RateLimiting:Reports");
    }

    [Fact]
    public void The_limit_of_the_reads_by_default_is_that_of_07_a_bucket_of_600_that_gets_one_back_every_100_ms_without_a_queue()
    {
        var limits = new ReadLimits();
        limits.RequestsPerMinute.ShouldBe(600);
        limits.IsValid.ShouldBeTrue();

        var bucket = limits.ToTokenBucket();
        bucket.TokenLimit.ShouldBe(600);
        bucket.TokensPerPeriod.ShouldBe(1);
        bucket.ReplenishmentPeriod.ShouldBe(TimeSpan.FromMilliseconds(100));
        bucket.QueueLimit.ShouldBe(0);
        bucket.AutoReplenishment.ShouldBeTrue();

        new ReadLimits { RequestsPerMinute = 0 }.IsValid.ShouldBeFalse();
        new ReadLimits { RequestsPerMinute = 100_001 }.IsValid.ShouldBeFalse();
    }

    [Fact]
    public async Task Past_their_reads_of_the_minute_a_person_gets_429_RateLimited_with_the_policy_read_and_another_person_of_the_tenant_does_not()
    {
        var tenant = Guid.CreateVersion7().ToString();
        var person = tenant + "|" + Guid.CreateVersion7();
        using var client = factory.CreateClient();

        (await GetAsync(client, person, ReadPath)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, person, ReadPath)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // The third of the person in the same minute: their bucket is empty, and it gets one back every 30 seconds.
        using var rejected = await GetAsync(client, person, ReadPath);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        ((string?)JsonNode.Parse(await rejected.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("RateLimited");
        var seconds = int.Parse(rejected.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture);
        seconds.ShouldBeInRange(1, 30);
        rejected.Headers.GetValues(RateLimitResponse.PolicyHeader).Single().ShouldBe("\"read\";q=2;w=60");
        rejected.Headers.GetValues(RateLimitResponse.LimitHeader).Single().ShouldBe($"\"read\";r=0;t={seconds}");

        // Another person of the same tenant has their own bucket; the reports of the tenant are another policy.
        (await GetAsync(client, tenant + "|" + Guid.CreateVersion7(), ReadPath)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client, person, ReportsPath)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void The_host_reads_the_limit_of_the_reads_from_its_configuration_and_a_wrong_one_stops_it()
    {
        factory.Services.GetRequiredService<IOptions<ReadLimits>>().Value.RequestsPerMinute.ShouldBe(2);

        using var wrong = new WrongReadLimitsApiFactory();
        Should.Throw<OptionsValidationException>(() => wrong.CreateClient()).Message.ShouldContain("RateLimiting:Read");
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string? person, string path = Path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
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

    private sealed class WrongExportsLimitsApiFactory : RateLimitedApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(ExportsLimits.Section + ":RequestsPerHour", "0");
        }
    }

    private sealed class WrongReportsLimitsApiFactory : RateLimitedApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(ReportsLimits.Section + ":RequestsPerMinute", "0");
        }
    }

    private sealed class WrongReadLimitsApiFactory : RateLimitedApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(ReadLimits.Section + ":RequestsPerMinute", "0");
        }
    }
}
