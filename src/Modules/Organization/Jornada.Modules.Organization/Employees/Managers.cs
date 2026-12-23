using System.Data;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Employees;

/// <summary>
/// A worker changes direct manager from a day (RF-ADM-009, O-5, D38): the assignment in force ends the day before and another opens. A worker has one
/// direct manager at a time, with history, and the chain never closes a cycle.
/// </summary>
/// <param name="Author">Who registers it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The manager and the first day under them.</param>
internal sealed record AssignManagerCommand(UserId Author, EmployeeScope Scope, Guid EmployeeId, ManagerDraft Draft) : ICommand<ManagerAssignmentView>;

/// <summary>The direct managers of a worker of the scope, by their first day.</summary>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="EmployeeId">The worker.</param>
internal sealed record ListManagersQuery(EmployeeScope Scope, Guid EmployeeId) : IQuery<ManagerHistory>;

internal sealed class AssignManagerValidator : IValidator<AssignManagerCommand>
{
    public IReadOnlyList<Error> Validate(AssignManagerCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [EmployerRules.Invalid("body", "Falta la asignación: el jefe directo y el primer día con él.")];
        }

        List<Error> errors = [];
        if (draft.ManagerEmployeeId is null)
        {
            errors.Add(EmployerRules.Invalid("managerEmployeeId", "Falta el jefe directo."));
        }

        if (EmployeeRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(EmployerRules.Invalid("validFrom", "El primer día con el jefe es una fecha ISO (aaaa-mm-dd)."));
        }

        return errors;
    }
}

