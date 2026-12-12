using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// PRV-002, review finding V-PRIV 5 (M21, round 2): <c>AddHttpClientInstrumentation(options => options.RecordException = false)</c>. No test made an
/// outgoing call fail, so changing it to <c>true</c> went unnoticed. Making one fail showed something the review did not expect: the RUNTIME itself
/// (the <c>System.Net.Http</c> activity source of .NET 9 and later, which the instrumentation listens to) adds an <c>exception</c> event (type, message
/// and stack) to the client span of a failed call whatever that option says, and no processor can remove an event. What these tests pin:
/// the failure of a real call carries nothing of the request (path, query, headers, ids) because the runtime puts the network failure in it and
/// nothing else, our instrumentation adds no second event (the option), and, as a declared residue, whatever a component BELOW the diagnostics handler
/// puts in the message of its exception does travel.
/// </summary>
public sealed class OutgoingFailureTelemetryTests
{
    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_TheClientSpanOfAFailedCallCarriesNothingOfTheRequestAndOnlyTheRuntimeOwnExceptionEvent()
    {
        var marker = Marker.New();
        // The port stays bound, without listening, for the whole call: a connection to it is refused, and no other process (a test host, a container) can
        // take it in the meantime, as it could take a port that was free a moment before.
        using var closed = ClosedLoopbackPort();
        var closedPort = ((IPEndPoint)closed.LocalEndPoint!).Port;
        var options = new ProbeOptions { AzureMonitor = true, Configure = FastFailingClient };

        var result = await SinkProbe.RunAsync(options, async app =>
        {
            using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("failing");
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri($"http://127.0.0.1:{closedPort}/employees/{marker.WorkerId}/punches?email={Uri.EscapeDataString(Marker.Email)}&curp={Marker.Curp}"));
            request.Headers.TryAddWithoutValidation("X-Worker-Email", Marker.Email);
            await Should.ThrowAsync<HttpRequestException>(() => client.SendAsync(request, TestContext.Current.CancellationToken));
        });

        var failed = result.Spans.Where(activity => activity.Kind == ActivityKind.Client && activity.Status == ActivityStatusCode.Error).ToList();
        failed.ShouldNotBeEmpty("control: the failed call produced an error client span");
        failed.ShouldAllBe(
            activity => activity.Events.Count(item => item.Name == "exception") == 1,
            "exactly one exception event: the one of the runtime. A second one is the instrumentation recording the exception (RecordException = true)");
        result.ShouldNotContainAny(marker.Forbidden, "the failure of a real call carries the network error, not the request");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task PRV_002_ResidueTheMessageOfAFailureBelowTheDiagnosticsHandlerTravelsInTheEventOfTheRuntime()
    {
        // Characterization, on purpose. The connect callback of the primary handler is under the diagnostics handler of the runtime, so its exception is
        // recorded by the runtime in the span event with its message. The stock handler never puts anything but the network failure there; a host that
        // configures a ConnectCallback, a PlaintextStreamFilter or a handler of its own that throws with personal data in the message would send it.
        // The pipeline cannot remove an event. If this test ever fails because the data stopped travelling, update the remarks of TelemetryTagFilterProcessor.
        var marker = Marker.New();
        var message = $"Cannot connect for {Marker.Email} / {marker.WorkerId}";
        var options = new ProbeOptions
        {
            Configure = builder =>
            {
                FastFailingClient(builder);
                builder.Services.AddHttpClient("failing").ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    ConnectCallback = (_, _) => throw new IOException(message),
                });
            },
        };

        var result = await SinkProbe.RunAsync(options, async app =>
        {
            using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("failing");
            await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://failing.test/punches"), TestContext.Current.CancellationToken));
        });

        result.Sinks[SinkNames.ExportedSpans].ShouldContain(Marker.Email, Case.Insensitive, "RESIDUE: the runtime event carries the message");
    }

    private static void FastFailingClient(WebApplicationBuilder builder)
    {
        builder.Services.AddHttpClient("failing");
        builder.Services.ConfigureAll<HttpStandardResilienceOptions>(retry =>
        {
            retry.Retry.Delay = TimeSpan.FromMilliseconds(1);
            retry.Retry.MaxRetryAttempts = 1;
            retry.Retry.UseJitter = false;
        });
    }

    /// <summary>A loopback port nobody listens on (it was free a moment ago): a connection to it is refused.</summary>
    private static Socket ClosedLoopbackPort()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return socket;
    }
}
