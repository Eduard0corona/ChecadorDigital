using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Anchors;

/// <summary>
/// The published side of the root of the platform (<c>jornada-platform-anchor/v1</c>, 05 §5.6; ADR-IMP-013; BLK-F1-031 part 31g-2): the
/// <c>platform.json</c> of a UTC day in the WORM container <c>anchors</c>, which <c>GET /anchors/platform/{date}</c> serves. It reads nothing else: no
/// anchor of a tenant, and not the leaves file, which is never published. Every host with <c>Anchors:ContainerUri</c> has it.
/// </summary>
public interface IPlatformAnchorReader
{
    /// <summary>The <c>platform.json</c> of <paramref name="day"/>, or null when it was never written (the day is not over yet, or the job has not built it).</summary>
    /// <param name="day">The UTC day of the anchors it holds.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="InvalidDataException">The blob is larger than <see cref="AnchorBlob.MaxSize"/>.</exception>
    Task<AnchorBlob?> ReadDocumentAsync(DateOnly day, CancellationToken cancellationToken);
}

/// <summary>
/// What <c>PlatformAnchorJob</c> needs from the WORM container <c>anchors</c> (05 §5.6; BLK-F1-031 part 31g-2), outside the scope of any tenant: it reads
/// the <c>anchor.json</c> of each tenant for a day (the bytes, whose SHA-256 is its leaf) and writes, once, the <c>platform.json</c> and the leaves file
/// of that day (<see cref="AnchorBlobPaths.PlatformDocument"/>, <see cref="AnchorBlobPaths.PlatformLeaves"/>). It never writes under a tenant, and it reads
/// only the document of a tenant, never its leaves. Only the worker registers it (<c>AddJornadaPlatformAnchorStore</c>): the API, which only reads the
/// container, has only <see cref="IPlatformAnchorReader"/>.
/// </summary>
public interface IPlatformAnchorStore : IPlatformAnchorReader
{
    /// <summary>The <c>anchor.json</c> of <paramref name="tenant"/> for <paramref name="day"/>, or null when the tenant has none that day.</summary>
    /// <param name="tenant">The tenant.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="InvalidDataException">The blob is larger than <see cref="AnchorBlob.MaxSize"/>.</exception>
    Task<AnchorBlob?> ReadTenantAnchorAsync(TenantId tenant, DateOnly day, CancellationToken cancellationToken);

    /// <summary>The leaves file (gzip) of the root of the platform for <paramref name="day"/>, or null when it was never written.</summary>
    /// <param name="day">The UTC day.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="InvalidDataException">The blob is larger than <see cref="AnchorBlob.MaxSize"/>.</exception>
    Task<AnchorBlob?> ReadLeavesAsync(DateOnly day, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the <c>platform.json</c> of <paramref name="day"/> only if there is none; when there is one, it is left as it was and returned for the caller
    /// to compare, as <see cref="IAnchorBlobStore.WriteOnceAsync"/> does.
    /// </summary>
    /// <param name="day">The UTC day.</param>
    /// <param name="content">The canonical bytes of the document.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The content is empty or larger than <see cref="AnchorBlob.MaxSize"/>.</exception>
    Task<AnchorBlobWrite> WriteDocumentOnceAsync(DateOnly day, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>Writes the leaves file (gzip) of <paramref name="day"/> only if there is none; when there is one, it is left as it was and returned.</summary>
    /// <param name="day">The UTC day.</param>
    /// <param name="content">The gzip of the leaves file.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The content is empty or larger than <see cref="AnchorBlob.MaxSize"/>.</exception>
    Task<AnchorBlobWrite> WriteLeavesOnceAsync(DateOnly day, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>
    /// The first day with any blob of the root of the platform (a document or a leaves file) and the last day with a document, from one listing of
    /// <c>anchors/v1/platform/</c>, whose names are in the order of their days. Both null while the container has none.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing.</param>
    Task<PlatformAnchorDays> DaysAsync(CancellationToken cancellationToken);
}

/// <summary>Where the chain of the root of the platform is in the WORM container.</summary>
/// <param name="First">The first day with a document or a leaves file, or null with none.</param>
/// <param name="LastDocument">The last day with a <c>platform.json</c>, or null with none.</param>
public sealed record PlatformAnchorDays(DateOnly? First, DateOnly? LastDocument);
