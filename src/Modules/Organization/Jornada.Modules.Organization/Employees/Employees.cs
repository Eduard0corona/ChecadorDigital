using System.Security.Cryptography;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Domain.Invitations;
using Jornada.Modules.Organization.Invitations;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Employees;

/// <summary>A new worker (RF-ADM-006): their personal data, their labour relation and their adscription from the hire date, in one transaction.</summary>
/// <param name="Author">Who registers them.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="Draft">The worker.</param>
internal sealed record CreateEmployeeCommand(UserId Author, EmployeeScope Scope, NewEmployeeDraft Draft) : ICommand<EmployeeView>;

/// <summary>Replaces the personal data of a worker if they have not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes them.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Draft">The new personal data.</param>
internal sealed record UpdateEmployeeCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, string? IfMatch, PersonDraft Draft) : ICommand<EmployeeView>;

/// <summary>A change of adscription from a day: it closes the adscription in force and opens another with every value (06 ENT-EmployeeAssignment).</summary>
/// <param name="Author">Who changes it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The new adscription.</param>
internal sealed record ChangeAssignmentCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, AssignmentChangeDraft Draft) : ICommand<AssignmentView>;

/// <summary>One worker, with the personal data decrypted.</summary>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
internal sealed record GetEmployeeQuery(EmployeeScope Scope, Guid EmployeeId) : IQuery<EmployeeView>;

/// <summary>The workers of the scope by family name and given names, by pages of a cursor.</summary>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="Search">The start of a given name, a family name or the short name, or a whole number of employee.</param>
/// <param name="Status"><c>Active</c> or <c>Terminated</c> (the status of the record of each worker); every worker when absent.</param>
/// <param name="WorkSiteId">Only those adscribed today to this work site.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListEmployeesQuery(EmployeeScope Scope, string? Search, string? Status, Guid? WorkSiteId, int? Limit, string? Cursor)
    : IQuery<EmployeePage>;

/// <summary>The adscriptions of a worker, from the first one.</summary>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
internal sealed record ListAssignmentsQuery(EmployeeScope Scope, Guid EmployeeId) : IQuery<AssignmentHistory>;

internal sealed class CreateEmployeeValidator : IValidator<CreateEmployeeCommand>
{
    public IReadOnlyList<Error> Validate(CreateEmployeeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var draft = instance.Draft;
        List<Error> errors = [.. EmployeeRules.PersonErrors("person.", draft?.Person), .. EmployeeRules.EmploymentErrors(draft?.Employment)];
        if (draft?.Assignment is not { } assignment)
        {
            errors.Add(EmployerRules.Invalid("assignment", "Falta la adscripción: el centro de trabajo, y el área y el puesto si los hay."));
        }
        else
        {
            errors.AddRange(EmployeeRules.AssignmentErrors("assignment.", assignment.WorkSiteId, assignment.Position));
        }

        return errors;
    }
}

internal sealed class UpdateEmployeeValidator : IValidator<UpdateEmployeeCommand>
{
    public IReadOnlyList<Error> Validate(UpdateEmployeeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return EmployeeRules.PersonErrors(string.Empty, instance.Draft);
    }
}

internal sealed class ChangeAssignmentValidator : IValidator<ChangeAssignmentCommand>
{
    public IReadOnlyList<Error> Validate(ChangeAssignmentCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [EmployerRules.Invalid("body", "Falta la adscripción nueva.")];
        }

        var errors = EmployeeRules.AssignmentErrors(string.Empty, draft.WorkSiteId, draft.Position);
        if (EmployeeRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(EmployerRules.Invalid("validFrom", "La fecha efectiva es una fecha ISO (aaaa-mm-dd)."));
        }

        return errors;
    }
}

