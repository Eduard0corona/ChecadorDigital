using System.Collections.Frozen;
using System.Data;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Organization.Access.AccessVocabulary;

namespace Jornada.Modules.Organization.Access;

/// <summary>Assigns a role, with its scope and validity, to a person of the tenant (RF-ADM-011, D40).</summary>
/// <param name="Author">The administrator who assigns it.</param>
/// <param name="Draft">The person, the role, the scope and the days.</param>
internal sealed record AssignRoleCommand(UserId Author, RoleAssignmentDraft? Draft) : ICommand<RoleAssignmentView>;

/// <summary>Revokes an assignment at once (RF-ADM-011): from then on it gives nothing, and its row stays for the review of accesses.</summary>
/// <param name="Author">The administrator who revokes it.</param>
/// <param name="AssignmentId">The assignment.</param>
internal sealed record RevokeRoleCommand(UserId Author, Guid AssignmentId) : ICommand<RoleAssignmentView>;

/// <summary>The assignments of roles of the tenant, all of them or those of one person, by pages of a cursor.</summary>
/// <param name="UserId">Only those of this person.</param>
/// <param name="Limit">The size of the page (1 to 200; 50 by default).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListRoleAssignmentsQuery(Guid? UserId, int? Limit, string? Cursor) : IQuery<RoleAssignmentPage>;

/// <summary>
/// The rules of the assignments of roles: the scopes each role takes, today, the lock of the tenant, and the view. SUPUESTO (02 §5.2, 05 §4.6): the
/// scopes follow the column "Alcance" of 02 §5.2, with the whole tenant for every role of the organization and a team only for human resources (07
/// §2.2: a team gives a scope of <c>Team</c> to whom has an assignment with it).
/// </summary>
internal static class RoleAssignmentRules
{
    /// <summary>How long a change of the roles waits for the one before it.</summary>
    public const int LockTimeoutMilliseconds = 10_000;

    /// <summary>The scopes each assignable role takes.</summary>
    public static FrozenDictionary<string, AssignmentScope[]> Scopes { get; } = new Dictionary<string, AssignmentScope[]>(StringComparer.Ordinal)
    {
        [Roles.Employee.Code] = [AssignmentScope.Self],
        [Roles.HrGeneralist.Code] = [AssignmentScope.Tenant, AssignmentScope.Employer, AssignmentScope.WorkSite, AssignmentScope.Department, AssignmentScope.Team],
        [Roles.TenantAdmin.Code] = [AssignmentScope.Tenant],
        [Roles.Payroll.Code] = [AssignmentScope.Tenant, AssignmentScope.Employer],
        [Roles.Auditor.Code] = [AssignmentScope.Tenant, AssignmentScope.Employer, AssignmentScope.WorkSite],
        [Roles.DeviceAdmin.Code] = [AssignmentScope.Tenant, AssignmentScope.WorkSite],
        [Roles.ExecutiveViewer.Code] = [AssignmentScope.Tenant, AssignmentScope.Employer, AssignmentScope.WorkSite, AssignmentScope.Department],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>Today in the zone where the days of the roles start and end (<see cref="AssignedRolesReader.ValidityZone"/>).</summary>
    public static DateOnly Today(IClock clock) => clock.GetCurrentInstant().InZone(AssignedRolesReader.ValidityZone).Date.ToDateOnly();

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock of the roles of the tenant: two assignments of the same role could otherwise both
    /// see no other, and two administrators who revoke each other could leave the tenant without one. Returns null with the lock held, or
    /// <c>RoleAssignmentsBusy</c> (409) when the wait ran out.
    /// </summary>
    public static async Task<Error?> LockAsync(OrganizationDbContext context, ITenantContext tenantContext, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The roles are of one tenant: a command runs with its tenant in scope.");
        var resource = $"org.RoleAssignments/{tenant.Value:N}";
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {LockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (timeout, cancellation, deadlock victim, bad call) fails the command without touching the roles.
        return result.Value is int granted && granted >= 0
            ? null
            : Error.Conflict(RoleAssignmentsBusy, "Otro cambio de roles de tu organización está en curso: intenta de nuevo en unos segundos.");
    }

    public static string Status(RoleAssignment row, DateOnly today) =>
        row.RevokedAtUtc is not null ? Revoked
        : row.ValidFrom > today ? Scheduled
        : row.ValidTo < today ? Ended
        : Active;

    public static RoleAssignmentView View(RoleAssignment row, DateOnly today) => new(
        row.Id,
        row.UserId.Value,
        row.Role,
        row.ScopeType,
        row.ScopeId,
        EmployeeRules.Text(row.ValidFrom),
        row.ValidTo is { } end ? EmployeeRules.Text(end) : null,
        Status(row, today),
        row.GrantedByUserId.Value,
        row.RevokedAtUtc is { } revoked ? Rfc3339.Format(Instant.FromDateTimeUtc(DateTime.SpecifyKind(revoked, DateTimeKind.Utc))) : null,
        row.RevokedByUserId?.Value);

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "La asignación de rol no existe.");

    public static Error NotMember() => Error.NotFound(ErrorCodes.NotFound, "La persona no pertenece a tu organización.");
}

internal sealed class AssignRoleValidator : IValidator<AssignRoleCommand>
{
    public IReadOnlyList<Error> Validate(AssignRoleCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [EmployerRules.Invalid("body", "Falta la asignación: la persona, el rol y su alcance.")];
        }

