using System.Diagnostics.CodeAnalysis;

namespace Jornada.Identity.Security;

/// <summary>
/// The mobile numbers of the accounts, always stored in E.164 (<c>+525512345678</c>): the sign-in with a code (UX-130, "Correo o celular") looks the account
/// up by the exact number, and the database refuses any other form (<c>CK_User_PhoneNumber</c>).
/// </summary>
/// <remarks>
/// SUPUESTO: ten digits without a country code are a Mexican number (+52), the way people write them; a number of another country starts with <c>+</c>. The
/// mobile prefix <c>1</c> after +52 (abolished in 2019, still typed) is dropped: <c>+52 1 55…</c> is the same line as <c>+52 55…</c>.
/// </remarks>
internal static class PhoneNumbers
{
    private const string MexicoCode = "52";

    /// <summary>The E.164 form of a number as a person types it (spaces, dashes, dots and parentheses are formatting), or false when it is not a number.</summary>
    public static bool TryNormalize(string? typed, [NotNullWhen(true)] out string? e164)
    {
        e164 = null;
        if (string.IsNullOrWhiteSpace(typed))
        {
            return false;
        }

        var trimmed = typed.Trim();
        var international = trimmed.StartsWith('+');
        var rest = international ? trimmed[1..] : trimmed;
        if (rest.Any(static character => !char.IsAsciiDigit(character) && character is not (' ' or '-' or '.' or '(' or ')')))
        {
            return false;
        }

        var digits = new string([.. rest.Where(char.IsAsciiDigit)]);
        if (!international)
        {
            if (digits.Length != 10)
            {
                return false;
            }

            digits = MexicoCode + digits;
        }
        else if (digits.Length == 13 && digits.StartsWith(MexicoCode + "1", StringComparison.Ordinal))
        {
            digits = MexicoCode + digits[3..];
        }

        if (digits.Length is < 8 or > 15 || digits[0] == '0')
        {
            return false;
        }

        e164 = "+" + digits;
        return true;
    }
}
