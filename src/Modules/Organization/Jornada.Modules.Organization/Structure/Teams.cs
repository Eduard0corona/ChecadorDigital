using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using static Jornada.Modules.Organization.Structure.StructureVocabulary;

namespace Jornada.Modules.Organization.Structure;

/// <summary>A new team, active, with its leader if any (RF-ADM-005); its members enter through <c>/teams/{id}/members</c>.</summary>
/// <param name="Author">Who creates it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="Draft">Its data.</param>
internal sealed record CreateTeamCommand(UserId Author, EmployeeScope Scope, TeamDraft Draft) : ICommand<TeamView>;

/// <summary>Replaces the data of a team if it has not changed since the read of <paramref name="IfMatch"/>.</summary>
/// <param name="Author">Who changes it.</param>
/// <param name="Scope">The organizational scope of the caller with <c>Organization.Manage</c>.</param>
/// <param name="TeamId">The team.</param>
/// <param name="IfMatch">The ETag of the read the change is based on.</param>
/// <param name="Draft">Its new data.</param>
internal sealed record UpdateTeamCommand(UserId Author, EmployeeScope Scope, Guid TeamId, string? IfMatch, TeamDraft Draft) : ICommand<TeamView>;

/// <summary>One team.</summary>
/// <param name="TeamId">The team.</param>
internal sealed record GetTeamQuery(Guid TeamId) : IQuery<TeamView>;

/// <summary>The teams of the tenant by name, by pages of a cursor.</summary>
/// <param name="Status"><c>Active</c> or <c>Inactive</c>; both when absent.</param>
/// <param name="Limit">The size of the page: 1 to 200, 50 by default.</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListTeamsQuery(string? Status, int? Limit, string? Cursor) : IQuery<TeamPage>;

/// <summary>The shape of a team and the scope over it; never the values in the messages.</summary>
internal static class TeamRules
{
    public static List<Error> Errors(TeamDraft? draft)
    {
        if (draft is null)
        {
            return [EmployerRules.Invalid("body", "Falta el equipo.")];
        }

        List<Error> errors = [];
        EmployerRules.Text(errors, "name", draft.Name, NameMaxLength, "El nombre", required: true);
        return errors;
    }

    /// <summary>
    /// Whether the organizational scope of the caller reaches a team (07 §2.3, <c>O</c>): the whole tenant or the team itself. A team crosses the tree,
    /// the employers and the work sites, so none of them reaches it; and a new team needs the whole tenant.
    /// </summary>
    public static bool Reaches(EmployeeScope scope, Guid teamId) =>
        scope.IsWholeTenant || scope.Units.Contains(new OrganizationUnit(AssignmentScope.Team, teamId));

    public static Error NotFound() => Error.NotFound(ErrorCodes.NotFound, "El equipo no existe.");

    public static Error OutOfScope() => Error.Forbidden(ErrorCodes.Forbidden, "El equipo está fuera de tu alcance: puedes consultarlo, no cambiarlo.");
}

internal sealed class CreateTeamValidator : IValidator<CreateTeamCommand>
{
    public IReadOnlyList<Error> Validate(CreateTeamCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return TeamRules.Errors(instance.Draft);
    }
}

internal sealed class UpdateTeamValidator : IValidator<UpdateTeamCommand>
{
    public IReadOnlyList<Error> Validate(UpdateTeamCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return TeamRules.Errors(instance.Draft);
    }
}

internal sealed class ListTeamsValidator : IValidator<ListTeamsQuery>
{
    public IReadOnlyList<Error> Validate(ListTeamsQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return StructureQueries.PageErrors(instance.Status, instance.Limit, instance.Cursor, ListTeamsHandler.Filters(instance));
    }
}

