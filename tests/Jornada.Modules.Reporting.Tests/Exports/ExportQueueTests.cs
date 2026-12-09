using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Http;
using Shouldly;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The limit of the exports in progress of a tenant (07 §1.7, policy <c>exports</c>: "≤ 3 en curso"; BLK-F1-029 part 29e-3) without the database: its
/// defaults, its bounds and the <c>Retry-After</c> of its 429. The count, and simultaneous requests taking turns under the lock of the tenant, are tested
/// over SQL Server (<c>StructureEndpointsTests.Past_its_exports_in_progress_…</c> and <c>StructureEndpointsTests.Simultaneous_requests_…</c>).
/// </summary>
public sealed class ExportQueueTests
{
    [Fact]
    public void By_default_three_exports_in_progress_and_a_minute_to_retry()
    {
        var limits = new ExportQueueLimits();
        (limits.InProgress, limits.RetryAfterSeconds).ShouldBe((3, 60));
        limits.IsValid.ShouldBeTrue();
        ExportQueueLimits.Section.ShouldBe("RateLimiting:Exports");

        new ExportQueueLimits { InProgress = 0 }.IsValid.ShouldBeFalse();
        new ExportQueueLimits { InProgress = 10_001 }.IsValid.ShouldBeFalse();
        new ExportQueueLimits { RetryAfterSeconds = 0 }.IsValid.ShouldBeFalse();
        new ExportQueueLimits { RetryAfterSeconds = 3_601 }.IsValid.ShouldBeFalse();
        new ExportQueueLimits { InProgress = 10_000, RetryAfterSeconds = 3_600 }.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void The_lock_is_of_the_tenant()
    {
        var tenant = TenantId.From(Guid.Parse("0193c1e2-1111-7222-8333-944455566677"));
        ExportQueue.Resource(tenant).ShouldBe("rep.ExportJob/0193c1e2111172228333944455566677/in-progress");
        ExportQueue.Resource(TenantId.From(Guid.CreateVersion7())).ShouldNotBe(ExportQueue.Resource(tenant));
    }

    [Fact]
    public void Only_a_tenant_without_room_hears_when_to_retry()
    {
        var limits = new ExportQueueLimits { RetryAfterSeconds = 90 };

        var full = new DefaultHttpContext();
        ExportQueue.Answer(Result.Failure<int>(Error.RateLimited(ErrorCodes.RateLimited, "Sin lugar.")), full, limits, static _ => Results.Ok());
        full.Response.Headers.RetryAfter.ToString().ShouldBe("90");

        // Any other refusal, and a success, say nothing about retrying.
        var refused = new DefaultHttpContext();
        ExportQueue.Answer(Result.Failure<int>(Error.NotFound(ErrorCodes.NotFound, "No existe.")), refused, limits, static _ => Results.Ok());
        refused.Response.Headers.ContainsKey("Retry-After").ShouldBeFalse();
        var accepted = new DefaultHttpContext();
        ExportQueue.Answer(Result.Success(1), accepted, limits, static _ => Results.Ok()).ShouldBeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok>();
        accepted.Response.Headers.ContainsKey("Retry-After").ShouldBeFalse();
    }
}
