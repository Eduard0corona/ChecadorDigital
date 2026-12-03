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
    private (CatalogSnapshot Snapshot, Instant LoadedAt)? _current;

    /// <inheritdoc />
    public async Task<LegalParameterValue?> GetAsync(string key, LocalDate day, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.Find(key, day)?.ToValue();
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
        if (Fresh(_current) is { } fresh)
        {
            return fresh;
        }

        await _refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Fresh(_current) is { } loadedMeanwhile)
            {
                return loadedMeanwhile;
            }

            var snapshot = await source.LoadAsync(cancellationToken).ConfigureAwait(false);
            _current = (snapshot, clock.GetCurrentInstant());
            return snapshot;
        }
        finally
        {
            _refresh.Release();
        }
    }

    private CatalogSnapshot? Fresh((CatalogSnapshot Snapshot, Instant LoadedAt)? current) =>
        current is { } value && clock.GetCurrentInstant() - value.LoadedAt < RefreshInterval ? value.Snapshot : null;
}
