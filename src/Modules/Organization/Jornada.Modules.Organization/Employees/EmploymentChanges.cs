using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Employees;

/// <summary>
/// Ends the labour relation in force on its last day worked (RF-ADM-015): from the next day the worker can no longer punch (CA1); their adscription and
/// their teams end with it.
/// </summary>
/// <param name="Author">Who registers it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The last day and the reason.</param>
internal sealed record TerminateEmployeeCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, TerminationDraft Draft) : ICommand<EmploymentChangeView>;

/// <summary>A new labour relation of a worker who left, with their adscription from the new hire date (RF-ADM-015, RN-100).</summary>
/// <param name="Author">Who registers it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The new relation and adscription.</param>
internal sealed record RehireEmployeeCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, RehireDraft Draft) : ICommand<EmploymentChangeView>;

/// <summary>A transfer from a day to another employer or to another work site of the same employer (RF-ADM-015 CA2, O-1).</summary>
/// <param name="Author">Who registers it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The day, the employer and the adscription.</param>
internal sealed record TransferEmployeeCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, TransferDraft Draft) : ICommand<EmploymentChangeView>;

internal sealed class TerminateEmployeeValidator : IValidator<TerminateEmployeeCommand>
{
    public IReadOnlyList<Error> Validate(TerminateEmployeeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [EmployerRules.Invalid("body", "Falta la baja: el último día laborado y el motivo.")];
        }

        List<Error> errors = [];
        if (EmployeeRules.Date(draft.TerminationDate) is null)
        {
            errors.Add(EmployerRules.Invalid("terminationDate", "El último día laborado es una fecha ISO (aaaa-mm-dd)."));
        }

        if (draft.ReasonCode is null || !TerminationReasons.Contains(draft.ReasonCode, StringComparer.Ordinal))
        {
            errors.Add(EmployerRules.Invalid("reasonCode", $"El motivo de la baja es uno de: {string.Join(", ", TerminationReasons)}."));
        }

        return errors;
    }
}

internal sealed class RehireEmployeeValidator : IValidator<RehireEmployeeCommand>
{
    public IReadOnlyList<Error> Validate(RehireEmployeeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [EmployerRules.Invalid("body", "Falta el reingreso: la relación laboral nueva y la adscripción.")];
        }

        var errors = EmployeeRules.EmploymentErrors(draft.Employment);
        errors.AddRange(EmploymentMoves.PlaceErrors(draft.Assignment));
        return errors;
    }
}

internal sealed class TransferEmployeeValidator : IValidator<TransferEmployeeCommand>
{
    public IReadOnlyList<Error> Validate(TransferEmployeeCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [EmployerRules.Invalid("body", "Falta el traslado: la fecha efectiva, la razón social y la adscripción.")];
        }

        List<Error> errors = [];
        if (EmployeeRules.Date(draft.EffectiveDate) is null)
        {
            errors.Add(EmployerRules.Invalid("effectiveDate", "La fecha efectiva es una fecha ISO (aaaa-mm-dd)."));
        }

        if (draft.EmployerId is null)
        {
            errors.Add(EmployerRules.Invalid("employerId", "Falta la razón social: la de hoy si solo cambia el centro."));
        }

        if (draft.EmployeeNumber is not null && !EmployeeNumber().IsMatch(draft.EmployeeNumber))
        {
            errors.Add(EmployerRules.Invalid("employeeNumber", "El número de empleado lleva de 1 a 32 mayúsculas, dígitos, -, _, . o /."));
        }

        if (draft.PayPeriodFrequency is not null && !PayPeriodFrequencies.Contains(draft.PayPeriodFrequency, StringComparer.Ordinal))
        {
            errors.Add(EmployerRules.Invalid("payPeriodFrequency", "La periodicidad de pago es Weekly, Biweekly14, Semimonthly o Monthly."));
        }

        errors.AddRange(EmploymentMoves.PlaceErrors(draft.Assignment));
        return errors;
    }
}

