using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Scheduling.Auditing;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Rotations;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Scheduling.Assignments.AssignmentVocabulary;

namespace Jornada.Modules.Scheduling.Assignments;

/// <summary>A template, or a rotation with one of its crews, assigned to a level of the organization from a date (RF-TUR-010).</summary>
/// <param name="Author">Who assigns it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="Draft">The assignment.</param>
internal sealed record CreateScheduleAssignmentCommand(UserId Author, EmployeeScope Scope, ScheduleAssignmentDraft Draft) : ICommand<ScheduleAssignmentView>;

/// <summary>Ends an assignment from a date, or brings its end forward.</summary>
/// <param name="Author">Who ends it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Policy.Manage</c>.</param>
/// <param name="ScheduleAssignmentId">The assignment.</param>
/// <param name="End">The first day it no longer covers.</param>
internal sealed record EndScheduleAssignmentCommand(UserId Author, EmployeeScope Scope, Guid ScheduleAssignmentId, ScheduleAssignmentEnd End)
    : ICommand<ScheduleAssignmentView>;

/// <summary>One assignment.</summary>
/// <param name="ScheduleAssignmentId">The assignment.</param>
internal sealed record GetScheduleAssignmentQuery(Guid ScheduleAssignmentId) : IQuery<ScheduleAssignmentView>;

/// <summary>The assignments of the tenant by first day, by pages of a cursor.</summary>
/// <param name="TargetType">Only those of this level.</param>
/// <param name="TargetId">Only those of this worker, group of policies, team, work site or employer.</param>
/// <param name="WorkScheduleId">Only those of this template.</param>
/// <param name="ActiveOn">Only those that cover this day (<c>yyyy-MM-dd</c>).</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
/// <param name="ShiftRotationId">Only those of this rotation.</param>
internal sealed record ListScheduleAssignmentsQuery(
    string? TargetType, Guid? TargetId, Guid? WorkScheduleId, string? ActiveOn, int? Limit, string? Cursor, Guid? ShiftRotationId = null)
    : IQuery<ScheduleAssignmentPage>;

/// <summary>The shape of an assignment, its target and its overlaps; never the values in the messages.</summary>
internal static class AssignmentRules
{
    private const string DateFormat = "va en formato AAAA-MM-DD, entre 1900 y 9998";

    public static List<Error> Errors(ScheduleAssignmentDraft? draft)
    {
        if (draft is null)
        {
            return [Invalid("body", "Falta la asignación: el nivel, la plantilla o la rotación, y desde cuándo.")];
        }

        List<Error> errors = [];
        if (draft.TargetType is null)
        {
            errors.Add(Invalid("targetType", "Falta el nivel: Employee, PolicyGroup, Team, WorkSite, Employer o Tenant."));
        }
        else
        {
            TargetErrors(errors, draft.TargetType, draft.TargetId, targetRequired: true);
        }

        ScheduleErrors(errors, draft);

        var validFrom = ScheduleRules.Date(draft.ValidFrom);
        if (validFrom is null)
        {
            errors.Add(Invalid("validFrom", $"La fecha de inicio {DateFormat}."));
        }

        if (draft.ValidTo is not null)
        {
            if (ScheduleRules.Date(draft.ValidTo) is not { } validTo)
            {
                errors.Add(Invalid("validTo", $"La fecha de fin {DateFormat}."));
            }
            else if (validFrom is not null && validTo <= validFrom)
            {
                errors.Add(Invalid("validTo", "La fecha de fin es posterior a la de inicio: es el primer día que la asignación ya no cubre."));
            }
        }

        return errors;
    }

    public static List<Error> Errors(ScheduleAssignmentEnd? end) =>
        end is null ? [Invalid("body", "Falta la fecha de fin de la asignación.")]
        : ScheduleRules.Date(end.ValidTo) is null ? [Invalid("validTo", $"La fecha de fin {DateFormat}.")]
        : [];

