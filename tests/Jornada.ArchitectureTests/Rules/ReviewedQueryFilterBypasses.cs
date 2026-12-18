namespace Jornada.ArchitectureTests.Rules;

/// <summary>A use of EF Core's <c>IgnoreQueryFilters</c> in <c>src/</c>, accepted after review.</summary>
/// <param name="Assembly">Simple name of the assembly that contains the use.</param>
/// <param name="Method">Full name of the method that makes it: <c>Namespace.Type.Method</c> (nested types as <c>Outer+Inner</c>).</param>
/// <param name="Reason">Why the query still sees one tenant without the filter of EF, and who checked it.</param>
internal sealed record ReviewedQueryFilterBypass(string Assembly, string Method, string Reason);

/// <summary>
/// The reviewed list of rule 11 (BLK-F0-004): the only methods of <c>src/</c> that may call <c>IgnoreQueryFilters</c>. It starts empty. Every tenant table is
/// protected twice, by row-level security with <c>SESSION_CONTEXT</c> and by the named filter <c>"Tenant"</c> of <c>TenantDbContext</c> (CLAUDE.md invariant 1;
/// 05 §4.1–§4.5), and a query that switches the filter off keeps only the first. An entry needs a reason that names how the query stays in one tenant: the
/// expected case is a job of the Worker that walks the tenants one by one and opens an explicit <c>TenantScope</c> for each before it reads (BLK-F0-005), and
/// even then the filter of that scope already does the work, so a bypass is rarely needed. Keep it minimal; the rule reports an entry that no longer matches
/// a use.
/// </summary>
internal static class ReviewedQueryFilterBypasses
{
    /// <summary>The uses reviewed and accepted in the real solution.</summary>
    public static IReadOnlyList<ReviewedQueryFilterBypass> Official { get; } = [];
}
