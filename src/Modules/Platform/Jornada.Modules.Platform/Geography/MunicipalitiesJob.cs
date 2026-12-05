using System.Diagnostics.Metrics;
using System.Globalization;
using System.IO.Compression;
using Jornada.Infrastructure.Basemaps;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Platform.Anonymizers;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Platform.Geography;

/// <summary>What one run of <see cref="MunicipalitiesJob"/> did.</summary>
internal enum MunicipalitiesOutcome
{
    /// <summary>The file was read and its municipalities replaced the base, in one transaction.</summary>
    Replaced,

    /// <summary>
    /// The file was not what it should be (too big, not GeoJSON of municipalities, too few municipalities or states, a boundary SQL Server refuses): the
    /// base keeps what it had, and the error log and the metric raise the alert.
    /// </summary>
    Rejected,

    /// <summary>Operation has not published the file yet: the base keeps what it had (empty in the first deployment), with a warning.</summary>
    Missing,
}

/// <summary>
/// <c>MunicipalitiesJob</c> (05 §7.2 "geocodificación inversa local contra polígonos de municipios del Marco Geoestadístico", BLK-F1-010 part 10c-3): once
/// a month it reads the boundaries of the municipalities that operation publishes in the container <c>basemaps</c> (<see cref="BlobName"/>: GeoJSON Text
/// Sequences in EPSG:4326, compressed with gzip; docs/operations/marco-geoestadistico.md) and replaces every row of <c>plat.Municipality</c> with them in
/// one transaction. The locator only reads the table (<c>SqlMunicipalityLocator</c>): no coordinate leaves the database, and nothing here talks to INEGI.
/// <para>
/// The download and its decompression have a size limit, and the municipalities go to SQL Server as they are read, so the memory holds one line at a time.
/// A file with fewer municipalities or states than its minimums (a cut, a single state), a line that is not a municipality, or a boundary that SQL Server
/// refuses is rejected with an error log and the counter <c>municipalities.updates</c> with <c>status=rejected</c> (the alert), and the base keeps what it
/// had. A failure of Blob Storage or of SQL is an exception, and Hangfire retries the job.
/// </para>
/// </summary>
/// <param name="basemaps">The base maps of operation (<c>Basemaps:ContainerUri</c>).</param>
/// <param name="connectionString">The connection of the worker (<c>jornada_worker_role</c>: DELETE and INSERT on the table, 060_platform.sql).</param>
/// <param name="logger">The logger.</param>
[PlatformJob]
internal sealed partial class MunicipalitiesJob(IBasemapStore basemaps, SqlConnectionStringSource connectionString, ILogger<MunicipalitiesJob> logger)
{
    /// <summary>The blob of the container <c>basemaps</c> with the municipalities.</summary>
    public const string BlobName = "inegi/municipios.geojsons.gz";

    private static readonly Counter<long> Updates = JornadaTelemetry.Meter.CreateCounter<long>(
        "municipalities.updates", description: "Monthly loads of the municipalities of the Marco Geoestadístico, by status (replaced, rejected: the alert, missing).");

    /// <summary>The fewest municipalities a whole file has (Mexico has more than 2,470); the tests lower it.</summary>
    internal int MinimumMunicipalities { get; init; } = 2_400;

    /// <summary>The fewest states a whole file covers (all 32); the tests lower it.</summary>
    internal int MinimumStates { get; init; } = 32;

    /// <summary>The most the blob may weigh (the guide leaves it at tens of megabytes); the tests lower it.</summary>
    internal long MaxDownloadSize { get; init; } = 512L * 1024 * 1024;

    /// <summary>The most its decompression may give (the full resolution of INEGI gives about a gigabyte); the tests lower it.</summary>
    internal long MaxTextSize { get; init; } = 4L * 1024 * 1024 * 1024;

    /// <summary>The most one line may weigh (<see cref="MunicipalityFile.MaxLineBytes"/>); the tests lower it.</summary>
    internal int MaxLineBytes { get; init; } = MunicipalityFile.MaxLineBytes;

    /// <summary>The municipalities of each copy to the temporary table.</summary>
    internal int BatchSize { get; init; } = 100;

