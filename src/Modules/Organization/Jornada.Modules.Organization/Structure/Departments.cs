using System.Data;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Structure;

/// <summary>A new department, active, as a root or under an active parent (RF-ADM-005).</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="Draft">Its data.</param>
internal sealed record CreateDepartmentCommand(UserId Author, EmployeeScope Scope, DepartmentDraft Draft) : ICommand<DepartmentView>;

/// <summary>Replaces the code and the name of a department if it has not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="DepartmentId">The department.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Edit">Its new data.</param>
internal sealed record UpdateDepartmentCommand(UserId Author, EmployeeScope Scope, Guid DepartmentId, string? IfMatch, DepartmentEdit Edit) : ICommand<DepartmentView>;

/// <summary>Moves a department, with all its descendants, under another parent or to the root, today.</summary>
/// <param name="Author">Who moves it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="DepartmentId">The department.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Move">Where it goes.</param>
internal sealed record MoveDepartmentCommand(UserId Author, EmployeeScope Scope, Guid DepartmentId, string? IfMatch, DepartmentMove Move) : ICommand<DepartmentView>;

/// <summary>Deactivates a department without active children: it keeps its data and its place, and nothing new hangs from it.</summary>
/// <param name="Author">Who deactivates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="DepartmentId">The department.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
internal sealed record DeactivateDepartmentCommand(UserId Author, EmployeeScope Scope, Guid DepartmentId, string? IfMatch) : ICommand<DepartmentView>;

/// <summary>One department.</summary>
/// <param name="DepartmentId">The department.</param>
internal sealed record GetDepartmentQuery(Guid DepartmentId) : IQuery<DepartmentView>;

/// <summary>The departments of the tenant by name, by pages of a cursor; the parent of each one rebuilds the tree.</summary>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>; both when absent.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListDepartmentsQuery(string? Status, int? Limit, string? Cursor) : IQuery<DepartmentPage>;

/// <summary>The shape of a department, the scope over the tree and the lock of its shape; never the values in the messages.</summary>
internal static class DepartmentRules
{
    public static List<Error> Errors(string? code, string? name)
    {
        List<Error> errors = [];
        if (code is null || !StructureCode().IsMatch(code))
        {
            errors.Add(EmployerRules.Invalid("code", "La clave lleva de 1 a 32 mayúsculas, dígitos, - o _, y empieza con letra o dígito."));
        }

        EmployerRules.Text(errors, "name", name, NameMaxLength, "El nombre", required: true);
        return errors;
    }

