using System.Diagnostics.Metrics;
using Jornada.Infrastructure.Jobs;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Infrastructure.TimeZones;

/// <summary>What one run of <see cref="TzdbUpdateJob"/> did.</summary>
public enum TzdbUpdateOutcome
{
    /// <summary>The newest version of NodaTime is the embedded one or is already in the store.</summary>
    UpToDate,

    /// <summary>A newer version passed the suite of the zones of Mexico and is in the store: the instances load it when they restart.</summary>
    Published,

    /// <summary>A newer version did not pass (or the answer of nodatime.org was not what it should be): nothing is stored, and the error log and the metric raise the alert.</summary>
    Rejected,
}

/// <summary>
/// <c>TzdbUpdateJob</c> (05 §9.2 and §12, ADR-015, RNF-010, TST-116): once a week it asks nodatime.org for the newest tzdb that NodaTime publishes, and a newer
/// version than the embedded one that is not in the store yet is downloaded, read and checked with the suite of the zones of Mexico. Only one that passes is
/// stored (<see cref="ITzdbStore"/>), and the instances load it when they restart (<see cref="TzdbStartup"/>); one that fails is rejected with its reasons
/// in an error log and the counter <c>tzdb.update.checks</c> with <c>status=rejected</c> (the alert), and the instances keep the database they use.
/// <para>
/// It only talks to <see cref="Origin"/>: the address that <c>latest.txt</c> gives must be a <c>.nzd</c> under <c>https://nodatime.org/tzdb/</c>, its client does not follow
/// redirects, and both answers have a size limit. A failure of the network or the store is an exception, and Hangfire retries the job.
/// </para>
/// </summary>
/// <param name="http">The client of nodatime.org (<see cref="Origin"/>, no redirects).</param>
/// <param name="store">The store of the versions.</param>
/// <param name="clock">The clock, for the years the suite checks.</param>
/// <param name="logger">The logger.</param>
[PlatformJob]
public sealed partial class TzdbUpdateJob(HttpClient http, ITzdbStore store, IClock clock, ILogger<TzdbUpdateJob> logger)
{
    /// <summary>The only origin the job talks to.</summary>
    public static readonly Uri Origin = new("https://nodatime.org/");

    /// <summary>The address of the file with the address of the newest <c>.nzd</c> (one line).</summary>
    public static readonly Uri LatestUri = new(Origin, "tzdb/latest.txt");

    private const int LatestMaxSize = 1024;

    private static readonly Counter<long> Checks = JornadaTelemetry.Meter.CreateCounter<long>(
        "tzdb.update.checks", description: "Weekly checks of the tzdb of NodaTime, by status (up_to_date, published, rejected: the alert).");

    /// <summary>The suite of the zones of Mexico (the tests replace it to reach the rejection with a real <c>.nzd</c>).</summary>
    internal TzdbSuite Suite { get; init; } = TzdbFiles.Suite;

    /// <summary>The version the instances use when the store has none newer: the one embedded in NodaTime (the tests replace it).</summary>
    internal string EmbeddedVersion { get; init; } = JornadaTzdb.EmbeddedVersion;

    /// <summary>One weekly run (Hangfire passes its own cancellation).</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    public Task RunAsync(CancellationToken cancellationToken) => CheckAsync(cancellationToken);

    /// <summary>One check of the newest version, and what it did.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<TzdbUpdateOutcome> CheckAsync(CancellationToken cancellationToken)
    {
        var latest = await GetAsync(LatestUri, LatestMaxSize, cancellationToken).ConfigureAwait(false);
        if (latest is null)
        {
            return Reject("unknown", [$"latest.txt weighs more than {LatestMaxSize} bytes."]);
        }

        if (!TryParseNzdUri(System.Text.Encoding.UTF8.GetString(latest.Value.Span), out var nzdUri, out var version))
        {
            return Reject("unknown", ["latest.txt does not give the address of a .nzd under https://nodatime.org/tzdb/."]);
        }

        if (TzdbVersions.Compare(version, EmbeddedVersion) <= 0 || await store.ContainsAsync(version, cancellationToken).ConfigureAwait(false))
        {
            LogUpToDate(logger, version, EmbeddedVersion);
            Count("up_to_date");
            return TzdbUpdateOutcome.UpToDate;
        }

        var content = await GetAsync(nzdUri, TzdbFiles.MaxSize, cancellationToken).ConfigureAwait(false);
        if (content is null)
        {
            return Reject(version, [$"the .nzd weighs more than {TzdbFiles.MaxSize} bytes."]);
        }

        var (database, failures) = TzdbFiles.Check(version, content.Value, clock, Suite);
        if (database is null)
        {
            return Reject(version, failures);
        }

        await store.SaveAsync(version, content.Value, cancellationToken).ConfigureAwait(false);
        LogPublished(logger, version);
        Count("published");
        return TzdbUpdateOutcome.Published;
    }

    /// <summary>
    /// The address of a <c>.nzd</c> of nodatime.org and its version, from the text of <c>latest.txt</c>: exactly <c>https://nodatime.org/tzdb/tzdb{version}.nzd</c>,
    /// without port, user, query or fragment.
    /// </summary>
    /// <param name="text">The text of <c>latest.txt</c>.</param>
    /// <param name="uri">The address.</param>
    /// <param name="version">The version of its name.</param>
    internal static bool TryParseNzdUri(string text, out Uri uri, out string version)
    {
        uri = Origin;
        version = string.Empty;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || !string.Equals(parsed.Host, Origin.Host, StringComparison.Ordinal)
            || !parsed.IsDefaultPort
            || parsed.UserInfo.Length != 0
            || parsed.Query.Length != 0
            || parsed.Fragment.Length != 0
            || !parsed.AbsolutePath.StartsWith("/tzdb/", StringComparison.Ordinal)
            || TzdbVersions.FromFileName(parsed.AbsolutePath["/tzdb/".Length..]) is not { } named)
        {
            return false;
        }

        uri = parsed;
        version = named;
        return true;
    }

    private static void Count(string status) => Checks.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, status));

    /// <summary>The body of a GET, or null when it has more than <paramref name="maxSize"/> bytes; an answer other than 200 is an exception (Hangfire retries).</summary>
    private async Task<ReadOnlyMemory<byte>?> GetAsync(Uri uri, int maxSize, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > maxSize)
        {
            return null;
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            try
            {
                return await TzdbFiles.ReadAsync(stream, maxSize, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }
    }

    private TzdbUpdateOutcome Reject(string version, IReadOnlyList<string> failures)
    {
        LogRejected(logger, version, EmbeddedVersion, string.Join(" ", failures));
        Count("rejected");
        return TzdbUpdateOutcome.Rejected;
    }

    [LoggerMessage(EventId = 4301, Level = LogLevel.Information, Message = "The newest tzdb of NodaTime is {Version}; the embedded one is {EmbeddedVersion}: nothing to publish.")]
    private static partial void LogUpToDate(ILogger logger, string version, string embeddedVersion);

    [LoggerMessage(EventId = 4302, Level = LogLevel.Information, Message = "The tzdb {Version} passed the suite of the zones of Mexico and is in the store: the instances load it when they restart.")]
    private static partial void LogPublished(ILogger logger, string version);

    [LoggerMessage(
        EventId = 4303,
        Level = LogLevel.Error,
        Message = "The tzdb {Version} was rejected and nothing was stored; the instances keep {EmbeddedVersion} or the last one published until a person reviews it (alert). {Failures}")]
    private static partial void LogRejected(ILogger logger, string version, string embeddedVersion, string failures);
}