/// <summary>
/// Closes the relation in force on its last day and the adscription in force the next day, under the lock of the worker. The last day is not before the
/// hire date nor before the start of the adscription in force: a change of adscription programmed after it is never erased (history is not rewritten),
/// so human resources terminate on that day or later. The teams of the worker end with the relation, and so do their direct managers and the
/// assignments of their reports with them (D38, <see cref="ManagerTree.EndAsync"/>). Revoking the access, unlinking the devices and cancelling the future requests are the work of the
/// blocks that own them, from the relation that ended (RF-MAR-001 CA3 reads it when the worker punches).
/// </summary>
internal sealed class TerminateEmployeeHandler(
    OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, ITenantContext tenantContext, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<TerminateEmployeeCommand, EmploymentChangeView>
{
    public async Task<Result<EmploymentChangeView>> Handle(TerminateEmployeeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var employeeId = command.EmployeeId;
        if (!await EmploymentMoves.LockAsync(context, employeeId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        if (!await command.Scope.IncludesAsync(EmployeeId.From(employeeId), scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.OutOfScope();
        }

        // The termination ends the direct managers of the worker and of their reports: the chain is read and written under its lock, after the one of
        // the worker, in the same order as a change of manager.
        if (await ManagerTree.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var employment = await EmploymentMoves.LastEmploymentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (employment.TerminationDate is { } ended)
        {
            return Error.Conflict(InvalidStateTransition, $"El trabajador ya está dado de baja: su último día laborado es el {EmployeeRules.Text(ended)}.");
        }

        var last = EmployeeRules.Date(command.Draft.TerminationDate)!.Value.ToDateOnly();
        if (last < employment.HireDate)
        {
            return Error.Conflict(EffectiveDateConflict, $"La baja no va antes del ingreso ({EmployeeRules.Text(employment.HireDate)}).");
        }

        var open = await EmploymentMoves.OpenAssignmentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (last < open.ValidFrom)
        {
            return Error.Conflict(
                EffectiveDateConflict,
                $"La adscripción vigente empieza el {EmployeeRules.Text(open.ValidFrom)}, después de la baja: la baja va ese día o después.");
        }

        employment.TerminationDate = last;
        employment.TerminationReasonCode = command.Draft.ReasonCode;
        StructureWrites.Stamp(context, employment, command.Author, timeProvider);
        open.ValidTo = last.AddDays(1);
        StructureWrites.Stamp(context, open, command.Author, timeProvider);
        await EndMembershipsAsync(employeeId, last, command.Author, cancellationToken).ConfigureAwait(false);
        await ManagerTree.EndAsync(context, command.Author, timeProvider, employeeId, last, cancellationToken).ConfigureAwait(false);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // The reports of the worker lose their direct manager: each one is a change of that report.
        await changes.RecordAsync(audit, employeeId, OrganizationAudit.Actions.EmployeeTerminated, othersAction: OrganizationAudit.Actions.ManagerAssignmentEnded, cancellationToken).ConfigureAwait(false);
        return new EmploymentChangeView(EmployeeData.Employment(employment), EmployeeData.Assignment(open));
    }

    /// <summary>
    /// The teams (D38) and the groups of policies (BLK-F1-005 part 5c) of whom leaves end with their relation: every membership that reaches past the last
    /// day, open or with a programmed end after it, ends the day after the last day; one that starts after it never applied to a day of the relation, so it
    /// goes away. No membership covers a day without relation, and a rehire brings back neither the teams nor the groups.
    /// </summary>
    private async Task EndMembershipsAsync(Guid employeeId, DateOnly last, UserId author, CancellationToken cancellationToken)
    {
        var firstDayOut = last.AddDays(1);
        var teams = await context.TeamMemberships.Where(row => row.EmployeeId == employeeId && (row.ValidTo == null || row.ValidTo > firstDayOut))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var membership in teams)
        {
            if (membership.ValidFrom > last)
            {
                context.TeamMemberships.Remove(membership);
                continue;
            }

            membership.ValidTo = firstDayOut;
            StructureWrites.Stamp(context, membership, author, timeProvider);
        }

        var groups = await context.PolicyGroupMemberships.Where(row => row.EmployeeId == employeeId && (row.ValidTo == null || row.ValidTo > firstDayOut))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var membership in groups)
        {
            if (membership.ValidFrom > last)
            {
                context.PolicyGroupMemberships.Remove(membership);
                continue;
            }

            membership.ValidTo = firstDayOut;
            StructureWrites.Stamp(context, membership, author, timeProvider);
        }
    }
}

/// <summary>
/// Opens a new relation of a worker whose last one ended before the new hire date, with their adscription from that day: the same checks as a new worker
/// (the units exist, are active and in the scope, the employer operates at the work site, the number is free in the employer). The seniority is the
/// decision of human resources (RN-100): the new hire date unless they recognize an earlier day.
/// </summary>
internal sealed class RehireEmployeeHandler(
    OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IAuditTrail audit, TimeProvider timeProvider, IClock clock, IDpaStatus dpa)
    : ICommandHandler<RehireEmployeeCommand, EmploymentChangeView>
{
    public async Task<Result<EmploymentChangeView>> Handle(RehireEmployeeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await DpaGuard.RefusalAsync(dpa, cancellationToken).ConfigureAwait(false) is { } noDpa)
        {
            return noDpa;
        }

        var job = command.Draft.Employment!;
        var place = command.Draft.Assignment!;
        var employeeId = command.EmployeeId;
        var employerId = job.EmployerId!.Value;
        if (!await EmploymentMoves.LockAsync(context, employeeId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        if (await EmploymentMoves.CheckAsync(context, scopeFilter, clock, command.Scope, employeeId, employerId, staysWith: null, place, cancellationToken)
            .ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var last = await EmploymentMoves.LastEmploymentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (last.TerminationDate is not { } ended)
        {
            return Error.Conflict(InvalidStateTransition, "El trabajador tiene una relación laboral vigente: un reingreso sigue a una baja.");
        }

        var hireDate = EmployeeRules.Date(job.HireDate)!.Value.ToDateOnly();
        if (hireDate <= ended)
        {
            return Error.Conflict(EffectiveDateConflict, $"El reingreso va después del último día laborado ({EmployeeRules.Text(ended)}).");
        }

        if (await EmploymentMoves.NumberTakenAsync(context, employerId, job.EmployeeNumber!, hireDate, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NumberTaken();
        }

        var now = timeProvider.GetUtcNow();
        var employment = new Employment
        {
            Id = Guid.CreateVersion7(now),
            EmployeeId = employeeId,
            EmployerId = employerId,
            EmployeeNumber = job.EmployeeNumber!,
            HireDate = hireDate,
            SeniorityDate = EmployeeRules.Date(job.SeniorityDate)?.ToDateOnly() ?? hireDate,
            IsTrustedPosition = job.IsTrustedPosition ?? false,
            PayPeriodFrequency = job.PayPeriodFrequency!,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        var assignment = EmploymentMoves.NewAssignment(employeeId, place, hireDate, command.Author, now);
        context.Employments.Add(employment);
        context.EmployeeAssignments.Add(assignment);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (EmployeeRules.DuplicateOf(exception) is { } duplicate)
        {
            return duplicate;
        }

        await changes.RecordAsync(audit, employeeId, OrganizationAudit.Actions.EmployeeRehired, othersAction: null, cancellationToken).ConfigureAwait(false);
        return new EmploymentChangeView(EmployeeData.Employment(employment), EmployeeData.Assignment(assignment));
    }
}

/// <summary>
/// Transfers a worker from a day, under their lock. To another work site of the same employer it is a change of adscription. To another employer the
/// relation in force ends the day before (reason <c>EmployerTransfer</c>) and a new one starts that day (O-1), with the seniority of the old one only if
/// human resources say so: the days before stay under the old employer and the days from then on under the new one (RF-ADM-015 CA2).
/// </summary>
internal sealed class TransferEmployeeHandler(
    OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IAuditTrail audit, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<TransferEmployeeCommand, EmploymentChangeView>
{
    public async Task<Result<EmploymentChangeView>> Handle(TransferEmployeeCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        var place = draft.Assignment!;
        var employeeId = command.EmployeeId;
        var employerId = draft.EmployerId!.Value;
        var effective = EmployeeRules.Date(draft.EffectiveDate)!.Value.ToDateOnly();
        if (!await EmploymentMoves.LockAsync(context, employeeId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        var employment = await EmploymentMoves.LastEmploymentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (await EmploymentMoves.CheckAsync(context, scopeFilter, clock, command.Scope, employeeId, employerId, employment.EmployerId, place, cancellationToken)
            .ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (employment.TerminationDate is not null)
        {
            return Error.Conflict(
                InvalidStateTransition,
                "La relación laboral del trabajador ya terminó o tiene fecha de término: un regreso es un reingreso, no un traslado.");
        }

        if (employerId == employment.EmployerId)
        {
            if (EmploymentMoves.OnlyForAnotherEmployer(draft) is { } misplaced)
            {
                return misplaced;
            }

            var moved = await EmploymentMoves.ReassignAsync(context, timeProvider, command.Author, employment, effective, place, cancellationToken)
                .ConfigureAwait(false);
            if (moved.IsFailure)
            {
                return moved.Error!;
            }

            var reassigned = new WorkerChanges();
            await reassigned.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await reassigned.RecordAsync(audit, employeeId, OrganizationAudit.Actions.EmployeeTransferred, othersAction: null, cancellationToken).ConfigureAwait(false);
            return new EmploymentChangeView(EmployeeData.Employment(employment), EmployeeData.Assignment(moved.Value));
        }

        if (draft.KeepSeniority is not { } keepSeniority)
        {
            return EmployerRules.Invalid(
                "keepSeniority",
                "Al cambiar de razón social, di si la relación nueva conserva la antigüedad de la actual (true) o empieza en la fecha efectiva (false).");
        }

        var open = await EmploymentMoves.OpenAssignmentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (effective <= open.ValidFrom)
        {
            return Error.Conflict(
                EffectiveDateConflict,
                $"La fecha efectiva va después del inicio de la adscripción vigente ({EmployeeRules.Text(open.ValidFrom)}): el historial no se reescribe.");
        }

        var number = draft.EmployeeNumber ?? employment.EmployeeNumber;
        if (await EmploymentMoves.NumberTakenAsync(context, employerId, number, effective, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NumberTaken();
        }

        // The relation and the adscription in force close first, in their own statements of the transaction of the command: the filtered unique keys
        // (one open relation and one open adscription per worker) never see two open rows.
        employment.TerminationDate = effective.AddDays(-1);
        employment.TerminationReasonCode = EmployerTransfer;
        StructureWrites.Stamp(context, employment, command.Author, timeProvider);
        open.ValidTo = effective;
        StructureWrites.Stamp(context, open, command.Author, timeProvider);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var next = new Employment
        {
            Id = Guid.CreateVersion7(now),
            EmployeeId = employeeId,
            EmployerId = employerId,
            EmployeeNumber = number,
            HireDate = effective,
            SeniorityDate = keepSeniority ? employment.SeniorityDate : effective,
            IsTrustedPosition = draft.IsTrustedPosition ?? employment.IsTrustedPosition,
            PayPeriodFrequency = draft.PayPeriodFrequency ?? employment.PayPeriodFrequency,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        var assignment = EmploymentMoves.NewAssignment(employeeId, place, effective, command.Author, now);
        context.Employments.Add(next);
        context.EmployeeAssignments.Add(assignment);
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (EmployeeRules.DuplicateOf(exception) is { } duplicate)
        {
            return duplicate;
        }

        await changes.RecordAsync(audit, employeeId, OrganizationAudit.Actions.EmployeeTransferred, othersAction: null, cancellationToken).ConfigureAwait(false);
        return new EmploymentChangeView(EmployeeData.Employment(next), EmployeeData.Assignment(assignment));
    }
}

/// <summary>What the changes of a labour relation and of an adscription share: the lock of the worker, the last relation, the checks and the new rows.</summary>
internal static class EmploymentMoves
{
    /// <summary>The errors of the adscription of a rehire or a transfer, under <c>assignment.</c>.</summary>
    public static List<Error> PlaceErrors(AssignmentDraft? place) =>
        place is null
            ? [EmployerRules.Invalid("assignment", "Falta la adscripción: el centro de trabajo, y el área y el puesto si los hay.")]
            : EmployeeRules.AssignmentErrors("assignment.", place.WorkSiteId, place.Position);

    /// <summary>
    /// Takes the lock of the worker until the end of the transaction of the command (06 §1.4): another change of the same worker waits and then reads this
    /// one, so two changes at once never leave two open relations or adscriptions. False when the worker does not exist.
    /// </summary>
    public static async Task<bool> LockAsync(OrganizationDbContext context, Guid employeeId, CancellationToken cancellationToken)
    {
        var locked = await context.Employees
            .FromSql($"SELECT * FROM [org].[Employee] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {employeeId}")
            .AsNoTracking()
            .Select(static row => row.Id)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return locked != Guid.Empty;
    }

    /// <summary>The last labour relation of a worker (by hire date), tracked.</summary>
    public static async Task<Employment> LastEmploymentAsync(OrganizationDbContext context, Guid employeeId, CancellationToken cancellationToken) =>
        await context.Employments.Where(row => row.EmployeeId == employeeId).OrderByDescending(static row => row.HireDate)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException("A worker without a labour relation: a worker is registered with one.");

    /// <summary>The adscription without end of a worker whose relation is in force, tracked.</summary>
    public static async Task<EmployeeAssignment> OpenAssignmentAsync(OrganizationDbContext context, Guid employeeId, CancellationToken cancellationToken) =>
        await context.EmployeeAssignments.SingleOrDefaultAsync(row => row.EmployeeId == employeeId && row.ValidTo == null, cancellationToken)
            .ConfigureAwait(false)
        ?? throw new InvalidOperationException("A labour relation in force without an adscription in force: a change of adscription always opens another.");

    /// <summary>
    /// Whether the number is taken in the employer for a relation that starts on <paramref name="from"/> (RF-ADM-006 CA2; the kiosk identifies by it,
    /// 07 §4.2): another relation of the employer with that number is in force on that day or after it. A relation without a last day holds it, and
    /// so does one whose last day is on or after <paramref name="from"/>: a termination programmed for a later day, or a transfer that has not taken
    /// effect yet, keeps the number until that day. The filtered unique key of the open relations (06) is the second barrier of the first case.
    /// </summary>
    public static Task<bool> NumberTakenAsync(OrganizationDbContext context, Guid employerId, string number, DateOnly from, CancellationToken cancellationToken) =>
        context.Employments.AnyAsync(
            row => row.EmployerId == employerId && row.EmployeeNumber == number && (row.TerminationDate == null || row.TerminationDate >= from),
            cancellationToken);

    /// <summary>
    /// The checks of a rehire or a transfer before its dates: the employer exists (404), the caller reaches the worker and the new units (403), the units
    /// exist and are active and the employer operates at the work site (404 or 409, <see cref="EmployeeRules.CheckUnitsAsync"/>), and the employer is
    /// active (409) when the worker enters it: a move within the employer of <paramref name="staysWith"/> is a change of adscription, which an
    /// inactive employer allows as <c>POST /assignments</c> does. Null when they pass.
    /// </summary>
    public static async Task<Error?> CheckAsync(
        OrganizationDbContext context,
        IEmployeeScopeFilter scopeFilter,
        IClock clock,
        EmployeeScope scope,
        Guid employeeId,
        Guid employerId,
        Guid? staysWith,
        AssignmentDraft place,
        CancellationToken cancellationToken)
    {
        var employerStatus = await context.Employers.AsNoTracking().Where(row => row.Id == employerId).Select(static row => row.Status)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (employerStatus is null)
        {
            return EmployerRules.NotFound();
        }

        var workSiteId = place.WorkSiteId!.Value;
        if (!await scope.IncludesAsync(EmployeeId.From(employeeId), scopeFilter, cancellationToken).ConfigureAwait(false)
            || !await EmployeeRules.ReachesAsync(context, scope, employerId, workSiteId, place.DepartmentId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.OutOfScope();
        }

        if (await EmployeeRules.CheckUnitsAsync(context, clock, employerId, workSiteId, place.DepartmentId, cancellationToken).ConfigureAwait(false) is { } unusable)
        {
            return unusable;
        }

        return employerStatus == StructureVocabulary.Active || employerId == staysWith
            ? null
            : Error.Conflict(StructureVocabulary.ReferenceInactive, "La razón social está inactiva: nadie nuevo entra a trabajar en ella.");
    }

    /// <summary>The members of a transfer that only a change of employer takes: with the same employer they would be ignored, so they are refused.</summary>
    public static Error? OnlyForAnotherEmployer(TransferDraft draft)
    {
        var field = draft.EmployeeNumber is not null ? "employeeNumber"
            : draft.KeepSeniority is not null ? "keepSeniority"
            : draft.PayPeriodFrequency is not null ? "payPeriodFrequency"
            : draft.IsTrustedPosition is not null ? "isTrustedPosition"
            : null;
        return field is null
            ? null
            : EmployerRules.Invalid(field, "Con la misma razón social solo cambia la adscripción: el número, la antigüedad y la nómina siguen como están.");
    }

    /// <summary>
    /// Closes the adscription in force the day before <paramref name="validFrom"/> and opens another with every value of <paramref name="place"/>. The day
    /// comes after the start of the adscription in force and inside the relation: history is never rewritten. The caller checked the units and holds the
    /// lock of the worker.
    /// </summary>
    public static async Task<Result<EmployeeAssignment>> ReassignAsync(
        OrganizationDbContext context,
        TimeProvider timeProvider,
        UserId author,
        Employment employment,
        DateOnly validFrom,
        AssignmentDraft place,
        CancellationToken cancellationToken)
    {
        if (validFrom < employment.HireDate || (employment.TerminationDate is { } last && validFrom > last))
        {
            return Error.Conflict(EffectiveDateConflict, "La fecha efectiva queda fuera de la relación laboral vigente del trabajador.");
        }

        var open = await context.EmployeeAssignments.SingleOrDefaultAsync(row => row.EmployeeId == employment.EmployeeId && row.ValidTo == null, cancellationToken)
            .ConfigureAwait(false);
        if (open is null)
        {
            return Error.Conflict(EffectiveDateConflict, "El trabajador no tiene una adscripción vigente que cambiar.");
        }

        if (validFrom <= open.ValidFrom)
        {
            return Error.Conflict(
                EffectiveDateConflict,
                $"La fecha efectiva va después del inicio de la adscripción vigente ({EmployeeRules.Text(open.ValidFrom)}): el historial no se reescribe.");
        }

        open.ValidTo = validFrom;
        StructureWrites.Stamp(context, open, author, timeProvider);
        var assignment = NewAssignment(employment.EmployeeId, place, validFrom, author, timeProvider.GetUtcNow());
        context.EmployeeAssignments.Add(assignment);
        return assignment;
    }

    /// <summary>A new adscription from a day, without end.</summary>
    public static EmployeeAssignment NewAssignment(Guid employeeId, AssignmentDraft place, DateOnly validFrom, UserId author, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        EmployeeId = employeeId,
        WorkSiteId = place.WorkSiteId!.Value,
        DepartmentId = place.DepartmentId,
        Position = place.Position,
        ValidFrom = validFrom,
        CreatedAtUtc = now.UtcDateTime,
        CreatedByUserId = author,
    };
}

/// <summary>
/// The <c>status</c> of the list of workers in SQL: <c>Terminated</c> when the last adscription of the worker ended before today at its work site (only a
/// termination leaves the last one closed), <c>Active</c> otherwise. Today depends on the zone of each work site, so the work sites of the tenant are
/// grouped by their today: at any instant the zones of the Earth (UTC−12 to UTC+14) span three dates at most.
/// </summary>
internal static class EmployeeStatusFilter
{
    public static async Task<IQueryable<Employee>> ApplyAsync(
        OrganizationDbContext context, IClock clock, IQueryable<Employee> employees, bool terminated, CancellationToken cancellationToken)
    {
        var sites = await context.WorkSites.AsNoTracking().Select(static site => new { site.Id, site.TimeZone }).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var now = new EmployeeData.FixedClock(clock.GetCurrentInstant());
        var todays = sites.Select(site => (site.Id, Today: WorkSiteRules.Today(now, site.TimeZone).ToDateOnly())).ToList();
        var days = todays.Select(static row => row.Today).Distinct().Order().ToList();
        if (days.Count > 3)
        {
            throw new InvalidOperationException("More than three dates at one instant: the zones of the Earth span 26 hours.");
        }

        // A site whose today is d_i ends a worker whose last adscription ends on or before d_i; d_1 needs no site (every today is on or after it).
        var first = days.Count > 0 ? days[0] : DateOnly.MinValue;
        var second = days.Count > 1 ? days[1] : first;
        var third = days.Count > 2 ? days[2] : second;
        List<Guid> fromSecond = days.Count > 1 ? [.. todays.Where(row => row.Today >= second).Select(static row => row.Id)] : [];
        List<Guid> fromThird = days.Count > 2 ? [.. todays.Where(row => row.Today >= third).Select(static row => row.Id)] : [];
        var ended = context.EmployeeAssignments.Where(assignment =>
            assignment.ValidTo != null
            && !context.EmployeeAssignments.Any(later => later.EmployeeId == assignment.EmployeeId && later.ValidFrom > assignment.ValidFrom)
            && (assignment.ValidTo <= first
                || (assignment.ValidTo <= second && fromSecond.Contains(assignment.WorkSiteId))
                || (assignment.ValidTo <= third && fromThird.Contains(assignment.WorkSiteId))));
        return terminated
            ? employees.Where(employee => ended.Any(assignment => assignment.EmployeeId == employee.Id))
            : employees.Where(employee => !ended.Any(assignment => assignment.EmployeeId == employee.Id));
    }
}
