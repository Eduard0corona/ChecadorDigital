using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Structure;

/// <summary>A new work site (RF-ADM-003), active, with the employers that operate at it from today (O-3).</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="Draft">Its data.</param>
internal sealed record CreateWorkSiteCommand(UserId Author, EmployeeScope Scope, WorkSiteDraft Draft) : ICommand<WorkSiteView>;

/// <summary>
/// Replaces the data of a work site (07 §1.1) if it has not changed since the read of <paramref name="IfMatch"/>. The employers of the draft are the ones
/// that operate at it from today: a new one starts today, one that is no longer listed stops today.
/// </summary>
/// <param name="Author">Who changes it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Draft">Its new data.</param>
internal sealed record UpdateWorkSiteCommand(UserId Author, EmployeeScope Scope, Guid WorkSiteId, string? IfMatch, WorkSiteDraft Draft) : ICommand<WorkSiteView>;

/// <summary>Deactivates a work site: it keeps its data and history, and nothing new hangs from it.</summary>
/// <param name="Author">Who deactivates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
internal sealed record DeactivateWorkSiteCommand(UserId Author, EmployeeScope Scope, Guid WorkSiteId, string? IfMatch) : ICommand<WorkSiteView>;

/// <summary>One work site.</summary>
/// <param name="WorkSiteId">The work site.</param>
internal sealed record GetWorkSiteQuery(Guid WorkSiteId) : IQuery<WorkSiteView>;

/// <summary>The work sites of the tenant by name, by pages of a cursor.</summary>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>; both when absent.</param>
/// <param name="EmployerId">Only those where this employer operates today.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListWorkSitesQuery(string? Status, Guid? EmployerId, int? Limit, string? Cursor) : IQuery<WorkSitePage>;

/// <summary>The shape of a work site; never the values in the messages.</summary>
internal static class WorkSiteRules
{
    /// <summary>The most employers that operate at one work site.</summary>
    public const int MaxEmployers = 50;

    /// <summary>The bounds of the territory of Mexico of 06 §10.1 (<c>CK_WorkSite_Coords</c>).</summary>
    private const decimal MinLatitude = 14m, MaxLatitude = 33m, MinLongitude = -119m, MaxLongitude = -86m;

    public static List<Error> Errors(WorkSiteDraft? draft)
    {
        if (draft is null)
        {
            return [EmployerRules.Invalid("body", "Falta el centro de trabajo.")];
        }

        List<Error> errors = [];
        if (draft.Code is null || !StructureCode().IsMatch(draft.Code))
        {
            errors.Add(EmployerRules.Invalid("code", "La clave lleva de 1 a 32 mayúsculas, dígitos, - o _, y empieza con letra o dígito."));
        }

        EmployerRules.Text(errors, "name", draft.Name, NameMaxLength, "El nombre", required: true);
        if (draft.Kind is null || !WorkSiteKinds.Contains(draft.Kind, StringComparer.Ordinal))
        {
            errors.Add(EmployerRules.Invalid("kind", "El tipo es Office, Plant, Store, Warehouse, Site u Other."));
        }

        errors.AddRange(PostalAddress.Errors("address", draft.Address).Select(static error => EmployerRules.Invalid(error.Field, error.Message)));
        if (draft.MunicipalityCode is not null
            && (!MunicipalityCode().IsMatch(draft.MunicipalityCode) || (draft.Address?.StateCode is { } state && !draft.MunicipalityCode.StartsWith(state, StringComparison.Ordinal))))
        {
            errors.Add(EmployerRules.Invalid("municipalityCode", "La clave del municipio lleva cinco dígitos del INEGI y empieza con la clave de la entidad del domicilio."));
        }

        if (draft.Latitude is null != draft.Longitude is null)
        {
            errors.Add(EmployerRules.Invalid("latitude", "La ubicación lleva latitud y longitud, o ninguna."));
        }
        else if (draft.Latitude is { } latitude && draft.Longitude is { } longitude)
        {
            if (latitude is < MinLatitude or > MaxLatitude || decimal.Round(latitude, 6) != latitude)
            {
                errors.Add(EmployerRules.Invalid("latitude", "La latitud queda dentro de México (14 a 33) con a lo más seis decimales."));
            }

            if (longitude is < MinLongitude or > MaxLongitude || decimal.Round(longitude, 6) != longitude)
            {
                errors.Add(EmployerRules.Invalid("longitude", "La longitud queda dentro de México (-119 a -86) con a lo más seis decimales."));
            }
        }

        if (draft.TimeZone is not null && !(IsZone(draft.TimeZone) && MexicoTimeZones.All.Contains(draft.TimeZone)))
        {
            errors.Add(EmployerRules.Invalid("timeZone", "La zona horaria es una zona IANA de México (por ejemplo, America/Mexico_City); sin ella se sugiere la del municipio o la de la entidad."));
        }

        var employers = draft.EmployerIds ?? [];
        if (employers.Count is 0 or > MaxEmployers)
        {
            errors.Add(EmployerRules.Invalid("employerIds", $"El centro lleva de 1 a {MaxEmployers} razones sociales que operan ahí."));
        }
        else if (employers.Distinct().Count() != employers.Count || employers.Contains(Guid.Empty))
        {
            errors.Add(EmployerRules.Invalid("employerIds", "Las razones sociales del centro no se repiten."));
        }

        return errors;
    }

