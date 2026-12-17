using System.Globalization;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Compliance.Domain.Retention;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>The legal holds the caller reaches, the newest first, by pages of a cursor (07: <c>GET /legal-holds</c>).</summary>
/// <param name="Scope">The reach of <c>Retention.View</c> of the caller (<c>IScopeResolver</c>).</param>
/// <param name="Status"><c>Active</c> or <c>Released</c>; both when absent.</param>
/// <param name="ScopeType"><c>Employee</c>, <c>WorkSite</c>, <c>Employer</c> or <c>Tenant</c>; all when absent.</param>
/// <param name="ScopeId">Only the holds of this subject; it needs <paramref name="ScopeType"/>.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListLegalHoldsQuery(EmployeeScope Scope, string? Status, string? ScopeType, Guid? ScopeId, int? Limit, string? Cursor)
    : IQuery<LegalHoldPage>;

internal sealed class ListLegalHoldsValidator : IValidator<ListLegalHoldsQuery>
{
    public IReadOnlyList<Error> Validate(ListLegalHoldsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Status is not null && LegalHoldRules.Status(instance.Status) is null)
        {
            errors.Add(LegalHoldRules.Invalid("status", "El estado es Active o Released."));
        }

        if (instance.ScopeType is not null && LegalHoldRules.ScopeType(instance.ScopeType) is null)
        {
            errors.Add(LegalHoldRules.Invalid("scopeType", "El alcance es Employee, WorkSite, Employer o Tenant."));
        }

        if (instance.ScopeId is not null && instance.ScopeType is null)
        {
            errors.Add(LegalHoldRules.Invalid("scopeType", "Con scopeId, indica también el alcance (Employee, WorkSite, Employer o Tenant)."));
        }

        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(LegalHoldRules.Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && ListLegalHoldsHandler.After(instance) is null)
        {
            errors.Add(LegalHoldRules.Invalid("cursor", "El cursor no es válido."));
        }

        return errors;
    }
}

