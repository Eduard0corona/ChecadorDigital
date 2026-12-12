using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Jornada.Infrastructure.Identity.Activation;

/// <summary>
/// The activation code of a worker (05 §8.4, RF-ADM-008): 8 symbols of Crockford's base32, from a cryptographic generator, good for 7 days and one use.
/// The worker gives it with their employee number, and only the HMAC of both is stored (<see cref="ActivationCodeHasher"/>, 06 ENT-ActivationCode).
/// Crockford's alphabet has no I, L, O nor U, so a code read aloud or copied from paper is not ambiguous, and reading normalizes what people confuse:
/// lower case, an O for a zero, an I or an L for a one, and the spaces and hyphens of the grouping.
/// </summary>
public static class ActivationCodes
{
    /// <summary>The number of symbols: 40 bits (05 §8.4).</summary>
    public const int Length = 8;

    /// <summary>Crockford's base32, in the order of its values.</summary>
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>The longest employee number (06 ENT-Employment, the rule of Organization: up to 32 characters).</summary>
    public const int MaxEmployeeNumberLength = 32;

    /// <summary>How long a code is good for (05 §8.4, 06 ENT-ActivationCode).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private static readonly SearchValues<char> Symbols = SearchValues.Create(Alphabet);

    /// <summary>A new code in its canonical form: each symbol drawn uniformly from <see cref="Alphabet"/> by the cryptographic generator.</summary>
    public static string Generate() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>
    /// The canonical form of a code as a person types it, or <see langword="false"/> when it cannot be one: spaces and hyphens anywhere are ignored, the
    /// letters may be lower case, O reads as 0 and I or L as 1 (Crockford). Anything else outside the alphabet, U included, or another length, is not a code.
    /// </summary>
    /// <param name="input">What the person typed or the QR carried.</param>
    /// <param name="code">The 8 symbols in upper case, or <see langword="null"/>.</param>
    public static bool TryNormalize(string? input, [NotNullWhen(true)] out string? code)
    {
        code = null;
        if (input is null || input.Length > 4 * Length)
        {
            return false;
        }

        Span<char> symbols = stackalloc char[Length];
        var count = 0;
        foreach (var character in input)
        {
            if (character is ' ' or '-')
            {
                continue;
            }

            var symbol = char.ToUpperInvariant(character) switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                var upper => upper,
            };
            if (count == Length || !Symbols.Contains(symbol))
            {
                return false;
            }

            symbols[count++] = symbol;
        }

        if (count != Length)
        {
            return false;
        }

        code = new string(symbols);
        return true;
    }

    /// <summary>Whether a value is already a code in its canonical form (8 symbols of <see cref="Alphabet"/>, upper case).</summary>
    public static bool IsCanonical(string? code) =>
        code is { Length: Length } && code.AsSpan().IndexOfAnyExcept(Symbols) < 0;

    /// <summary>The code as it is printed and shown: two groups of four, "K7M2-QX9P".</summary>
    /// <param name="code">A code in its canonical form.</param>
    public static string Display(string code)
    {
        if (!IsCanonical(code))
        {
            throw new ArgumentException("Only a code in its canonical form is displayed.", nameof(code));
        }

        return string.Concat(code.AsSpan(0, 4), "-", code.AsSpan(4));
    }

    /// <summary>
    /// The employee number as the hash takes it, or <see langword="false"/> when it cannot be one: without the spaces around it and in upper case, then
    /// the rule of Organization (a letter or digit first, then letters, digits, <c>_</c>, <c>.</c>, <c>/</c> or <c>-</c>; at most 32).
    /// </summary>
    /// <param name="input">What the person typed or the QR carried.</param>
    /// <param name="employeeNumber">The normalized number, or <see langword="null"/>.</param>
    public static bool TryNormalizeEmployeeNumber(string? input, [NotNullWhen(true)] out string? employeeNumber)
    {
        employeeNumber = null;
        var trimmed = input.AsSpan().Trim();
        if (trimmed.IsEmpty || trimmed.Length > MaxEmployeeNumberLength)
        {
            return false;
        }

        Span<char> upper = stackalloc char[trimmed.Length];
        trimmed.ToUpperInvariant(upper);
        if (!IsLetterOrDigit(upper[0]))
        {
            return false;
        }

        foreach (var character in upper[1..])
        {
            if (!IsLetterOrDigit(character) && character is not ('_' or '.' or '/' or '-'))
            {
                return false;
            }
        }

        employeeNumber = new string(upper);
        return true;
    }

    private static bool IsLetterOrDigit(char character) => character is >= 'A' and <= 'Z' or >= '0' and <= '9';
}
