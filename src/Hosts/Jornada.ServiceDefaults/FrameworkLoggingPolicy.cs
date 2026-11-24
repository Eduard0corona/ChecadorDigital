using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventSource;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Which log categories of the framework and of third-party libraries may not be raised by configuration, and which provider the
/// deployed hosts do not register at all (SEC-047, PRV-002). Redacting classified parameters and exceptions (the other layers of the
/// logging pipeline) cannot help with a library that copies request data into the TEXT of its own log message: the only control
/// is to keep those categories below the level at which they write it.
/// </summary>
/// <remarks>
/// <para>
/// THE POLICY (round 3: from a list to a default). Every category under <see cref="Families"/> (<c>Microsoft.AspNetCore</c>, <c>System.Net.Http</c>,
/// <c>Microsoft.Extensions.Http</c>, <c>System.ClientModel</c>) is capped at <c>Warning</c> unless it is on the explicit, minimal list <see cref="Allowed"/> (categories that
/// were checked and copy no data of a request, each with its reason and its test); <c>Polly</c> is silenced. The previous design listed the categories
/// that a sweep had found writing data, and every new idiom (a redirect, a download, a link, an MVC result) reopened the problem: the review of round 3
/// found five categories that way. <see cref="Pins"/> stays as the catalog of the categories that the sweep has evidenced, with the reason of each: the
/// longest match wins, so a pin keeps its level even if an allowed entry is added above it.
/// </para>
/// <para>
/// WHAT THE FAMILY CAP DOES NOT HIDE (round 4, V3-PRIV 3): the cap is a ceiling on VERBOSITY, so what a family category writes AT Warning or above still
/// goes out. A few templates of ASP.NET Core copy data of the caller at that level (static files and static assets: 'Range not satisfiable for {Path}';
/// MVC: 'No output formatter was found for content types ...'; SignalR: 'The name of the user changed from ... to ...'; remote authentication: the value of the
/// correlation cookie; Blazor Server: the URI of a failed navigation; the Razor cache tag helper: its key), and the pins of those categories are
/// <c>Error</c> (or <c>None</c> when the category also writes the data at Error). They come from a sweep of the templates of the framework (the test
/// <c>SEC_047_EveryWarningOrErrorTemplateThatCopiesDataOfTheCallerIsPinnedOrReviewed</c> reads the IL of every ASP.NET Core assembly and fails when a version adds a
/// template with a placeholder that can hold data of the caller and nobody pinned or reviewed it) and, where a host can produce them, from a run
/// (<c>LaterBlockMiddleware</c>: static files with a range that cannot be satisfied; an MVC result with a content type taken from the request).
/// </para>
/// <para>
/// WHERE EACH LAYER HOLDS. (1) <c>ExceptionRedactingLoggerFactory</c> computes <see cref="CeilingOf"/> once per category and its loggers refuse to
/// log below it: it does not depend on how the rules of the logging system are written (a wildcard such as <c>Polly*</c> or <c>System.Net.Http.*.ClientHandler</c>
/// is longer than the pinned category and the framework prefers the longest rule; the framework also compares categories ignoring case) and it covers
/// every provider. It is installed outside Development/Test, and a guard refuses to start a deployed host without it. (2) <see cref="Apply"/> adds
/// rules for the pins in EVERY environment, because it is the only layer of Development/Test: there the decorator is not installed, a developer sees the whole
/// exception of the local console on purpose, and the families and the wildcard rules are NOT enforced (tested as a control, see
/// <c>SEC_047_InDevelopmentOnlyThePinsAreRulesAndAWildcardRuleStillLiftsThem</c>). The exporters of a developer machine can point at any collector: a
/// category that leaks in Development must be added to <see cref="Pins"/>, which the Development row of the sweep test finds.
/// </para>
/// <para>
/// Each entry of <see cref="Pins"/> up to the link generator comes from a sweep with a real host at <c>Logging:LogLevel:Default=Trace</c> and synthetic personal data
/// (an e-mail, a CURP, a worker id and coordinates) planted in a route, a query string, headers, bound values, a request body, raw
/// invalid requests, the idioms of a REST API (created, link generation, redirect, file and stream, in minimal APIs and in MVC) and an outgoing call
/// (test <c>SEC_047_FrameworkCategoriesBelowInformationNeverCopyRequestData</c>). The sweep is repeated by that test on every run, and the control
/// (<c>SEC_047_SweepControlTheFrameworkWritesRequestDataWhenNothingPinsItsCategories</c>) shows that each pin protects something. What the sweep
/// cannot reach (HTTP/2 and HTTP/3 frames, SignalR, authentication handlers, CORS, static files, forwarded headers, EF Core, SqlClient, the Azure SDK) is not
/// covered by the sweep: the ASP.NET Core ones are capped by the family default, the rest must be swept when a block adds them (see the block note).
/// The entries of round 4 come from the sweep of the templates (see above) and, where a host can produce the message, from a run.
/// </para>
/// <para>
/// A pin is a CEILING that configuration cannot lift. In the rule layer it is applied in <c>PostConfigure</c> of <see cref="LoggerFilterOptions"/> as extra
/// rules appended after every other rule (configuration, <c>AddFilter</c> calls of a host), for the pinned category and for every
/// provider with rules of its own and every category under it that a rule mentions (ignoring case). That matters because the rule selector of the
/// framework prefers a provider-specific rule to a rule without provider whatever the category (<c>Logging:Console:LogLevel:Default=Trace</c>
/// would otherwise beat a code rule for <c>Polly</c>) and prefers the longest category (<c>Logging:LogLevel:System.Net.Http.HttpClient.x.ClientHandler=Trace</c>
/// would otherwise beat a rule for the prefix). A pin also LOWERS the level that an operator configured when it is less verbose than the
/// pin (an operator who sets <c>Critical</c> for a pinned category gets the pin level): pins are <c>Warning</c>, <c>Error</c> or <c>None</c> on purpose, so
/// that this costs nothing that matters. The longest category wins also among pins (a pin under another one keeps its own level, in the rules and in
/// the decorator). To troubleshoot one of these categories, reproduce the case locally with the pin lowered in code, never in a deployed host.
/// </para>
/// <para>
/// The provider that WebApplication registers for <see cref="EventSourceLoggerProvider"/> is the one that does not obey the level rules a host
/// configures. When a listener asks for it (<see cref="System.Diagnostics.Tracing.EventListener"/>, dotnet-trace, dotnet-monitor) the logging system
/// adds provider-specific rules for it that win over every rule without provider (checked: <c>Logging:LogLevel:Default=Warning</c> and a listener that
/// asks for <c>*:Trace</c> deliver the Debug entries of a category that nobody pinned, which the console and OpenTelemetry providers do not get).
/// The pins hold against it (they also carry provider-specific rules, and the tests attach the listener before and after the host starts), but the
/// next category that leaks would not be stopped by the default level. Outside Development/Test the descriptor is therefore removed (and the guard of
/// <c>ExceptionRedactionExtensions</c> refuses to start a host that registered it again). The console, debug and event-log providers stay: they obey the
/// same rules and receive the same redacted exceptions as the others. The cost is that dotnet-monitor's log collection (which reads this event source)
/// shows nothing in a deployed host: use the OpenTelemetry exporters.
/// </para>
/// </remarks>
internal static class FrameworkLoggingPolicy
{
    /// <summary>A category (and everything under it) that may not log below <see cref="MinimumLevel"/>.</summary>
    /// <param name="Category">Exact category, or the prefix of a family (<c>System.Net.Http.HttpClient</c> covers <c>System.Net.Http.HttpClient.name.ClientHandler</c>).</param>
    /// <param name="MinimumLevel">The lowest level it may log at. <see cref="LogLevel.None"/> silences the category.</param>
    /// <param name="Reason">What the category writes that must not reach a sink, or why it may log lower than the family it belongs to.</param>
    internal readonly record struct Ceiling(string Category, LogLevel MinimumLevel, string Reason);

