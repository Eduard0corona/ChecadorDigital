using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using NodaTime;

namespace Jornada.Modules.Platform.Regulatory;

/// <summary>
/// <see cref="ILegalParameters"/> over the published catalogue, kept in memory and read again every <see cref="RefreshInterval"/> (06
/// ENT-RegulatoryParameterSet: "las instancias refrescan caché cada 5 min"; RNF-027: in force ≤ 1 h after publication, without a deployment). A set
/// published with a future validity needs no refresh at all: its versions are already in the snapshot and take effect on their date. One refresh at a
/// time; the others wait for it.
/// </summary>
internal sealed class LegalCatalog(ICatalogSource source, IClock clock) : ILegalParameters, IDisposable
{
    /// <summary>How old the snapshot may be.</summary>
    public static readonly Duration RefreshInterval = Duration.FromMinutes(5);

    private readonly SemaphoreSlim _refresh = new(1, 1);

    // A reference, read and written whole (Volatile): a reader never sees the snapshot of one load with the instant of another.
    private Loaded? _current;

    // Raised by Invalidate: a snapshot loaded under an older generation is never fresh, even when its load ends after the invalidation (a load that
    // started before a publication committed read the catalogue without it).
    private long _generation;

    /// <inheritdoc />
    public async Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Find(key, day)?.ToValue();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<LegalParameterValue>> GetAllAsync(LocalDate day, CancellationToken cancellationToken)
    {
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return [.. snapshot.InForce(day).Select(static version => version.ToValue())];
    }

    /// <inheritdoc />
    public async Task<LocalDate?> GetNextChangeAsync(string key, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.NextChange(key, day);
    }

    /// <summary>
    /// Drops the snapshot of this instance and of any load in flight, so the next read loads the catalogue again: called after a publication commits, it
    /// takes effect at once where it was made, and in the other instances within <see cref="RefreshInterval"/>.
    /// </summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
        Volatile.Write(ref _current, null);
    }

    /// <inheritdoc />
    public async Task<WeeklyLegalValue> GetWeeklyAsync(string key, LocalDate weekStart, WeekCrossingRule rule, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Weekly(key, weekStart, rule);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<StatutoryHoliday>> GetHolidaysAsync(int year, CancellationToken cancellationToken)
    {
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Holidays(year);
    }

    /// <inheritdoc />
    public void Dispose() => _refresh.Dispose();

    private async Task<CatalogSnapshot> SnapshotAsync(CancellationToken cancellationToken)
    {
        if (Fresh(Volatile.Read(ref _current)) is { } fresh)
        {
            return fresh;
        }

        await _refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Fresh(Volatile.Read(ref _current)) is { } loadedMeanwhile)
            {
                return loadedMeanwhile;
            }

            var generation = Interlocked.Read(ref _generation);
            var snapshot = await source.LoadAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _current, new Loaded(snapshot, clock.GetCurrentInstant(), generation));
            return snapshot;
        }
        finally
        {
            _refresh.Release();
        }
    }

    private CatalogSnapshot? Fresh(Loaded? current) =>
        current is not null && current.Generation == Interlocked.Read(ref _generation) && clock.GetCurrentInstant() - current.LoadedAt < RefreshInterval
            ? current.Snapshot
            : null;

    private sealed record Loaded(CatalogSnapshot Snapshot, Instant LoadedAt, long Generation);
}
