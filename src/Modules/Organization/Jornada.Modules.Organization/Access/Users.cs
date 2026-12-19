using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Access;

/// <summary>A person of the tenant as the administrator of the roles sees them (<c>GET /users</c>, UX-098, RF-ADM-011).</summary>
/// <param name="Id">The person (the <c>userId</c> of <c>/role-assignments</c>).</param>
/// <param name="DisplayName">The name shown in the UI.</param>
/// <param name="Status">The state of their membership: <c>Invited</c>, <c>Active</c>, <c>Suspended</c> or <c>Revoked</c>.</param>
/// <param name="HasMfa">Whether their account has a second factor (an authenticator app or a passkey, 05 §8.3).</param>
/// <param name="EmployeeId">Their employee record in the tenant, when the activation linked one (RF-ADM-008).</param>
/// <param name="Roles">
/// Their assignments of roles in force or still to come, by their first day (the chips of UX-098); those that ended or were revoked are only in
/// <c>/role-assignments</c>, for the review of accesses.
/// </param>
internal sealed record UserView(Guid Id, string DisplayName, string Status, bool HasMfa, Guid? EmployeeId, IReadOnlyList<RoleAssignmentView> Roles);

/// <summary>A page of the people of the tenant (07 §1.5).</summary>
/// <param name="Items">The people of the page, by name and then by id.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record UserPage(IReadOnlyList<UserView> Items, string? NextCursor);

/// <summary>The people of the tenant, by name (<c>GET /users</c>).</summary>
/// <param name="Search">The start of the name or of one of its words.</param>
/// <param name="Status">Only the people whose membership is in this state.</param>
/// <param name="Limit">The size of the page (1 to 200; 50 by default).</param>
/// <param name="Cursor">The <c>nextCursor</c> of the previous page.</param>
internal sealed record ListUsersQuery(string? Search, string? Status, int? Limit, string? Cursor) : IQuery<UserPage>;

/// <summary>A person of the tenant (<c>GET /users/{userId}</c>).</summary>
/// <param name="UserId">The person.</param>
internal sealed record GetUserQuery(Guid UserId) : IQuery<UserView>;

/// <summary>The states of a membership, as the API names them, and the view of a person.</summary>
internal static class UserViews
{
    /// <summary>The longest search: the name shown of an account (<c>identity.User.DisplayName</c>, nvarchar(200)).</summary>
    public const int SearchMaxLength = 200;

    private static readonly Dictionary<string, TenantMemberStatus> Statuses = new(StringComparer.Ordinal)
    {
        ["Invited"] = TenantMemberStatus.Invited,
        ["Active"] = TenantMemberStatus.Active,
        ["Suspended"] = TenantMemberStatus.Suspended,
        ["Revoked"] = TenantMemberStatus.Revoked,
    };

    /// <summary>The state a <c>status</c> filter names, or null when it names none.</summary>
    public static TenantMemberStatus? StatusOf(string? status) => status is not null && Statuses.TryGetValue(status, out var known) ? known : null;

    public static UserView View(TenantMember member, IReadOnlyList<RoleAssignmentView> roles) =>
        new(member.User.Value, member.DisplayName, member.Status.ToString(), member.HasMfa, member.Employee?.Value, roles);

    /// <summary>
    /// The assignments in force or still to come of each person, in one query for the page (row-level security keeps them to the tenant): not revoked,
    /// and without a last day or with one from today on.
    /// </summary>
    public static async Task<ILookup<UserId, RoleAssignmentView>> RolesAsync(
        OrganizationDbContext context, IClock clock, IReadOnlyList<UserId> users, CancellationToken cancellationToken)
    {
        if (users.Count == 0)
        {
            return Array.Empty<RoleAssignmentView>().ToLookup(static view => UserId.From(view.UserId));
        }

        var today = RoleAssignmentRules.Today(clock);
        var rows = await context.RoleAssignments.AsNoTracking()
            .Where(row => users.Contains(row.UserId) && row.RevokedAtUtc == null && (row.ValidTo == null || row.ValidTo >= today))
            .OrderBy(static row => row.ValidFrom)
            .ThenBy(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows.ToLookup(static row => row.UserId, row => RoleAssignmentRules.View(row, today));
    }
}

internal sealed class ListUsersValidator : IValidator<ListUsersQuery>
{
    public IReadOnlyList<Error> Validate(ListUsersQuery instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var errors = StructureQueries.PageErrors(status: null, instance.Limit, instance.Cursor, ListUsersHandler.Filters(instance));
        if (instance.Search is { } search
            && (search.Length is 0 or > UserViews.SearchMaxLength || search.Trim() != search || search.Any(char.IsControl)))
        {
            errors.Add(EmployerRules.Invalid("search", $"La búsqueda lleva de 1 a {UserViews.SearchMaxLength} caracteres, sin espacios al inicio ni al final."));
        }

        if (instance.Status is not null && UserViews.StatusOf(instance.Status) is null)
        {
            errors.Add(EmployerRules.Invalid("status", "El estado de una persona es Invited, Active, Suspended o Revoked."));
        }

        return errors;
    }
}

/// <summary>
/// The people of the tenant by name, then by id (a stable order for the cursor): the members of the tenant in every state, so that the review of accesses
/// still names someone who left. The schema <c>identity</c> has no row-level security (06 §4.2): the port filters by the tenant of the scope.
/// </summary>
internal sealed class ListUsersHandler(ITenantMembers members, OrganizationDbContext context, IClock clock) : IQueryHandler<ListUsersQuery, UserPage>
{
    /// <summary>The filters of the list, as its cursor keeps them.</summary>
    public static string Filters(ListUsersQuery query) => StructureQueries.Filters(("search", query.Search), ("status", query.Status));

    public async Task<Result<UserPage>> Handle(ListUsersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = query.Limit ?? NameCursor.DefaultLimit;
        var after = NameCursor.Decode(query.Cursor, Filters(query)) is { } cursor ? (cursor.Name, UserId.From(cursor.Id)) : ((string, UserId)?)null;
        var page = await members.ListAsync(new TenantMemberQuery(query.Search, UserViews.StatusOf(query.Status), after, limit + 1), cancellationToken)
            .ConfigureAwait(false);
        var items = page.Take(limit).ToList();
        var next = page.Count > limit ? new NameCursor(items[^1].DisplayName, items[^1].User.Value).Encode(Filters(query)) : null;
        var roles = await UserViews.RolesAsync(context, clock, [.. items.Select(static item => item.User)], cancellationToken).ConfigureAwait(false);
        return new UserPage([.. items.Select(item => UserViews.View(item, [.. roles[item.User]]))], next);
    }
}

/// <summary>A person of the tenant; 404 for one who never belonged to it (07 §2.4: an id of another tenant is not revealed).</summary>
internal sealed class GetUserHandler(ITenantMembers members, OrganizationDbContext context, IClock clock) : IQueryHandler<GetUserQuery, UserView>
{
    public async Task<Result<UserView>> Handle(GetUserQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // The empty UUID names no person, and UserId.From refuses it: the same 404 as one who never belonged to the tenant, never a 500.
        if (query.UserId == Guid.Empty || await members.FindAsync(UserId.From(query.UserId), cancellationToken).ConfigureAwait(false) is not { } member)
        {
            return RoleAssignmentRules.NotMember();
        }

        var roles = await UserViews.RolesAsync(context, clock, [member.User], cancellationToken).ConfigureAwait(false);
        return UserViews.View(member, [.. roles[member.User]]);
    }
}
