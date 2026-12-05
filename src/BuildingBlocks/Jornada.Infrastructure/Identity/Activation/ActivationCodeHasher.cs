using System.Security.Cryptography;
using System.Text;

namespace Jornada.Infrastructure.Identity.Activation;

/// <summary>
/// The value of <c>identity.ActivationCode.CodeHash</c> (06 ENT-ActivationCode: the HMAC of the code with a pepper of the platform). The message is the
/// code and the employee number of its worker (05 §8.4: "8 caracteres base32 + número de empleado"), so a code is only good with its number, and the
/// schema <c>identity</c> never holds the number. The pepper is a secret of the platform, never of a tenant: the redemption is anonymous and the row it
/// finds is what gives the tenant (06 §4.2).
/// </summary>
public sealed class ActivationCodeHasher
{
    /// <summary>The shortest pepper, in bytes: the length of the HMAC-SHA256 key that uses all of its strength.</summary>
    public const int MinimumPepperBytes = 32;

    /// <summary>The length of the hash (<c>CodeHash</c> is <c>binary(32)</c>).</summary>
    public const int HashBytes = HMACSHA256.HashSizeInBytes;

    // The version of the message. A change of the message or of the pepper leaves the codes already issued without a match: they last 7 days at most, and
    // the worker asks for another.
    private const string Domain = "jornada-activation-code/v1";

    private readonly byte[] _pepper;

    /// <param name="pepper">The pepper of the platform, at least <see cref="MinimumPepperBytes"/> bytes. It is copied.</param>
    public ActivationCodeHasher(ReadOnlySpan<byte> pepper)
    {
        if (pepper.Length < MinimumPepperBytes)
        {
            throw new ArgumentException($"The pepper of the activation codes has at least {MinimumPepperBytes} bytes.", nameof(pepper));
        }

        _pepper = pepper.ToArray();
    }

    /// <summary>
    /// The HMAC-SHA256 of <c>jornada-activation-code/v1</c>, the code and the employee number, each on its own line. Neither the code (fixed length, no line
    /// break) nor the number (no line break in its rule) can shift the boundary between them.
    /// </summary>
    /// <param name="code">The code in its canonical form (<see cref="ActivationCodes.TryNormalize"/>).</param>
    /// <param name="employeeNumber">The employee number, normalized (<see cref="ActivationCodes.TryNormalizeEmployeeNumber"/>).</param>
    public byte[] Hash(string code, string employeeNumber)
    {
        if (!ActivationCodes.IsCanonical(code))
        {
            throw new ArgumentException("The code is hashed in its canonical form.", nameof(code));
        }

        if (!ActivationCodes.TryNormalizeEmployeeNumber(employeeNumber, out var normalized) || !string.Equals(normalized, employeeNumber, StringComparison.Ordinal))
        {
            throw new ArgumentException("The employee number is hashed normalized.", nameof(employeeNumber));
        }

        return HMACSHA256.HashData(_pepper, Encoding.ASCII.GetBytes($"{Domain}\n{code}\n{employeeNumber}"));
    }
}
