using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Employees.EmployeeVocabulary;

namespace Jornada.Modules.Organization.Employees;

/// <summary>A worker enters a team from a day (RF-ADM-005, D38): they can be in several teams at once, never twice in the same one.</summary>
/// <param name="Author">Who registers it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="TeamId">The team.</param>
/// <param name="Draft">The worker and the first day.</param>
internal sealed record AddTeamMemberCommand(UserId Author, EmployeeScope Scope, Guid TeamId, TeamMemberDraft Draft) : ICommand<TeamMemberView>;

/// <summary>A worker leaves a team from a day: the membership in force ends, and its history stays.</summary>
/// <param name="Author">Who registers it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="TeamId">The team.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="Draft">The first day out of the team.</param>
internal sealed record EndTeamMemberCommand(UserId Author, EmployeeScope Scope, Guid TeamId, Guid EmployeeId, TeamMemberEnd Draft) : ICommand<TeamMemberView>;

/// <summary>The memberships of a team, past and in force, of the workers in the scope of the caller, by name and by pages of a cursor.</summary>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="TeamId">The team.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListTeamMembersQuery(EmployeeScope Scope, Guid TeamId, int? Limit, string? Cursor) : IQuery<TeamMemberPage>;

internal sealed class AddTeamMemberValidator : IValidator<AddTeamMemberCommand>
{
    public IReadOnlyList<Error> Validate(AddTeamMemberCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Draft is not { } draft)
        {
            return [EmployerRules.Invalid("body", "Falta la membresía: el trabajador y el primer día en el equipo.")];
        }

        List<Error> errors = [];
        if (draft.EmployeeId is null)
        {
            errors.Add(EmployerRules.Invalid("employeeId", "Falta el trabajador."));
        }

        if (EmployeeRules.Date(draft.ValidFrom) is null)
        {
            errors.Add(EmployerRules.Invalid("validFrom", "El primer día en el equipo es una fecha ISO (aaaa-mm-dd)."));
        }

        return errors;
    }
}

internal sealed class EndTeamMemberValidator : IValidator<EndTeamMemberCommand>
{
    public IReadOnlyList<Error> Validate(EndTeamMemberCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return EmployeeRules.Date(instance.Draft?.ValidTo) is null
            ? [EmployerRules.Invalid("validTo", "El primer día fuera del equipo es una fecha ISO (aaaa-mm-dd).")]
            : [];
    }
}

internal sealed class ListTeamMembersValidator : IValidator<ListTeamMembersQuery>
{
    public IReadOnlyList<Error> Validate(ListTeamMembersQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(status: null, instance.Limit, instance.Cursor, ListTeamMembersHandler.Filters(instance));
    }
}

