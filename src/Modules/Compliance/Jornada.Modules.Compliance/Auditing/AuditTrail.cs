using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using AuditEntry = Jornada.Modules.Compliance.Persistence.AuditEntry;

namespace Jornada.Modules.Compliance.Auditing;

/// <summary>
/// The business audit log over <c>compl.AuditEntry</c> (06 ENT-AuditEntry, RF-ADM-017, SEC-045): masks the personal fields, commits to the IP with a salt
/// (ADR-004), has Integrity chain the entry (<see cref="IAuditChain"/>, <c>jornada-audit/v1</c>) and writes the row with the values of the receipt, so its
/// bytes are rebuilt from the row. The IP and the user agent go to <c>compl.AuditEntryNetwork</c>, which the retention deletes after a year (08 D13). All
/// of it in the transaction of the audited command (ADR-IMP-004).
/// </summary>
internal sealed partial class AuditTrail(
    ComplianceDbContext context,
    IAuditChain chain,
    IFieldEncryptor encryptor,
    IAuditActorAccessor actorAccessor,
    ITenantContext tenantContext) : IAuditTrail
{
    /// <summary>
    /// The key of the digests of the personal fields (06 ENT-AuditEntry: "HMAC tenant"): the blind index of the tenant for the column that keeps them, so a
    /// digest of one tenant never matches the same value in another one.
    /// </summary>
    internal static readonly EncryptedColumn DigestColumn = new(ComplianceModule.Schema, "AuditEntry", "ChangesJson");

    /// <summary>The length of the salt of the commitment of the IP (ADR-004: <c>salt₃₂</c>).</summary>
    internal const int IpSaltLength = 32;

    public async Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(record.Changes);
        if (record.Reason is { Length: > ComplianceDbContext.ReasonMaxLength })
        {
            throw new ArgumentException($"A reason has at most {ComplianceDbContext.ReasonMaxLength} characters (06 ENT-AuditEntry).", nameof(record));
        }

        var actor = actorAccessor.Current
            ?? throw new InvalidOperationException("The host gave no actor for the audit log (IAuditActorAccessor).");
        if (tenantContext.TenantId is null)
        {
            throw new InvalidOperationException("Recording an audit entry needs a tenant scope and there is none (05 §4.3).");
        }

        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "An audit entry is recorded inside the transaction of the audited command (ADR-IMP-004): call the audit log from a command handler.");
        }

        var changes = await MaskAsync(record.Changes, cancellationToken).ConfigureAwait(false);
        var network = Network(actor, record.IpSalt);
        var receipt = await chain.AppendAsync(
            new AuditFact(
                new AuditActor(actor.Kind, actor.UserId, actor.Role, actor.SupportGrantId),
                record.Action,
                record.EntityType,
                record.EntityId,
                record.Scope,
                changes,
                record.Reason,
                network is null ? ReadOnlyMemory<byte>.Empty : network.Commitment),
            cancellationToken).ConfigureAwait(false);

        var occurredAt = receipt.OccurredAt.ToDateTimeUtc();
        var entry = new AuditEntry
        {
            Seq = receipt.Seq,
            OccurredAtUtc = occurredAt,
            ActorUserId = actor.UserId,
            ActorKind = actor.Kind,
            ActorRole = actor.Role,
            SupportGrantId = actor.SupportGrantId,
            Action = record.Action,
            EntityType = record.EntityType,
            EntityId = record.EntityId,
            ScopeJson = receipt.ScopeJson,
            ChangesJson = receipt.ChangesJson,
            Reason = record.Reason,
            IpCommitment = network?.Commitment,
            PrevHash = receipt.PrevHash.ToArray(),
            EntryHash = receipt.EntryHash.ToArray(),
        };
        AuditEntryNetwork? networkRow = null;
        context.AuditEntries.Add(entry);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (network is not null)
            {
                networkRow = new AuditEntryNetwork
                {
                    AuditEntryId = entry.Id,
                    IpAddress = network.Address,
                    IpSalt = network.Salt,
                    UserAgent = Truncate(actor.UserAgent, ComplianceDbContext.UserAgentMaxLength),
                    RetainUntilUtc = RetainUntil(receipt.OccurredAt),
                };
                context.AuditEntryNetworks.Add(networkRow);
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            // The context keeps none of its rows: they are append-only and never read back. Only these two: whatever else the command tracks stays.
            context.Entry(entry).State = EntityState.Detached;
            if (networkRow is not null)
            {
                context.Entry(networkRow).State = EntityState.Detached;
            }
        }

        return receipt.Seq;
    }

    /// <summary>
    /// When the IP and the user agent of an entry are deleted: a year after the action (08 D13, R-IP; 06 §10: "IP / user-agent … 1 año").
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO</c> (BLK-F1-003 note, §6): a calendar year in UTC, as the retention of the other R-IP data will count it; 29 February goes to 28 February.
    /// </remarks>
    internal static DateTime RetainUntil(Instant occurredAt) =>
        occurredAt.InUtc().LocalDateTime.PlusYears(1).InUtc().ToDateTimeUtc();

    /// <summary>
    /// The changes as the entry keeps them (06 ENT-AuditEntry): a plain field with its values, <c>{"field","before","after"}</c>; a personal field only with
    /// whether it changed and the digest of the new value, <c>{"field","changed","digest"}</c> (the digest is null when the new value is null); a sensitive
    /// field of few values only with whether it changed, its digest always null.
    /// </summary>
    private async Task<JsonArray?> MaskAsync(IReadOnlyList<AuditChange> changes, CancellationToken cancellationToken)
    {
        if (changes.Count == 0)
        {
            return null;
        }

        var fields = new HashSet<string>(StringComparer.Ordinal);
        var masked = new JsonArray();
        foreach (var change in changes)
        {
            ArgumentNullException.ThrowIfNull(change, nameof(changes));
            if (!FieldName().IsMatch(change.Field))
            {
                throw new ArgumentException("A field is a name of ASCII letters, digits, dots and underscores of at most 64 characters.", nameof(changes));
            }

            if (!fields.Add(change.Field))
            {
                throw new ArgumentException($"The field {change.Field} appears twice in one change.", nameof(changes));
            }

            masked.Add(change switch
            {
                PlainChange plain => new JsonObject
                {
                    ["field"] = plain.Field,
                    ["before"] = plain.Before?.DeepClone(),
                    ["after"] = plain.After?.DeepClone(),
                },
                PersonalChange personal => new JsonObject
                {
                    ["field"] = personal.Field,
                    ["changed"] = personal.Changed,
                    ["digest"] = personal.After is null ? null : await DigestAsync(personal.Field, personal.After, cancellationToken).ConfigureAwait(false),
                },
                SensitiveChange sensitive => new JsonObject { ["field"] = sensitive.Field, ["changed"] = sensitive.Changed, ["digest"] = null },
                _ => throw new ArgumentException($"A change is plain, personal or sensitive; {change.GetType().Name} is none of them.", nameof(changes)),
            });
        }

        return masked;
    }

    /// <summary>
    /// The digest of a personal value: the blind index of the tenant (<see cref="IFieldEncryptor.BlindIndexAsync"/>) of <c>field|value</c>, in lowercase
    /// hex. The field is part of the message, so the same value in two fields gives two digests; the field has no <c>|</c>, so no pair collides.
    /// </summary>
    private async Task<string> DigestAsync(string field, string value, CancellationToken cancellationToken)
    {
        var digest = await encryptor.BlindIndexAsync(DigestColumn, field + "|" + value, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(digest);
    }

    /// <summary>
    /// The network of the actor, with the salted commitment to its IP (ADR-004), or null without an IP. The salt is <paramref name="given"/> when the
    /// command already committed to the IP with it (<see cref="AuditRecord.IpSalt"/>), or a new random one.
    /// </summary>
    private static NetworkCommitment? Network(AuditActorContext actor, IReadOnlyList<byte>? given)
    {
        if (given is not null && given.Count != IpSaltLength)
        {
            throw new ArgumentException($"The salt of the commitment to the IP has {IpSaltLength} bytes.", nameof(given));
        }

        if (actor.IpAddress is null)
        {
            return null;
        }

        var address = Canonical(actor.IpAddress);
        var salt = given is null ? RandomNumberGenerator.GetBytes(IpSaltLength) : [.. given];
        return new NetworkCommitment(address.GetAddressBytes(), salt, Commit(salt, address));
    }

    /// <summary>
    /// <c>ipCommitment = HMAC-SHA256(salt₃₂, valor canónico)</c> (ADR-004, 05 §5.2) over the UTF-8 of the canonical text of the IP (<see cref="Canonical"/>).
    /// </summary>
    internal static byte[] Commit(byte[] salt, IPAddress address) =>
        HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(Canonical(address).ToString()));

    /// <summary>
    /// The canonical form of an IP. <c>SUPUESTO</c> (BLK-F1-003 note, §6; ADR-004 does not define it for the IP): an IPv4 mapped in IPv6 is the IPv4, and
    /// IPv6 has no zone; the text is that of .NET (dotted decimal, and RFC 5952 for IPv6: lowercase, the longest run of zeros compressed).
    /// </summary>
    internal static IPAddress Canonical(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId != 0 ? new IPAddress(address.GetAddressBytes()) : address;
    }

    /// <summary>At most <paramref name="length"/> characters, never half of a surrogate pair.</summary>
    internal static string? Truncate(string? value, int length)
    {
        if (value is null || value.Length <= length)
        {
            return value;
        }

        return char.IsHighSurrogate(value[length - 1]) ? value[..(length - 1)] : value[..length];
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_.]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FieldName();

    /// <summary>The IP of an action, its salt and the commitment that the entry keeps.</summary>
    private sealed record NetworkCommitment(byte[] Address, byte[] Salt, byte[] Commitment);
}
