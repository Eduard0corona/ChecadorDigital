using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Geofences;
using Jornada.Modules.Organization.Domain.Policies;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Policies;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Geofences;

/// <summary>A new geofence of a work site, active, with its first version (RF-ADM-004).</summary>
/// <param name="Author">Who draws it.</param>
/// <param name="Scope">The organizational scope of the author for <c>Geofence.Manage</c>: it must reach the work site.</param>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="Draft">The geofence.</param>
internal sealed record CreateGeofenceCommand(UserId Author, EmployeeScope Scope, Guid WorkSiteId, GeofenceDraft Draft) : ICommand<GeofenceView>;

/// <summary>
/// A new version of a geofence on the version the client read (07: <c>PUT /geofences/{id}</c>, <c>If-Match</c>; RF-ADM-004 CA2). The version in force
/// ends now and the new one starts now; the old one stays, so the punches evaluated with it keep naming it. A new name alone changes the geofence and adds
/// no version.
/// </summary>
/// <param name="Author">Who changes it.</param>
/// <param name="Scope">The organizational scope of the author for <c>Geofence.Manage</c>.</param>
/// <param name="GeofenceId">The geofence.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Draft">The geofence as it should be.</param>
internal sealed record UpdateGeofenceCommand(UserId Author, EmployeeScope Scope, Guid GeofenceId, string? IfMatch, GeofenceDraft Draft) : ICommand<GeofenceView>;

/// <summary>Deactivates a geofence on the version the client read: its version in force ends now, and no punch is evaluated with it from then on.</summary>
/// <param name="Author">Who deactivates it.</param>
/// <param name="Scope">The organizational scope of the author for <c>Geofence.Manage</c>.</param>
/// <param name="GeofenceId">The geofence.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
internal sealed record DeactivateGeofenceCommand(UserId Author, EmployeeScope Scope, Guid GeofenceId, string? IfMatch) : ICommand<GeofenceView>;

/// <summary>The geofences of a work site by name, with their version in force, by pages of a cursor.</summary>
/// <param name="WorkSiteId">The work site.</param>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>; both when absent.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListGeofencesQuery(Guid WorkSiteId, string? Status, int? Limit, string? Cursor) : IQuery<GeofencePage>;

/// <summary>The versions of a geofence, the newest first (RF-ADM-004 CA2), by pages of a cursor.</summary>
/// <param name="GeofenceId">The geofence.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListGeofenceVersionsQuery(Guid GeofenceId, int? Limit, string? Cursor) : IQuery<GeofenceVersionPage>;

/// <summary>
/// "Simular marcaje en este punto" (07 <c>POST /geofences/evaluate</c>, RF-ADM-004): what a punch at a point of a work site would get from its geofences
/// (RN-142). It reads only.
/// </summary>
/// <param name="Simulation">The point.</param>
internal sealed record EvaluateGeofencesQuery(GeofenceSimulation Simulation) : IQuery<GeofenceSimulationView>;

internal sealed class CreateGeofenceValidator : IValidator<CreateGeofenceCommand>
{
    public IReadOnlyList<Error> Validate(CreateGeofenceCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return GeofenceRules.Errors(instance.Draft);
    }
}

internal sealed class UpdateGeofenceValidator : IValidator<UpdateGeofenceCommand>
{
    public IReadOnlyList<Error> Validate(UpdateGeofenceCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return GeofenceRules.Errors(instance.Draft);
    }
}

internal sealed class ListGeofencesValidator : IValidator<ListGeofencesQuery>
{
    public IReadOnlyList<Error> Validate(ListGeofencesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(instance.Status, instance.Limit, instance.Cursor, ListGeofencesHandler.Filters(instance));
    }
}

