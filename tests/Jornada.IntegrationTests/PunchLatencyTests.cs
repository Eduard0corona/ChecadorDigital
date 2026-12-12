using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Jornada.IntegrationTests.Support;
using Jornada.ServiceDefaults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The micro-benchmark of the online punch that 10 BLK-F1-006 asks for ("p95 ≤ 500 ms en micro-benchmark con Testcontainers (informativo)", RNF-004; BLK-F1-007
/// part 7c-2): web punches of one worker through the whole path of 05 §7.1 (the entry in the chain, the punch, its view, its state, its outbox and, behind
/// the gateway, its network), against SQL Server in a container. It is informative: it writes the p95 in the output of the test and asserts only that every
/// punch was recorded, because the machine of CI is not the one of production; the budget of RNF-004 is watched in production by its alert (05 §11).
/// </summary>
public sealed class PunchLatencyTests(SqlServerFixture sql)
{
    private const string Punches = "/api/v1/punches";
    private const int WarmUp = 5;
    private const int Measured = 50;

    // Friday 15 January 2027, 08:00 in Mexico City (UTC−6); a punch every 4 minutes keeps the 55 in the same day.
    private static readonly Instant Eight = Instant.FromUtc(2027, 1, 15, 14, 0);

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RNF_004_the_p95_of_an_online_web_punch_is_measured_with_Testcontainers()
    {
        var clock = new FieldEncryptionTests.MutableClock(Eight);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
            services.Replace(ServiceDescriptor.Singleton(new ClientAddressPolicy(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")])));
        });
        var (_, client) = await PunchPipelineTests.WorkerAsync(identity, api);
        using (client)
        {
            List<TimeSpan> elapsed = [];
            for (var index = 0; index < WarmUp + Measured; index++)
            {
                clock.Now = Eight + Duration.FromMinutes(4 * index);
                var type = index % 2 == 0 ? "ClockIn" : "ClockOut";
                using var request = new HttpRequestMessage(HttpMethod.Post, Punches)
                {
                    Content = JsonContent.Create(PunchPipelineTests.Envelope(Guid.CreateVersion7(), type, PunchPipelineTests.WallClock(clock.Now))),
                };
                request.Headers.TryAddWithoutValidation("X-Forwarded-For", "201.150.10.45, 10.40.0.5");
                request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (X11; Linux x86_64) RNF-004");

                var started = Stopwatch.GetTimestamp();
                using var response = await client.SendAsync(request, Token);
                var took = Stopwatch.GetElapsedTime(started);

                var body = await response.Content.ReadAsStringAsync(Token);
                response.StatusCode.ShouldBe(HttpStatusCode.Created, body);
                if (index >= WarmUp)
                {
                    elapsed.Add(took);
                }
            }

            elapsed.Sort();
            var p50 = Percentile(elapsed, 0.50);
            var p95 = Percentile(elapsed, 0.95);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"RNF-004 POST /punches, {Measured} web punches after {WarmUp} of warm-up: p50 {p50.TotalMilliseconds:F0} ms, p95 {p95.TotalMilliseconds:F0} ms, "
                + $"max {elapsed[^1].TotalMilliseconds:F0} ms (budget 500 ms, informative)");
        }
    }

    /// <summary>The nearest-rank percentile of sorted values: the smallest one with at least <paramref name="rank"/> of the values at or below it.</summary>
    private static TimeSpan Percentile(List<TimeSpan> sorted, double rank) => sorted[(int)Math.Ceiling(rank * sorted.Count) - 1];
}
