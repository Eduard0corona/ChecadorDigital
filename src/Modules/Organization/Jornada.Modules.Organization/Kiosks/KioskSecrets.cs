using System.Buffers.Text;
using System.Security.Cryptography;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Organization.Domain.Kiosks;

namespace Jornada.Modules.Organization.Kiosks;

/// <summary>
/// The secret <c>K_kiosk</c> of a kiosk at rest (06 §6 and ENT-Kiosk <c>QrSecretCipher</c> <b>ENC</b>; ADR-004; ADR-006 decision 2; 05 §7.3; BLK-F1-024
/// part 24b): 256 bits from a cryptographic source, encrypted with the DEK of the tenant through <see cref="IFieldEncryptor"/>, as the CURP, RFC and NSS of
/// a worker. The AAD of the value names the tenant, <c>org.Kiosk|QrSecretCipher</c> and the id of the kiosk, so a value copied to another kiosk, column or
/// tenant no longer decrypts.
/// </summary>
/// <remarks>
/// <para>The secret never leaves these methods but as bytes for its caller: no log, exception, <c>ToString</c> or telemetry carries it, nor its length
/// when it is wrong.</para>
/// <para><c>SUPUESTO:</c> <see cref="IFieldEncryptor"/> encrypts text (UTF-8), so the 32 bytes are encrypted as their 43 characters of base64url without
/// padding, the form in which 07 API-Kiosks hands <c>qrSecret</c> to the kiosk. The value is 76 bytes (5 of header, 12 of nonce, 43, 16 of tag), well
/// under the <c>varbinary(256)</c> of 06. A text cannot be wiped from memory as an array can; the bytes returned by <see cref="RevealAsync"/> can, and the
/// caller wipes them (<see cref="CryptographicOperations.ZeroMemory"/>) once used.</para>
/// </remarks>
internal static class KioskSecrets
{
    /// <summary>The column of the secret (06 §6: <c>org.Kiosk.QrSecretCipher</c>).</summary>
    public static readonly EncryptedColumn Column = new("org", "Kiosk", "QrSecretCipher");

    /// <summary>The encrypted secret (06 ENT-Kiosk <c>QrSecretCipher</c>: <c>varbinary(256)</c>).</summary>
    public const int CipherMaxLength = 256;

    /// <summary>A new secret: <see cref="RotatingQrCodes.SecretLength"/> bytes from a cryptographic source.</summary>
    public static byte[] New() => RandomNumberGenerator.GetBytes(RotatingQrCodes.SecretLength);

    /// <summary>Encrypts the secret of a kiosk for <c>QrSecretCipher</c>, in the tenant of the current scope.</summary>
    /// <param name="encryptor">The envelope encryption of the tenant.</param>
    /// <param name="kioskId">The id of the kiosk, the row of the value.</param>
    /// <param name="secret">The secret, <see cref="RotatingQrCodes.SecretLength"/> bytes.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The value to store in <c>QrSecretCipher</c>.</returns>
    /// <exception cref="ArgumentException">A secret that is not 32 bytes.</exception>
    public static Task<byte[]> SealAsync(IFieldEncryptor encryptor, Guid kioskId, ReadOnlySpan<byte> secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encryptor);
        if (secret.Length != RotatingQrCodes.SecretLength)
        {
            throw new ArgumentException("The secret of a kiosk has 32 bytes.", nameof(secret));
        }

        return encryptor.EncryptAsync(Column, kioskId, Base64Url.EncodeToString(secret), cancellationToken);
    }

    /// <summary>The secret of a kiosk read from <c>QrSecretCipher</c>, in the tenant of the current scope.</summary>
    /// <param name="encryptor">The envelope encryption of the tenant.</param>
    /// <param name="kioskId">The id of the kiosk the value was read from.</param>
    /// <param name="cipher">The value of <c>QrSecretCipher</c>.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The <see cref="RotatingQrCodes.SecretLength"/> bytes of the secret, for the caller to wipe once used.</returns>
    /// <exception cref="CryptographicException">A value of another kiosk, column or tenant, a changed value, or one that does not hold 32 bytes.</exception>
    public static async Task<byte[]> RevealAsync(IFieldEncryptor encryptor, Guid kioskId, byte[] cipher, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encryptor);
        ArgumentNullException.ThrowIfNull(cipher);
        var text = await encryptor.DecryptAsync(Column, kioskId, cipher, cancellationToken).ConfigureAwait(false);
        byte[] secret;
        try
        {
            secret = Base64Url.DecodeFromChars(text);
        }
        catch (FormatException)
        {
            throw new CryptographicException("The secret of the kiosk is not in base64url.");
        }

        if (secret.Length != RotatingQrCodes.SecretLength)
        {
            CryptographicOperations.ZeroMemory(secret);
            throw new CryptographicException("The secret of the kiosk does not have 32 bytes.");
        }

        return secret;
    }
}
