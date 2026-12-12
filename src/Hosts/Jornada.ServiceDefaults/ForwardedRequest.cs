using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Jornada.ServiceDefaults;

/// <summary>What sits between the caller and the app (ADR-IMP-001, SEC-020).</summary>
public enum RequestFrontEnd
{
    /// <summary>Nothing: Kestrel faces the caller (development, tests). The connection is the caller, and no forwarded header is believed.</summary>
    None,

    /// <summary>
    /// The front end of App Service, the only path to the container. It terminates TLS (the app only answers HTTPS: <c>httpsOnly</c>) and appends to
    /// <c>X-Forwarded-For</c> the address that connected to it; the app sees an internal address of the platform as the connection.
    /// </summary>
    AppService,
}

/// <summary>
/// How a host learns who called it (ADR-IMP-001, SEC-020, 05 §7.6), bound from <c>ClientAddress</c>: what sits in front of it and the subnets of
/// Application Gateway (<c>snet-agw</c>). Without a gateway (the dev environment) the front end of App Service is the only hop.
/// </summary>
/// <param name="FrontEnd">What sits in front of the app.</param>
/// <param name="GatewayNetworks">The subnets of Application Gateway; empty without one. Only with <see cref="RequestFrontEnd.AppService"/>.</param>
public sealed record ClientAddressPolicy(RequestFrontEnd FrontEnd, IReadOnlyList<IPNetwork> GatewayNetworks)
{
    /// <summary>The configuration section: <c>ClientAddress:FrontEnd</c> and <c>ClientAddress:GatewayNetworks:{n}</c> (CIDR).</summary>
    public const string SectionName = "ClientAddress";

    /// <summary>Kestrel faces the caller: the default.</summary>
    public static readonly ClientAddressPolicy Direct = new(RequestFrontEnd.None, []);

    /// <summary>Reads the policy; a value that is not one fails the start of the host, so a typo never trusts a header.</summary>
    /// <param name="configuration">The configuration of the host.</param>
    public static ClientAddressPolicy From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(SectionName);
        var frontEnd = section["FrontEnd"] switch
        {
            null or "" or nameof(RequestFrontEnd.None) => RequestFrontEnd.None,
            nameof(RequestFrontEnd.AppService) => RequestFrontEnd.AppService,
            _ => throw new InvalidOperationException($"{SectionName}:FrontEnd is None or AppService."),
        };

        List<IPNetwork> gateways = [];
        foreach (var child in section.GetSection("GatewayNetworks").GetChildren())
        {
            gateways.Add(Network(child.Value)
                ?? throw new InvalidOperationException($"{SectionName}:GatewayNetworks:{child.Key} is not a network in CIDR notation, with no bits after its prefix."));
        }

        return gateways.Count > 0 && frontEnd != RequestFrontEnd.AppService
            ? throw new InvalidOperationException($"{SectionName}:GatewayNetworks needs {SectionName}:FrontEnd = AppService: the gateway reaches the app through it.")
            : new ClientAddressPolicy(frontEnd, gateways);
    }

    /// <summary>
    /// A network written exactly as one: <c>IPNetwork.TryParse</c> clears the bits after the prefix, so <c>10.40.0.5/24</c> would silently be
    /// <c>10.40.0.0/24</c>; here it is a typo and nothing.
    /// </summary>
    private static IPNetwork? Network(string? value) =>
        value?.IndexOf('/', StringComparison.Ordinal) is > 0 and var slash
            && IPNetwork.TryParse(value, out var network)
            && IPAddress.TryParse(value.AsSpan(0, slash), out var address)
            && address.Equals(network.BaseAddress)
            ? network
            : null;

    /// <summary>Whether <paramref name="address"/> is of a subnet of the gateway.</summary>
    /// <param name="address">An address, already canonical (<see cref="ForwardedRequest.Canonical"/>).</param>
    public bool IsGateway(IPAddress address) => GatewayNetworks.Any(network => network.Contains(address));
}

