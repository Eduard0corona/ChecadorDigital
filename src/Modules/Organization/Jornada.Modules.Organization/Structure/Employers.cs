using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Structure;

/// <summary>A new employer of the tenant (RF-ADM-002), active.</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Draft">Its data.</param>
internal sealed record CreateEmployerCommand(UserId Author, EmployerDraft Draft) : ICommand<EmployerView>;

/// <summary>Replaces the data of an employer (07 §1.1: a PUT carries the whole editable DTO) if it has not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes it.</param>
/// <param name="EmployerId">The employer.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Draft">Its new data.</param>
internal sealed record UpdateEmployerCommand(UserId Author, Guid EmployerId, string? IfMatch, EmployerDraft Draft) : ICommand<EmployerView>;

/// <summary>Deactivates an employer (RF-ADM-002 CA2: with history it is never deleted). It keeps its data and its history; nothing new hangs from it.</summary>
/// <param name="Author">Who deactivates it.</param>
/// <param name="EmployerId">The employer.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
internal sealed record DeactivateEmployerCommand(UserId Author, Guid EmployerId, string? IfMatch) : ICommand<EmployerView>;

/// <summary>One employer.</summary>
/// <param name="EmployerId">The employer.</param>
internal sealed record GetEmployerQuery(Guid EmployerId) : IQuery<EmployerView>;

/// <summary>The employers of the tenant by legal name, by pages of a cursor.</summary>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>; both when absent.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListEmployersQuery(string? Status, int? Limit, string? Cursor) : IQuery<EmployerPage>;

/// <summary>
/// The shape of an employer (RF-ADM-002 CA1: an RFC with an invalid format is not saved): the RFC fits its type of person and has a date that exists, the
/// fiscal address is complete, and the optional keys follow the catalogues of the SAT and the INEGI. Never the values in the messages.
/// </summary>
internal static class EmployerRules
{
    public static List<Error> Errors(EmployerDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la razón social.")];
        }

        List<Error> errors = [];
        Text(errors, "legalName", draft.LegalName, LegalNameMaxLength, "La razón social", required: true);
        if (draft.PersonType is not (Moral or Physical))
        {
            errors.Add(Invalid("personType", "El tipo de persona es Moral o Physical."));
        }
        else if (!Rfc.IsValid(draft.Rfc, draft.PersonType))
        {
            errors.Add(Invalid(
                "rfc",
                draft.PersonType == Moral
                    ? "El RFC de una persona moral lleva 12 caracteres en mayúsculas: tres letras, la fecha de constitución (AAMMDD) y la homoclave."
                    : "El RFC de una persona física lleva 13 caracteres en mayúsculas: cuatro letras, la fecha de nacimiento (AAMMDD) y la homoclave."));
        }

        if (draft.TaxRegime is not null && !TaxRegime().IsMatch(draft.TaxRegime))
        {
            errors.Add(Invalid("taxRegime", "El régimen fiscal es su clave del catálogo del SAT: tres dígitos."));
        }

        errors.AddRange(PostalAddress.Errors("fiscalAddress", draft.FiscalAddress).Select(static error => Invalid(error.Field, error.Message)));
        Text(errors, "legalRepresentativeName", draft.LegalRepresentativeName, NameMaxLength, "El representante legal", required: false);
        if (draft.CompanySizeBand is not null && !SizeBand().IsMatch(draft.CompanySizeBand))
        {
            errors.Add(Invalid("companySizeBand", "La banda de tamaño es la clave que declara el instrumento de la STPS: minúsculas, dígitos, - y _, hasta 16."));
        }

        if (draft.ScianCode is not null && !ScianCode().IsMatch(draft.ScianCode))
        {
            errors.Add(Invalid("scianCode", "El código SCIAN lleva de 2 a 6 dígitos."));
        }

        if (draft.Jurisdiction is not (Federal or Local))
        {
            errors.Add(Invalid("jurisdiction", "La jurisdicción laboral es Federal o Local."));
        }

        return errors;
    }

    /// <summary>A text of the draft: without spaces at the ends, and present when it is required.</summary>
    public static void Text(List<Error> errors, string field, string? value, int maxLength, string what, bool required)
    {
        if (value is null && !required)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Trim() != value)
        {
            errors.Add(Invalid(field, $"{what} lleva de 1 a {maxLength} caracteres, sin espacios al inicio ni al final."));
        }
    }

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    /// <summary>Writes the draft on the row (the RFC in upper case already, as the validator demands).</summary>
    public static void Apply(Employer employer, EmployerDraft draft)
    {
        employer.LegalName = draft.LegalName!;
        employer.Rfc = draft.Rfc!;
        employer.PersonType = draft.PersonType!;
        employer.TaxRegime = draft.TaxRegime;
        var address = draft.FiscalAddress!.ToJson();
        if (address != employer.FiscalAddressJson)
        {
            employer.FiscalAddressJson = address;
        }

        employer.LegalRepresentativeName = draft.LegalRepresentativeName;
        employer.CompanySizeBand = draft.CompanySizeBand;
        employer.ScianCode = draft.ScianCode;
        employer.Jurisdiction = draft.Jurisdiction!;
    }

    public static Error RfcTaken() =>
        Error.Conflict(DuplicateEmployerRfc, "Ya existe una razón social con ese RFC en tu organización.");

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "La razón social no existe.");
}

