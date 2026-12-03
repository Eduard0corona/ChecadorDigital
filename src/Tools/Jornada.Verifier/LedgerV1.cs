using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Jornada.Verifier;

/// <summary>
/// The hashes of <c>jornada-ledger/v1</c> (05 §5.3): the genesis of the chain of a (tenant, employee), the hash of each entry over the previous one and
/// the short fingerprint a receipt shows (RF-MAR-012).
/// </summary>
public static class LedgerV1
{
    /// <summary>The name of the specification, which also opens the text of every genesis.</summary>
    public const string Specification = "jornada-ledger/v1";

    /// <summary>The value of <c>v</c> in every entry of this version.</summary>
    public const int Version = 1;

    /// <summary>The length in bytes of a hash of the chain (SHA-256).</summary>
    public const int HashLength = 32;

    /// <summary>The characters of a fingerprint (07 <c>^[0-9A-Z]{8}$</c>).</summary>
    public const int FingerprintLength = 8;

    // Crockford's base32 (no I, L, O, U): the alphabet of the folio of a receipt (06 ENT-PunchReceipt) and of the short code of a tenant, read aloud
    // or typed without confusing 0 with O or 1 with I.
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>
    /// The <c>prevHash</c> of the first entry: <c>SHA-256(UTF-8("jornada-ledger/v1|genesis|" + tenantId + "|" + employeeId))</c>, with both ids as UUIDs in
    /// lowercase.
    /// </summary>
    public static byte[] Genesis(Guid tenantId, Guid employeeId) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(Specification + "|genesis|" + FormatId(tenantId) + "|" + FormatId(employeeId)));

    /// <summary><c>entryHash = SHA-256(prevHash ‖ canonicalBytes)</c>, where <paramref name="canonicalBytes"/> is the UTF-8 of <c>JCS(entry)</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="prevHash"/> is not 32 bytes long.</exception>
    public static byte[] EntryHash(ReadOnlySpan<byte> prevHash, ReadOnlySpan<byte> canonicalBytes)
    {
        if (prevHash.Length != HashLength)
        {
            throw new ArgumentException($"A previous hash has {HashLength} bytes.", nameof(prevHash));
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(prevHash);
        hash.AppendData(canonicalBytes);
        return hash.GetHashAndReset();
    }

    /// <summary>
    /// The first 8 base32 characters of an <c>entryHash</c> (05 §5.5): its first 40 bits, most significant first, in Crockford's alphabet. Short enough
    /// to read on a receipt and to dictate; it identifies an entry for a person, never for the verifier, which always compares the whole hash.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="entryHash"/> is shorter than 5 bytes.</exception>
    public static string Fingerprint(ReadOnlySpan<byte> entryHash)
    {
        if (entryHash.Length < 5)
        {
            throw new ArgumentException("A fingerprint takes the first 40 bits of a hash.", nameof(entryHash));
        }

        var bits = 0UL;
        for (var index = 0; index < 5; index++)
        {
            bits = (bits << 8) | entryHash[index];
        }

        Span<char> characters = stackalloc char[FingerprintLength];
        for (var index = FingerprintLength - 1; index >= 0; index--)
        {
            characters[index] = Crockford[(int)(bits & 0b1_1111)];
            bits >>= 5;
        }

        return new string(characters);
    }

    /// <summary>An id as the canonical form writes it: a UUID in lowercase with hyphens.</summary>
    public static string FormatId(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>
    /// An instant as the canonical form writes it: RFC 3339 in UTC with milliseconds (<c>2027-01-15T15:02:11.482Z</c>). Anything below the
    /// millisecond is truncated, so whoever stores the instant next to the entry (a <c>datetime2(3)</c>) must store <see cref="TruncateToMilliseconds"/>
    /// of it, never a value the database rounds.
    /// </summary>
    public static string FormatInstant(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>The instant without what is below its millisecond: the one <see cref="FormatInstant"/> writes.</summary>
    public static DateTimeOffset TruncateToMilliseconds(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);
}
