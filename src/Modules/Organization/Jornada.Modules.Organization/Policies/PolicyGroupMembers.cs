using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Policies;

/// <summary>A worker enters a group of policies from a day (RF-ADM-012): they can be in several groups at once, never twice in the same one.</summary>
/// <param name="Author">Who registers it.</param>
/// <param name="Scope">The scope of the caller with <c>Policy.Configure</c>.</param>
/// <param name="PolicyGroupId">The group.</param>
/// <param name="Draft">The worker and the first day.</param>
internal sealed record AddPolicyGroupMemberCommand(UserId Author, EmployeeScope Scope, Guid PolicyGroupId, PolicyGroupMemberDraft Draft)
    : ICommand<PolicyGroupMemberView>;

/// <summary>A worker leaves a group of policies from a day: the membership in force ends, and its history stays.</summary>
/// <param name="Author">Who registers it.</param>
/// <param name="Scope">The scope of the caller with <c>Policy.Configure</c>.</param>
/// <param name="PolicyGroupId">The group.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The first day out of the group.</param>
internal sealed record EndPolicyGroupMemberCommand(UserId Author, EmployeeScope Scope, Guid PolicyGroupId, Guid EmployeeId, PolicyGroupMemberEnd Draft)
    : ICommand<PolicyGroupMemberView>;

/// <summary>The memberships of a group of policies, past and in force, of the workers in the scope of the caller, by name and by pages of a cursor.</summary>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="PolicyGroupId">The group.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListPolicyGroupMembersQuery(EmployeeScope Scope, Guid PolicyGroupId, int? Limit, string? Cursor) : IQuery<PolicyGroupMemberPage>;

/// <summary>How many workers a change of a group reaches on a day (RF-ADM-012 CA1), counted before it is saved.</summary>
/// <param name="PolicyGroupId">The group.</param>
/// <param name="Draft">The first day of the change.</param>
internal sealed record GetPolicyGroupImpactQuery(Guid PolicyGroupId, PolicyGroupImpactDraft Draft) : IQuery<PolicyGroupImpactView>;

internal sealed class AddPolicyGroupMemberValidator : IValidator<AddPolicyGroupMemberCommand>
{
    public IReadOnlyList<Error> Validate(AddPolicyGroupMemberCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [EmployerRules.Invalid("body", "Falta la membresía: el trabajador y el primer día en el grupo.")];
        }

        List<Error> errors = [];
        if (draft.EmployeeId is null)
        {
            errors.Add(EmployerRules.Invalid("employeeId", "Falta el trabajador."));
        }

        if (EmployeeRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(EmployerRules.Invalid("validFrom", "El primer día en el grupo es una fecha ISO (aaaa-mm-dd)."));
        }

        return errors;
    }
}

internal sealed class EndPolicyGroupMemberValidator : IValidator<EndPolicyGroupMemberCommand>
{
    public IReadOnlyList<Error> Validate(EndPolicyGroupMemberCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return EmployeeRules.Date(instance.Draft?.ValidTo) is null
            ? [EmployerRules.Invalid("validTo", "El primer día fuera del grupo es una fecha ISO (aaaa-mm-dd).")]
            : [];
    }
}

internal sealed class ListPolicyGroupMembersValidator : IValidator<ListPolicyGroupMembersQuery>
{
    public IReadOnlyList<Error> Validate(ListPolicyGroupMembersQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(status: null, instance.Limit, instance.Cursor, ListPolicyGroupMembersHandler.Filters(instance));
    }
}

internal sealed class GetPolicyGroupImpactValidator : IValidator<GetPolicyGroupImpactQuery>
{
    public IReadOnlyList<Error> Validate(GetPolicyGroupImpactQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return EmployeeRules.Date(instance.Draft?.Date) is null
            ? [EmployerRules.Invalid("date", "El primer día del cambio es una fecha ISO (aaaa-mm-dd).")]
            : [];
    }
}