    /// <summary>The categories that the sweep evidenced as writing request data, with the reason of each. Adding one needs the evidence of the sweep in the test.</summary>
    internal static IReadOnlyList<Ceiling> Pins { get; } =
    [
        new("Polly", LogLevel.None,
            "Resilience telemetry (AddStandardResilienceHandler) copies the message of the exception it handled into the text of 'Resilience event occurred ... Result: ...' (Information) and of 'Execution attempt ... Result: ...' (once per outgoing call). Retries are covered by metrics and spans."),
        new("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning,
            "The access log ('Request starting', 'Request finished') prints the request URI, query string included. Metrics and spans cover the request without the query."),
        new("System.Net.Http.HttpClient", LogLevel.Warning,
            "HttpClient logs ('Sending HTTP request', and at Trace the headers) print the URI of every outgoing call, query string and path ids included. A prefix: it covers the per-client LogicalHandler and ClientHandler categories."),
        new("Microsoft.AspNetCore.Routing.Matching.DfaMatcher", LogLevel.Warning,
            "Debug/Trace: 'candidate(s) found for the request path <concrete path>' (a route such as /employees/{id}/punches holds the id of a worker, or an e-mail)."),
        new("Microsoft.AspNetCore.Server.Kestrel.BadRequests", LogLevel.Warning,
            "Debug: the request line, Host and header of a request Kestrel rejected, verbatim ('Invalid request line: GET /employees/<id>/<e-mail> ...'), inside the message that the exception redaction does not see."),
        new("Microsoft.AspNetCore.Http.RequestDelegateFactory", LogLevel.Warning,
            "Debug/Trace: ParameterBindingFailed prints the source value that could not be bound (route, query, header or body text)."),
        new("Microsoft.AspNetCore.Http.Result", LogLevel.Warning,
            "Information (the default level): the result executors of minimal APIs copy the destination of Results.Redirect/RedirectToRoute ('Executing RedirectResult, redirecting to /employees/<id>') and the download name of Results.File/Stream ('Sending file with download name 'reporte-<e-mail>.csv''). A prefix: it covers RedirectResult, RedirectToRouteResult, FileContentResult, FileStreamResult and the rest."),
        new("Microsoft.AspNetCore.Mvc.Infrastructure", LogLevel.Warning,
            "Information (the default level): the result executors of MVC copy the destination and the download name of RedirectResult, LocalRedirectResult, FileContentResult and FileStreamResult; Debug/Trace: ControllerActionInvoker prints the arguments of the action ('Executing action method ... with arguments (<worker id>)')."),
        new("Microsoft.AspNetCore.Mvc.RedirectToRouteResult", LogLevel.Warning,
            "Information (the default level): MVC's RedirectToRouteResult logs under the category of its own type, outside the Infrastructure namespace, and copies the generated destination ('redirecting to /employees/<id> from route ...')."),
        new("Microsoft.AspNetCore.Routing.DefaultLinkGenerator", LogLevel.Warning,
            "Debug/Trace: the link generator prints the URL it built and the route values it was given ('Link generation succeeded ... with result http://host/employees/<id>', 'Found the endpoints ... for address getEmployee(id=[<id>])'), whenever CreatedAtRoute, GetPathByName or GetUriByName runs."),

        // Round 4 (V3-PRIV 3): what these categories write AT Warning (above the cap of the family), or at Error, with data of the caller in the text.
        // Evidence: the sweep of the templates (SEC_047_EveryWarningOrErrorTemplateThatCopiesDataOfTheCallerIsPinnedOrReviewed) and, where a host can produce the
        // message, a run (LaterBlockMiddleware and HostileMvcController).
        new("Microsoft.AspNetCore.StaticFiles", LogLevel.Error,
            "Warning: 'Range not satisfiable for {Path}' (StaticFileMiddleware) prints the path that the caller asked for (reproduced: a Range that cannot be satisfied on /files/<e-mail>.txt)."),
        new("Microsoft.AspNetCore.StaticAssets", LogLevel.Error,
            "Warning: 'Range not satisfiable for {Path}' (StaticAssetsInvoker, the static assets of MapStaticAssets) prints the path that the caller asked for."),
        new("Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor", LogLevel.Error,
            "Warning: 'No output formatter was found for content types '{ContentTypes}' to write the response' prints the content types of the result, which a controller may take from the Accept header of the request (reproduced). It lives under the Mvc.Infrastructure pin and, being longer, keeps its own level."),
        new("Microsoft.AspNetCore.Http.Connections", LogLevel.Error,
            "Warning: 'The name of the user changed from '{PreviousUserName}' to '{CurrentUserName}'' (SignalR/WebSocket connections, HttpConnectionDispatcher) prints two names of the authenticated user, which is personal data. Evidence by template (no host maps SignalR yet)."),
        new("Microsoft.AspNetCore.Authentication", LogLevel.Error,
            "Warning: 'The correlation cookie value '{CorrelationCookieName}' did not match the expected value '{CorrelationCookieValue}'' (remote authentication handlers: OAuth, OpenID Connect) copies the value of a cookie that the caller sent. Evidence by template (no host adds a remote handler yet)."),
        new("Microsoft.AspNetCore.Components", LogLevel.None,
            "Error: Blazor Server prints the URI of a failed navigation ('Location change to '{URI}' in circuit ... failed') and the text of the exception that failed ('Unhandled exception rendering component: {Message}'), at Warning and at Error, so only silencing the category closes them. The platform has no Razor components (the web client is a React app); a block that adds them reviews this entry. Evidence by template."),
        new("Microsoft.AspNetCore.Mvc.TagHelpers", LogLevel.None,
            "Error: the Razor cache tag helper prints the cache key it could not deserialize ('Couldn't deserialize cached value for key {Key}'), which is built from the values of the request that the view varies by. The platform has no Razor views; a block that adds them reviews this entry. Evidence by template."),
        new("Microsoft.Extensions.Http.Logging", LogLevel.None,
            "Error, and a level chosen at run time: the extended HttpClient logging of Microsoft.Extensions.Http.Diagnostics (AddExtendedHttpClientLogging; the package arrives with Microsoft.Extensions.Http.Resilience) writes '{http.request.method} {server.address}/{url.path}' of every outgoing call, and of a call whose logging failed at Error, which the cap of the family does not hide; the path of a call to Blob Storage is the path of a selfie. No host turns it on; a block that does reviews this entry. Evidence by template (LogTemplateSweepTests)."),
    ];

