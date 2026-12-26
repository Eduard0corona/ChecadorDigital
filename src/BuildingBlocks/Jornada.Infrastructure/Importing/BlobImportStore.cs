using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Importing;

/// <summary>
/// The CSV files of the imports in the private container <c>imports</c> of the Storage account of the environment (05 §13.5; D57, BLK-F1-009 part 9f-2a).
/// Entra ID only (the account has no shared keys): the API writes and deletes as Storage Blob Data Contributor. One per scope, of its tenant: a path under
/// another tenant, or not in the form of <see cref="ImportBlobPaths"/>, is refused before any request (05 §4.5 (6), TST-052).
/// </summary>
/// <param name="container">The client of the container.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
/// <param name="blockSize">The size of each block of an upload (the tests use small ones).</param>
internal sealed class BlobImportStore(BlobContainerClient container, ITenantContext tenantContext, int blockSize = BlockBlobExportUpload.DefaultBlockSize)
    : IImportBlobStore
{
    /// <summary>The media type of the blobs: the bytes as they came, whatever their encoding (the validation detects it, 9f-1).</summary>
    public const string ContentType = "text/csv";

    /// <inheritdoc />
    public string NewPath() => ImportBlobPaths.New(Tenant);

    /// <inheritdoc />
    public IImportBlobUpload Start(string path) =>
        new Upload(new BlockBlobExportUpload(container.GetBlockBlobClient(Checked(path)), ContentType, blockSize), blockSize);

    /// <inheritdoc />
    public async Task<byte[]?> ReadAsync(string path, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        var blob = container.GetBlockBlobClient(Checked(path));
        BlobDownloadStreamingResult download;
        try
        {
            download = (await blob.DownloadStreamingAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Value;
        }
        catch (RequestFailedException exception) when (exception.Status == 404 && exception.ErrorCode == BlobErrorCode.BlobNotFound.ToString())
        {
            // BlobNotFound: no committed blob (uncommitted blocks are not a file). Any other 404 (ContainerNotFound: a container missing or misconfigured)
            // is not the file missing: it is rethrown, so the attempt falls and is retried instead of failing the import (review of #535, 5056803578).
            return null;
        }

        using (download)
        {
            if (download.Details.ContentLength > maxBytes)
            {
                throw new InvalidDataException("The file of the import is longer than the limit of an import.");
            }

            // Bounded by maxBytes + 1 whatever the declared length says, so a longer body is detected without reading it whole.
            using var bytes = new MemoryStream((int)Math.Min(download.Details.ContentLength, maxBytes));
            var buffer = new byte[81_920];
            int read;
            while ((read = await download.Content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (bytes.Length + read > maxBytes)
                {
                    throw new InvalidDataException("The file of the import is longer than the limit of an import.");
                }

                bytes.Write(buffer, 0, read);
            }

            return bytes.ToArray();
        }
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        var blob = container.GetBlockBlobClient(Checked(path));

        // 1. The uncommitted blocks: a Delete Blob does not reach them while the path has no committed blob, and Storage keeps them up to 7 days. A commit of
        // an empty list drops every uncommitted block (Put Block List); If-None-Match: * never overwrites a blob that is there (a commit that went through),
        // which the deletion below takes with all its blocks. No block with data is ever committed to make it visible.
        try
        {
            await blob.CommitBlockListAsync([], new CommitBlockListOptions { Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All } }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (RequestFailedException exception) when (exception.Status == 409)
        {
            // BlobAlreadyExists: a committed blob is there.
        }

        // 2. The blob (the placeholder of step 1, or the one a commit left); one already gone counts as deleted.
        await blob.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken).ConfigureAwait(false);

        // 3. Verified: no blob and no block, committed or not, at the path.
        if (await HoldsAnythingAsync(blob, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The file of the import is still in Storage after its cleanup.");
        }
    }

    // Get Block List answers for a path with a blob (even an empty placeholder) or with uncommitted blocks only; only a path with nothing is not found.
    private static async Task<bool> HoldsAnythingAsync(BlockBlobClient blob, CancellationToken cancellationToken)
    {
        try
        {
            await blob.GetBlockListAsync(BlockListTypes.All, cancellationToken: cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return false;
        }
    }

    private TenantId Tenant =>
        tenantContext.TenantId ?? throw new InvalidOperationException("The files of an import are written in the scope of its tenant.");

    // The path is not logged nor put in the message: it carries the tenant (no personal data, but no reason to spread it either).
    private string Checked(string path) =>
        ImportBlobPaths.IsOf(path, Tenant) ? path : throw new ArgumentException("The path is not of a file of an import of the tenant of the scope.", nameof(path));

    /// <summary>
    /// The blocks of an export written in the same way (staged as they fill, visible only once committed, never over another blob), without touching its
    /// protocol: this side tracks whether anything may have reached Storage and whether a call ended without an answer, and never lets the client leaving
    /// cut a call half-way (each one ends with the answer of Storage or the timeout of its client).
    /// </summary>
    private sealed class Upload(BlockBlobExportUpload inner, int blockSize) : IImportBlobUpload
    {
        private readonly Tracked _content = new(inner.Content, blockSize);

        public Stream Content => _content;

        public bool SentAny => _content.SentAny;

        public bool InDoubt => _content.InDoubt;

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _content.SentAny = true;
            try
            {
                await inner.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (Tracked.Unanswered(exception))
            {
                _content.InDoubt = true;
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _content.DisposeAsync().ConfigureAwait(false);
            await inner.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The content of an upload, forward only: it counts what was written, so it knows when a block went to Storage (each time one fills).</summary>
    private sealed class Tracked(Stream inner, int blockSize) : Stream
    {
        private long _written;
        private bool _disposed;

        public bool SentAny { get; set; }

        public bool InDoubt { get; set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => !_disposed && inner.CanWrite;

        public override long Length => _written;

        public override long Position
        {
            get => _written;
            set => throw new NotSupportedException("An upload of an import is written forward only.");
        }

        // A refusal of Storage with its answer (4xx: the request was not applied) is definitive; anything else (a timeout, a lost connection, a 5xx, the
        // client cancelled) may still be applied.
        public static bool Unanswered(Exception exception) =>
            exception is not (RequestFailedException { Status: >= 400 and < 500 } or ObjectDisposedException or OutOfMemoryException);

        public override void Write(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Mark(buffer.Length);
            try
            {
                inner.Write(buffer);
            }
            catch (Exception exception) when (Unanswered(exception))
            {
                InDoubt = true;
                throw;
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateBufferArguments(buffer, offset, count);
            return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            Mark(buffer.Length);
            try
            {
                await inner.WriteAsync(buffer, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (Unanswered(exception))
            {
                InDoubt = true;
                throw;
            }
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("An upload of an import is write only.");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("An upload of an import is written forward only.");

        public override void SetLength(long value) => throw new NotSupportedException("An upload of an import is written forward only.");

        protected override void Dispose(bool disposing)
        {
            _disposed = true;
            base.Dispose(disposing);
        }

        // A block goes to Storage each time the written bytes fill one: from the first, the path may hold something.
        private void Mark(int count)
        {
            _written += count;
            if (_written >= blockSize)
            {
                SentAny = true;
            }
        }
    }
}