internal sealed class CreateEmployerValidator : IValidator<CreateEmployerCommand>
{
    public IReadOnlyList<Error> Validate(CreateEmployerCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return EmployerRules.Errors(instance.Draft);
    }
}

internal sealed class UpdateEmployerValidator : IValidator<UpdateEmployerCommand>
{
    public IReadOnlyList<Error> Validate(UpdateEmployerCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return EmployerRules.Errors(instance.Draft);
    }
}

internal sealed class ListEmployersValidator : IValidator<ListEmployersQuery>
{
    public IReadOnlyList<Error> Validate(ListEmployersQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(instance.Status, instance.Limit, instance.Cursor, ListEmployersHandler.Filters(instance));
    }
}

/// <summary>Writes the employer; a taken RFC is a 409 (checked first, and again by the unique key if another request takes it in between).</summary>
internal sealed class CreateEmployerHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<CreateEmployerCommand, EmployerView>
{
    public async Task<Result<EmployerView>> Handle(CreateEmployerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        if (await context.Employers.AnyAsync(employer => employer.Rfc == draft.Rfc, cancellationToken).ConfigureAwait(false))
        {
            return EmployerRules.RfcTaken();
        }

        var now = timeProvider.GetUtcNow();
        var employer = new Employer
        {
            Id = Guid.CreateVersion7(now),
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        EmployerRules.Apply(employer, draft);
        context.Employers.Add(employer);
        var changes = OrganizationAudit.Employer.Changes(context.Entry(employer));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return EmployerRules.RfcTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.EmployerCreated, OrganizationAudit.Entities.Employer, employer.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Employer(employer);
    }
}

/// <summary>Replaces the data of the employer on the version the client read (412 otherwise); the same data writes nothing.</summary>
internal sealed class UpdateEmployerHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<UpdateEmployerCommand, EmployerView>
{
    public async Task<Result<EmployerView>> Handle(UpdateEmployerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var employer = await context.Employers.SingleOrDefaultAsync(row => row.Id == command.EmployerId, cancellationToken).ConfigureAwait(false);
        if (employer is null)
        {
            return EmployerRules.NotFound();
        }

        if (StructureWrites.Expect(employer, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var draft = command.Draft;
        if (draft.Rfc != employer.Rfc
            && await context.Employers.AnyAsync(row => row.Rfc == draft.Rfc && row.Id != employer.Id, cancellationToken).ConfigureAwait(false))
        {
            return EmployerRules.RfcTaken();
        }

        EmployerRules.Apply(employer, draft);
        StructureWrites.Stamp(context, employer, command.Author, timeProvider);
        var changes = OrganizationAudit.Employer.Changes(context.Entry(employer));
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
            return EmployerRules.RfcTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.EmployerUpdated, OrganizationAudit.Entities.Employer, employer.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Employer(employer);
    }
}

/// <summary>Marks the employer inactive on the version the client read; an inactive one stays as it is (the same answer, nothing written, whatever version).</summary>
internal sealed class DeactivateEmployerHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<DeactivateEmployerCommand, EmployerView>
{
    public async Task<Result<EmployerView>> Handle(DeactivateEmployerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var employer = await context.Employers.SingleOrDefaultAsync(row => row.Id == command.EmployerId, cancellationToken).ConfigureAwait(false);
        if (employer is null)
        {
            return EmployerRules.NotFound();
        }

        // RFC 9110 §13.1.1: a request already applied may succeed without its precondition (a retry, or two people deactivating at once).
        if (employer.Status == Inactive)
        {
            return StructureViews.Employer(employer);
        }

        if (StructureWrites.Expect(employer, command.IfMatch) is { } stale)
        {
            return stale;
        }

        employer.Status = Inactive;
        StructureWrites.Stamp(context, employer, command.Author, timeProvider);
        var changes = OrganizationAudit.Employer.Changes(context.Entry(employer));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.EmployerDeactivated, OrganizationAudit.Entities.Employer, employer.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Employer(employer);
    }
}

internal sealed class GetEmployerHandler(OrganizationDbContext context) : IQueryHandler<GetEmployerQuery, EmployerView>
{
    public async Task<Result<EmployerView>> Handle(GetEmployerQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var employer = await context.Employers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.EmployerId, cancellationToken).ConfigureAwait(false);
        return employer is null ? EmployerRules.NotFound() : StructureViews.Employer(employer);
    }
}

internal sealed class ListEmployersHandler(OrganizationDbContext context) : IQueryHandler<ListEmployersQuery, EmployerPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListEmployersQuery query) => StructureQueries.Filters(("status", query.Status));

    public async Task<Result<EmployerPage>> Handle(ListEmployersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var employers = context.Employers.AsNoTracking();
        if (query.Status is { } status)
        {
            employers = employers.Where(employer => employer.Status == status);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            employers = employers.Where(employer => employer.LegalName.CompareTo(after.Name) > 0
                || (employer.LegalName == after.Name && employer.Id > after.Id));
        }

        var page = await employers
            .OrderBy(static employer => employer.LegalName)
            .ThenBy(static employer => employer.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].LegalName, items[^1].Id).Encode(filters) : null;
        return new EmployerPage([.. items.Select(StructureViews.Employer)], next);
    }
}
