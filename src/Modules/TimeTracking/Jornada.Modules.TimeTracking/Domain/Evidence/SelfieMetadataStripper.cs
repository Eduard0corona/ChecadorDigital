using System.Security.Cryptography;

namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>A piece removed from a selfie: the code of its marker (<c>0xE1</c> for APP1) or null for the bytes after EOI, and its size. Never its content.</summary>
internal readonly record struct RemovedPart(byte? Marker, int Length);

/// <summary>The image the server stores.</summary>
/// <param name="Bytes">The bytes received without the metadata pieces; the same bytes as received when there was none.</param>
/// <param name="StoredSha256">Its SHA-256 (06 <c>PunchEvidence.StoredSha256</c>); equal to the declared one when nothing was removed.</param>
/// <param name="Status"><see cref="EvidenceStatus.Stored"/>, or <see cref="EvidenceStatus.Reencoded"/> when something was removed.</param>
/// <param name="Removed">What was removed, in order.</param>
/// <param name="Signal"><c>EvidenceReencoded</c> (Info, RN-143) when something was removed; null otherwise.</param>
internal sealed record StrippedSelfie(byte[] Bytes, byte[] StoredSha256, EvidenceStatus Status, IReadOnlyList<RemovedPart> Removed, RiskSignal? Signal);

/// <summary>
/// Removes the metadata of an accepted selfie (SEC-043 "eliminación de EXIF", 05 §7.5) without decoding: what is stored is the bytes received minus the
/// pieces <see cref="JpegStructure"/> marks as metadata, byte for byte (frame, tables and entropy-coded data untouched; nothing is said of the information
/// those may carry). Applying it to its own result removes nothing (idempotent), so <c>EvidenceReencoded</c> comes once.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 10 BLK-F1-023 and 05 §7.5 say "recodificación si trae EXIF". This part removes metadata segments instead of decoding and encoding the
/// pixels again (recommendation applied, pending formalization of that deviation before 23c; block note): no image library, no new dependency, and the
/// entropy-coded data the device signed is stored as it came. The status keeps the name of 06 (<c>Reencoded</c>) and the signal is the same
/// <c>EvidenceReencoded</c>; <c>DeclaredSha256</c> stays the signed hash and <c>StoredSha256</c> is the hash of these bytes.
/// </remarks>
internal static class SelfieMetadataStripper
{
    /// <summary>The image to store. <paramref name="jpeg"/> must have passed <see cref="SelfieImageInspector"/>.</summary>
    public static StrippedSelfie Strip(ReadOnlySpan<byte> jpeg)
    {
        var walk = JpegStructure.Walk(jpeg);
        if (walk.Defect is not null)
        {
            throw new ArgumentException("Only a JPEG accepted by the inspector is stripped.", nameof(jpeg));
        }

        var removed = new List<RemovedPart>();
        var kept = new byte[walk.Parts.Where(static part => !part.IsMetadata).Sum(static part => part.Length)];
        var written = 0;
        foreach (var part in walk.Parts)
        {
            if (part.IsMetadata)
            {
                removed.Add(new(part.Marker, part.Length));
                continue;
            }

            jpeg.Slice(part.Offset, part.Length).CopyTo(kept.AsSpan(written));
            written += part.Length;
        }

        return removed.Count == 0
            ? new(kept, SHA256.HashData(kept), EvidenceStatus.Stored, removed, null)
            : new(kept, SHA256.HashData(kept), EvidenceStatus.Reencoded, removed, RiskSignals.Of(RiskSignalCode.EvidenceReencoded));
    }
}
