using System.Text.RegularExpressions;

namespace Jornada.Modules.Platform.Contracts.PublicVerification;

/// <summary>
/// The rules of the public registry of verification that both sides of <see cref="RegisterPublicVerificationV1"/> apply (06 ENT-PublicVerificationRecord;
/// BLK-F1-031 part 31d): the form of a code, and which name of the employer a third party may see.
/// </summary>
public static partial class PublicVerifications
{
    /// <summary>The longest code the registry keeps (06 <c>Code</c> vc(16)); a code of today has 14 characters.</summary>
    public const int MaxCodeLength = 16;

    /// <summary>The longest legal name (06 <c>EmployerLegalName</c> nvc(254), as 06 ENT-Employer <c>LegalName</c>).</summary>
    public const int MaxEmployerLegalNameLength = 254;

    /// <summary>The bytes of the SHA-256 of a manifest (06 <c>ManifestSha256</c> b32).</summary>
    public const int ManifestSha256Length = 32;

    /// <summary>The characters of the RFC of a persona moral; that of a persona física has 13 (06 ENT-Employer <c>CK_Employer_Rfc</c>).</summary>
    public const int LegalEntityRfcLength = 12;

    /// <summary>
    /// Whether <paramref name="code"/> has the form of a code of verification as a document prints it: 12 characters of Crockford's base32 in capitals, in
    /// three groups of 4 joined by hyphens (<c>V7Q2-K9M4-XP3D</c>, the <c>verificationCode</c> of <c>jornada-manifest/v1</c>). The normalization of what a
    /// person types (lower case, the aliases of Crockford, spaces) belongs to the page of verification, not to the registry.
    /// </summary>
    /// <param name="code">The text.</param>
    public static bool IsCode(string? code) => code is not null && CodeForm().IsMatch(code);

    /// <summary>
    /// The name of the employer the registry may show (06 ENT-PublicVerificationRecord <c>EmployerLegalName</c>): its legal name when it is a persona moral,
    /// whose RFC has 12 characters; null for a persona física, whose RFC has 13 and whose name is personal data, so a third party reads only "Patrón
    /// registrado". Null too, conservatively, for an RFC of any other length, a blank name or one longer than the column.
    /// </summary>
    /// <param name="legalName">The legal name of the employer (06 ENT-Employer <c>LegalName</c>).</param>
    /// <param name="rfc">Its RFC (06 ENT-Employer <c>Rfc</c>).</param>
    public static string? EmployerLegalName(string? legalName, string? rfc) =>
        rfc is { Length: LegalEntityRfcLength } && !string.IsNullOrWhiteSpace(legalName) && legalName.Length <= MaxEmployerLegalNameLength ? legalName : null;

    [GeneratedRegex("^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){2}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex CodeForm();
}
