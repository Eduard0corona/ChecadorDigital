using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The daily anchors of the tenant (07 API-Integrity: <c>GET /integrity/anchors?from=&amp;to=</c>, SEC-007), in the order of their UTC day and by pages of
/// a cursor: the SQL index of each <c>anchor.json</c> with the root of each employer, the paths of its WORM blobs and the state of its verification
/// (BLK-F1-015 part 15f-1). A verifier reads the blobs at those paths and checks them with <c>jornada-verify</c>: the hashes here are what the index says,
/// not a proof.
/// </summary>
/// <remarks>
/// SUPUESTO: an anchor covers the whole tenant (its <c>tenantRoot</c> and the root and the leaves of every employer), so reading it takes a scope of the
/// whole tenant for <c>Integrity.View</c> (the administrator, and HR or the auditor assigned to the tenant). With a narrower scope the answer is 403; the
/// proof of a worker in reach (<c>GET /integrity/proofs</c>, part 15f-2) is how such a caller ties a chain to an anchor.
/// </remarks>
/// <param name="Scope">The scope of the caller for <c>Integrity.View</c>.</param>
/// <param name="From">The first UTC day (inclusive, <c>yyyy-MM-dd</c>), or null for the first anchor.</param>
/// <param name="To">The last UTC day (inclusive, <c>yyyy-MM-dd</c>), or null for the last anchor.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default (07 §1.5).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page, or null.</param>
internal sealed record ListAnchorsQuery(EmployeeScope Scope, string? From, string? To, int? Limit, string? Cursor) : IQuery<AnchorPage>;