internal sealed class ListEmployeesValidator : IValidator<ListEmployeesQuery>
{
    public IReadOnlyList<Error> Validate(ListEmployeesQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var errors = StructureQueries.PageErrors(status: null, instance.Limit, instance.Cursor, ListEmployeesHandler.Filters(instance));
        if (instance.Search is { } search
            && (search.Length is 0 or > OrganizationDbContext.PersonNameMaxLength || search.Trim() != search || search.Any(char.IsControl)))
        {
            errors.Add(EmployerRules.Invalid("search", $"La búsqueda lleva de 1 a {OrganizationDbContext.PersonNameMaxLength} caracteres, sin espacios al inicio ni al final."));
        }

        if (instance.Status is { } status && !EmployeeStatuses.Contains(status, StringComparer.Ordinal))
        {
            errors.Add(EmployerRules.Invalid("status", "El estado de un trabajador es Active o Terminated."));
        }

        return errors;
    }
}

/// <summary>
/// Registers the worker (RF-ADM-006) after the guard of PRV-001 (<see cref="DpaGuard"/>), with the rules of <see cref="EmployeeRegistration"/>.
/// </summary>
internal sealed class CreateEmployeeHandler(
    OrganizationDbContext context, IFieldEncryptor encryptor, IAuditTrail audit, TimeProvider timeProvider, IClock clock, IDpaStatus dpa)
    : ICommandHandler<CreateEmployeeCommand, EmployeeView>
{
    public async Task<Result<EmployeeView>> Handle(CreateEmployeeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await DpaGuard.RefusalAsync(dpa, cancellationToken).ConfigureAwait(false) is { } noDpa)
        {
            return noDpa;
        }

        var registered = await EmployeeRegistration.RegisterAsync(context, encryptor, audit, timeProvider, clock, command, cancellationToken)
            .ConfigureAwait(false);
        if (registered.IsFailure)
        {
            return registered.Error!;
        }

        var (employee, employment, assignment) = registered.Value!;
        var person = command.Draft.Person!;
        return EmployeeData.View(employee, person.Curp, person.Rfc, person.Nss, new EmployeeToday(employment, assignment, EmployeeActive));
    }
}

/// <summary>A worker just registered: their record, their labour relation and their first adscription.</summary>
/// <param name="Employee">The record.</param>
/// <param name="Employment">The labour relation.</param>
/// <param name="Assignment">The adscription from the hire date.</param>
internal sealed record RegisteredEmployee(Employee Employee, Employment Employment, EmployeeAssignment Assignment);

