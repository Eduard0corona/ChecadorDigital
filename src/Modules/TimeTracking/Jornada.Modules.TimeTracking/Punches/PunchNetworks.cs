using System.Net;
using System.Security.Cryptography;
using System.Text;
using Jornada.Modules.TimeTracking.Persistence;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The network a web punch came from (RF-MAR-016 CA1, 05 §7.6): the address of the client as the trusted proxies gave it (SEC-020, ADR-IMP-001), and the
/// <c>User-Agent</c> of the browser. The address is null when the proxies did not say who called; the punch is recorded all the same (D18).
/// </summary>
/// <param name="Address">The address of the client; null when unknown.</param>
/// <param name="UserAgent">The <c>User-Agent</c> header as it came; null or empty when the browser sent none.</param>
internal sealed record ClientNetwork(IPAddress? Address, string? UserAgent)
{
    /// <summary>A punch whose network is not known (a test of the path, a channel without a browser).</summary>
    public static ClientNetwork Unknown { get; } = new(null, null);
}

/// <summary>
/// The address and the <i>user-agent</i> of a web punch as the punch path keeps them (06 ENT-PunchNetwork, 05 §7.6): in clear in <c>time.PunchNetwork</c>,
/// which the retention deletes after a year, and only their commitment in the punch and in its entry <c>PunchRecorded</c> (<c>ipCommitment</c>).
/// </summary>
internal static class PunchNetworks
{
    /// <summary>The longest <i>user-agent</i> kept (06 <c>UserAgent nvc(256)</c>); a longer one is cut.</summary>
    public const int UserAgentMaxLength = 256;

    /// <summary>The length of the salt of the commitment (06 <c>IpSalt b32</c>).</summary>
    public const int SaltLength = 32;

    /// <summary>
    /// R-IP by default (06 §8: "IP · 1 año · DELETE"): when the row is due for the retention. The retention job reads the period in force from
    /// <c>compl.RetentionPolicy</c> when it arrives with its block; this only fills <c>RetainUntilUtc</c>, as 06 asks.
    /// </summary>
    public const int RetentionYears = 1;

    /// <summary>A new row for <paramref name="punch"/>, with a new random salt.</summary>
    /// <param name="punch">The punch.</param>
    /// <param name="address">The address of the client.</param>
    /// <param name="userAgent">The <c>User-Agent</c> of the browser.</param>
    /// <param name="isAnonymizer">Whether the address is in the local base of the networks of anonymizers (F12, BLK-F1-007 part 7d).</param>
    /// <param name="capturedAtUtc">When the server received the punch.</param>
    public static PunchNetwork New(Guid punch, IPAddress address, string? userAgent, bool isAnonymizer, DateTime capturedAtUtc) => new()
    {
        PunchId = punch,
        CapturedAtUtc = capturedAtUtc,
        IpAddress = Bytes(address),
        IpSalt = RandomNumberGenerator.GetBytes(SaltLength),
        UserAgent = UserAgentOf(userAgent),
        IsAnonymizer = isAnonymizer,
        RetainUntilUtc = capturedAtUtc.AddYears(RetentionYears),
    };

    /// <summary>
    /// <c>HMAC-SHA256(key = salt, msg = UTF-8(text of the address))</c> (05 §5.3, ADR-004): the <c>IpCommitment</c> of the punch and the <c>ipCommitment</c>
    /// of its entry. <c>SUPUESTO:</c> 05 gives the form of the message only for the location; for the address it is its text as <see cref="Text"/> writes it.
    /// </summary>
    public static byte[] Commitment(byte[] salt, IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(salt);
        return HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(Text(address)));
    }

    /// <summary>
    /// The text of an address that the commitment covers: IPv4 in dotted decimal, IPv6 as .NET writes it (compressed and in lower case), never with the
    /// zone of a link; an IPv4 address mapped in IPv6 is its IPv4 address.
    /// </summary>
    public static string Text(IPAddress address) => new IPAddress(Bytes(address)).ToString();

    /// <summary>The bytes kept in <c>IpAddress</c>: 4 for IPv4 (an IPv4 address mapped in IPv6 too), 16 for IPv6, in network order.</summary>
    public static byte[] Bytes(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).GetAddressBytes();
    }

    /// <summary>
    /// The <i>user-agent</i> as the column keeps it: empty without one, and cut at <see cref="UserAgentMaxLength"/> UTF-16 code units, one less when the cut
    /// would split a character outside the basic plane.
    /// </summary>
    public static string UserAgentOf(string? userAgent)
    {
        if (string.IsNullOrEmpty(userAgent))
        {
            return string.Empty;
        }

        if (userAgent.Length <= UserAgentMaxLength)
        {
            return userAgent;
        }

        var length = char.IsHighSurrogate(userAgent[UserAgentMaxLength - 1]) ? UserAgentMaxLength - 1 : UserAgentMaxLength;
        return userAgent[..length];
    }
}