/// <summary>The shape of the query; never the values in the messages.</summary>
internal sealed class ListAnchorsValidator : IValidator<ListAnchorsQuery>
{
    public IReadOnlyList<Error> Validate(ListAnchorsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        var from = ListAnchorsHandler.Day(instance.From);
        var to = ListAnchorsHandler.Day(instance.To);
        if (instance.From is not null && from is null)
        {
            errors.Add(Invalid("from", "La fecha debe tener la forma aaaa-mm-dd, entre los años 1900 y 9998."));
        }

        if (instance.To is not null && to is null)
        {
            errors.Add(Invalid("to", "La fecha debe tener la forma aaaa-mm-dd, entre los años 1900 y 9998."));
        }

        if (from is { } first && to is { } last && last < first)
        {
            errors.Add(Invalid("to", "El fin del rango no puede ser anterior a su inicio."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && ListAnchorsHandler.After(instance) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Reads one page of <c>integ.DailyAnchor</c> by its key (tenant and day) and the roots of those days from <c>integ.DailyMerkleRoot</c>. Row-level security
/// bounds the tenant (SEC-003). Rows are append-only (TST-046) except their verification, so a page never changes but for that state.
/// </summary>
internal sealed class ListAnchorsHandler(IntegrityDbContext context) : IQueryHandler<ListAnchorsQuery, AnchorPage>
{
    private static readonly InstantPattern InstantText = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    public async Task<Result<AnchorPage>> Handle(ListAnchorsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!query.Scope.IsWholeTenant)
        {
            return Error.Forbidden(ErrorCodes.Forbidden, "Los anclajes cubren a todo el tenant: consultarlos requiere un alcance de todo el tenant.");
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var from = Day(query.From);
        var to = Day(query.To);
        var after = After(query);
        var anchors = context.DailyAnchors.AsNoTracking();
        if (from is { } first)
        {
            anchors = anchors.Where(anchor => anchor.AnchorDate >= first);
        }

        if (to is { } last)
        {
            anchors = anchors.Where(anchor => anchor.AnchorDate <= last);
        }

        if (after is { } previous)
        {
            anchors = anchors.Where(anchor => anchor.AnchorDate > previous);
        }

        var rows = await anchors.OrderBy(static anchor => anchor.AnchorDate).Take(limit + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var page = rows.Take(limit).ToList();
        var roots = new Dictionary<DateOnly, List<DailyMerkleRoot>>();
        if (page.Count > 0)
        {
            var start = page[0].AnchorDate;
            var end = page[^1].AnchorDate;
            foreach (var root in await context.DailyMerkleRoots
                .AsNoTracking()
                .Where(root => root.AnchorDate >= start && root.AnchorDate <= end)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                (roots.TryGetValue(root.AnchorDate, out var ofDay) ? ofDay : roots[root.AnchorDate] = []).Add(root);
            }
        }

        var items = page.Select(anchor => Anchor(anchor, roots.GetValueOrDefault(anchor.AnchorDate) ?? [])).ToList();
        var next = rows.Count > limit ? new NameCursor(items[^1].Date, Guid.Empty).Encode(Filters(query)) : null;
        return new AnchorPage(items, next);
    }

    /// <summary>
    /// The UTC day of <paramref name="text"/> in the form <c>yyyy-MM-dd</c>, between 1900 and 9998 like the dates of the other modules, or null. The
    /// ISO pattern also reads the year 0000 and negative years, which <see cref="DateOnly"/> cannot hold.
    /// </summary>
    internal static DateOnly? Day(string? text) =>
        text is not null && LocalDatePattern.Iso.Parse(text) is { Success: true } parsed && parsed.Value.Year is >= 1900 and <= 9998
            ? parsed.Value.ToDateOnly()
            : null;

    /// <summary>The filters of the query, as its cursor keeps them: a cursor of another range is refused.</summary>
    internal static string Filters(ListAnchorsQuery query) => $"from={query.From}&to={query.To}";

    /// <summary>The day of the last anchor of the previous page, or null when the cursor does not decode or is of another query.</summary>
    internal static DateOnly? After(ListAnchorsQuery query) =>
        NameCursor.Decode(query.Cursor, Filters(query)) is { } cursor && cursor.Id == Guid.Empty ? Day(cursor.Name) : null;

    private static string Text(DateOnly day) => LocalDatePattern.Iso.Format(LocalDate.FromDateOnly(day));

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    private static string Utc(DateTime utc) => InstantText.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    private static AnchorView Anchor(DailyAnchor anchor, List<DailyMerkleRoot> roots) => new(
        Text(anchor.AnchorDate),
        Hex(anchor.AnchorSha256),
        Hex(anchor.PrevAnchorSha256),
        Hex(anchor.TenantRoot),
        anchor.LeafTotal,
        new AnchorAuditView(anchor.AuditSeq, Hex(anchor.AuditEntryHash)),
        [.. roots
            .OrderBy(static root => root.EmployerId, Comparer<Guid>.Create(AnchorV1.CompareIds))
            .Select(static root => new AnchorEmployerView(root.EmployerId, root.LeafCount, Hex(root.MerkleRoot), root.LeavesBlobPath, Hex(root.LeavesSha256)))],
        anchor.BlobPath,
        anchor.BlobVersionId,
        Utc(anchor.GeneratedAtUtc),
        anchor.Generator,
        new AnchorVerificationView(anchor.VerificationStatus, anchor.VerifiedAtUtc is { } verified ? Utc(verified) : null));
}

/// <summary>A page of the daily anchors of the tenant (07 API-Integrity), in the order of their UTC day.</summary>
/// <param name="Items">The anchors of the page.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record AnchorPage(IReadOnlyList<AnchorView> Items, string? NextCursor);

/// <summary>
/// The SQL index of the <c>anchor.json</c> of a UTC day (06 ENT-DailyAnchor, <c>jornada-anchor/v1</c>). Hashes in lowercase hexadecimal (07 API-Integrity).
/// </summary>
/// <param name="Date">The UTC day of the <c>recordedAt</c> of the entries it anchors, <c>yyyy-MM-dd</c>.</param>
/// <param name="AnchorSha256">The SHA-256 of the bytes of the blob <see cref="AnchorBlob"/>.</param>
/// <param name="PrevAnchorSha256">The hash of the document of the day before, or the genesis of the tenant.</param>
/// <param name="TenantRoot">The root of the tree of the employers.</param>
/// <param name="LeafTotal">The leaves of all the employers.</param>
/// <param name="Audit">The head of the audit log of the tenant that day.</param>
/// <param name="Employers">The root of each employer, in the order of the tree of the tenant.</param>
/// <param name="AnchorBlob">The path of the document in the WORM account: <c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/anchor.json</c>.</param>
/// <param name="AnchorBlobVersionId">The version of the blob, when the account keeps versions.</param>
/// <param name="GeneratedAt">The <c>generatedAt</c> of the document, RFC 3339 UTC with milliseconds.</param>
/// <param name="Generator">The <c>generator</c> of the document.</param>
/// <param name="Verification">The last comparison of <c>VerifyIntegrityJob</c>.</param>
internal sealed record AnchorView(
    string Date,
    string AnchorSha256,
    string PrevAnchorSha256,
    string TenantRoot,
    int LeafTotal,
    AnchorAuditView Audit,
    IReadOnlyList<AnchorEmployerView> Employers,
    string AnchorBlob,
    string? AnchorBlobVersionId,
    string GeneratedAt,
    string Generator,
    AnchorVerificationView Verification);

/// <summary>The head of the audit log of the tenant in a document (<c>audit</c> of <c>jornada-anchor/v1</c>).</summary>
/// <param name="Seq">The last entry of the log that day; 0 while the log is empty.</param>
/// <param name="EntryHash">That entry, or the genesis of the log while it is empty.</param>
internal sealed record AnchorAuditView(long Seq, string EntryHash);

/// <summary>The root of an employer in a document (06 ENT-DailyMerkleRoot).</summary>
/// <param name="EmployerId">The employer.</param>
/// <param name="LeafCount">Its workers with entries that day.</param>
/// <param name="Root">The root of its tree (RFC 6962).</param>
/// <param name="LeavesBlob">The path of its file of leaves: <c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/leaves/{employerId}.jsonl.gz</c>.</param>
/// <param name="LeavesSha256">The SHA-256 of the file of leaves before compression.</param>
internal sealed record AnchorEmployerView(Guid EmployerId, int LeafCount, string Root, string LeavesBlob, string LeavesSha256);

/// <summary>The state of the verification of an anchor (06 ENT-DailyAnchor).</summary>
/// <param name="Status"><c>Pending</c>, <c>Ok</c> or <c>Mismatch</c>.</param>
/// <param name="VerifiedAt">When <c>VerifyIntegrityJob</c> last compared it, RFC 3339 UTC with milliseconds; null while <c>Pending</c>.</param>
internal sealed record AnchorVerificationView(string Status, string? VerifiedAt);