    /// <summary>
    /// Whether the organizational scope of the caller reaches a department (07 §2.3, <c>O</c>): the whole tenant, or a department of its scope that is
    /// this one or one of its ancestors (the scope of an area covers its subtree, 05 §4.6). An employer, a work site or a team does not reach a
    /// department: the tree crosses them.
    /// </summary>
    public static async Task<bool> ReachesAsync(OrganizationDbContext context, EmployeeScope scope, Guid departmentId, CancellationToken cancellationToken)
    {
        if (scope.IsWholeTenant)
        {
            return true;
        }

        var units = scope.Units.Where(static unit => unit.Type == AssignmentScope.Department).Select(static unit => unit.Id).ToList();
        return units.Count > 0
            && await context.DepartmentClosures.AnyAsync(row => row.DescendantId == departmentId && units.Contains(row.AncestorId), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock of the shape of the tree of the tenant. A create, a move and a deactivation read
    /// the tree (the ancestors of the parent, the descendants of the node, the active children) and write on what they read: two at once could close a
    /// cycle (A under B and B under A), leave the closure of a node with the ancestors of a place it left, or leave an inactive parent with an active
    /// child. With the lock they run one after the other and each one reads what the previous one committed. A rename takes no lock: it does not touch
    /// the tree. Returns null with the lock held, or <c>DepartmentTreeBusy</c> (409) when the wait ran out: never an exception, so the client learns it may
    /// send the command again.
    /// </summary>
    public static async Task<Error?> LockTreeAsync(OrganizationDbContext context, ITenantContext tenantContext, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The tree of departments is of one tenant: a command runs with its tenant in scope.");
        var resource = $"org.DepartmentTree/{tenant.Value:N}";
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {LockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; -1 is the timeout, -2 a cancellation, -3 a deadlock victim and -999 a bad call. The command fails without
        // touching the tree, its transaction rolls back, and the client may send it again.
        return result.Value is int granted && granted >= 0 ? null : TreeBusy();
    }

    /// <summary>How long a change of the tree waits for the one before it.</summary>
    public const int LockTimeoutMilliseconds = 10_000;

    public static Error TreeBusy() =>
        Error.Conflict(DepartmentTreeBusy, "Otro cambio del árbol de áreas de tu organización está en curso: intenta de nuevo en unos segundos.");

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El área no existe.");

    public static Error CodeTaken() => Error.Conflict(DuplicateDepartmentCode, "Ya existe un área con esa clave en tu organización.");

    public static Error ParentInactive() => Error.Conflict(ReferenceInactive, "El área de arriba está inactiva: nada nuevo cuelga de ella.");

    public static Error HasActiveChildren() =>
        Error.Conflict(DepartmentHasActiveChildren, "El área tiene áreas activas debajo: muévelas o desactívalas primero.");

    public static Error OutOfScope() => Error.Forbidden(ErrorCodes.Forbidden, "El área está fuera de tu alcance: puedes consultarla, no cambiarla.");

    public static Error TooDeep() =>
        EmployerRules.Invalid("parentId", $"El árbol de áreas admite hasta {OrganizationDbContext.DepartmentTreeMaxDepth} niveles debajo de una raíz.");

    public static Error UnderItself() => EmployerRules.Invalid("parentId", "Un área no queda debajo de sí misma ni de una de las áreas que cuelgan de ella.");
}

internal sealed class CreateDepartmentValidator : IValidator<CreateDepartmentCommand>
{
    public IReadOnlyList<Error> Validate(CreateDepartmentCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Draft is null ? [EmployerRules.Invalid("body", "Falta el área.")] : DepartmentRules.Errors(instance.Draft.Code, instance.Draft.Name);
    }
}

internal sealed class UpdateDepartmentValidator : IValidator<UpdateDepartmentCommand>
{
    public IReadOnlyList<Error> Validate(UpdateDepartmentCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Edit is null ? [EmployerRules.Invalid("body", "Faltan los datos del área.")] : DepartmentRules.Errors(instance.Edit.Code, instance.Edit.Name);
    }
}

internal sealed class MoveDepartmentValidator : IValidator<MoveDepartmentCommand>
{
    public IReadOnlyList<Error> Validate(MoveDepartmentCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Move is null ? [EmployerRules.Invalid("body", "Falta a dónde se mueve el área (parentId, o null para la raíz).")] : [];
    }
}

internal sealed class ListDepartmentsValidator : IValidator<ListDepartmentsQuery>
{
    public IReadOnlyList<Error> Validate(ListDepartmentsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(instance.Status, instance.Limit, instance.Cursor, ListDepartmentsHandler.Filters(instance));
    }
}

/// <summary>
/// Writes the department with its closure: itself at depth 0 and every ancestor of its parent one level further. A root needs the whole tenant; a child,
/// a scope that reaches its parent.
/// </summary>
internal sealed class CreateDepartmentHandler(OrganizationDbContext context, IAuditTrail audit, ITenantContext tenantContext, TimeProvider timeProvider)
    : ICommandHandler<CreateDepartmentCommand, DepartmentView>
{
    public async Task<Result<DepartmentView>> Handle(CreateDepartmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        if (await DepartmentRules.LockTreeAsync(context, tenantContext, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        List<DepartmentClosure> ancestors = [];
        if (draft.ParentId is { } parentId)
        {
            var parentStatus = await context.Departments.Where(department => department.Id == parentId).Select(static department => department.Status)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (parentStatus is null)
            {
                return DepartmentRules.NotFound();
            }

            if (!await DepartmentRules.ReachesAsync(context, command.Scope, parentId, cancellationToken).ConfigureAwait(false))
            {
                return DepartmentRules.OutOfScope();
            }

            if (parentStatus != Active)
            {
                return DepartmentRules.ParentInactive();
            }

            ancestors = await context.DepartmentClosures.AsNoTracking().Where(row => row.DescendantId == parentId).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (ancestors.Max(static row => row.Depth) + 1 > OrganizationDbContext.DepartmentTreeMaxDepth)
            {
                return DepartmentRules.TooDeep();
            }
        }
        else if (!command.Scope.IsWholeTenant)
        {
            return DepartmentRules.OutOfScope();
        }

        if (await context.Departments.AnyAsync(department => department.Code == draft.Code, cancellationToken).ConfigureAwait(false))
        {
            return DepartmentRules.CodeTaken();
        }

        var now = timeProvider.GetUtcNow();
        var created = new Department
        {
            Id = Guid.CreateVersion7(now),
            ParentId = draft.ParentId,
            Code = draft.Code!,
            Name = draft.Name!,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.Departments.Add(created);
        context.DepartmentClosures.Add(new DepartmentClosure { AncestorId = created.Id, DescendantId = created.Id, Depth = 0 });
        context.DepartmentClosures.AddRange(ancestors.Select(row => new DepartmentClosure
        {
            AncestorId = row.AncestorId,
            DescendantId = created.Id,
            Depth = (short)(row.Depth + 1),
        }));
        var changes = OrganizationAudit.Department.Changes(context.Entry(created));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            return DepartmentRules.CodeTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.DepartmentCreated, OrganizationAudit.Entities.Department, created.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Department(created);
    }
}

/// <summary>Replaces the code and the name on the version the client read (412 otherwise); a scope that reaches the department.</summary>
internal sealed class UpdateDepartmentHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<UpdateDepartmentCommand, DepartmentView>
{
    public async Task<Result<DepartmentView>> Handle(UpdateDepartmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var department = await context.Departments.SingleOrDefaultAsync(row => row.Id == command.DepartmentId, cancellationToken).ConfigureAwait(false);
        if (department is null)
        {
            return DepartmentRules.NotFound();
        }

        if (!await DepartmentRules.ReachesAsync(context, command.Scope, department.Id, cancellationToken).ConfigureAwait(false))
        {
            return DepartmentRules.OutOfScope();
        }

        if (StructureWrites.Expect(department, command.IfMatch) is { } stale)
        {
            return stale;
        }

        var edit = command.Edit;
        if (edit.Code != department.Code
            && await context.Departments.AnyAsync(row => row.Code == edit.Code && row.Id != department.Id, cancellationToken).ConfigureAwait(false))
        {
            return DepartmentRules.CodeTaken();
        }

        department.Code = edit.Code!;
        department.Name = edit.Name!;
        StructureWrites.Stamp(context, department, command.Author, timeProvider);
        var changes = OrganizationAudit.Department.Changes(context.Entry(department));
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
            return DepartmentRules.CodeTaken();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.DepartmentUpdated, OrganizationAudit.Entities.Department, department.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Department(department);
    }
}

/// <summary>
/// Moves the department and its subtree on the version the client read: the rows from its old ancestors to the subtree go away, and every ancestor of
/// the new parent (the parent included) gets a row to every node of the subtree. The rows inside the subtree stay as they are. The caller must reach the
/// department and the new parent (the whole tenant for the root). Moving it where it already is changes nothing.
/// </summary>
/// <remarks>
/// SUPUESTO: the move applies today. A move with an effective date in the past or the future needs the history of the tree that the reports keep
/// (<c>rep.DepartmentClosure</c> with validity, 06 ENT-ReportDimension), and arrives with them.
/// </remarks>
internal sealed class MoveDepartmentHandler(OrganizationDbContext context, IAuditTrail audit, ITenantContext tenantContext, TimeProvider timeProvider)
    : ICommandHandler<MoveDepartmentCommand, DepartmentView>
{
    public async Task<Result<DepartmentView>> Handle(MoveDepartmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await DepartmentRules.LockTreeAsync(context, tenantContext, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var department = await context.Departments.SingleOrDefaultAsync(row => row.Id == command.DepartmentId, cancellationToken).ConfigureAwait(false);
        if (department is null)
        {
            return DepartmentRules.NotFound();
        }

        var parentId = command.Move.ParentId;
        string? parentStatus = null;
        if (parentId is { } target)
        {
            parentStatus = await context.Departments.Where(row => row.Id == target).Select(static row => row.Status)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (parentStatus is null)
            {
                return DepartmentRules.NotFound();
            }
        }

        if (!await DepartmentRules.ReachesAsync(context, command.Scope, department.Id, cancellationToken).ConfigureAwait(false)
            || !(parentId is { } reached
                ? await DepartmentRules.ReachesAsync(context, command.Scope, reached, cancellationToken).ConfigureAwait(false)
                : command.Scope.IsWholeTenant))
        {
            return DepartmentRules.OutOfScope();
        }

        if (StructureWrites.Expect(department, command.IfMatch) is { } stale)
        {
            return stale;
        }

        if (department.ParentId == parentId)
        {
            return StructureViews.Department(department);
        }

        var subtree = await context.DepartmentClosures.AsNoTracking().Where(row => row.AncestorId == department.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (parentId is { } under && subtree.Any(row => row.DescendantId == under))
        {
            return DepartmentRules.UnderItself();
        }

        if (parentStatus is not null and not Active)
        {
            return DepartmentRules.ParentInactive();
        }

        List<DepartmentClosure> newAncestors = parentId is { } newParent
            ? await context.DepartmentClosures.AsNoTracking().Where(row => row.DescendantId == newParent).ToListAsync(cancellationToken).ConfigureAwait(false)
            : [];
        var height = subtree.Max(static row => row.Depth);
        if (newAncestors.Count > 0 && newAncestors.Max(static row => row.Depth) + 1 + height > OrganizationDbContext.DepartmentTreeMaxDepth)
        {
            return DepartmentRules.TooDeep();
        }

        // The subtree as a subquery, not as a list of ids: a large tree would not fit in the parameters of one statement.
        var nodes = context.DepartmentClosures.Where(row => row.AncestorId == department.Id).Select(static row => row.DescendantId);
        var leaving = await context.DepartmentClosures
            .Where(row => nodes.Contains(row.DescendantId) && !nodes.Contains(row.AncestorId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        context.DepartmentClosures.RemoveRange(leaving);
        context.DepartmentClosures.AddRange(
            from ancestor in newAncestors
            from descendant in subtree
            select new DepartmentClosure
            {
                AncestorId = ancestor.AncestorId,
                DescendantId = descendant.DescendantId,
                Depth = (short)(ancestor.Depth + 1 + descendant.Depth),
            });
        department.ParentId = parentId;
        StructureWrites.Stamp(context, department, command.Author, timeProvider);
        var changes = OrganizationAudit.Department.Changes(context.Entry(department));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.DepartmentMoved, OrganizationAudit.Entities.Department, department.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Department(department);
    }
}

/// <summary>
/// Marks the department inactive on the version the client read, once no active department hangs from it; an inactive one stays as it is (the same
/// answer, nothing written, whatever version).
/// </summary>
internal sealed class DeactivateDepartmentHandler(OrganizationDbContext context, IAuditTrail audit, ITenantContext tenantContext, TimeProvider timeProvider)
    : ICommandHandler<DeactivateDepartmentCommand, DepartmentView>
{
    public async Task<Result<DepartmentView>> Handle(DeactivateDepartmentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await DepartmentRules.LockTreeAsync(context, tenantContext, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var department = await context.Departments.SingleOrDefaultAsync(row => row.Id == command.DepartmentId, cancellationToken).ConfigureAwait(false);
        if (department is null)
        {
            return DepartmentRules.NotFound();
        }

        if (!await DepartmentRules.ReachesAsync(context, command.Scope, department.Id, cancellationToken).ConfigureAwait(false))
        {
            return DepartmentRules.OutOfScope();
        }

        // RFC 9110 §13.1.1: a request already applied may succeed without its precondition (a retry, or two people deactivating at once).
        if (department.Status == Inactive)
        {
            return StructureViews.Department(department);
        }

        if (StructureWrites.Expect(department, command.IfMatch) is { } stale)
        {
            return stale;
        }

        if (await context.Departments.AnyAsync(row => row.ParentId == department.Id && row.Status == Active, cancellationToken).ConfigureAwait(false))
        {
            return DepartmentRules.HasActiveChildren();
        }

        department.Status = Inactive;
        StructureWrites.Stamp(context, department, command.Author, timeProvider);
        var changes = OrganizationAudit.Department.Changes(context.Entry(department));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.DepartmentDeactivated, OrganizationAudit.Entities.Department, department.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Department(department);
    }
}

internal sealed class GetDepartmentHandler(OrganizationDbContext context) : IQueryHandler<GetDepartmentQuery, DepartmentView>
{
    public async Task<Result<DepartmentView>> Handle(GetDepartmentQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var department = await context.Departments.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.DepartmentId, cancellationToken).ConfigureAwait(false);
        return department is null ? DepartmentRules.NotFound() : StructureViews.Department(department);
    }
}

internal sealed class ListDepartmentsHandler(OrganizationDbContext context) : IQueryHandler<ListDepartmentsQuery, DepartmentPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListDepartmentsQuery query) => StructureQueries.Filters(("status", query.Status));

    public async Task<Result<DepartmentPage>> Handle(ListDepartmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var departments = context.Departments.AsNoTracking();
        if (query.Status is { } status)
        {
            departments = departments.Where(department => department.Status == status);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            departments = departments.Where(department => department.Name.CompareTo(after.Name) > 0 || (department.Name == after.Name && department.Id > after.Id));
        }

        var page = await departments
            .OrderBy(static department => department.Name)
            .ThenBy(static department => department.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].Name, items[^1].Id).Encode(filters) : null;
        return new DepartmentPage([.. items.Select(StructureViews.Department)], next);
    }
}
