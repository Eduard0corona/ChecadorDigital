using System.Buffers.Text;
using System.Globalization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Integrity.Ledger;

/// <summary>
/// The chain of one worker (07 API-Integrity: <c>GET /integrity/employees/{employeeId}/ledger?fromSeq=&amp;toSeq=&amp;cursor=</c>), in the order of
/// <c>seq</c> and by pages of a cursor, with the head the entries are read against. The scope of the caller for <c>Integrity.View</c> bounds the worker
/// (07 §2.3: outside it, 404), and a worker without a chain in the tenant of the request is not found either: the chain is what this module knows of a
/// worker (it consumes no module, 05 §3.4), and row-level security hides the chain of another tenant (SEC-003).
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Integrity.View</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="FromSeq">The first <c>seq</c> (inclusive), or null for 1.</param>
/// <param name="ToSeq">The last <c>seq</c> (inclusive), or null for the head.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ReadChainQuery(EmployeeScope Scope, Guid EmployeeId, long? FromSeq, long? ToSeq, int? Limit, string? Cursor) : IQuery<ChainPage>;

/// <summary>The shape of the query; never the values in the messages.</summary>
internal sealed class ReadChainValidator : IValidator<ReadChainQuery>
{
    public IReadOnlyList<Error> Validate(ReadChainQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.FromSeq is < 1)
        {
            errors.Add(Invalid("fromSeq", "La primera posición de la cadena es 1."));
        }

        if (instance.ToSeq is < 1)
        {
            errors.Add(Invalid("toSeq", "La primera posición de la cadena es 1."));
        }

