using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The host of the API reads who called only through its hops (ADR-IMP-001, SEC-020, BLK-F1-007 part 7a): behind the front end of App Service and
/// Application Gateway the client is the entry the gateway appended, the scheme is HTTPS and the host is the public name; an entry a client wrote is
/// discarded; and without a proxy in front (development) no forwarded header is believed. The middleware runs first: HSTS already sees HTTPS.
/// </summary>
public sealed class ForwardedRequestTests(BehindGatewayApiFactory gateway, TestEndpointsApiFactory direct)
    : IClassFixture<BehindGatewayApiFactory>, IClassFixture<TestEndpointsApiFactory>
{
    // The address the test host gives the connection: plain HTTP, as App Service hands requests to the container.
    private static readonly Uri Container = new("http://app-jornada-api-staging.azurewebsites.net");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SEC_020_behind_the_gateway_the_client_is_the_entry_the_gateway_appended_and_an_entry_the_client_wrote_is_discarded()
    {
        using var client = gateway.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = Container, AllowAutoRedirect = false });
        using var request = Caller();

        // The client wrote 201.150.10.45 (an address of the office), the gateway appended the real one, and the front end the address of the gateway.
        request.Headers.Add("X-Forwarded-For", "201.150.10.45, 198.51.100.7:51234, 10.40.0.5:3456");
        request.Headers.Add("X-Original-Host", "app.jornada.test");
        request.Headers.Add("X-Forwarded-Proto", "http");
        request.Headers.Add("X-Real-IP", "201.150.10.45");
        using var response = await client.SendAsync(request, Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var caller = (await response.Content.ReadFromJsonAsync<TestEndpoints.Caller>(Token))!;
        caller.Address.ShouldBe("198.51.100.7");
        caller.Scheme.ShouldBe("https", "the platform only lets HTTPS reach the app; X-Forwarded-Proto is not believed");
        caller.Host.ShouldBe("app.jornada.test");
        caller.ProxyHeaders.ShouldBeEmpty("nothing later can believe a header of a proxy");
        response.Headers.GetValues("Strict-Transport-Security").ShouldBe(["max-age=31536000; includeSubDomains; preload"], "HSTS runs after the middleware");
    }

    [Fact]
    public async Task SEC_020_a_request_that_did_not_come_through_the_gateway_is_its_last_entry_and_no_other_header_is_believed()
    {
        using var client = gateway.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = Container, AllowAutoRedirect = false });
        using var request = Caller();

        // Another resource of the VNet (or a client that reached the front end) wrote an entry of snet-agw first; the front end appended the real one last.
        request.Headers.Add("X-Forwarded-For", "10.40.0.5, 203.0.113.20:40000");
        request.Headers.Add("X-Original-Host", "app.jornada.test");
        using var response = await client.SendAsync(request, Token);

        var caller = (await response.Content.ReadFromJsonAsync<TestEndpoints.Caller>(Token))!;
        caller.Address.ShouldBe("203.0.113.20");
        caller.Host.ShouldBe("app-jornada-api-staging.azurewebsites.net", "the public name is only believed from the gateway");
        caller.ProxyHeaders.ShouldBeEmpty();
    }

    [Fact]
    public async Task SEC_020_behind_the_front_end_a_request_without_its_entry_has_no_client_rather_than_the_internal_address_of_the_platform()
    {
        using var client = gateway.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = Container, AllowAutoRedirect = false });
        using var request = Caller();
        request.Headers.Add("X-Forwarded-For", "198.51.100.7, unknown");
        using var response = await client.SendAsync(request, Token);

        (await response.Content.ReadFromJsonAsync<TestEndpoints.Caller>(Token))!.Address.ShouldBeNull();
    }

    [Fact]
    public async Task SEC_020_without_a_proxy_in_front_no_forwarded_header_is_believed()
    {
        using var client = direct.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var request = Caller();
        request.Headers.Add("X-Forwarded-For", "201.150.10.45");
        request.Headers.Add("X-Original-Host", "app.jornada.test");
        using var response = await client.SendAsync(request, Token);

        var caller = (await response.Content.ReadFromJsonAsync<TestEndpoints.Caller>(Token))!;
        caller.Address.ShouldNotBe("201.150.10.45");
        caller.Host.ShouldBe("localhost");
        caller.ProxyHeaders.ShouldBeEmpty();
    }

    private static HttpRequestMessage Caller() => new(HttpMethod.Get, new Uri($"{TestEndpoints.Prefix}/caller", UriKind.Relative));
}