    /// <summary>
    /// The default policy: every category under these prefixes is capped at <c>Warning</c>, listed or not, because any framework or library category of the
    /// families that handle request data (ASP.NET Core, HttpClient and its factory) may copy it into the text of a message, and a new idiom or a new version
    /// adds one. <see cref="Allowed"/> is the exception list. (<c>Microsoft.Hosting.Lifetime</c>, 'Now listening on' and the Kestrel start-up are not under any of them and keep logging.)
    /// </summary>
    internal static IReadOnlyList<Ceiling> Families { get; } =
    [
        new("Microsoft.AspNetCore", LogLevel.Warning,
            "Default for ASP.NET Core (hosting, routing, Kestrel, minimal APIs, MVC, authentication, CORS, forwarded headers, static files...): any category of it may copy the path, the query, a header, a bound value, a destination or a file name of the request into its message."),
        new("System.Net.Http", LogLevel.Warning,
            "Default for the HttpClient stack: the categories print the URI (path ids and query included) and, at Trace, the headers of every outgoing call."),
        new("Microsoft.Extensions.Http", LogLevel.Warning,
            "Preventive default for the HttpClient factory and the Microsoft.Extensions.Http.* packages (extended logging, resilience): the sweep with a real host finds nothing under it today (the handlers log through System.Net.Http and Polly), but a handler of this family that logs does it with the URI and the failure of the call. The sweep of the templates finds the extended logging, pinned on its own."),
        new("System.ClientModel", LogLevel.Warning,
            "Default for the clients built on System.ClientModel (it arrives with Azure.Core and with the Azure Monitor distro; the SDKs generated for Azure OpenAI and similar services use it): MessageLoggingPolicy writes 'Request [id] GET <full URI, path included>' at Information, the content of requests and responses at Debug and the content of an error response at Information, whenever a client receives the ILoggerFactory of the host (round 4, V3-PRIV 2: reproduced with a ClientPipeline; the query is redacted by the library, the path is not)."),
    ];

