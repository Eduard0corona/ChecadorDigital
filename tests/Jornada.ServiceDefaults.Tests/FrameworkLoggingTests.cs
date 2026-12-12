using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// SEC-047 / PRV-002, review finding V-PRIV 2 and 0 (round 2) and V-PRIV 1 and 3 (round 3): at <c>Logging:LogLevel:Default=Debug</c> or <c>Trace</c>
/// (exactly what someone enables to troubleshoot a deployed host), and for some categories at the default level, the framework writes the concrete route
/// with the id of a worker, the value that failed to bind, the request line, Host and headers of a malformed request, the destination of a redirect and
/// the download name of a file into the TEXT of its log messages, where neither the redaction of classified parameters nor the redaction of exceptions
/// can help. <see cref="FrameworkLoggingPolicy"/> caps those categories (the pins that the sweep evidenced, and by default every category of the families
/// that handle request data); these tests run the sweep that found them, with a real host and a real socket, and look for the planted personal data in
/// EVERY sink.
/// </summary>
public sealed class FrameworkLoggingTests
{
    private const string DeveloperExceptionPage = "Microsoft.AspNetCore.Diagnostics.DeveloperExceptionPageMiddleware";

    /// <summary>Every entry of the policy: what the sweep evidenced, the default of the families and the exceptions.</summary>
    internal static IEnumerable<FrameworkLoggingPolicy.Ceiling> EveryCeiling => [.. FrameworkLoggingPolicy.Pins, .. FrameworkLoggingPolicy.Families, .. FrameworkLoggingPolicy.Allowed];

    /// <summary>How a rule writes the category it targets. Configuration keys ignore case, so a rule in another capitalization can only be tested as the ONLY spelling.</summary>
    public enum Casing
    {
        /// <summary>As the policy writes the category.</summary>
        AsWritten,

        /// <summary>All lower case (<c>system.net.http.httpclient.probe.clienthandler</c>).</summary>
        Lower,

        /// <summary>All upper case.</summary>
        Upper,
    }

    internal static string Cased(string text, Casing casing) => casing switch
    {
        Casing.Lower => text.ToLowerInvariant(),
        Casing.Upper => text.ToUpperInvariant(),
        _ => text,
    };

    /// <summary>
    /// The spellings of a rule for <paramref name="category"/> that the logging system accepts: the category itself and one under it, in the given
    /// capitalization (the framework compares categories ignoring case) and, when asked, the wildcard forms (<c>prefix*</c>, <c>*suffix</c>, <c>a*b</c>),
    /// whose raw text is LONGER than the category and so wins in the rule selector.
    /// </summary>
    internal static IEnumerable<string> RuleSpellings(string category, bool wildcards, Casing casing = Casing.AsWritten)
    {
        var self = Cased(category, casing);
        yield return self;
        yield return Cased(category + ".Specific", casing);
        if (!wildcards)
        {
            yield break;
        }

        var half = self.Length / 2;
        yield return self + "*";
        yield return "*" + self; // a suffix wildcard whose suffix is the whole category: one character longer than the category's own rule
        yield return self[..half] + "*" + self[half..];
        yield return self + ".*";
    }

    /// <summary>
    /// Settings that try to raise every entry of the policy by every kind of rule the logging system has: the global level, a provider-wide level
    /// for the console and for OpenTelemetry, the exact category (globally and per provider), a longer category under it, the same in another capitalization
    /// and, unless <paramref name="wildcards"/> is false, the wildcard forms.
    /// </summary>
    internal static void RaiseEveryPin(IDictionary<string, string?> settings, LogLevel level = LogLevel.Trace, bool wildcards = true, Casing casing = Casing.AsWritten)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Configuration keys ignore case and the provider throws on a repeated one: every key goes through this local that keeps the first.
        void Set(string key, LogLevel value)
        {
            if (!settings.Keys.Any(existing => string.Equals(existing, key, StringComparison.OrdinalIgnoreCase)))
            {
                settings[key] = value.ToString();
            }
        }

        Set("Logging:LogLevel:Default", level);
        Set("Logging:Console:LogLevel:Default", level);
        Set("Logging:OpenTelemetry:LogLevel:Default", level);
        foreach (var entry in EveryCeiling)
        {
            foreach (var spelling in RuleSpellings(entry.Category, wildcards, casing))
            {
                Set($"Logging:LogLevel:{spelling}", level);
                Set($"Logging:Console:LogLevel:{spelling}", level);
                Set($"Logging:OpenTelemetry:LogLevel:{spelling}", level);
            }
        }

