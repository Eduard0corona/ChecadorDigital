using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Verifier;

namespace Jornada.Modules.Integrity.Ledger;

/// <summary>The canonical JSON of <c>jornada-ledger/v1</c> with the library of the verifier (<see cref="Jcs"/>), the same one the chain seals its entries with.</summary>
internal sealed class CanonicalJson : ICanonicalJson
{
    public byte[] Sha256(JsonObject value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return SHA256.HashData(Jcs.Canonicalize(value));
    }

    public byte[] Canonicalize(JsonObject value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Jcs.Canonicalize(value);
    }
}
