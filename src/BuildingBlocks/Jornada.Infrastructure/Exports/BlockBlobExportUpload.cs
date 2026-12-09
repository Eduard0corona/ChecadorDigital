using System.Globalization;
using System.Text;
using Azure;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// A file of an export written to a block blob in blocks (05 §11.4: the generation streams to Blob, never the whole file in memory). Each block is staged
/// as it fills; the blob appears only when the list of blocks is committed, so an upload abandoned half-way leaves nothing in the container: the service
/// discards the blocks that were never committed (after 7 days). The commit refuses a path that already has a blob (<c>If-None-Match: *</c>).
/// </summary>
/// <remarks>
/// Not the stream of <c>BlockBlobClient.OpenWrite</c>: it commits what was written when it is flushed or disposed, and the writer of the CSV flushes it even
/// when the generation fails (a <c>StreamWriter</c> flushes on dispose), which would leave a half file in the container as if it were complete.
/// </remarks>
internal sealed class BlockBlobExportUpload : IExportBlobUpload
{
    /// <summary>The size of a block: 4 MiB, so a file of 195 GiB fits in the 50,000 blocks a blob takes.</summary>
    public const int DefaultBlockSize = 4 * 1024 * 1024;

    private readonly BlockBlobClient _blob;
    private readonly string _contentType;
    private readonly BlockStream _content;

    /// <summary>Starts the upload of <paramref name="blob"/>; nothing is sent until a block fills.</summary>
    /// <param name="blob">The blob.</param>
    /// <param name="contentType">Its media type.</param>
    /// <param name="blockSize">The size of each block but the last (the tests use small ones).</param>
    public BlockBlobExportUpload(BlockBlobClient blob, string contentType, int blockSize = DefaultBlockSize)
    {
        ArgumentNullException.ThrowIfNull(blob);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentOutOfRangeException.ThrowIfLessThan(blockSize, 1);
        _blob = blob;
        _contentType = contentType;
        _content = new BlockStream(blob, blockSize);
    }

    /// <inheritdoc />
    public Stream Content => _content;

    /// <inheritdoc />
    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        var blocks = await _content.CompleteAsync(cancellationToken).ConfigureAwait(false);
        var options = new CommitBlockListOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = _contentType },
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
        };
        await _blob.CommitBlockListAsync(blocks, options, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _content.DisposeAsync();

    /// <summary>The bytes of the file, staged as blocks of the blob as they fill.</summary>
    private sealed class BlockStream(BlockBlobClient blob, int blockSize) : Stream
    {
        // The most blocks a block blob takes (Blob Storage: 50,000 committed blocks).
        private const int MaxBlocks = 50_000;

        private readonly List<string> _blocks = [];
        private byte[]? _buffer;
        private int _filled;
        private long _length;
        private bool _completed;
        private bool _disposed;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => !_completed && !_disposed;

        public override long Length => _length;

        public override long Position
        {
            get => _length;
            set => throw new NotSupportedException("An upload of an export is written forward only.");
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureWritable();
            while (!buffer.IsEmpty)
            {
                var taken = Take(buffer);
                buffer = buffer[taken..];
                if (_filled == blockSize)
                {
                    StageBlock(synchronous: true, CancellationToken.None).GetAwaiter().GetResult();
                }
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBufferArguments(buffer, offset, count);
            return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            EnsureWritable();
            while (!buffer.IsEmpty)
            {
                var taken = Take(buffer.Span);
                buffer = buffer[taken..];
                if (_filled == blockSize)
                {
                    await StageBlock(synchronous: false, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        // Nothing to flush: a block is staged when it fills, and nothing is visible until the commit. A flush that staged a short block would only spend
        // blocks of the 50,000.
        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("An upload of an export is write only.");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("An upload of an export is written forward only.");

        public override void SetLength(long value) => throw new NotSupportedException("An upload of an export is written forward only.");

        /// <summary>Stages what is left and gives the blocks in their order; nothing can be written after.</summary>
        public async Task<IReadOnlyList<string>> CompleteAsync(CancellationToken cancellationToken)
        {
            EnsureWritable();
            if (_filled > 0)
            {
                await StageBlock(synchronous: false, cancellationToken).ConfigureAwait(false);
            }

            _completed = true;
            return _blocks;
        }

        protected override void Dispose(bool disposing)
        {
            _disposed = true;
            _buffer = null;
            base.Dispose(disposing);
        }

        private int Take(ReadOnlySpan<byte> source)
        {
            _buffer ??= new byte[blockSize];
            var taken = Math.Min(source.Length, blockSize - _filled);
            source[..taken].CopyTo(_buffer.AsSpan(_filled));
            _filled += taken;
            _length += taken;
            return taken;
        }

        private async Task StageBlock(bool synchronous, CancellationToken cancellationToken)
        {
            if (_blocks.Count == MaxBlocks)
            {
                throw new InvalidOperationException($"The export file does not fit in a blob ({MaxBlocks} blocks of {blockSize} bytes).");
            }

            // Every id of a blob has the same length (Blob Storage): the number of the block in 6 digits, in base 64.
            var id = Convert.ToBase64String(Encoding.ASCII.GetBytes(_blocks.Count.ToString("D6", CultureInfo.InvariantCulture)));
            using var block = new MemoryStream(_buffer!, 0, _filled, writable: false);
            if (synchronous)
            {
                blob.StageBlock(id, block, options: null, cancellationToken);
            }
            else
            {
                await blob.StageBlockAsync(id, block, options: null, cancellationToken).ConfigureAwait(false);
            }

            _blocks.Add(id);
            _filled = 0;
        }

        private void EnsureWritable()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_completed)
            {
                throw new InvalidOperationException("The upload was already committed; nothing can be written to it.");
            }
        }
    }
}
