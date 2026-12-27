using Jornada.Infrastructure.Encryption;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Infrastructure.Selfies;

/// <summary>
/// What the store of the selfies knows of the container <c>selfies</c> (05 §13.5) without owning the form of a path: its name, the sizes of 06, the prefix
/// of a tenant that it checks before any request (05 §4.5 (6)) and the index tag <c>retainUntil</c> (05 §7.5, §13.5). The exact form
/// (<c>selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin</c>) belongs to TimeTracking, which checks it before it calls the store.
/// </summary>
public static class SelfieBlobs
{
    /// <summary>The container of the selfies, and the first segment of every path that a row keeps (06 <c>BlobPath</c>).</summary>
    public const string Container = "selfies";

    /// <summary>The largest selfie in the clear (06 <c>CK_PunchEvidence_Size BETWEEN 1 AND 2097152</c>, SEC-043: 2 MB).</summary>
    public const int MaxPlaintextBytes = 2_097_152;

    /// <summary>The largest blob: the largest selfie and what its encryption adds.</summary>
    public const int MaxCiphertextBytes = MaxPlaintextBytes + ObjectEncryptor.Overhead;

    /// <summary>The name of the index tag that the retention of the selfies queries (05 §7.5 and §13.5).</summary>
    public const string RetainUntilTag = "retainUntil";

    /// <summary>The media type of every blob: ciphertext.</summary>
    public const string ContentType = "application/octet-stream";

    // Fixed width, so the order of the text is the order of the instants: the tag queries of Blob Storage compare strings.
    private static readonly InstantPattern TagPattern = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>
    /// Whether <paramref name="path"/> lies under the folder of <paramref name="tenant"/> in the container, <c>selfies/{tenantId}/</c>, with the tenant in its
    /// canonical form and only lower-case letters, digits, hyphens, dots and single slashes after it (no <c>..</c>, no empty segment): the check of 05 §4.5 (6)
    /// that every store of the repository makes before it calls Storage.
    /// </summary>
    public static bool IsUnderTenant(string? path, TenantId tenant)
    {
        var prefix = $"{Container}/{tenant.Value:D}/";
        if (path is null || tenant.Value == Guid.Empty || !path.StartsWith(prefix, StringComparison.Ordinal) || path.Length == prefix.Length)
        {
            return false;
        }

        var rest = path.AsSpan(prefix.Length);
        foreach (var character in rest)
        {
            if (character is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '.' or '/'))
            {
                return false;
            }
        }

        return !rest.Contains("..", StringComparison.Ordinal) && !rest.Contains("//", StringComparison.Ordinal) && rest[0] != '/' && rest[^1] != '/';
    }

    /// <summary>The name of the blob of <paramref name="path"/> in the container: the path without its first segment.</summary>
    public static string BlobName(string path) => path[(Container.Length + 1)..];

    /// <summary>
    /// The value of the tag <c>retainUntil</c>: the instant in UTC, to the millisecond (as 06 keeps <c>RetainUntilUtc</c>), rounded up so the tag never says
    /// earlier than the row.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The instant is outside the years 1 to 9999, where the text would not sort.</exception>
    public static string RetainUntilValue(Instant retainUntil)
    {
        var ticks = retainUntil.ToUnixTimeTicks();
        var rest = ticks % NodaConstants.TicksPerMillisecond;
        var rounded = Instant.FromUnixTimeTicks(rest == 0 ? ticks : ticks + (rest > 0 ? NodaConstants.TicksPerMillisecond - rest : -rest));
        var year = rounded.InUtc().Year;
        return year is >= 1 and <= 9999
            ? TagPattern.Format(rounded)
            : throw new ArgumentOutOfRangeException(nameof(retainUntil), "The retention of a selfie ends between the years 1 and 9999.");
    }
}
