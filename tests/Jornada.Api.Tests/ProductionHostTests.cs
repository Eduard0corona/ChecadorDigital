using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>The real host outside Development: it needs its pseudonymization key (fail closed) and its errors keep the same contract.</summary>
public sealed class ProductionHostTests(ProductionApiFactory factory) : IClassFixture<ProductionApiFactory>
{
    [Fact]
    public async Task A_malformed_body_is_still_a_400_ValidationFailed_problem_when_minimal_APIs_answer_it_by_themselves()
    {
        using var client = factory.CreateClient();
        using var content = new StringContent($"{{\"name\": \"{TestEndpoints.SecretInput}\"", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PostAsync($"{TestEndpoints.Prefix}/echo", content, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var problem = JsonNode.Parse(body)!.AsObject();

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        problem["code"]!.GetValue<string>().ShouldBe("ValidationFailed");
        problem["traceId"]!.GetValue<string>().ShouldBe(response.Headers.GetValues("X-Request-Id").Single());
        body.ShouldNotContain(TestEndpoints.SecretInput);
    }

    [Fact]
    public async Task The_probes_answer_200_in_Production_with_a_configured_key()
    {
        using var client = factory.CreateClient();

        using var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        using var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        health.StatusCode.ShouldBe(HttpStatusCode.OK);
        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_OpenAPI_document_is_not_served_in_Production()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public void Without_a_pseudonymization_key_the_Production_host_refuses_to_start()
    {
        using var withoutKey = new ProductionWithoutKeyApiFactory();

        // CreateClient builds and starts the host; the validation of Telemetry:Pseudonymization:Key fails it (SEC-047, PRV-002).
        Should.Throw<Exception>(() => withoutKey.CreateClient()).ToString().ShouldContain("Telemetry:Pseudonymization:Key");
    }

    [Fact]
    public void Without_a_pepper_of_the_activation_codes_the_Production_host_refuses_to_start()
    {
        using var withoutPepper = new ProductionWithoutActivationPepperApiFactory();

        // Without Activation:CodePepper no code could be issued nor redeemed: the host fails closed at its start (BLK-F1-009), and the message names the
        // setting, never a value.
        var failure = Should.Throw<Exception>(() => withoutPepper.CreateClient()).ToString();
        failure.ShouldContain("Activation:CodePepper");
        failure.ShouldNotContain("Telemetry:Pseudonymization:Key");
    }

    [Fact]
    public void SEC_054_without_a_key_of_the_download_links_the_Production_host_refuses_to_start()
    {
        using var withoutKey = new ProductionWithoutDownloadLinkKeyApiFactory();

        // Without Exports:DownloadLinkKey no export could be downloaded: the host fails closed at its start (BLK-F1-029 part 29i-1), and the message names
        // the setting, never a value.
        var failure = Should.Throw<Exception>(() => withoutKey.CreateClient()).ToString();
        failure.ShouldContain("Exports:DownloadLinkKey");
        failure.ShouldNotContain("Activation:CodePepper");
    }

    [Fact]
    public void SEC_054_without_the_container_of_the_exports_the_Production_host_refuses_to_start()
    {
        using var withoutContainer = new ProductionWithoutExportsContainerApiFactory();

        // Without Exports:ContainerUri no file of an export could be downloaded: the host fails closed at its start (BLK-F1-029 part 29i-2) instead of
        // answering 500 to the first download.
        var failure = Should.Throw<Exception>(() => withoutContainer.CreateClient()).ToString();
        failure.ShouldContain("Exports:ContainerUri");
        failure.ShouldNotContain("Exports:DownloadLinkKey");
    }
}
