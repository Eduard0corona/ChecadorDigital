using System.Security.Cryptography;

namespace Jornada.Modules.TimeTracking.Domain.Evidence;

/// <summary>
/// What the server answers to an uploaded selfie (07 <c>PUT /api/v1/punches/{clientPunchId}/selfie</c>), in the order of the checks. The names are the codes
/// of 07 §1.3; the status code is the one 07 gives.
/// </summary>
internal enum SelfieVerdict
{
    /// <summary>The bytes are the signed photo and their structure is within the profile <see cref="JpegStructure"/> walks (204 once stored); that the
    /// entropy-coded data decodes is not checked here (block note, precondition of 23c).</summary>
    Accepted,

    /// <summary>400 <c>ValidationFailed</c>: an empty body, or a <c>Content-Digest</c> missing, malformed or not of the bytes received (the transfer broke; the
    /// device retries); no evidence changes. <c>SUPUESTO:</c> the operation of 07 lists no 400 (recommendation applied, pending formalization; block note).</summary>
    ValidationFailed,

    /// <summary>413 <c>PayloadTooLarge</c>: more than <see cref="SelfieImageInspector.MaxBytes"/> bytes (05 §14, 06 <c>CK SizeBytes</c>).</summary>
    PayloadTooLarge,

    /// <summary>422 <c>SelfieHashMismatch</c>: the bytes arrived whole but they are not the photo whose SHA-256 the device signed in the envelope.</summary>
    SelfieHashMismatch,

    /// <summary>415 <c>UnsupportedMediaType</c>: the signed bytes are not a JPEG of the profile the server accepts, or one it cannot store without changing how
    /// it is shown (<see cref="JpegStructure"/>). Never a <see cref="SelfieHashMismatch"/>.</summary>
    UnsupportedMediaType,
}

/// <summary>The result of <see cref="SelfieImageInspector.Inspect"/>.</summary>
/// <param name="Verdict">What to answer.</param>
/// <param name="Defect">Why the bytes are not a JPEG, with <see cref="SelfieVerdict.UnsupportedMediaType"/>; a code for diagnostics, never a byte of the image.</param>
internal sealed record SelfieInspection(SelfieVerdict Verdict, JpegDefect? Defect = null);

/// <summary>
/// The checks of an uploaded selfie before anything is stored (05 §7.5, SEC-043, 07): size, integrity of the transfer, the hash the device signed, and the real
/// type. The bytes are only read: nothing here logs them, keeps them or puts them in an error.
/// </summary>
/// <remarks>
/// The order is deliberate. Size first (the server can refuse before reading the body). Then <c>Content-Digest</c> (RFC 9530) against the bytes received: when
/// they differ the transfer broke and the device may retry, so it is not a <see cref="SelfieVerdict.SelfieHashMismatch"/>, after which the device stops (07). Then
/// the signed hash (<c>Punch.SelfieSha256</c>, 06), compared in constant time. The JPEG walk comes last: <c>SUPUESTO:</c> the parser only reads bytes the device
/// signed.
/// </remarks>
internal static class SelfieImageInspector
{
    /// <summary>The largest selfie the server accepts: 2 MB, with 1 MB = 1,048,576 bytes (07 §1, 05 §14, 06 <c>CK SizeBytes ≤ 2 MB</c>, SEC-043).</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    private const int Sha256Bytes = 32;

    /// <summary>Inspects an upload.</summary>
    /// <param name="body">The bytes received.</param>
    /// <param name="contentDigest">The <c>Content-Digest</c> header, as 07 fixes it: <c>sha-256=:&lt;base64&gt;:</c>.</param>
    /// <param name="declaredSha256">The SHA-256 the device signed in the envelope of the punch (32 bytes).</param>
    public static SelfieInspection Inspect(ReadOnlySpan<byte> body, string? contentDigest, ReadOnlySpan<byte> declaredSha256)
    {
        if (declaredSha256.Length != Sha256Bytes)
        {
            throw new ArgumentException("The declared hash of a selfie is a SHA-256 of 32 bytes.", nameof(declaredSha256));
        }

        if (body.Length > MaxBytes)
        {
            return new(SelfieVerdict.PayloadTooLarge);
        }

        Span<byte> digest = stackalloc byte[Sha256Bytes];
        Span<byte> computed = stackalloc byte[Sha256Bytes];
        SHA256.HashData(body, computed);
        if (body.IsEmpty || !TryReadContentDigest(contentDigest, digest) || !CryptographicOperations.FixedTimeEquals(digest, computed))
        {
            return new(SelfieVerdict.ValidationFailed);
        }

        if (!CryptographicOperations.FixedTimeEquals(computed, declaredSha256))
        {
            return new(SelfieVerdict.SelfieHashMismatch);
        }

        var walk = JpegStructure.Walk(body);
        return walk.Defect is { } defect ? new(SelfieVerdict.UnsupportedMediaType, defect) : new(SelfieVerdict.Accepted);
    }

    /// <summary>
    /// Reads the SHA-256 of a <c>Content-Digest</c> with exactly the form of 07 (<c>^sha-256=:[A-Za-z0-9+/]{43}=:$</c>): one algorithm, canonical base64 of 32
    /// bytes. Anything else (another algorithm, a list, spaces, an unpadded or non-canonical value) is not read.
    /// </summary>
    internal static bool TryReadContentDigest(string? header, Span<byte> sha256)
    {
        const string Prefix = "sha-256=:";
        if (header is null || header.Length != Prefix.Length + 45 || !header.StartsWith(Prefix, StringComparison.Ordinal) || header[^1] != ':' || header[^2] != '=')
        {
            return false;
        }

        var value = header.AsSpan(Prefix.Length, 44);
        foreach (var c in value[..43])
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '+' && c != '/')
            {
                return false;
            }
        }

        return Convert.TryFromBase64Chars(value, sha256, out var written)
            && written == Sha256Bytes
            && Convert.ToBase64String(sha256).AsSpan().SequenceEqual(value);
    }
}
