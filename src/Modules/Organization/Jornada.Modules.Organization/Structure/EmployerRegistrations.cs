using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Structure;

/// <summary>A new registration of an active employer with the IMSS (RF-ADM-002: 1..n per employer), active.</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="EmployerId">The employer.</param>
/// <param name="Draft">Its number and, when it is of one, its work site.</param>
internal sealed record CreateEmployerRegistrationCommand(UserId Author, Guid EmployerId, EmployerRegistrationDraft Draft) : ICommand<EmployerRegistrationView>;

/// <summary>
/// Deactivates a registration (07: <c>DELETE → /{id}/deactivate</c>, a registration is never deleted). The contract asks only for the key of idempotency
/// here (07: <c>K</c>), not for <c>If-Match</c>: there is nothing to edit in a registration, so the deactivation does not depend on a version.
/// </summary>
/// <param name="Author">Who deactivates it.</param>
/// <param name="EmployerId">The employer.</param>
/// <param name="RegistrationId">The registration.</param>
internal sealed record DeactivateEmployerRegistrationCommand(UserId Author, Guid EmployerId, Guid RegistrationId) : ICommand<EmployerRegistrationView>;

/// <summary>The registrations of an employer by number, by pages of a cursor.</summary>
/// <param name="EmployerId">The employer.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListEmployerRegistrationsQuery(Guid EmployerId, int? Limit, string? Cursor) : IQuery<EmployerRegistrationPage>;

/// <summary>The number of a registration: 11 characters, a letter or digit and ten digits.</summary>
internal sealed class CreateEmployerRegistrationValidator : IValidator<CreateEmployerRegistrationCommand>
{
    public IReadOnlyList<Error> Validate(CreateEmployerRegistrationCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is null)
        {
            return [EmployerRules.Invalid("body", "Falta el registro patronal.")];
        }

        return instance.Draft.RegistrationNumber is { } number && RegistrationNumber().IsMatch(number)
            ? []
            : [EmployerRules.Invalid("registrationNumber", "El registro patronal lleva 11 caracteres en mayúsculas: una letra o dígito y diez dígitos.")];
    }
}

/// <summary>
/// Writes the registration under an active employer. A work site, when given, must be active and have the employer operating at it (O-3): a registration
/// of a place where the employer does not operate would send its workers to a work site that is not theirs.
/// </summary>
internal sealed class CreateEmployerRegistrationHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreateEmployerRegistrationCommand, EmployerRegistrationView>
{
    public async Task<Result<EmployerRegistrationView>> Handle(CreateEmployerRegistrationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var employer = await context.Employers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == command.EmployerId, cancellationToken).ConfigureAwait(false);
        if (employer is null)
        {
            return EmployerRules.NotFound();
        }

        if (employer.Status != Active)
        {
            return Error.Conflict(ReferenceInactive, "La razón social está inactiva: no se le agregan registros patronales.");
        }

        var draft = command.Draft;
        if (draft.WorkSiteId is { } workSiteId)
        {
            var site = await context.WorkSites.AsNoTracking().SingleOrDefaultAsync(row => row.Id == workSiteId, cancellationToken).ConfigureAwait(false);
            if (site is null)
            {
                // 07 §1.3: a reference that does not exist or is not visible (another tenant included) is a 404, wherever the request names it.
                return WorkSiteRules.NotFound();
            }

            if (site.Status != Active)
            {
                return Error.Conflict(ReferenceInactive, "El centro de trabajo está inactivo: no se le asignan registros patronales.");
            }

            var operates = await context.WorkSiteEmployers.AnyAsync(
                link => link.WorkSiteId == workSiteId && link.EmployerId == employer.Id && link.ValidTo == null, cancellationToken).ConfigureAwait(false);
            if (!operates)
            {
                return EmployerRules.Invalid("workSiteId", "La razón social no opera en ese centro de trabajo: agrégala primero al centro.");
            }
        }