internal sealed class ListGeofenceVersionsValidator : IValidator<ListGeofenceVersionsQuery>
{
    public IReadOnlyList<Error> Validate(ListGeofenceVersionsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var filters = ListGeofenceVersionsHandler.Filters(instance);
        var errors = StructureQueries.PageErrors(null, instance.Limit, instance.Cursor, filters);
        if (errors.Count == 0 && instance.Cursor is not null && ListGeofenceVersionsHandler.After(instance.Cursor, filters) is null)
        {
            errors.Add(EmployerRules.Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }
}

internal sealed class EvaluateGeofencesValidator : IValidator<EvaluateGeofencesQuery>
{
    public IReadOnlyList<Error> Validate(EvaluateGeofencesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return GeofenceRules.SimulationErrors(instance.Simulation);
    }
}

/// <summary>
/// Writes the geofence and its first version, starting now. The work site must exist (404), be within the scope of the author (403) and be active (409
/// <c>ReferenceInactive</c>); the name must be free among its active geofences (409 <c>DuplicateGeofenceName</c>, also when another request takes it at
/// the same instant: the unique index decides).
/// </summary>
internal sealed class CreateGeofenceHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreateGeofenceCommand, GeofenceView>
{
    public async Task<Result<GeofenceView>> Handle(CreateGeofenceCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var site = await context.WorkSites.AsNoTracking().SingleOrDefaultAsync(row => row.Id == command.WorkSiteId, cancellationToken).ConfigureAwait(false);
        if (site is null)
        {
            // 07 §1.3: a reference that does not exist or is not visible (another tenant included) is a 404.
            return WorkSiteRules.NotFound();
        }

        if (await GeofenceWrites.OutOfScopeAsync(context, command.Scope, site.Id, cancellationToken).ConfigureAwait(false) is { } outOfScope)
        {
            return outOfScope;
        }

        if (site.Status != Active)
        {
            return Error.Conflict(ReferenceInactive, "El centro de trabajo está inactivo: no se le agregan geocercas.");
        }

        var drawn = GeofenceRules.Draw(command.Draft, [])!;
        var name = command.Draft.Name!;
        if (await context.Geofences.AnyAsync(row => row.WorkSiteId == site.Id && row.Name == name && row.Status == Active, cancellationToken).ConfigureAwait(false))
        {
            return GeofenceRules.Duplicate();
        }

        var at = GeofenceRules.Moment(timeProvider);
        var geofence = new Geofence
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(at)),
            WorkSiteId = site.Id,
            Name = name,
            Status = Active,
            CreatedAtUtc = at,
            CreatedByUserId = command.Author,
        };
        var version = GeofenceRules.Version(Guid.CreateVersion7(new DateTimeOffset(at)), geofence.Id, drawn, at, command.Author);
        context.Geofences.Add(geofence);
        context.GeofenceVersions.Add(version);
        var changes = OrganizationAudit.Geofence.Changes(context.Entry(geofence));
        changes.Add(GeofenceRules.AuditChangeOf(null, GeofenceRules.AuditVersion(version)));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return GeofenceRules.Duplicate();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.GeofenceCreated, OrganizationAudit.Entities.Geofence, geofence.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return GeofenceRules.View(geofence, version);
    }
}

