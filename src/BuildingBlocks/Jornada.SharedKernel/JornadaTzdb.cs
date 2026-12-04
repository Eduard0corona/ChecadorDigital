using NodaTime;
using NodaTime.TimeZones;

namespace Jornada.SharedKernel;

/// <summary>
/// The time-zone database of the process (05 §12, ADR-015, RNF-010): the one embedded in NodaTime, or a newer one the host loads when it starts, once the
/// suite of the zones of Mexico passed with it (<see cref="TzdbValidation"/>, TST-116). Every zone of src/ comes from here: the static providers of
/// NodaTime are banned there (<c>BannedSymbols.Production.txt</c>), so nothing reads the embedded one around it.
/// <para>
/// Fixed once: the first read, or <see cref="Use"/> before it, chooses the database, and it does not change while the process runs. So a calculation never
/// mixes two versions of a rule, and a new version reaches the instances when they restart, as 05 §12 says.
/// </para>
/// </summary>
public static class JornadaTzdb
{
    private static readonly TzdbSelection Selection = new(EmbeddedSource);

    /// <summary>The database in use; reading it fixes it.</summary>
    public static TzdbDateTimeZoneSource Source => Selection.Source;

    /// <summary>The zones of the database in use, by their IANA id (cached); reading it fixes the database.</summary>
    public static IDateTimeZoneProvider Provider => Selection.Provider;

    /// <summary>
    /// Makes <paramref name="source"/> the database of the process. The host calls it when it starts, before anything reads a zone; calling it again with
    /// the same database does nothing.
    /// </summary>
    /// <param name="source">A database the suite of the zones of Mexico passed with (<see cref="TzdbValidation.Check(TzdbDateTimeZoneSource, int, int)"/>).</param>
    /// <exception cref="InvalidOperationException">Another database is already in use.</exception>
    public static void Use(TzdbDateTimeZoneSource source) => Selection.Use(source);

    /// <summary>The version of the database embedded in NodaTime (<c>2025b</c>…): the one in use unless the host loads a newer one. Reading it fixes nothing.</summary>
    public static string EmbeddedVersion => EmbeddedSource().TzdbVersion;

#pragma warning disable RS0030 // The one place of src/ that reads the embedded database: it is the fallback of the selection.
    private static TzdbDateTimeZoneSource EmbeddedSource() => TzdbDateTimeZoneSource.Default;

    private static IDateTimeZoneProvider EmbeddedProvider() => DateTimeZoneProviders.Tzdb;
#pragma warning restore RS0030

    /// <summary>
    /// The choice behind <see cref="JornadaTzdb"/>, an instance so it can be tested without changing the database of the process running the tests.
    /// </summary>
    /// <param name="fallback">The database when nothing else was chosen before the first read.</param>
    internal sealed class TzdbSelection(Func<TzdbDateTimeZoneSource> fallback)
    {
        private readonly Lock gate = new();
        private TzdbDateTimeZoneSource? source;
        private IDateTimeZoneProvider? provider;

        /// <summary>The database in use; reading it fixes it.</summary>
        public TzdbDateTimeZoneSource Source
        {
            get
            {
                lock (gate)
                {
                    return source ??= fallback();
                }
            }
        }

        /// <summary>The zones of the database in use (cached); reading it fixes the database.</summary>
        public IDateTimeZoneProvider Provider
        {
            get
            {
                if (Volatile.Read(ref provider) is { } ready)
                {
                    return ready;
                }

                lock (gate)
                {
                    source ??= fallback();

                    // The embedded one keeps the cache NodaTime already shares; another one gets its own.
                    provider ??= ReferenceEquals(source, EmbeddedSource()) ? EmbeddedProvider() : new DateTimeZoneCache(source);
                    return provider;
                }
            }
        }

        /// <summary>Chooses <paramref name="candidate"/>, unless another database is already in use.</summary>
        /// <param name="candidate">The database.</param>
        /// <exception cref="InvalidOperationException">Another database is already in use.</exception>
        public void Use(TzdbDateTimeZoneSource candidate)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            lock (gate)
            {
                if (source is null)
                {
                    source = candidate;
                    return;
                }

                if (!ReferenceEquals(source, candidate))
                {
                    throw new InvalidOperationException(
                        $"The tzdb {source.TzdbVersion} is already in use in this process: another one ({candidate.TzdbVersion}) takes effect when it restarts (05 §12).");
                }
            }
        }
    }
}
