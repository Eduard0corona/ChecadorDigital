using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.SharedKernel;
using Jornada.Verifier;

namespace Jornada.Infrastructure.Importing;

/// <summary>
/// The hash of the business key of a row of an import (06 ENT-ImportJob, Turno liberado y conflicto de claves, points 1 and 2; BLK-F1-009 part 9f-2b):
/// the SHA-256 of the UTF-8 bytes of the JCS (RFC 8785) of <c>{"v": "import-key/v1", "tenantId": …, "kind": …, "key": {…}}</c>, with the tenant in
/// canonical text (lower case, with hyphens). Here, with the JCS of <c>Jornada.Verifier</c> as <see cref="Idempotency.ImportRequestHash"/>, because a
/// module references only the building blocks (05 §3.4 rule 1); each kind of import gives its own key.
/// </summary>
public static class ImportKeyHash
{
    /// <summary>The version of the representation (06: frozen once approved; changing it takes a new <c>v</c> approved in the package).</summary>
    public const string Version = "import-key/v1";

    /// <summary>The hash of the <paramref name="key"/> of a row of <paramref name="kind"/> in <paramref name="tenant"/>.</summary>
    public static byte[] Compute(TenantId tenant, string kind, JsonObject key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(key);
        var canonical = Jcs.Canonicalize(new JsonObject
        {
            ["v"] = Version,
            ["tenantId"] = tenant.Value.ToString("D"),
            ["kind"] = kind,
            ["key"] = key,
        });
        return SHA256.HashData(canonical);
    }
}
