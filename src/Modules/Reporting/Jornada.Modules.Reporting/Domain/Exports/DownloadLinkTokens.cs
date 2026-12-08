using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using NodaTime;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>The file a download token opens, and for whom (06 ENT-ExportJob: "tokens HMAC ligados a usuario, tenant y archivo").</summary>
/// <param name="TenantId">The tenant of the export.</param>
/// <param name="UserId">The user the link was issued to; the download also needs their session (07: "exige sesión y token vigente").</param>
/// <param name="ExportJobId">The export.</param>
/// <param name="FileName">The file of the export (06 ENT-ExportFile, part of its key).</param>
internal sealed record DownloadLinkClaims(Guid TenantId, Guid UserId, Guid ExportJobId, string FileName);

/// <summary>A token and when it stops opening its file.</summary>
/// <param name="Token">The token, safe in a query string.</param>
/// <param name="ExpiresAt">
/// When it stops opening the file (07 <c>expiresAt</c>), a whole millisecond: it opens it before that instant, never at it, as the files of an export
/// expire (<see cref="ExportJobs.FilesAvailable"/>).
/// </param>
internal sealed record DownloadLink(string Token, Instant ExpiresAt);

/// <summary>What a token is worth for a request.</summary>
internal enum DownloadLinkVerdict
{
    /// <summary>It was issued for this file and this user, and it is in force.</summary>
    Valid,

    /// <summary>It was issued for this file and this user, but it expired (07 <c>DownloadLinkExpired</c>, 410: ask for another).</summary>
    Expired,

    /// <summary>It is not a token issued for this file and this user, or it is not a token at all.</summary>
    Invalid,
}

/// <summary>
/// The download links of an export (D39, SEC-054, TST-086): a token that opens one file for one user of one tenant for at most 24 hours, and never after
/// the file expires. It is not stored: it carries its expiry and an HMAC-SHA256 over the file, the user, the tenant and that expiry, so only the key can
/// make one, and the link is issued again whenever it is asked for while the file exists. Each issue and each download goes to the log (part 29i).
/// </summary>
/// <remarks>
/// The token is <c>base64url(version ‖ expiry in Unix milliseconds, big endian ‖ HMAC)</c>: no identifier travels in it (they are in the route), and the HMAC is
/// checked before the expiry, so a forged token is <see cref="DownloadLinkVerdict.Invalid"/>, never <see cref="DownloadLinkVerdict.Expired"/>. The key
/// comes from Key Vault (part 29i); a new key makes the links already issued invalid, and they are issued again.
/// </remarks>
internal static class DownloadLinkTokens
{
    /// <summary>The longest life of a link (D39: "≤ 24 h").</summary>
    public static readonly Duration MaxLifetime = Duration.FromHours(24);

    /// <summary>The shortest key, in bytes: the size of the HMAC-SHA256.</summary>
    public const int MinKeyLength = 32;

    private const byte Version = 1;

    private const int MacLength = 32;

    private const int TokenLength = 1 + sizeof(long) + MacLength;

    private static readonly byte[] Domain = Encoding.UTF8.GetBytes("jornada-export-download/v1");