/// <summary>
/// Opens the membership of a worker in a group, under the lock of the worker (06 §1.4), with the checks of a membership of a team: the group exists and is
/// active, the caller reaches the worker, the worker has no termination and works without interruption since the first day, and the pair has no
/// membership open nor one that ends after the new first day (history is never rewritten).
/// </summary>
internal sealed class AddPolicyGroupMemberHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<AddPolicyGroupMemberCommand, PolicyGroupMemberView>
{
    public async Task<Result<PolicyGroupMemberView>> Handle(AddPolicyGroupMemberCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var employeeId = command.Draft.EmployeeId!.Value;
        var from = EmployeeRules.Date(command.Draft.ValidFrom)!.Value.ToDateOnly();
        var group = await PolicyGroupMembers.CheckAsync(context, scopeFilter, command.Scope, command.PolicyGroupId, employeeId, cancellationToken)
            .ConfigureAwait(false);
        if (group.IsFailure)
        {
            return group.Error!;
        }

        if (group.Value != StructureVocabulary.Active)
        {
            return Error.Conflict(StructureVocabulary.ReferenceInactive, "El grupo de políticas está inactivo: nadie nuevo entra a él.");
        }

        var employment = await EmploymentMoves.LastEmploymentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (employment.TerminationDate is { } ended)
        {
            return Error.Conflict(
                InvalidStateTransition, $"El trabajador está dado de baja (su último día laborado es el {EmployeeRules.Text(ended)}): no entra a grupos.");
        }

        var since = await TeamMembers.WorkingSinceAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (from < since)
        {
            return Error.Conflict(
                EffectiveDateConflict, $"El trabajador trabaja sin interrupción desde el {EmployeeRules.Text(since)}: la membresía empieza ese día o después.");
        }

        var history = await context.PolicyGroupMemberships.AsNoTracking()
            .Where(row => row.PolicyGroupId == command.PolicyGroupId && row.EmployeeId == employeeId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (history.Find(static row => row.ValidTo is null) is { } open)
        {
            return Error.Conflict(
                InvalidStateTransition, $"El trabajador ya está en el grupo desde el {EmployeeRules.Text(open.ValidFrom)}: termina esa membresía antes de abrir otra.");
        }

        if (history.Where(row => row.ValidTo > from).Select(static row => row.ValidTo!.Value).DefaultIfEmpty().Max() is var until && until > from)
        {
            return Error.Conflict(
                EffectiveDateConflict,
                $"El trabajador estuvo en el grupo hasta el {EmployeeRules.Text(until.AddDays(-1))}: la nueva membresía empieza el {EmployeeRules.Text(until)} o después.");
        }

        var membership = new PolicyGroupMembership
        {
            PolicyGroupId = command.PolicyGroupId,
            EmployeeId = employeeId,
            ValidFrom = from,
            Source = PolicyGroupRules.Manual,
            CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.PolicyGroupMemberships.Add(membership);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            // The lock of the worker serializes the changes of their memberships; the keys of the table are the second barrier.
            return Error.Conflict(InvalidStateTransition, "El trabajador ya está en el grupo.");
        }

        await changes.RecordAsync(audit, employeeId, OrganizationAudit.Actions.PolicyGroupMemberAdded, othersAction: null, cancellationToken).ConfigureAwait(false);
        return await PolicyGroupMembers.ViewAsync(context, membership, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Ends the open membership of a worker in a group on the first day out of it, after its first day; under the lock of the worker.</summary>
internal sealed class EndPolicyGroupMemberHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<EndPolicyGroupMemberCommand, PolicyGroupMemberView>
{
    public async Task<Result<PolicyGroupMemberView>> Handle(EndPolicyGroupMemberCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var to = EmployeeRules.Date(command.Draft.ValidTo)!.Value.ToDateOnly();
        var group = await PolicyGroupMembers.CheckAsync(context, scopeFilter, command.Scope, command.PolicyGroupId, command.EmployeeId, cancellationToken)
            .ConfigureAwait(false);
        if (group.IsFailure)
        {
            return group.Error!;
        }

        var open = await context.PolicyGroupMemberships
            .SingleOrDefaultAsync(
                row => row.PolicyGroupId == command.PolicyGroupId && row.EmployeeId == command.EmployeeId && row.ValidTo == null, cancellationToken)
            .ConfigureAwait(false);
        if (open is null)
        {
            return Error.Conflict(InvalidStateTransition, "El trabajador no está en el grupo.");
        }

        if (to <= open.ValidFrom)
        {
            return Error.Conflict(
                EffectiveDateConflict,
                $"La membresía empieza el {EmployeeRules.Text(open.ValidFrom)}: el primer día fuera del grupo es el {EmployeeRules.Text(open.ValidFrom.AddDays(1))} o después.");
        }

        open.ValidTo = to;
        StructureWrites.Stamp(context, open, command.Author, timeProvider);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await changes.RecordAsync(audit, command.EmployeeId, OrganizationAudit.Actions.PolicyGroupMemberEnded, othersAction: null, cancellationToken)
            .ConfigureAwait(false);
        return await PolicyGroupMembers.ViewAsync(context, open, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The memberships of a group by the name of the worker (family name, given names), then by worker and first day, like the members of a team. Only the
/// workers in the scope of the caller appear (07 §2.3); the group itself exists or the answer is 404.
/// </summary>
internal sealed class ListPolicyGroupMembersHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter)
    : IQueryHandler<ListPolicyGroupMembersQuery, PolicyGroupMemberPage>
{
    // Separates the family name, the given names and the first day in the cursor: no name holds a control character (the validator refuses them).
    private const char Separator = '\n';

    /// <summary>The filters of the list, as its cursor keeps them: the cursor of one group is not valid for another.</summary>
    public static string Filters(ListPolicyGroupMembersQuery query) =>
        StructureQueries.Filters(("policyGroupId", query.PolicyGroupId.ToString("D", CultureInfo.InvariantCulture)));

    public async Task<Result<PolicyGroupMemberPage>> Handle(ListPolicyGroupMembersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await context.PolicyGroups.AsNoTracking().AnyAsync(group => group.Id == query.PolicyGroupId, cancellationToken).ConfigureAwait(false))
        {
            return PolicyGroupRules.NotFound();
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var employees = context.Employees.AsNoTracking().WhereInScope(query.Scope, scopeFilter, static employee => EmployeeId.From(employee.Id));
        var rows = context.PolicyGroupMemberships.AsNoTracking()
            .Where(membership => membership.PolicyGroupId == query.PolicyGroupId)
            .Join(
                employees,
                static membership => membership.EmployeeId,
                static employee => employee.Id,
                static (membership, employee) => new MemberRow
                {
                    FamilyName = employee.FamilyName,
                    GivenNames = employee.GivenNames,
                    DisplayName = employee.DisplayName,
                    EmployeeId = membership.EmployeeId,
                    ValidFrom = membership.ValidFrom,
                    ValidTo = membership.ValidTo,
                });
        if (NameCursor.Decode(query.Cursor, filters) is { } after && Split(after.Name) is var (family, given, day))
        {
            var id = after.Id;
            rows = rows.Where(row =>
                row.FamilyName.CompareTo(family) > 0
                || (row.FamilyName == family && row.GivenNames.CompareTo(given) > 0)
                || (row.FamilyName == family && row.GivenNames == given && row.EmployeeId > id)
                || (row.FamilyName == family && row.GivenNames == given && row.EmployeeId == id && row.ValidFrom > day));
        }

        var page = await rows
            .OrderBy(static row => row.FamilyName)
            .ThenBy(static row => row.GivenNames)
            .ThenBy(static row => row.EmployeeId)
            .ThenBy(static row => row.ValidFrom)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit
            ? new NameCursor(string.Join(Separator, items[^1].FamilyName, items[^1].GivenNames, EmployeeRules.Text(items[^1].ValidFrom)), items[^1].EmployeeId)
                .Encode(filters)
            : null;
        return new PolicyGroupMemberPage(
            [.. items.Select(static row => new PolicyGroupMemberView(
                row.EmployeeId, row.DisplayName, EmployeeRules.Text(row.ValidFrom), row.ValidTo is { } end ? EmployeeRules.Text(end) : null))],
            next);
    }

    // The three parts of the name of a cursor; a cursor this list did not write (one part missing, a day that is not one) starts from the beginning.
    private static (string Family, string Given, DateOnly Day)? Split(string name)
    {
        var parts = name.Split(Separator);
        return parts.Length == 3 && EmployeeRules.Date(parts[2]) is { } day ? (parts[0], parts[1], day.ToDateOnly()) : null;
    }

    // Filled by member initialization, never by a constructor: EF translates the filters and the order that follow on its properties.
    private sealed class MemberRow
    {
        public required string FamilyName { get; init; }

        public required string GivenNames { get; init; }

        public required string DisplayName { get; init; }

        public Guid EmployeeId { get; init; }

        public DateOnly ValidFrom { get; init; }

        public DateOnly? ValidTo { get; init; }
    }
}

/// <summary>
/// Counts the members in force on the day who have a relation in force that day (hired on or before it, without a termination before it): the workers a
/// value of the group would reach from that day. A count, never who they are; the group exists or the answer is 404.
/// </summary>
internal sealed class GetPolicyGroupImpactHandler(OrganizationDbContext context) : IQueryHandler<GetPolicyGroupImpactQuery, PolicyGroupImpactView>
{
    public async Task<Result<PolicyGroupImpactView>> Handle(GetPolicyGroupImpactQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await context.PolicyGroups.AsNoTracking().AnyAsync(group => group.Id == query.PolicyGroupId, cancellationToken).ConfigureAwait(false))
        {
            return PolicyGroupRules.NotFound();
        }

        var day = EmployeeRules.Date(query.Draft.Date)!.Value.ToDateOnly();
        var employees = await PolicyGroupMembers.InForce(context, query.PolicyGroupId, day).CountAsync(cancellationToken).ConfigureAwait(false);
        return new PolicyGroupImpactView(query.PolicyGroupId, EmployeeRules.Text(day), employees);
    }
}

/// <summary>What the commands and queries of the members of a group share.</summary>
internal static class PolicyGroupMembers
{
    /// <summary>
    /// The checks of a change of a membership before its dates: the group exists (404), the worker exists (404) and is locked until the end of the
    /// transaction, and the caller reaches the worker (403). The status of the group when they pass.
    /// </summary>
    public static async Task<Result<string>> CheckAsync(
        OrganizationDbContext context,
        IEmployeeScopeFilter scopeFilter,
        EmployeeScope scope,
        Guid policyGroupId,
        Guid employeeId,
        CancellationToken cancellationToken)
    {
        var status = await context.PolicyGroups.AsNoTracking().Where(group => group.Id == policyGroupId).Select(static group => group.Status)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (status is null)
        {
            return PolicyGroupRules.NotFound();
        }

        if (!await EmploymentMoves.LockAsync(context, employeeId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        return await scope.IncludesAsync(EmployeeId.From(employeeId), scopeFilter, cancellationToken).ConfigureAwait(false)
            ? status
            : Error.Forbidden(ErrorCodes.Forbidden, "El trabajador está fuera de tu alcance.");
    }

    /// <summary>The workers of a group on a day: a membership in force that day and a relation in force that day (its last day worked is inclusive).</summary>
    public static IQueryable<Guid> InForce(OrganizationDbContext context, Guid policyGroupId, DateOnly day) =>
        context.PolicyGroupMemberships.AsNoTracking()
            .Where(membership => membership.PolicyGroupId == policyGroupId
                && membership.ValidFrom <= day
                && (membership.ValidTo == null || membership.ValidTo > day))
            .Where(membership => context.Employments.Any(employment => employment.EmployeeId == membership.EmployeeId
                && employment.HireDate <= day
                && (employment.TerminationDate == null || employment.TerminationDate >= day)))
            .Select(static membership => membership.EmployeeId)
            .Distinct();

    public static async Task<PolicyGroupMemberView> ViewAsync(OrganizationDbContext context, PolicyGroupMembership membership, CancellationToken cancellationToken)
    {
        var name = await context.Employees.AsNoTracking().Where(row => row.Id == membership.EmployeeId).Select(static row => row.DisplayName)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        return new PolicyGroupMemberView(
            membership.EmployeeId, name, EmployeeRules.Text(membership.ValidFrom), membership.ValidTo is { } end ? EmployeeRules.Text(end) : null);
    }
}
