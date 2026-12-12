namespace Jornada.Modules.Organization.Policies;

/// <summary>A group of policies as the administrator writes it (RF-ADM-012, RN-220).</summary>
/// <param name="Name">A name unique in the tenant, 1 to 200 characters ("Vendedores", "Planta turno C").</param>
/// <param name="Priority">
/// 0 to 1000: between two groups of a worker that set the same key, the higher wins (RN-220). A tie is resolved by the lower id and flagged as ambiguous.
/// </param>
/// <param name="MembershipMode"><c>Manual</c>, also when absent: the members are added one by one. The membership by rule (<c>Rule</c>) does not exist yet.</param>
internal sealed record PolicyGroupDraft(string? Name, int? Priority, string? MembershipMode = null);

/// <summary>A group of policies of the tenant.</summary>
/// <param name="Id">Its id, the <c>scopeId</c> of the values it sets.</param>
/// <param name="Name">Its name.</param>
/// <param name="Priority">Its priority against the other groups of a worker.</param>
/// <param name="MembershipMode"><c>Manual</c>.</param>
/// <param name="Status"><c>Active</c>.</param>
/// <param name="Etag">Its version, for If-Match.</param>
internal sealed record PolicyGroupView(Guid Id, string Name, int Priority, string MembershipMode, string Status, string Etag);

/// <summary>A page of the groups of policies, by name (07 §1.5).</summary>
/// <param name="Items">The groups.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record PolicyGroupPage(IReadOnlyList<PolicyGroupView> Items, string? NextCursor);

/// <summary>A worker who enters a group of policies.</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="ValidFrom">The first day in the group, ISO (<c>yyyy-MM-dd</c>).</param>
internal sealed record PolicyGroupMemberDraft(Guid? EmployeeId, string? ValidFrom);

/// <summary>The end of the membership in force of a worker in a group of policies.</summary>
/// <param name="ValidTo">The first day out of the group, ISO (<c>yyyy-MM-dd</c>).</param>
internal sealed record PolicyGroupMemberEnd(string? ValidTo);

/// <summary>A membership of a worker in a group of policies.</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="DisplayName">Their name to show.</param>
/// <param name="ValidFrom">The first day in the group.</param>
/// <param name="ValidTo">The first day out of the group, or null while it lasts.</param>
internal sealed record PolicyGroupMemberView(Guid EmployeeId, string DisplayName, string ValidFrom, string? ValidTo);

/// <summary>A page of the memberships of a group of policies, by the name of the worker (07 §1.5).</summary>
/// <param name="Items">The memberships.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record PolicyGroupMemberPage(IReadOnlyList<PolicyGroupMemberView> Items, string? NextCursor);

/// <summary>The day of a change whose impact is asked (RF-ADM-012 CA1).</summary>
/// <param name="Date">The first day the change applies, ISO (<c>yyyy-MM-dd</c>).</param>
internal sealed record PolicyGroupImpactDraft(string? Date);

/// <summary>How many workers a change of a group reaches on a day (RF-ADM-012 CA1: "afecta a 1,240 trabajadores").</summary>
/// <param name="PolicyGroupId">The group.</param>
/// <param name="Date">The day.</param>
/// <param name="Employees">The members in force that day with a relation in force that day.</param>
internal sealed record PolicyGroupImpactView(Guid PolicyGroupId, string Date, int Employees);
