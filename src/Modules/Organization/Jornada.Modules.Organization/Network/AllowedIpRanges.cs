using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Domain.Network;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Network;

/// <summary>A new allowed range of a web punch, active (RF-VER-009, 05 §7.6).</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Draft">The range.</param>
internal sealed record CreateAllowedIpRangeCommand(UserId Author, AllowedIpRangeDraft Draft) : ICommand<AllowedIpRangeView>;

/// <summary>
/// Deactivates a range on the version the client read (07: <c>POST /allowed-ip-ranges/{id}/deactivate</c>, <c>If-Match</c>). It keeps its text, so the
/// punches that matched it still say which network it was; from then on no punch matches it.
/// </summary>
/// <param name="Author">Who deactivates it.</param>
/// <param name="RangeId">The range.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
internal sealed record DeactivateAllowedIpRangeCommand(UserId Author, Guid RangeId, string? IfMatch) : ICommand<AllowedIpRangeView>;

/// <summary>The allowed ranges of the organization by label, by pages of a cursor.</summary>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>; both when absent.</param>
/// <param name="ScopeType"><c>Tenant</c> or <c>WorkSite</c>; both when absent.</param>
/// <param name="ScopeId">Only the ranges of this work site.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListAllowedIpRangesQuery(string? Status, string? ScopeType, Guid? ScopeId, int? Limit, string? Cursor) : IQuery<AllowedIpRangePage>;

/// <summary>The shape of an allowed range and its answers. Never the network of another row in a message.</summary>
internal static class AllowedIpRangeRules
{
    public const int LabelMaxLength = 100;

    /// <summary>
    /// The same network is already active at the same level, with a period that crosses this one (409). <c>SUPUESTO</c> (BLK-F1-007 part 7b): 07 has no
    /// code for it; like <c>DuplicateWorkSiteCode</c>, it keeps a list that says each network once. Overlapping networks that are not the same are
    /// allowed: a punch matches any of them.
    /// </summary>
    public const string DuplicateAllowedIpRange = "DuplicateAllowedIpRange";

    public static List<Error> Errors(AllowedIpRangeDraft? draft)
    {
        if (draft is null)
        {
            return [EmployerRules.Invalid("body", "Falta el rango.")];
        }

        List<Error> errors = [];
        if (IpRange.Parse(draft.Cidr, out var problem) is null)
        {
            errors.Add(EmployerRules.Invalid("cidr", problem!));
        }

        EmployerRules.Text(errors, "label", draft.Label, LabelMaxLength, "La descripción", required: true);
        switch (Scope(draft.ScopeType))
        {
            case IpRangeScope.Tenant when draft.ScopeId is not null:
                errors.Add(EmployerRules.Invalid("scopeId", "Un rango de toda la organización no lleva centro de trabajo."));
                break;
            case IpRangeScope.WorkSite when draft.ScopeId is null || draft.ScopeId == Guid.Empty:
                errors.Add(EmployerRules.Invalid("scopeId", "Falta el centro de trabajo del rango."));
                break;
            case null:
                errors.Add(EmployerRules.Invalid("scopeType", "El nivel es Tenant (toda la organización) o WorkSite (un centro de trabajo)."));
                break;
        }

        var from = EmployeeRules.Date(draft.ValidFrom);
        if (from is null)
        {
            errors.Add(EmployerRules.Invalid("validFrom", "El primer día del rango es una fecha yyyy-MM-dd."));
        }

        if (draft.ValidTo is not null)
        {
            var to = EmployeeRules.Date(draft.ValidTo);
            if (to is null)
            {
                errors.Add(EmployerRules.Invalid("validTo", "El día en que el rango deja de contar es una fecha yyyy-MM-dd."));
            }
            else if (from is not null && to <= from)
            {
                errors.Add(EmployerRules.Invalid("validTo", "El día en que el rango deja de contar va después de su primer día."));
            }
        }

        return errors;
    }