    /// <summary>
    /// The categories under <see cref="Families"/> that may log as low as the level of the entry, because they were checked and write nothing of a request (no
    /// path, query, header, value, destination or name that the caller chose). Keep it minimal: an entry needs its reason and a test that shows that the
    /// category does log at that level and that the planted personal data reaches no sink (<c>SEC_047_AnAllowedCategory...</c>).
    /// </summary>
    internal static IReadOnlyList<Ceiling> Allowed { get; } =
    [
        new("Microsoft.AspNetCore.DataProtection", LogLevel.Information,
            "Key ring management ('Creating key {KeyId} with creation date ...', 'Using ... as key repository'): key ids, dates and repository locations of the host, never anything of a request or of the data that is protected. Debug and Trace stay capped (they print file names and repository paths read at run time)."),
    ];

    /// <summary>
    /// The lowest level at which <paramref name="category"/> may log: the entry of <see cref="Pins"/>, <see cref="Families"/> or <see cref="Allowed"/> with the LONGEST
    /// category that covers it (an entry covers the category it names and everything under it, ignoring case: the logging system compares them that way).
    /// </summary>
    /// <param name="category">The category of a logger.</param>
    /// <returns>The lowest allowed level (<see cref="LogLevel.None"/> silences the category), or <c>null</c> when no entry covers it.</returns>
    internal static LogLevel? CeilingOf(string category)
    {
        ArgumentNullException.ThrowIfNull(category);

        Ceiling? best = null;
        foreach (var entry in Pins.Concat(Families).Concat(Allowed))
        {
            if (Covers(entry.Category, category) && (best is null || entry.Category.Length > best.Value.Category.Length))
            {
                best = entry;
            }
        }

        return best?.MinimumLevel;
    }

