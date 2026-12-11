using System.IO.Compression;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>The gzip of the leaves files in WORM (<c>leaves/{employerId}.jsonl.gz</c>, 05 §5.6): what the anchor writes and the verification reads back.</summary>
internal static class LeavesGzip
{
    /// <summary>The gzip of the uncompressed leaves file.</summary>
    /// <param name="content">The leaves file (<c>AnchorV1.LeavesFile</c>).</param>
    public static byte[] Compress(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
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
