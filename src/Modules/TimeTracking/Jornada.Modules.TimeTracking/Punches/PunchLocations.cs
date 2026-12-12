using System.Security.Cryptography;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.TimeTracking.Domain;
using Jornada.Modules.TimeTracking.Persistence;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The reading of the location of a punch as the punch path keeps it (06 ENT-PunchLocation, 05 §5.3, ADR-004): encrypted in <c>time.PunchLocation</c>,
/// which the retention deletes at 90 days (D34), and only its commitment in the punch and in its entry <c>PunchRecorded</c> (<c>locationCommitment</c>).
/// </summary>
internal static class PunchLocations
{
    /// <summary>The column of the coordinates, as the AAD of its values names it (06 §6).</summary>
    public static readonly EncryptedColumn CoordinatesColumn = new("time", nameof(PunchLocation), nameof(PunchLocation.CoordinatesCipher));

    /// <summary>The longest cipher the column keeps (06 <c>CoordinatesCipher vb(256)</c>).</summary>
    public const int CipherMaxLength = 256;

    /// <summary>
    /// R-GEO by default (06 §8, D34: 90 days, configurable from 30 to 180): when the row is due for the retention. The retention job reads the period in
    /// force from <c>compl.RetentionPolicy</c> and respects a dispute, an open review and a legal hold (D28) when it arrives with its block; this only fills
    /// <c>RetainUntilUtc</c>, as 06 asks.
    /// </summary>
    public const int RetentionDays = 90;

    /// <summary>
    /// A new row for <paramref name="punch"/> with a new random salt, the reading encrypted for its column and row, and the commitment the punch keeps.
    /// </summary>
    /// <param name="encryptor">The encryption of the columns, in the tenant of the scope.</param>
    /// <param name="punch">The punch.</param>
    /// <param name="reading">The reading.</param>
    /// <param name="capturedAtUtc">The trusted time of the punch.</param>
    /// <param name="cancellationToken">Cancels the encryption.</param>
    public static async Task<(PunchLocation Row, byte[] Commitment)> NewAsync(
        IFieldEncryptor encryptor, Guid punch, LocationReading reading, DateTime capturedAtUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encryptor);
        ArgumentNullException.ThrowIfNull(reading);
        var salt = RandomNumberGenerator.GetBytes(LocationReading.SaltLength);
        var cipher = await encryptor.EncryptAsync(CoordinatesColumn, punch, reading.Message, cancellationToken).ConfigureAwait(false);
        var row = new PunchLocation
        {
            PunchId = punch,
            CapturedAtUtc = capturedAtUtc,
            CoordinatesCipher = cipher,
            Salt = salt,
            KeyVersion = EncryptedValues.KeyVersionOf(cipher),
            AccuracyM = reading.AccuracyM,
            IsMocked = reading.Mocked,
            IsApproximate = reading.Approximate,
            RetainUntilUtc = capturedAtUtc.AddDays(RetentionDays),
        };
        return (row, reading.Commitment(salt));
    }
}
