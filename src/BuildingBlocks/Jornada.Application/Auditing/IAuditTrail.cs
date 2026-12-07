using System.Text.Json.Nodes;

namespace Jornada.Application.Auditing;

/// <summary>
/// The business audit log (06 ENT-AuditEntry, RF-ADM-017, SEC-045): what an administrative command changed, who did it, with which role, over which
/// scope, from which network and why. Unlike <see cref="IAuditSink"/>, which hears the type and outcome of every command after it ends, a handler calls this
/// port inside its own transaction, as the last step before it ends, so the entry commits or rolls back with the change it describes. Compliance implements
/// it over <c>compl.AuditEntry</c> and chains each entry per tenant (05 §5.2); the actor and the network come from <see cref="IAuditActorAccessor"/>.
/// </summary>
public interface IAuditTrail
{
    /// <summary>
    /// Records <paramref name="record"/> in the audit log of the tenant in scope, in the transaction of the command in progress. Call it last in the command:
    /// it locks the head of the audit log of the tenant until the command ends (05 §5.2), and after the facts the command chains for its workers.
    /// </summary>
    /// <param name="record">What was done.</param>
    /// <param name="cancellationToken">Cancels the record.</param>
    /// <returns>The <c>seq</c> of the entry in the audit log of the tenant.</returns>
    /// <exception cref="InvalidOperationException">There is no command transaction or no tenant in progress.</exception>
    /// <exception cref="ArgumentException">A name, the entity id or a field is not in the form of its column.</exception>
    Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken);
}

/// <summary>An audited action, without its actor (06 ENT-AuditEntry).</summary>
/// <param name="Action">What was done (<c>GeofenceChanged</c>, <c>RoleGranted</c>…): ASCII letters and digits, at most 64.</param>
/// <param name="EntityType">The kind of thing it was done to: ASCII letters and digits, at most 64.</param>
/// <param name="EntityId">The id of that thing: printable ASCII without spaces, 1 to 64 characters.</param>
public sealed record AuditRecord(string Action, string EntityType, string EntityId)
{
    /// <summary>What the action reached (a filter, an area, a period…), without personal values; null when it reached only the entity.</summary>
    public JsonObject? Scope { get; init; }

    /// <summary>The fields before and after. A personal field goes only as <see cref="AuditChange.Personal"/>, never in clear.</summary>
    public IReadOnlyList<AuditChange> Changes { get; init; } = [];

    /// <summary>The catalog text of the reason (at most 400 characters), or null. Free text goes to the notes of its module, never here.</summary>
    public string? Reason { get; init; }

    /// <summary>
    /// The salt (32 bytes) of the commitment to the IP of the actor, when the command already committed to that IP with it in a record of its own (the
    /// <c>ipCommitment</c> of the response to a correction, RN-162): the entry then carries the same commitment, and the IP it keeps for a year verifies
    /// both. Null for a new random salt, the usual case.
    /// </summary>
    public IReadOnlyList<byte>? IpSalt { get; init; }
}

/// <summary>
/// One field of an audited change. <see cref="Plain"/> keeps the values (a radius, a status, a date); <see cref="Personal"/> keeps only whether the value
/// changed and a digest of the new one with a key of the tenant (06 ENT-AuditEntry: <c>{"field":"Email","changed":true,"digest":"…"}</c>);
/// <see cref="Sensitive"/> keeps only whether a sensitive value of few possible values changed, without a digest.
/// </summary>
public abstract record AuditChange
{
    private protected AuditChange(string field)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        Field = field;
    }

    /// <summary>The name of the field (<c>radiusM</c>, <c>Email</c>…).</summary>
    public string Field { get; }

    /// <summary>A field without personal data, with its values before and after (integers, strings, booleans, objects or arrays of them; never decimals).</summary>
    /// <param name="field">The name of the field.</param>
    /// <param name="before">The value before, or null.</param>
    /// <param name="after">The value after, or null.</param>
    public static AuditChange Plain(string field, JsonNode? before, JsonNode? after) => new PlainChange(field, before, after);

    /// <summary>A field with personal data (06 §1 <b>DP</b>): only whether it changed and the digest of the new value reach the audit log.</summary>
    /// <param name="field">The name of the field.</param>
    /// <param name="before">The value before, or null. Never stored: it only says whether the value changed.</param>
    /// <param name="after">The value after, or null. Stored only as its digest.</param>
    public static AuditChange Personal(string field, string? before, string? after) => new PersonalChange(field, before, after);

    /// <summary>
    /// A field with sensitive personal data (06 §1 <b>DS</b>) of few possible values, such as the restriction of overtime (RN-086): only whether it changed.
    /// A digest would give it away: with two values per tenant, the digest of the usual one repeats in every entry and the other one names the person.
    /// </summary>
    /// <param name="field">The name of the field.</param>
    /// <param name="before">The value before, or null. Never stored: it only says whether the value changed.</param>
    /// <param name="after">The value after, or null. Never stored, not even as a digest.</param>
    public static AuditChange Sensitive(string field, string? before, string? after) => new SensitiveChange(field, before, after);
}

/// <summary>A field without personal data (<see cref="AuditChange.Plain"/>).</summary>
public sealed record PlainChange : AuditChange
{
    internal PlainChange(string field, JsonNode? before, JsonNode? after)
        : base(field)
    {
        Before = before;
        After = after;
    }

    /// <summary>The value before, or null.</summary>
    public JsonNode? Before { get; }

    /// <summary>The value after, or null.</summary>
    public JsonNode? After { get; }
}

/// <summary>A field with personal data (<see cref="AuditChange.Personal"/>). Its <see cref="ToString"/> never shows the values.</summary>
public sealed record PersonalChange : AuditChange
{
    internal PersonalChange(string field, string? before, string? after)
        : base(field)
    {
        Before = before;
        After = after;
    }

    /// <summary>The value before, or null.</summary>
    public string? Before { get; }

    /// <summary>The value after, or null.</summary>
    public string? After { get; }

    /// <summary>Whether the value changed (ordinal comparison).</summary>
    public bool Changed => !string.Equals(Before, After, StringComparison.Ordinal);

    /// <inheritdoc />
    public override string ToString() => $"PersonalChange {{ Field = {Field}, Changed = {Changed} }}";
}

/// <summary>A field with sensitive personal data of few values (<see cref="AuditChange.Sensitive"/>). Its <see cref="ToString"/> never shows the values.</summary>
public sealed record SensitiveChange : AuditChange
{
    internal SensitiveChange(string field, string? before, string? after)
        : base(field)
    {
        Before = before;
        After = after;
    }

    /// <summary>The value before, or null.</summary>
    public string? Before { get; }

    /// <summary>The value after, or null.</summary>
    public string? After { get; }

    /// <summary>Whether the value changed (ordinal comparison).</summary>
    public bool Changed => !string.Equals(Before, After, StringComparison.Ordinal);

    /// <inheritdoc />
    public override string ToString() => $"SensitiveChange {{ Field = {Field}, Changed = {Changed} }}";
}
