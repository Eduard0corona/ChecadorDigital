using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.TimeTracking.Domain.Time;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// The seal of the server over the instant it gave a device (07 §4.1 and §4.7: <c>timeToken = base64url(HMAC-SHA256(K_time, deviceId ‖ serverInstant))</c>),
/// which lets RN-007 trust <c>lastSync.serverInstant</c>: without it an app could invent a past anchor and date an offline punch backwards. Pure: the keys
/// (Key Vault <c>time-token-v{n}</c>, rotated with overlap) come in as arguments; no store, no clock, no log.
/// </summary>
/// <remarks>
/// The message is the UTF-8 of <c>jornada-time-token/v1|{deviceId}|{serverInstant}</c>: a tag that keeps the key from meaning anything else, the device in
/// the lowercase form of 07 <c>Uuid</c> and the instant in the text of 07 <c>Instant</c> (exactly milliseconds and <c>Z</c>), both of fixed length, joined
/// by the <c>|</c> 07 writes in <c>ServerTime.timeToken</c>. The token is the 32 bytes of the HMAC in base64url without padding (43 characters, within the
/// <c>maxLength</c> 128 of 07) and carries no version of the key: the verification tries every key in force. Only the server seals and verifies, so the
/// device never builds this message.
/// </remarks>
internal static class TimeToken
{
    /// <summary>The shortest key accepted: the size of the output of SHA-256 (RFC 2104 §3).</summary>
    public const int MinKeyLength = 32;

    /// <summary>The length of a token: 32 bytes in base64url without padding.</summary>
    public const int Length = 43;

    private const string Tag = "jornada-time-token/v1";

    /// <summary>The token for <paramref name="deviceId"/> and <paramref name="serverInstant"/> with the key in force (what <c>GET /time</c> answers).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The instant is not a whole millisecond of the years 0000 to 9999, so it has no 07 <c>Instant</c>.</exception>
    /// <exception cref="ArgumentException">The key is shorter than <see cref="MinKeyLength"/>.</exception>
    public static string Seal(Guid deviceId, Instant serverInstant, ReadOnlySpan<byte> key)
    {
        if (!HasInstantText(serverInstant))
        {
            throw new ArgumentOutOfRangeException(nameof(serverInstant), "The instant must be a whole millisecond with a text of 07 Instant.");
        }

        RefuseShort(key, nameof(key));
        return Base64Url.EncodeToString(HMACSHA256.HashData(key, Message(deviceId, serverInstant)));
    }

    /// <summary>
    /// The verdict on <paramref name="token"/> for <paramref name="deviceId"/> (the device the server authenticated) and <paramref name="serverInstant"/>
    /// (the one of <c>lastSync</c>): <see cref="TimeTokenVerdict.Missing"/> when null; <see cref="TimeTokenVerdict.Valid"/> when it is the seal of one of
    /// <paramref name="keys"/>; <see cref="TimeTokenVerdict.Invalid"/> otherwise (another device, another instant, an empty or malformed text), which RN-007
    /// turns into <c>TimeUnverifiable</c>, never into a rejection. Every key is tried and compared in constant time, so the time does not tell which key
    /// matched nor how much of the token did.
    /// </summary>
    /// <exception cref="ArgumentException">There is no key, or a key is shorter than <see cref="MinKeyLength"/>: a fault of the configuration.</exception>
    public static TimeTokenVerdict Verify(Guid deviceId, Instant serverInstant, string? token, IReadOnlyList<ReadOnlyMemory<byte>> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            throw new ArgumentException("At least one key of the time token must be in force.", nameof(keys));
        }

        foreach (var key in keys)
        {
            RefuseShort(key.Span, nameof(keys));
        }

        if (token is null)
        {
            return TimeTokenVerdict.Missing;
        }

        // An instant that is not a whole millisecond writes the text of another one (fff truncates): nothing was sealed over it.
        if (!HasInstantText(serverInstant) || StrictBase64Url.Decode(token, HMACSHA256.HashSizeInBytes) is not { Length: HMACSHA256.HashSizeInBytes } received)
        {
            return TimeTokenVerdict.Invalid;
        }

        var message = Message(deviceId, serverInstant);
        Span<byte> expected = stackalloc byte[HMACSHA256.HashSizeInBytes];
        var matched = false;
        foreach (var key in keys)
        {
            HMACSHA256.HashData(key.Span, message, expected);
            matched |= CryptographicOperations.FixedTimeEquals(expected, received);
        }

        return matched ? TimeTokenVerdict.Valid : TimeTokenVerdict.Invalid;
    }

    /// <summary>The bytes the HMAC covers.</summary>
    internal static byte[] Message(Guid deviceId, Instant serverInstant) =>
        Encoding.UTF8.GetBytes($"{Tag}|{deviceId:D}|{EnvelopeV1Reader.InstantText.Format(serverInstant)}");

    private static bool HasInstantText(Instant instant) =>
        instant == Instant.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds())
        && instant >= Instant.FromUtc(0, 1, 1, 0, 0)
        && instant <= Instant.FromUtc(9999, 12, 31, 23, 59, 59).PlusNanoseconds(999_000_000);

    private static void RefuseShort(ReadOnlySpan<byte> key, string parameter)
    {
        if (key.Length < MinKeyLength)
        {
            throw new ArgumentException($"A key of the time token has at least {MinKeyLength} bytes.", parameter);
        }
    }
}
