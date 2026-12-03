namespace Jornada.Modules.Organization.Access;

/// <summary>The codes of the errors of the roles of the people (07 §1.3) and the states of an assignment.</summary>
internal static class AccessVocabulary
{
    /// <summary>Another change of the roles of the tenant holds its lock (409). SUPUESTO: proposed for 07 §1.3, like <c>ManagerTreeBusy</c>.</summary>
    public const string RoleAssignmentsBusy = "RoleAssignmentsBusy";

    /// <summary>The assignment starts after today.</summary>
    public const string Scheduled = "Scheduled";

    /// <summary>The assignment counts today.</summary>
    public const string Active = "Active";

    /// <summary>Its last day already passed.</summary>
    public const string Ended = "Ended";

    /// <summary>It was revoked: it gives nothing, whatever its dates say.</summary>
    public const string Revoked = "Revoked";
}

/// <summary>A role to assign to a person of the tenant (<c>POST /role-assignments</c>, RF-ADM-011).</summary>
/// <param name="UserId">The person (a member of the tenant).</param>
/// <param name="Role">The code of the role (06 ENT-Role), one a tenant grants: neither derived nor of the platform or of the kiosk.</param>
/// <param name="ScopeType">The scope: <c>Tenant</c>, <c>Employer</c>, <c>WorkSite</c>, <c>Department</c>, <c>Team</c> or <c>Self</c>, as the role allows.</param>
/// <param name="ScopeId">The unit of the scope; none for <c>Tenant</c> and <c>Self</c>.</param>
/// <param name="ValidFrom">The first day (ISO date, today or after); today when absent.</param>
/// <param name="ValidTo">The last day, inclusive (ISO date); required for the auditor.</param>
internal sealed record RoleAssignmentDraft(Guid? UserId, string? Role, string? ScopeType, Guid? ScopeId, string? ValidFrom, string? ValidTo);

/// <summary>An assignment of a role.</summary>
/// <param name="Id">The assignment.</param>
/// <param name="UserId">The person.</param>
/// <param name="Role">The code of the role.</param>
/// <param name="ScopeType">The scope.</param>
/// <param name="ScopeId">The unit of the scope, when it has one.</param>
/// <param name="ValidFrom">The first day (ISO date).</param>
/// <param name="ValidTo">The last day, inclusive (ISO date), or null without end.</param>
/// <param name="Status"><c>Scheduled</c>, <c>Active</c>, <c>Ended</c> or <c>Revoked</c>, today in the zone of the validity of the roles.</param>
/// <param name="GrantedByUserId">Who assigned it.</param>
/// <param name="RevokedAt">When it was revoked (RFC 3339 UTC), or null.</param>
/// <param name="RevokedByUserId">Who revoked it, or null.</param>
internal sealed record RoleAssignmentView(
    Guid Id,
    Guid UserId,
    string Role,
    string ScopeType,
    Guid? ScopeId,
    string ValidFrom,
    string? ValidTo,
    string Status,
    Guid GrantedByUserId,
    string? RevokedAt,
    Guid? RevokedByUserId);

/// <summary>A page of assignments of roles (07 §1.5).</summary>
/// <param name="Items">The assignments of the page, by id (a stable order).</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record RoleAssignmentPage(IReadOnlyList<RoleAssignmentView> Items, string? NextCursor);
