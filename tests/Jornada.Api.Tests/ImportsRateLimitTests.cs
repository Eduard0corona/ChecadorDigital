using System.Security.Claims;
using System.Threading.RateLimiting;
using Jornada.Api.RateLimiting;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The limit of each instance of the policy <c>imports</c> (07 §1.7, D57; BLK-F1-009 part 9f-2a): at most 4 uploads streaming at once in the whole
/// instance, whoever uploads, without a queue; past it, a 429 with <c>Retry-After</c>. The limits of each tenant are counted in SQL (Organization).
/// </summary>
public sealed class ImportsRateLimitTests
{
    [Fact]
    public void RF_ADM_007_the_limit_by_default_is_the_one_of_07_four_at_once_without_a_queue()
    {
        var limits = new ImportsLimits();
        (limits.UploadsPerInstance, limits.RetryAfterSeconds).ShouldBe((4, 30));
        limits.IsValid.ShouldBeTrue();
        var concurrency = limits.ToConcurrency();
        concurrency.PermitLimit.ShouldBe(4);
        concurrency.QueueLimit.ShouldBe(0);

        new ImportsLimits { UploadsPerInstance = 0 }.IsValid.ShouldBeFalse();
        new ImportsLimits { UploadsPerInstance = 1_001 }.IsValid.ShouldBeFalse();
        new ImportsLimits { RetryAfterSeconds = 0 }.IsValid.ShouldBeFalse();
    }

    [Fact]
    public async Task RF_ADM_007_the_fifth_upload_at_once_in_the_instance_is_refused_whoever_uploads_and_a_finished_one_frees_its_place()
    {
        var policy = new ImportsPolicy(Options.Create(new ImportsLimits()));
        var first = policy.GetPartition(Context(Guid.CreateVersion7().ToString()));
        var second = policy.GetPartition(Context(Guid.CreateVersion7().ToString()));
        first.PartitionKey.ShouldBe(second.PartitionKey, "one partition for the instance, whatever the tenant");

        using var limiter = first.Factory(first.PartitionKey);
        var leases = new List<RateLimitLease>();
        for (var i = 0; i < 4; i++)
        {
            leases.Add(await limiter.AcquireAsync(1, TestContext.Current.CancellationToken));
            leases[^1].IsAcquired.ShouldBeTrue(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        using (var fifth = await limiter.AcquireAsync(1, TestContext.Current.CancellationToken))
        {
            fifth.IsAcquired.ShouldBeFalse("no queue: the fifth is answered at once");
        }

        leases[0].Dispose();
        using (var again = await limiter.AcquireAsync(1, TestContext.Current.CancellationToken))
        {
            again.IsAcquired.ShouldBeTrue("a finished upload frees its place");
        }

        leases.ForEach(static lease => lease.Dispose());
    }

    [Fact]
    public async Task RF_ADM_007_its_429_says_when_to_retry_and_a_request_without_a_tenant_is_not_counted()
    {
        var policy = new ImportsPolicy(Options.Create(new ImportsLimits()));
        var context = new DefaultHttpContext();
        await policy.OnRejected!(new OnRejectedContext { HttpContext = context, Lease = new RefusedLease() }, TestContext.Current.CancellationToken);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("30");
        context.Response.Headers[RateLimitResponse.PolicyHeader].ToString().ShouldBe("\"imports\";q=4");
        context.Response.Headers[RateLimitResponse.LimitHeader].ToString().ShouldBe("\"imports\";r=0;t=30");

        var anonymous = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        var none = policy.GetPartition(anonymous);
        using var limiter = none.Factory(none.PartitionKey);
        for (var i = 0; i < 10; i++)
        {
            (await limiter.AcquireAsync(1, TestContext.Current.CancellationToken)).IsAcquired.ShouldBeTrue("the authorization answers it before");
        }
    }

    private static DefaultHttpContext Context(string tenant) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JornadaOidc.SubjectClaim, Guid.CreateVersion7().ToString()), new Claim(JornadaOidc.TenantIdClaim, tenant)], "Test")),
    };

    private sealed class RefusedLease : RateLimitLease
    {
        public override bool IsAcquired => false;

        public override IEnumerable<string> MetadataNames => [];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = null;
            return false;
        }
    }
}