        // The real categories of the HttpClient logs are longer than the pinned prefix, and operators write them with wildcards and in other capitalizations.
        var client = $"System.Net.Http.HttpClient.{HostileTraffic.ClientName}";
        Set($"Logging:LogLevel:{Cased(client + ".ClientHandler", casing)}", level);
        Set($"Logging:LogLevel:{Cased(client + ".LogicalHandler", casing)}", level);
        if (wildcards)
        {
            Set("Logging:LogLevel:System.Net.Http.*.ClientHandler", level);
            Set("Logging:LogLevel:System.Net.Http.HttpClient.*.LogicalHandler", level);
            Set("Logging:LogLevel:Microsoft.AspNetCore.Mvc.*", level);
            Set("Logging:LogLevel:Microsoft.AspNetCore*", level);
        }
    }

    [Theory]
    [InlineData("Production", "Information", false, Casing.AsWritten)]
    [InlineData("Production", "Debug", false, Casing.AsWritten)]
    [InlineData("Production", "Trace", true, Casing.AsWritten)]
    [InlineData("Production", "Trace", true, Casing.Lower)]
    [InlineData("Staging", "Trace", true, Casing.Upper)]
    [InlineData("Development", "Information", false, Casing.AsWritten)]
    [InlineData("Development", "Trace", true, Casing.Lower)]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_FrameworkCategoriesBelowInformationNeverCopyRequestData(string environment, string level, bool tryToRaiseThePins, Casing casing)
    {
        var marker = Marker.New();
        var options = new ProbeOptions
        {
            Environment = environment,
            DefaultProviders = true,
            AzureMonitor = true,
            Configure = HostileTraffic.AddClient,
            Map = HostileTraffic.Map,
        };
        options.Settings["Logging:LogLevel:Default"] = level;
        if (tryToRaiseThePins)
        {
            // In Development only the pins are rules and a wildcard can lift them (a control below): the wildcard forms are for the deployed environments.
            RaiseEveryPin(options.Settings, Enum.Parse<LogLevel>(level), wildcards: environment != "Development", casing: casing);
        }

        var result = await SinkProbe.RunAsync(options, app => HostileTraffic.RunAsync(app, marker));

        // Control: the traffic reached the framework, so a category that stays quiet is quiet because of the policy and not because of the traffic.
        result.ProviderLogs.ShouldContain(entry => entry.Category == "Microsoft.Hosting.Lifetime", "control: the host logged its start-up");

        if (environment == "Development")
        {
            // Development keeps the whole exception on the local console, as a developer needs (see ExceptionRedactionTests): that
            // category is the only one allowed to hold data, and only for the sinks of the developer's machine, never for an exporter.
            result.CategoriesHolding(marker.Forbidden).Except([DeveloperExceptionPage]).ShouldBeEmpty("framework category that copies request data");
            result.ShouldNotContainAny(
                marker.Forbidden,
                $"{environment}/{level}: the exporters never get request data",
                SinkNames.Provider,
                SinkNames.Console,
                SinkNames.EventSource);
        }
        else
        {
            result.CategoriesHolding(marker.Forbidden).ShouldBeEmpty("framework category that copies request data");
            result.ShouldNotContainAny(marker.Forbidden, $"{environment}/{level}");
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_SweepControlTheFrameworkWritesRequestDataWhenNothingPinsItsCategories()
    {
        // The control that makes the test above mean something: the same traffic against a host WITHOUT the service defaults, at the
        // same level, does put the data in the logs of exactly the categories of FrameworkLoggingPolicy. If a framework upgrade stops
        // doing it, this fails and the pin is no longer evidenced: re-read the sweep before keeping or dropping it.
        var marker = Marker.New();
        var options = new ProbeOptions { ServiceDefaults = false, Configure = HostileTraffic.AddClient, Map = HostileTraffic.Map };
        options.Settings["Logging:LogLevel:Default"] = "Trace";

        var result = await SinkProbe.RunAsync(options, app => HostileTraffic.RunAsync(app, marker));

        var leaking = result.CategoriesHolding(marker.Forbidden);
        foreach (var pin in FrameworkLoggingPolicy.Pins.Where(pin => PinsEvidencedByTheHostileTraffic.Contains(pin.Category, StringComparer.Ordinal)))
        {
            leaking.ShouldContain(category => FrameworkLoggingPolicy.Covers(pin.Category, category), $"nothing logged request data under {pin.Category}");
        }

        // Each family of the default policy is justified by at least one category that leaks under it, and the executors of MVC and of minimal APIs are
        // the ones that the review of round 3 found: they are named so that dropping one of them from the traffic fails here.
        // (Microsoft.Extensions.Http is preventive: the factory and the resilience handlers log through System.Net.Http and Polly, and the sweep finds
        // nothing of its own under it today; it is capped as the home of the handlers that a block may add.)
        // (System.ClientModel has its own control with a real ClientPipeline: ClientModelLoggingTests.)
        foreach (var family in FrameworkLoggingPolicy.Families.Where(family => family.Category is not ("Microsoft.Extensions.Http" or "System.ClientModel")))
        {
            leaking.ShouldContain(category => FrameworkLoggingPolicy.Covers(family.Category, category), $"nothing logged request data under the family {family.Category}");
        }

        leaking.ShouldContain("Microsoft.AspNetCore.Http.Result.RedirectResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Http.Result.RedirectToRouteResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Http.Result.FileContentResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Http.Result.FileStreamResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Routing.DefaultLinkGenerator");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.RedirectResultExecutor");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.FileContentResultExecutor");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.FileStreamResultExecutor");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.RedirectToRouteResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor", "the content types of the result, which a controller took from the request, AT Warning");
    }

    /// <summary>
    /// How each pin is evidenced (V3-PRIV 3 of round 4): by the hostile traffic of <see cref="HostileTraffic"/> (control above), by the traffic of the middlewares of later blocks
    /// (<see cref="LaterBlockMiddleware"/>), by its own control (Polly: <c>ResilienceLoggingTests</c>) or by the template alone, in the sweep of the templates of the framework
    /// (<c>LogTemplateSweepTests</c>), for the categories that no host of this block can make write. A new pin must be put in one of the lists: that is where its evidence is demanded.
    /// </summary>
    internal static readonly string[] PinsEvidencedByTheHostileTraffic =
    [
        "Microsoft.AspNetCore.Hosting.Diagnostics", "System.Net.Http.HttpClient", "Microsoft.AspNetCore.Routing.Matching.DfaMatcher",
        "Microsoft.AspNetCore.Server.Kestrel.BadRequests", "Microsoft.AspNetCore.Http.RequestDelegateFactory", "Microsoft.AspNetCore.Http.Result",
        "Microsoft.AspNetCore.Mvc.Infrastructure", "Microsoft.AspNetCore.Mvc.RedirectToRouteResult", "Microsoft.AspNetCore.Routing.DefaultLinkGenerator",
        "Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor",
    ];

    internal static readonly string[] PinsEvidencedByTheLaterBlockTraffic = ["Microsoft.AspNetCore.StaticFiles"];

    internal static readonly string[] PinsWithTheirOwnControl = ["Polly"];

    internal static readonly string[] PinsEvidencedByTheirTemplateOnly =
    [
        "Microsoft.AspNetCore.StaticAssets", "Microsoft.AspNetCore.Http.Connections", "Microsoft.AspNetCore.Authentication",
        "Microsoft.AspNetCore.Components", "Microsoft.AspNetCore.Mvc.TagHelpers", "Microsoft.Extensions.Http.Logging",
    ];

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_SweepControlTheResultExecutorsWriteTheDestinationAndTheFileNameAtTheDefaultLevel()
    {
        // V2-PRIV 1 of round 3: at Information, the level that nobody configures, the result executors copy the destination of a redirect and the name of
        // a download. The control shows it on a host without the service defaults, at the default level and with the data of the minimal API and of MVC.
        var marker = Marker.New();
        var options = new ProbeOptions { ServiceDefaults = false, Configure = HostileTraffic.AddClient, Map = HostileTraffic.Map };
        options.Settings["Logging:LogLevel:Default"] = "Information";

        var result = await SinkProbe.RunAsync(options, app => HostileTraffic.RunAsync(app, marker));

        var leaking = result.CategoriesHolding(marker.Forbidden);
        leaking.ShouldContain("Microsoft.AspNetCore.Http.Result.RedirectResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Http.Result.RedirectToRouteResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Http.Result.FileContentResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Http.Result.FileStreamResult");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.RedirectResultExecutor");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.LocalRedirectResultExecutor");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.FileContentResultExecutor");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.Infrastructure.FileStreamResultExecutor");
        leaking.ShouldContain("Microsoft.AspNetCore.Mvc.RedirectToRouteResult");
        result.Sinks[SinkNames.Provider].ShouldContain(Marker.Email, Case.Insensitive, "the download name of the file result reached the logging providers");
        result.Sinks[SinkNames.Console].ShouldContain(Marker.Curp, Case.Insensitive, "the download name of the stream result reached the real console");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_OutgoingCallLogsAndSpansDoNotHoldThePathTheQueryOrTheHeaders()
    {
        // M24 of the review: HttpClient logs 'Sending HTTP request GET <uri>' with the full URI (path ids, query) and, at Trace, the headers.
        var marker = Marker.New();
        var options = new ProbeOptions { AzureMonitor = true, Configure = HostileTraffic.AddClient, Map = HostileTraffic.Map };
        RaiseEveryPin(options.Settings);

        var result = await SinkProbe.RunAsync(options, async app => await HostileTraffic.OutgoingCallAsync(app, marker));

        result.Spans.ShouldContain(span => span.Kind == System.Diagnostics.ActivityKind.Client, "control: the call produced a client span");
        result.ShouldNotContainAny(marker.Forbidden);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_OutgoingCallControlHttpClientLogsTheUriWhenNothingPinsThem()
    {
        var marker = Marker.New();
        var options = new ProbeOptions { ServiceDefaults = false, Configure = HostileTraffic.AddClient, Map = HostileTraffic.Map };
        options.Settings["Logging:LogLevel:Default"] = "Information";

        var result = await SinkProbe.RunAsync(options, async app => await HostileTraffic.OutgoingCallAsync(app, marker));

        result.CategoriesHolding(marker.Forbidden).ShouldContain(category => category.StartsWith("System.Net.Http.HttpClient", StringComparison.Ordinal));
        result.CategoriesHolding(marker.Forbidden).ShouldContain("Microsoft.AspNetCore.Hosting.Diagnostics");
    }

    [Theory]
    [InlineData("Microsoft.AspNetCore.Synthetic.FutureMiddleware")]
    [InlineData("Microsoft.AspNetCore.Mvc.Synthetic.FutureExecutor")]
    [InlineData("System.Net.Http.Synthetic.FutureHandler")]
    [InlineData("Microsoft.Extensions.Http.Synthetic.FutureFactory")]
    [InlineData("System.ClientModel.Synthetic.FutureLogger")]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ACategoryNobodyListedUnderAFamilyIsCappedAtWarningWhateverTheRulesSay(string category)
    {
        // The point of the default policy: a category that exists in a framework version, or in a feature that a later block turns on, and that no sweep has
        // met yet. It is a synthetic one, so the test does not depend on what a given framework version writes.
        var marker = Marker.New();
        var probe = new ProbeOptions { AzureMonitor = true };
        RaiseEveryPin(probe.Settings);
        probe.Settings[$"Logging:LogLevel:{category.ToUpperInvariant()}"] = "Trace"; // another capitalization than the category's own

        var result = await SinkProbe.RunAsync(probe, app =>
        {
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category);
            logger.IsEnabled(LogLevel.Information).ShouldBeFalse("Information of an unlisted category under a family");
            logger.IsEnabled(LogLevel.Warning).ShouldBeTrue("Warning and above keep flowing: the cap is a ceiling on verbosity, not a switch");
            SyntheticLog.At(logger, LogLevel.Trace, $"Trace {Marker.Email}");
            SyntheticLog.At(logger, LogLevel.Debug, $"Debug {Marker.Curp}");
            SyntheticLog.At(logger, LogLevel.Information, $"Information {marker.WorkerId}");
            SyntheticLog.At(logger, LogLevel.Warning, "synthetic warning that must arrive");

            // The calls that do not ask IsEnabled first (the LoggerExtensions of a library, ILogger.Log itself) must be capped too: the ceiling is in Log.
            logger.Log(LogLevel.Information, new EventId(300), $"Direct {Marker.Email}", null, static (state, _) => state);
            logger.Log(LogLevel.Debug, new EventId(301), $"Direct {Marker.Curp}", null, static (state, _) => state);
            return Task.CompletedTask;
        });

        result.ProviderLogs.ShouldContain(entry => entry.Category == category && entry.FormattedMessage == "synthetic warning that must arrive", "control: the Warning of the category arrived");
        result.ShouldNotContainAny(marker.Forbidden, category);
    }

    [Theory]
    [InlineData("Information", false)]
    [InlineData("Trace", true)]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_TheMiddlewaresALaterBlockAddsAreCappedByTheFamilyDefaultWithoutBeingListed(string level, bool tryToRaiseThePins)
    {
        // WHAT THIS COVERS, EXACTLY: what the middlewares of later blocks write at INFORMATION AND BELOW. The residues that the review of round 3 listed (CORS logs
        // the Origin, static files and rewriting the path, forwarded headers the proxy) plus the access log of HTTP logging, which writes the whole request at
        // Information: none is pinned, and the default cap of the family (Warning) closes them. What a category of ASP.NET Core writes AT Warning OR ABOVE is NOT closed
        // by the family: the templates that copy data of the caller at that level have their own pin (static files, static assets, MVC object results, SignalR
        // connections, remote authentication, Razor components and cache tag helper: see Pins) and are covered by
        // SEC_047_WhatAMiddlewareOrAResultExecutorWritesAtWarningWithDataOfTheCallerIsClosedByItsPin and by the sweep of the templates (LogTemplateSweepTests).
        var marker = Marker.New();
        var directory = LaterBlockMiddleware.NewStaticDirectory();
        try
        {
            var options = new ProbeOptions
            {
                AzureMonitor = true,
                Configure = LaterBlockMiddleware.AddServices,
                Map = app => LaterBlockMiddleware.Map(app, directory),
            };
            options.Settings["Logging:LogLevel:Default"] = level;
            if (tryToRaiseThePins)
            {
                RaiseEveryPin(options.Settings, Enum.Parse<LogLevel>(level));
                options.Settings["Logging:LogLevel:Microsoft.AspNetCore.Cors"] = "Trace";
                options.Settings["Logging:LogLevel:Microsoft.AspNetCore.HttpLogging.*"] = "Trace";
            }

            var result = await SinkProbe.RunAsync(options, app => LaterBlockMiddleware.RunAsync(app, marker));

            result.ProviderLogs.ShouldContain(entry => entry.Category == "Microsoft.Hosting.Lifetime", "control: the host logged its start-up");
            result.CategoriesHolding(marker.Forbidden).ShouldBeEmpty("a middleware of a later block copies request data");
            result.ShouldNotContainAny(marker.Forbidden, $"{level}: the middlewares of later blocks");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_SweepControlTheMiddlewaresOfLaterBlocksWriteRequestDataWhenNothingCapsTheirCategories()
    {
        var marker = Marker.New();
        var directory = LaterBlockMiddleware.NewStaticDirectory();
        try
        {
            var options = new ProbeOptions { ServiceDefaults = false, Configure = LaterBlockMiddleware.AddServices, Map = app => LaterBlockMiddleware.Map(app, directory) };
            options.Settings["Logging:LogLevel:Default"] = "Trace";

            var result = await SinkProbe.RunAsync(options, app => LaterBlockMiddleware.RunAsync(app, marker));

            var leaking = result.CategoriesHolding(marker.Forbidden);
            leaking.ShouldContain("Microsoft.AspNetCore.Cors.Infrastructure.CorsService", "the Origin of the caller");
            leaking.ShouldContain("Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware", "the whole request, at Information");
            leaking.ShouldContain("Microsoft.AspNetCore.HttpOverrides.ForwardedHeadersMiddleware", "the proxy chain");
            leaking.ShouldContain("Microsoft.AspNetCore.Rewrite.RewriteMiddleware", "the rewritten URL");
            leaking.ShouldContain("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", "the requested path");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("Production", "Information", false)]
    [InlineData("Production", "Trace", true)]
    [InlineData("Staging", "Trace", true)]
    [InlineData("Development", "Trace", false)]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_WhatAMiddlewareOrAResultExecutorWritesAtWarningWithDataOfTheCallerIsClosedByItsPin(string environment, string level, bool tryToRaiseThePins)
    {
        // V3-PRIV 3 of round 4: the cap of the family is a ceiling at Warning, so what a category writes AT Warning still goes out. Static files ('Range not satisfiable for
        // {Path}') and the executor of MVC object results ('No output formatter was found for content types ...') do it with data of the caller: their pins are at Error.
        // The pins are rules too, so they hold in Development, where the exporters of a developer machine can point at any collector.
        var marker = Marker.New();
        var directory = LaterBlockMiddleware.NewStaticDirectory();
        try
        {
            var options = new ProbeOptions
            {
                Environment = environment,
                AzureMonitor = true,
                Configure = LaterBlockMiddleware.AddServices,
                Map = app => LaterBlockMiddleware.Map(app, directory),
            };
            options.Settings["Logging:LogLevel:Default"] = level;
            if (tryToRaiseThePins)
            {
                RaiseEveryPin(options.Settings, Enum.Parse<LogLevel>(level), wildcards: environment != "Development");
                options.Settings["Logging:LogLevel:Microsoft.AspNetCore.StaticFiles"] = level;
                options.Settings["Logging:LogLevel:Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor"] = level;
                options.Settings["Logging:Console:LogLevel:Microsoft.AspNetCore.StaticFiles"] = level;
            }

            var result = await SinkProbe.RunAsync(options, app => LaterBlockMiddleware.RunWarningTrafficAsync(app, marker));

            result.ProviderLogs.ShouldContain(entry => entry.Category == "Microsoft.Hosting.Lifetime", "control: the host logged its start-up");
            var pinned = FrameworkLoggingPolicy.Pins.Where(pin => pin.MinimumLevel >= LogLevel.Error).Select(pin => pin.Category).ToList();
            result.CategoriesHolding(marker.Forbidden).ShouldNotContain(
                category => pinned.Any(pin => FrameworkLoggingPolicy.Covers(pin, category)),
                "a category with a pin at Error writes data of the caller at Warning");
            if (environment != "Development")
            {
                // Development keeps the categories of the middlewares that nobody pinned at Information on purpose (no decorator there): only the pins are asserted.
                result.CategoriesHolding(marker.Forbidden).ShouldBeEmpty("a category writes data of the caller");
                result.ShouldNotContainAny(marker.Forbidden, $"{environment}/{level}: Warning of the middlewares of later blocks");
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_SweepControlTheWarningsOfAMiddlewareAndAResultExecutorCopyTheDataOfTheCallerWhenNothingPinsThem()
    {
        // The control of the test above, with the level at WARNING (what the family still lets through): on a host without the service defaults both categories
        // write the data of the caller at that level, so only their pins keep it out.
        var marker = Marker.New();
        var directory = LaterBlockMiddleware.NewStaticDirectory();
        try
        {
            var options = new ProbeOptions { ServiceDefaults = false, Configure = LaterBlockMiddleware.AddServices, Map = app => LaterBlockMiddleware.Map(app, directory) };
            options.Settings["Logging:LogLevel:Default"] = "Warning";

            var result = await SinkProbe.RunAsync(options, app => LaterBlockMiddleware.RunWarningTrafficAsync(app, marker));

            result.ProviderLogs.ShouldContain(
                entry => entry.Category == "Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware" && entry.Level == LogLevel.Warning && entry.AllText().Any(text => text.Contains(Marker.Email, StringComparison.OrdinalIgnoreCase)),
                "static files write the path of the caller at Warning");
            result.ProviderLogs.ShouldContain(
                entry => entry.Category == "Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor" && entry.Level == LogLevel.Warning && entry.AllText().Any(text => text.Contains(Marker.Curp, StringComparison.OrdinalIgnoreCase)),
                "the executor of the object result writes the content types it was given at Warning");
            result.Sinks[SinkNames.Console].ShouldContain(Marker.Email, Case.Insensitive, "the real console shows the path of the range");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void SEC_047_EveryRuleThatAPinAddsCarriesTheLevelOfTheLongestPinThatCoversItsCategory()
    {
        // A pin under another one (the executor of MVC object results under the Mvc.Infrastructure pin) keeps its own level in the RULES, whatever the order of the list: a rule for
        // a category that a config rule mentions under the outer pin must not carry the level of the outer pin.
        var options = new LoggerFilterOptions { MinLevel = LogLevel.Trace };
        string[] mentioned =
        [
            "Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor.Specific",
            "microsoft.aspnetcore.mvc.infrastructure.objectresultexecutor",
            "Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.Specific",
            "Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware",
        ];
        foreach (var category in mentioned)
        {
            options.Rules.Add(new LoggerFilterRule(null, category, LogLevel.Trace, null));
            options.Rules.Add(new LoggerFilterRule("Console", category, LogLevel.Trace, null));
        }

        var before = options.Rules.Count;
        FrameworkLoggingPolicy.Apply(options);

        var added = options.Rules.Skip(before).ToList();
        added.ShouldNotBeEmpty();
        foreach (var rule in added)
        {
            var longest = FrameworkLoggingPolicy.Pins
                .Where(pin => FrameworkLoggingPolicy.Covers(pin.Category, rule.CategoryName!))
                .OrderByDescending(pin => pin.Category.Length)
                .First();
            rule.LogLevel.ShouldBe(longest.MinimumLevel, $"rule for {rule.CategoryName} (provider {rule.ProviderName ?? "none"})");
        }

        added.ShouldContain(rule => rule.CategoryName == "Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor.Specific" && rule.LogLevel == LogLevel.Error);
        added.ShouldContain(rule => rule.CategoryName == "Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.Specific" && rule.LogLevel == LogLevel.Warning);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ControlTheSameSyntheticCategoryLogsEveryLevelWhenNothingCapsIt()
    {
        var marker = Marker.New();
        var probe = new ProbeOptions { ServiceDefaults = false };
        probe.Settings["Logging:LogLevel:Default"] = "Trace";

        var result = await SinkProbe.RunAsync(probe, app =>
        {
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Synthetic.FutureMiddleware");
            SyntheticLog.At(logger, LogLevel.Information, $"Information {marker.WorkerId}");
            return Task.CompletedTask;
        });

        result.CategoriesHolding(marker.Forbidden).ShouldContain("Microsoft.AspNetCore.Synthetic.FutureMiddleware");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_TheHostStartUpAndAWarningOfTheFamiliesStillReachEverySink()
    {
        // The policy must not blind the operator: 'Now listening on' (Microsoft.Hosting.Lifetime, which is under no family), the start-up of the host and the
        // Warning of a capped category are the first things read when a deployed host does not come up.
        var result = await SinkProbe.RunAsync(
            new ProbeOptions { AzureMonitor = true, Configure = HostileTraffic.AddClient, Map = HostileTraffic.Map },
            app =>
            {
                SyntheticLog.At(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Server.Kestrel"), LogLevel.Warning, "kestrel-warning-for-the-operator");
                return Task.CompletedTask;
            });

        result.ProviderLogs.ShouldContain(entry => entry.Category == "Microsoft.Hosting.Lifetime" && entry.FormattedMessage.StartsWith("Now listening on:", StringComparison.Ordinal), "Now listening on");
        result.ProviderLogs.ShouldContain(entry => entry.Category == "Microsoft.Hosting.Lifetime" && entry.FormattedMessage.StartsWith("Application started", StringComparison.Ordinal), "Application started");
        result.ProviderLogs.ShouldContain(entry => entry.Category == "Microsoft.AspNetCore.Server.Kestrel" && entry.FormattedMessage == "kestrel-warning-for-the-operator");
        result.Sinks[SinkNames.Console].ShouldContain("Now listening on:", customMessage: "the real console shows where the host listens");
        result.Sinks[SinkNames.Otlp].ShouldContain("Now listening on:", customMessage: "the OTLP exporter carries it too");
        result.Sinks[SinkNames.AzureMonitor].ShouldContain("Now listening on:", customMessage: "and so does Azure Monitor");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_AnAllowedCategoryLogsAtInformationAndNoLowerAndCarriesNoRequestData()
    {
        // DataProtection (the entry of FrameworkLoggingPolicy.Allowed): the key ring of the host. The data that is protected is the planted e-mail.
        var marker = Marker.New();
        var directory = Path.Combine(Path.GetTempPath(), "jornada-dp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var probe = new ProbeOptions
            {
                AzureMonitor = true,
                Configure = builder =>
                {
                    HostileTraffic.AddClient(builder);
                    builder.Services.AddDataProtection().SetApplicationName("Jornada.Tests").PersistKeysToFileSystem(new DirectoryInfo(directory));
                },
                Map = HostileTraffic.Map,
            };
            RaiseEveryPin(probe.Settings);
            var result = await SinkProbe.RunAsync(probe, async app =>
            {
                var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("probe");
                _ = protector.Unprotect(protector.Protect(Marker.Email + Marker.Curp + marker.WorkerId));
                await HostileTraffic.RunAsync(app, marker);
            });

            var underTheEntry = result.ProviderLogs.Where(entry => FrameworkLoggingPolicy.Covers("Microsoft.AspNetCore.DataProtection", entry.Category)).ToList();
            underTheEntry.ShouldContain(entry => entry.Level == LogLevel.Information, "control: the allowed category does log at Information");
            underTheEntry.ShouldAllBe(entry => entry.Level >= LogLevel.Information, "Debug and Trace stay capped");
            result.ShouldNotContainAny(marker.Forbidden, "the allowed category and the rest");

            // Control of the control: without the policy the same category DOES log below Information, so the cap above is the policy's doing.
            var control = new ProbeOptions
            {
                ServiceDefaults = false,
                Configure = builder => builder.Services.AddDataProtection().SetApplicationName("Jornada.Tests").PersistKeysToFileSystem(new DirectoryInfo(directory + "-control")),
            };
            control.Settings["Logging:LogLevel:Default"] = "Trace";
            var uncapped = await SinkProbe.RunAsync(control, app =>
            {
                var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("probe");
                _ = protector.Unprotect(protector.Protect(Marker.Email));
                return Task.CompletedTask;
            });
            uncapped.ProviderLogs.ShouldContain(
                entry => FrameworkLoggingPolicy.Covers("Microsoft.AspNetCore.DataProtection", entry.Category) && entry.Level < LogLevel.Information,
                "control: DataProtection writes Debug/Trace entries when nothing caps it");
        }
        finally
        {
            foreach (var path in new[] { directory, directory + "-control" })
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
        }
    }

    [Theory]
    [InlineData("Polly", LogLevel.None)]
    [InlineData("polly", LogLevel.None)]
    [InlineData("Polly.Core.Telemetry", LogLevel.None)]
    [InlineData("PollyX", null)]
    [InlineData("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning)]
    [InlineData("microsoft.aspnetcore.hosting.diagnostics", LogLevel.Warning)]
    [InlineData("System.Net.Http.HttpClient.probe.ClientHandler", LogLevel.Warning)]
    [InlineData("system.net.http.httpclient.probe.clienthandler", LogLevel.Warning)]
    [InlineData("System.Net.Http.Json", LogLevel.Warning)]
    [InlineData("System.Net.HttpListener", null)]
    [InlineData("Microsoft.AspNetCore", LogLevel.Warning)]
    [InlineData("Microsoft.AspNetCore.Server.Kestrel", LogLevel.Warning)]
    [InlineData("Microsoft.AspNetCore.Mvc.RedirectToRouteResult", LogLevel.Warning)]
    [InlineData("Microsoft.AspNetCore.DataProtection", LogLevel.Information)]
    [InlineData("MICROSOFT.ASPNETCORE.DATAPROTECTION.KeyManagement.XmlKeyManager", LogLevel.Information)]
    [InlineData("Microsoft.AspNetCore.DataProtectionX", LogLevel.Warning)]
    [InlineData("Microsoft.Extensions.Http.DefaultHttpClientFactory", LogLevel.Warning)]
    [InlineData("Microsoft.Extensions.Http.Logging.Internal.HttpClientLogger", LogLevel.None)]
    [InlineData("System.ClientModel", LogLevel.Warning)]
    [InlineData("System.ClientModel.Primitives.MessageLoggingPolicy", LogLevel.Warning)]
    [InlineData("system.clientmodel.internal.pipelinemessagelogger", LogLevel.Warning)]
    [InlineData("System.ClientModelX", null)]
    [InlineData("Microsoft.AspNetCore.StaticFiles.StaticFileMiddleware", LogLevel.Error)]
    [InlineData("Microsoft.AspNetCore.StaticAssets.StaticAssetsInvoker", LogLevel.Error)]
    [InlineData("Microsoft.AspNetCore.StaticFilesX", LogLevel.Warning)]
    [InlineData("Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor", LogLevel.Error)]
    [InlineData("Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker", LogLevel.Warning)]
    [InlineData("Microsoft.AspNetCore.Http.Connections.Internal.HttpConnectionDispatcher", LogLevel.Error)]
    [InlineData("Microsoft.AspNetCore.Authentication.OAuth.OAuthHandler", LogLevel.Error)]
    [InlineData("Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost", LogLevel.None)]
    [InlineData("Microsoft.AspNetCore.Mvc.TagHelpers.Cache.DistributedCacheTagHelperService", LogLevel.None)]
    [InlineData("Microsoft.Hosting.Lifetime", null)]
    [InlineData("Microsoft.Extensions.Hosting.Internal.Host", null)]
    [InlineData("Microsoft.AspNetCoreX", null)]
    [InlineData("Jornada.Modules.Platform.Anything", null)]
    [Trait("TST", "TST-076")]
    public void SEC_047_TheCeilingOfACategoryIsTheLongestEntryThatCoversItIgnoringCase(string category, LogLevel? expected)
    {
        FrameworkLoggingPolicy.CeilingOf(category).ShouldBe(expected);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void SEC_047_ThePolicyIsWellFormedEveryEntryHasItsReasonAndTheExceptionsAreMinimal()
    {
        var all = EveryCeiling.ToList();
        all.Select(entry => entry.Category).Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(all.Count, "no category twice");
        all.ShouldAllBe(entry => entry.Reason.Length > 40, "each entry says what it protects or why it is an exception");

        FrameworkLoggingPolicy.Pins.ShouldAllBe(entry => entry.MinimumLevel == LogLevel.Warning || entry.MinimumLevel == LogLevel.Error || entry.MinimumLevel == LogLevel.None, "a pin is Warning, Error or None (see the remarks of the policy)");
        FrameworkLoggingPolicy.Families.Select(entry => entry.Category).ShouldBe(["Microsoft.AspNetCore", "System.Net.Http", "Microsoft.Extensions.Http", "System.ClientModel"], ignoreOrder: true);

        // Every pin says how it is evidenced, in exactly one place.
        var evidenced = PinsEvidencedByTheHostileTraffic.Concat(PinsEvidencedByTheLaterBlockTraffic).Concat(PinsWithTheirOwnControl).Concat(PinsEvidencedByTheirTemplateOnly).ToList();
        evidenced.Distinct(StringComparer.Ordinal).Count().ShouldBe(evidenced.Count, "a pin is evidenced in one list only");
        evidenced.ShouldBe(FrameworkLoggingPolicy.Pins.Select(pin => pin.Category), ignoreOrder: true, "every pin is in one of the evidence lists, and every entry of the lists is a pin");
        FrameworkLoggingPolicy.Families.ShouldAllBe(entry => entry.MinimumLevel == LogLevel.Warning);

        // An allowed entry lives under a family (otherwise it allows nothing), goes no lower than Information and is as short as it can be.
        FrameworkLoggingPolicy.Allowed.ShouldNotBeEmpty();
        FrameworkLoggingPolicy.Allowed.Count.ShouldBeLessThanOrEqualTo(3, "the list of exceptions is minimal: each one needs its reason and its test");
        foreach (var allowed in FrameworkLoggingPolicy.Allowed)
        {
            allowed.MinimumLevel.ShouldBe(LogLevel.Information, $"{allowed.Category} may go down to Information and no lower");
            FrameworkLoggingPolicy.Families.ShouldContain(family => FrameworkLoggingPolicy.Covers(family.Category, allowed.Category), $"{allowed.Category} is not under a family");
        }

        // Every category of Lifetime and of the host start-up is under no entry: 'Now listening on' keeps logging.
        FrameworkLoggingPolicy.CeilingOf("Microsoft.Hosting.Lifetime").ShouldBeNull();
    }

    [Theory]
    [InlineData(Casing.AsWritten)]
    [InlineData(Casing.Lower)]
    [InlineData(Casing.Upper)]
    [Trait("TST", "TST-076")]
    public void SEC_047_PinnedCategoriesAreCeilingsThatNoKindOfRuleCanLift(Casing casing)
    {
        // The logging system picks, per provider, the rule of the provider if there is one (whatever its category), then the longest
        // category, then the last one, and a category written with a wildcard counts with its raw length and is compared ignoring case.
        // A pin that only added a rule for "no provider" would lose to Logging:Console:LogLevel:Default; a rule 'Polly*' is longer than 'Polly'.
        // The ceiling of the decorator does not depend on any of that (checked here with every spelling, per provider and without).
        foreach (var wildcards in new[] { false, true })
        {
            using var host = Build(wildcards, casing, decorate: true);

            foreach (var entry in EveryCeiling)
            {
                foreach (var category in ProbeCategories(entry.Category))
                {
                    var expected = ExpectedCeiling(category);
                    var logger = host.Factory.CreateLogger(category);
                    foreach (var level in new[] { LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error })
                    {
                        var allowed = expected != LogLevel.None && level >= expected;
                        logger.IsEnabled(level).ShouldBe(allowed, $"{category} at {level} (ceiling {expected}, wildcard rules {wildcards}, {casing})");
                    }
                }
            }

            // Control: an unrelated category is not touched, so the loop above is not "everything is off".
            host.Factory.CreateLogger("Jornada.Unrelated").IsEnabled(LogLevel.Trace).ShouldBeTrue();
            host.Factory.CreateLogger("Microsoft.Hosting.Lifetime").IsEnabled(LogLevel.Information).ShouldBeTrue();
        }
    }

    [Theory]
    // The cases of the review of round 3 (V2-PRIV 3), one rule at a time, with the category it was reproduced on and whether the RULES ALONE lift the pin.
    [InlineData("Polly*", "Polly", false)]
    [InlineData("*Polly", "Polly", true)]
    [InlineData("Po*lly", "Polly", true)]
    [InlineData("polly", "Polly", false)]
    [InlineData("POLLY.*", "Polly.Core", false)]
    [InlineData("Microsoft.AspNetCore.Hosting.Diagnostics*", "Microsoft.AspNetCore.Hosting.Diagnostics", false)]
    [InlineData("*Microsoft.AspNetCore.Hosting.Diagnostics", "Microsoft.AspNetCore.Hosting.Diagnostics", true)]
    [InlineData("Microsoft.AspNetCore.Hosting.Di*agnostics", "Microsoft.AspNetCore.Hosting.Diagnostics", true)]
    [InlineData("*Diagnostics", "Microsoft.AspNetCore.Hosting.Diagnostics", false)]
    [InlineData("Microsoft.AspNetCore.Routing.Matching.DfaMatcher*", "Microsoft.AspNetCore.Routing.Matching.DfaMatcher", false)]
    [InlineData("Microsoft.AspNetCore.Server.Kestrel.Bad*Requests", "Microsoft.AspNetCore.Server.Kestrel.BadRequests", true)]
    [InlineData("Microsoft.AspNetCore.*.BadRequests", "Microsoft.AspNetCore.Server.Kestrel.BadRequests", false)]
    [InlineData("Microsoft.AspNetCore.Http.RequestDelegateFactory*", "Microsoft.AspNetCore.Http.RequestDelegateFactory", false)]
    [InlineData("System.Net.Http.*.ClientHandler", "System.Net.Http.HttpClient.probe.ClientHandler", true)]
    [InlineData("system.net.http.httpclient.probe.clienthandler", "System.Net.Http.HttpClient.probe.ClientHandler", false)]
    [InlineData("Microsoft.AspNetCore.Http.Result*", "Microsoft.AspNetCore.Http.Result.RedirectResult", false)]
    [InlineData("Microsoft.AspNetCore.Http.Result.Redirect*Result", "Microsoft.AspNetCore.Http.Result.RedirectResult", false)]
    [InlineData("*Microsoft.AspNetCore.Http.Result.RedirectResult", "Microsoft.AspNetCore.Http.Result.RedirectResult", true)]
    [InlineData("*RedirectResult", "Microsoft.AspNetCore.Http.Result.RedirectResult", false)]
    [Trait("TST", "TST-076")]
    public void SEC_047_PinnedCategoriesAreCeilingsThatNoKindOfRuleCanLiftEachReviewCaseOnItsOwn(string rule, string category, bool theRulesAloneLiftIt)
    {
        // Control first: without the decorator, the rules alone (what Development/Test have) hold the forms that start with the pinned category or that differ
        // only in capitalization, and lose to the ones whose raw text is longer than the category of the pin and does not start with it ('*suffix' with the whole
        // category as suffix, 'a*b', 'x.*.suffix' of a family); a wildcard SHORTER than the pin loses to the pin's own rule, as the selector prefers the longest.
        using (var rulesOnly = Build(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Information", [$"Logging:LogLevel:{rule}"] = "Trace" }, decorate: false))
        {
            rulesOnly.Factory.CreateLogger(category).IsEnabled(LogLevel.Information).ShouldBe(theRulesAloneLiftIt, $"rule '{rule}' on {category}, rules alone");
        }

        // The ceiling of the logger factory does not depend on rules: nothing lifts it.
        using var decorated = Build(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Information", [$"Logging:LogLevel:{rule}"] = "Trace", [$"Logging:Console:LogLevel:{rule}"] = "Trace" }, decorate: true);
        var logger = decorated.Factory.CreateLogger(category);
        logger.IsEnabled(LogLevel.Trace).ShouldBeFalse($"rule '{rule}' on {category}, with the ceiling");
        logger.IsEnabled(LogLevel.Information).ShouldBeFalse($"rule '{rule}' on {category}, with the ceiling");
        decorated.Factory.CreateLogger("Jornada.Unrelated").IsEnabled(LogLevel.Information).ShouldBeTrue("control: the rule is a real rule and an unrelated category is untouched");
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Test", true)]
    [InlineData("Production", false)]
    [Trait("TST", "TST-076")]
    public void SEC_047_InDevelopmentOnlyThePinsAreRulesAndAWildcardRuleStillLiftsThemAsDocumented(string environment, bool lifted)
    {
        // Development/Test have no decorator (the developer sees the whole exception on the local console on purpose, and the scopes are kept), so there
        // only the pins are enforced, as rules: a wildcard rule and a category nobody pinned are NOT capped. Pinned here as the documented behavior
        // (FrameworkLoggingPolicy remarks): if a wrapper is ever added for these environments, this changes and the remarks with it.
        var builder = TestApp.CreateBuilder(environment, TestApp.KeySettings(TestApp.NewKey(), keyId: 7), new TelemetryCapture());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:*Polly"] = "Trace",
            ["Logging:LogLevel:Microsoft.AspNetCore.Synthetic.FutureMiddleware"] = "Trace",
        });
        using var app = builder.Build();
        var factory = app.Services.GetRequiredService<ILoggerFactory>();

        factory.CreateLogger("Polly").IsEnabled(LogLevel.Information).ShouldBe(lifted, "'*Polly' is a wildcard rule, longer than the pinned category and not starting with it");
        factory.CreateLogger("Microsoft.AspNetCore.Synthetic.FutureMiddleware").IsEnabled(LogLevel.Information).ShouldBe(lifted, "families are enforced by the decorator only");
        factory.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics").IsEnabled(LogLevel.Information).ShouldBeFalse("the pins are rules: they hold in every environment");
    }

    private static IEnumerable<string> ProbeCategories(string category) => [category, $"{category}.Specific", $"{category}.Deeper.Still", category.ToLowerInvariant(), $"{category.ToUpperInvariant()}.SPECIFIC"];

    /// <summary>The ceiling of a category by the plain definition: the longest entry of the policy that names it or a family it belongs to, ignoring case.</summary>
    private static LogLevel ExpectedCeiling(string category) =>
        EveryCeiling
            .Where(entry => category.StartsWith(entry.Category, StringComparison.OrdinalIgnoreCase) && (category.Length == entry.Category.Length || category[entry.Category.Length] == '.'))
            .OrderByDescending(entry => entry.Category.Length)
            .First()
            .MinimumLevel;

    /// <summary>A logging stack built like the host builds it (rules from configuration, the policy as rules, a console provider), with or without the decorator.</summary>
    private sealed class LoggingHost(ServiceProvider inner, ILoggerFactory factory) : IDisposable
    {
        public ILoggerFactory Factory { get; } = factory;

        public void Dispose() => inner.Dispose();
    }

    private static LoggingHost Build(bool wildcards, Casing casing, bool decorate)
    {
        var settings = new Dictionary<string, string?>();
        RaiseEveryPin(settings, wildcards: wildcards, casing: casing);
        return Build(settings, decorate);
    }

    private static LoggingHost Build(Dictionary<string, string?> settings, bool decorate)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.AddConfiguration(configuration.GetSection("Logging"));
            logging.AddProvider(new ConsoleLoggerProvider(new StaticMonitor(new ConsoleLoggerOptions())));
        });
        services.PostConfigure<LoggerFilterOptions>(FrameworkLoggingPolicy.Apply);
        var provider = services.BuildServiceProvider();
        var inner = provider.GetRequiredService<ILoggerFactory>();
        return new LoggingHost(provider, decorate ? new ExceptionRedactingLoggerFactory(inner) : inner);
    }

    private sealed class StaticMonitor(ConsoleLoggerOptions value) : IOptionsMonitor<ConsoleLoggerOptions>
    {
        public ConsoleLoggerOptions CurrentValue => value;

        public ConsoleLoggerOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<ConsoleLoggerOptions, string?> listener) => null;
    }
}
