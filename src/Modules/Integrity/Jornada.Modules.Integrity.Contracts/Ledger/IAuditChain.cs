using System.Text.Json.Nodes;
using NodaTime;

namespace Jornada.Modules.Integrity.Contracts.Ledger;

/// <summary>
/// The port of the chain of the audit log of a tenant (05 §5.2 "su propia cadena por tenant (mismo algoritmo)", SEC-045; specification
/// <c>jornada-audit/v1</c>, ADR-IMP-003): Compliance, which owns <c>compl.AuditEntry</c> (05 §3.2), chains each entry here, in the transaction of the
/// command that does the audited action, and stores the row with the values of the receipt. Integrity keeps the head (<c>integ.AuditChainHead</c>, 06)
/// and the one implementation of the canonical form; Compliance keeps the entries.
/// </summary>
public interface IAuditChain
{
    /// <summary>
    /// Chains <paramref name="fact"/> at the end of the audit log of the tenant in scope: it locks the head until the transaction ends
    /// (<c>UPDLOCK, ROWLOCK, HOLDLOCK</c>), creates it with the genesis on the first entry of the tenant, computes the canonical bytes with the next
    /// <c>seq</c> and the instant of the clock, and moves the head to the new <c>entryHash</c>. It writes no entry: the caller stores one row of
    /// <c>compl.AuditEntry</c> with exactly the values of the receipt, in the same transaction, or the head is ahead of its entries.
    /// </summary>
    /// <remarks>
    /// The lock is per tenant and lasts until the command ends, so the audited commands of a tenant are chained one at a time: chain the entry last, just
    /// before the command ends. A command that also chains facts of workers (<see cref="IIntegrityLedger"/>) chains them first and its audit entry after
    /// them, so two commands never wait for each other in a cycle (BLK-F1-003 note, §5).
    /// </remarks>
    /// <param name="fact">The audited action.</param>
    /// <param name="cancellationToken">Cancels the append.</param>
    /// <returns>Where the entry is in the audit log and the values its row stores.</returns>
    /// <exception cref="InvalidOperationException">There is no command transaction or no tenant in progress.</exception>
    /// <exception cref="ArgumentException">A name, the entity id or the IP commitment is not in the form of its column (<c>jornada-audit/v1</c>).</exception>
    /// <exception cref="FormatException">The scope, the changes or the reason hold something the canonical form refuses.</exception>
    Task<AuditReceipt> AppendAsync(AuditFact fact, CancellationToken cancellationToken);
}

/// <summary>
/// An audited action (06 ENT-AuditEntry). <paramref name="Scope"/> and <paramref name="Changes"/> hold no personal value in clear: a personal field goes as
/// <c>{"field":"Email","changed":true,"digest":"…"}</c> with an HMAC of the tenant, and the IP only as its salted commitment.
/// </summary>
/// <param name="Actor">Who did it.</param>
/// <param name="Action">What was done (<c>GeofenceChanged</c>, <c>RoleGranted</c>…): ASCII letters and digits, at most 64.</param>
/// <param name="EntityType">The kind of thing it was done to: ASCII letters and digits, at most 64.</param>
/// <param name="EntityId">The id of that thing: printable ASCII without spaces, 1 to 64 characters.</param>
/// <param name="Scope">What the action reached (a filter, an area…), or null.</param>
/// <param name="Changes">The fields before and after, masked, or null.</param>
/// <param name="Reason">The catalog text of the reason, or null.</param>
/// <param name="IpCommitment">The salted commitment of the IP (32 bytes), or empty (the default) when the action has none. Empty, not null: a null
/// <c>byte[]</c> converts to an empty memory, so "none" has one spelling.</param>
public sealed record AuditFact(
    AuditActor Actor,
    string Action,
    string EntityType,
    string EntityId,
    JsonObject? Scope,
    JsonArray? Changes,
    string? Reason,
    ReadOnlyMemory<byte> IpCommitment = default);

/// <summary>Who did an audited action (the <c>[E]</c> block of 06 §2).</summary>
/// <param name="Kind"><c>User</c>, <c>System</c>, <c>Kiosk</c> or <c>Support</c> (<see cref="AuditActorKinds"/>).</param>
/// <param name="UserId">The global pseudonymous id of the person, or null for the system.</param>
/// <param name="Role">The code of the role the action was done with, or null.</param>
/// <param name="SupportGrantId">The grant of an assisted access (RF-ADM-017 CA2, PRV-031), or null.</param>
public sealed record AuditActor(string Kind, Guid? UserId, string? Role, Guid? SupportGrantId);

/// <summary>The kinds of actor of 06 §2 (<c>CHECK IN ('User','System','Kiosk','Support')</c> of <c>compl.AuditEntry</c>).</summary>
public static class AuditActorKinds
{
    /// <summary>A person who signed in.</summary>
    public const string User = "User";

    /// <summary>The platform itself: a job or a reaction to an event.</summary>
    public const string System = "System";

    /// <summary>A kiosk, with the identity of the device.</summary>
    public const string Kiosk = "Kiosk";

    /// <summary>Platform support with a grant of the tenant ("acceso asistido").</summary>
    public const string Support = "Support";

    /// <summary>The four kinds, in the order of 06.</summary>
    public static IReadOnlyList<string> All { get; } = [User, System, Kiosk, Support];
}

/// <summary>
/// Where an audited action is in the audit log of its tenant, and the values the row of <c>compl.AuditEntry</c> stores so that the canonical bytes can be
/// rebuilt from it (<c>jornada-audit/v1</c>): the instant truncated to the millisecond and the scope and changes as their canonical JSON text.
/// </summary>
/// <param name="Seq">Its position, from 1, in the order the server recorded the actions of the tenant.</param>
/// <param name="OccurredAt">The <c>occurredAt</c> of the entry, in UTC to the millisecond (<c>OccurredAtUtc</c>).</param>
/// <param name="PrevHash">The <c>entryHash</c> of the previous entry, or the genesis of the tenant (32 bytes).</param>
/// <param name="EntryHash">The SHA-256 of <paramref name="PrevHash"/> and the canonical bytes (32 bytes).</param>
/// <param name="ScopeJson">The canonical JSON of the scope (<c>ScopeJson</c>), or null.</param>
/// <param name="ChangesJson">The canonical JSON of the changes (<c>ChangesJson</c>), or null.</param>
public sealed record AuditReceipt(
    long Seq, Instant OccurredAt, ReadOnlyMemory<byte> PrevHash, ReadOnlyMemory<byte> EntryHash, string? ScopeJson, string? ChangesJson);