    /// <summary>Whether <paramref name="prefix"/> names <paramref name="category"/> or a family it belongs to (ignoring case, on a boundary of the name).</summary>
    /// <param name="prefix">The category of an entry.</param>
    /// <param name="category">The category of a logger or of a rule.</param>
    /// <returns><c>true</c> if it covers it.</returns>
    internal static bool Covers(string prefix, string category) =>
        category.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && (category.Length == prefix.Length || !char.IsLetterOrDigit(category[prefix.Length]));

    /// <summary>
    /// Applies <see cref="Pins"/> as rules of the logging of the host, in every environment (the exporters of a developer machine can point at any
    /// collector), and removes the event-source provider outside Development/Test. The families and the allowed list are enforced by the logger factory
    /// decorator (see the remarks). Must run once, from <c>AddServiceDefaults</c>.
    /// </summary>
    /// <typeparam name="TBuilder">Type of the host builder.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <returns>The same builder.</returns>
    internal static TBuilder AddFrameworkLoggingPolicy<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.PostConfigure<LoggerFilterOptions>(Apply);

        if (!JornadaEnvironments.IsDevelopmentOrTest(builder.Environment))
        {
            RemoveEventSourceProvider(builder.Services);
        }

        return builder;
    }

    /// <summary>
    /// Appends the rules that enforce <see cref="Pins"/> after every rule already in the options. The categories of the rules are compared ignoring case
    /// (the framework selects rules that way). A wildcard rule that STARTS with the pinned category (<c>Polly*</c>) is overridden like any rule under the
    /// pin (an override with the same text is appended, and the last of equal length wins); one that does not (<c>*Polly</c>, <c>Po*lly</c>,
    /// <c>System.Net.Http.*.ClientHandler</c>) is longer than the category of the pin and the framework prefers it: the decorator is the layer that holds against it.
    /// </summary>
    /// <param name="options">The filter options being built.</param>
    internal static void Apply(LoggerFilterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Snapshot first: the rules appended below must not be read as if they were configuration.
        var existing = options.Rules.ToList();
        var providers = existing.Select(static rule => rule.ProviderName).Where(static name => name is not null).Distinct(StringComparer.Ordinal).ToList();

        foreach (var pin in Pins)
        {
            var targets = new HashSet<(string? Provider, string Category)> { (null, pin.Category) };
            foreach (var provider in providers)
            {
                targets.Add((provider, pin.Category));
            }

            // A rule for a category UNDER the pin (more specific, so it would win) gets its own override, per provider.
            foreach (var rule in existing)
            {
                if (rule.CategoryName is { } category && Covers(pin.Category, category) && category.Length > pin.Category.Length)
                {
                    targets.Add((rule.ProviderName, category));
                }
            }

            foreach (var (provider, category) in targets)
            {
                // The level is the one of the LONGEST pin that covers the category, not of the pin being processed: a pin under another one (the executor of
                // MVC objects under the Mvc.Infrastructure pin) must keep its own level whatever the order of the list.
                options.Rules.Add(new LoggerFilterRule(provider, category, PinLevelOf(category), filter: null));
            }
        }
    }

    /// <summary>The level of the pin with the longest category that covers <paramref name="category"/> (a pin always covers the categories that <see cref="Apply"/> asks about).</summary>
    private static LogLevel PinLevelOf(string category)
    {
        Ceiling? best = null;
        foreach (var pin in Pins)
        {
            if (Covers(pin.Category, category) && (best is null || pin.Category.Length > best.Value.Category.Length))
            {
                best = pin;
            }
        }

        return best?.MinimumLevel ?? throw new InvalidOperationException($"No pin covers '{category}'.");
    }

    /// <summary>Removes the registration of the event-source logging provider. Idempotent.</summary>
    /// <param name="services">The service collection of the host.</param>
    internal static void RemoveEventSourceProvider(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        foreach (var descriptor in services.Where(static descriptor =>
                     descriptor.ServiceType == typeof(ILoggerProvider) && !descriptor.IsKeyedService && descriptor.ImplementationType == typeof(EventSourceLoggerProvider)).ToList())
        {
            services.Remove(descriptor);
        }
    }
}