/// <summary>
/// Who called, by <see cref="ClientAddressPolicy"/> (ADR-IMP-001 point 2): the address of the client, the public name it used, and whether the request
/// came through Application Gateway.
/// </summary>
/// <param name="ClientAddress">The address of the client; null when the hops do not say it.</param>
/// <param name="PublicHost">The public name the client used (<c>X-Original-Host</c> of the gateway); null to keep the host of the request.</param>
/// <param name="ThroughGateway">Whether the hop before the front end of App Service was the gateway.</param>
public readonly record struct ForwardedRequest(IPAddress? ClientAddress, HostString? PublicHost, bool ThroughGateway)
{
    /// <summary>The headers of the proxies. Removed from every request after reading them, so nothing later believes an entry a client wrote.</summary>
    public static readonly IReadOnlyList<string> ProxyHeaders =
    [
        "X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host", "X-Forwarded-Port", "X-Original-Host", "Forwarded", "X-Client-IP", "X-Client-Port",
        "X-Real-IP",
    ];

    /// <summary>
    /// Reads the hops (ADR-IMP-001 point 2), from the right of <c>X-Forwarded-For</c>, the only end a client cannot write:
    /// <list type="bullet">
    /// <item><see cref="RequestFrontEnd.None"/>: the connection is the client, and the headers are not believed;</item>
    /// <item><see cref="RequestFrontEnd.AppService"/>: the last entry is the one the front end appended, the address that connected to it. When it is of a
    /// subnet of the gateway, the entry before it is the client (the gateway appended it), and the public name is <c>X-Original-Host</c>; whatever is before
    /// was written by the client and is discarded. Otherwise (no gateway, or another resource of the VNet) the last entry is the client and no other
    /// header is believed. A last entry that is not an address, or a gateway hop without the entry before it, leaves the client unknown: the internal
    /// address of the connection never stands for it.</item>
    /// </list>
    /// </summary>
    /// <param name="policy">What sits in front of the host.</param>
    /// <param name="connection">The address of the connection.</param>
    /// <param name="forwardedFor">The values of <c>X-Forwarded-For</c>.</param>
    /// <param name="originalHost">The values of <c>X-Original-Host</c>.</param>
    public static ForwardedRequest Resolve(ClientAddressPolicy policy, IPAddress? connection, StringValues forwardedFor, StringValues originalHost)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.FrontEnd == RequestFrontEnd.None)
        {
            return new ForwardedRequest(connection is null ? null : Canonical(connection), null, ThroughGateway: false);
        }

        var entries = Entries(forwardedFor);
        if (entries.Count == 0 || Address(entries[^1]) is not { } last)
        {
            return new ForwardedRequest(null, null, ThroughGateway: false);
        }

        if (!policy.IsGateway(last))
        {
            return new ForwardedRequest(last, null, ThroughGateway: false);
        }

        var client = entries.Count > 1 ? Address(entries[^2]) : null;
        return new ForwardedRequest(client, PublicName(originalHost), ThroughGateway: true);
    }

    /// <summary>One form per address: an IPv4 address mapped in IPv6 is the IPv4 address, so a range and the audit log see the same one.</summary>
    /// <param name="address">An address.</param>
    public static IPAddress Canonical(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    private static List<string> Entries(StringValues values)
    {
        List<string> entries = [];
        foreach (var value in values)
        {
            if (value is null)
            {
                continue;
            }

            entries.AddRange(value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        }

        return entries;
    }

    // An entry with or without its port: 201.150.10.45, 201.150.10.45:51234, 2001:db8::7 or [2001:db8::7]:51234 (ADR-IMP-001: the exact form is checked in
    // the first deployment of staging).
    private static IPAddress? Address(string entry) => IPEndPoint.TryParse(entry, out var endpoint) ? Canonical(endpoint.Address) : null;

    // The public name the client used, only as a name: one value, a DNS host with an optional port. Anything else keeps the host of the request.
    private static HostString? PublicName(StringValues originalHost)
    {
        if (originalHost.Count != 1 || originalHost[0] is not { Length: > 0 and <= 260 } value)
        {
            return null;
        }

        var host = new HostString(value);
        return Uri.CheckHostName(host.Host) == UriHostNameType.Dns ? host : null;
    }
}

/// <summary>
/// Puts <see cref="ForwardedRequest"/> on each request, before anything that answers, decides or logs: the connection becomes the client, the scheme is
/// HTTPS behind App Service (the platform only lets HTTPS reach the app, and the gateway only routes its HTTPS listeners), and the host is the public
/// name the gateway saw. Then the headers of the proxies are removed.
/// </summary>
internal sealed class ForwardedRequestMiddleware(RequestDelegate next, ClientAddressPolicy policy)
{
    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (policy.FrontEnd != RequestFrontEnd.None)
        {
            var forwarded = ForwardedRequest.Resolve(policy, context.Connection.RemoteIpAddress, request.Headers["X-Forwarded-For"], request.Headers["X-Original-Host"]);
            context.Connection.RemoteIpAddress = forwarded.ClientAddress;
            request.Scheme = Uri.UriSchemeHttps;
            if (forwarded.PublicHost is { } host)
            {
                request.Host = host;
            }
        }

        foreach (var name in ForwardedRequest.ProxyHeaders)
        {
            request.Headers.Remove(name);
        }

        return next(context);
    }
}

/// <summary>Registration of <see cref="ForwardedRequestMiddleware"/> in the hosts that answer browsers (Jornada.Api, Jornada.Identity).</summary>
public static class ForwardedRequestExtensions
{
    /// <summary>Reads <see cref="ClientAddressPolicy"/> from <c>ClientAddress</c>; an invalid value fails here, at the start of the host.</summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="configuration">The configuration of the host.</param>
    public static IServiceCollection AddJornadaForwardedRequest(this IServiceCollection services, IConfiguration configuration) =>
        services.AddSingleton(ClientAddressPolicy.From(configuration));

    /// <summary>Puts the middleware first in the pipeline: HSTS, the rate limits and the audit log all read what it decides.</summary>
    /// <param name="app">The host.</param>
    public static WebApplication UseJornadaForwardedRequest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseMiddleware<ForwardedRequestMiddleware>();
        return app;
    }
}