        List<Error> errors = [];
        if (draft.UserId is null || draft.UserId == Guid.Empty)
        {
            errors.Add(EmployerRules.Invalid("userId", "Falta la persona."));
        }

        var scopes = draft.Role is { } role && RoleAssignmentRules.Scopes.TryGetValue(role, out var allowed) ? allowed : null;
        if (scopes is null)
        {
            errors.Add(EmployerRules.Invalid("role", $"El rol es uno de: {string.Join(", ", RoleAssignmentRules.Scopes.Keys.Order(StringComparer.Ordinal))}."));
        }

        if (!Enum.TryParse<AssignmentScope>(draft.ScopeType, ignoreCase: false, out var scope) || !Enum.IsDefined(scope) || draft.ScopeType != scope.ToString())
        {
            errors.Add(EmployerRules.Invalid("scopeType", $"El alcance es uno de: {string.Join(", ", Enum.GetNames<AssignmentScope>())}."));
        }
        else
        {
            if (scopes is not null && !scopes.Contains(scope))
            {
                errors.Add(EmployerRules.Invalid("scopeType", $"El rol {draft.Role} toma el alcance {string.Join(", ", scopes)}."));
            }

            var withUnit = scope is not (AssignmentScope.Tenant or AssignmentScope.Self);
            if (withUnit && (draft.ScopeId is null || draft.ScopeId == Guid.Empty))
            {
                errors.Add(EmployerRules.Invalid("scopeId", "Falta la unidad del alcance."));
            }
            else if (!withUnit && draft.ScopeId is not null)
            {
                errors.Add(EmployerRules.Invalid("scopeId", $"El alcance {scope} no lleva unidad."));
            }
        }

        if (draft.ValidFrom is not null && EmployeeRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(EmployerRules.Invalid("validFrom", "El primer día es una fecha ISO (aaaa-mm-dd)."));
        }

        if (draft.ValidTo is not null && EmployeeRules.Date(draft.ValidTo) is null)
        {
            errors.Add(EmployerRules.Invalid("validTo", "El último día es una fecha ISO (aaaa-mm-dd)."));
        }
        else if (draft.ValidTo is null && draft.Role == Roles.Auditor.Code)
        {
            errors.Add(EmployerRules.Invalid("validTo", "El rol de auditor lleva un último día (05 §8.5)."));
        }

        return errors;
    }
}

