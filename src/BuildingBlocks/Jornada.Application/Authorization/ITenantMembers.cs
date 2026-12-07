using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>
/// The people of the tenant of the current scope (06 ENT-TenantMembership, schema <c>identity</c>): a role is assigned only to one of them (RF-ADM-011),
/// and their employee record is the link between the person and the worker.
/// The schema belongs to the identity, so a module asks through this port and never maps it (05 §3.2).
/// </summary>
public interface ITenantMembers
{
    /// <summary>The state of the membership of the person in the tenant; <see cref="TenantMemberStatus.None"/> when they never belonged to it.</summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken);

    /// <summary>
    /// The employee record of the person in the tenant (the link of their membership, set by the activation of RF-ADM-008), only while the membership is
    /// <see cref="TenantMemberStatus.Active"/>: null for a person without one, or whose membership is invited, suspended or revoked. It gives the person
    /// their own records and, as direct manager, their team (05 §4.6).
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken);

    /// <summary>
    /// The person in the tenant as the administrator of its roles sees them (UX-098): their name, the state of their membership, their employee record and
    /// whether their account has a second factor; null when they never belonged to the tenant.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<TenantMember?> FindAsync(UserId user, CancellationToken cancellationToken);

    /// <summary>
    /// The people of <paramref name="users"/> who belong to the tenant, by id, as <see cref="FindAsync"/> finds each one; one who never belonged to it is not
    /// in the answer. An implementation over a store reads them all at once (a page of a list names up to 200 people); this default asks for each one.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    async ValueTask<IReadOnlyDictionary<UserId, TenantMember>> FindManyAsync(IReadOnlyCollection<UserId> users, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(users);
        var found = new Dictionary<UserId, TenantMember>();
        foreach (var user in users.Distinct())
        {
            if (await FindAsync(user, cancellationToken).ConfigureAwait(false) is { } member)
            {
                found[user] = member;
            }
        }

        return found;
    }

    /// <summary>
    /// The people of the tenant by name, then by id (a stable order for a cursor), from the one after <see cref="TenantMemberQuery.After"/>; at most
    /// <see cref="TenantMemberQuery.Take"/> of them.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<IReadOnlyList<TenantMember>> ListAsync(TenantMemberQuery query, CancellationToken cancellationToken);
}

/// <summary>A person of the tenant (UX-098). Their name is personal data: it goes to the administrator of the roles, never to a log or an event.</summary>
/// <param name="User">The person.</param>
/// <param name="DisplayName">The name shown in the UI.</param>
/// <param name="Status">The state of their membership in the tenant (never <see cref="TenantMemberStatus.None"/>).</param>
/// <param name="HasMfa">Whether their account has a second factor: an authenticator app or a passkey (05 §8.3).</param>
/// <param name="Employee">Their employee record in the tenant, linked by the activation (RF-ADM-008), whatever the state of the membership.</param>
public sealed record TenantMember(UserId User, string DisplayName, TenantMemberStatus Status, bool HasMfa, EmployeeId? Employee);

/// <summary>A page of the people of the tenant.</summary>
/// <param name="Search">The start of the name or of one of its words; null for everyone.</param>
/// <param name="Status">Only the people whose membership is in this state; null for every state.</param>
/// <param name="After">The name and the id of the last person of the previous page; null for the first page.</param>
/// <param name="Take">How many people at most.</param>
public sealed record TenantMemberQuery(string? Search, TenantMemberStatus? Status, (string Name, UserId User)? After, int Take);

/// <summary>The state of the membership of a person in a tenant (06 §3.2).</summary>
public enum TenantMemberStatus
{
    /// <summary>The person never belonged to the tenant (or belongs to another one only).</summary>
    None,

    /// <summary>Invited, not activated yet.</summary>
    Invited,

    /// <summary>Can sign in to the tenant.</summary>
    Active,

    /// <summary>Temporarily without access.</summary>
    Suspended,

    /// <summary>Without access for good; their history in the tenant stays.</summary>
    Revoked,
}
