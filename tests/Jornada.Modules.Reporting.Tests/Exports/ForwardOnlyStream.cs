namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// A stream that only takes bytes forward, like the upload to Blob of an export: it cannot seek, be read, or say its length or position, and any of
/// those throws, so a writer that needs them fails the test. It keeps what was written.
/// </summary>
internal sealed class ForwardOnlyStream : Stream
{
    private readonly MemoryStream kept = new();

    /// <summary>The bytes written so far.</summary>
    public byte[] Bytes => kept.ToArray();

    /// <summary>Whether it was disposed: a writer leaves open the stream it is given.</summary>
    public bool Disposed { get; private set; }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException("A forward-only stream has no length.");

    public override long Position
    {
        get => throw new NotSupportedException("A forward-only stream has no position.");
        set => throw new NotSupportedException("A forward-only stream has no position.");
    }

    public override void Write(byte[] buffer, int offset, int count) => kept.Write(buffer, offset, count);

    public override void Write(ReadOnlySpan<byte> buffer) => kept.Write(buffer);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        kept.Write(buffer, offset, count);
        return Task.CompletedTask;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        kept.Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("A forward-only stream is not read.");

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("A forward-only stream does not seek.");

    public override void SetLength(long value) => throw new NotSupportedException("A forward-only stream has no length.");

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Disposed = true;
            kept.Dispose();
        }

        base.Dispose(disposing);
    }
}
