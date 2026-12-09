using System.Security.Cryptography;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>
/// A stream that passes every byte of an export file on to where it is stored and, on the way, counts them and computes their SHA-256 (06
/// ENT-ExportFile <c>Sha256</c> and <c>SizeBytes</c>; RF-AUT-003): the hash is of the bytes written, the ones the authority receives, without reading the
/// file back. Write only and forward only, like the upload to Blob it wraps; it does not close what it wraps.
/// </summary>
/// <param name="destination">Where the bytes go.</param>
internal sealed class ExportFileStream(Stream destination) : Stream
{
    private readonly Stream destination = destination ?? throw new ArgumentNullException(nameof(destination));

    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    private byte[]? sha256;

    private long length;

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => length;

    public override long Position
    {
        get => length;
        set => throw new NotSupportedException("An export file is written forward only.");
    }

    /// <summary>The SHA-256 of every byte written; once read, the stream takes no more bytes.</summary>
    public byte[] Sha256() => sha256 ??= hash.GetHashAndReset();

    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        Write(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Take(buffer);
        destination.Write(buffer);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Take(buffer.Span);
        return destination.WriteAsync(buffer, cancellationToken);
    }

    public override void Flush() => destination.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => destination.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("An export file is written, not read.");

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("An export file is written forward only.");

    public override void SetLength(long value) => throw new NotSupportedException("An export file is written forward only.");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hash.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Take(ReadOnlySpan<byte> buffer)
    {
        if (sha256 is not null)
        {
            throw new InvalidOperationException("The hash of the export file was already taken: nothing more can be written to it.");
        }

        hash.AppendData(buffer);
        length += buffer.Length;
    }
}
