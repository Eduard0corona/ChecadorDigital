namespace Jornada.Infrastructure.TimeZones;

/// <summary>
/// The versions of the tzdb that <see cref="TzdbUpdateJob"/> checked and published (05 §12, ADR-015): the container <c>tzdb</c> of Blob Storage, where each
/// version is the blob <c>tzdb{version}.nzd</c>. The worker writes it and every instance reads the newest one when it starts (<see cref="TzdbStartup"/>).
/// </summary>
public interface ITzdbStore
{
    /// <summary>The newest version stored, with its <c>.nzd</c>; null when none is.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<StoredTzdb?> GetNewestAsync(CancellationToken cancellationToken);

    /// <summary>Whether <paramref name="version"/> is stored.</summary>
    /// <param name="version">A version of the tzdb.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<bool> ContainsAsync(string version, CancellationToken cancellationToken);

    /// <summary>Stores the <c>.nzd</c> of <paramref name="version"/> once: a version another instance stored first stays as it is.</summary>
    /// <param name="version">A version of the tzdb that passed the suite of the zones of Mexico.</param>
    /// <param name="content">Its <c>.nzd</c>.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    Task SaveAsync(string version, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);
}

/// <summary>A version of the tzdb in the store.</summary>
/// <param name="Version">The version (<c>2026f</c>).</param>
/// <param name="Content">Its <c>.nzd</c>.</param>
public sealed record StoredTzdb(string Version, ReadOnlyMemory<byte> Content);
