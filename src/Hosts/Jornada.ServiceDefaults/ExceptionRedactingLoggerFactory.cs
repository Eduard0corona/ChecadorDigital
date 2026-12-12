using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Decorates the host's <see cref="ILoggerFactory"/> so that every exception handed to ANY logger of the process is replaced by its
/// <see cref="RedactedException"/> (type and call stack, no message, no data) before any logging provider sees it: the console, the
/// debug and event-source providers, Application Insights' provider, a provider a later block adds, and the OpenTelemetry one.
/// </summary>
/// <remarks>
/// <para>
/// Why it exists (SEC-047, PRV-002): redaction of classified parameters does not touch the exception of a log call, and the console
/// provider prints it in full (message and stack) without passing through any OpenTelemetry processor. Exception messages
/// routinely embed the data that failed (an e-mail that did not parse, a CURP that broke a constraint). It is active outside
/// Development/Test only: a developer needs the whole exception on the local console. The OpenTelemetry pipeline redacts the
/// exception in every environment (<see cref="LogExceptionRedactingProcessor"/>), so exporters never receive a message either way.
/// </para>
/// <para>
/// Ceilings: the loggers it creates refuse to log below <see cref="FrameworkLoggingPolicy.CeilingOf"/> of their category (the pins, the default cap of the
/// families that handle request data and the short list of allowed exceptions). The level is worked out ONCE per category, when the logger is created, and
/// <see cref="ILogger.IsEnabled"/> and <see cref="ILogger.Log{TState}"/> respect it whatever the rules of the logging system say: a rule written with a
/// wildcard (<c>Polly*</c>, <c>System.Net.Http.*.ClientHandler</c>) is longer than the category of a pin and wins in the rule selector, and the selector
/// compares categories ignoring case, so rules alone cannot hold a ceiling (SEC-047, V2-PRIV 3 of round 3). The rules of <see cref="FrameworkLoggingPolicy.Apply"/>
/// are kept because they are the only layer of Development/Test, where this decorator is not installed (see <see cref="FrameworkLoggingPolicy"/>).
/// </para>
/// <para>
/// Scopes: outside Development/Test <see cref="ILogger.BeginScope{TState}"/> returns a no-op scope, so the state of a scope never reaches
/// a provider. A scope is not redacted anywhere (the framework opens one per request with <c>RequestPath</c>, and an author may put an
/// exception or an e-mail in one), and <c>Logging:Console:FormatterOptions:IncludeScopes=true</c> would print them on every line.
/// OpenTelemetry already runs with <c>IncludeScopes = false</c>. Correlation does not need scopes: the exporters take the trace and span
/// ids of the log record from <see cref="System.Diagnostics.Activity"/>.
/// </para>
/// <para>
/// KNOWN RESIDUES, all reproduced by the privacy review, with the control that is meant to cover each (none of them is covered by this
/// class; the tests of <c>Jornada.ServiceDefaults.Tests</c> say which ones they exercise):
/// </para>
/// <list type="bullet">
/// <item>An exception that ends the process (unhandled in a thread or an <c>async void</c>, <c>Environment.FailFast</c>) is printed by the
/// runtime to stderr with its whole message before any logger can intervene. Control: hosts handle what they start; the platform's
/// stderr capture is restricted and has a retention limit; nothing in code.</item>
/// <item>An exception passed as the <em>state</em> of a log call (<c>ILogger.Log(..., state: ex, ...)</c>) or as an argument of a template
/// (<c>LogError("failed with {Error}", ex)</c>) is formatted by its <c>ToString()</c> inside the message. Control: architecture rule R8 (every
/// parameter that can identify a person is classified or reviewed) for templates and <c>[LoggerMessage]</c>, and its extension to
/// <c>ILogger.Log</c>, <c>BeginScope</c> and <c>LoggerMessage.Define</c>; code review.</item>
/// <item>Text that an author copies out of an exception (<c>"failed: " + ex.Message</c>, <c>ex.ToString()</c> in a parameter) is unclassified text.
/// Control: R8 and code review (AI-01 §4 invariant 9).</item>
/// <item>A third-party provider or library that writes to its own sink and not through <see cref="ILoggerFactory"/> (a static logger, a
/// telemetry client of another vendor, the event-source logging of the Azure SDK). Control: review when the dependency is added (ADR);
/// <c>BannedSymbols.Production.txt</c> bans <c>Console</c>, <c>Debug.Write*</c> and <c>Trace</c> in <c>src/</c>.</item>
/// <item>What happens after the data leaves the process: sampling, retention, IP masking and residency in Azure Monitor, and the documents
/// that Live Metrics can stream when a live session is opened. Verified only on the wire, against a loopback endpoint. Control: workspace
/// configuration (D12) and the Live Metrics decision of the owner.</item>
/// <item>Framework categories OUTSIDE the families of <see cref="FrameworkLoggingPolicy"/> that write request data and were not found by the sweep (EF Core with
/// sensitive data logging, SqlClient, a third-party library). Control: the sweep test and its control, to be repeated when a block adds one
/// of them, the sweep of templates (<c>SEC_047_EveryCategoryOutsideTheFamiliesWithAPlaceholderThatCanHoldDataOfTheCallerIsReviewed</c>, which reads the IL of the
/// dependencies of the hosts and fails on a category that nobody reviewed) and review of the dependency (ADR). The categories of ASP.NET Core, HttpClient, its
/// factory and System.ClientModel (CORS, static files, rewriting, forwarded headers, HTTP logging, MVC, authentication... even those no host uses yet) are capped at
/// Warning by the default policy outside Development/Test. What they write AT Warning or above is NOT capped by the family: the templates of these families that copy
/// data of the caller at that level are pinned (static files, static assets, MVC object results, SignalR connections, remote authentication, Razor components,
/// cache tag helper and the extended HttpClient logging) or reviewed (the headers of an error response of System.ClientModel, which the library redacts) by a sweep of
/// the templates that fails when a version adds one that nobody pinned or reviewed. What that sweep cannot see (the list is in LogTemplateSweepTests, "WHAT THE SWEEP
/// CANNOT SEE"): a template that is not a literal, a message formatted by hand, a library that does not log through ILogger, and the TEXT that a message copies from
/// an exception into a placeholder (<c>{Message}</c>), which the exception redaction does not touch (the reviewed ones are listed with their reason in the test).</item>
/// <item>Development/Test: the decorator is not installed there, so a wildcard rule such as <c>*Polly</c> and every category that is not a pin are NOT capped
/// (the developer sees data on purpose, and scopes are kept); the exporters of a developer machine can then receive it. Control: pinned by
/// <c>SEC_047_InDevelopmentOnlyThePinsAreRulesAndAWildcardRuleStillLiftsThemAsDocumented</c>; the Development row of the sweep finds a category that needs a pin.</item>
/// </list>
/// </remarks>
internal sealed class ExceptionRedactingLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    private readonly ConcurrentDictionary<string, ExceptionRedactingLogger> _loggers = new(StringComparer.Ordinal);

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, static (name, factory) => new ExceptionRedactingLogger(factory.CreateLogger(name), FrameworkLoggingPolicy.CeilingOf(name)), inner);

    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

    public void Dispose()
    {
        // The inner factory is owned and disposed by the container (it is registered under its own key).
        _loggers.Clear();
    }

    /// <summary>A scope that does nothing: what <see cref="ExceptionRedactingLogger"/> returns instead of the scope of a provider.</summary>
    private sealed class NoScope : IDisposable
    {
        public static NoScope Instance { get; } = new();

        public void Dispose()
        {
        }
    }

    /// <param name="inner">The logger of the factory that applies the redaction of classified values.</param>
    /// <param name="ceiling">The lowest level its category may log at (<see cref="LogLevel.None"/> silences it), or <c>null</c> when the policy does not cover it.</param>
    private sealed class ExceptionRedactingLogger(ILogger inner, LogLevel? ceiling) : ILogger
    {
        // The state of a scope is never handed to a provider (see the remarks of the factory).
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => NoScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => AllowedByTheCeiling(logLevel) && inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!AllowedByTheCeiling(logLevel))
            {
                return;
            }

            if (!inner.IsEnabled(logLevel))
            {
                return;
            }

            // The state is passed through untouched (same TState): the redaction of classified values lives in the inner logger.
            inner.Log(logLevel, eventId, state, RedactedException.From(exception), formatter);
        }

        // None as a ceiling silences the category; None as the level of a call is never enabled (the convention of ILogger).
        private bool AllowedByTheCeiling(LogLevel logLevel) =>
            ceiling is not { } minimum || (logLevel != LogLevel.None && logLevel >= minimum);
    }
}