    /// <summary>The level written exactly: <c>Tenant</c> or <c>WorkSite</c>.</summary>
    public static IpRangeScope? Scope(string? text) => text switch
    {
        nameof(IpRangeScope.Tenant) => IpRangeScope.Tenant,
        nameof(IpRangeScope.WorkSite) => IpRangeScope.WorkSite,
        _ => null,
    };

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El rango no existe.");

    public static Error Duplicate() =>
        Error.Conflict(DuplicateAllowedIpRange, "Ese rango ya está activo en el mismo nivel durante esas fechas. Desactívalo antes de volver a agregarlo.");

    public static AllowedIpRangeView View(AllowedIpRange range) => new(
        range.Id,
        range.ScopeType,
        range.ScopeId,
        range.Cidr,
        range.Family,
        range.Label,
        EmployeeRules.Text(range.ValidFrom),
        range.ValidTo is { } to ? EmployeeRules.Text(to) : null,
        range.Status,
        EntityTags.Format(range.RowVersion));
}

internal sealed class CreateAllowedIpRangeValidator : IValidator<CreateAllowedIpRangeCommand>
{
    public IReadOnlyList<Error> Validate(CreateAllowedIpRangeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return AllowedIpRangeRules.Errors(instance.Draft);
    }
}

internal sealed class ListAllowedIpRangesValidator : IValidator<ListAllowedIpRangesQuery>
{
    public IReadOnlyList<Error> Validate(ListAllowedIpRangesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var errors = StructureQueries.PageErrors(instance.Status, instance.Limit, instance.Cursor, ListAllowedIpRangesHandler.Filters(instance));
        var scope = instance.ScopeType is null ? (IpRangeScope?)null : AllowedIpRangeRules.Scope(instance.ScopeType);
        if (instance.ScopeType is not null && scope is null)
        {
            errors.Add(EmployerRules.Invalid("scopeType", "El nivel es Tenant o WorkSite."));
        }

        if (instance.ScopeId is not null && scope == IpRangeScope.Tenant)
        {
            errors.Add(EmployerRules.Invalid("scopeId", "Los rangos de toda la organización no tienen centro de trabajo."));
        }

        return errors;
    }
}

