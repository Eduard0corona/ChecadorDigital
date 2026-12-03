namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// Envelope encryption of the sensitive columns (ADR-004, 06 §6, SEC-034): explicit calls, never an implicit converter of EF Core. Every value is encrypted
/// with AES-256-GCM under the data key (DEK) of its tenant and year, which lives wrapped by the key-encryption key (KEK) of the tenant in Key Vault. Works
/// in the tenant of the current scope: without one, every method throws.
/// </summary>
public interface IFieldEncryptor
{
    /// <summary>
    /// Encrypts a value for one column of one row: <c>0x01 ‖ keyYear(2) ‖ keyVersion(2) ‖ nonce(12) ‖ ciphertext ‖ tag(16)</c>, with AAD
    /// <c>tenantId|esquema.tabla|columna|rowId</c> (06 §6).
    /// </summary>
    /// <param name="column">The column that keeps the value.</param>
    /// <param name="rowId">The id of the row that keeps it.</param>
    /// <param name="value">The value in the clear (UTF-8).</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The encrypted value, to store as is.</returns>
    Task<byte[]> EncryptAsync(EncryptedColumn column, Guid rowId, string value, CancellationToken cancellationToken);

    /// <summary>
    /// Decrypts a value of <see cref="EncryptAsync"/> read from the same column of the same row of the same tenant. Any other place, or any change to the bytes,
    /// throws a <see cref="System.Security.Cryptography.CryptographicException"/> instead of returning something.
    /// </summary>
    /// <param name="column">The column it was read from.</param>
    /// <param name="rowId">The id of the row it was read from.</param>
    /// <param name="value">The encrypted value.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The value in the clear.</returns>
    Task<string> DecryptAsync(EncryptedColumn column, Guid rowId, byte[] value, CancellationToken cancellationToken);

    /// <summary>
    /// The blind index of a value for an exact search (06 §6): <c>HMAC-SHA256(K_idx, valor)</c>, with <c>K_idx = HKDF-SHA256(DEK de índice del tenant,
    /// "blind-index|" + columna)</c>, where the column is named as in the AAD (<c>esquema.tabla|columna</c>). The same value gives the same 32 bytes in one
    /// tenant and one column, and different ones in another tenant or column.
    /// </summary>
    /// <param name="indexColumn">The column of the index (<c>org.Employee.CurpBlindIndex</c>).</param>
    /// <param name="normalizedValue">The value already normalized by its owner (upper case, without spaces...): the index compares bytes.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The 32 bytes of the index.</returns>
    Task<byte[]> BlindIndexAsync(EncryptedColumn indexColumn, string normalizedValue, CancellationToken cancellationToken);
}
