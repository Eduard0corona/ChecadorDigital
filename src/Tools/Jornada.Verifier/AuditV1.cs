using System.Security.Cryptography;
using System.Text;

namespace Jornada.Verifier;

/// <summary>
/// The hashes of <c>jornada-audit/v1</c>: the chain of the audit log of a tenant (05 §5.2 "su propia cadena por tenant (mismo algoritmo)", 06
/// ENT-AuditEntry, SEC-045). The algorithm is the one of <c>jornada-ledger/v1</c>: <c>entryHash = SHA-256(prevHash ‖ UTF-8(JCS(entry)))</c>
/// (<see cref="LedgerV1.EntryHash"/>) over the same restricted canonical form (<see cref="Jcs"/>). What changes is the envelope
/// (<see cref="AuditEntryV1"/>) and the genesis, which names this specification and only the tenant: an entry of one chain never verifies in the other.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 05 and 06 fix the algorithm and the columns of <c>compl.AuditEntry</c> but not the canonical form of an audit entry nor its
/// genesis. This specification is the conservative reading (ADR-IMP-003, Propuesto): the same algorithm, an envelope with exactly the columns of 06
/// and a genesis of its own.
/// </remarks>
public static class AuditV1
{
    /// <summary>The name of the specification, which also opens the text of every genesis.</summary>
    public const string Specification = "jornada-audit/v1";

    /// <summary>The value of <c>v</c> in every entry of this version.</summary>
    public const int Version = 1;

    /// <summary>
    /// The <c>prevHash</c> of the first entry of the audit log of a tenant: <c>SHA-256(UTF-8("jornada-audit/v1|genesis|" + tenantId))</c>, with the id
    /// as a UUID in lowercase. 06 ENT-AuditChainHead has no column for it: it is recomputed from the tenant.
    /// </summary>
    public static byte[] Genesis(Guid tenantId) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(Specification + "|genesis|" + LedgerV1.FormatId(tenantId)));
}
