using System.Net;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>Test endpoints exist only in the test host: the real host exposes the probes and nothing that belongs to the tests.</summary>
public sealed class NoTestEndpointsInRealHostTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void The_real_host_maps_the_probes_and_no_test_endpoint()
    {
        var patterns = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(static e => e.RoutePattern.RawText ?? string.Empty)
            .ToArray();

        patterns.ShouldContain("/health");
        patterns.ShouldContain("/alive");
        patterns.ShouldAllBe(static p => !p.StartsWith(TestEndpoints.Prefix, StringComparison.OrdinalIgnoreCase), "a test endpoint leaked into the real host");
    }

    [Theory]
    [InlineData("/__test/ok")]
    [InlineData("/__test/throw")]
    [InlineData("/__test/error/NotFound")]
    public async Task The_real_host_answers_404_to_every_test_route(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_test_host_does_serve_the_test_endpoints_so_the_checks_above_can_fail()
    {
        using var testHost = new TestEndpointsApiFactory();
        using var client = testHost.CreateClient();

        using var response = await client.GetAsync($"{TestEndpoints.Prefix}/ok", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
