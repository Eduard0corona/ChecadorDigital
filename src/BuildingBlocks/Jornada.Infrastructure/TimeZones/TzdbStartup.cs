using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.TimeZones;

namespace Jornada.Infrastructure.TimeZones;

/// <summary>
/// The tzdb of an instance when it starts (05 §12, ADR-015): the newest version of the store (<see cref="ITzdbStore"/>) when it is newer than the embedded one
/// and passes the suite of the zones of Mexico again here (TST-116), or else the embedded one. The store, the network or a file that fails never stop the
/// instance: it starts with the embedded database, which the tests of every build check, and says why in a log.
/// </summary>
public static partial class TzdbStartup
{
    /// <summary>The longest the start waits for the store.</summary>
    public static readonly TimeSpan StoreTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Chooses the database of the process (<see cref="JornadaTzdb.Use"/>). The host calls it between <c>Build</c> and <c>Run</c>, before anything reads a zone;
    /// without a store (<c>Tzdb:ContainerUri</c>, <see cref="Microsoft.Extensions.DependencyInjection.TzdbServiceCollectionExtensions"/>) it does nothing.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    public static async Task LoadJornadaTzdbAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(TzdbStartup).FullName!);
        var store = services.GetService<ITzdbStore>();
        if (store is null)
        {
            return;
        }

        var database = await ChooseAsync(store, JornadaTzdb.EmbeddedVersion, services.GetRequiredService<IClock>(), TzdbFiles.Suite, logger, cancellationToken)
            .ConfigureAwait(false);
        if (database is null)
        {
            return;
        }

        try
        {
            JornadaTzdb.Use(database);
            LogLoaded(logger, database.TzdbVersion);
        }
        catch (InvalidOperationException)
        {
            // Something read a zone before the host called this: the process keeps that database, and the new one is used at the next start.
            LogTooLate(logger, database.TzdbVersion, JornadaTzdb.Source.TzdbVersion);
        }
    }

    /// <summary>The database to use instead of the embedded one, or null to keep it.</summary>
    /// <param name="store">The store.</param>
    /// <param name="embeddedVersion">The version embedded in NodaTime.</param>
    /// <param name="clock">The clock, for the years the suite checks.</param>
    /// <param name="suite">The suite of the zones of Mexico.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    internal static async Task<TzdbDateTimeZoneSource?> ChooseAsync(
        ITzdbStore store, string embeddedVersion, IClock clock, TzdbSuite suite, ILogger logger, CancellationToken cancellationToken)
    {
        StoredTzdb? newest;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(StoreTimeout);
            try
            {
                newest = await store.GetNewestAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Only the type: the message of the SDK may carry addresses and request ids of the account.
                LogStoreUnavailable(logger, exception.GetType().Name, embeddedVersion);
                return null;
            }
        }

        if (newest is null || TzdbVersions.Compare(newest.Version, embeddedVersion) <= 0)
        {
            return null;
        }

        var (database, failures) = TzdbFiles.Check(newest.Version, newest.Content, clock, suite);
        if (database is null)
        {
            LogRejected(logger, newest.Version, embeddedVersion, string.Join(" ", failures));
        }

        return database;
    }

    [LoggerMessage(EventId = 4311, Level = LogLevel.Information, Message = "This instance uses the tzdb {Version} of the store.")]
    private static partial void LogLoaded(ILogger logger, string version);

    [LoggerMessage(EventId = 4312, Level = LogLevel.Warning, Message = "The store of the tzdb could not be read ({ExceptionType}): this instance uses the embedded tzdb {EmbeddedVersion}.")]
    private static partial void LogStoreUnavailable(ILogger logger, string exceptionType, string embeddedVersion);

    [LoggerMessage(
        EventId = 4313,
        Level = LogLevel.Error,
        Message = "The tzdb {Version} of the store did not pass the suite of the zones of Mexico at start: this instance uses the embedded tzdb {EmbeddedVersion} (alert). {Failures}")]
    private static partial void LogRejected(ILogger logger, string version, string embeddedVersion, string failures);

    [LoggerMessage(
        EventId = 4314,
        Level = LogLevel.Error,
        Message = "The tzdb {Version} of the store arrived after a zone was read: this instance keeps the tzdb {VersionInUse} until it restarts.")]
    private static partial void LogTooLate(ILogger logger, string version, string versionInUse);
}
