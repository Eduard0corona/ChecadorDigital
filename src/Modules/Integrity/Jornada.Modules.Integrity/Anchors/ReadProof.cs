using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The proof of inclusion of a worker in the anchor of a UTC day (07 API-Integrity: <c>GET /integrity/proofs?employeeId=&amp;date=</c>, 05 §5.6; BLK-F1-015
/// part 15f-2): the leaf of its last entry recorded that day, its RFC 6962 audit path to the root of its employer, and the path of that employer to the
/// <c>tenantRoot</c> of the day. With the <c>anchor.json</c> of the WORM account, a verifier checks that the entry was anchored without reading any other
/// worker. The scope of the caller for <c>Integrity.View</c> bounds the worker (07 §2.3: outside it, 404), as for the chain.
/// </summary>
/// <param name="Scope">The scope of the caller for <c>Integrity.View</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Date">The UTC day of the <c>recordedAt</c> of the entry (<c>yyyy-MM-dd</c>).</param>
internal sealed record ReadProofQuery(EmployeeScope Scope, Guid? EmployeeId, string? Date) : IQuery<InclusionProof>;

/// <summary>The shape of the query; never the values in the messages.</summary>
internal sealed class ReadProofValidator : IValidator<ReadProofQuery>
{
    public IReadOnlyList<Error> Validate(ReadProofQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.EmployeeId is null || instance.EmployeeId == Guid.Empty)
        {
            errors.Add(Invalid("employeeId", "Indica el trabajador."));
        }

        if (instance.Date is null)
        {
            errors.Add(Invalid("date", "Indica el día."));
        }
        else if (ListAnchorsHandler.Day(instance.Date) is null)
        {
            errors.Add(Invalid("date", "La fecha debe tener la forma aaaa-mm-dd, entre los años 1900 y 9998."));
        }

        return errors;
    }

    private static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);
}

/// <summary>
/// Builds the proof from SQL: the leaves of the employer that day with the same query the anchor used (<see cref="DailyLeaves"/>), and the roots of
/// <c>integ.DailyMerkleRoot</c> with the audit head of <c>integ.DailyAnchor</c> for the tree of the tenant. Before answering, it recomputes the root of the
/// employer and the <c>tenantRoot</c> and compares them with the index: a ledger that no longer gives the anchored roots has no valid proof, and the answer
/// is 409 <c>AnchorMismatch</c> instead of a proof that would not verify.
/// </summary>
internal sealed class ReadProofHandler(IntegrityDbContext context, IEmployeeScopeFilter scopeFilter) : IQueryHandler<ReadProofQuery, InclusionProof>
{
    /// <summary>
    /// The ledger of the day no longer gives the roots of its anchor (SUPUESTO: a code of this module, 07 §1.3 has none for it). <c>VerifyIntegrityJob</c>
    /// reports the same day as a mismatch.
    /// </summary>
    public const string AnchorMismatch = "AnchorMismatch";

    public async Task<Result<InclusionProof>> Handle(ReadProofQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var employee = Jornada.SharedKernel.EmployeeId.From(query.EmployeeId!.Value);
        if (!await query.Scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            // 07 §2.3 and §1.7: outside the scope the worker does not exist for the caller.
            return NotFound();
        }

        var day = ListAnchorsHandler.Day(query.Date)!.Value;
        var anchor = await context.DailyAnchors.AsNoTracking().SingleOrDefaultAsync(row => row.AnchorDate == day, cancellationToken).ConfigureAwait(false);
        if (anchor is null)
        {
            // A day not anchored yet (or of another tenant, RLS): the same answer as a worker without entries that day.
            return NotFound();
        }

        var start = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var last = await context.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.EmployeeId == employee && entry.RecordedAtUtc >= start && entry.RecordedAtUtc < end)
            .OrderByDescending(static entry => entry.Seq)
            .Select(static entry => new { entry.EmployerId, entry.Seq })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (last is null)
        {
            return NotFound();
        }

        // The leaf of the worker is the last entry of the day under the employer of that entry: a worker moved to another employer during the day has a
        // leaf under each one, and the proof is of the last.
        var leaves = await DailyLeaves.ReadAsync(context, day, last.EmployerId, cancellationToken).ConfigureAwait(false);
        var leafIndex = IndexOf(leaves, static leaf => leaf.Employee, employee.Value);
        var roots = await context.DailyMerkleRoots.AsNoTracking().Where(row => row.AnchorDate == day).ToListAsync(cancellationToken).ConfigureAwait(false);
        var employers = roots
            .OrderBy(static row => row.EmployerId, Comparer<Guid>.Create(AnchorV1.CompareIds))
            .Select(static row => new AnchorEmployerV1(row.EmployerId, row.LeafCount, row.MerkleRoot))
            .ToList();
        var employerIndex = IndexOf(employers, static element => element.Employer, last.EmployerId);
        if (leafIndex < 0 || leaves[leafIndex].Seq != last.Seq || employerIndex < 0)
        {
            return Mismatch();
        }

