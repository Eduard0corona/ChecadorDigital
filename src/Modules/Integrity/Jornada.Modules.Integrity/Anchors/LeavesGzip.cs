using System.IO.Compression;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The gzip of the leaves files in WORM (<c>leaves/{employerId}.jsonl.gz</c>, 05 §5.6, and the <c>leaves.jsonl.gz</c> of the root of the platform,
/// BLK-F1-031 part 31g-2): what the anchors write and the verification reads back.
/// </summary>
internal static class LeavesGzip
{
    // One gzip member (RFC 1952) of nothing: the header, an empty final deflate block (RFC 1951) and the CRC-32 and size of nothing. GZipStream writes no
    // byte when nothing is written to it, and a blob of WORM has at least one.
    private static readonly byte[] Empty = [0x1f, 0x8b, 0x08, 0, 0, 0, 0, 0, 0, 0xff, 0x03, 0x00, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>The gzip of the uncompressed leaves file.</summary>
    /// <param name="content">The leaves file (<c>AnchorV1.LeavesFile</c> or <c>PlatformAnchorV1.LeavesFile</c>). The one of the platform is empty on a day
    /// without tenants (ADR-IMP-013, point 9): its gzip is still a gzip, of 20 bytes.</param>
    public static byte[] Compress(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
        {
            return [.. Empty];
        }

        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(content);
        }

        return buffer.ToArray();
    }

    /// <summary>The uncompressed bytes of a blob, or null when it is not gzip: then it cannot be a leaves file of the anchor.</summary>
    /// <param name="content">The bytes of the blob.</param>
    public static byte[]? Decompress(ReadOnlyMemory<byte> content)
    {
        try
        {
            using var source = new MemoryStream(content.ToArray(), writable: false);
            using var gzip = new GZipStream(source, CompressionMode.Decompress);
            using var target = new MemoryStream();
            gzip.CopyTo(target);
            return target.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
