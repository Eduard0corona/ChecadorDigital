using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// How a host reads who called (ADR-IMP-001 point 2, SEC-020, 05 §7.6): from the right of <c>X-Forwarded-For</c>, through the front end of App Service
/// and Application Gateway, never from an entry a client could write.
/// </summary>
public sealed class ForwardedRequestTests
{
    private static readonly ClientAddressPolicy Gateway = new(RequestFrontEnd.AppService, [IPNetwork.Parse("10.40.0.0/24")]);

    private static readonly ClientAddressPolicy FrontEndOnly = new(RequestFrontEnd.AppService, []);

    [Theory]
    [InlineData("198.51.100.7:51234, 10.40.0.5:3456", "198.51.100.7", "the gateway appended the client, the front end the gateway")]
    [InlineData("201.150.10.45, 198.51.100.7, 10.40.0.5", "198.51.100.7", "the client wrote an address of the office: discarded")]
    [InlineData("10.40.0.9, 201.150.10.45, 198.51.100.7, 10.40.0.5", "198.51.100.7", "only the last hop of the gateway counts")]
    [InlineData("[2001:db8::7]:443, 10.40.0.5", "2001:db8::7", "IPv6 with its port")]
    [InlineData("2001:db8::7, 10.40.0.5", "2001:db8::7", "IPv6 without a port")]
    [InlineData("::ffff:198.51.100.7, ::ffff:10.40.0.5", "198.51.100.7", "IPv4 mapped in IPv6 is the IPv4 address, for the gateway too")]
    public void SEC_020_through_the_gateway_the_client_is_the_entry_before_its_hop(string forwardedFor, string client, string why)
    {
        var forwarded = ForwardedRequest.Resolve(Gateway, IPAddress.Parse("169.254.129.3"), forwardedFor, "app.jornada.test");

        forwarded.ThroughGateway.ShouldBeTrue(why);
        forwarded.ClientAddress.ShouldBe(IPAddress.Parse(client), why);
        forwarded.PublicHost.ShouldBe(new HostString("app.jornada.test"), why);
    }

    [Fact]
    public void SEC_020_several_values_of_the_header_are_one_list_read_from_the_right()
    {
        var forwarded = ForwardedRequest.Resolve(Gateway, null, new StringValues(["201.150.10.45", "198.51.100.7, 10.40.0.5"]), StringValues.Empty);

        forwarded.ClientAddress.ShouldBe(IPAddress.Parse("198.51.100.7"));
        forwarded.PublicHost.ShouldBeNull("no X-Original-Host keeps the host of the request");
    }

    [Theory]
    [InlineData("10.40.0.5, 203.0.113.20:40000", "203.0.113.20", "a client cannot pass for the gateway: the front end appends its address last")]
    [InlineData("203.0.113.20", "203.0.113.20", "another resource of the VNet")]
    public void SEC_020_a_request_that_did_not_come_through_the_gateway_is_its_last_entry(string forwardedFor, string client, string why)
    {
        var forwarded = ForwardedRequest.Resolve(Gateway, IPAddress.Parse("169.254.129.3"), forwardedFor, "app.jornada.test");

        forwarded.ThroughGateway.ShouldBeFalse(why);
        forwarded.ClientAddress.ShouldBe(IPAddress.Parse(client), why);
        forwarded.PublicHost.ShouldBeNull("the public name is only believed from the gateway");
    }

    [Fact]
    public void SEC_020_without_a_gateway_the_last_entry_is_the_client()
    {
        var forwarded = ForwardedRequest.Resolve(FrontEndOnly, IPAddress.Parse("169.254.129.3"), "201.150.10.45, 198.51.100.7:51234", "app.jornada.test");

        forwarded.ClientAddress.ShouldBe(IPAddress.Parse("198.51.100.7"));
        forwarded.ThroughGateway.ShouldBeFalse();
        forwarded.PublicHost.ShouldBeNull();
    }

    [Theory]
    [InlineData(null, "no header: the internal address of the platform never stands for the client")]
    [InlineData("", "an empty header")]
    [InlineData("198.51.100.7, unknown", "a last entry that is not an address")]
    [InlineData("10.40.0.5", "a hop of the gateway without the entry before it")]
    [InlineData("unknown, 10.40.0.5", "a hop of the gateway after an entry that is not an address")]
    public void SEC_020_when_the_hops_do_not_say_who_called_the_client_is_unknown(string? forwardedFor, string why)
    {
        ForwardedRequest.Resolve(Gateway, IPAddress.Parse("169.254.129.3"), forwardedFor, StringValues.Empty).ClientAddress.ShouldBeNull(why);
    }

    [Theory]
    [InlineData("evil.test/path", "not a host")]
    [InlineData("198.51.100.7", "an address, not a name")]
    [InlineData("", "empty")]
    public void A_public_name_that_is_not_a_name_keeps_the_host_of_the_request(string originalHost, string why)
    {
        ForwardedRequest.Resolve(Gateway, null, "198.51.100.7, 10.40.0.5", originalHost).PublicHost.ShouldBeNull(why);
        ForwardedRequest.Resolve(Gateway, null, "198.51.100.7, 10.40.0.5", new StringValues(["app.jornada.test", "evil.test"])).PublicHost
            .ShouldBeNull("two values");
    }

    [Fact]
    public void SEC_020_with_nothing_in_front_the_connection_is_the_client_and_no_header_is_believed()
    {
        var forwarded = ForwardedRequest.Resolve(ClientAddressPolicy.Direct, IPAddress.Parse("::ffff:127.0.0.1"), "201.150.10.45, 10.40.0.5", "app.jornada.test");

        forwarded.ClientAddress.ShouldBe(IPAddress.Loopback);
        forwarded.PublicHost.ShouldBeNull();
        forwarded.ThroughGateway.ShouldBeFalse();
    }