    /// <summary>
    /// The zone of the work site: the one captured, or the one of <paramref name="municipalityCode"/> and its state (RF-ADM-003 CA1, "sugerida por
    /// ubicación").
    /// </summary>
    public static string Zone(WorkSiteDraft draft, string? municipalityCode) =>
        draft.TimeZone ?? MexicanTimeZones.Suggest(draft.Address!.StateCode, municipalityCode)!;

    /// <summary>
    /// The municipality of the work site: the one captured; without it, the one its coordinates fall in, by the local reverse geocoding (05 §7.2,
    /// BLK-F1-010 part 10c-2), when it is of the state of the address; otherwise none. The coordinates never leave the database.
    /// </summary>
    public static async Task<string?> MunicipalityAsync(IMunicipalityLocator locator, WorkSiteDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.MunicipalityCode is not null || draft.Latitude is not { } latitude || draft.Longitude is not { } longitude)
        {
            return draft.MunicipalityCode;
        }

        var located = await locator.LocateAsync(latitude, longitude, cancellationToken).ConfigureAwait(false);
        return located is not null && located.StateCode == draft.Address!.StateCode ? located.Code : null;
    }

    /// <summary>Writes the draft on the row, with its municipality (<see cref="MunicipalityAsync"/>).</summary>
    public static void Apply(WorkSite site, WorkSiteDraft draft, string? municipalityCode)
    {
        site.Code = draft.Code!;
        site.Name = draft.Name!;
        site.Kind = draft.Kind!;
        var address = draft.Address!.ToJson();
        if (address != site.AddressJson)
        {
            site.AddressJson = address;
        }

        site.MunicipalityCode = municipalityCode;
        site.Latitude = draft.Latitude;
        site.Longitude = draft.Longitude;
        site.TimeZone = Zone(draft, municipalityCode);
    }

    /// <summary>
    /// The employers of the draft that are not usable: one that does not exist or is not visible (another tenant included) is a 404 (07 §1.3), an inactive
    /// one that does not operate there yet a 409 (nothing new hangs from it). Null when all are usable.
    /// </summary>
    public static async Task<Error?> CheckEmployersAsync(OrganizationDbContext context, IReadOnlyList<Guid> employerIds, IReadOnlyCollection<Guid> current, CancellationToken cancellationToken)
    {
        var found = await context.Employers.AsNoTracking()
            .Where(employer => employerIds.Contains(employer.Id))
            .Select(static employer => new { employer.Id, employer.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var employerId in employerIds)
        {
            var employer = found.FirstOrDefault(row => row.Id == employerId);
            if (employer is null)
            {
                return EmployerRules.NotFound();
            }

            // An employer that already operates here and became inactive stays: the work site does not lose it because it was edited.
            if (employer.Status != Active && !current.Contains(employer.Id))
            {
                return Error.Conflict(ReferenceInactive, "Una de las razones sociales está inactiva: no empieza a operar en un centro.");
            }
        }

        return null;
    }

    public static Error CodeTaken() => Error.Conflict(DuplicateWorkSiteCode, "Ya existe un centro de trabajo con esa clave en tu organización.");

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El centro de trabajo no existe.");

    /// <summary>Today at the work site: the day an employer starts or stops operating there.</summary>
    public static LocalDate Today(IClock clock, string zone) => clock.GetCurrentInstant().InZone(JornadaTzdb.Provider[zone]).Date;

    /// <summary>The employers that operate at each work site today (the open links), by work site.</summary>
    public static async Task<Dictionary<Guid, List<Guid>>> EmployersOfAsync(OrganizationDbContext context, IReadOnlyCollection<Guid> workSiteIds, CancellationToken cancellationToken)
    {
        var links = await context.WorkSiteEmployers.AsNoTracking()
            .Where(link => workSiteIds.Contains(link.WorkSiteId) && link.ValidTo == null)
            .Select(static link => new { link.WorkSiteId, link.EmployerId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return links.GroupBy(static link => link.WorkSiteId)
            .ToDictionary(static group => group.Key, static group => group.Select(static link => link.EmployerId).Order().ToList());
    }
}

internal sealed class CreateWorkSiteValidator : IValidator<CreateWorkSiteCommand>
{
    public IReadOnlyList<Error> Validate(CreateWorkSiteCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WorkSiteRules.Errors(instance.Draft);
    }
}

internal sealed class UpdateWorkSiteValidator : IValidator<UpdateWorkSiteCommand>
{
    public IReadOnlyList<Error> Validate(UpdateWorkSiteCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WorkSiteRules.Errors(instance.Draft);
    }
}

internal sealed class ListWorkSitesValidator : IValidator<ListWorkSitesQuery>
{
    public IReadOnlyList<Error> Validate(ListWorkSitesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(instance.Status, instance.Limit, instance.Cursor, ListWorkSitesHandler.Filters(instance));
    }
}

/// <summary>
/// Writes the work site with its employers from today. The caller must reach every employer (or the whole tenant): a human resources scoped to one
/// employer opens work sites of that employer only.
/// </summary>
internal sealed class CreateWorkSiteHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider, IClock clock, IMunicipalityLocator locator)
    : ICommandHandler<CreateWorkSiteCommand, WorkSiteView>
{
    public async Task<Result<WorkSiteView>> Handle(CreateWorkSiteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var now = timeProvider.GetUtcNow();
        var id = Guid.CreateVersion7(now);
        var employerIds = draft.EmployerIds!;
        if (!employerIds.All(employer => StructureWrites.MayLink(command.Scope, id, employer)))
        {
            return StructureWrites.OutOfScope();
        }

        if (await WorkSiteRules.CheckEmployersAsync(context, employerIds, [], cancellationToken).ConfigureAwait(false) is { } unusable)
        {
            return unusable;
        }

        if (await context.WorkSites.AnyAsync(site => site.Code == draft.Code, cancellationToken).ConfigureAwait(false))
        {
            return WorkSiteRules.CodeTaken();
        }

        var site = new WorkSite
        {
            Id = id,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        WorkSiteRules.Apply(site, draft, await WorkSiteRules.MunicipalityAsync(locator, draft, cancellationToken).ConfigureAwait(false));
        var today = WorkSiteRules.Today(clock, site.TimeZone).ToDateOnly();
        context.WorkSites.Add(site);
        context.WorkSiteEmployers.AddRange(employerIds.Select(employer => new WorkSiteEmployer { WorkSiteId = id, EmployerId = employer, ValidFrom = today }));
        var changes = OrganizationAudit.WorkSite.Changes(context.Entry(site));
        if (OrganizationAudit.EmployerIds([], employerIds) is { } employers)
        {
            changes.Add(employers);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return WorkSiteRules.CodeTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.WorkSiteCreated, OrganizationAudit.Entities.WorkSite, site.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.WorkSite(site, [.. employerIds.Order()]);
    }
}

/// <summary>
/// Replaces the data of the work site on the version the client read (412 otherwise). The caller must reach the work site as it is, and every employer
/// that starts or stops operating at it. An employer that stops today and started today never operated there: its link goes away.
/// </summary>
internal sealed class UpdateWorkSiteHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider, IClock clock, IMunicipalityLocator locator)
    : ICommandHandler<UpdateWorkSiteCommand, WorkSiteView>
{
    public async Task<Result<WorkSiteView>> Handle(UpdateWorkSiteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var site = await context.WorkSites.SingleOrDefaultAsync(row => row.Id == command.WorkSiteId, cancellationToken).ConfigureAwait(false);
        if (site is null)
        {
            return WorkSiteRules.NotFound();
        }

        var links = await context.WorkSiteEmployers.Where(link => link.WorkSiteId == site.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var current = links.Where(static link => link.ValidTo is null).Select(static link => link.EmployerId).ToHashSet();
        var wanted = command.Draft.EmployerIds!.ToHashSet();
        if (!StructureWrites.Reaches(command.Scope, site.Id, current)
            || !wanted.Except(current).Concat(current.Except(wanted)).All(employer => StructureWrites.MayLink(command.Scope, site.Id, employer)))
        {
            return StructureWrites.OutOfScope();
        }

        if (StructureWrites.Expect(site, command.IfMatch) is { } stale)
        {
            return stale;
        }

        // Nothing new hangs from an inactive work site: it keeps the employers it had, and takes no other (as a registration of the IMSS).
        if (site.Status == Inactive && wanted.Except(current).Any())
        {
            return Error.Conflict(ReferenceInactive, "El centro de trabajo está inactivo: ninguna razón social empieza a operar en él.");
        }

        var draft = command.Draft;
        if (await WorkSiteRules.CheckEmployersAsync(context, draft.EmployerIds!, current, cancellationToken).ConfigureAwait(false) is { } unusable)
        {
            return unusable;
        }

        if (draft.Code != site.Code && await context.WorkSites.AnyAsync(row => row.Code == draft.Code && row.Id != site.Id, cancellationToken).ConfigureAwait(false))
        {
            return WorkSiteRules.CodeTaken();
        }

        WorkSiteRules.Apply(site, draft, await WorkSiteRules.MunicipalityAsync(locator, draft, cancellationToken).ConfigureAwait(false));
        var today = WorkSiteRules.Today(clock, site.TimeZone).ToDateOnly();
        foreach (var link in links.Where(link => link.ValidTo is null && !wanted.Contains(link.EmployerId)))
        {
            if (link.ValidFrom >= today)
            {
                context.WorkSiteEmployers.Remove(link);
            }
            else
            {
                link.ValidTo = today;
            }
        }

        foreach (var employer in wanted.Except(current))
        {
            // SUPUESTO: the pair is the key (06 ENT-WorkSiteEmployer), so an employer that comes back reopens its row and the gap is not kept.
            if (links.FirstOrDefault(link => link.EmployerId == employer) is { } closed)
            {
                closed.ValidTo = null;
            }
            else
            {
                context.WorkSiteEmployers.Add(new WorkSiteEmployer { WorkSiteId = site.Id, EmployerId = employer, ValidFrom = today });
            }
        }

        StructureWrites.Stamp(context, site, command.Author, timeProvider);
        var changes = OrganizationAudit.WorkSite.Changes(context.Entry(site));
        if (OrganizationAudit.EmployerIds(current, wanted) is { } employers)
        {
            changes.Add(employers);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return WorkSiteRules.CodeTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.WorkSiteUpdated, OrganizationAudit.Entities.WorkSite, site.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.WorkSite(site, [.. wanted.Order()]);
    }
}

/// <summary>Marks the work site inactive on the version the client read; an inactive one stays as it is (the same answer, nothing written, whatever version).</summary>
internal sealed class DeactivateWorkSiteHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<DeactivateWorkSiteCommand, WorkSiteView>
{
    public async Task<Result<WorkSiteView>> Handle(DeactivateWorkSiteCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var site = await context.WorkSites.SingleOrDefaultAsync(row => row.Id == command.WorkSiteId, cancellationToken).ConfigureAwait(false);
        if (site is null)
        {
            return WorkSiteRules.NotFound();
        }

        var employers = (await WorkSiteRules.EmployersOfAsync(context, [site.Id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(site.Id) ?? [];
        if (!StructureWrites.Reaches(command.Scope, site.Id, employers))
        {
            return StructureWrites.OutOfScope();
        }

        // RFC 9110 §13.1.1: a request already applied may succeed without its precondition (a retry, or two people deactivating at once).
        if (site.Status == Inactive)
        {
            return StructureViews.WorkSite(site, employers);
        }

        if (StructureWrites.Expect(site, command.IfMatch) is { } stale)
        {
            return stale;
        }

        site.Status = Inactive;
        StructureWrites.Stamp(context, site, command.Author, timeProvider);
        var changes = OrganizationAudit.WorkSite.Changes(context.Entry(site));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.WorkSiteDeactivated, OrganizationAudit.Entities.WorkSite, site.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.WorkSite(site, employers);
    }
}

internal sealed class GetWorkSiteHandler(OrganizationDbContext context) : IQueryHandler<GetWorkSiteQuery, WorkSiteView>
{
    public async Task<Result<WorkSiteView>> Handle(GetWorkSiteQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var site = await context.WorkSites.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.WorkSiteId, cancellationToken).ConfigureAwait(false);
        if (site is null)
        {
            return WorkSiteRules.NotFound();
        }

        var employers = await WorkSiteRules.EmployersOfAsync(context, [site.Id], cancellationToken).ConfigureAwait(false);
        return StructureViews.WorkSite(site, employers.GetValueOrDefault(site.Id) ?? []);
    }
}

internal sealed class ListWorkSitesHandler(OrganizationDbContext context) : IQueryHandler<ListWorkSitesQuery, WorkSitePage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListWorkSitesQuery query) =>
        StructureQueries.Filters(("status", query.Status), ("employerId", query.EmployerId?.ToString("D", CultureInfo.InvariantCulture)));

    public async Task<Result<WorkSitePage>> Handle(ListWorkSitesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var sites = context.WorkSites.AsNoTracking();
        if (query.Status is { } status)
        {
            sites = sites.Where(site => site.Status == status);
        }

        if (query.EmployerId is { } employerId)
        {
            if (!await context.Employers.AnyAsync(employer => employer.Id == employerId, cancellationToken).ConfigureAwait(false))
            {
                return EmployerRules.NotFound();
            }

            sites = sites.Where(site => context.WorkSiteEmployers.Any(link => link.WorkSiteId == site.Id && link.EmployerId == employerId && link.ValidTo == null));
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            sites = sites.Where(site => site.Name.CompareTo(after.Name) > 0 || (site.Name == after.Name && site.Id > after.Id));
        }

        var page = await sites
            .OrderBy(static site => site.Name)
            .ThenBy(static site => site.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var employers = await WorkSiteRules.EmployersOfAsync(context, [.. items.Select(static site => site.Id)], cancellationToken).ConfigureAwait(false);
        var next = page.Count > limit ? new NameCursor(items[^1].Name, items[^1].Id).Encode(filters) : null;
        return new WorkSitePage([.. items.Select(site => StructureViews.WorkSite(site, employers.GetValueOrDefault(site.Id) ?? []))], next);
    }
}