/// <summary>
/// Writes the range, active. A work site must exist in the organization (404) and be active (409 <c>ReferenceInactive</c>); the same network already
/// active at the same level in a period that crosses this one is a 409. That check takes no lock: two equal ranges written at the same instant only
/// repeat a network, and a punch matches either.
/// </summary>
internal sealed class CreateAllowedIpRangeHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreateAllowedIpRangeCommand, AllowedIpRangeView>
{
    public async Task<Result<AllowedIpRangeView>> Handle(CreateAllowedIpRangeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var network = IpRange.Parse(draft.Cidr, out _)!;
        var scope = AllowedIpRangeRules.Scope(draft.ScopeType)!.Value;
        if (scope == IpRangeScope.WorkSite)
        {
            var site = await context.WorkSites.AsNoTracking().SingleOrDefaultAsync(row => row.Id == draft.ScopeId, cancellationToken).ConfigureAwait(false);
            if (site is null)
            {
                // 07 §1.3: a reference that does not exist or is not visible (another tenant included) is a 404.
                return WorkSiteRules.NotFound();
            }

            if (site.Status != Active)
            {
                return Error.Conflict(ReferenceInactive, "El centro de trabajo está inactivo: no se le agregan rangos.");
            }
        }

        var from = EmployeeRules.Date(draft.ValidFrom)!.Value.ToDateOnly();
        var to = draft.ValidTo is null ? (DateOnly?)null : EmployeeRules.Date(draft.ValidTo)!.Value.ToDateOnly();
        var scopeType = scope.ToString();
        var cidr = network.Cidr;
        var taken = await context.AllowedIpRanges.AnyAsync(
            row => row.ScopeType == scopeType
                && row.ScopeId == draft.ScopeId
                && row.Cidr == cidr
                && row.Status == Active
                && (to == null || row.ValidFrom < to)
                && (row.ValidTo == null || from < row.ValidTo),
            cancellationToken).ConfigureAwait(false);
        if (taken)
        {
            return AllowedIpRangeRules.Duplicate();
        }

        var now = timeProvider.GetUtcNow();
        var range = new AllowedIpRange
        {
            Id = Guid.CreateVersion7(now),
            ScopeType = scopeType,
            ScopeId = scope == IpRangeScope.WorkSite ? draft.ScopeId : null,
            Cidr = cidr,
            Family = network.Family,
            RangeStart = network.Start,
            RangeEnd = network.End,
            Label = draft.Label!,
            ValidFrom = from,
            ValidTo = to,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.AllowedIpRanges.Add(range);
        var changes = OrganizationAudit.AllowedIpRange.Changes(context.Entry(range));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(OrganizationAudit.Actions.AllowedIpRangeCreated, OrganizationAudit.Entities.AllowedIpRange, range.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return AllowedIpRangeRules.View(range);
    }
}

/// <summary>Marks the range inactive on the version the client read; an inactive one stays as it is (the same answer, nothing written, whatever version).</summary>
internal sealed class DeactivateAllowedIpRangeHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<DeactivateAllowedIpRangeCommand, AllowedIpRangeView>
{
    public async Task<Result<AllowedIpRangeView>> Handle(DeactivateAllowedIpRangeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var range = await context.AllowedIpRanges.SingleOrDefaultAsync(row => row.Id == command.RangeId, cancellationToken).ConfigureAwait(false);
        if (range is null)
        {
            return AllowedIpRangeRules.NotFound();
        }

        // RFC 9110 §13.1.1: a request already applied may succeed without its precondition (a retry, or two people deactivating at once).
        if (range.Status == Inactive)
        {
            return AllowedIpRangeRules.View(range);
        }

        if (StructureWrites.Expect(range, command.IfMatch) is { } stale)
        {
            return stale;
        }

        range.Status = Inactive;
        StructureWrites.Stamp(context, range, command.Author, timeProvider);
        var changes = OrganizationAudit.AllowedIpRange.Changes(context.Entry(range));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }

        await audit.RecordAsync(
            OrganizationAudit.Actions.AllowedIpRangeDeactivated, OrganizationAudit.Entities.AllowedIpRange, range.Id, changes, cancellationToken).ConfigureAwait(false);
        return AllowedIpRangeRules.View(range);
    }
}

internal sealed class ListAllowedIpRangesHandler(OrganizationDbContext context) : IQueryHandler<ListAllowedIpRangesQuery, AllowedIpRangePage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListAllowedIpRangesQuery query) => StructureQueries.Filters(
        ("status", query.Status), ("scopeType", query.ScopeType), ("scopeId", query.ScopeId?.ToString("D", CultureInfo.InvariantCulture)));

    public async Task<Result<AllowedIpRangePage>> Handle(ListAllowedIpRangesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var ranges = context.AllowedIpRanges.AsNoTracking();
        if (query.Status is { } status)
        {
            ranges = ranges.Where(range => range.Status == status);
        }

        if (query.ScopeType is { } scopeType)
        {
            ranges = ranges.Where(range => range.ScopeType == scopeType);
        }

        if (query.ScopeId is { } scopeId)
        {
            // Only a work site has ranges of its own: one that does not exist or is of another tenant is a 404 (07 §1.3, §2.2), never an empty page.
            if (!await context.WorkSites.AsNoTracking().AnyAsync(row => row.Id == scopeId, cancellationToken).ConfigureAwait(false))
            {
                return WorkSiteRules.NotFound();
            }

            ranges = ranges.Where(range => range.ScopeId == scopeId);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            ranges = ranges.Where(range => range.Label.CompareTo(after.Name) > 0 || (range.Label == after.Name && range.Id > after.Id));
        }

        var page = await ranges
            .OrderBy(static range => range.Label)
            .ThenBy(static range => range.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].Label, items[^1].Id).Encode(filters) : null;
        return new AllowedIpRangePage([.. items.Select(AllowedIpRangeRules.View)], next);
    }
}