/// <summary>
/// Assigns a role under the lock of the roles of the tenant: the person belongs to the tenant (404), the unit of the scope exists (404), the first day is
/// today or after and the last one is not before it (the history of the accesses is never rewritten), and the person has no other assignment of the
/// same role and scope on any of those days (409).
/// </summary>
internal sealed class AssignRoleHandler(
    OrganizationDbContext context, IAuditTrail audit, ITenantMembers members, ITenantContext tenantContext, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<AssignRoleCommand, RoleAssignmentView>
{
    public async Task<Result<RoleAssignmentView>> Handle(AssignRoleCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft!;
        var user = UserId.From(draft.UserId!.Value);
        var scope = Enum.Parse<AssignmentScope>(draft.ScopeType!);
        var today = RoleAssignmentRules.Today(clock);
        var validFrom = EmployeeRules.Date(draft.ValidFrom)?.ToDateOnly() ?? today;
        var validTo = EmployeeRules.Date(draft.ValidTo)?.ToDateOnly();
        if (validFrom < today)
        {
            return Error.Conflict(
                EmployeeVocabulary.EffectiveDateConflict, $"Un rol empieza hoy ({EmployeeRules.Text(today)}) o después: la historia de los accesos no se reescribe.");
        }

        if (validTo < validFrom)
        {
            return EmployerRules.Invalid("validTo", "El último día no va antes del primero.");
        }

        if (await RoleAssignmentRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        // A revoked membership never signs in again: a role would be a grant nobody can use. Invited and suspended people may get theirs beforehand.
        if (await members.GetStatusAsync(user, cancellationToken).ConfigureAwait(false) is TenantMemberStatus.None or TenantMemberStatus.Revoked)
        {
            return RoleAssignmentRules.NotMember();
        }

        if (draft.ScopeId is { } unit && !await UnitExistsAsync(scope, unit, cancellationToken).ConfigureAwait(false))
        {
            return Error.NotFound(ErrorCodes.NotFound, "La unidad del alcance no existe.");
        }

        var same = await context.RoleAssignments.AsNoTracking()
            .Where(row => row.UserId == user && row.Role == draft.Role && row.ScopeType == draft.ScopeType && row.ScopeId == draft.ScopeId
                && row.RevokedAtUtc == null && (row.ValidTo == null || row.ValidTo >= validFrom) && (validTo == null || row.ValidFrom <= validTo))
            .OrderBy(static row => row.ValidFrom)
            .Select(static row => new { row.ValidFrom, row.ValidTo })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (same is not null)
        {
            var until = same.ValidTo is { } end ? $"al {EmployeeRules.Text(end)}" : "sin fin";
            return Error.Conflict(
                EmployeeVocabulary.EffectiveDateConflict,
                $"La persona ya tiene ese rol con ese alcance del {EmployeeRules.Text(same.ValidFrom)} {until}: las vigencias no se enciman.");
        }

        var now = timeProvider.GetUtcNow();
        var assignment = new RoleAssignment
        {
            Id = Guid.CreateVersion7(now),
            UserId = user,
            Role = draft.Role!,
            ScopeType = draft.ScopeType!,
            ScopeId = draft.ScopeId,
            ValidFrom = validFrom,
            ValidTo = validTo,
            GrantedByUserId = command.Author,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.RoleAssignments.Add(assignment);
        var changes = OrganizationAudit.RoleAssignment.Changes(context.Entry(assignment));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(OrganizationAudit.Actions.RoleGranted, OrganizationAudit.Entities.RoleAssignment, assignment.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return RoleAssignmentRules.View(assignment, today);
    }

    private Task<bool> UnitExistsAsync(AssignmentScope scope, Guid unit, CancellationToken cancellationToken) => scope switch
    {
        AssignmentScope.Employer => context.Employers.AnyAsync(row => row.Id == unit, cancellationToken),
        AssignmentScope.WorkSite => context.WorkSites.AnyAsync(row => row.Id == unit, cancellationToken),
        AssignmentScope.Department => context.Departments.AnyAsync(row => row.Id == unit, cancellationToken),
        AssignmentScope.Team => context.Teams.AnyAsync(row => row.Id == unit, cancellationToken),
        _ => Task.FromResult(false),
    };
}

/// <summary>
/// Revokes an assignment under the lock of the roles of the tenant: it exists (404), is neither revoked nor ended (409), and is not the last
/// administrator of the tenant in force today (409: the tenant would be left without anyone who assigns roles). Another administrator counts only while
/// their membership is active: one who is invited, suspended or gone cannot sign in to assign anything. The revocation counts at once.
/// </summary>
internal sealed class RevokeRoleHandler(
    OrganizationDbContext context, IAuditTrail audit, ITenantMembers members, ITenantContext tenantContext, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<RevokeRoleCommand, RoleAssignmentView>
{
    public async Task<Result<RoleAssignmentView>> Handle(RevokeRoleCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await RoleAssignmentRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var assignment = await context.RoleAssignments.SingleOrDefaultAsync(row => row.Id == command.AssignmentId, cancellationToken).ConfigureAwait(false);
        if (assignment is null)
        {
            return RoleAssignmentRules.NotFound();
        }

        var today = RoleAssignmentRules.Today(clock);
        if (assignment.RevokedAtUtc is not null)
        {
            return Error.Conflict(EmployeeVocabulary.InvalidStateTransition, "La asignación ya está revocada.");
        }

        if (assignment.ValidTo < today)
        {
            return Error.Conflict(EmployeeVocabulary.InvalidStateTransition, $"La asignación ya terminó (su último día fue el {EmployeeRules.Text(assignment.ValidTo.Value)}).");
        }

        if (assignment.Role == Roles.TenantAdmin.Code && assignment.ValidFrom <= today && !await AnotherAdministratorAsync(assignment, today, cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(
                EmployeeVocabulary.InvalidStateTransition, "Es el único administrador vigente y con acceso de tu organización: asigna otro antes de revocar este rol.");
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        assignment.RevokedAtUtc = now;
        assignment.RevokedByUserId = command.Author;
        StructureWrites.Stamp(context, assignment, command.Author, timeProvider);
        var changes = OrganizationAudit.RoleAssignment.Changes(context.Entry(assignment));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(OrganizationAudit.Actions.RoleRevoked, OrganizationAudit.Entities.RoleAssignment, assignment.Id, changes, cancellationToken)
            .ConfigureAwait(false);
        return RoleAssignmentRules.View(assignment, today);
    }

    private async Task<bool> AnotherAdministratorAsync(RoleAssignment assignment, DateOnly today, CancellationToken cancellationToken)
    {
        var others = await context.RoleAssignments.AsNoTracking()
            .Where(row => row.Id != assignment.Id && row.Role == Roles.TenantAdmin.Code && row.RevokedAtUtc == null && row.ValidFrom <= today
                && (row.ValidTo == null || row.ValidTo >= today))
            .Select(static row => row.UserId)
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var user in others)
        {
            if (await members.GetStatusAsync(user, cancellationToken).ConfigureAwait(false) is TenantMemberStatus.Active)
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class ListRoleAssignmentsValidator : IValidator<ListRoleAssignmentsQuery>
{
    public IReadOnlyList<Error> Validate(ListRoleAssignmentsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(status: null, instance.Limit, instance.Cursor, ListRoleAssignmentsHandler.Filters(instance));
    }
}

/// <summary>
/// The assignments of the tenant (row-level security and the tenant filter keep the others out), by id: a stable order for the cursor. Those of a person
/// who never belonged to the tenant answer 404 (07 §2.4: an id of another tenant is not revealed); those of a person who left it stay, for the review of
/// accesses.
/// </summary>
internal sealed class ListRoleAssignmentsHandler(OrganizationDbContext context, ITenantMembers members, IClock clock)
    : IQueryHandler<ListRoleAssignmentsQuery, RoleAssignmentPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListRoleAssignmentsQuery query) => StructureQueries.Filters(("userId", query.UserId?.ToString("N")));

    public async Task<Result<RoleAssignmentPage>> Handle(ListRoleAssignmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var rows = context.RoleAssignments.AsNoTracking();
        if (query.UserId is { } userId)
        {
            if (userId == Guid.Empty)
            {
                // The empty UUID names no person, and UserId.From refuses it: the same 404 as one who never belonged to the tenant, never a 500.
                return RoleAssignmentRules.NotMember();
            }

            var user = UserId.From(userId);
            if (await members.GetStatusAsync(user, cancellationToken).ConfigureAwait(false) is TenantMemberStatus.None)
            {
                return RoleAssignmentRules.NotMember();
            }

            rows = rows.Where(row => row.UserId == user);
        }

        if (NameCursor.Decode(query.Cursor, Filters(query)) is { } after)
        {
            var id = after.Id;
            rows = rows.Where(row => row.Id > id);
        }

        var page = await rows.OrderBy(static row => row.Id).Take(limit + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var today = RoleAssignmentRules.Today(clock);
        var next = page.Count > limit ? new NameCursor(string.Empty, items[^1].Id).Encode(Filters(query)) : null;
        return new RoleAssignmentPage([.. items.Select(row => RoleAssignmentRules.View(row, today))], next);
    }
}
