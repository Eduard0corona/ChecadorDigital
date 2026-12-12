namespace Jornada.Infrastructure.Basemaps;

/// <summary>
/// The base maps that operation publishes (05 §13.5): the container <c>basemaps</c> of Blob Storage, which no app writes. The worker reads from it the
/// boundaries of the municipalities of the Marco Geoestadístico of INEGI that it loads into <c>plat.Municipality</c> (05 §7.2, BLK-F1-010 part 10c-3); the
/// API serves from it the map of the web (ADR-022, part 10f-1): the archive PMTiles by ranges, and the fonts and sprites of its style whole.
/// </summary>
public interface IBasemapStore
{
    /// <summary>Opens a blob of the container for reading, with its size; null when there is no such blob (operation has not published it yet).</summary>
    /// <param name="name">The name of the blob (<c>inegi/municipios.geojsons.gz</c>).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<BasemapFile?> OpenAsync(string name, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a range of the bytes of a blob: from <paramref name="offset"/>, at most <paramref name="length"/> bytes, fewer when the blob ends before. A
    /// range that starts at the end of the blob or after it gives a slice with no bytes (<see cref="BasemapSlice.IsSatisfiable"/> false) and the size
    /// of the blob. Null when there is no such blob.
    /// </summary>
    /// <param name="name">The name of the blob (<c>protomaps/mexico.pmtiles</c>).</param>
    /// <param name="offset">The first byte, from 0.</param>
    /// <param name="length">How many bytes at most, at least 1.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<BasemapSlice?> ReadAsync(string name, long offset, long length, CancellationToken cancellationToken);

    /// <summary>The size and the version of a blob, without reading it; null when there is no such blob.</summary>
    /// <param name="name">The name of the blob.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<BasemapInfo?> GetInfoAsync(string name, CancellationToken cancellationToken);
}

/// <summary>A blob of the base maps, open for reading. The caller disposes it.</summary>
/// <param name="Content">Its bytes, as they are stored.</param>
/// <param name="Length">Its size in bytes.</param>
public sealed record BasemapFile(Stream Content, long Length) : IAsyncDisposable
{
    /// <inheritdoc />
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

/// <summary>The size and the version of a blob of the base maps.</summary>
/// <param name="Length">Its size in bytes.</param>
/// <param name="ETag">Its strong entity tag, quoted as in a header: it changes when operation replaces the file.</param>
public sealed record BasemapInfo(long Length, string ETag);

/// <summary>A range of the bytes of a blob of the base maps, open for reading. The caller disposes it.</summary>
/// <param name="Content">The bytes of the range (none when it is not satisfiable).</param>
/// <param name="Offset">The first byte of the range.</param>
/// <param name="Length">How many bytes it has: those asked for, or fewer when the blob ends before; 0 when the range starts at the end or after it.</param>
/// <param name="TotalLength">The size of the whole blob.</param>
/// <param name="ETag">The strong entity tag of the blob the bytes come from, quoted as in a header.</param>
public sealed record BasemapSlice(Stream Content, long Offset, long Length, long TotalLength, string ETag) : IAsyncDisposable
{
    /// <summary>Whether the range has bytes (RFC 9110 §14.1.1): it starts before the end of the blob.</summary>
    public bool IsSatisfiable => Length > 0;

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}