/// <summary>Writes the team. SUPUESTO: only a scope over the whole tenant creates teams; a scoped human resources changes the teams of its scope.</summary>
internal sealed class CreateTeamHandler(OrganizationDbContext context, IAuditTrail audit, IEmployeeScopeFilter scopeFilter, TimeProvider timeProvider)
    : ICommandHandler<CreateTeamCommand, TeamView>
{
    public async Task<Result<TeamView>> Handle(CreateTeamCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.Scope.IsWholeTenant)
        {
            return TeamRules.OutOfScope();
        }

        if (command.Draft.LeaderEmployeeId is { } leader
            && await TeamMembers.LeaderRefusalAsync(context, scopeFilter, command.Scope, leader, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var now = timeProvider.GetUtcNow();
        var team = new Team
        {
            Id = Guid.CreateVersion7(now),
            Name = command.Draft.Name!,
            LeaderEmployeeId = command.Draft.LeaderEmployeeId,
            Status = Active,
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.Teams.Add(team);
        var changes = OrganizationAudit.Team.Changes(context.Entry(team));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(OrganizationAudit.Actions.TeamCreated, OrganizationAudit.Entities.Team, team.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Team(team);
    }
}

/// <summary>
/// Replaces the data of the team on the version the client read (412 otherwise); a scope that reaches the team. A new leader passes the checks of a
/// leader; the one it already has stays even after a termination, so a <c>PUT</c> that repeats the data never fails on it.
/// </summary>
internal sealed class UpdateTeamHandler(OrganizationDbContext context, IAuditTrail audit, IEmployeeScopeFilter scopeFilter, TimeProvider timeProvider)
    : ICommandHandler<UpdateTeamCommand, TeamView>
{
    public async Task<Result<TeamView>> Handle(UpdateTeamCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var team = await context.Teams.SingleOrDefaultAsync(row => row.Id == command.TeamId, cancellationToken).ConfigureAwait(false);
        if (team is null)
        {
            return TeamRules.NotFound();
        }

        if (!TeamRules.Reaches(command.Scope, team.Id))
        {
            return TeamRules.OutOfScope();
        }

        if (StructureWrites.Expect(team, command.IfMatch) is { } stale)
        {
            return stale;
        }

        if (command.Draft.LeaderEmployeeId is { } leader
            && leader != team.LeaderEmployeeId
            && await TeamMembers.LeaderRefusalAsync(context, scopeFilter, command.Scope, leader, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        team.Name = command.Draft.Name!;
        team.LeaderEmployeeId = command.Draft.LeaderEmployeeId;
        StructureWrites.Stamp(context, team, command.Author, timeProvider);
        var changes = OrganizationAudit.Team.Changes(context.Entry(team));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StructureWrites.Stale();
        }

        await audit.RecordAsync(OrganizationAudit.Actions.TeamUpdated, OrganizationAudit.Entities.Team, team.Id, changes, cancellationToken).ConfigureAwait(false);
        return StructureViews.Team(team);
    }
}

internal sealed class GetTeamHandler(OrganizationDbContext context) : IQueryHandler<GetTeamQuery, TeamView>
{
    public async Task<Result<TeamView>> Handle(GetTeamQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var team = await context.Teams.AsNoTracking().SingleOrDefaultAsync(row => row.Id == query.TeamId, cancellationToken).ConfigureAwait(false);
        return team is null ? TeamRules.NotFound() : StructureViews.Team(team);
    }
}

internal sealed class ListTeamsHandler(OrganizationDbContext context) : IQueryHandler<ListTeamsQuery, TeamPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListTeamsQuery query) => StructureQueries.Filters(("status", query.Status));

    public async Task<Result<TeamPage>> Handle(ListTeamsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var filters = Filters(query);
        var teams = context.Teams.AsNoTracking();
        if (query.Status is { } status)
        {
            teams = teams.Where(team => team.Status == status);
        }

        if (NameCursor.Decode(query.Cursor, filters) is { } after)
        {
            teams = teams.Where(team => team.Name.CompareTo(after.Name) > 0 || (team.Name == after.Name && team.Id > after.Id));
        }

        var page = await teams
            .OrderBy(static team => team.Name)
            .ThenBy(static team => team.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].Name, items[^1].Id).Encode(filters) : null;
        return new TeamPage([.. items.Select(StructureViews.Team)], next);
    }
}
