using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Auditing;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Auditing;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Scheduling.WorkModes.WorkModeVocabulary;

namespace Jornada.Modules.Scheduling.WorkModes;

/// <summary>A new base work mode of a worker from a date (RF-MOD-001).</summary>
/// <param name="Author">Who assigns it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The mode.</param>
internal sealed record CreateWorkModeAssignmentCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, WorkModeAssignmentDraft Draft)
    : ICommand<WorkModeAssignmentView>;

/// <summary>The base work modes of a worker by first day, by pages of a cursor.</summary>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.View</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="ActiveOn">Only the one that covers this day (<c>yyyy-MM-dd</c>): RF-MOD-001 CA1.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListWorkModeAssignmentsQuery(EmployeeScope Scope, Guid EmployeeId, string? ActiveOn, int? Limit, string? Cursor)
    : IQuery<WorkModeAssignmentPage>;

/// <summary>The shape of a base work mode, its worker and its place in the history of the worker; never the values in the messages.</summary>
internal static class WorkModeRules
{
    /// <summary>The longest reference of an agreement of remote work (06 <c>TeleworkAgreementRef</c> nvc(200)).</summary>
    public const int AgreementRefMaxLength = 200;

    private const string DateFormat = "va en formato AAAA-MM-DD, entre 1900 y 9998";

    public static List<Error> Errors(WorkModeAssignmentDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la modalidad: cuál y desde cuándo.")];
        }

        List<Error> errors = [];
        var mode = draft.WorkMode;
        if (mode is null || !WorkModeVocabulary.WorkModes.Contains(mode, StringComparer.Ordinal))
        {
            errors.Add(Invalid("workMode", "La modalidad es OnSite, Remote, Hybrid o Field."));
        }
        else if (mode == Hybrid && (draft.HybridPatternId is null || draft.HybridPatternId == Guid.Empty))
        {
            errors.Add(Invalid("hybridPatternId", "Una modalidad híbrida lleva su patrón híbrido (POST /hybrid-patterns)."));
        }
        else if (mode != Hybrid && draft.HybridPatternId is not null)
        {
            errors.Add(Invalid("hybridPatternId", "Solo la modalidad híbrida lleva patrón."));
        }

        if (draft.TeleworkAgreementRef is { } agreement)
        {
            if (mode is not (Remote or Hybrid))
            {
                errors.Add(Invalid("teleworkAgreementRef", "El acuerdo de teletrabajo (art. 330-B) es de una modalidad Remote o Hybrid."));
            }
            else if (string.IsNullOrWhiteSpace(agreement) || agreement.Trim().Length > AgreementRefMaxLength || agreement.Any(char.IsControl))
            {
                errors.Add(Invalid("teleworkAgreementRef", "La referencia del acuerdo tiene de 1 a 200 caracteres, sin saltos de línea; si no hay, se omite."));
            }
        }

        if (ScheduleRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(Invalid("validFrom", $"La fecha de inicio {DateFormat}."));
        }