/// <summary>
/// Closes the version in force and adds the new one at the same instant, or renames the geofence; the row of the geofence moves its version either way,
/// so two changes from the same read cannot both land (412). A <c>PUT</c> that repeats the name and the shape writes nothing and answers the geofence as
/// it is, whatever the version it names (RFC 9110 §13.1.1: a retry of a change already applied). An inactive geofence takes no version (409
/// <c>ReferenceInactive</c>): a zone that comes back is a new geofence.
/// </summary>
internal sealed class UpdateGeofenceHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<UpdateGeofenceCommand, GeofenceView>
{
    public async Task<Result<GeofenceView>> Handle(UpdateGeofenceCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var geofence = await context.Geofences.SingleOrDefaultAsync(row => row.Id == command.GeofenceId, cancellationToken).ConfigureAwait(false);
        if (geofence is null)
        {
            return GeofenceRules.NotFound();
        }

        if (await GeofenceWrites.OutOfScopeAsync(context, command.Scope, geofence.WorkSiteId, cancellationToken).ConfigureAwait(false) is { } outOfScope)
        {
            return outOfScope;
        }

        if (geofence.Status != Active)
        {
            return GeofenceRules.Inactive();
        }

        var current = await GeofenceWrites.InForceAsync(context, geofence.Id, cancellationToken).ConfigureAwait(false);
        var drawn = GeofenceRules.Draw(command.Draft, [])!;
        var name = command.Draft.Name!;
        var sameShape = GeofenceRules.SameShape(current, drawn);
        var sameName = string.Equals(geofence.Name, name, StringComparison.Ordinal);
        if (sameShape && sameName)
        {
            return GeofenceRules.View(geofence, current);
        }

        if (StructureWrites.Expect(geofence, command.IfMatch) is { } stale)
        {
            return stale;
        }

        if (!sameName && await context.Geofences.AnyAsync(
                row => row.Id != geofence.Id && row.WorkSiteId == geofence.WorkSiteId && row.Name == name && row.Status == Active,
                cancellationToken).ConfigureAwait(false))
        {
            return GeofenceRules.Duplicate();
        }

        var before = GeofenceRules.AuditVersion(current);
        geofence.Name = name;
        GeofenceVersion? added = null;
        if (!sameShape)
        {
            // A clock a little behind the one that wrote the version in force never makes a period run backwards: it ends where it started.
            var at = GeofenceWrites.NotBefore(GeofenceRules.Moment(timeProvider), current.ValidFromUtc);
            current.ValidToUtc = at;
            added = GeofenceRules.Version(Guid.CreateVersion7(new DateTimeOffset(at)), geofence.Id, drawn, at, command.Author);
            context.GeofenceVersions.Add(added);
        }

        StructureWrites.Stamp(context, geofence, command.Author, timeProvider);
        var changes = OrganizationAudit.Geofence.Changes(context.Entry(geofence));
        if (added is not null)
        {
            changes.Add(GeofenceRules.AuditChangeOf(before, GeofenceRules.AuditVersion(added)));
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
            // The name taken between the check and the save; otherwise another version opened at the same time, which the version of the row also refuses.
            return sameName ? StructureWrites.Stale() : GeofenceRules.Duplicate();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.GeofenceChanged, OrganizationAudit.Entities.Geofence, geofence.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return GeofenceRules.View(geofence, added ?? current);
    }
}

/// <summary>
/// Marks the geofence inactive and ends its version in force now, on the version the client read; an inactive one stays as it is (the same answer,
/// nothing written, whatever version).
/// </summary>
internal sealed class DeactivateGeofenceHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<DeactivateGeofenceCommand, GeofenceView>
{
    public async Task<Result<GeofenceView>> Handle(DeactivateGeofenceCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var geofence = await context.Geofences.SingleOrDefaultAsync(row => row.Id == command.GeofenceId, cancellationToken).ConfigureAwait(false);
        if (geofence is null)
        {
            return GeofenceRules.NotFound();
        }

        if (await GeofenceWrites.OutOfScopeAsync(context, command.Scope, geofence.WorkSiteId, cancellationToken).ConfigureAwait(false) is { } outOfScope)
        {
            return outOfScope;
        }

        // RFC 9110 §13.1.1: a request already applied may succeed without its precondition (a retry, or two people deactivating at once).
        if (geofence.Status == Inactive)
        {
            return GeofenceRules.View(geofence, null);
        }

        if (StructureWrites.Expect(geofence, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var current = await GeofenceWrites.InForceAsync(context, geofence.Id, cancellationToken).ConfigureAwait(false);
        var before = GeofenceRules.AuditVersion(current);
        current.ValidToUtc = GeofenceWrites.NotBefore(GeofenceRules.Moment(timeProvider), current.ValidFromUtc);
        geofence.Status = Inactive;
        StructureWrites.Stamp(context, geofence, command.Author, timeProvider);
        var changes = OrganizationAudit.Geofence.Changes(context.Entry(geofence));
        changes.Add(GeofenceRules.AuditChangeOf(before, GeofenceRules.AuditVersion(current)));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.GeofenceDeactivated, OrganizationAudit.Entities.Geofence, geofence.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return GeofenceRules.View(geofence, null);
    }
}

internal sealed class ListGeofencesHandler(OrganizationDbContext context) : IQueryHandler<ListGeofencesQuery, GeofencePage>
{
    /// <summary>The filters of the list, as its cursor keeps them: the work site too, so a cursor of another one is refused.</summary>
    public static string Filters(ListGeofencesQuery query) =>
        StructureQueries.Filters(("workSiteId", query.WorkSiteId.ToString("D", CultureInfo.InvariantCulture)), ("status", query.Status));

    public async Task<Result<GeofencePage>> Handle(ListGeofencesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await context.WorkSites.AsNoTracking().AnyAsync(row => row.Id == query.WorkSiteId, cancellationToken).ConfigureAwait(false))
        {
            // A work site that does not exist or is of another tenant is a 404 (07 §1.3), never an empty page.
            return WorkSiteRules.NotFound();
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var geofences = context.Geofences.AsNoTracking().Where(row => row.WorkSiteId == query.WorkSiteId);
        if (query.Status is { } status)
        {
            geofences = geofences.Where(row => row.Status == status);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            geofences = geofences.Where(row => row.Name.CompareTo(after.Name) > 0 || (row.Name == after.Name && row.Id > after.Id));
        }

        var page = await geofences
            .OrderBy(static row => row.Name)
            .ThenBy(static row => row.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var ids = items.Select(static row => row.Id).ToList();
        var current = await context.GeofenceVersions.AsNoTracking()
            .Where(version => ids.Contains(version.GeofenceId) && version.ValidToUtc == null)
            .ToDictionaryAsync(static version => version.GeofenceId, cancellationToken)
            .ConfigureAwait(false);
        var next = page.Count > limit ? new NameCursor(items[^1].Name, items[^1].Id).Encode(filters) : null;
        return new GeofencePage([.. items.Select(row => GeofenceRules.View(row, current.GetValueOrDefault(row.Id)))], next);
    }
}

internal sealed class ListGeofenceVersionsHandler(OrganizationDbContext context) : IQueryHandler<ListGeofenceVersionsQuery, GeofenceVersionPage>
{
    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListGeofenceVersionsQuery query) =>
        StructureQueries.Filters(("geofenceId", query.GeofenceId.ToString("D", CultureInfo.InvariantCulture)));

    /// <summary>Where a page starts: the start and the id of the last version of the previous one; null when the cursor does not say it.</summary>
    public static (DateTime ValidFromUtc, Guid Id)? After(string? cursor, string filters) =>
        NameCursor.Decode(cursor, filters) is { } after && Rfc3339.Parse(after.Name) is { Success: true } parsed
            ? (parsed.Value.ToDateTimeUtc(), after.Id)
            : null;

    public async Task<Result<GeofenceVersionPage>> Handle(ListGeofenceVersionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await context.Geofences.AsNoTracking().AnyAsync(row => row.Id == query.GeofenceId, cancellationToken).ConfigureAwait(false))
        {
            return GeofenceRules.NotFound();
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var versions = context.GeofenceVersions.AsNoTracking().Where(version => version.GeofenceId == query.GeofenceId);
        if (After(query.Cursor, filters) is { } after)
        {
            versions = versions.Where(version => version.ValidFromUtc < after.ValidFromUtc || (version.ValidFromUtc == after.ValidFromUtc && version.Id < after.Id));
        }

        var page = await versions
            .OrderByDescending(static version => version.ValidFromUtc)
            .ThenByDescending(static version => version.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(GeofenceRules.Text(items[^1].ValidFromUtc)!, items[^1].Id).Encode(filters) : null;
        return new GeofenceVersionPage([.. items.Select(GeofenceRules.View)], next);
    }
}

/// <summary>What the commands of the geofences share.</summary>
internal static class GeofenceWrites
{
    /// <summary>The 403 when the scope of the author does not reach the work site (07 §2.3 <c>O</c>, as the work sites); null when it does.</summary>
    public static async Task<Error?> OutOfScopeAsync(OrganizationDbContext context, EmployeeScope scope, Guid workSiteId, CancellationToken cancellationToken)
    {
        if (scope.IsWholeTenant)
        {
            return null;
        }

        var employers = (await WorkSiteRules.EmployersOfAsync(context, [workSiteId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(workSiteId) ?? [];
        return StructureWrites.Reaches(scope, workSiteId, employers) ? null : StructureWrites.OutOfScope();
    }

    /// <summary>The version in force of an active geofence, tracked: there is always exactly one (the unique index of the open version).</summary>
    public static Task<GeofenceVersion> InForceAsync(OrganizationDbContext context, Guid geofenceId, CancellationToken cancellationToken) =>
        context.GeofenceVersions.SingleAsync(version => version.GeofenceId == geofenceId && version.ValidToUtc == null, cancellationToken);

    /// <summary>The later of two instants.</summary>
    public static DateTime NotBefore(DateTime moment, DateTime start) => moment < start ? start : moment;
}

/// <summary>
/// The simulation of a punch (RF-ADM-004): the versions of the geofences of the work site in force at the instant asked (now when absent), against the
/// point and its accuracy, with the thresholds of RN-142 of that work site on the date of that instant in its zone. A work site that does not exist or is of
/// another tenant is a 404 (07 §1.3).
/// <c>SUPUESTO</c> (BLK-F1-010 part 10b-2): a simulation is of a point, not of a worker, so its thresholds are the values of the work site, else of the
/// organization, else the defaults (RN-220 without the levels of a worker: employer, team, group, worker).
/// </summary>
internal sealed class EvaluateGeofencesHandler(OrganizationDbContext context, TimeProvider timeProvider) : IQueryHandler<EvaluateGeofencesQuery, GeofenceSimulationView>
{
    public async Task<Result<GeofenceSimulationView>> Handle(EvaluateGeofencesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var simulation = query.Simulation;
        var site = await context.WorkSites.AsNoTracking()
            .Where(row => row.Id == simulation.WorkSiteId)
            .Select(static row => new { row.Id, row.TimeZone })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (site is null)
        {
            return WorkSiteRules.NotFound();
        }

        var at = simulation.At is { } text ? GeofenceRules.ParseInstant(text)!.Value : Instant.FromDateTimeUtc(GeofenceRules.Moment(timeProvider));
        var day = at.InZone(JornadaTzdb.Provider[site.TimeZone]).Date;
        var placement = PolicyPlacement.Nobody with { WorkSiteId = site.Id };
        var candidates = await PolicyPlacements.CandidatesAsync(context, placement, day, PunchPolicyValues.Keys, cancellationToken).ConfigureAwait(false);
        var policies = PunchPolicyValues.Resolve(candidates, placement, day);
        var reading = new GeofenceReading((double)simulation.Lat!.Value, (double)simulation.Lon!.Value, simulation.AccuracyM!.Value);
        var outcome = await GeofenceChecks.EvaluateAsync(
                context, site.Id, at, reading, new GeofenceThresholds(policies.MaxAccuracyM, policies.MarginM), cancellationToken)
            .ConfigureAwait(false);
        var name = outcome.GeofenceId is { } geofenceId
            ? await context.Geofences.AsNoTracking().Where(row => row.Id == geofenceId).Select(static row => row.Name).SingleAsync(cancellationToken).ConfigureAwait(false)
            : null;
        return new GeofenceSimulationView(
            outcome.Result, outcome.GeofenceId, name, outcome.GeofenceVersionId, outcome.ReviewerDistanceM, GeofenceRules.Text(at), policies.MaxAccuracyM, policies.MarginM);
    }
}