    /// <summary>
    /// A link for <paramref name="claims"/> issued at <paramref name="now"/>: it expires 24 hours later, rounded down to the millisecond so it never lasts
    /// more, or when the file expires if that comes first, so it never opens a file that already expired.
    /// </summary>
    /// <remarks>
    /// 06 <c>ExpiresAtUtc</c> is <c>datetime2(3)</c>, a whole millisecond: while the file exists a link can always be issued, and it is in force when it is
    /// born. The exception is for a caller that asks after the file expired; part 29i answers <c>ExportFileExpired</c> before, with
    /// <see cref="ExportJobs.LinkRefusal"/>.
    /// </remarks>
    /// <param name="key">The key of the links, at least <see cref="MinKeyLength"/> bytes.</param>
    /// <param name="claims">The file and its user.</param>
    /// <param name="now">Now.</param>
    /// <param name="fileExpiresAt">When the file expires (06 <c>ExpiresAtUtc</c>), after <paramref name="now"/>.</param>
    public static DownloadLink Issue(ReadOnlySpan<byte> key, DownloadLinkClaims claims, Instant now, Instant fileExpiresAt)
    {
        CheckKey(key);
        ArgumentNullException.ThrowIfNull(claims);
        var expiry = Math.Min((now + MaxLifetime).ToUnixTimeMilliseconds(), fileExpiresAt.ToUnixTimeMilliseconds());
        var expiresAt = Instant.FromUnixTimeMilliseconds(expiry);
        if (expiresAt <= now)
        {
            throw new InvalidOperationException("A download link is issued only while its file exists.");
        }

        Span<byte> token = stackalloc byte[TokenLength];
        token[0] = Version;
        BinaryPrimitives.WriteInt64BigEndian(token[1..], expiry);
        Mac(key, claims, expiry, token[(1 + sizeof(long))..]);
        return new DownloadLink(Base64Url.EncodeToString(token), expiresAt);
    }

    /// <summary>What <paramref name="token"/> is worth for <paramref name="claims"/> at <paramref name="now"/>: in force before its expiry, not at it.</summary>
    /// <param name="key">The key of the links.</param>
    /// <param name="token">The token of the query string.</param>
    /// <param name="claims">The file of the route and the user of the session.</param>
    /// <param name="now">Now.</param>
    public static DownloadLinkVerdict Verify(ReadOnlySpan<byte> key, string? token, DownloadLinkClaims claims, Instant now)
    {
        CheckKey(key);
        ArgumentNullException.ThrowIfNull(claims);
        Span<byte> bytes = stackalloc byte[TokenLength + 1];
        if (string.IsNullOrEmpty(token)
            || !Base64Url.IsValid(token)
            || !Base64Url.TryDecodeFromChars(token, bytes, out var written)
            || written != TokenLength
            || bytes[0] != Version)
        {
            return DownloadLinkVerdict.Invalid;
        }

        var expiry = BinaryPrimitives.ReadInt64BigEndian(bytes[1..]);
        Span<byte> expected = stackalloc byte[MacLength];
        Mac(key, claims, expiry, expected);
        if (!CryptographicOperations.FixedTimeEquals(expected, bytes.Slice(1 + sizeof(long), MacLength)))
        {
            return DownloadLinkVerdict.Invalid;
        }

        return now < Instant.FromUnixTimeMilliseconds(expiry) ? DownloadLinkVerdict.Valid : DownloadLinkVerdict.Expired;
    }

    private static void Mac(ReadOnlySpan<byte> key, DownloadLinkClaims claims, long expiry, Span<byte> destination)
    {
        var fileName = Encoding.UTF8.GetBytes(claims.FileName);
        var message = new byte[Domain.Length + (3 * 16) + sizeof(long) + sizeof(int) + fileName.Length];
        var span = message.AsSpan();
        Domain.CopyTo(span);
        var at = Domain.Length;
        claims.TenantId.TryWriteBytes(span[at..], bigEndian: true, out _);
        claims.UserId.TryWriteBytes(span[(at + 16)..], bigEndian: true, out _);
        claims.ExportJobId.TryWriteBytes(span[(at + 32)..], bigEndian: true, out _);
        at += 48;
        BinaryPrimitives.WriteInt64BigEndian(span[at..], expiry);
        BinaryPrimitives.WriteInt32BigEndian(span[(at + sizeof(long))..], fileName.Length);
        fileName.CopyTo(span[(at + sizeof(long) + sizeof(int))..]);
        HMACSHA256.HashData(key, message, destination);
    }

    private static void CheckKey(ReadOnlySpan<byte> key)
    {
        if (key.Length < MinKeyLength)
        {
            throw new InvalidOperationException($"The key of the download links has {key.Length} bytes; it needs at least {MinKeyLength}.");
        }
    }
}
