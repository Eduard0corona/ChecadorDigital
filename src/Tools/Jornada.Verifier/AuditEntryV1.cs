using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jornada.Verifier;

/// <summary>
/// The envelope of an entry of <c>jornada-audit/v1</c> (06 ENT-AuditEntry, SEC-045):
/// <c>{"v":1,"tenant","seq","occurredAt","actor":{"kind","user","role","supportGrant"},"action","entity":{"type","id"},"scope","changes","reason","ipCommitment"}</c>.
/// Each key is a column of <c>compl.AuditEntry</c>, so the canonical bytes are rebuilt from the row: the table keeps the columns and the two hashes, never
/// a copy of the bytes (06 has no <c>CanonicalBytes</c> column for it). <c>scope</c> and <c>changes</c> are never read here: the chain proves the
/// bytes, whatever they say.
/// </summary>
/// <param name="Tenant">The tenant, owner of the chain.</param>
/// <param name="Seq">1..n without gaps, per tenant: the order in which the server recorded the actions.</param>
/// <param name="OccurredAt">When the action happened (<c>OccurredAtUtc</c>), as the canonical form writes it.</param>
/// <param name="Actor">Who did it (<c>ActorKind</c>, <c>ActorUserId</c>, <c>ActorRole</c> and <c>SupportGrantId</c>).</param>
/// <param name="Action">What was done (<c>Action</c>: <c>GeofenceChanged</c>, <c>RoleGranted</c>…).</param>
/// <param name="EntityType">The kind of thing it was done to (<c>EntityType</c>).</param>
/// <param name="EntityId">The id of that thing (<c>EntityId</c>): printable ASCII without spaces, at most 64 characters.</param>
/// <param name="Reason">The catalog text of the reason (<c>Reason</c>), or null.</param>
/// <param name="IpCommitment">The salted commitment of the IP (<c>IpCommitment</c>) in lowercase hex, or null. The IP itself never enters the chain
/// (<c>compl.AuditEntryNetwork</c>, deleted after a year, 08 D13).</param>
public sealed partial record AuditEntryV1(
    Guid Tenant, long Seq, string OccurredAt, AuditActorV1 Actor, string Action, string EntityType, string EntityId, string? Reason, string? IpCommitment)
{
    private static readonly string[] Keys = ["action", "actor", "changes", "entity", "ipCommitment", "occurredAt", "reason", "scope", "seq", "tenant", "v"];
    private static readonly string[] ActorKeys = ["kind", "role", "supportGrant", "user"];
    private static readonly string[] EntityKeys = ["id", "type"];

    /// <summary>
    /// The canonical bytes of a new entry. <paramref name="scope"/> and <paramref name="changes"/> hold no personal value in clear (06 ENT-AuditEntry):
    /// a personal field goes as <c>{"field":"Email","changed":true,"digest":"…"}</c> with an HMAC of the tenant.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seq"/> is below 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="occurredAt"/> has a part below the millisecond (the bytes are rebuilt from the row, whose
    /// <c>datetime2(3)</c> rounds it: truncate it first with <see cref="LedgerV1.TruncateToMilliseconds"/>), a name, the entity id or the IP commitment is
    /// not in the form <see cref="Parse"/> admits, or
    /// <paramref name="scope"/> or <paramref name="changes"/> wraps a .NET object (<see cref="Jcs.Canonicalize(JsonNode)"/>).</exception>
    /// <exception cref="CanonicalJsonException"><paramref name="scope"/>, <paramref name="changes"/> or <paramref name="reason"/> hold something the
    /// canonical form refuses.</exception>
    public static byte[] Canonicalize(
        Guid tenant,
        long seq,
        DateTimeOffset occurredAt,
        AuditActorV1 actor,
        string action,
        string entityType,
        string entityId,
        JsonObject? scope,
        JsonArray? changes,
        string? reason,
        byte[]? ipCommitment)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(seq, 1);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(entityId);
        ArgumentNullException.ThrowIfNull(actor.Kind);
        Require(ActorKind().IsMatch(actor.Kind), "An actor kind is a name of ASCII letters and digits of at most 16 characters.", nameof(actor));
        Require(actor.Role is null || ShortName().IsMatch(actor.Role), "An actor role is a name of ASCII letters and digits of at most 32 characters.", nameof(actor));
        Require(LongName().IsMatch(action), "An action is a name of ASCII letters and digits of at most 64 characters.", nameof(action));
        Require(LongName().IsMatch(entityType), "An entity type is a name of ASCII letters and digits of at most 64 characters.", nameof(entityType));
        Require(EntityIdText().IsMatch(entityId), "An entity id is printable ASCII without spaces, of 1 to 64 characters.", nameof(entityId));
        Require(ipCommitment is null || ipCommitment.Length == LedgerV1.HashLength, "An IP commitment has 32 bytes.", nameof(ipCommitment));

        // Unlike an entry of jornada-ledger/v1, the audit log keeps no copy of its bytes: they are rebuilt from the row, and OccurredAtUtc (datetime2(3))
        // rounds what is below the millisecond while the canonical form would drop it. An instant that does not survive the trip to the row is refused.
        Require(
            occurredAt.UtcTicks % TimeSpan.TicksPerMillisecond == 0,
            "The occurredAt of an entry has nothing below the millisecond: the row rounds it and the bytes are rebuilt from the row.",
            nameof(occurredAt));

        // Before the clone: cloning writes a wrapped .NET object to JSON, so what the check refuses would reach it already rewritten. Both are level 2.
        Jcs.RefuseWhatWritingWouldChange(scope, depth: 2);
        Jcs.RefuseWhatWritingWouldChange(changes, depth: 2);
        var entry = new JsonObject
        {
            ["v"] = AuditV1.Version,
            ["tenant"] = LedgerV1.FormatId(tenant),
            ["seq"] = seq,
            ["occurredAt"] = LedgerV1.FormatInstant(occurredAt),
            ["actor"] = new JsonObject
            {
                ["kind"] = actor.Kind,
                ["user"] = actor.User is { } user ? LedgerV1.FormatId(user) : null,
                ["role"] = actor.Role,
                ["supportGrant"] = actor.SupportGrant is { } grant ? LedgerV1.FormatId(grant) : null,
            },
            ["action"] = action,
            ["entity"] = new JsonObject { ["type"] = entityType, ["id"] = entityId },
            ["scope"] = scope?.DeepClone(),
            ["changes"] = changes?.DeepClone(),
            ["reason"] = reason,
            ["ipCommitment"] = ipCommitment is null ? null : Convert.ToHexStringLower(ipCommitment),
        };
        return Jcs.Canonicalize(entry);
    }

    /// <summary>The envelope of an entry, read from its canonical bytes.</summary>
    /// <exception cref="AuditFormatException">The bytes are not an entry of version 1: other keys (in the envelope, the actor or the entity), another
    /// version, an id that is not a lowercase UUID, a <c>seq</c> below 1, a name or an entity id out of its form, an instant not in the canonical format,
    /// a scope that is not an object, changes that are not an array or an IP commitment that is not 64 lowercase hex digits.</exception>
    public static AuditEntryV1 Parse(ReadOnlyMemory<byte> canonicalBytes)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(canonicalBytes);
        }
        catch (JsonException exception)
        {
            throw new AuditFormatException("The entry is not JSON.", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            RequireKeys(root, Keys, "An entry has exactly the keys v, tenant, seq, occurredAt, actor, action, entity, scope, changes, reason and ipCommitment.");
            if (Integer(root, "v") != AuditV1.Version)
            {
                throw new AuditFormatException("The entry is not of version 1.");
            }

            var seq = Integer(root, "seq");
            if (seq < 1)
            {
                throw new AuditFormatException("The seq of an entry starts at 1.");
            }

            var occurredAt = Text(root, "occurredAt");
            if (!LedgerEntryV1.IsInstant(occurredAt))
            {
                throw new AuditFormatException("The occurredAt of an entry is RFC 3339 in UTC with milliseconds.");
            }

            var actor = root.GetProperty("actor");
            RequireKeys(actor, ActorKeys, "An actor has exactly the keys kind, user, role and supportGrant.");
            var kind = Matching(actor, "kind", ActorKind(), "The kind of an actor is a name of ASCII letters and digits of at most 16 characters.")!;
            var role = Matching(actor, "role", ShortName(), "The role of an actor is a name of ASCII letters and digits of at most 32 characters, or null.", nullable: true);

            var entity = root.GetProperty("entity");
            RequireKeys(entity, EntityKeys, "An entity has exactly the keys type and id.");
            var entityType = Matching(entity, "type", LongName(), "The type of an entity is a name of ASCII letters and digits of at most 64 characters.")!;
            var entityId = Matching(entity, "id", EntityIdText(), "The id of an entity is printable ASCII without spaces, of 1 to 64 characters.")!;

            var action = Matching(root, "action", LongName(), "The action of an entry is a name of ASCII letters and digits of at most 64 characters.")!;
            if (root.GetProperty("scope").ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
            {
                throw new AuditFormatException("The scope of an entry is an object or null.");
            }

            if (root.GetProperty("changes").ValueKind is not (JsonValueKind.Array or JsonValueKind.Null))
            {
                throw new AuditFormatException("The changes of an entry are an array or null.");
            }

            var reason = root.GetProperty("reason");
            if (reason.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            {
                throw new AuditFormatException("The reason of an entry is a string or null.");
            }

            var ipCommitment = Matching(root, "ipCommitment", Hash(), "The IP commitment of an entry is 64 lowercase hex digits, or null.", nullable: true);
            return new AuditEntryV1(
                Id(root, "tenant")!.Value,
                seq,
                occurredAt,
                new AuditActorV1(kind, Id(actor, "user", nullable: true), role, Id(actor, "supportGrant", nullable: true)),
                action,
                entityType,
                entityId,
                reason.ValueKind == JsonValueKind.Null ? null : reason.GetString(),
                ipCommitment);
        }
    }

    private static void Require(bool condition, string message, string parameter)
    {
        if (!condition)
        {
            throw new ArgumentException(message, parameter);
        }
    }

    private static void RequireKeys(JsonElement element, string[] keys, string message)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal).SequenceEqual(keys, StringComparer.Ordinal))
        {
            throw new AuditFormatException(message);
        }
    }

    private static long Integer(JsonElement root, string name)
    {
        var value = root.GetProperty(name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : throw new AuditFormatException($"The {name} of an entry is an integer.");
    }

    private static string Text(JsonElement root, string name)
    {
        var value = root.GetProperty(name);
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new AuditFormatException($"The {name} of an entry is a string.");
    }

    private static string? Matching(JsonElement element, string name, Regex form, string message, bool nullable = false)
    {
        var value = element.GetProperty(name);
        if (nullable && value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String && form.IsMatch(value.GetString()!) ? value.GetString() : throw new AuditFormatException(message);
    }

    private static Guid? Id(JsonElement element, string name, bool nullable = false)
    {
        var text = Matching(element, name, LedgerEntryV1.LowercaseUuid(), $"The {name} of an entry is a UUID in lowercase{(nullable ? ", or null" : string.Empty)}.", nullable);
        return text is null ? null : Guid.ParseExact(text, "D");
    }

    // \z and never $, as in LedgerEntryV1: two verifiers must give the same verdict on the same bytes (TST-044). The lengths are those of the columns
    // of 06 (ActorKind vc(16), ActorRole vc(32), Action, EntityType and EntityId vc(64)); every character they admit is ASCII, so a length in UTF-16
    // units (.NET) and in code points (the reference verifier) is the same number.
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{0,15}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ActorKind();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{0,31}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ShortName();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LongName();

    [GeneratedRegex(@"^[!-~]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex EntityIdText();

    [GeneratedRegex(@"^[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Hash();
}

/// <summary>Who did an audited action (06 ENT-AuditEntry; the <c>[E]</c> block of 06 §2).</summary>
/// <param name="Kind">The <c>ActorKind</c> (<see cref="AuditActorKinds"/>).</param>
/// <param name="User">The <c>ActorUserId</c>, a global pseudonymous UUID, or null for the system.</param>
/// <param name="Role">The <c>ActorRole</c> the action was done with (a role code: <c>TenantAdmin</c>, <c>HrGeneralist</c>…), or null.</param>
/// <param name="SupportGrant">The <c>SupportGrantId</c> of an assisted access (RF-ADM-017 CA2, PRV-031), or null.</param>
public sealed record AuditActorV1(string Kind, Guid? User, string? Role, Guid? SupportGrant);

/// <summary>
/// The kinds of actor of 06 §2 (<c>CHECK IN ('User','System','Kiosk','Support')</c>). As with the types of the ledger, a verifier never refuses an entry
/// for its kind; the database is what keeps the list closed.
/// </summary>
public static class AuditActorKinds
{
    /// <summary>A person who signed in.</summary>
    public const string User = "User";

    /// <summary>The platform itself: a job or a reaction to an event.</summary>
    public const string System = "System";

    /// <summary>A kiosk, with the identity of the device.</summary>
    public const string Kiosk = "Kiosk";

    /// <summary>Platform support with a grant of the tenant ("acceso asistido", RF-ADM-017 CA2).</summary>
    public const string Support = "Support";

    /// <summary>The four kinds, in the order of 06.</summary>
    public static IReadOnlyList<string> All { get; } = [User, System, Kiosk, Support];
}

/// <summary>Bytes that are not an entry of <c>jornada-audit/v1</c>.</summary>
public sealed class AuditFormatException : FormatException
{
    /// <summary>Creates the exception.</summary>
    public AuditFormatException()
    {
    }

    /// <summary>Creates the exception.</summary>
    public AuditFormatException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    public AuditFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
