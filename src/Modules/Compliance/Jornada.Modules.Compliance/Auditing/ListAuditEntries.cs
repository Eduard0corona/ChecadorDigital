using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using AuditEntry = Jornada.Modules.Compliance.Persistence.AuditEntry;

namespace Jornada.Modules.Compliance.Auditing;

/// <summary>
/// The audit log of the tenant (07 API-Admin-Policies: <c>GET /audit-entries?actor=&amp;entityType=&amp;entityId=&amp;action=&amp;fromInstant=&amp;toInstant=</c>;
/// RF-ADM-017, RNF-023), from the newest entry to the oldest and by pages of a cursor. Row-level security bounds the tenant (SEC-003); the scope of the
/// caller for <c>Audit.View</c> bounds the entries inside it (<see cref="ListAuditEntriesHandler"/>).
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Audit.View</c>.</param>
/// <param name="Actor">Only the entries of this person (their user id).</param>
/// <param name="EntityType">Only the entries about this kind of entity (<c>Employee</c>, <c>WorkSite</c>…).</param>
/// <param name="EntityId">Only the entries about this entity.</param>
/// <param name="Action">Only the entries of this action (<c>EmployeeUpdated</c>…).</param>
/// <param name="FromInstant">Only the entries recorded at or after this instant (RFC 3339).</param>
/// <param name="ToInstant">Only the entries recorded before this instant (RFC 3339).</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListAuditEntriesQuery(
    EmployeeScope Scope,
    Guid? Actor,
    string? EntityType,
    string? EntityId,
    string? Action,
    string? FromInstant,
    string? ToInstant,
    int? Limit,
    string? Cursor) : IQuery<AuditEntryPage>;

/// <summary>The shape of the query: the names in the form of their columns (<c>jornada-audit/v1</c>), and never the values in the messages.</summary>
internal sealed partial class ListAuditEntriesValidator : IValidator<ListAuditEntriesQuery>
{
    public IReadOnlyList<Error> Validate(ListAuditEntriesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Actor == Guid.Empty)
        {
            errors.Add(Invalid("actor", "El actor es el id de una persona."));
        }

        if (instance.EntityType is { } entityType && !Name().IsMatch(entityType))
        {
            errors.Add(Invalid("entityType", "El tipo de entidad son letras y dígitos ASCII, de 1 a 64, empezando por una letra."));
        }

        if (instance.EntityId is { } entityId && !EntityIdText().IsMatch(entityId))
        {
            errors.Add(Invalid("entityId", "El id de la entidad son de 1 a 64 caracteres ASCII visibles, sin espacios."));
        }

        if (instance.Action is { } action && !Name().IsMatch(action))
        {
            errors.Add(Invalid("action", "La acción son letras y dígitos ASCII, de 1 a 64, empezando por una letra."));
        }

        var from = ListAuditEntriesHandler.Parse(instance.FromInstant);
        var to = ListAuditEntriesHandler.Parse(instance.ToInstant);
        if (instance.FromInstant is not null && from is null)
        {
            errors.Add(Invalid("fromInstant", "Un instante va en RFC 3339, entre los años 0001 y 9998, por ejemplo 2026-12-01T00:00:00Z."));
        }

        if (instance.ToInstant is not null && to is null)
        {
            errors.Add(Invalid("toInstant", "Un instante va en RFC 3339, entre los años 0001 y 9998, por ejemplo 2026-12-31T00:00:00Z."));
        }