        var leafHashes = leaves.Select(static leaf => leaf.Hash()).ToList();
        var employerRoot = MerkleTree.Root(leafHashes);
        var element = employers[employerIndex];
        var tenantLeaves = AnchorV1.TenantLeafHashes(employers, new AnchorAuditHeadV1(anchor.AuditSeq, anchor.AuditEntryHash));
        if (element.LeafCount != leaves.Count || !element.Root.Span.SequenceEqual(employerRoot) || !MerkleTree.Root(tenantLeaves).AsSpan().SequenceEqual(anchor.TenantRoot))
        {
            return Mismatch();
        }

        var leaf = leaves[leafIndex];
        return new InclusionProof(
            employee.Value,
            LocalDatePattern.Iso.Format(LocalDate.FromDateOnly(day)),
            new ProofLeafView(leaf.Employee, leaf.Seq, Hex(leaf.EntryHash.Span)),
            last.EmployerId,
            Hex(employerRoot),
            leafIndex,
            leaves.Count,
            [.. MerkleTree.AuditPath(leafIndex, leafHashes).Select(static hash => Hex(hash))],
            Hex(anchor.TenantRoot),
            employerIndex,
            tenantLeaves.Count,
            [.. MerkleTree.AuditPath(employerIndex, tenantLeaves).Select(static hash => Hex(hash))],
            Hex(anchor.AnchorSha256),
            anchor.BlobPath);
    }

    private static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "No hay una prueba de ese trabajador para ese día a tu alcance.");

    private static Error Mismatch() =>
        Error.Conflict(AnchorMismatch, "Los registros de ese día ya no coinciden con su anclaje, así que no hay una prueba válida. La verificación de integridad lo reporta.");

    private static int IndexOf<T>(IReadOnlyList<T> items, Func<T, Guid> id, Guid value)
    {
        for (var index = 0; index < items.Count; index++)
        {
            if (id(items[index]) == value)
            {
                return index;
            }
        }

        return -1;
    }

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);
}

/// <summary>
/// The proof of inclusion of the last entry of a worker on a UTC day (07 API-Integrity, 05 §5.6, RFC 9162 §2.1.3). Hashes in lowercase hexadecimal.
/// <c>leaf</c> hashes as <c>SHA-256(0x00 ‖ JCS(leaf))</c>; with <c>leafIndex</c>, <c>leafCount</c> and <c>auditPath</c> it gives <c>employerRoot</c>. The element
/// of the employer in <c>anchor.json</c> hashes the same way and, with <c>employerIndex</c>, <c>tenantLeafCount</c> and <c>tenantPath</c>, gives
/// <c>tenantRoot</c>, the one of the document whose SHA-256 is <c>anchorSha256</c>.
/// </summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Date">The UTC day, <c>yyyy-MM-dd</c>.</param>
/// <param name="Leaf">The leaf of the worker: its last entry recorded that day.</param>
/// <param name="EmployerId">The employer of that entry.</param>
/// <param name="EmployerRoot">The root of the tree of the employer that day.</param>
/// <param name="LeafIndex">The position of the leaf in that tree, from 0.</param>
/// <param name="LeafCount">The leaves of that tree.</param>
/// <param name="AuditPath">The audit path of the leaf, from the leaf to the root.</param>
/// <param name="TenantRoot">The <c>tenantRoot</c> of the day.</param>
/// <param name="EmployerIndex">The position of the element of the employer in the tree of the tenant, from 0.</param>
/// <param name="TenantLeafCount">The leaves of the tree of the tenant: the employers of the day and the audit head.</param>
/// <param name="TenantPath">The audit path of the element of the employer to the <c>tenantRoot</c>.</param>
/// <param name="AnchorSha256">The SHA-256 of the <c>anchor.json</c> of the day.</param>
/// <param name="AnchorBlob">The path of that document in the WORM account.</param>
internal sealed record InclusionProof(
    Guid EmployeeId,
    string Date,
    ProofLeafView Leaf,
    Guid EmployerId,
    string EmployerRoot,
    int LeafIndex,
    int LeafCount,
    IReadOnlyList<string> AuditPath,
    string TenantRoot,
    int EmployerIndex,
    int TenantLeafCount,
    IReadOnlyList<string> TenantPath,
    string AnchorSha256,
    string AnchorBlob);

/// <summary>A leaf of <c>jornada-anchor/v1</c>: the last entry of a worker under an employer on a UTC day.</summary>
/// <param name="Employee">The worker.</param>
/// <param name="Seq">The <c>seq</c> of the entry in the chain of the worker.</param>
/// <param name="EntryHash">The <c>entryHash</c> of the entry.</param>
internal sealed record ProofLeafView(Guid Employee, long Seq, string EntryHash);