/// <summary>
/// The registration of a worker (RF-ADM-006), shared by <c>POST /employees</c> (<see cref="CreateEmployeeHandler"/>) and the confirmation of an import of
/// workers (RF-ADM-007; BLK-F1-009 part 9g-3b-1), each after its own guard of PRV-001: the units must exist, be active, be in the scope of the author,
/// and the employer must operate at the work site (O-3). The number is unique in the employer among the relations in force (RF-ADM-006 CA2) and the CURP
/// in the tenant. CURP, RFC and NSS are encrypted with the id of the new row in their AAD before the insert, so no value ever reaches SQL in the clear
/// (SEC-034). It saves in the transaction of the caller and audits <c>EmployeeCreated</c>.
/// </summary>
internal static class EmployeeRegistration
{
    /// <summary>Registers the worker of <paramref name="command"/> (already validated by <see cref="CreateEmployeeValidator"/>).</summary>
    public static async Task<Result<RegisteredEmployee>> RegisterAsync(
        OrganizationDbContext context,
        IFieldEncryptor encryptor,
        IAuditTrail audit,
        TimeProvider timeProvider,
        IClock clock,
        CreateEmployeeCommand command,
        CancellationToken cancellationToken,
        Guid? sourceImportJobId = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        var person = command.Draft.Person!;
        var job = command.Draft.Employment!;
        var place = command.Draft.Assignment!;
        var employerId = job.EmployerId!.Value;
        var workSiteId = place.WorkSiteId!.Value;
        var employerStatus = await context.Employers.AsNoTracking().Where(row => row.Id == employerId).Select(static row => row.Status)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (employerStatus is null)
        {
            return EmployerRules.NotFound();
        }

        if (!await EmployeeRules.ReachesAsync(context, command.Scope, employerId, workSiteId, place.DepartmentId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.OutOfScope();
        }

        if (employerStatus != StructureVocabulary.Active)
        {
            return Error.Conflict(StructureVocabulary.ReferenceInactive, "La razón social está inactiva: nadie nuevo entra a trabajar en ella.");
        }

        if (await EmployeeRules.CheckUnitsAsync(context, clock, employerId, workSiteId, place.DepartmentId, cancellationToken).ConfigureAwait(false) is { } unusable)
        {
            return unusable;
        }

        var today = await EmployeeRules.TodayAtAsync(context, clock, workSiteId, cancellationToken).ConfigureAwait(false);
        if (EmployeeRules.MinorDatesPassed("person.", person, today) is { } adult)
        {
            return adult;
        }

        var hireDate = EmployeeRules.Date(job.HireDate)!.Value.ToDateOnly();
        if (await EmploymentMoves.NumberTakenAsync(context, employerId, job.EmployeeNumber!, hireDate, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NumberTaken();
        }

        var now = timeProvider.GetUtcNow();
        var employee = new Employee
        {
            Id = Guid.CreateVersion7(now),
            DataLifecycleState = "Active",
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
            SourceImportJobId = sourceImportJobId,
        };
        EmployeeData.Apply(employee, person);
        await EmployeeData.SealAsync(encryptor, employee, person, cancellationToken).ConfigureAwait(false);
        if (employee.CurpBlindIndex is { } curp
            && await context.Employees.AnyAsync(row => row.CurpBlindIndex == curp, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.CurpTaken();
        }

        var employment = new Employment
        {
            Id = Guid.CreateVersion7(now),
            EmployeeId = employee.Id,
            EmployerId = employerId,
            EmployeeNumber = job.EmployeeNumber!,
            HireDate = hireDate,
            SeniorityDate = EmployeeRules.Date(job.SeniorityDate)?.ToDateOnly() ?? hireDate,
            IsTrustedPosition = job.IsTrustedPosition ?? false,
            PayPeriodFrequency = job.PayPeriodFrequency!,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
            SourceImportJobId = sourceImportJobId,
        };
        var assignment = new EmployeeAssignment
        {
            Id = Guid.CreateVersion7(now),
            EmployeeId = employee.Id,
            WorkSiteId = workSiteId,
            DepartmentId = place.DepartmentId,
            Position = place.Position,
            ValidFrom = hireDate,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
            SourceImportJobId = sourceImportJobId,
        };
        context.Employees.Add(employee);
        context.Employments.Add(employment);
        context.EmployeeAssignments.Add(assignment);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, encryptor, person, cancellationToken).ConfigureAwait(false);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (EmployeeRules.DuplicateOf(exception) is { } duplicate)
        {
            return duplicate;
        }

        await changes.RecordAsync(audit, employee.Id, OrganizationAudit.Actions.EmployeeCreated, othersAction: null, cancellationToken).ConfigureAwait(false);
        return new RegisteredEmployee(employee, employment, assignment);
    }
}

/// <summary>
/// Replaces the personal data on the version the client read (412 otherwise), for a worker in the scope of the caller. An official identifier that did
/// not change keeps its encrypted value: the same blind index means the same value, so a PUT that repeats the data writes nothing.
/// </summary>
internal sealed class UpdateEmployeeHandler(
    OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IFieldEncryptor encryptor, IAuditTrail audit, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<UpdateEmployeeCommand, EmployeeView>
{
    public async Task<Result<EmployeeView>> Handle(UpdateEmployeeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var employee = await context.Employees.SingleOrDefaultAsync(row => row.Id == command.EmployeeId, cancellationToken).ConfigureAwait(false);
        if (employee is null)
        {
            return EmployeeRules.NotFound();
        }

        if (!await command.Scope.IncludesAsync(EmployeeId.From(employee.Id), scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.OutOfScope();
        }

        if (StructureWrites.Expect(employee, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var person = command.Draft;
        var snapshot = await EmployeeData.TodayAsync(context, clock, employee.Id, cancellationToken).ConfigureAwait(false);
        var today = snapshot.Assignment is null
            ? throw new InvalidOperationException("A worker without an adscription: a worker is registered with one.")
            : await EmployeeRules.TodayAtAsync(context, clock, snapshot.Assignment.WorkSiteId, cancellationToken).ConfigureAwait(false);
        if (EmployeeRules.MinorDatesPassed(string.Empty, person, today, employee) is { } adult)
        {
            return adult;
        }

        EmployeeData.Apply(employee, person);
        await EmployeeData.SealAsync(encryptor, employee, person, cancellationToken).ConfigureAwait(false);
        if (employee.CurpBlindIndex is { } curp
            && await context.Employees.AnyAsync(row => row.Id != employee.Id && row.CurpBlindIndex == curp, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.CurpTaken();
        }

        StructureWrites.Stamp(context, employee, command.Author, timeProvider);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, encryptor, person, cancellationToken).ConfigureAwait(false);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }
        catch (DbUpdateException exception) when (EmployeeRules.DuplicateOf(exception) is { } duplicate)
        {
            return duplicate;
        }

        await changes.RecordAsync(audit, employee.Id, OrganizationAudit.Actions.EmployeeUpdated, othersAction: null, cancellationToken).ConfigureAwait(false);
        return EmployeeData.View(employee, person.Curp, person.Rfc, person.Nss, snapshot);
    }
}

/// <summary>
/// Changes the adscription of a worker from a day, under the lock of the worker (06 §1.4: two changes at once never leave two open rows). The day comes
/// after the start of the adscription in force, which it closes, and inside the labour relation: history is never rewritten. The caller must reach the
/// worker and the new units.
/// </summary>
internal sealed class ChangeAssignmentHandler(
    OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IAuditTrail audit, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<ChangeAssignmentCommand, AssignmentView>
{
    public async Task<Result<AssignmentView>> Handle(ChangeAssignmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var workSiteId = draft.WorkSiteId!.Value;
        var validFrom = EmployeeRules.Date(draft.ValidFrom)!.Value.ToDateOnly();
        var employeeId = command.EmployeeId;
        if (!await EmploymentMoves.LockAsync(context, employeeId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        var employment = await EmploymentMoves.LastEmploymentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (!await command.Scope.IncludesAsync(EmployeeId.From(employeeId), scopeFilter, cancellationToken).ConfigureAwait(false)
            || !await EmployeeRules.ReachesAsync(context, command.Scope, employment.EmployerId, workSiteId, draft.DepartmentId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.OutOfScope();
        }

        if (await EmployeeRules.CheckUnitsAsync(context, clock, employment.EmployerId, workSiteId, draft.DepartmentId, cancellationToken).ConfigureAwait(false) is { } unusable)
        {
            return unusable;
        }

        var place = new AssignmentDraft(workSiteId, draft.DepartmentId, draft.Position);
        var moved = await EmploymentMoves.ReassignAsync(context, timeProvider, command.Author, employment, validFrom, place, cancellationToken).ConfigureAwait(false);
        if (moved.IsFailure)
        {
            return moved.Error!;
        }

        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await changes.RecordAsync(audit, employeeId, OrganizationAudit.Actions.EmployeeReassigned, othersAction: null, cancellationToken).ConfigureAwait(false);
        return EmployeeData.Assignment(moved.Value);
    }
}

/// <summary>The worker with the personal data decrypted, for whom may manage them and reaches the worker (403 otherwise).</summary>
internal sealed class GetEmployeeHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IFieldEncryptor encryptor, IClock clock)
    : IQueryHandler<GetEmployeeQuery, EmployeeView>
{
    public async Task<Result<EmployeeView>> Handle(GetEmployeeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var employee = await context.Employees.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.EmployeeId, cancellationToken).ConfigureAwait(false);
        if (employee is null)
        {
            return EmployeeRules.NotFound();
        }

        if (!await query.Scope.IncludesAsync(EmployeeId.From(employee.Id), scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.OutOfScope();
        }

        var curp = await EmployeeData.RevealAsync(encryptor, CurpColumn, employee.Id, employee.CurpCipher, cancellationToken).ConfigureAwait(false);
        var rfc = await EmployeeData.RevealAsync(encryptor, RfcColumn, employee.Id, employee.RfcCipher, cancellationToken).ConfigureAwait(false);
        var nss = await EmployeeData.RevealAsync(encryptor, NssColumn, employee.Id, employee.NssCipher, cancellationToken).ConfigureAwait(false);
        var snapshot = await EmployeeData.TodayAsync(context, clock, employee.Id, cancellationToken).ConfigureAwait(false);
        return EmployeeData.View(employee, curp, rfc, nss, snapshot);
    }
}

/// <summary>The adscriptions of a worker of the scope, by their first day.</summary>
internal sealed class ListAssignmentsHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter) : IQueryHandler<ListAssignmentsQuery, AssignmentHistory>
{
    public async Task<Result<AssignmentHistory>> Handle(ListAssignmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await context.Employees.AnyAsync(row => row.Id == query.EmployeeId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        if (!await query.Scope.IncludesAsync(EmployeeId.From(query.EmployeeId), scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.OutOfScope();
        }

        var rows = await context.EmployeeAssignments.AsNoTracking().Where(row => row.EmployeeId == query.EmployeeId)
            .OrderBy(static row => row.ValidFrom).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new AssignmentHistory([.. rows.Select(EmployeeData.Assignment)]);
    }
}

/// <summary>
/// The workers of the scope of the caller (05 §4.6: <c>WhereInScope</c>), by family name, given names and id. A search is the start of a name or a whole
/// number of employee, never an official identifier: a CURP in a URL would travel through every log of the way.
/// </summary>
internal sealed class ListEmployeesHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IClock clock) : IQueryHandler<ListEmployeesQuery, EmployeePage>
{
    // Separates the family name from the given names in the cursor: no name holds a control character (the validator refuses them).
    private const char NameSeparator = '\n';

    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListEmployeesQuery query) =>
        StructureQueries.Filters(
            ("search", query.Search), ("status", query.Status), ("workSiteId", query.WorkSiteId?.ToString("D", System.Globalization.CultureInfo.InvariantCulture)));

    public async Task<Result<EmployeePage>> Handle(ListEmployeesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var employees = context.Employees.AsNoTracking().WhereInScope(query.Scope, scopeFilter, static employee => EmployeeId.From(employee.Id));
        if (query.Search is { } search)
        {
            employees = employees.Where(employee =>
                employee.FamilyName.StartsWith(search)
                || employee.GivenNames.StartsWith(search)
                || employee.DisplayName.StartsWith(search)
                || context.Employments.Any(employment => employment.EmployeeId == employee.Id && employment.EmployeeNumber == search));
        }

        if (query.Status is { } status)
        {
            employees = await EmployeeStatusFilter.ApplyAsync(context, clock, employees, status == EmployeeTerminated, cancellationToken).ConfigureAwait(false);
        }

        if (query.WorkSiteId is { } workSiteId)
        {
            var zone = await context.WorkSites.AsNoTracking().Where(site => site.Id == workSiteId).Select(static site => site.TimeZone)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (zone is null)
            {
                return WorkSiteRules.NotFound();
            }

            var today = WorkSiteRules.Today(clock, zone).ToDateOnly();
            employees = employees.Where(employee => context.EmployeeAssignments.Any(assignment =>
                assignment.EmployeeId == employee.Id
                && assignment.WorkSiteId == workSiteId
                && assignment.ValidFrom <= today
                && (assignment.ValidTo == null || assignment.ValidTo > today)));
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            var separator = after.Name.IndexOf(NameSeparator, StringComparison.Ordinal);
            var family = separator < 0 ? after.Name : after.Name[..separator];
            var given = separator < 0 ? string.Empty : after.Name[(separator + 1)..];
            employees = employees.Where(employee =>
                employee.FamilyName.CompareTo(family) > 0
                || (employee.FamilyName == family && employee.GivenNames.CompareTo(given) > 0)
                || (employee.FamilyName == family && employee.GivenNames == given && employee.Id > after.Id));
        }

        var page = await employees
            .OrderBy(static employee => employee.FamilyName)
            .ThenBy(static employee => employee.GivenNames)
            .ThenBy(static employee => employee.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        List<Guid> ids = [.. items.Select(static employee => employee.Id)];
        var snapshots = await EmployeeData.TodayAsync(context, clock, ids, cancellationToken).ConfigureAwait(false);
        var invitations = await EmployeeData.InvitationsAsync(context, ids, clock.GetCurrentInstant().ToDateTimeUtc(), cancellationToken).ConfigureAwait(false);
        var next = page.Count > limit ? new NameCursor(items[^1].FamilyName + NameSeparator + items[^1].GivenNames, items[^1].Id).Encode(filters) : null;
        return new EmployeePage([.. items.Select(employee => EmployeeData.Summary(employee, snapshots[employee.Id], invitations.GetValueOrDefault(employee.Id)))], next);
    }
}

/// <summary>What the handlers of the workers share: the personal data on the row, the encrypted identifiers, the views and the adscription of today.</summary>
internal static class EmployeeData
{
    /// <summary>Writes the plain personal data of the draft on the row (the identifiers go through <see cref="SealAsync"/>).</summary>
    public static void Apply(Employee employee, PersonDraft person)
    {
        employee.GivenNames = person.GivenNames!;
        employee.FamilyName = person.FamilyName!;
        employee.SecondFamilyName = person.SecondFamilyName;
        employee.DisplayName = person.DisplayName ?? EmployeeRules.DefaultDisplayName(person);
        employee.Email = person.Email;
        employee.Phone = person.Phone;
        employee.UsesKioskOnly = person.UsesKioskOnly == true;
        employee.Age16Date = EmployeeRules.Date(person.Age16Date)?.ToDateOnly();
        employee.MajorityDate = EmployeeRules.Date(person.MajorityDate)?.ToDateOnly();
        employee.OvertimeRestricted = person.OvertimeRestricted ?? false;
    }

    /// <summary>Encrypts CURP, RFC and NSS of the draft on the row, each with its blind index; an identifier whose index did not change keeps its value.</summary>
    public static async Task SealAsync(IFieldEncryptor encryptor, Employee employee, PersonDraft person, CancellationToken cancellationToken)
    {
        (employee.CurpCipher, employee.CurpBlindIndex) = await SealAsync(
            encryptor, CurpColumn, CurpIndexColumn, employee.Id, person.Curp, employee.CurpCipher, employee.CurpBlindIndex, cancellationToken).ConfigureAwait(false);
        (employee.RfcCipher, employee.RfcBlindIndex) = await SealAsync(
            encryptor, RfcColumn, RfcIndexColumn, employee.Id, person.Rfc, employee.RfcCipher, employee.RfcBlindIndex, cancellationToken).ConfigureAwait(false);
        (employee.NssCipher, employee.NssBlindIndex) = await SealAsync(
            encryptor, NssColumn, NssIndexColumn, employee.Id, person.Nss, employee.NssCipher, employee.NssBlindIndex, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>An encrypted identifier in the clear, or null when the worker has none.</summary>
    public static async Task<string?> RevealAsync(IFieldEncryptor encryptor, EncryptedColumn column, Guid rowId, byte[]? cipher, CancellationToken cancellationToken) =>
        cipher is null ? null : await encryptor.DecryptAsync(column, rowId, cipher, cancellationToken).ConfigureAwait(false);

    /// <summary>The last labour relation of a worker, their adscription of today and their status.</summary>
    public static async Task<EmployeeToday> TodayAsync(OrganizationDbContext context, IClock clock, Guid employeeId, CancellationToken cancellationToken) =>
        (await TodayAsync(context, clock, [employeeId], cancellationToken).ConfigureAwait(false))[employeeId];

    /// <summary>
    /// The last labour relation (by hire date) of each worker, their adscription of today (the last one that has started at its work site, today in the
    /// zone of that work site, or the first one when none has started yet) and their status: <c>Terminated</c> when their last adscription ended before
    /// today at its work site, which only a termination leaves (a change of adscription or a transfer always opens another).
    /// </summary>
    public static async Task<Dictionary<Guid, EmployeeToday>> TodayAsync(
        OrganizationDbContext context, IClock clock, IReadOnlyList<Guid> employeeIds, CancellationToken cancellationToken)
    {
        var employments = await context.Employments.AsNoTracking().Where(row => employeeIds.Contains(row.EmployeeId)).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var assignments = await context.EmployeeAssignments.AsNoTracking().Where(row => employeeIds.Contains(row.EmployeeId)).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var siteIds = assignments.Select(static row => row.WorkSiteId).Distinct().ToList();
        var zones = await context.WorkSites.AsNoTracking().Where(site => siteIds.Contains(site.Id))
            .ToDictionaryAsync(static site => site.Id, static site => site.TimeZone, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        return employeeIds.Distinct().ToDictionary(
            static id => id,
            id =>
            {
                var employment = employments.Where(row => row.EmployeeId == id).MaxBy(static row => row.HireDate);
                var rows = assignments.Where(row => row.EmployeeId == id).OrderBy(static row => row.ValidFrom).ToList();
                DateOnly TodayAt(EmployeeAssignment row) => WorkSiteRules.Today(new FixedClock(now), zones[row.WorkSiteId]).ToDateOnly();
                var started = rows.LastOrDefault(row => row.ValidFrom <= TodayAt(row));
                var left = rows.Count > 0 && rows[^1].ValidTo is { } end && end <= TodayAt(rows[^1]);
                return new EmployeeToday(employment, started ?? rows.FirstOrDefault(), left ? EmployeeTerminated : EmployeeActive);
            });
    }

    public static EmployeeView View(Employee employee, string? curp, string? rfc, string? nss, EmployeeToday today) => new(
        employee.Id,
        employee.GivenNames,
        employee.FamilyName,
        employee.SecondFamilyName,
        employee.DisplayName,
        employee.Email,
        employee.Phone,
        employee.UsesKioskOnly,
        curp,
        rfc,
        nss,
        employee.Age16Date is { } sixteen ? EmployeeRules.Text(sixteen) : null,
        employee.MajorityDate is { } eighteen ? EmployeeRules.Text(eighteen) : null,
        employee.OvertimeRestricted,
        today.Status,
        today.Employment is null ? null : Employment(today.Employment),
        today.Assignment is null ? null : Assignment(today.Assignment),
        Jornada.Infrastructure.Http.EntityTags.Format(employee.RowVersion));

    public static EmployeeSummary Summary(Employee employee, EmployeeToday today, EmployeeInvitationSummary? invitation) => new(
        employee.Id,
        employee.DisplayName,
        employee.GivenNames,
        employee.FamilyName,
        employee.SecondFamilyName,
        today.Employment?.EmployeeNumber,
        today.Employment?.EmployerId,
        today.Assignment?.WorkSiteId,
        today.Assignment?.DepartmentId,
        today.Assignment?.Position,
        employee.UsesKioskOnly,
        today.Status,
        invitation);

    /// <summary>
    /// The invitation that tells where the account of each worker stands, at an instant (UTC): the activated one, else the open one (a worker has one at
    /// a time), else the last one sent. A sent one whose code expired reads <c>Expired</c>, as in <c>GET /invitations</c>. Workers never invited are absent.
    /// </summary>
    public static async Task<Dictionary<Guid, EmployeeInvitationSummary>> InvitationsAsync(
        OrganizationDbContext context, IReadOnlyList<Guid> employeeIds, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var rows = await context.Invitations.AsNoTracking()
            .Where(row => employeeIds.Contains(row.EmployeeId))
            .Select(static row => new { row.EmployeeId, row.Status, row.SentAtUtc, row.ExpiresAtUtc })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows
            .GroupBy(static row => row.EmployeeId)
            .ToDictionary(static group => group.Key, group =>
            {
                var chosen = group.OrderBy(static row => InvitationRank(row.Status)).ThenByDescending(static row => row.SentAtUtc).First();
                return new EmployeeInvitationSummary(
                    InvitationRules.IsExpired(chosen.Status, chosen.ExpiresAtUtc, nowUtc) ? nameof(InvitationStatus.Expired) : chosen.Status,
                    InvitationRules.Text(chosen.SentAtUtc));
            });
    }

    private static int InvitationRank(string status) => status switch
    {
        nameof(InvitationStatus.Activated) => 0,
        nameof(InvitationStatus.Sent) => 1,
        _ => 2,
    };

    public static EmploymentView Employment(Employment employment) => new(
        employment.Id,
        employment.EmployerId,
        employment.EmployeeNumber,
        EmployeeRules.Text(employment.HireDate),
        EmployeeRules.Text(employment.SeniorityDate),
        employment.TerminationDate is { } last ? EmployeeRules.Text(last) : null,
        employment.TerminationReasonCode,
        employment.IsTrustedPosition,
        employment.PayPeriodFrequency);

    public static AssignmentView Assignment(EmployeeAssignment assignment) => new(
        assignment.Id,
        assignment.WorkSiteId,
        assignment.DepartmentId,
        assignment.Position,
        EmployeeRules.Text(assignment.ValidFrom),
        assignment.ValidTo is { } end ? EmployeeRules.Text(end) : null);

    private static async Task<(byte[]? Cipher, byte[]? Index)> SealAsync(
        IFieldEncryptor encryptor,
        EncryptedColumn column,
        EncryptedColumn indexColumn,
        Guid rowId,
        string? value,
        byte[]? cipher,
        byte[]? index,
        CancellationToken cancellationToken)
    {
        if (value is null)
        {
            return (null, null);
        }

        var blind = await encryptor.BlindIndexAsync(indexColumn, value, cancellationToken).ConfigureAwait(false);
        if (cipher is not null && index is not null && CryptographicOperations.FixedTimeEquals(blind, index))
        {
            return (cipher, index);
        }

        return (await encryptor.EncryptAsync(column, rowId, value, cancellationToken).ConfigureAwait(false), blind);
    }

    /// <summary>One instant for every adscription of a list, so two rows of the same page never see two different days.</summary>
    internal sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}

/// <summary>What a worker is today: their last labour relation, their adscription of today and their status.</summary>
/// <param name="Employment">The last labour relation, by hire date.</param>
/// <param name="Assignment">The adscription of today, the first one when the worker starts later, or the last one when they left.</param>
/// <param name="Status"><see cref="EmployeeVocabulary.EmployeeActive"/> or <see cref="EmployeeVocabulary.EmployeeTerminated"/>.</param>
internal sealed record EmployeeToday(Employment? Employment, EmployeeAssignment? Assignment, string Status);
