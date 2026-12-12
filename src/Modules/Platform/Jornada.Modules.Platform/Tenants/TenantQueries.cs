using Jornada.Application;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Platform.Tenants.TenantVocabulary;

namespace Jornada.Modules.Platform.Tenants;

/// <summary>The tenants, by commercial name and then by id (07 §1.5).</summary>
/// <param name="Limit">The size of the page, 1 to 200 (50 when absent).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListTenantsQuery(int? Limit, string? Cursor) : IQuery<TenantPage>;

/// <summary>A tenant.</summary>
/// <param name="TenantId">The tenant.</param>
internal sealed record GetTenantQuery(Guid TenantId) : IQuery<TenantView>;

internal sealed class ListTenantsValidator : IValidator<ListTenantsQuery>
{
    public IReadOnlyList<Error> Validate(ListTenantsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        List<Error> errors = [];
        if (instance.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Error.InvalidField("limit", ErrorCodes.ValidationFailed, "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (instance.Cursor is not null && NameCursor.Decode(instance.Cursor, ListTenantsHandler.Filters) is null)
        {
            errors.Add(Error.InvalidField("cursor", ErrorCodes.ValidationFailed, "El cursor no es válido."));
        }

        return errors;
    }
}

internal sealed class ListTenantsHandler(PlatformDbContext context) : IQueryHandler<ListTenantsQuery, TenantPage>
{
    /// <summary>The list has no filters yet (the console of BLK-F3-007 brings the state and the plan).</summary>
    public const string Filters = "";

    public async Task<Result<TenantPage>> Handle(ListTenantsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var tenants = context.Tenants.AsNoTracking();
        if (NameCursor.Decode(query.Cursor, Filters) is { } after)
        {
            // The comparison and the order run in SQL with the same collation, so a page starts right after the last row of the previous one.
            tenants = tenants.Where(tenant => tenant.DisplayName.CompareTo(after.Name) > 0 || (tenant.DisplayName == after.Name && tenant.Id > after.Id));
        }

        var page = await tenants.OrderBy(static tenant => tenant.DisplayName).ThenBy(static tenant => tenant.Id).Take(limit + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = page.Take(limit).Select(View).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].DisplayName, items[^1].Id).Encode(Filters) : null;
        return new TenantPage(items, next);
    }
}

internal sealed class GetTenantHandler(PlatformDbContext context) : IQueryHandler<GetTenantQuery, TenantView>
{
    public async Task<Result<TenantView>> Handle(GetTenantQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var tenant = await context.Tenants.AsNoTracking().SingleOrDefaultAsync(tenant => tenant.Id == query.TenantId, cancellationToken).ConfigureAwait(false);
        return tenant is null ? Error.NotFound(ErrorCodes.NotFound, "El tenant no existe.") : View(tenant);
    }
}
