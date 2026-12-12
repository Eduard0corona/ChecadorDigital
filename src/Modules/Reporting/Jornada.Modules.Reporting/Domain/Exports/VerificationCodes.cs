using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>
/// The code of verification of an evidence package (07 <c>V7Q2-K9M4-XP3D</c>, the <c>verificationCode</c> of <c>jornada-manifest/v1</c>; BLK-F1-030
/// part 30d-1): 12 characters of Crockford's base32 (the digits and the capital letters without I, L, O and U) drawn by a cryptographic generator, in three
/// groups of 4 joined by hyphens. <c>SUPUESTO</c> of the plan: at random and not derived from the content, since it is the key of <c>/verify</c>
/// (BLK-F1-031) and the manifest that declares it cannot contain its own hash. 60 bits: a code cannot be guessed, and two packages of a tenant do not
/// share one in practice; the uniqueness that <c>/verify</c> needs is for its own index (BLK-F1-031).
/// </summary>
internal static partial class VerificationCodes
{
    /// <summary>Crockford's base32, in the order of its values.</summary>
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>The characters of a code, without its hyphens.</summary>
    public const int Characters = 12;

    /// <summary>A new code.</summary>
    public static string New()
    {
        var characters = RandomNumberGenerator.GetString(Alphabet, Characters);
        return string.Join('-', characters[..4], characters[4..8], characters[8..]);
    }

    /// <summary>Whether <paramref name="code"/> has the form of a code: <c>^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}$</c>.</summary>
    /// <param name="code">The text.</param>
    public static bool IsValid(string? code) => code is not null && Form().IsMatch(code);

    [GeneratedRegex("^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Form();
}
