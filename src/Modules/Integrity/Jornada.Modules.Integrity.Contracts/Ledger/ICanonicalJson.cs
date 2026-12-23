using System.Text.Json.Nodes;

namespace Jornada.Modules.Integrity.Contracts.Ledger;

/// <summary>
/// The canonical JSON of <c>jornada-ledger/v1</c> (05 §5.3: RFC 8785, JCS, restricted to ASCII keys, strings, safe integers, booleans and null) for what a
/// module hashes before it chains it, such as the envelope of a punch (06 ENT-Punch <c>EnvelopeSha256</c>, RN-023). Integrity holds the one implementation of
/// that form, so a module never writes a second one that could disagree with the chain or with <c>jornada-verify</c>.
/// </summary>
public interface ICanonicalJson
{
    /// <summary>The SHA-256 of the canonical UTF-8 bytes of <paramref name="value"/> (32 bytes).</summary>
    /// <param name="value">An object of strings, integers, booleans, nulls, objects and arrays, without numbers with a fraction.</param>
    /// <exception cref="FormatException">The value holds something the canonical form refuses (a number with a fraction, an unsafe integer, a non-ASCII key...).</exception>
    /// <exception cref="ArgumentException">A value wraps a .NET object that is not a string, a boolean or an integer.</exception>
    byte[] Sha256(JsonObject value);

    /// <summary>
    /// The canonical UTF-8 bytes of <paramref name="value"/>, whose SHA-256 is <see cref="Sha256"/>: what a module keeps when it must store exactly what it
    /// hashed (06 ENT-Timesheet <c>ContentJson</c>, the <c>COMPRESS</c> of the bytes of <c>ContentSha256</c>; BLK-F1-028 part 28d-1).
    /// </summary>
    /// <param name="value">As in <see cref="Sha256"/>.</param>
    /// <exception cref="FormatException">As in <see cref="Sha256"/>.</exception>
    /// <exception cref="ArgumentException">As in <see cref="Sha256"/>.</exception>
    byte[] Canonicalize(JsonObject value);
}