/// <summary>
/// The holds of the tenant, from the last placed (the clustered index of <c>compl.LegalHold</c>, by tenant and placement), each with its categories. With
/// a subject, it must be of the tenant and in reach (404 otherwise, the same answer for both, 07 §1.3); a subject without holds is an empty page.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 33d): whoever reaches the whole tenant sees every hold. A narrower reach (HR or an auditor assigned to a unit) sees the holds of
/// what it reaches: the workers it reaches today, and the work sites and employers it is assigned to; never the holds of the whole tenant, nor those of a
/// unit it is not assigned to, though they may cover people it reaches (a hold names a case and a reason that are not of its unit). A grant with a
/// condition reaches nothing, so it sees none.
/// </remarks>
internal sealed class ListLegalHoldsHandler(ComplianceDbContext context, IOrganizationQueries organization, IEmployeeScopeFilter scopeFilter, ITenantContext tenantContext)
    : IQueryHandler<ListLegalHoldsQuery, LegalHoldPage>
{
    private static readonly string EmployeeType = nameof(LegalHoldScopeType.Employee);

    private static readonly string WorkSiteType = nameof(LegalHoldScopeType.WorkSite);

    private static readonly string EmployerType = nameof(LegalHoldScopeType.Employer);

    /// <summary>The filters of the list, as its cursor keeps them: a cursor of another list is refused (07 §1.5).</summary>
    public static string Filters(ListLegalHoldsQuery query) =>
        string.Join(
            '&',
            "list=legal-holds",
            "status=" + query.Status,
            "scopeType=" + query.ScopeType,
            "scopeId=" + query.ScopeId?.ToString("D", CultureInfo.InvariantCulture));

    /// <summary>The placement (ticks of UTC) and the id of the last hold of the previous page; null when the cursor does not decode or is of another list.</summary>
    public static (DateTime PlacedAtUtc, Guid Id)? After(ListLegalHoldsQuery query) =>
        NameCursor.Decode(query.Cursor, Filters(query)) is { } cursor
        && cursor.Id != Guid.Empty
        && long.TryParse(cursor.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
        && ticks <= DateTime.MaxValue.Ticks
            ? (new DateTime(ticks, DateTimeKind.Utc), cursor.Id)
            : null;

    public async Task<Result<LegalHoldPage>> Handle(ListLegalHoldsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The legal holds are of one tenant: a query runs with its tenant in scope.");
        var holds = await VisibleAsync(query.Scope, cancellationToken).ConfigureAwait(false);
        if (query.Status is { } status)
        {
            holds = holds.Where(hold => hold.Status == status);
        }

        if (query.ScopeType is { } scopeType)
        {
            holds = holds.Where(hold => hold.ScopeType == scopeType);
        }

        if (query.ScopeId is { } scopeId)
        {
            var type = LegalHoldRules.ScopeType(query.ScopeType)!.Value;
            if (!await LegalHoldSubjects.ExistsAsync(organization, tenant, type, scopeId, cancellationToken).ConfigureAwait(false)
                || !await ReachesAsync(query.Scope, type, scopeId, cancellationToken).ConfigureAwait(false))
            {
                return LegalHoldRules.SubjectNotFound();
            }

            holds = holds.Where(hold => hold.ScopeId == scopeId);
        }

        if (After(query) is var (placedAt, id))
        {
            holds = holds.Where(hold => hold.PlacedAtUtc < placedAt || (hold.PlacedAtUtc == placedAt && hold.Id < id));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await holds
            .OrderByDescending(static hold => hold.PlacedAtUtc)
            .ThenByDescending(static hold => hold.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var ids = items.Select(static hold => hold.Id).ToList();
        var categories = (await context.LegalHoldCategories.AsNoTracking()
                .Where(category => EF.Parameter(ids).Contains(category.LegalHoldId))
                .Select(static category => new { category.LegalHoldId, category.DataCategory })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(static category => category.LegalHoldId, static category => category.DataCategory);
        var next = page.Count > limit
            ? new NameCursor(items[^1].PlacedAtUtc.Ticks.ToString(CultureInfo.InvariantCulture), items[^1].Id).Encode(Filters(query))
            : null;
        return new LegalHoldPage([.. items.Select(hold => LegalHoldRules.View(hold, categories[hold.Id]))], next);
    }

    /// <summary>The holds the scope reaches (see the remarks of the class).</summary>
    private async Task<IQueryable<LegalHoldRecord>> VisibleAsync(EmployeeScope scope, CancellationToken cancellationToken)
    {
        var holds = context.LegalHolds.AsNoTracking();
        var reached = await scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false);
        if (reached is null)
        {
            return holds;
        }

        var employees = reached.Select(static employee => employee.Value).ToList();
        var workSites = Units(scope, AssignmentScope.WorkSite);
        var employers = Units(scope, AssignmentScope.Employer);
        return holds.Where(hold =>
            (hold.ScopeType == EmployeeType && EF.Parameter(employees).Contains(hold.ScopeId))
            || (hold.ScopeType == WorkSiteType && EF.Parameter(workSites).Contains(hold.ScopeId))
            || (hold.ScopeType == EmployerType && EF.Parameter(employers).Contains(hold.ScopeId)));
    }

    private async Task<bool> ReachesAsync(EmployeeScope scope, LegalHoldScopeType type, Guid subject, CancellationToken cancellationToken) =>
        scope.IsWholeTenant || type switch
        {
            LegalHoldScopeType.Employee => await scope.IncludesAsync(EmployeeId.From(subject), scopeFilter, cancellationToken).ConfigureAwait(false),
            LegalHoldScopeType.WorkSite => Units(scope, AssignmentScope.WorkSite).Contains(subject),
            LegalHoldScopeType.Employer => Units(scope, AssignmentScope.Employer).Contains(subject),
            _ => false,
        };

    private static List<Guid> Units(EmployeeScope scope, AssignmentScope type) =>
        [.. scope.Units.Where(unit => unit.Type == type).Select(static unit => unit.Id)];
}
