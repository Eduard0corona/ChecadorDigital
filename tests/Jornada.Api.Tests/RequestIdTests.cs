using System.Text.RegularExpressions;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>05 §14.5 and §16: <c>X-Request-Id</c> is returned on every response and is the W3C trace id of the request.</summary>
public sealed partial class RequestIdTests(TestEndpointsApiFactory factory) : IClassFixture<TestEndpointsApiFactory>
{
    private const string TraceId = "4bf92f3577b34da6a3ce929d0e0e4736";

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex ThirtyTwoHex();

    [Theory]
    [InlineData("/health")]
    [InlineData("/__test/ok")]
    [InlineData("/__test/error/NotFound")]
    [InlineData("/__test/throw")]
    [InlineData("/no-such-route")]
    public async Task Every_response_carries_a_request_id_that_is_a_32_hex_trace_id(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        var ids = response.Headers.GetValues("X-Request-Id").ToArray();
        ids.Length.ShouldBe(1);
        ThirtyTwoHex().IsMatch(ids[0]).ShouldBeTrue($"'{ids[0]}' is not a 32-hex trace id");
    }

    [Fact]
    public async Task The_request_id_is_the_trace_id_of_the_incoming_W3C_traceparent()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/__test/ok");
        request.Headers.Add("traceparent", $"00-{TraceId}-00f067aa0ba902b7-01");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.Headers.GetValues("X-Request-Id").ShouldBe([TraceId]);
    }

    [Fact]
    public async Task A_client_supplied_request_id_is_ignored()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/__test/ok");
        request.Headers.Add("X-Request-Id", "attacker-chosen-value");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var id = response.Headers.GetValues("X-Request-Id").Single();
        id.ShouldNotBe("attacker-chosen-value");
        ThirtyTwoHex().IsMatch(id).ShouldBeTrue();
    }

    [Fact]
    public async Task Two_requests_get_different_request_ids()
    {
        using var client = factory.CreateClient();

        using var first = await client.GetAsync("/__test/ok", TestContext.Current.CancellationToken);
        using var second = await client.GetAsync("/__test/ok", TestContext.Current.CancellationToken);

        first.Headers.GetValues("X-Request-Id").Single().ShouldNotBe(second.Headers.GetValues("X-Request-Id").Single());
    }
}
