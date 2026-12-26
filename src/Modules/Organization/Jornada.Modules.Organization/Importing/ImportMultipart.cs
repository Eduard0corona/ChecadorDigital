using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Jornada.Modules.Organization.Importing;

/// <summary>What the body of <c>POST /imports</c> carried: the kind and the hash and size of its file, whose bytes went to the destination.</summary>
/// <param name="Kind">The value of the field <c>kind</c>, as it came.</param>
/// <param name="FileSha256">The SHA-256 of the bytes of the file.</param>
/// <param name="FileBytes">How many bytes the file had.</param>
internal sealed record ImportBody(string Kind, byte[] FileSha256, long FileBytes);

/// <summary>The body or the file is over its limit (07 §1.11: 413 <c>PayloadTooLarge</c>). No data of the request in the exception.</summary>
internal sealed class ImportBodyTooLargeException : Exception
{
    public ImportBodyTooLargeException()
        : base("The body of the upload is over its limit.")
    {
    }

    public ImportBodyTooLargeException(string message)
        : base(message)
    {
    }

    public ImportBodyTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The multipart is not the one of an upload (07 §1.11: 400 <c>ValidationFailed</c>). No data of the request in the exception.</summary>
internal sealed class ImportBodyMalformedException : Exception
{
    public ImportBodyMalformedException()
        : base("The body of the upload is not a valid multipart of an import.")
    {
    }

    public ImportBodyMalformedException(string message)
        : base(message)
    {
    }

    public ImportBodyMalformedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Reads the body of <c>POST /imports</c> (07 §1.11, D57; BLK-F1-009 part 9f-2a): a <c>multipart/form-data</c> with the field <c>kind</c> and one part of
/// file (<c>file</c>, with a file name), in any order and nothing else. It never copies the body to memory: the file goes to the destination as it arrives
/// while its SHA-256 and its size are computed, the whole body is counted (headers and every part), and past a limit it stops at once. Nothing it reads is
/// logged nor put in an exception: the rows of the file are personal data, and the name of the file is never kept.
/// </summary>
internal static class ImportMultipart
{
    // The buffer of the copy of the file: the size of a read of the body.
    private const int ChunkBytes = 64 * 1024;

    // The longest boundary of RFC 2046 §5.1.1.
    private const int MaxBoundaryLength = 70;

    /// <summary>The boundary of a <c>multipart/form-data</c> content type, or null when it is another type or has none (415).</summary>
    public static string? Boundary(string? contentType)
    {
        if (!MediaTypeHeaderValue.TryParse(contentType, out var media)
            || !media.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var boundary = HeaderUtilities.RemoveQuotes(media.Boundary).Value;
        return boundary is { Length: > 0 and <= MaxBoundaryLength } ? boundary : null;
    }

    /// <summary>
    /// Reads <paramref name="body"/> to its end, writing the bytes of the file to <paramref name="destination"/> and calling
    /// <paramref name="progress"/> after each piece written (the renewal of the leases).
    /// </summary>
    /// <exception cref="ImportBodyTooLargeException">The body passed <see cref="ImportVocabulary.MaxBodyBytes"/> or the file <see cref="ImportVocabulary.MaxFileBytes"/>.</exception>
    /// <exception cref="ImportBodyMalformedException">The multipart is malformed, misses a part, repeats one or brings another.</exception>
    public static async Task<ImportBody> ReadAsync(
        Stream body, string boundary, Stream destination, Func<CancellationToken, ValueTask> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentException.ThrowIfNullOrEmpty(boundary);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(progress);

        var counted = new CountedStream(body, ImportVocabulary.MaxBodyBytes);
        try
        {
            return await SectionsAsync(new MultipartReader(boundary, counted), destination, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (ImportBodyMalformedException) when (!cancellationToken.IsCancellationRequested)
        {
            // 07 §1.11: a malformed multipart over the size is a 413, and only one within it a 400. Where the reading stopped says nothing about the rest,
            // so the rest is counted (never kept) up to the limit: past it, the count throws ImportBodyTooLargeException.
            await DrainAsync(counted, cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<ImportBody> SectionsAsync(
        MultipartReader reader, Stream destination, Func<CancellationToken, ValueTask> progress, CancellationToken cancellationToken)
    {
        string? kind = null;
        (byte[] Sha256, long Bytes)? file = null;
        try
        {
            while (await reader.ReadNextSectionAsync(cancellationToken).ConfigureAwait(false) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                    || disposition is null
                    || !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ImportBodyMalformedException();
                }

                var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
                if (name == ImportVocabulary.KindField && disposition.IsFormDisposition() && kind is null)
                {
                    kind = await KindAsync(section.Body, cancellationToken).ConfigureAwait(false);
                }
                else if (name == ImportVocabulary.FileField && disposition.IsFileDisposition() && file is null)
                {
                    file = await CopyAsync(section.Body, destination, progress, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    throw new ImportBodyMalformedException();
                }
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException && !cancellationToken.IsCancellationRequested)
        {
            // A broken multipart (no closing boundary, headers or a preamble too long, a body that ends early): 400, or 413 if the rest is over the size.
            throw new ImportBodyMalformedException("The body of the upload is not a valid multipart.", exception);
        }

        // SUPUESTO: an empty file is not an import (07 asks for the CSV with its header): 400, like a missing part.
        return kind is not null && file is { Bytes: > 0 } read ? new ImportBody(kind, read.Sha256, read.Bytes) : throw new ImportBodyMalformedException();
    }

    private static async Task DrainAsync(Stream counted, CancellationToken cancellationToken)
    {
        var scratch = new byte[ChunkBytes];
        try
        {
            while (await counted.ReadAsync(scratch, cancellationToken).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (IOException)
        {
            // The client stopped sending: what came is all there is, and it is within the size.
        }
    }

    // The value of the field kind, bounded: read into memory, so never more than the longest kind allows; strict UTF-8.
    private static async Task<string> KindAsync(Stream section, CancellationToken cancellationToken)
    {
        var buffer = new byte[ImportVocabulary.MaxKindBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = await section.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            length += read;
        }

        if (length > ImportVocabulary.MaxKindBytes)
        {
            throw new ImportBodyMalformedException();
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(buffer, 0, length);
        }
        catch (DecoderFallbackException exception)
        {
            throw new ImportBodyMalformedException("The kind of the upload is not UTF-8.", exception);
        }
    }

    private static async Task<(byte[] Sha256, long Bytes)> CopyAsync(
        Stream section, Stream destination, Func<CancellationToken, ValueTask> progress, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[ChunkBytes];
        long total = 0;
        int read;
        while ((read = await section.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > ImportVocabulary.MaxFileBytes)
            {
                throw new ImportBodyTooLargeException();
            }

            hash.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            await progress(cancellationToken).ConfigureAwait(false);
        }

        return (hash.GetHashAndReset(), total);
    }

    /// <summary>The body, read forward only, that counts every byte and stops past its limit (also with <c>Transfer-Encoding: chunked</c>).</summary>
    private sealed class CountedStream(Stream inner, long limit) : Stream
    {
        private long _read;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            // One byte more than the limit is enough to know it is over, without reading the rest of the body.
            var room = (int)Math.Min(buffer.Length, limit - _read + 1);
            var read = await inner.ReadAsync(buffer[..room], cancellationToken).ConfigureAwait(false);
            _read += read;
            if (_read > limit)
            {
                throw new ImportBodyTooLargeException();
            }

            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("The body is read asynchronously.");

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
