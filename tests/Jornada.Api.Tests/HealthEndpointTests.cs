using System.Net;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>Probes of 05 §16: /health runs every check, /alive only the ones tagged "live"; both answer with the bare status text.</summary>
public sealed class HealthEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("/health")]
    [InlineData("/alive")]
    public async Task Probe_answers_200_with_only_the_status_text(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.ShouldBe("Healthy");
    }
}
