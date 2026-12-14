using System.Globalization;

namespace Jornada.Modules.Compliance.Domain.Arco;

/// <summary>
/// The folio of an ARCO request (06 ENT-ArcoRequest <c>Folio</c> vc(16); D56: "con folio"): what the person, HR and the administrative tool name it by.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> <c>A-</c> and the number of the request in its tenant, with at least four digits (<c>A-0007</c>, as the example of N-32 in 09). The
/// number is a sequence of the tenant that persistence assigns (33b-2: unique per tenant), so the folio says nothing about the person; it fits the column up
/// to fourteen digits.
/// </remarks>
internal static class ArcoFolio
{
    /// <summary>The length of 06 <c>Folio</c> vc(16).</summary>
    public const int MaxLength = 16;

    /// <summary>The largest number a folio holds: fourteen digits after <c>A-</c>.</summary>
    public const long MaxNumber = 99_999_999_999_999;

    private const string Prefix = "A-";

    private const int MinDigits = 4;

    /// <summary>The folio of the request number <paramref name="number"/> of its tenant.</summary>
    /// <param name="number">The number, from 1 to <see cref="MaxNumber"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The number is outside that range.</exception>
    public static string Format(long number)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, MaxNumber);
        return Prefix + number.ToString("D" + MinDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    /// <summary>Whether <paramref name="folio"/> is a folio as <see cref="Format"/> writes it.</summary>
    /// <param name="folio">The text.</param>
    public static bool IsWellFormed(string? folio)
    {
        if (folio is null || folio.Length > MaxLength || !folio.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var digits = folio.AsSpan(Prefix.Length);
        if (digits.Length < MinDigits || digits.ContainsAnyExceptInRange('0', '9'))
        {
            return false;
        }

        var number = long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        return number >= 1 && string.Equals(Format(number), folio, StringComparison.Ordinal);
    }
}
