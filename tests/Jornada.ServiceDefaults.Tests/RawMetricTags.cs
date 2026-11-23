using System.Net.Http.Metrics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The only place of the tests that calls the two ways of the framework to add a tag to a stock metric, which <c>BannedSymbols.txt</c> bans (RS0030, an error in
/// every project, tests included): <c>IHttpMetricsTagsFeature.Tags</c> (server metrics) and <c>HttpMetricsEnrichmentContext.AddCallback</c>/<c>AddCustomTag</c>
/// (client metrics). The tests need them to PLANT what a careless module or a suppressed ban would put on a metric, and then show that the pipeline drops it; no
/// other file of the tests suppresses the ban, so a reviewer finds every use here.
/// </summary>
internal static class RawMetricTags
{
    /// <summary>Adds a tag to the server metrics of the request that is being handled (<c>http.server.request.duration</c>), as an endpoint does.</summary>
    public static void RawAddServerTag(this HttpContext context, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(context);

        var feature = context.Features.Get<IHttpMetricsTagsFeature>();
        if (feature is null)
        {
            throw new InvalidOperationException("The metrics feature is not there: the request would not be measured, and the test would not prove anything.");
        }

#pragma warning disable RS0030 // Planting a tag that no module may write is the input of these tests (see the summary of the class).
        feature.Tags.Add(new KeyValuePair<string, object?>(name, value));
#pragma warning restore RS0030
    }

    /// <summary>Adds a tag to the client metrics of the call that is about to be sent (<c>http.client.request.duration</c>).</summary>
    public static void RawAddClientTag(this HttpRequestMessage request, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(request);

#pragma warning disable RS0030 // Planting a tag that no module may write is the input of these tests (see the summary of the class).
        HttpMetricsEnrichmentContext.AddCallback(request, context => context.AddCustomTag(name, value));
#pragma warning restore RS0030
    }
}