/// <summary>
/// Gives a worker a new direct manager from a day, under the lock of the worker and then the lock of the chain of the tenant (06 §1.4): both workers
/// exist (404) and are in the scope of the caller (403); neither has a termination (409); the day is today or before at the work site of the worker, the
/// two work without interruption since then, and it comes after the start of the assignment in force, which it closes (409: history is never
/// rewritten); the manager is not the one in force (409) and is not the worker nor below them in the chain (422 <c>ManagerCycleDetected</c>). The change
/// publishes <see cref="ManagerChangedV1"/> in its transaction, so Requests moves the pending steps of the worker (RN-205); a refused one publishes nothing.
/// </summary>
internal sealed class AssignManagerHandler(
    OrganizationDbContext context,
    IEmployeeScopeFilter scopeFilter,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IClock clock)
    : ICommandHandler<AssignManagerCommand, ManagerAssignmentView>
{
    public async Task<Result<ManagerAssignmentView>> Handle(AssignManagerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var employeeId = command.EmployeeId;
        var managerId = command.Draft.ManagerEmployeeId!.Value;
        var validFrom = EmployeeRules.Date(command.Draft.ValidFrom)!.Value.ToDateOnly();
        if (!await EmploymentMoves.LockAsync(context, employeeId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        if (!await command.Scope.IncludesAsync(EmployeeId.From(employeeId), scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.OutOfScope();
        }

        // Every read of the chain and of the assignments happens under the lock: a termination of the manager or of the worker, or another change of
        // the chain, commits before it or waits for it.
        if (await ManagerTree.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var manager = await context.Employments.AsNoTracking().Where(row => row.EmployeeId == managerId).OrderByDescending(static row => row.HireDate)
            .Select(static row => new { row.TerminationDate }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (manager is null)
        {
            return Error.NotFound(ErrorCodes.NotFound, "El jefe directo no existe.");
        }

        if (!await command.Scope.IncludesAsync(EmployeeId.From(managerId), scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return Error.Forbidden(ErrorCodes.Forbidden, "El jefe directo está fuera de tu alcance.");
        }

        if (managerId == employeeId)
        {
            return ManagerTree.Cycle("Nadie es su propio jefe directo.");
        }

        var employment = await EmploymentMoves.LastEmploymentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (employment.TerminationDate is { } ended)
        {
            return Error.Conflict(
                InvalidStateTransition, $"El trabajador está dado de baja (su último día laborado es el {EmployeeRules.Text(ended)}): no cambia de jefe.");
        }

        if (manager.TerminationDate is { } left)
        {
            return Error.Conflict(InvalidStateTransition, $"El jefe está dado de baja (su último día laborado es el {EmployeeRules.Text(left)}).");
        }

        var place = await EmploymentMoves.OpenAssignmentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        var today = (await EmployeeRules.TodayAtAsync(context, clock, place.WorkSiteId, cancellationToken).ConfigureAwait(false)).ToDateOnly();
        if (await DateRefusalAsync(employeeId, managerId, validFrom, today, cancellationToken).ConfigureAwait(false) is { } date)
        {
            return date;
        }

        var history = await context.ManagerAssignments.Where(row => row.EmployeeId == employeeId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var open = history.Find(static row => row.ValidTo is null);
        if (open?.ManagerEmployeeId == managerId)
        {
            return Error.Conflict(InvalidStateTransition, $"Ya es su jefe directo desde el {EmployeeRules.Text(open.ValidFrom)}.");
        }

        // The current assignment: the open one, or the one that ends after today because the termination of its manager takes effect on a later day
        // (ManagerTree.EndAsync). That one already left the closure, and the worker must be able to get another manager before that day: a change
        // trims it like the open one. Every other row ended today or before (a change is never for a later day), so a date it refuses can be used.
        var current = open ?? history.Where(row => row.ValidTo > today).MaxBy(static row => row.ValidFrom);
        if (current is not null && validFrom <= current.ValidFrom)
        {
            return Error.Conflict(
                EffectiveDateConflict,
                $"El jefe vigente lo es desde el {EmployeeRules.Text(current.ValidFrom)}: el cambio va el {EmployeeRules.Text(current.ValidFrom.AddDays(1))} o después.");
        }

        if (history.Where(row => row != current && row.ValidTo > validFrom).Select(static row => row.ValidTo!.Value).DefaultIfEmpty().Max() is var until
            && until > validFrom)
        {
            return Error.Conflict(
                EffectiveDateConflict, $"El trabajador tuvo otro jefe hasta el {EmployeeRules.Text(until.AddDays(-1))}: el nuevo empieza el {EmployeeRules.Text(until)} o después.");
        }

        if (await ManagerTree.ClosesCycleAsync(context, employeeId, managerId, validFrom, cancellationToken).ConfigureAwait(false))
        {
            return ManagerTree.Cycle("El jefe propuesto depende del trabajador en la cadena de jefes desde esa fecha: la asignación cerraría un ciclo.");
        }

        if (current is not null)
        {
            current.ValidTo = validFrom;
            StructureWrites.Stamp(context, current, command.Author, timeProvider);
            await ManagerTree.DetachAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        }

        var now = timeProvider.GetUtcNow();
        var assignment = new ManagerAssignment
        {
            Id = Guid.CreateVersion7(now),
            EmployeeId = employeeId,
            ManagerEmployeeId = managerId,
            ValidFrom = validFrom,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.ManagerAssignments.Add(assignment);
        await ManagerTree.AttachAsync(context, employeeId, managerId, cancellationToken).ConfigureAwait(false);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            // The locks serialize the changes of the chain; the filtered unique key of the open rows is the second barrier.
            return Error.Conflict(InvalidStateTransition, "El trabajador ya tiene un jefe directo vigente.");
        }

        outbox.Add(new ManagerChangedV1(EmployeeId.From(employeeId), LocalDate.FromDateOnly(validFrom), [ManagerAssignmentField.ManagerEmployeeId]));
        await changes.RecordAsync(audit, employeeId, OrganizationAudit.Actions.ManagerAssigned, othersAction: null, cancellationToken).ConfigureAwait(false);

        var name = await context.Employees.AsNoTracking().Where(row => row.Id == managerId).Select(static row => row.DisplayName)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        return ManagerTree.View(assignment, name);
    }

    // The day of the change: today or before at the work site of the worker (SUPUESTO: the closure holds the open assignments, so a change for a later
    // day would give the new manager the worker before their day; a programmed change waits for a job that applies it), and a day both work.
    private async Task<Error?> DateRefusalAsync(Guid employeeId, Guid managerId, DateOnly validFrom, DateOnly today, CancellationToken cancellationToken)
    {
        if (validFrom > today)
        {
            return Error.Conflict(
                EffectiveDateConflict, $"Un cambio de jefe va hoy ({EmployeeRules.Text(today)}) o antes: uno programado se registra el día que empieza.");
        }

        var since = await TeamMembers.WorkingSinceAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (validFrom < since)
        {
            return Error.Conflict(
                EffectiveDateConflict, $"El trabajador trabaja sin interrupción desde el {EmployeeRules.Text(since)}: el jefe empieza ese día o después.");
        }

        var managerSince = await TeamMembers.WorkingSinceAsync(context, managerId, cancellationToken).ConfigureAwait(false);
        return validFrom < managerSince
            ? Error.Conflict(EffectiveDateConflict, $"El jefe trabaja sin interrupción desde el {EmployeeRules.Text(managerSince)}: lo es ese día o después.")
            : null;
    }
}

/// <summary>The direct managers of a worker of the scope, by their first day; the name of a manager outside the scope of the caller stays hidden.</summary>
internal sealed class ListManagersHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter) : IQueryHandler<ListManagersQuery, ManagerHistory>
{
    public async Task<Result<ManagerHistory>> Handle(ListManagersQuery query, CancellationToken cancellationToken)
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

        var rows = await context.ManagerAssignments.AsNoTracking().Where(row => row.EmployeeId == query.EmployeeId).OrderBy(static row => row.ValidFrom)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var managerIds = rows.Select(static row => row.ManagerEmployeeId).Distinct().ToList();
        var names = await context.Employees.AsNoTracking()
            .WhereInScope(query.Scope, scopeFilter, static employee => EmployeeId.From(employee.Id))
            .Where(employee => managerIds.Contains(employee.Id))
            .ToDictionaryAsync(static employee => employee.Id, static employee => employee.DisplayName, cancellationToken)
            .ConfigureAwait(false);
        return new ManagerHistory([.. rows.Select(row => ManagerTree.View(row, names.GetValueOrDefault(row.ManagerEmployeeId)))]);
    }
}

/// <summary>
/// The chain of direct managers of a tenant: its lock and its closure (06 ENT-ManagerAssignment, 05 §4.6). The closure holds the open assignments
/// only, without the rows of a worker with themselves: <c>(A, D, n)</c> says that A is n levels above D, 1 being the direct manager.
/// </summary>
internal static class ManagerTree
{
    /// <summary>How long a change of the chain waits for the one before it.</summary>
    public const int LockTimeoutMilliseconds = 10_000;

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock of the chain of managers of the tenant. A change of manager reads the chain (is
    /// the new manager below the worker?) and writes the closure of the worker and of everyone below them; two at once could close a cycle (A under B
    /// and B under A, each checked before the other committed) or leave the closure with a place a worker left. With the lock they run one after the
    /// other. Returns null with the lock held, or <c>ManagerTreeBusy</c> (409) when the wait ran out, so the client learns it may send the command again.
    /// </summary>
    public static async Task<Error?> LockAsync(OrganizationDbContext context, ITenantContext tenantContext, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The chain of managers is of one tenant: a command runs with its tenant in scope.");
        var resource = $"org.ManagerTree/{tenant.Value:N}";
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {LockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) fails the command without touching the chain.
        return result.Value is int granted && granted >= 0
            ? null
            : Error.Conflict(ManagerTreeBusy, "Otro cambio de jefes de tu organización está en curso: intenta de nuevo en unos segundos.");
    }

    /// <summary>
    /// Whether making <paramref name="managerId"/> the manager of <paramref name="employeeId"/> from <paramref name="validFrom"/> closes a cycle on some
    /// day of <c>[validFrom, ∞)</c> of the dated history (RF-ADM-009 CA1). The closure is not enough: it holds the open rows only, and a change for a past
    /// day, or one made while a termination programmed for a later day keeps rows in force after today, meets rows that end. So it walks up from the
    /// manager through the assignments in force on some day of the period, each path keeping the days all its assignments share, and answers whether a
    /// path reaches the worker on a day it still has. The rows of the worker are never walked (the path stops when it reaches them), so their current
    /// assignment, which the change cuts, does not count.
    /// </summary>
    public static async Task<bool> ClosesCycleAsync(
        OrganizationDbContext context, Guid employeeId, Guid managerId, DateOnly validFrom, CancellationToken cancellationToken)
    {
        // A path: the worker it reached and the days [From, To) its assignments share (To null: without end).
        List<(Guid Node, DateOnly From, DateOnly? To)> frontier = [(managerId, validFrom, null)];
        var walked = new Dictionary<Guid, List<(DateOnly From, DateOnly? To)>>();
        while (frontier.Count > 0)
        {
            var nodes = frontier.Select(static path => path.Node).Distinct().ToList();
            var rows = await context.ManagerAssignments.AsNoTracking()
                .Where(row => nodes.Contains(row.EmployeeId) && (row.ValidTo == null || row.ValidTo > validFrom))
                .Select(static row => new { row.EmployeeId, row.ManagerEmployeeId, row.ValidFrom, row.ValidTo })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            List<(Guid Node, DateOnly From, DateOnly? To)> next = [];
            foreach (var path in frontier)
            {
                foreach (var row in rows.Where(row => row.EmployeeId == path.Node))
                {
                    var from = path.From > row.ValidFrom ? path.From : row.ValidFrom;
                    var to = path.To is { } pathEnd && (row.ValidTo is null || pathEnd < row.ValidTo) ? pathEnd : row.ValidTo;
                    if (to <= from)
                    {
                        continue;
                    }

                    if (row.ManagerEmployeeId == employeeId)
                    {
                        return true;
                    }

                    // A manager already reached on all these days adds nothing; the days only shrink along a path, so the walk ends.
                    var reached = walked.TryGetValue(row.ManagerEmployeeId, out var days) ? days : walked[row.ManagerEmployeeId] = [];
                    if (reached.Exists(day => day.From <= from && (day.To is null || (to is { } end && end <= day.To))))
                    {
                        continue;
                    }

                    reached.Add((from, to));
                    next.Add((row.ManagerEmployeeId, from, to));
                }
            }

            frontier = next;
        }

        return false;
    }

    /// <summary>
    /// Takes a worker, with everyone below them, out of the chain above them: the rows between the managers above the worker and the worker or someone
    /// below them go away; the chain below the worker stays. Runs on the database at once, inside the transaction of the command.
    /// </summary>
    public static async Task DetachAsync(OrganizationDbContext context, Guid employeeId, CancellationToken cancellationToken)
    {
        var above = await context.ManagerClosures.AsNoTracking().Where(row => row.DescendantEmployeeId == employeeId).Select(static row => row.AncestorEmployeeId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (above.Count == 0)
        {
            return;
        }

        var below = await context.ManagerClosures.AsNoTracking().Where(row => row.AncestorEmployeeId == employeeId).Select(static row => row.DescendantEmployeeId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        below.Add(employeeId);
        await context.ManagerClosures.Where(row => above.Contains(row.AncestorEmployeeId) && below.Contains(row.DescendantEmployeeId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Hangs a worker that has no manager in the chain, with everyone below them, under a manager: each manager above the new one (and the new one) gets
    /// each worker of the branch, at the sum of the depths. The rows are added to the context, for the <c>SaveChanges</c> of the command.
    /// </summary>
    public static async Task AttachAsync(OrganizationDbContext context, Guid employeeId, Guid managerId, CancellationToken cancellationToken)
    {
        var above = await context.ManagerClosures.AsNoTracking().Where(row => row.DescendantEmployeeId == managerId)
            .Select(static row => new { Id = row.AncestorEmployeeId, row.Depth }).ToListAsync(cancellationToken).ConfigureAwait(false);
        above.Add(new { Id = managerId, Depth = (short)0 });
        var below = await context.ManagerClosures.AsNoTracking().Where(row => row.AncestorEmployeeId == employeeId)
            .Select(static row => new { Id = row.DescendantEmployeeId, row.Depth }).ToListAsync(cancellationToken).ConfigureAwait(false);
        below.Add(new { Id = employeeId, Depth = (short)0 });
        context.ManagerClosures.AddRange(
            from ancestor in above
            from descendant in below
            select new ManagerClosure
            {
                AncestorEmployeeId = ancestor.Id,
                DescendantEmployeeId = descendant.Id,
                Depth = checked((short)(ancestor.Depth + 1 + descendant.Depth)),
            });
    }

    /// <summary>
    /// Ends the assignments a termination leaves without a labour relation (D38), under the lock of the chain: those of the worker with their managers
    /// and those of their reports with them. Each one that reaches past the last day ends the day after it, and one that starts after it never applied
    /// to a day of the relation, so it goes away; an open one leaves the closure. The reports of whom leaves have no manager from the day after the last
    /// day (they go to human resources, RF-ADM-009), and a rehire brings none back. SUPUESTO: the closure follows the open rows, so with a last day after
    /// today the worker leaves the chain when the termination is registered, not when it takes effect (it can only take a scope away early, never give it);
    /// meanwhile each report can get another manager from today, and that change trims the row that ends after today (AssignManagerHandler).
    /// </summary>
    public static async Task EndAsync(OrganizationDbContext context, UserId author, TimeProvider timeProvider, Guid employeeId, DateOnly last, CancellationToken cancellationToken)
    {
        var firstDayOut = last.AddDays(1);
        var rows = await context.ManagerAssignments
            .Where(row => (row.EmployeeId == employeeId || row.ManagerEmployeeId == employeeId) && (row.ValidTo == null || row.ValidTo > firstDayOut))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var row in rows)
        {
            if (row.ValidTo is null)
            {
                await DetachAsync(context, row.EmployeeId, cancellationToken).ConfigureAwait(false);
            }

            if (row.ValidFrom > last)
            {
                context.ManagerAssignments.Remove(row);
                continue;
            }

            row.ValidTo = firstDayOut;
            StructureWrites.Stamp(context, row, author, timeProvider);
        }
    }

    public static Error Cycle(string message) => Error.BusinessRule(ManagerCycleDetected, message);

    public static ManagerAssignmentView View(ManagerAssignment row, string? managerName) => new(
        row.Id, row.ManagerEmployeeId, managerName, EmployeeRules.Text(row.ValidFrom), row.ValidTo is { } end ? EmployeeRules.Text(end) : null);
}
