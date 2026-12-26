using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// What the single pipeline of personal data and <c>IsHeld()</c> read (06 §8, access of the pipeline, <c>PA-021-19</c>; BLK-F1-033 part 33g-1b): the run,
/// the ARCO request with its authorized resolution, what a measure already executed, the legal holds in force and where the person was placed. Every host
/// reads them through the context of the module and Organization (<see cref="ContextRetentionReads"/>), except the retention host, which reads them only
/// through the signed procedures of <c>retention</c> (<see cref="SignedRetentionReader"/>): <c>jornada_retention_role</c> has no direct access to any of
/// these tables. Read only; every read is of the tenant of the operation, in the transaction of its command.
/// </summary>
internal interface IRetentionReads
{
    /// <summary>The run of <paramref name="tenant"/>, or null when it has none with that id.</summary>
    Task<RetentionRunRead?> FindRunAsync(TenantId tenant, Guid run, CancellationToken cancellationToken);

    /// <summary>The ARCO request of <paramref name="tenant"/> with its authorized resolution, or null when it has none with that id.</summary>
    /// <exception cref="InvalidOperationException">The request has more than one resolution (its key forbids it).</exception>
    Task<ArcoRequestRead?> FindArcoRequestAsync(TenantId tenant, Guid request, CancellationToken cancellationToken);

    /// <summary>The real execution (never a dry run) of <paramref name="measure"/> of the request over <paramref name="category"/>, or null.</summary>
    /// <exception cref="InvalidOperationException">The measure was executed twice for the category (the pipeline never records it twice).</exception>
    Task<ArcoExecutionRead?> FindExecutionAsync(TenantId tenant, Guid request, string measure, string category, CancellationToken cancellationToken);

    /// <summary>
    /// The holds of <paramref name="tenant"/> that are not released, each with all its categories, in the order they were placed: one statement, so that
    /// a hold placed or released meanwhile is read whole or not at all.
    /// </summary>
    Task<IReadOnlyList<LegalHoldRow>> ActiveHoldsAsync(TenantId tenant, CancellationToken cancellationToken);

    /// <summary>
    /// Where the worker was placed, with what <c>IsHeld()</c> reads of it (its labour relations and its adscriptions), or null when no worker of
    /// <paramref name="tenant"/> has that id.
    /// </summary>
    Task<EmployeePlacements?> FindPlacementsAsync(TenantId tenant, EmployeeId employee, CancellationToken cancellationToken);
}

/// <summary>A run of retention as the pipeline reads it.</summary>
/// <param name="Status">Its <c>Status</c>, as stored.</param>
/// <param name="SummaryJson">Its <c>SummaryJson</c>, as stored.</param>
internal sealed record RetentionRunRead(string Status, string SummaryJson);

/// <summary>An ARCO request as the pipeline reads it.</summary>
/// <param name="Status">Its <c>Status</c>, as stored.</param>
/// <param name="SubjectEmployeeId">The worker it is about, or null.</param>
/// <param name="ResolutionSha256">The SHA-256 of its authorized resolution, or null while it has none.</param>
/// <param name="ResolutionJson">Its authorized resolution in canonical form, or null while it has none.</param>
internal sealed record ArcoRequestRead(string Status, EmployeeId? SubjectEmployeeId, byte[]? ResolutionSha256, string? ResolutionJson);

/// <summary>What a real execution of a measure recorded.</summary>
/// <param name="ItemCount">The items it touched.</param>
/// <param name="HeldCount">The items a legal hold kept.</param>
/// <param name="OutputSha256">The SHA-256 of its output.</param>
internal sealed record ArcoExecutionRead(int ItemCount, int HeldCount, byte[] OutputSha256);

/// <summary>
/// <see cref="IRetentionReads"/> over <see cref="ComplianceDbContext"/> and the placements of Organization (<see cref="IOrganizationQueries"/>), in the
/// scope of the tenant (its row-level security and the filter of EF): what every host but the retention host registers.
/// </summary>
internal sealed class ContextRetentionReads(ComplianceDbContext context, IOrganizationQueries organization) : IRetentionReads
{
    private const string Released = nameof(LegalHoldStatus.Released);

    public async Task<RetentionRunRead?> FindRunAsync(TenantId tenant, Guid run, CancellationToken cancellationToken) =>
        await context.RetentionRuns.AsNoTracking()
            .Where(row => row.Id == run)
            .Select(static row => new RetentionRunRead(row.Status, row.SummaryJson))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<ArcoRequestRead?> FindArcoRequestAsync(TenantId tenant, Guid request, CancellationToken cancellationToken)
    {
        var found = await context.ArcoRequests.AsNoTracking()
            .Where(row => row.Id == request)
            .Select(static row => new { row.Status, row.SubjectEmployeeId })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        var resolution = await context.ArcoResolutions.AsNoTracking()
            .Where(row => row.ArcoRequestId == request)
            .Select(static row => new { row.ResolutionSha256, row.CanonicalJson })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return new ArcoRequestRead(found.Status, found.SubjectEmployeeId, resolution?.ResolutionSha256, resolution?.CanonicalJson);
    }

    public async Task<ArcoExecutionRead?> FindExecutionAsync(TenantId tenant, Guid request, string measure, string category, CancellationToken cancellationToken) =>
        await context.ArcoCommandRuns.AsNoTracking()
            .Where(row => row.ArcoRequestId == request && row.Measure == measure && row.DataCategory == category && !row.IsDryRun)
            .Select(static row => new ArcoExecutionRead(row.ItemCount, row.HeldCount, row.OutputSha256))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<LegalHoldRow>> ActiveHoldsAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var rows = await (
                from hold in context.LegalHolds.AsNoTracking()
                where hold.Status != Released
                join category in context.LegalHoldCategories.AsNoTracking() on hold.Id equals category.LegalHoldId into categories
                from category in categories.DefaultIfEmpty()
                orderby hold.PlacedAtUtc, hold.Id
                select new LegalHoldCategoryRow(
                    hold.Id,
                    hold.ScopeType,
                    hold.ScopeId,
                    hold.PeriodFrom,
                    hold.PeriodTo,
                    hold.Status,
                    hold.PlacedByUserId,
                    hold.PlacedAtUtc,
                    category == null ? null : category.DataCategory))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return LegalHoldCategoryRow.Group(rows);
    }

    public async Task<EmployeePlacements?> FindPlacementsAsync(TenantId tenant, EmployeeId employee, CancellationToken cancellationToken) =>
        await organization.GetEmployeePlacementsAsync(employee, cancellationToken).ConfigureAwait(false);
}

/// <summary>One row of a hold joined with one of its categories (none: null), as both readers read it.</summary>
internal sealed record LegalHoldCategoryRow(
    Guid Id, string ScopeType, Guid ScopeId, DateOnly? PeriodFrom, DateOnly? PeriodTo, string Status, UserId PlacedBy, DateTime PlacedAtUtc, string? DataCategory)
{
    /// <summary>The rows grouped by hold, in the order of their first row, each hold with the categories it has.</summary>
    public static IReadOnlyList<LegalHoldRow> Group(IEnumerable<LegalHoldCategoryRow> rows) =>
    [
        .. rows.GroupBy(static row => row.Id).Select(static hold =>
        {
            var first = hold.First();
            return new LegalHoldRow(
                first.Id,
                first.ScopeType,
                first.ScopeId,
                first.PeriodFrom,
                first.PeriodTo,
                first.Status,
                first.PlacedBy,
                first.PlacedAtUtc,
                [.. hold.Select(static row => row.DataCategory).OfType<string>()]);
        }),
    ];
}