/// <summary>
/// Opens the membership of a worker in a team, under the lock of the worker (06 §1.4): the team exists and is active, the caller reaches the team and the
/// worker, the worker has no termination and works without interruption since the first day, and the pair has no membership open nor one that ends
/// after the new first day (history is never rewritten).
/// </summary>
internal sealed class AddTeamMemberHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<AddTeamMemberCommand, TeamMemberView>
{
    public async Task<Result<TeamMemberView>> Handle(AddTeamMemberCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var employeeId = command.Draft.EmployeeId!.Value;
        var from = EmployeeRules.Date(command.Draft.ValidFrom)!.Value.ToDateOnly();
        var team = await TeamMembers.CheckAsync(context, scopeFilter, command.Scope, command.TeamId, employeeId, cancellationToken).ConfigureAwait(false);
        if (team.IsFailure)
        {
            return team.Error!;
        }

        if (team.Value != StructureVocabulary.Active)
        {
            return Error.Conflict(StructureVocabulary.ReferenceInactive, "El equipo está inactivo: nadie nuevo entra a él.");
        }

        var employment = await EmploymentMoves.LastEmploymentAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (employment.TerminationDate is { } ended)
        {
            return Error.Conflict(
                InvalidStateTransition, $"El trabajador está dado de baja (su último día laborado es el {EmployeeRules.Text(ended)}): no entra a equipos.");
        }

        var since = await TeamMembers.WorkingSinceAsync(context, employeeId, cancellationToken).ConfigureAwait(false);
        if (from < since)
        {
            return Error.Conflict(
                EffectiveDateConflict, $"El trabajador trabaja sin interrupción desde el {EmployeeRules.Text(since)}: la membresía empieza ese día o después.");
        }

        var history = await context.TeamMemberships.AsNoTracking()
            .Where(row => row.TeamId == command.TeamId && row.EmployeeId == employeeId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (history.Find(static row => row.ValidTo is null) is { } open)
        {
            return Error.Conflict(
                InvalidStateTransition, $"El trabajador ya está en el equipo desde el {EmployeeRules.Text(open.ValidFrom)}: termina esa membresía antes de abrir otra.");
        }

        if (history.Where(row => row.ValidTo > from).Select(static row => row.ValidTo!.Value).DefaultIfEmpty().Max() is var until && until > from)
        {
            return Error.Conflict(
                EffectiveDateConflict,
                $"El trabajador estuvo en el equipo hasta el {EmployeeRules.Text(until.AddDays(-1))}: la nueva membresía empieza el {EmployeeRules.Text(until)} o después.");
        }

        var membership = new TeamMembership
        {
            TeamId = command.TeamId,
            EmployeeId = employeeId,
            ValidFrom = from,
            CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.TeamMemberships.Add(membership);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (StructureWrites.IsDuplicateKey(exception))
        {
            // The lock of the worker serializes the changes of their memberships; the keys of the table are the second barrier.
            return Error.Conflict(InvalidStateTransition, "El trabajador ya está en el equipo.");
        }

        await changes.RecordAsync(audit, employeeId, OrganizationAudit.Actions.TeamMemberAdded, othersAction: null, cancellationToken).ConfigureAwait(false);

        return await TeamMembers.ViewAsync(context, membership, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Ends the open membership of a worker in a team on the first day out of it, after its first day; under the lock of the worker.</summary>
internal sealed class EndTeamMemberHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<EndTeamMemberCommand, TeamMemberView>
{
    public async Task<Result<TeamMemberView>> Handle(EndTeamMemberCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var to = EmployeeRules.Date(command.Draft.ValidTo)!.Value.ToDateOnly();
        var team = await TeamMembers.CheckAsync(context, scopeFilter, command.Scope, command.TeamId, command.EmployeeId, cancellationToken).ConfigureAwait(false);
        if (team.IsFailure)
        {
            return team.Error!;
        }

        var open = await context.TeamMemberships
            .SingleOrDefaultAsync(row => row.TeamId == command.TeamId && row.EmployeeId == command.EmployeeId && row.ValidTo == null, cancellationToken)
            .ConfigureAwait(false);
        if (open is null)
        {
            return Error.Conflict(InvalidStateTransition, "El trabajador no está en el equipo.");
        }

        if (to <= open.ValidFrom)
        {
            return Error.Conflict(
                EffectiveDateConflict,
                $"La membresía empieza el {EmployeeRules.Text(open.ValidFrom)}: el primer día fuera del equipo es el {EmployeeRules.Text(open.ValidFrom.AddDays(1))} o después.");
        }

        open.ValidTo = to;
        StructureWrites.Stamp(context, open, command.Author, timeProvider);
        var changes = new WorkerChanges();
        await changes.ReadAsync(context, cancellationToken: cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await changes.RecordAsync(audit, command.EmployeeId, OrganizationAudit.Actions.TeamMemberEnded, othersAction: null, cancellationToken).ConfigureAwait(false);
        return await TeamMembers.ViewAsync(context, open, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The memberships of a team by the name of the worker (family name, given names), then by worker and first day: one page reads the history of each
/// worker in order. Only the workers in the scope of the caller appear (07 §2.3); the team itself exists or the answer is 404.
/// </summary>
internal sealed class ListTeamMembersHandler(OrganizationDbContext context, IEmployeeScopeFilter scopeFilter) : IQueryHandler<ListTeamMembersQuery, TeamMemberPage>
{
    // Separates the family name, the given names and the first day in the cursor: no name holds a control character (the validator refuses them).
    private const char Separator = '\n';

    /// <summary>The filters of the list, as its cursor keeps them: the cursor of one team is not valid for another.</summary>
    public static string Filters(ListTeamMembersQuery query) => StructureQueries.Filters(("teamId", query.TeamId.ToString("D", CultureInfo.InvariantCulture)));

    public async Task<Result<TeamMemberPage>> Handle(ListTeamMembersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await context.Teams.AsNoTracking().AnyAsync(team => team.Id == query.TeamId, cancellationToken).ConfigureAwait(false))
        {
            return TeamRules.NotFound();
        }

        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var employees = context.Employees.AsNoTracking().WhereInScope(query.Scope, scopeFilter, static employee => EmployeeId.From(employee.Id));
        var rows = context.TeamMemberships.AsNoTracking()
            .Where(membership => membership.TeamId == query.TeamId)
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
        return new TeamMemberPage(
            [.. items.Select(static row => new TeamMemberView(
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

/// <summary>What the commands of the members and the leader of a team share.</summary>
internal static class TeamMembers
{
    /// <summary>
    /// The checks of a change of a membership before its dates: the team exists (404), the worker exists (404) and is locked until the end of the
    /// transaction, and the caller reaches both (403). A scope of a team never gains a worker by adding them: the worker must be in the scope already.
    /// The status of the team when they pass.
    /// </summary>
    public static async Task<Result<string>> CheckAsync(
        OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, EmployeeScope scope, Guid teamId, Guid employeeId, CancellationToken cancellationToken)
    {
        var status = await context.Teams.AsNoTracking().Where(team => team.Id == teamId).Select(static team => team.Status)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (status is null)
        {
            return TeamRules.NotFound();
        }

        if (!await EmploymentMoves.LockAsync(context, employeeId, cancellationToken).ConfigureAwait(false))
        {
            return EmployeeRules.NotFound();
        }

        return TeamRules.Reaches(scope, teamId) && await scope.IncludesAsync(EmployeeId.From(employeeId), scopeFilter, cancellationToken).ConfigureAwait(false)
            ? status
            : Error.Forbidden(ErrorCodes.Forbidden, "El equipo o el trabajador están fuera de tu alcance.");
    }

    /// <summary>
    /// Whether a worker can be the leader of a team: they exist (404), the caller reaches them (403) and they have no termination (409). Null when they
    /// can. SUPUESTO: the leader need not be a member of the team (06 does not ask it), and never replaces the direct manager of its members (D38).
    /// </summary>
    public static async Task<Error?> LeaderRefusalAsync(
        OrganizationDbContext context, IEmployeeScopeFilter scopeFilter, EmployeeScope scope, Guid leaderId, CancellationToken cancellationToken)
    {
        var ended = await context.Employments.AsNoTracking().Where(row => row.EmployeeId == leaderId).OrderByDescending(static row => row.HireDate)
            .Select(static row => new { row.TerminationDate }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (ended is null)
        {
            return Error.NotFound(ErrorCodes.NotFound, "El responsable del equipo no existe.");
        }

        if (!await scope.IncludesAsync(EmployeeId.From(leaderId), scopeFilter, cancellationToken).ConfigureAwait(false))
        {
            return Error.Forbidden(ErrorCodes.Forbidden, "El responsable del equipo está fuera de tu alcance.");
        }

        return ended.TerminationDate is { } last
            ? Error.Conflict(InvalidStateTransition, $"El responsable está dado de baja (su último día laborado es el {EmployeeRules.Text(last)}).")
            : null;
    }

    /// <summary>
    /// The first day the worker works without interruption until today: the hire date of their last relation, or of an earlier one a transfer to
    /// another employer closed (O-1 is no interruption: the person keeps working, under another employer). A termination is one; the days before it
    /// and the days until the rehire are no days of a member.
    /// </summary>
    public static async Task<DateOnly> WorkingSinceAsync(OrganizationDbContext context, Guid employeeId, CancellationToken cancellationToken)
    {
        var relations = await context.Employments.AsNoTracking().Where(row => row.EmployeeId == employeeId).OrderByDescending(static row => row.HireDate)
            .Select(static row => new { row.HireDate, row.TerminationReasonCode }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var since = relations[0].HireDate;
        foreach (var earlier in relations.Skip(1))
        {
            if (earlier.TerminationReasonCode != EmployeeVocabulary.EmployerTransfer)
            {
                break;
            }

            since = earlier.HireDate;
        }

        return since;
    }

    public static async Task<TeamMemberView> ViewAsync(OrganizationDbContext context, TeamMembership membership, CancellationToken cancellationToken)
    {
        var name = await context.Employees.AsNoTracking().Where(row => row.Id == membership.EmployeeId).Select(static row => row.DisplayName)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        return new TeamMemberView(
            membership.EmployeeId, name, EmployeeRules.Text(membership.ValidFrom), membership.ValidTo is { } end ? EmployeeRules.Text(end) : null);
    }
}
