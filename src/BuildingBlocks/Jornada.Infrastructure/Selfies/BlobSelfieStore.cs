using System.Security.Cryptography;
using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Jornada.Application;
using Jornada.Infrastructure.Encryption;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Infrastructure.Selfies;

/// <summary>
/// The selfies in the container <c>selfies</c> of the Storage account of the environment (05 §13.5). Entra ID only (the account has no shared keys): today
/// Bicep gives the API and the worker Storage Blob Data Contributor on the container, which 23c replaces with roles of their own with the exact data actions
/// (the tags among them). One per scope, of its tenant. The container is made private by Bicep (<c>publicAccess: 'None'</c>, account without public access
/// and without versioning) and this store never creates it: a container that is not there is a configuration that is wrong, and an error, never "no photo"
/// nor "already deleted".
/// </summary>
/// <param name="container">The client of the container.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
internal sealed class BlobSelfieStore(BlobContainerClient container, ITenantContext tenantContext) : ISelfieBlobStore
{
    /// <inheritdoc />
    public async Task<SelfieBlobWrite> WriteOnceAsync(string path, ReadOnlyMemory<byte> ciphertext, Instant retainUntil, CancellationToken cancellationToken)
    {
        var blob = container.GetBlockBlobClient(SelfieBlobs.BlobName(Checked(path)));

        // Only what the encryption of the blobs gives: a selfie in the clear (a JPEG starts with FF D8) never reaches the container.
        if (ciphertext.Length <= ObjectEncryptor.Overhead || ciphertext.Length > SelfieBlobs.MaxCiphertextBytes || ciphertext.Span[0] != ObjectEncryptor.FormatVersion)
        {
            throw new ArgumentException("The bytes are not an encrypted selfie.", nameof(ciphertext));
        }

        var options = new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            HttpHeaders = new BlobHttpHeaders { ContentType = SelfieBlobs.ContentType },
            Tags = new Dictionary<string, string> { [SelfieBlobs.RetainUntilTag] = SelfieBlobs.RetainUntilValue(retainUntil) },

            // The service checks the MD5 of what it received before it keeps the blob: a byte changed on the way is refused, never stored.
            TransferValidation = new UploadTransferValidationOptions { ChecksumAlgorithm = StorageChecksumAlgorithm.MD5 },
        };
        try
        {
            // One Put Blob: the blob is there whole or not at all. When its answer is lost, the client of Storage sends it again, and the retry meets the blob
            // that the first one wrote (409), which is compared below.
            using var content = new MemoryStream(ciphertext.ToArray(), writable: false);
            var written = await blob.UploadAsync(content, options, cancellationToken).ConfigureAwait(false);
            return new SelfieBlobWrite(SelfieBlobWriteOutcome.Created, written.Value.ETag.ToString());
        }
        catch (RequestFailedException exception) when (IsAlreadyThere(exception))
        {
            return await CompareAsync(blob, ciphertext, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            // Any failure, a 4xx too: the client of Storage retried on its own, and the answer to the last send says nothing of an earlier one.
            throw new SelfieStorageException(mayHaveBeenApplied: true, exception);
        }
    }

