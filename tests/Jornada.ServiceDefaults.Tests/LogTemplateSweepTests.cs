using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>A placeholder (or several) of the templates of an assembly that was read and is not data of the caller, with the reason.</summary>
/// <param name="Assembly">Simple name of the assembly whose templates carry the placeholders.</param>
/// <param name="Placeholders">The names of the placeholders, as the templates write them.</param>
/// <param name="Reason">What they hold and why it is not data of the caller.</param>
internal sealed record SweepReview(string Assembly, string[] Placeholders, string Reason);

/// <summary>
/// SEC-047 / PRV-002, review findings V3-PRIV 2 and 3 (round 4): the sweep of the log TEMPLATES of the framework and of the dependencies of the hosts. The sweep with a real host
/// (<c>FrameworkLoggingTests</c>) finds what the traffic of the test makes the framework write; this one reads the IL of the assemblies (<see cref="LogTemplateScanner"/>) and
/// lists what they CAN write: every template of every level with its placeholders. A placeholder whose name can hold data of the caller (a path, a URI, an origin, a host, a
/// range, content types, an address, a user name, a header, a cookie, a message that was copied from an exception...) must have a pin whose ceiling is above the level
/// of the template, or be reviewed here with the reason. A version of ASP.NET Core or of a library that adds a template of that kind fails these tests: nobody had read it.
/// </summary>
/// <remarks>
/// WHAT THE SWEEP CANNOT SEE (declared):
/// <list type="bullet">
/// <item>A template that is not a literal in the position of the template (built at run time, read from a field or a resource, chosen by a conditional expression), and a
/// <c>{OriginalFormat}</c> tag that is not built from two literals in a row: the template is not listed.</item>
/// <item>A message that the framework formats by hand (the access log of <c>Hosting.Diagnostics</c> is one: pinned by the sweep with a real host), and a library that writes to an
/// <c>EventSource</c> or its own abstraction instead of <see cref="ILogger"/>.</item>
/// <item>A level that is not a constant (a variable, a field, a call, a state type that is generic): the scanner reports <c>Unknown</c> and the sweep counts it as <c>Critical</c>,
/// so only a pin <c>None</c> or a review covers it.</item>
/// <item>The category is approximated by the namespace and the outermost type of the call site; a logger created with another name is judged by the name of its code.</item>
/// <item>What a placeholder holds at run time: the review reads the name and the code that fills it (the reason says what it is); a placeholder whose name does not look like
/// data of the caller is not listed at all.</item>
/// </list>
/// </remarks>
public sealed class LogTemplateSweepTests
{
    // The names that can hold data of the caller (case-insensitive), and 'Ip' as a word of a name (case-sensitive, so that 'Description' is not an IP).
    private static readonly Regex CallerDataName = new(
        "path|uri|url|origin|host|range|content|accept|address|user|header|query|cookie|key|message|value|name|element|endpoint|view|file|directory|text|body|subject|claim|token|email|phone|description",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly Regex IpName = new("(?:^|[a-z])(?:Ip|IP|ip)(?:$|[A-Z])", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>Every template that ASP.NET Core and the HttpClient factory can write (the assemblies of the shared framework), once per run.</summary>
    private static readonly Lazy<IReadOnlyList<LogTemplate>> AspNetCore = new(() =>
        LogTemplateScanner.ScanDirectory(SharedFrameworkDirectory(), "Microsoft.AspNetCore.", "Microsoft.Extensions.Http"));

    /// <summary>Every template of the rest: the assemblies of the shared framework that are not ASP.NET Core, and the dependencies of the hosts that arrive as packages.</summary>
    private static readonly Lazy<IReadOnlyList<LogTemplate>> Others = new(() =>
        [
            .. LogTemplateScanner.ScanDirectory(SharedFrameworkDirectory()).Where(template => !template.Assembly.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal)),
            .. LogTemplateScanner.ScanDirectory(AppContext.BaseDirectory).Where(template => !template.Assembly.StartsWith("Jornada.", StringComparison.Ordinal)),
        ]);

    /// <summary>
    /// What was read in the placeholders of ASP.NET Core that look like data of the caller, below the pins, and why none of it is (round 4). Each entry is verified against the
    /// templates of the framework in the test below: a review of something that no template has any more fails, so the list does not outlive what it explains.
    /// </summary>
    internal static readonly IReadOnlyList<SweepReview> AspNetCoreReviews =
    [
        new("Microsoft.AspNetCore.Antiforgery", ["CookieName", "FormFieldName", "HeaderName"], "The names of the antiforgery cookie, form field and header: set in the options of the host, never taken from a request."),
        new("Microsoft.AspNetCore.Antiforgery", ["Message"], "The message of the antiforgery validation exception: a fixed text of the framework ('The required antiforgery cookie ... is not present'), not a value of the request."),
        new("Microsoft.AspNetCore.DataProtection", ["Element", "FileName", "FullName", "KeyId", "MethodName", "Name", "Path", "RegistryKeyName", "RevocationElement", "ValueName", "path"], "The key ring of the host: key ids, file names of the repository, registry names and the XML elements of the key ring. Request data never reaches the key ring; the category is the allowed one of the policy (Information). The XML element of a key that failed to process is the open question of the block note."),
        new("Microsoft.AspNetCore.Hosting", ["urls"], "The URLS setting of the host ('Overriding HTTP_PORTS ... Binding to values defined by URLS'): configuration."),
        new("Microsoft.AspNetCore.Http", ["name"], "The name of a cookie that the application sets ('The cookie '{name}' has set 'SameSite=None' and must also set 'Secure''): chosen in code."),
        new("Microsoft.AspNetCore.Mvc.RazorPages", ["FilePath"], "A page file of the application that does not follow the folder convention of areas: a path of the source of the application."),
        new("Microsoft.AspNetCore.Mvc.ViewFeatures", ["CookieName", "PartialViewName", "SearchedViewLocations", "ViewName"], "The names of views and of the TempData cookie that the code of the application asks for, and the folders searched: chosen in code (the platform has no Razor views)."),
        new("Microsoft.AspNetCore.Server.HttpSys", ["ServerAddresses", "Value"], "The addresses of the configuration of the server and an internal state value: HTTP.sys is not the server of the platform (Kestrel is)."),
        new("Microsoft.AspNetCore.Server.IIS", ["ClassName", "MethodName"], "Names of the code of the IIS integration, in the message of an unexpected exception: IIS is not the server of the platform."),
        new("Microsoft.AspNetCore.Server.Kestrel.Core", ["CertificateFilePath", "CertificateKeyFilePath", "Directory", "Path", "url", "Endpoint"], "The certificate files and the endpoints of the configuration of the host ('The certificate file at ... can not be found', 'Unable to bind to ... on config reload'): configuration, not request data."),
        new("Microsoft.AspNetCore.Server.Kestrel.Core", ["Message"], "The first-run message of the development certificate ('DeveloperCertificateFirstRun'), written by Kestrel itself."),
        new("Microsoft.AspNetCore.Session", ["sessionKey"], "The identifier of a session ('Session cache read exception, Key:{sessionKey}'): opaque, and built only after the data protection of the session cookie validated it. The platform has no server-side session."),
        new("Microsoft.AspNetCore.StaticAssets", ["Path"], "The static asset of the application that the Development-only runtime handler did not find in the manifest ('The static asset '{Path}' was not found in the built time manifest'): a path of the application, only in Development."),
        new("Microsoft.Extensions.Http", ["ClientName"], "The name of a named client in the code of the host ('HttpMessageHandler.Dispose() threw ... for client '{ClientName}''): chosen in code."),
    ];

    /// <summary>What was read in the placeholders of the categories OUTSIDE every family and pin that look like data of the caller, and why none of it is.</summary>
    internal static readonly IReadOnlyList<SweepReview> OutsideTheFamiliesReviews =
    [
        new("Microsoft.Extensions.Diagnostics.HealthChecks", ["HealthCheckName", "HealthCheckDescription"], "The name of a health check, chosen in code, and the description of its result: RedactingHealthChecks wraps every registration and drops the description, the data and the message of the exception (HealthEndpointsTests)."),
        new("Microsoft.Extensions.Hosting", ["ContentRoot", "EnvName"], "The content root and the environment name of the host that ConsoleLifetime prints at start-up (Information): configuration."),
        new("Microsoft.Extensions.Localization", ["Key"], "The resource key that a localizer did not find (Debug): a key in the code of the application."),

        // Under a family, at or above its ceiling (Warning), so they reach every sink.
        new("Microsoft.Extensions.Http", ["ClientName"], "The name of a named client in the code of the host ('HttpMessageHandler.Dispose() threw ... for client: '{ClientName}'', Error), in the copy of Microsoft.Extensions.Http that arrives as a package: chosen in code."),
        new("System.ClientModel", ["headers"], "The headers of an error response that a client received ('Error response [...] {status} {reasonPhrase} ...\n{headers}', Warning): the library writes the value only of the headers of ClientLoggingOptions.AllowedHeaderNames and REDACTED for the rest (ClientModelLoggingTests plants a Location and a header with data of a person in an error response and finds them in no sink). A block that adds a header name to that list reviews this entry."),
    ];

    private static string SharedFrameworkDirectory() => Path.GetDirectoryName(typeof(WebApplication).Assembly.Location)!;

    private static string CategoryOf(LogTemplate template) =>
        template.Category.StartsWith("Microsoft.Extensions.Logging", StringComparison.Ordinal) ? template.Assembly : template.Category; // a helper class shared by many assemblies

    /// <summary>The level of a template; one that the scanner could not read counts as <c>Critical</c>, the most conservative: no cap of a family hides it, only a pin <c>None</c>.</summary>
    private static LogLevel LevelOf(LogTemplate template) => template.Level == "Unknown" ? LogLevel.Critical : Enum.Parse<LogLevel>(template.Level);

    /// <summary>Whether the policy keeps the template quiet: an entry covers its category with a ceiling above its level (or <c>None</c>). The same criterion for every sweep.</summary>
    private static bool IsHiddenByThePolicy(LogTemplate template) =>
        FrameworkLoggingPolicy.CeilingOf(CategoryOf(template)) is { } minimum && (minimum == LogLevel.None || minimum > LevelOf(template));

    private static IEnumerable<string> CallerDataPlaceholders(LogTemplate template) =>
        template.Placeholders.Where(name => CallerDataName.IsMatch(name) || IpName.IsMatch(name)).Distinct(StringComparer.Ordinal);

    private static bool IsReviewed(IReadOnlyList<SweepReview> reviews, string assembly, string placeholder) =>
        reviews.Any(review => review.Assembly == assembly && review.Placeholders.Contains(placeholder, StringComparer.Ordinal));

    [Fact]
    [Trait("TST", "TST-076")]
    public void SEC_047_TheScannerReadsTheLevelAndTheTemplateOfWhatAnAssemblyCanLog()
    {
        // The control of the sweep: the ways that the framework and the libraries write a message, in this very test assembly (ScannerProbe), and the templates that the pins rely on.
        var probe = LogTemplateScanner.Scan(typeof(ScannerProbe).Assembly.Location).Where(template => template.Template.StartsWith("scanner probe", StringComparison.Ordinal)).ToList();
        probe.Select(template => (template.Level, template.Template))
            .OrderBy(pair => pair.Level, StringComparer.Ordinal)
            .ThenBy(pair => pair.Template, StringComparer.Ordinal)
            .ToList()
            .ShouldBe(
            [
                ("Critical", "scanner probe by extension {Text}"),
                ("Debug", "scanner probe in a try {Text}"),
                ("Debug", "scanner probe of the extended generator {A} {B} {C} {D} {E} {F} {G}"),
                ("Error", "scanner probe by Log with a level {Text}"),
                ("Error", "scanner probe in a handler {Text}"),
                ("Error", "scanner probe with a static event id {Text}"),
                ("Information", "scanner probe with a literal argument {Method} {Path}"),
                ("Information", "scanner probe with a name {Text}"),
                ("Unknown", "scanner probe by Log with a variable level {Text}"),
                ("Warning", "scanner probe of the built-in generator {A} {B} {C} {D} {E} {F} {G}"),
                ("Warning", "scanner probe with a conditional argument {Text}"),
                ("Warning", "scanner probe with an event id {Text}"),
                ("Warning", "scanner probe with an implicit event id {Text}"),
                ("Warning", "scanner probe with five boxed arguments {Method} {Path} {Host} {Port} {Elapsed}"),
            ],
            "the level and the template of LoggerMessage.Define (event id built in place, read from a field, converted from an int), of LoggerExtensions (many arguments, a literal or "
            + "conditional argument, a handler, the level as an argument) and of the {OriginalFormat} tag of both generators of [LoggerMessage] are read from the IL; a level that is a "
            + "variable is Unknown");
        probe.ShouldNotContain(template => template.Template == "GET" || template.Template == "short", "a literal argument is never taken for the template");

        var templates = AspNetCore.Value;
        templates.Count.ShouldBeGreaterThan(500, "the sweep reads the whole shared framework");
        foreach (var level in new[] { "Trace", "Debug", "Information", "Warning", "Error", "Critical" })
        {
            templates.ShouldContain(template => template.Level == level, $"no template at {level}");
        }

        templates.ShouldContain(template => template.Template == "Range not satisfiable for {Path}" && template.Level == "Warning");

        // Read through a state type: the access log (Hosting passes the state as 'object' to ILogger.Log), the binders of MVC (a state struct of the built-in generator, nested in a generic class).
        templates.ShouldContain(template => template.Template.StartsWith("Request starting {Protocol} {Method}", StringComparison.Ordinal) && template.Level == "Information"
            && template.Category == "Microsoft.AspNetCore.Hosting.HostingApplicationDiagnostics");
        templates.ShouldContain(template => template.Template.StartsWith("Attempting to bind model with name '{ModelName}'", StringComparison.Ordinal) && template.Level == "Debug");
        templates.ShouldContain(template => template.Template.StartsWith("Sending HTTP request {HttpMethod} {Uri}", StringComparison.Ordinal) && template.Level == "Information");
        templates.Count(template => template.Level == "Unknown").ShouldBeLessThan(templates.Count / 100, "the scanner reads the level of almost every template (and the sweep counts the rest as Critical)");

        // The review of round 4 listed 'Unknown proxy: {RemoteIpAndPort}' and 'Unparsable IP: {IpAndPortText}' of the forwarded headers middleware as Warning: in this framework they are
        // Debug, which the cap of the family hides (a version that raises them makes the sweep below ask for a pin, because both placeholders hold an IP).
        templates.ShouldContain(template => template.Template == "Unknown proxy: {RemoteIpAndPort}" && template.Level == "Debug");
        templates.ShouldContain(template => template.Template == "Unparsable IP: {IpAndPortText}" && template.Level == "Debug");
        new LogTemplate("a", "b", "Warning", "x {A} {B:N2} {{literal}} {@C} {url.path}", "m").Placeholders.ShouldBe(["A", "B", "C", "url.path"]);
    }

    [Theory]
    [InlineData("Path", true)]
    [InlineData("WebRootPath", true)]
    [InlineData("Uri", true)]
    [InlineData("URI", true)]
    [InlineData("requestedUrl", true)]
    [InlineData("origin", true)]
    [InlineData("Host", true)]
    [InlineData("Range", true)]
    [InlineData("ContentTypes", true)]
    [InlineData("AcceptHeader", true)]
    [InlineData("IpAndPortText", true)]
    [InlineData("RemoteIpAndPort", true)]
    [InlineData("PreviousUserName", true)]
    [InlineData("CorrelationCookieValue", true)]
    [InlineData("Message", true)]
    [InlineData("HealthCheckDescription", true)]
    [InlineData("url.path", true)]
    [InlineData("server.address", true)]
    [InlineData("http.request.method", false)]
    [InlineData("ElapsedMilliseconds", false)]
    [InlineData("StatusCode", false)]
    [InlineData("ConnectionId", false)]
    [InlineData("Type", false)]
    [InlineData("Count", false)]
    [InlineData("Duration", false)]
    [Trait("TST", "TST-076")]
    public void SEC_047_TheSweepRecognizesTheNamesThatCanHoldDataOfTheCaller(string placeholder, bool looksLikeData)
    {
        (CallerDataName.IsMatch(placeholder) || IpName.IsMatch(placeholder)).ShouldBe(looksLikeData, placeholder);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void SEC_047_EveryWarningOrErrorTemplateThatCopiesDataOfTheCallerIsPinnedOrReviewed()
    {
        // A template at Warning, Error or Critical is NOT hidden by the cap of its family (Warning): only a pin above its level (or None) hides it. A template whose level the scanner
        // could not read counts as Critical (LevelOf), so only a pin None or a review covers it. What is neither pinned nor reviewed is listed with the template that carries it.
        var unreviewed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var template in AspNetCore.Value.Where(template => LevelOf(template) >= LogLevel.Information && !IsHiddenByThePolicy(template)))
        {
            foreach (var placeholder in CallerDataPlaceholders(template).Where(placeholder => !IsReviewed(AspNetCoreReviews, template.Assembly, placeholder)))
            {
                unreviewed.Add($"{template.Assembly} | {CategoryOf(template)} | {template.Level} | {{{placeholder}}} in '{template.Template}'");
            }
        }

        unreviewed.ShouldBeEmpty(
            "a template of ASP.NET Core copies a placeholder that can hold data of the caller at a level that no pin hides: read it, then pin its category (FrameworkLoggingPolicy.Pins, with the reason) or "
            + "review the placeholder (AspNetCoreReviews, with the reason)");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void SEC_047_EveryReviewOfTheSweepIsAboutAPlaceholderThatSomeTemplateStillHasAndStatesItsReason()
    {
        foreach (var (reviews, templates, scope) in new[]
                 {
                     (AspNetCoreReviews, AspNetCore.Value, "ASP.NET Core"),
                     (OutsideTheFamiliesReviews, Others.Value, "the rest"),
                 })
        {
            reviews.ShouldAllBe(review => review.Reason.Length > 40, $"{scope}: each review says what the placeholder holds");
            reviews.SelectMany(review => review.Placeholders.Select(placeholder => (review.Assembly, placeholder))).Distinct().Count()
                .ShouldBe(reviews.Sum(review => review.Placeholders.Length), $"{scope}: no placeholder is reviewed twice");

            foreach (var review in reviews)
            {
                foreach (var placeholder in review.Placeholders)
                {
                    templates.ShouldContain(
                        template => template.Assembly == review.Assembly && template.Placeholders.Contains(placeholder, StringComparer.Ordinal),
                        $"{scope}: no template of {review.Assembly} has {{{placeholder}}} any more: the review explains nothing, remove it");
                }
            }
        }
    }

    /// <summary>What the sweep of the rest lists: every placeholder that can hold data of the caller, of a template that the policy does not hide, that <paramref name="reviews"/> does not cover.</summary>
    private static SortedSet<string> UnreviewedOutsideTheFamilies(IReadOnlyList<SweepReview> reviews)
    {
        var unreviewed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var template in Others.Value.Where(template => !IsHiddenByThePolicy(template)))
        {
            foreach (var placeholder in CallerDataPlaceholders(template).Where(placeholder => !IsReviewed(reviews, template.Assembly, placeholder)))
            {
                unreviewed.Add($"{template.Assembly} | {CategoryOf(template)} | {template.Level} | {{{placeholder}}} in '{template.Template}'");
            }
        }

        return unreviewed;
    }

    [Theory]
    [InlineData("Microsoft.AspNetCore.Routing.Anything", "Information", true)] // under the family (Warning)
    [InlineData("Microsoft.AspNetCore.Routing.Anything", "Warning", false)]
    [InlineData("Microsoft.AspNetCore.Routing.Anything", "Unknown", false)] // a level that was not read is Critical, not Information
    [InlineData("Microsoft.AspNetCore.StaticFiles.Anything", "Warning", true)] // a pin at Error
    [InlineData("Microsoft.AspNetCore.StaticFiles.Anything", "Unknown", false)]
    [InlineData("Polly.Anything", "Critical", true)] // a pin None
    [InlineData("Polly.Anything", "Unknown", true)]
    [InlineData("System.ClientModel.Anything", "Warning", false)] // the ceiling of a family lets its own level through
    [InlineData("Jornada.Tests.NoEntry", "Trace", false)] // no entry: every level
    [Trait("TST", "TST-076")]
    public void SEC_047_EverySweepHidesATemplateOnlyBelowTheCeilingOfItsCategoryAndALevelThatWasNotReadOnlyBehindAPinNone(string category, string level, bool hidden)
    {
        IsHiddenByThePolicy(new LogTemplate("Synthetic", category, level, "x {Path}", "m")).ShouldBe(hidden, $"{level} under {category}");
    }

    public static TheoryData<string, string, string, string> PinEvidence => new()
    {
        { "Microsoft.AspNetCore.StaticFiles", "Warning", "Range not satisfiable for {Path}", "Microsoft.AspNetCore.StaticFiles" },
        { "Microsoft.AspNetCore.StaticAssets", "Warning", "Range not satisfiable for {Path}", "Microsoft.AspNetCore.StaticAssets" },
        { "Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor", "Warning", "No output formatter was found for content types '{ContentTypes}'", "Microsoft.AspNetCore.Mvc.Infrastructure.ObjectResultExecutor" },
        { "Microsoft.AspNetCore.Http.Connections", "Warning", "The name of the user changed from '{PreviousUserName}' to '{CurrentUserName}'", "Microsoft.AspNetCore.Http.Connections" },
        { "Microsoft.AspNetCore.Authentication", "Warning", "did not match the expected value '{CorrelationCookieValue}'", "Microsoft.AspNetCore.Authentication" },
        { "Microsoft.AspNetCore.Components", "Error", "Location change to '{URI}' in circuit '{CircuitId}' failed", "Microsoft.AspNetCore.Components" },
        { "Microsoft.AspNetCore.Components", "Warning", "Unhandled exception rendering component: {Message}", "Microsoft.AspNetCore.Components" },
        { "Microsoft.AspNetCore.Mvc.TagHelpers", "Error", "Couldn't deserialize cached value for key {Key}", "Microsoft.AspNetCore.Mvc.TagHelpers" },
    };

    [Theory]
    [MemberData(nameof(PinEvidence))]
    [Trait("TST", "TST-076")]
    public void SEC_047_EveryPinOfRound4IsEvidencedByATemplateOfTheFrameworkThatItHides(string pin, string level, string templateText, string categoryPrefix)
    {
        // The reason of the pin quotes a template: that template exists at that level in the framework that this build uses, and the pin is above its level.
        var found = AspNetCore.Value.Where(template =>
            template.Level == level
            && template.Template.Contains(templateText, StringComparison.Ordinal)
            && FrameworkLoggingPolicy.Covers(categoryPrefix, CategoryOf(template))).ToList();
        found.ShouldNotBeEmpty($"no template '{templateText}' at {level} under {categoryPrefix}: the pin has no evidence any more, re-read it");

        var entry = FrameworkLoggingPolicy.Pins.Single(candidate => candidate.Category == pin);
        var templateLevel = Enum.Parse<LogLevel>(level);
        (entry.MinimumLevel == LogLevel.None || entry.MinimumLevel > templateLevel).ShouldBeTrue($"the pin {pin} (ceiling {entry.MinimumLevel}) does not hide a message at {level}");
        found.ForEach(template => FrameworkLoggingPolicy.CeilingOf(CategoryOf(template)).ShouldBe(entry.MinimumLevel, $"{CategoryOf(template)} is not under the pin {pin}"));
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public void SEC_047_EveryCategoryOutsideTheFamiliesWithAPlaceholderThatCanHoldDataOfTheCallerIsReviewed()
    {
        // V3-PRIV 2 of round 4: the libraries of the dependency graph of the hosts (Azure.Core, the Azure Monitor distro, OpenTelemetry, MSAL, System.ClientModel, Polly, service
        // discovery...) and the rest of the shared framework. A category under no entry of the policy logs at every level, so ANY template with such a placeholder needs a review
        // (System.ClientModel was the one that did not: it is a family now). A category under a family or a pin is skipped only for the templates below its ceiling, the criterion
        // of the sweep of ASP.NET Core: what a family lets through at Warning is read here too, and so is an assembly of ASP.NET Core that arrives as a package. Most of these
        // libraries write to an EventSource and not to ILogger: the scan shows it.
        var unreviewed = UnreviewedOutsideTheFamilies(OutsideTheFamiliesReviews);

        unreviewed.ShouldBeEmpty(
            "a library writes a placeholder that can hold data of the caller from a category that no policy entry covers: read it, then add its category as a family or a pin (FrameworkLoggingPolicy) or review "
            + "the placeholder (OutsideTheFamiliesReviews, with the reason)");

        // Control: the scan reaches the libraries of the graph and sees System.ClientModel, which only the family keeps quiet.
        Others.Value.ShouldContain(template => template.Assembly == "System.ClientModel" && template.Template.StartsWith("Request [{requestId}] {method} {uri}", StringComparison.Ordinal));
        Others.Value.Where(template => template.Assembly == "System.ClientModel").ShouldAllBe(template => FrameworkLoggingPolicy.CeilingOf(CategoryOf(template)) == LogLevel.Warning);
        Others.Value.ShouldContain(template => template.Assembly == "Polly.Extensions" && FrameworkLoggingPolicy.CeilingOf(CategoryOf(template)) == LogLevel.None);

        // Control of the criterion: under the family of System.ClientModel (Warning) the error response is at Warning, so without its review the sweep lists it.
        UnreviewedOutsideTheFamilies([.. OutsideTheFamiliesReviews.Where(review => review.Assembly != "System.ClientModel")])
            .ShouldContain(entry => entry.StartsWith("System.ClientModel |", StringComparison.Ordinal) && entry.Contains("{headers}", StringComparison.Ordinal), "a family does not hide what it lets through");

        // The extended HttpClient logging (the generator of Microsoft.Extensions.Telemetry, dotted placeholders, a level chosen at run time) is read, and only its pin hides it.
        var extended = Others.Value.Where(template => template.Assembly == "Microsoft.Extensions.Http.Diagnostics" && template.Placeholders.Contains("url.path")).ToList();
        extended.ShouldContain(template => template.Level == "Error");
        extended.ShouldContain(template => template.Level == "Unknown" && template.Template == "{http.request.method} {server.address}/{url.path}");
        extended.ShouldAllBe(template => FrameworkLoggingPolicy.CeilingOf(CategoryOf(template)) == LogLevel.None);
    }
}
