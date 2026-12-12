using Jornada.Infrastructure.Anchors;
using Jornada.SharedKernel;
using Jornada.Verifier;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The proof of a tenant in the root of the platform of a day (<c>jornada-platform-anchor/v1</c>, <see cref="PlatformProofV1"/>; ADR-IMP-013, point 10),
/// built from the <c>platform.json</c> and the leaves file that <see cref="PlatformAnchorJob"/> wrote in WORM.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> no route serves it. 07 lists only <c>GET /anchors/platform/{date}</c>; the route of the proof
/// (<c>GET /anchors/platform/{date}/tenants/{hash}</c>) is a proposal of ADR-IMP-013 that waits for the owner (question 21 of the note of BLK-F1-031),
/// and it arrives with part 31g-3. Until then this only proves, in the tests, that the leaves the job keeps give a proof that verifies.
/// </remarks>
internal static class PlatformAnchorProofs
{
    /// <summary>
    /// The canonical bytes of the proof of <paramref name="tenant"/> for <paramref name="day"/>, or null when the day has no document or no leaves file,
    /// or the tenant has no leaf that day (it had no anchor when the day was written).
    /// </summary>
    /// <param name="store">The WORM container.</param>
    /// <param name="tenant">The tenant.</param>
    /// <param name="day">The UTC day.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <exception cref="PlatformAnchorFormatException">The blobs are not a document and a leaves file of <c>jornada-platform-anchor/v1</c>.</exception>
    /// <exception cref="ArgumentException">The leaves do not give the <c>root</c> of the document.</exception>
    public static async Task<byte[]?> CreateAsync(IPlatformAnchorStore store, TenantId tenant, DateOnly day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var document = await store.ReadDocumentAsync(day, cancellationToken).ConfigureAwait(false);
        var leaves = await store.ReadLeavesAsync(day, cancellationToken).ConfigureAwait(false);
        if (document is null || leaves is null)
        {
            return null;
        }

        var file = LeavesGzip.Decompress(leaves.Content) ?? throw new PlatformAnchorFormatException("The leaves file of the platform is not gzip.");
        var parsed = PlatformAnchorV1.ParseLeavesFile(file);
        var hash = PlatformAnchorV1.TenantHash(tenant.Value);
        if (!parsed.Any(leaf => leaf.Tenant.Span.SequenceEqual(hash)))
        {
            return null;
        }

        return PlatformProofV1.Create(PlatformDocumentV1.Parse(document.Content), parsed, hash).Canonicalize();
    }
}