        return errors;
    }

    public static List<Error> Errors(ListWorkModeAssignmentsQuery query)
    {
        List<Error> errors = [];
        if (query.ActiveOn is not null && ScheduleRules.Date(query.ActiveOn) is null)
        {
            errors.Add(Invalid("activeOn", $"La fecha {DateFormat}."));
        }

        if (query.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (query.Cursor is not null && Cursor(query.Cursor, ListWorkModeAssignmentsHandler.Filters(query)) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }

    /// <summary>The first day and the id of the last row of the previous page, or null when the cursor is not one of this list.</summary>
    public static (DateOnly ValidFrom, Guid Id)? Cursor(string? cursor, string filters) =>
        NameCursor.Decode(cursor, filters) is { } after && ScheduleRules.Date(after.Name) is { } validFrom ? (validFrom.ToDateOnly(), after.Id) : null;

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error EmployeeNotFound() => Error.NotFound(ErrorCodes.NotFound, "El trabajador no existe.");

    /// <summary>The 403 of a worker outside the scope of the caller (07 §2.4: 404 first, for a worker that does not exist in the tenant).</summary>
    public static Error OutOfScope() => Error.Forbidden(ErrorCodes.Forbidden, "El trabajador está fuera de tu alcance.");

    public static Error PatternNotFound() => Error.NotFound(ErrorCodes.NotFound, "El patrón híbrido no existe.");

    /// <summary>The 409 of a mode that does not start after the last one of the worker: the history of the modes is never rewritten (06 §5.1).</summary>
    public static Error StartConflict() => Error.Conflict(
        ScheduleVocabulary.EffectiveDateConflict,
        "La modalidad nueva empieza después del inicio de la última del trabajador: el historial no se reescribe; consulta GET /employees/{employeeId}/work-modes.");

    /// <summary>The 409 of a change that waited too long for another one of the modes of the same worker, or that closed a mode another change closed first.</summary>
    public static Error Busy() =>
        Error.Conflict(WorkModesBusy, "Otro cambio de la modalidad de ese trabajador está en curso: vuelve a consultarla e intenta de nuevo.");

    /// <summary>The worker exists in the tenant (404 otherwise, 07 §2.4) and is within the scope of the caller (403 otherwise).</summary>
    public static async Task<Error?> EmployeeErrorAsync(
        IOrganizationQueries organization, IEmployeeScopeFilter scopeFilter, EmployeeScope scope, Guid employeeId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(scope);
        if (employeeId == Guid.Empty)
        {
            // The empty UUID names no worker, and EmployeeId.From refuses it: the same 404, never a 500.
            return EmployeeNotFound();
        }

        var employee = EmployeeId.From(employeeId);
        if (!await organization.EmployeeExistsAsync(employee, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeNotFound();
        }

        return await scope.IncludesAsync(employee, scopeFilter, cancellationToken).ConfigureAwait(false) ? null : OutOfScope();
    }

    /// <summary>The name of the lock of the modes of a worker: the tenant and the worker.</summary>
    public static string Resource(TenantId tenant, Guid employeeId) => $"sched.WorkModeAssignment/{tenant.Value:N}/{employeeId:N}";

    /// <summary>The field of the entry of a new mode for the mode it closed: <c>previous.{yyyyMMdd}</c>, its first day in the basic form of ISO 8601.</summary>
    public static string PreviousField(WorkModeAssignment previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return "previous." + previous.ValidFrom.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    }

    public static WorkModeAssignmentView View(WorkModeAssignment assignment) => new(
        assignment.Id,
        assignment.EmployeeId,
        assignment.WorkMode,
        assignment.HybridPatternId,
        assignment.TeleworkAgreementRef,
        ScheduleRules.Text(LocalDate.FromDateOnly(assignment.ValidFrom)),
        assignment.ValidTo is { } validTo ? ScheduleRules.Text(LocalDate.FromDateOnly(validTo)) : null);
}

internal sealed class CreateWorkModeAssignmentValidator : IValidator<CreateWorkModeAssignmentCommand>
{
    public IReadOnlyList<Error> Validate(CreateWorkModeAssignmentCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WorkModeRules.Errors(instance.Draft);
    }
}

internal sealed class ListWorkModeAssignmentsValidator : IValidator<ListWorkModeAssignmentsQuery>
{
    public IReadOnlyList<Error> Validate(ListWorkModeAssignmentsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return WorkModeRules.Errors(instance);
    }
}

/// <summary>
/// Writes a new base mode of a worker and closes the last one on its first day (RF-MOD-001 CA2: the previous mode covers up to the day before), under
/// the lock of the modes of the worker, so the history has no gap and no overlap (06 "sin huecos"); audits both rows in one entry.
/// SUPUESTO: the new mode starts after the first day of the last one (scheduling a future change is allowed, RF-MOD-001; inserting one before a
/// scheduled change is not: 409 <c>EffectiveDateConflict</c>), and the first day may be in the past, as the assignments of schedule. Assigning a mode
/// asks for the worker within the scope of the caller, as the other changes of a worker (BLK-F1-002).
/// </summary>
internal sealed class CreateWorkModeAssignmentHandler(
    SchedulingDbContext context,
    IOrganizationQueries organization,
    IEmployeeScopeFilter scopeFilter,
    ITenantContext tenantContext,
    IAuditTrail audit,
    TimeProvider timeProvider) : ICommandHandler<CreateWorkModeAssignmentCommand, WorkModeAssignmentView>
{
    public async Task<Result<WorkModeAssignmentView>> Handle(CreateWorkModeAssignmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await WorkModeRules.EmployeeErrorAsync(organization, scopeFilter, command.Scope, command.EmployeeId, cancellationToken).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var draft = command.Draft;
        var validFrom = ScheduleRules.Date(draft.ValidFrom)!.Value.ToDateOnly();
        if (draft.HybridPatternId is { } patternId)
        {
            // Its owner first, without a lock: a calendar never changes owner (its PUT keeps it).
            var owner = await context.HybridPatterns.AsNoTracking().Where(row => row.Id == patternId)
                .Select(static row => new { row.OwnerType, row.OwnerId })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (owner is null)
            {
                return WorkModeRules.PatternNotFound();
            }

            // The calendar of the worker or of a team (06 ENT-HybridPattern), never that of another worker.
            if (owner.OwnerType == EmployeeOwner && owner.OwnerId != command.EmployeeId)
            {
                return WorkModeRules.Invalid("hybridPatternId", "El patrón híbrido es de otro trabajador: elige uno suyo o de un equipo.");
            }

            // The lock of the owner of the calendar, the one its PUT takes, before its period is read: a PUT that moves the period waits for this mode and
            // then sees it, or this mode reads the period the PUT left. So no hybrid mode starts on a day its calendar does not cover. It is always taken
            // before the lock of the worker, and a PUT takes no lock of a worker, so the two orders never cross.
            if (await HybridPatternRules.LockAsync(context, tenantContext, owner.OwnerType, owner.OwnerId, cancellationToken).ConfigureAwait(false) is { } busy)
            {
                return busy;
            }

            var period = await context.HybridPatterns.AsNoTracking().Where(row => row.Id == patternId)
                .Select(static row => new { row.ValidFrom, row.ValidTo })
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);
            if (period.ValidFrom > validFrom || period.ValidTo <= validFrom)
            {
                return WorkModeRules.Invalid("hybridPatternId", "El patrón híbrido no rige el primer día de la modalidad: elige uno vigente en esa fecha.");
            }
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The work modes are of one tenant: a command runs with its tenant in scope.");
        if (!await SchedulingLocks.AcquireAsync(context, WorkModeRules.Resource(tenant, command.EmployeeId), cancellationToken).ConfigureAwait(false))
        {
            return WorkModeRules.Busy();
        }

        var last = await context.WorkModeAssignments.Where(row => row.EmployeeId == command.EmployeeId).OrderByDescending(static row => row.ValidFrom)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (last is not null && validFrom <= last.ValidFrom)
        {
            return WorkModeRules.StartConflict();
        }

        var now = timeProvider.GetUtcNow();
        List<AuditChange> changes = [];
        if (last is not null)
        {
            last.ValidTo = validFrom;
            last.UpdatedAtUtc = now.UtcDateTime;
            last.UpdatedByUserId = command.Author;
            changes.AddRange(SchedulingAudit.WorkModeAssignment.Row(context.Entry(last), WorkModeRules.PreviousField(last)));
        }

        var assignment = new WorkModeAssignment
        {
            Id = Guid.CreateVersion7(now),
            EmployeeId = command.EmployeeId,
            WorkMode = draft.WorkMode!,
            HybridPatternId = draft.HybridPatternId,
            TeleworkAgreementRef = draft.TeleworkAgreementRef?.Trim(),
            ValidFrom = validFrom,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.WorkModeAssignments.Add(assignment);
        changes.InsertRange(0, SchedulingAudit.WorkModeAssignment.Changes(context.Entry(assignment)));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return WorkModeRules.Busy();
        }

        await audit.RecordAsync(SchedulingAudit.Actions.WorkModeAssigned, SchedulingAudit.Entities.WorkModeAssignment, assignment.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return WorkModeRules.View(assignment);
    }
}

/// <summary>
/// The base modes of a worker of the scope by first day and id. A worker without any is on site (SUPUESTO, the PREGUNTA of BLK-F1-004 §1): the list is
/// empty and the effective mode of a day (part 4e-2) says <c>OnSite</c>.
/// </summary>
internal sealed class ListWorkModeAssignmentsHandler(SchedulingDbContext context, IOrganizationQueries organization, IEmployeeScopeFilter scopeFilter)
    : IQueryHandler<ListWorkModeAssignmentsQuery, WorkModeAssignmentPage>
{
    /// <summary>The filters of the list, as its cursor keeps them: the worker is one of them, so a cursor of another worker is refused.</summary>
    public static string Filters(ListWorkModeAssignmentsQuery query) =>
        "employeeId=" + query.EmployeeId.ToString("N") + (query.ActiveOn is { } day ? "&activeOn=" + day : "");

    public async Task<Result<WorkModeAssignmentPage>> Handle(ListWorkModeAssignmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await WorkModeRules.EmployeeErrorAsync(organization, scopeFilter, query.Scope, query.EmployeeId, cancellationToken).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        var rows = context.WorkModeAssignments.AsNoTracking().Where(row => row.EmployeeId == query.EmployeeId);
        if (query.ActiveOn is not null)
        {
            var day = ScheduleRules.Date(query.ActiveOn)!.Value.ToDateOnly();
            rows = rows.Where(row => row.ValidFrom <= day && (row.ValidTo == null || row.ValidTo > day));
        }

        var filters = Filters(query);
        if (WorkModeRules.Cursor(query.Cursor, filters) is { } after)
        {
            var (afterFrom, afterId) = after;
            rows = rows.Where(row => row.ValidFrom > afterFrom || (row.ValidFrom == afterFrom && row.Id > afterId));
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var page = await rows.OrderBy(static row => row.ValidFrom).ThenBy(static row => row.Id).Take(limit + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit
            ? new NameCursor(ScheduleRules.Text(LocalDate.FromDateOnly(items[^1].ValidFrom)), items[^1].Id).Encode(filters)
            : null;
        return new WorkModeAssignmentPage([.. items.Select(WorkModeRules.View)], next);
    }
}