    [Fact]
    public async Task SEC_020_the_middleware_puts_the_client_the_scheme_and_the_public_name_on_the_request_and_removes_the_headers_of_the_proxies()
    {
        var context = Request("201.150.10.45, 198.51.100.7, 10.40.0.5");
        HttpContext? seen = null;
        var middleware = new ForwardedRequestMiddleware(next => { seen = next; return Task.CompletedTask; }, Gateway);

        await middleware.InvokeAsync(context);

        seen.ShouldBeSameAs(context);
        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("198.51.100.7"));
        context.Request.Scheme.ShouldBe("https");
        context.Request.Host.ShouldBe(new HostString("app.jornada.test"));
        ForwardedRequest.ProxyHeaders.Where(context.Request.Headers.ContainsKey).ShouldBeEmpty();
        context.Request.Headers.UserAgent.ToString().ShouldBe("Mozilla/5.0", "only the headers of the proxies go");
    }

    [Theory]
    [InlineData(null, "no header")]
    [InlineData("10.40.0.5", "a hop of the gateway without the entry before it")]
    public async Task SEC_020_behind_the_front_end_the_middleware_never_leaves_the_internal_address_of_the_platform_as_the_client(string? forwardedFor, string why)
    {
        // The connection of App Service: its internal address, never the client (the test host of a whole app gives none, so this is where it is seen).
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("169.254.129.3");
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("app-jornada-api-staging.azurewebsites.net");
        if (forwardedFor is not null)
        {
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }

        var middleware = new ForwardedRequestMiddleware(static _ => Task.CompletedTask, Gateway);

        await middleware.InvokeAsync(context);

        context.Connection.RemoteIpAddress.ShouldBeNull(why);
        context.Request.Scheme.ShouldBe("https", why);
        context.Request.Host.ShouldBe(new HostString("app-jornada-api-staging.azurewebsites.net"), why);
    }

    [Fact]
    public async Task SEC_020_with_nothing_in_front_the_middleware_keeps_the_connection_and_still_removes_the_headers_of_the_proxies()
    {
        var context = Request("201.150.10.45");
        var middleware = new ForwardedRequestMiddleware(static _ => Task.CompletedTask, ClientAddressPolicy.Direct);

        await middleware.InvokeAsync(context);

        context.Connection.RemoteIpAddress.ShouldBe(IPAddress.Parse("203.0.113.50"));
        context.Request.Scheme.ShouldBe("http");
        context.Request.Host.ShouldBe(new HostString("localhost:8080"));
        ForwardedRequest.ProxyHeaders.Where(context.Request.Headers.ContainsKey).ShouldBeEmpty();
    }

    [Fact]
    public void The_policy_is_read_from_its_section_and_defaults_to_nothing_in_front()
    {
        var direct = ClientAddressPolicy.From(Configuration([]));
        direct.FrontEnd.ShouldBe(RequestFrontEnd.None);
        direct.GatewayNetworks.ShouldBeEmpty();

        var policy = ClientAddressPolicy.From(Configuration(new()
        {
            ["ClientAddress:FrontEnd"] = "AppService",
            ["ClientAddress:GatewayNetworks:0"] = "10.40.0.0/24",
            ["ClientAddress:GatewayNetworks:1"] = "2001:db8:40::/64",
        }));

        policy.FrontEnd.ShouldBe(RequestFrontEnd.AppService);
        policy.GatewayNetworks.ShouldBe([IPNetwork.Parse("10.40.0.0/24"), IPNetwork.Parse("2001:db8:40::/64")]);
    }

    [Theory]
    [InlineData("ClientAddress:FrontEnd", "Gateway", "an unknown front end")]
    [InlineData("ClientAddress:FrontEnd", "1", "a number is not a name")]
    [InlineData("ClientAddress:GatewayNetworks:0", "10.40.0.5/24", "an address with bits after its prefix")]
    [InlineData("ClientAddress:GatewayNetworks:0", "snet-agw", "not a network")]
    [InlineData("ClientAddress:GatewayNetworks:0", "10.40.0.5", "an address without its prefix")]
    [InlineData("ClientAddress:GatewayNetworks:0", "/24", "a prefix without its address")]
    public void A_policy_that_is_not_one_fails_the_start_of_the_host(string key, string value, string why)
    {
        Dictionary<string, string?> settings = new() { ["ClientAddress:FrontEnd"] = "AppService", [key] = value };

        Should.Throw<InvalidOperationException>(() => ClientAddressPolicy.From(Configuration(settings)), why);
    }

    [Fact]
    public void A_gateway_without_the_front_end_of_App_Service_fails_the_start_of_the_host()
    {
        Should.Throw<InvalidOperationException>(() => ClientAddressPolicy.From(Configuration(new() { ["ClientAddress:GatewayNetworks:0"] = "10.40.0.0/24" })));
    }

    private static DefaultHttpContext Request(string forwardedFor)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.50");
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("localhost:8080");
        foreach (var name in ForwardedRequest.ProxyHeaders)
        {
            context.Request.Headers[name] = "201.150.10.45";
        }

        context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        context.Request.Headers["X-Original-Host"] = "app.jornada.test";
        context.Request.Headers.UserAgent = "Mozilla/5.0";
        return context;
    }

    private static IConfiguration Configuration(Dictionary<string, string?> settings) => new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
}
