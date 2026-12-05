using System.Diagnostics.Metrics;
using System.IO.Compression;
using System.Text;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Platform.Anonymizers;

/// <summary>What one run of <see cref="AnonymizerNetworksJob"/> did.</summary>
internal enum AnonymizerNetworksOutcome
{
    /// <summary>The file was read and its ranges replaced the base, in one transaction.</summary>
    Replaced,

    /// <summary>The file was not what it should be (too big, not a file of ip2asn, too few lines or ranges): the base keeps what it had, and the error log and the metric raise the alert.</summary>
    Rejected,
}

/// <summary>
/// <c>AnonymizerNetworksJob</c> (05 §7.6 "base local de ASN de nube/VPN (actualización mensual, sin llamadas externas)", F12; BLK-F1-007 part 7d): once a
/// month it downloads <c>ip2asn-combined.tsv.gz</c> of iptoasn.com, keeps the ranges of the autonomous systems of <see cref="AnonymizerAsns"/> and replaces
/// every row of <c>plat.AnonymizerNetwork</c> with them in one transaction, so a punch reads the old base or the new one, never half of it. The punch path
/// only reads the table (<see cref="SqlAnonymizerNetworks"/>): no punch waits for the Internet.
/// <para>
/// It only talks to <see cref="Origin"/>: its client does not follow redirects, the download and its decompression have a size limit, and a file with fewer
/// lines or ranges than its minimums (a cut or an empty answer) is rejected with an error log and the counter <c>anonymizer.networks.updates</c> with
/// <c>status=rejected</c> (the alert), and the base keeps what it had. A failure of the network or of SQL is an exception, and Hangfire retries the job.
/// </para>
/// </summary>
/// <param name="http">The client of iptoasn.com (<see cref="Origin"/>, no redirects).</param>
/// <param name="connectionString">The connection of the worker (<c>jornada_worker_role</c>: DELETE and INSERT on the table, 060_platform.sql).</param>
/// <param name="logger">The logger.</param>
[PlatformJob]
internal sealed partial class AnonymizerNetworksJob(HttpClient http, SqlConnectionStringSource connectionString, ILogger<AnonymizerNetworksJob> logger)
{
    /// <summary>The only origin the job talks to.</summary>
    public static readonly Uri Origin = new("https://iptoasn.com/");

    /// <summary>The file: every range of the routing table, IPv4 and IPv6, compressed with gzip.</summary>
    public static readonly Uri FileUri = new(Origin, "data/ip2asn-combined.tsv.gz");

    private static readonly Counter<long> Updates = JornadaTelemetry.Meter.CreateCounter<long>(
        "anonymizer.networks.updates", description: "Monthly loads of the local base of the networks of anonymizers, by status (replaced, rejected: the alert).");

    /// <summary>The fewest lines a whole file has (it has more than 400 000); the tests lower it.</summary>
    internal int MinimumLines { get; init; } = 100_000;

    /// <summary>The fewest ranges of the list a whole file gives (it gives tens of thousands); the tests lower it.</summary>
    internal int MinimumRanges { get; init; } = 1_000;

    /// <summary>The most the download may weigh, by its <c>Content-Length</c> or, without one (chunked), by what it gives (the file weighs less than 10 MB); the tests lower it.</summary>
    internal long MaxDownloadSize { get; init; } = 32L * 1024 * 1024;

    /// <summary>The most its decompression may give (the text weighs less than 50 MB); the tests lower it.</summary>
    internal long MaxTextSize { get; init; } = 256L * 1024 * 1024;

    /// <summary>One monthly run (Hangfire passes its own cancellation).</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    public Task RunAsync(CancellationToken cancellationToken) => UpdateAsync(cancellationToken);

    /// <summary>One load of the base, and what it did.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<AnonymizerNetworksOutcome> UpdateAsync(CancellationToken cancellationToken)
    {
        Ip2AsnRead read;
        using (var response = await http.GetAsync(FileUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            // A redirect is not followed: it is an answer other than 200, and an exception.
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxDownloadSize)
            {
                return Reject($"the file weighs more than {MaxDownloadSize} bytes.");
            }

            var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var download = new BoundedReadStream(body, MaxDownloadSize);
                await using (download.ConfigureAwait(false))
                {
                    var text = new BoundedReadStream(new GZipStream(download, CompressionMode.Decompress, leaveOpen: true), MaxTextSize);
                    await using (text.ConfigureAwait(false))
                    {
                        using var reader = new StreamReader(text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
                        read = await Ip2AsnFile.ReadAsync(reader, AnonymizerAsns.Numbers, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            catch (InvalidDataException exception)
            {
                return Reject(exception.Message);
            }
            catch (DecoderFallbackException)
            {
                return Reject("the file is not text in UTF-8.");
            }
        }

        if (read.Lines < MinimumLines)
        {
            return Reject($"the file has {read.Lines} lines, fewer than {MinimumLines}.");
        }

        if (read.Ranges.Count < MinimumRanges)
        {
            return Reject($"the file gives {read.Ranges.Count} ranges of the list, fewer than {MinimumRanges}.");
        }

        await AnonymizerNetworksReader.ReplaceAsync(connectionString.Get(), read.Ranges, cancellationToken).ConfigureAwait(false);
        LogReplaced(logger, read.Ranges.Count, read.Lines);
        Count("replaced");
        return AnonymizerNetworksOutcome.Replaced;
    }

    private static void Count(string status) => Updates.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, status));

    private AnonymizerNetworksOutcome Reject(string reason)
    {
        LogRejected(logger, reason);
        Count("rejected");
        return AnonymizerNetworksOutcome.Rejected;
    }

    [LoggerMessage(EventId = 4331, Level = LogLevel.Information, Message = "The local base of the networks of anonymizers now has {Ranges} ranges, read from {Lines} lines of ip2asn.")]
    private static partial void LogReplaced(ILogger logger, int ranges, int lines);

    [LoggerMessage(
        EventId = 4332,
        Level = LogLevel.Error,
        Message = "The file of ip2asn was rejected and the local base of the networks of anonymizers keeps what it had until a person reviews it (alert): {Reason}")]
    private static partial void LogRejected(ILogger logger, string reason);
}