    public static List<Error> Errors(ListScheduleAssignmentsQuery query)
    {
        List<Error> errors = [];
        if (query.TargetType is not null)
        {
            TargetErrors(errors, query.TargetType, query.TargetId, targetRequired: false);
        }

        if (query.ActiveOn is not null && ScheduleRules.Date(query.ActiveOn) is null)
        {
            errors.Add(Invalid("activeOn", $"La fecha {DateFormat}."));
        }

        if (query.Limit is < NameCursor.MinLimit or > NameCursor.MaxLimit)
        {
            errors.Add(Invalid("limit", "El tamaño de la página debe estar entre 1 y 200."));
        }

        if (query.Cursor is not null && Cursor(query.Cursor, ListScheduleAssignmentsHandler.Filters(query)) is null)
        {
            errors.Add(Invalid("cursor", "El cursor no es válido o es de una consulta con otros filtros."));
        }

        return errors;
    }

    /// <summary>The first day and the id of the last assignment of the previous page, or null when the cursor is not one of this list.</summary>
    public static (DateOnly ValidFrom, Guid Id)? Cursor(string? cursor, string filters) =>
        NameCursor.Decode(cursor, filters) is { } after && ScheduleRules.Date(after.Name) is { } validFrom ? (validFrom.ToDateOnly(), after.Id) : null;