        if (from is { } start && to is { } end && end <= start)
        {
            errors.Add(Invalid("toInstant", "El fin del rango debe ser posterior a su inicio."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && ListAuditEntriesHandler.After(instance) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    /// <summary>The form of <c>action</c> and <c>entityType</c> in <c>jornada-audit/v1</c> (ASCII letters and digits, at most 64).</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    /// <summary>The form of <c>entityId</c> in <c>jornada-audit/v1</c> (printable ASCII without spaces, 1 to 64).</summary>
    [GeneratedRegex(@"^[!-~]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex EntityIdText();
}

/// <summary>
/// The entries the caller reaches, newest first (<c>seq</c> descending: the audit chain reads the instant of an entry under the lock of the head, 05
/// §5.2), by pages whose cursor is the <c>seq</c> of the last entry. The range of instants filters <c>OccurredAtUtc</c> itself (its index, RNF-023) and is
/// never turned into a range of <c>seq</c>: a clock that stepped back would make that range skip entries. Whoever reaches the whole tenant sees every
/// entry. With a narrower scope, only the entries of the workers it reaches today (<c>SUPUESTO</c>, BLK-F1-003 note §9): the entity of every action of a
/// worker is the worker (<c>Employee</c>, part 3c-3b), and the other entries (the structure, the roles) are about the whole tenant. A grant with a
/// condition reaches nobody yet (the entries about devices of the device administrator: <c>IScopeResolver</c> fails closed), so it sees none.
/// </summary>
internal sealed class ListAuditEntriesHandler(ComplianceDbContext context, IEmployeeScopeFilter scopeFilter, ITenantMembers members)
    : IQueryHandler<ListAuditEntriesQuery, AuditEntryPage>
{
    /// <summary>The entity of every entry about a worker (BLK-F1-003 part 3c-3b: <c>OrganizationAudit.Entities.Employee</c>).</summary>
    internal const string WorkerEntity = "Employee";

    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    public async Task<Result<AuditEntryPage>> Handle(ListAuditEntriesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var reached = await query.Scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);

        // 07 §1.7 and TST-050: a person who never belonged to the tenant does not exist here (the history of one who left stays theirs). A scope that
        // reaches nobody (a grant with a condition) skips the check: no person has entries in its reach, so a 404 would only tell a member of the tenant
        // from a stranger (MINOR of #123).
        if (query.Actor is { } actor && reached is not { Count: 0 }
            && await members.GetStatusAsync(UserId.From(actor), cancellationToken).ConfigureAwait(false) == TenantMemberStatus.None)
        {
            return NotFound();
        }

        var entries = Visible(reached);
        if (query.EntityId is { } entityId
            && !await entries.Where(row => row.EntityId == entityId && (query.EntityType == null || row.EntityType == query.EntityType))
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            // An entity without entries in reach: of another tenant (RLS), outside the scope, or never audited. The same answer for all three.
            return NotFound();
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var before = After(query) ?? long.MaxValue;
        var from = Parse(query.FromInstant)?.ToDateTimeUtc();
        var to = Parse(query.ToInstant)?.ToDateTimeUtc();
        var filtered = entries.Where(row => row.Seq < before);
        if (query.Actor is { } person)
        {
            filtered = filtered.Where(row => row.ActorUserId == person);
        }

        if (query.EntityType is { } entityType)
        {
            filtered = filtered.Where(row => row.EntityType == entityType);
        }

        if (query.EntityId is { } entity)
        {
            filtered = filtered.Where(row => row.EntityId == entity);
        }

        if (query.Action is { } action)
        {
            filtered = filtered.Where(row => row.Action == action);
        }

        if (from is { } start)
        {
            filtered = filtered.Where(row => row.OccurredAtUtc >= start);
        }

        if (to is { } end)
        {
            filtered = filtered.Where(row => row.OccurredAtUtc < end);
        }

        // The page is chosen by seq alone, and only its entries are then read whole (RNF-023). The index of a narrower scope carries the seq and the
        // columns of the filters, so choosing never leaves it. Chosen from whole entries, the page of a scope of 2,500 workers read 150,000 of them for
        // one: SQL Server expects a few dozen ids from OPENJSON whatever it holds, so it reads them whole before the sort (469,000 pages against 12,000).
        var page = filtered.OrderByDescending(static row => row.Seq).Take(limit + 1).Select(static row => row.Seq);
        var rows = await context.AuditEntries.AsNoTracking()
            .Where(row => page.Contains(row.Seq))
            .OrderByDescending(static row => row.Seq)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = rows.Take(limit).Select(Entry).ToList();
        var next = rows.Count > limit ? new NameCursor(items[^1].Seq.ToString(CultureInfo.InvariantCulture), Guid.Empty).Encode(Filters(query)) : null;
        return new AuditEntryPage(items, next);
    }

    /// <summary>
    /// An instant of the query in RFC 3339 (<c>Z</c> or an offset, with or without a fraction) that the column can be compared with, or null otherwise
    /// (MAJOR of #123: a 500 instead of a 400). NodaTime reads the year 0, which a <see cref="DateTime"/> does not hold, and an offset can carry the last
    /// day of the year 9999 past the instants NodaTime holds, where <see cref="OffsetDateTime.ToInstant"/> overflows: the local year goes from 1 to 9998,
    /// and the instant within the range of the column.
    /// </summary>
    internal static Instant? Parse(string? text) =>
        text is not null && OffsetDateTimePattern.ExtendedIso.Parse(text) is { Success: true, Value.Year: >= 1 and <= 9998 } parsed
        && parsed.Value.ToInstant() is var instant && instant >= EarliestUtc && instant <= LatestUtc
            ? instant
            : null;

    private static readonly Instant EarliestUtc = Instant.FromDateTimeUtc(DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));

    private static readonly Instant LatestUtc = Instant.FromDateTimeUtc(DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc));

    /// <summary>The filters of the query, as its cursor keeps them: a cursor of another query is refused (07 §1.5).</summary>
    internal static string Filters(ListAuditEntriesQuery query) =>
        string.Join(
            '&',
            "actor=" + query.Actor?.ToString("D", CultureInfo.InvariantCulture),
            "entityType=" + query.EntityType,
            "entityId=" + query.EntityId,
            "action=" + query.Action,
            "fromInstant=" + query.FromInstant,
            "toInstant=" + query.ToInstant);

    /// <summary>
    /// The <c>seq</c> of the last entry of the previous page, or null when the cursor does not decode, is of another query or names no position. The cursor
    /// is not signed (<see cref="NameCursor"/>): one made by hand only says where a page of what the caller already reaches starts.
    /// </summary>
    internal static long? After(ListAuditEntriesQuery query) =>
        NameCursor.Decode(query.Cursor, Filters(query)) is { } cursor
        && cursor.Id == Guid.Empty
        && cursor.Name.Length <= 19
        && cursor.Name.All(char.IsAsciiDigit)
        && long.TryParse(cursor.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var seq)
        && seq >= 1
            ? seq
            : null;

    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay entradas de esa persona o de esa entidad a tu alcance.");

    private static AuditEntryView Entry(AuditEntry entry) => new(
        entry.Seq,
        InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(entry.OccurredAtUtc, DateTimeKind.Utc))),
        new AuditActorView(entry.ActorKind, entry.ActorUserId, entry.ActorRole, entry.SupportGrantId, entry.SupportGrantId is not null),
        entry.Action,
        entry.EntityType,
        entry.EntityId,
        Json(entry.ScopeJson),
        Json(entry.ChangesJson),
        entry.Reason,
        entry.IpCommitment is { } commitment ? Convert.ToHexStringLower(commitment) : null,
        Convert.ToHexStringLower(entry.PrevHash),
        Convert.ToHexStringLower(entry.EntryHash));

    private static JsonElement? Json(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// The entries the scope reaches: all of them for the whole tenant, else those about the workers it reaches today. Their ids come from Organization
    /// (<see cref="IEmployeeScopeFilter.EmployeesAsync"/>): the scope reads the tables of the structure, which this context does not map (05 §3.4). They
    /// go as one parameter (<c>OPENJSON</c>), so a scope of thousands of workers never meets the limit of 2,100 parameters of SQL Server.
    /// </summary>
    private IQueryable<AuditEntry> Visible(IReadOnlyList<EmployeeId>? reached)
    {
        var entries = context.AuditEntries.AsNoTracking();
        if (reached is null)
        {
            return entries;
        }

        var ids = reached.Select(static employee => employee.Value.ToString("D", CultureInfo.InvariantCulture)).ToList();
        return entries.Where(row => row.EntityType == WorkerEntity && EF.Parameter(ids).Contains(row.EntityId));
    }
}

/// <summary>A page of the audit log (07 API-Admin-Policies), newest first.</summary>
/// <param name="Items">The entries of the page.</param>
/// <param name="NextCursor">The cursor of the next page (older entries), or null on the last one.</param>
internal sealed record AuditEntryPage(IReadOnlyList<AuditEntryView> Items, string? NextCursor);

/// <summary>
/// An entry of the audit log (06 ENT-AuditEntry), without a personal value in clear: a personal field of <see cref="Changes"/> is only
/// <c>{"field","changed","digest"}</c>. Every key of the canonical entry of <c>jornada-audit/v1</c> is here, so its bytes can be rebuilt and checked
/// against <see cref="EntryHash"/>.
/// </summary>
/// <param name="Seq">Its position in the audit log of the tenant, from 1.</param>
/// <param name="OccurredAt">When it was recorded, RFC 3339 UTC with milliseconds.</param>
/// <param name="Actor">Who did it.</param>
/// <param name="Action">What was done (<c>EmployeeUpdated</c>, <c>RoleGranted</c>…).</param>
/// <param name="EntityType">The kind of entity it was done to.</param>
/// <param name="EntityId">The id of that entity.</param>
/// <param name="Scope">What the action reached besides its entity, or null.</param>
/// <param name="Changes">The fields before and after (<c>{"field","before","after"}</c>, or <c>{"field","changed","digest"}</c> for a personal one), or null.</param>
/// <param name="Reason">The catalog text of the reason, or null.</param>
/// <param name="IpCommitment">The salted commitment of the IP (ADR-004) in lowercase hexadecimal, or null; never the IP.</param>
/// <param name="PrevHash">The <c>entryHash</c> of the previous entry (the genesis for the first) in lowercase hexadecimal.</param>
/// <param name="EntryHash">The hash of the entry in lowercase hexadecimal.</param>
internal sealed record AuditEntryView(
    long Seq,
    string OccurredAt,
    AuditActorView Actor,
    string Action,
    string EntityType,
    string EntityId,
    JsonElement? Scope,
    JsonElement? Changes,
    string? Reason,
    string? IpCommitment,
    string PrevHash,
    string EntryHash);

/// <summary>Who did an audited action (06 ENT-AuditEntry).</summary>
/// <param name="Kind">The kind of actor (<c>User</c>, <c>Support</c>, <c>System</c>…).</param>
/// <param name="UserId">The person, or null for the system.</param>
/// <param name="Role">The role the action was authorized with, or null.</param>
/// <param name="SupportGrantId">The assisted access it was done in, or null.</param>
/// <param name="AssistedAccess">Whether it was done in an assisted access of support (RF-ADM-017 CA2: marked "acceso asistido").</param>
internal sealed record AuditActorView(string Kind, Guid? UserId, string? Role, Guid? SupportGrantId, bool AssistedAccess);