    /// <inheritdoc />
    public async Task<SelfieBlobContent?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(SelfieBlobs.BlobName(Checked(path)));
        try
        {
            return await DownloadAsync(blob, cancellationToken).ConfigureAwait(false) switch
            {
                null => null,
                { Content: { } content } found => new SelfieBlobContent(content, found.ETag),
                _ => throw new InvalidDataException("The blob is larger than any encrypted selfie."),
            };
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            throw new SelfieStorageException(mayHaveBeenApplied: false, exception);
        }
    }

    /// <inheritdoc />
    public async Task<SelfieBlobDeletion> DeleteAsync(string path, string ifMatch, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(SelfieBlobs.BlobName(Checked(path)));

        // There is no deletion without the entity tag of the object: never an unconditional one, and never "*" (any object at the path).
        ArgumentException.ThrowIfNullOrWhiteSpace(ifMatch);
        if (ifMatch.Trim() == ETag.All.ToString())
        {
            throw new ArgumentException("A selfie is deleted only with the entity tag of its object.", nameof(ifMatch));
        }

        try
        {
            await blob.DeleteAsync(DeleteSnapshotsOption.IncludeSnapshots, new BlobRequestConditions { IfMatch = new ETag(ifMatch) }, cancellationToken).ConfigureAwait(false);
            return SelfieBlobDeletion.Deleted;
        }
        catch (RequestFailedException exception) when (IsBlobNotFound(exception))
        {
            // Only the blob missing: a container that is not there is not "already deleted" (it stays an error, below).
            return SelfieBlobDeletion.NotFound;
        }
        catch (RequestFailedException exception) when (exception.Status == 412 && exception.ErrorCode == BlobErrorCode.ConditionNotMet)
        {
            // If-Match fails both for another blob and, in some services, for no blob at all (RFC 9110 §13.1.1): which one, Storage says.
            return await IsThereAsync(blob, cancellationToken).ConfigureAwait(false) ? SelfieBlobDeletion.NotTheSameObject : SelfieBlobDeletion.NotFound;
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            // Any failure, a 4xx too: a send whose answer was lost may have deleted the blob before the retry that failed.
            throw new SelfieStorageException(mayHaveBeenApplied: true, exception);
        }
    }

    // After a 412: true when there is a blob at the path (not the one of the entity tag), false only when Storage says BlobNotFound. The ExistsAsync of the
    // client is not used: it also says false for ContainerNotFound, which is a configuration that is wrong, not a blob already gone.
    private static async Task<bool> IsThereAsync(BlobBaseClient blob, CancellationToken cancellationToken)
    {
        try
        {
            await blob.GetPropertiesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException exception) when (IsBlobNotFound(exception))
        {
            return false;
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            throw new SelfieStorageException(mayHaveBeenApplied: true, exception);
        }
    }

    private static bool IsBlobNotFound(RequestFailedException exception) => exception.Status == 404 && exception.ErrorCode == BlobErrorCode.BlobNotFound;

    // 409 BlobAlreadyExists is the answer of Put Blob with If-None-Match: * to a path that has a blob; 412 ConditionNotMet, of the same condition elsewhere.
    private static bool IsAlreadyThere(RequestFailedException exception) =>
        (exception.Status == 409 && exception.ErrorCode == BlobErrorCode.BlobAlreadyExists)
        || (exception.Status == 412 && exception.ErrorCode == BlobErrorCode.ConditionNotMet);

    // The blob that was there: the same bytes are this write, sent before; any other bytes (larger than any selfie, too) are another one, left as they are,
    // and its entity tag is not given back (it would let the caller delete an object that is not its own).
    private static async Task<SelfieBlobWrite> CompareAsync(BlobBaseClient blob, ReadOnlyMemory<byte> ciphertext, CancellationToken cancellationToken)
    {
        Downloaded? existing;
        try
        {
            existing = await DownloadAsync(blob, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsStorageFailure(exception, cancellationToken))
        {
            throw new SelfieStorageException(mayHaveBeenApplied: true, exception);
        }

        // There a moment ago and gone now: what is at the path is not known, so it is neither stored nor a conflict.
        var found = existing ?? throw new SelfieStorageException("The selfie was at its path and is gone: the write is reconciled.");
        return found.Content is { } content && CryptographicOperations.FixedTimeEquals(content, ciphertext.Span)
            ? new SelfieBlobWrite(SelfieBlobWriteOutcome.AlreadyStored, found.ETag)
            : new SelfieBlobWrite(SelfieBlobWriteOutcome.Conflict, ETag: null);
    }

    // The blob whole, with the entity tag of the same answer; its content is null when it is larger than the largest encrypted selfie, which is detected
    // without reading more than that and one buffer, whatever its declared length says. Null for BlobNotFound only.
    private static async Task<Downloaded?> DownloadAsync(BlobBaseClient blob, CancellationToken cancellationToken)
    {
        BlobDownloadStreamingResult download;
        try
        {
            download = (await blob.DownloadStreamingAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Value;
        }
        catch (RequestFailedException exception) when (IsBlobNotFound(exception))
        {
            return null;
        }

        using (download)
        {
            var etag = download.Details.ETag.ToString();
            if (download.Details.ContentLength > SelfieBlobs.MaxCiphertextBytes)
            {
                return new Downloaded(null, etag);
            }

            using var bytes = new MemoryStream((int)download.Details.ContentLength);
            var buffer = new byte[81_920];
            int read;
            while ((read = await download.Content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (bytes.Length + read > SelfieBlobs.MaxCiphertextBytes)
                {
                    return new Downloaded(null, etag);
                }

                bytes.Write(buffer, 0, read);
            }

            return new Downloaded(bytes.ToArray(), etag);
        }
    }

    // A failure of Storage or of the way to it (an answer that is not the request's, a lost connection, the timeout of the client, the retries exhausted).
    // The caller cancelling is not one: it is thrown as it comes, and after a write or a deletion it leaves the outcome as unknown as a failure does.
    private static bool IsStorageFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is RequestFailedException or AggregateException or IOException
        || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private TenantId Tenant =>
        tenantContext.TenantId ?? throw new InvalidOperationException("The selfies are written and read in the scope of their tenant.");

    // The path is not logged nor put in the message: it carries the tenant (no personal data, but no reason to spread it either).
    private string Checked(string path) =>
        SelfieBlobs.IsUnderTenant(path, Tenant) ? path : throw new ArgumentException("The path is not of a selfie of the tenant of the scope.", nameof(path));

    private sealed record Downloaded(byte[]? Content, string ETag);
}