        if (await context.EmployerRegistrations.AnyAsync(row => row.RegistrationNumber == draft.RegistrationNumber, cancellationToken).ConfigureAwait(false))
        {
            return NumberTaken();
        }

        var now = timeProvider.GetUtcNow();
        var registration = new EmployerRegistration
        {
            Id = Guid.CreateVersion7(now),
            EmployerId = employer.Id,
            RegistrationNumber = draft.RegistrationNumber!,
            WorkSiteId = draft.WorkSiteId,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.EmployerRegistrations.Add(registration);
        var changes = OrganizationAudit.EmployerRegistration.Changes(context.Entry(registration));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return NumberTaken();
        }

        await audit.RecordAsync(
            OrganizationAudit.Actions.EmployerRegistrationCreated, OrganizationAudit.Entities.EmployerRegistration, registration.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return StructureViews.Registration(registration);
    }

    private static Error NumberTaken() =>
        Error.Conflict(DuplicateRegistrationNumber, "Ya existe un registro patronal con ese número en tu organización.");
}

/// <summary>Marks the registration inactive; an inactive one stays as it is (the same answer, nothing written).</summary>
internal sealed class DeactivateEmployerRegistrationHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<DeactivateEmployerRegistrationCommand, EmployerRegistrationView>
{
    public async Task<Result<EmployerRegistrationView>> Handle(DeactivateEmployerRegistrationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var registration = await context.EmployerRegistrations
            .SingleOrDefaultAsync(row => row.Id == command.RegistrationId && row.EmployerId == command.EmployerId, cancellationToken)
            .ConfigureAwait(false);
        if (registration is null)
        {
            return Error.NotFound(ErrorCodes.NotFound, "El registro patronal no existe.");
        }

        registration.Status = Inactive;
        StructureWrites.Stamp(context, registration, command.Author, timeProvider);
        var changes = OrganizationAudit.EmployerRegistration.Changes(context.Entry(registration));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request changed it in between (it can only have deactivated it): the answer is the same, and that request recorded the change.
            await context.Entry(registration).ReloadAsync(cancellationToken).ConfigureAwait(false);
            return StructureViews.Registration(registration);
        }

        await audit.RecordAsync(
            OrganizationAudit.Actions.EmployerRegistrationDeactivated, OrganizationAudit.Entities.EmployerRegistration, registration.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return StructureViews.Registration(registration);
    }
}

internal sealed class ListEmployerRegistrationsValidator : IValidator<ListEmployerRegistrationsQuery>
{
    public IReadOnlyList<Error> Validate(ListEmployerRegistrationsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(status: null, instance.Limit, instance.Cursor, ListEmployerRegistrationsHandler.Filters(instance));
    }
}

internal sealed class ListEmployerRegistrationsHandler(OrganizationDbContext context) : IQueryHandler<ListEmployerRegistrationsQuery, EmployerRegistrationPage>
{
    /// <summary>The filters of the list, as its cursor keeps them: the cursor of one employer is not valid for another.</summary>
    public static string Filters(ListEmployerRegistrationsQuery query) =>
        StructureQueries.Filters(("employerId", query.EmployerId.ToString("D", CultureInfo.InvariantCulture)));

    public async Task<Result<EmployerRegistrationPage>> Handle(ListEmployerRegistrationsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await context.Employers.AnyAsync(employer => employer.Id == query.EmployerId, cancellationToken).ConfigureAwait(false))
        {
            return EmployerRules.NotFound();
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var registrations = context.EmployerRegistrations.AsNoTracking().Where(registration => registration.EmployerId == query.EmployerId);
        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            registrations = registrations.Where(registration =>
                registration.RegistrationNumber.CompareTo(after.Name) > 0 || (registration.RegistrationNumber == after.Name && registration.Id > after.Id));
        }

        var page = await registrations
            .OrderBy(static registration => registration.RegistrationNumber)
            .ThenBy(static registration => registration.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].RegistrationNumber, items[^1].Id).Encode(filters) : null;
        return new EmployerRegistrationPage([.. items.Select(StructureViews.Registration)], next);
    }
}