    public static Error Invalid(string field, string message) => Error.InvalidField(field, ErrorCodes.ValidationFailed, message);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "La asignación de horario no existe.");

    /// <summary>
    /// What a draft assigns (06 <c>CK_ScheduleAssignment_Schedule</c>: exactly one of a template and a rotation): a template, or a rotation with the code of
    /// one of its crews. <c>SUPUESTO</c> of BLK-F2-003 part 3e: an assignment of a rotation always names a crew, because 06 gives the assignment no offset
    /// of its own; a worker with an offset of their own follows a crew of one (RF-TUR-003: "desfase por trabajador o cuadrilla").
    /// </summary>
    private static void ScheduleErrors(List<Error> errors, ScheduleAssignmentDraft draft)
    {
        var template = draft.WorkScheduleId is not null;
        var rotation = draft.ShiftRotationId is not null;
        if (template && rotation)
        {
            errors.Add(Invalid("shiftRotationId", "Una asignación lleva una plantilla o una rotación, no las dos."));
        }
        else if (!template && !rotation)
        {
            errors.Add(Invalid("workScheduleId", "Falta la plantilla de horario o la rotación."));
        }

        if (draft.WorkScheduleId == Guid.Empty)
        {
            errors.Add(Invalid("workScheduleId", "Falta la plantilla de horario."));
        }

        if (draft.ShiftRotationId == Guid.Empty)
        {
            errors.Add(Invalid("shiftRotationId", "Falta la rotación."));
        }

        if (rotation && (draft.CrewCode is null || !RotationRules.CrewCode().IsMatch(draft.CrewCode)))
        {
            errors.Add(Invalid("crewCode", "Falta la cuadrilla de la rotación: su clave, de 1 a 16 mayúsculas, dígitos o _."));
        }
        else if (!rotation && draft.CrewCode is not null)
        {
            errors.Add(Invalid("crewCode", "La cuadrilla va solo con una rotación."));
        }
    }

    /// <summary>
    /// The 403 of a caller whose scope is smaller than the tenant. SUPUESTO: as with the templates (part 4b), only a scope over the whole tenant assigns
    /// a schedule or ends an assignment; a scoped human resources reads them.
    /// </summary>
    public static Error OutOfScope() =>
        Error.Forbidden(ErrorCodes.Forbidden, "Solo un alcance sobre toda la organización asigna horarios o termina asignaciones: puedes consultarlas.");

    /// <summary>The 409 of a new assignment that overlaps another one of the same level and target (RN-040 reads one per level and day).</summary>
    public static Error Overlap() => Error.Conflict(
        ScheduleAssignmentOverlap,
        "Ese nivel ya tiene una asignación de horario en esas fechas: termina la actual (POST /schedule-assignments/{id}/end) antes de asignar otra.");

    /// <summary>The 409 of a change that waited too long for another one of the same target, or that ended an assignment another change ended first.</summary>
    public static Error Busy() =>
        Error.Conflict(ScheduleAssignmentsBusy, "Otro cambio de las asignaciones de horario de ese nivel está en curso: vuelve a consultarlas e intenta de nuevo.");

    /// <summary>The 409 of an end that does not shorten the assignment: its history is never rewritten.</summary>
    public static Error EndConflict(string message) => Error.Conflict(ScheduleVocabulary.EffectiveDateConflict, message);

    /// <summary>
    /// Whether the worker, group of policies, team, work site or employer of a target is one of the tenant: null when it is, or when the level names none;
    /// otherwise 404
    /// (07 §2.4: the id of another tenant does not exist here, through the row-level security of <c>org</c>).
    /// </summary>
    public static async Task<Error?> TargetErrorAsync(IOrganizationQueries organization, string targetType, Guid? targetId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        if (targetId is not { } id || targetType is Tenant)
        {
            return null;
        }

        var exists = targetType switch
        {
            // The empty UUID names no worker, and EmployeeId.From refuses it: the same 404, never a 500.
            Employee => id != Guid.Empty && await organization.EmployeeExistsAsync(EmployeeId.From(id), cancellationToken).ConfigureAwait(false),
            PolicyGroup => await organization.PolicyGroupExistsAsync(id, cancellationToken).ConfigureAwait(false),
            Team => await organization.TeamExistsAsync(id, cancellationToken).ConfigureAwait(false),
            WorkSite => await organization.GetWorkSiteEmployersAsync(id, cancellationToken).ConfigureAwait(false) is not null,
            Employer => await organization.EmployerExistsAsync(id, cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException("The validator lets through only the levels of 06."),
        };
        return exists ? null : Error.NotFound(ErrorCodes.NotFound, Missing(targetType));
    }

    /// <summary>
    /// For a filter by id without its level: null when a worker, group of policies, team, work site or employer of the tenant has that id; otherwise 404.
    /// </summary>
    public static async Task<Error?> AnyTargetErrorAsync(IOrganizationQueries organization, Guid targetId, CancellationToken cancellationToken)
    {
        foreach (var level in new[] { Employee, PolicyGroup, Team, WorkSite, Employer })
        {
            if (await TargetErrorAsync(organization, level, targetId, cancellationToken).ConfigureAwait(false) is null)
            {
                return null;
            }
        }

        return Error.NotFound(ErrorCodes.NotFound, "El destino de la asignación no existe.");
    }

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock of the assignments of one target: two overlapping assignments of the same target
    /// could otherwise both see no other. Returns null with the lock held, or <c>ScheduleAssignmentsBusy</c> (409) when the wait ran out.
    /// </summary>
    public static async Task<Error?> LockAsync(
        SchedulingDbContext context, ITenantContext tenantContext, string targetType, Guid? targetId, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The assignments are of one tenant: a command runs with its tenant in scope.");
        return await SchedulingLocks.AcquireAsync(context, Resource(tenant, targetType, targetId), cancellationToken).ConfigureAwait(false) ? null : Busy();
    }

    /// <summary>The name of the lock of the assignments of a target: the tenant, the level and the id (<c>-</c> for the whole tenant).</summary>
    public static string Resource(TenantId tenant, string targetType, Guid? targetId) =>
        $"sched.ScheduleAssignment/{tenant.Value:N}/{targetType}/{(targetId is { } id ? id.ToString("N") : "-")}";

    /// <summary>
    /// What an assignment of a rotation needs before it is written (BLK-F2-003 part 3e): the rotation in the tenant (404 otherwise, 07 §2.4), active (400:
    /// an inactive one is not assigned again), with the crew named (400), and its warnings of RN-047 over the days from <paramref name="validFrom"/>
    /// (<c>SUPUESTO</c> 11 of the block) accepted (400 <c>ScheduleWarningsNotAccepted</c> otherwise; <see cref="RotationRules.EvaluateAsync"/>).
    /// </summary>
    public static async Task<Result<RotationEvaluation>> RotationAsync(
        SchedulingDbContext context, ILegalParameters legal, ScheduleAssignmentDraft draft, LocalDate validFrom, LocalDate today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var rotationId = draft.ShiftRotationId!.Value;
        var rotation = await context.ShiftRotations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rotationId, cancellationToken).ConfigureAwait(false);
        if (rotation is null)
        {
            return RotationRules.NotFound();
        }

        if (rotation.Status != RotationVocabulary.Active)
        {
            return Invalid("shiftRotationId", "La rotación está inactiva: asigna una activa.");
        }

        var crewCode = draft.CrewCode!;
        if (!await context.ShiftRotationCrews.AnyAsync(crew => crew.ShiftRotationId == rotationId && crew.CrewCode == crewCode, cancellationToken).ConfigureAwait(false))
        {
            return Invalid("crewCode", "La rotación no tiene esa cuadrilla: agrégala antes (PUT /shift-rotations/{id}).");
        }

        var cycle = RotationRules.Cycle(rotation);
        var versions = RotationRules.Definitions(await RotationRules.VersionsAsync(context, cycle.Positions, cancellationToken).ConfigureAwait(false));
        var evaluation = await RotationRules.EvaluateAsync(legal, cycle, versions, validFrom, today, ScheduleRules.CatalogueGap("validFrom"), cancellationToken)
            .ConfigureAwait(false);
        if (evaluation.IsFailure)
        {
            return evaluation.Error!;
        }

        return evaluation.Value.Warnings.Count > 0 && draft.AcceptWarnings != true ? ScheduleRules.WarningsNotAccepted(evaluation.Value.Warnings) : evaluation;
    }

    /// <summary>The event of a change of an assignment from <paramref name="from"/>, the first day whose schedule may change.</summary>
    public static ScheduleAssignmentChangedV1 Changed(ScheduleAssignment assignment, DateOnly from) =>
        new(assignment.Id, LocalDate.FromDateOnly(from), Enum.Parse<ScheduleAssignmentTarget>(assignment.TargetType), assignment.TargetId);

    public static ScheduleAssignmentView View(ScheduleAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        return new ScheduleAssignmentView(
            assignment.Id,
            assignment.TargetType,
            assignment.TargetId,
            assignment.WorkScheduleId,
            assignment.ShiftRotationId,
            assignment.CrewCode,
            ScheduleRules.Text(LocalDate.FromDateOnly(assignment.ValidFrom)),
            assignment.ValidTo is { } validTo ? ScheduleRules.Text(LocalDate.FromDateOnly(validTo)) : null);
    }

    private static void TargetErrors(List<Error> errors, string targetType, Guid? targetId, bool targetRequired)
    {
        if (!TargetTypes.Contains(targetType, StringComparer.Ordinal))
        {
            errors.Add(Invalid("targetType", "El nivel es Employee, PolicyGroup, Team, WorkSite, Employer o Tenant."));
        }
        else if (targetType == Tenant && targetId is not null)
        {
            errors.Add(Invalid("targetId", "Una asignación de toda la organización no lleva destino."));
        }
        else if (targetRequired && targetType != Tenant && (targetId is null || targetId == Guid.Empty))
        {
            errors.Add(Invalid("targetId", $"Falta {Whom(targetType)}."));
        }
    }

    private static string Whom(string targetType) => targetType switch
    {
        Employee => "el trabajador",
        PolicyGroup => "el grupo de políticas",
        Team => "el equipo",
        WorkSite => "el centro de trabajo",
        _ => "la razón social",
    };

    private static string Missing(string targetType) => targetType switch
    {
        Employee => "El trabajador no existe.",
        PolicyGroup => "El grupo de políticas no existe.",
        Team => "El equipo no existe.",
        WorkSite => "El centro de trabajo no existe.",
        _ => "La razón social no existe.",
    };
}

