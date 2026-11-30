using System.Security.Cryptography;
using System.Text;

namespace Jornada.Identity.Security;

/// <summary>The hash of a security stamp: what a cookie or a token carries to be bound to it, so the stamp itself never leaves the server.</summary>
internal static class SecurityStampHash
{
    public static string Of(string? stamp) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp ?? string.Empty)));
}
