extern alias Api;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The quota of the online punches (BLK-F1-006 part 6g-2; 07 §1.7, <c>punch-online</c>) on <c>POST /api/v1/punches</c>: past the burst, a 429
/// <c>RateLimited</c> with <c>Retry-After</c> that records nothing, while every other worker keeps punching.
/// </summary>
public sealed class PunchRateLimitTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Past_the_burst_a_punch_gets_429_RateLimited_records_nothing_and_another_worker_still_punches()
    {
        // One punch a minute with a burst of two: the third in a row waits up to a minute.
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(
            identity,
            services => services.Configure<Api::Jornada.Api.RateLimiting.PunchOnlineLimits>(static limits => (limits.PermitsPerMinute, limits.Burst) = (1, 2)));
        var (employee, worker) = await WorkerAsync(identity, api);
        var (_, other) = await WorkerAsync(identity, api);
        var now = SystemClock.Instance.GetCurrentInstant();

        (await PostAsync(worker, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(now)))).Status.ShouldBe(HttpStatusCode.Created);
        (await PostAsync(worker, Envelope(Guid.CreateVersion7(), "BreakStart", WallClock(now)))).Status.ShouldBe(HttpStatusCode.Created);

        using var rejected = await worker.PostAsJsonAsync("/api/v1/punches", Envelope(Guid.CreateVersion7(), "BreakEnd", WallClock(now)), Token);
        var text = await rejected.Content.ReadAsStringAsync(Token);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, text);
        rejected.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        ((string?)JsonNode.Parse(text)!["code"]).ShouldBe("RateLimited");
        var seconds = int.Parse(rejected.Headers.GetValues("Retry-After").Single(), CultureInfo.InvariantCulture);
        seconds.ShouldBeInRange(1, 60);
        rejected.Headers.GetValues("RateLimit-Policy").Single().ShouldBe("\"punch-online\";q=1;w=60");
        rejected.Headers.GetValues("RateLimit").Single().ShouldBe($"\"punch-online\";r=0;t={seconds}");

        // Nothing of the third: two punches, and two entries in the chain of the worker (no attempt either).
        (await RowAsync(identity.Database, "SELECT COUNT(*) AS Punches FROM [time].Punch WHERE EmployeeId = @id;", employee))["Punches"].ShouldBe(2);
        (await RowAsync(identity.Database, "SELECT COUNT(*) AS Entries FROM integ.LedgerEntry WHERE EmployeeId = @id;", employee))["Entries"].ShouldBe(2);

        // Another worker of the tenant has a bucket of their own.
        (await PostAsync(other, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(now)))).Status.ShouldBe(HttpStatusCode.Created);
    }
}