internal sealed class CreateScheduleAssignmentValidator : IValidator<CreateScheduleAssignmentCommand>
{
    public IReadOnlyList<Error> Validate(CreateScheduleAssignmentCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return AssignmentRules.Errors(instance.Draft);
    }
}

internal sealed class EndScheduleAssignmentValidator : IValidator<EndScheduleAssignmentCommand>
{
    public IReadOnlyList<Error> Validate(EndScheduleAssignmentCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return AssignmentRules.Errors(instance.End);
    }
}

internal sealed class ListScheduleAssignmentsValidator : IValidator<ListScheduleAssignmentsQuery>
{
    public IReadOnlyList<Error> Validate(ListScheduleAssignmentsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return AssignmentRules.Errors(instance);
    }
}

/// <summary>
/// Writes an assignment after checking its target and its template or rotation, and that no other assignment of the same level and target overlaps it
/// (under the lock of that target, so two at once do not both pass); publishes <see cref="ScheduleAssignmentChangedV1"/> in the same transaction and
/// audits it. An assignment of a rotation is evaluated against RN-047 from its first day (<see cref="AssignmentRules.RotationAsync"/>), and its audit
/// entry keeps that validation. An assignment that programs for a minor it reaches what art. 177 and 178 forbid is refused (422
/// <c>ScheduleViolatesLaw</c>, <see cref="MinorChecks.AssignmentAsync"/>, part 3i), whatever <c>acceptWarnings</c> says. SUPUESTO: the first day may be in
/// the past (RN-223 recalculates from a change of schedule); the closed periods of RF-TUR-010 CA2 and RN-224 come with the pay periods.
/// </summary>
internal sealed class CreateScheduleAssignmentHandler(
    SchedulingDbContext context,
    IOrganizationQueries organization,
    ITenantContext tenantContext,
    ILegalParameters legal,
    MinorChecks minorChecks,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IClock clock)
    : ICommandHandler<CreateScheduleAssignmentCommand, ScheduleAssignmentView>
{
    public async Task<Result<ScheduleAssignmentView>> Handle(CreateScheduleAssignmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return AssignmentRules.OutOfScope();
        }

        var draft = command.Draft;
        var targetType = draft.TargetType!;
        var targetId = draft.TargetId;
        if (await AssignmentRules.TargetErrorAsync(organization, targetType, targetId, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            return missing;
        }

        var validFrom = ScheduleRules.Date(draft.ValidFrom)!.Value.ToDateOnly();
        DateOnly? validTo = draft.ValidTo is null ? null : ScheduleRules.Date(draft.ValidTo)!.Value.ToDateOnly();
        RotationEvaluation? evaluation = null;
        if (draft.WorkScheduleId is { } scheduleId)
        {
            var schedule = await context.WorkSchedules.AsNoTracking().SingleOrDefaultAsync(row => row.Id == scheduleId, cancellationToken).ConfigureAwait(false);
            if (schedule is null)
            {
                return ScheduleRules.NotFound();
            }

            if (schedule.Status != ScheduleVocabulary.Active)
            {
                return AssignmentRules.Invalid("workScheduleId", "La plantilla de horario está inactiva: asigna una activa.");
            }

            // RN-040 reads the version of the template in force on each day: the assignment starts once the template does (its versions have no gap after).
            var templateStart = await context.WorkScheduleVersions.Where(version => version.WorkScheduleId == scheduleId)
                .MinAsync(static version => version.ValidFrom, cancellationToken)
                .ConfigureAwait(false);
            if (validFrom < templateStart)
            {
                return AssignmentRules.Invalid("validFrom", "La asignación empieza antes que la primera versión de la plantilla: elige un día en que la plantilla ya rija.");
            }
        }
        else
        {
            // A rotation names its versions, not the templates in force (SUPUESTO of part 3e), and its cycle goes on before its anchor (SUPUESTO 3): it may
            // start on any day.
            var rotation = await AssignmentRules.RotationAsync(context, legal, draft, LocalDate.FromDateOnly(validFrom), ScheduleRules.Today(clock), cancellationToken)
                .ConfigureAwait(false);
            if (rotation.IsFailure)
            {
                return rotation.Error!;
            }

            evaluation = rotation.Value;
        }

        if (await AssignmentRules.LockAsync(context, tenantContext, targetType, targetId, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var overlaps = await context.ScheduleAssignments.AnyAsync(
                row => row.TargetType == targetType && row.TargetId == targetId
                    && (validTo == null || row.ValidFrom < validTo)
                    && (row.ValidTo == null || row.ValidTo > validFrom),
                cancellationToken)
            .ConfigureAwait(false);
        if (overlaps)
        {
            return AssignmentRules.Overlap();
        }

        var now = timeProvider.GetUtcNow();
        var assignment = new ScheduleAssignment
        {
            Id = Guid.CreateVersion7(now),
            TargetType = targetType,
            TargetId = targetId,
            WorkScheduleId = draft.WorkScheduleId,
            ShiftRotationId = draft.ShiftRotationId,
            CrewCode = draft.ShiftRotationId is null ? null : draft.CrewCode,
            ValidFrom = validFrom,
            ValidTo = validTo,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.ScheduleAssignments.Add(assignment);
        var changes = SchedulingAudit.ScheduleAssignment.Changes(context.Entry(assignment));
        if (evaluation is not null)
        {
            changes.AddRange(SchedulingAudit.Validation(evaluation.From, evaluation.To, evaluation.Warnings, command.Author));
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Part 3i: written first, so that the effective schedule of each minor it reaches reads it; a refusal rolls the transaction back (05 §3.5).
        if (await minorChecks.AssignmentAsync(assignment, ScheduleRules.Today(clock), cancellationToken).ConfigureAwait(false) is { } forbidden)
        {
            return forbidden;
        }

        outbox.Add(AssignmentRules.Changed(assignment, validFrom));
        await audit.RecordAsync(SchedulingAudit.Actions.ScheduleAssignmentCreated, SchedulingAudit.Entities.ScheduleAssignment, assignment.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return AssignmentRules.View(assignment);
    }
}

/// <summary>
/// Ends an assignment, or brings its end forward: its end (<c>ValidTo</c>) is the only column of an assignment that changes (06 §5.1), so a later end or a
/// day before its first one is a conflict. Two ends at once do not both save (its <c>RowVersion</c>). Publishes <see cref="ScheduleAssignmentChangedV1"/>
/// from the new end and audits it.
/// </summary>
internal sealed class EndScheduleAssignmentHandler(SchedulingDbContext context, IOutbox outbox, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<EndScheduleAssignmentCommand, ScheduleAssignmentView>
{
    public async Task<Result<ScheduleAssignmentView>> Handle(EndScheduleAssignmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return AssignmentRules.OutOfScope();
        }

        var assignment = await context.ScheduleAssignments.SingleOrDefaultAsync(row => row.Id == command.ScheduleAssignmentId, cancellationToken).ConfigureAwait(false);
        if (assignment is null)
        {
            return AssignmentRules.NotFound();
        }

        var validTo = ScheduleRules.Date(command.End.ValidTo)!.Value.ToDateOnly();
        if (validTo <= assignment.ValidFrom)
        {
            return AssignmentRules.EndConflict("La asignación termina después de su primer día: la fecha de fin es el primer día que ya no cubre.");
        }

        if (assignment.ValidTo is { } end && validTo >= end)
        {
            return AssignmentRules.EndConflict("La asignación ya termina en esa fecha o antes: su fin solo se adelanta, el historial no se reescribe.");
        }

        assignment.ValidTo = validTo;
        assignment.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        assignment.UpdatedByUserId = command.Author;
        var changes = SchedulingAudit.ScheduleAssignment.Changes(context.Entry(assignment));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return AssignmentRules.Busy();
        }

        outbox.Add(AssignmentRules.Changed(assignment, validTo));
        await audit.RecordAsync(SchedulingAudit.Actions.ScheduleAssignmentEnded, SchedulingAudit.Entities.ScheduleAssignment, assignment.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return AssignmentRules.View(assignment);
    }
}

internal sealed class GetScheduleAssignmentHandler(SchedulingDbContext context) : IQueryHandler<GetScheduleAssignmentQuery, ScheduleAssignmentView>
{
    public async Task<Result<ScheduleAssignmentView>> Handle(GetScheduleAssignmentQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var assignment = await context.ScheduleAssignments.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.ScheduleAssignmentId, cancellationToken)
            .ConfigureAwait(false);
        return assignment is null ? AssignmentRules.NotFound() : AssignmentRules.View(assignment);
    }
}

/// <summary>
/// The assignments by first day and id. A filter by a target, a template or a rotation of another tenant answers 404 (07 §2.4), as the other lists
/// filtered by an id. SUPUESTO: whoever has <c>Policy.View</c> reads them all, as the templates: an assignment carries ids and dates only, and the schedule of each
/// worker within a scope comes with the effective schedule (part 4d-2).
/// </summary>
internal sealed class ListScheduleAssignmentsHandler(SchedulingDbContext context, IOrganizationQueries organization)
    : IQueryHandler<ListScheduleAssignmentsQuery, ScheduleAssignmentPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListScheduleAssignmentsQuery query) => string.Join(
        '&',
        new (string Name, string? Value)[]
            {
                ("targetType", query.TargetType),
                ("targetId", query.TargetId?.ToString("N")),
                ("workScheduleId", query.WorkScheduleId?.ToString("N")),
                ("shiftRotationId", query.ShiftRotationId?.ToString("N")),
                ("activeOn", query.ActiveOn),
            }
            .Where(static filter => filter.Value is not null)
            .Select(static filter => filter.Name + "=" + filter.Value));

    public async Task<Result<ScheduleAssignmentPage>> Handle(ListScheduleAssignmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = context.ScheduleAssignments.AsNoTracking();
        if (query.TargetId is { } targetId)
        {
            var missing = query.TargetType is { } level
                ? await AssignmentRules.TargetErrorAsync(organization, level, targetId, cancellationToken).ConfigureAwait(false)
                : await AssignmentRules.AnyTargetErrorAsync(organization, targetId, cancellationToken).ConfigureAwait(false);
            if (missing is not null)
            {
                return missing;
            }

            rows = rows.Where(row => row.TargetId == targetId);
        }

        if (query.TargetType is { } targetType)
        {
            rows = rows.Where(row => row.TargetType == targetType);
        }

        if (query.WorkScheduleId is { } scheduleId)
        {
            if (!await context.WorkSchedules.AnyAsync(schedule => schedule.Id == scheduleId, cancellationToken).ConfigureAwait(false))
            {
                return ScheduleRules.NotFound();
            }

            rows = rows.Where(row => row.WorkScheduleId == scheduleId);
        }

        if (query.ShiftRotationId is { } rotationId)
        {
            if (!await context.ShiftRotations.AnyAsync(rotation => rotation.Id == rotationId, cancellationToken).ConfigureAwait(false))
            {
                return RotationRules.NotFound();
            }

            rows = rows.Where(row => row.ShiftRotationId == rotationId);
        }

        if (query.ActiveOn is not null)
        {
            var day = ScheduleRules.Date(query.ActiveOn)!.Value.ToDateOnly();
            rows = rows.Where(row => row.ValidFrom <= day && (row.ValidTo == null || row.ValidTo > day));
        }

        var filters = Filters(query);
        if (AssignmentRules.Cursor(query.Cursor, filters) is { } after)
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
        return new ScheduleAssignmentPage([.. items.Select(AssignmentRules.View)], next);
    }
}
