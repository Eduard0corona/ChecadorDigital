namespace Jornada.Infrastructure.Basemaps;

/// <summary>
/// The base maps that operation publishes (05 §13.5): the container <c>basemaps</c> of Blob Storage, which no app writes. The worker reads from it the
/// boundaries of the municipalities of the Marco Geoestadístico of INEGI that it loads into <c>plat.Municipality</c> (05 §7.2, BLK-F1-010 part 10c-3).
/// </summary>
public interface IBasemapStore
{
    /// <summary>Opens a blob of the container for reading, with its size; null when there is no such blob (operation has not published it yet).</summary>
    /// <param name="name">The name of the blob (<c>inegi/municipios.geojsons.gz</c>).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<BasemapFile?> OpenAsync(string name, CancellationToken cancellationToken);
}

/// <summary>A blob of the base maps, open for reading. The caller disposes it.</summary>
/// <param name="Content">Its bytes, as they are stored.</param>
/// <param name="Length">Its size in bytes.</param>
public sealed record BasemapFile(Stream Content, long Length) : IAsyncDisposable
{
    /// <inheritdoc />
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}