        if (instance.FromSeq is { } from && instance.ToSeq is { } to && to < from)
        {
            errors.Add(Invalid("toSeq", "El fin del rango no puede ser anterior a su inicio."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && ReadChainHandler.After(instance) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Reads the head first and then the entries up to its <c>LastSeq</c>: the head and its entries commit in one transaction (05 §5.5), so every entry the
/// head counts is there, and a page never shows an entry beyond the head it returns.
/// </summary>
internal sealed class ReadChainHandler(IntegrityDbContext context, IEmployeeScopeFilter scopeFilter) : IQueryHandler<ReadChainQuery, ChainPage>
{
    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    public async Task<Result<ChainPage>> Handle(ReadChainQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.EmployeeId == Guid.Empty)
        {
            // The empty UUID names no worker, and EmployeeId.From refuses it: the same 404 as one that does not exist, never a 500.
            return NotFound();
        }

        var employee = EmployeeId.From(query.EmployeeId);
        if (!await query.Scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            // 07 §2.3 and §1.7: outside the scope the worker does not exist for the caller.
            return NotFound();
        }

        var head = await context.ChainHeads.AsNoTracking().Where(row => row.EmployeeId == employee).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (head is null)
        {
            // A worker of the tenant before their first fact, or the id of a worker of another tenant (RLS): the same answer for both.
            return NotFound();
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var first = Math.Max(query.FromSeq ?? 1, (After(query) ?? 0) + 1);
        var last = Math.Min(query.ToSeq ?? head.LastSeq, head.LastSeq);
        var rows = await context.LedgerEntries.AsNoTracking()
            .Where(row => row.EmployeeId == employee && row.Seq >= first && row.Seq <= last)
            .OrderBy(static row => row.Seq)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var items = rows.Take(limit).Select(Entry).ToList();
        var next = rows.Count > limit ? new NameCursor(items[^1].Seq.ToString(CultureInfo.InvariantCulture), query.EmployeeId).Encode(Filters(query)) : null;
        return new ChainPage(query.EmployeeId, Head(head), items, next);
    }

    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay una cadena de ese trabajador a tu alcance.");

    /// <summary>The filters of the query, as its cursor keeps them: a cursor of another worker or another range is refused.</summary>
    internal static string Filters(ReadChainQuery query) =>
        string.Join(
            '&',
            "employeeId=" + query.EmployeeId.ToString("D", CultureInfo.InvariantCulture),
            "fromSeq=" + query.FromSeq?.ToString(CultureInfo.InvariantCulture),
            "toSeq=" + query.ToSeq?.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// The last <c>seq</c> of the previous page, or null when the cursor does not decode, is of another query or names no position. A position has a next
    /// one: the cursor is not signed (<see cref="NameCursor"/>), and one made by hand with <see cref="long.MaxValue"/> would turn the next <c>seq</c>
    /// into <see cref="long.MinValue"/> and start the chain again at 1.
    /// </summary>
    internal static long? After(ReadChainQuery query) =>
        NameCursor.Decode(query.Cursor, Filters(query)) is { } cursor
        && cursor.Id == query.EmployeeId
        && cursor.Name.Length <= 19
        && cursor.Name.All(char.IsAsciiDigit)
        && long.TryParse(cursor.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var seq)
        && seq is >= 1 and < long.MaxValue
            ? seq
            : null;

    private static ChainHeadView Head(ChainHead head) => new(
        head.LastSeq,
        Convert.ToHexStringLower(head.LastEntryHash),
        Convert.ToHexStringLower(head.GenesisHash),
        InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(head.UpdatedAtUtc, DateTimeKind.Utc))));

    private static ChainEntryView Entry(LedgerEntry entry) => new(
        entry.Seq,
        entry.EntryType,
        entry.SourceId,
        entry.EmployerId,
        InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(entry.RecordedAtUtc, DateTimeKind.Utc))),
        Base64Url.EncodeToString(entry.CanonicalBytes),
        Convert.ToHexStringLower(entry.PrevHash),
        Convert.ToHexStringLower(entry.EntryHash),
        LedgerV1.Fingerprint(entry.EntryHash));
}

/// <summary>A page of the chain of a worker (07 API-Integrity), in the order of <c>seq</c>.</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Head">The head of the chain when the page was read.</param>
/// <param name="Items">The entries of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record ChainPage(Guid EmployeeId, ChainHeadView Head, IReadOnlyList<ChainEntryView> Items, string? NextCursor);

/// <summary>
/// The head of a chain (06 ENT-ChainHead): where it ends. With it a verifier also detects a tail deleted or rewritten (<c>jornada-ledger/v1</c>,
/// <c>SeqGap</c> and <c>HeadMismatch</c>). Hashes in lowercase hexadecimal (07 API-Integrity).
/// </summary>
/// <param name="LastSeq">The <c>seq</c> of the last entry (0 before the first).</param>
/// <param name="LastEntryHash">The <c>entryHash</c> of the last entry (the genesis before the first).</param>
/// <param name="GenesisHash">The genesis of the chain (05 §5.3).</param>
/// <param name="UpdatedAt">When the head last moved, RFC 3339 UTC with milliseconds.</param>
internal sealed record ChainHeadView(long LastSeq, string LastEntryHash, string GenesisHash, string UpdatedAt);

/// <summary>
/// An entry of the chain (06 ENT-LedgerEntry). <see cref="CanonicalBytes"/> are the bytes the hash covers, exactly as stored: a verifier recomputes
/// <c>entryHash = SHA-256(prevHash ‖ bytes)</c> from them, never from the other fields, which only repeat what the bytes say.
/// </summary>
/// <param name="Seq">The position, from 1.</param>
/// <param name="EntryType">The type (05 §5.2).</param>
/// <param name="SourceId">The id of the fact.</param>
/// <param name="EmployerId">The employer of the labour relation of the fact.</param>
/// <param name="RecordedAt">The <c>recordedAt</c> of the entry, RFC 3339 UTC with milliseconds.</param>
/// <param name="CanonicalBytes">The canonical bytes (JCS, <c>jornada-ledger/v1</c>) in base64url without padding.</param>
/// <param name="PrevHash">The <c>entryHash</c> of the previous entry (the genesis for the first), in lowercase hexadecimal.</param>
/// <param name="EntryHash">The hash of the entry, in lowercase hexadecimal.</param>
/// <param name="Fingerprint">The first 8 characters of the hash in the base32 of Crockford, as the receipt shows it (RF-MAR-012).</param>
internal sealed record ChainEntryView(
    long Seq,
    string EntryType,
    Guid SourceId,
    Guid EmployerId,
    string RecordedAt,
    string CanonicalBytes,
    string PrevHash,
    string EntryHash,
    string Fingerprint);