    /// <summary>One monthly run (Hangfire passes its own cancellation).</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    public Task RunAsync(CancellationToken cancellationToken) => UpdateAsync(cancellationToken);

    /// <summary>One load of the base, and what it did.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    internal async Task<MunicipalitiesOutcome> UpdateAsync(CancellationToken cancellationToken)
    {
        var file = await basemaps.OpenAsync(BlobName, cancellationToken).ConfigureAwait(false);
        if (file is null)
        {
            LogMissing(logger);
            Count("missing");
            return MunicipalitiesOutcome.Missing;
        }

        await using (file.ConfigureAwait(false))
        {
            if (file.Length > MaxDownloadSize)
            {
                return Reject(string.Create(CultureInfo.InvariantCulture, $"the file weighs more than {MaxDownloadSize} bytes."));
            }

            var load = await MunicipalityLoadReader.BeginAsync(connectionString.Get(), cancellationToken).ConfigureAwait(false);
            await using (load.ConfigureAwait(false))
            {
                var municipalities = 0;
                var states = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    var download = new BoundedReadStream(file.Content, MaxDownloadSize);
                    await using (download.ConfigureAwait(false))
                    {
                        var text = new BoundedReadStream(new GZipStream(download, CompressionMode.Decompress, leaveOpen: true), MaxTextSize);
                        await using (text.ConfigureAwait(false))
                        {
                            var batch = new List<MunicipalityRow>(BatchSize);
                            await foreach (var row in MunicipalityFile.ReadAsync(text, MaxLineBytes, cancellationToken).ConfigureAwait(false))
                            {
                                batch.Add(row);
                                municipalities++;
                                states.Add(row.StateCode);
                                if (batch.Count == BatchSize)
                                {
                                    await load.AddAsync(batch, cancellationToken).ConfigureAwait(false);
                                    batch.Clear();
                                }
                            }

                            if (batch.Count > 0)
                            {
                                await load.AddAsync(batch, cancellationToken).ConfigureAwait(false);
                            }
                        }
                    }
                }
                catch (InvalidDataException exception)
                {
                    // The messages of MunicipalityFile and BoundedReadStream name a line and the limits, never a value; the one of GZipStream is of .NET.
                    return Reject(exception.Message);
                }

                if (municipalities < MinimumMunicipalities)
                {
                    return Reject(string.Create(CultureInfo.InvariantCulture, $"the file has {municipalities} municipalities, fewer than {MinimumMunicipalities}."));
                }

                if (states.Count < MinimumStates)
                {
                    return Reject(string.Create(CultureInfo.InvariantCulture, $"the file has municipalities of {states.Count} states, fewer than {MinimumStates}."));
                }

                if (await load.ReplaceAsync(cancellationToken).ConfigureAwait(false) is { } refused)
                {
                    return Reject(refused);
                }

                LogReplaced(logger, municipalities, states.Count);
                Count("replaced");
                return MunicipalitiesOutcome.Replaced;
            }
        }
    }

    private static void Count(string status) => Updates.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, status));

    private MunicipalitiesOutcome Reject(string reason)
    {
        LogRejected(logger, reason);
        Count("rejected");
        return MunicipalitiesOutcome.Rejected;
    }

    [LoggerMessage(EventId = 4341, Level = LogLevel.Information, Message = "The local base of the municipalities now has {Municipalities} municipalities of {States} states.")]
    private static partial void LogReplaced(ILogger logger, int municipalities, int states);

    [LoggerMessage(
        EventId = 4342,
        Level = LogLevel.Error,
        Message = "The file of the municipalities was rejected and the local base keeps what it had until a person reviews it (alert): {Reason}")]
    private static partial void LogRejected(ILogger logger, string reason);

    [LoggerMessage(
        EventId = 4343,
        Level = LogLevel.Warning,
        Message = "The container basemaps has no inegi/municipios.geojsons.gz yet: the local base of the municipalities keeps what it had (docs/operations/marco-geoestadistico.md).")]
    private static partial void LogMissing(ILogger logger);
}
