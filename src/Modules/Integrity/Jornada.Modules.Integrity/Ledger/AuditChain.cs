using System.Text.Json;
using Jornada.Application;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Integrity.Persistence;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using AuditActorKinds = Jornada.Modules.Integrity.Contracts.Ledger.AuditActorKinds;

namespace Jornada.Modules.Integrity.Ledger;

/// <summary>
/// Chains the audit log of each tenant (05 §5.2, SEC-045) with the one implementation of <c>jornada-audit/v1</c> (<see cref="AuditEntryV1"/>,
/// <see cref="LedgerV1.EntryHash"/>), inside the transaction of the audited command (05 §3.5): it locks the head of the tenant, computes the entry in the
/// application and moves the head. One read with a lock and one write per entry; Compliance writes the entry with the values of the receipt.
/// </summary>
internal sealed class AuditChain(IntegrityDbContext context, ITenantContext tenantContext, IClock clock) : IAuditChain
{
    public async Task<AuditReceipt> AppendAsync(AuditFact fact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fact);
        ArgumentNullException.ThrowIfNull(fact.Actor);
        var actor = Actor(fact.Actor);
        var tenant = tenantContext.TenantId
            ?? throw new InvalidOperationException("Chaining an audit entry needs a tenant scope and there is none (05 §4.3).");
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "An audit entry is chained inside the transaction of the audited command (05 §3.5): call the audit chain from a command handler.");
        }

        var ipCommitment = fact.IpCommitment.IsEmpty ? null : fact.IpCommitment.ToArray();

        // The entry first, at seq 1 and at an instant of its own that is never sealed: an entry the canonical form refuses fails before anything is locked.
        _ = Canonicalize(fact, tenant.Value, seq: 1, Now(), actor, ipCommitment);

        // The head of the tenant, locked until the transaction ends. HOLDLOCK also locks the key while it does not exist, so two first entries of one
        // tenant never create two heads.
        var head = await context.AuditChainHeads
            .FromSql($"""
                SELECT TenantId, LastSeq, LastEntryHash, UpdatedAtUtc
                FROM integ.AuditChainHead WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
                WHERE TenantId = {tenant.Value}
                """)
            .AsTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        // The instant of the entry, read under the lock as IntegrityLedger does: a command that waited for the head never seals an instant earlier than the
        // entry it follows (MINOR of #119), so occurredAt and UpdatedAtUtc grow with seq.
        var now = Now();

        // SUPUESTO (BLK-F1-003 note, §5): 06 §9.3 has TenantProvisioningService create the head with the tenant; until that service exists, the first
        // audited action of the tenant creates it, in its own transaction, with the genesis of jornada-audit/v1.
        if (head is null)
        {
            head = new AuditChainHead { TenantId = tenant, LastSeq = 0, LastEntryHash = AuditV1.Genesis(tenant.Value), UpdatedAtUtc = now.UtcDateTime };
            context.AuditChainHeads.Add(head);
        }

        try
        {
            var seq = head.LastSeq + 1;
            var bytes = Canonicalize(fact, tenant.Value, seq, now, actor, ipCommitment);
            var previous = head.LastEntryHash;
            var hash = LedgerV1.EntryHash(previous, bytes);
            head.LastSeq = seq;
            head.LastEntryHash = hash;
            head.UpdatedAtUtc = now.UtcDateTime;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            // The scope and the changes exactly as the bytes hold them: the row rebuilds the same bytes from these texts (jornada-audit/v1).
            using var document = JsonDocument.Parse(bytes);
            return new AuditReceipt(
                seq, Instant.FromDateTimeOffset(now), previous, hash, RawOrNull(document.RootElement, "scope"), RawOrNull(document.RootElement, "changes"));
        }
        finally
        {
            // The context keeps nothing between entries: the next append reads the head again under its lock.
            context.Entry(head).State = EntityState.Detached;
        }
    }

    /// <summary>The instant of the clock truncated to the millisecond, as <c>datetime2(3)</c> keeps it (<see cref="AuditEntryV1"/> refuses anything finer).</summary>
    private DateTimeOffset Now() => LedgerV1.TruncateToMilliseconds(clock.GetCurrentInstant().ToDateTimeOffset());

    private static byte[] Canonicalize(AuditFact fact, Guid tenant, long seq, DateTimeOffset occurredAt, AuditActorV1 actor, byte[]? ipCommitment) =>
        AuditEntryV1.Canonicalize(
            tenant, seq, occurredAt, actor, fact.Action, fact.EntityType, fact.EntityId, fact.Scope, fact.Changes, fact.Reason, ipCommitment);

    /// <summary>
    /// The actor of an entry, with the rules of 06 that the canonical form does not check: one of the four kinds of the <c>[E]</c> block (06 §2), a
    /// grant on every action of support and only on them (06 ENT-SupportGrant), and a person for a user and for support.
    /// </summary>
    /// <remarks><c>SUPUESTO:</c> 06 does not say whether the system or a kiosk names a person; the system names none and a kiosk may.</remarks>
    private static AuditActorV1 Actor(AuditActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor.Kind);
        if (!AuditActorKinds.All.Contains(actor.Kind, StringComparer.Ordinal))
        {
            throw new ArgumentException($"'{actor.Kind}' is not a kind of actor of 06 §2 (User, System, Kiosk, Support).", nameof(actor));
        }

        var support = actor.Kind == AuditActorKinds.Support;
        if (support != actor.SupportGrantId is not null)
        {
            throw new ArgumentException("Every action of support names its grant, and only an action of support names one (06 ENT-SupportGrant).", nameof(actor));
        }

        if ((support || actor.Kind == AuditActorKinds.User) && actor.UserId is null)
        {
            throw new ArgumentException($"An actor of kind {actor.Kind} names the person who did the action.", nameof(actor));
        }

        if (actor.Kind == AuditActorKinds.System && actor.UserId is not null)
        {
            throw new ArgumentException("The system names no person: an action of a person has the kind User.", nameof(actor));
        }

        if (actor.UserId == Guid.Empty || actor.SupportGrantId == Guid.Empty)
        {
            throw new ArgumentException("The id of a person or of a grant is never empty.", nameof(actor));
        }

        return new AuditActorV1(actor.Kind, actor.UserId, actor.Role, actor.SupportGrantId);
    }

    private static string? RawOrNull(JsonElement entry, string key)
    {
        var value = entry.GetProperty(key);
        return value.ValueKind == JsonValueKind.Null ? null : value.GetRawText();
    }
}
