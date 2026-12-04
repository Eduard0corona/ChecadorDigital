using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.VerificationRule</c> (06 ENT-VerificationRule, RF-VER-010, RN-141): a rule of verification of the tenant, assigned with the key
/// <c>Verification.rule_id</c> of the policies (BLK-F1-005 part 5d). Its id does not change when it is edited: each change raises <see cref="Version"/>, and
/// the audit log keeps every text it had.
/// </summary>
internal sealed class VerificationRule : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>1 when created; one more with each change saved.</summary>
    public int Version { get; set; }

    /// <summary>The rule as <c>VerificationRuleJson.Write</c> writes it: by work mode, with its channels and its groups of methods.</summary>
    public string ExpressionJson { get; set; } = "{}";

    /// <summary>Always <c>Flag</c>: a failed verification leaves the punch under review (D18, RF-VER-011 CA4).</summary>
    public string FailureAction { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.PolicyGroup</c> (06 ENT-PolicyGroup, RF-ADM-012, RN-220): a group of workers across the structure with policies in common. Between two
/// groups that set the same key, the higher <see cref="Priority"/> wins (RN-220); a tie is resolved by the lower id and flagged as ambiguous.
/// </summary>
internal sealed class PolicyGroup : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The higher, the stronger against another group of the same worker (RN-220).</summary>
    public int Priority { get; set; }

    /// <summary>Always <c>Manual</c> in BLK-F1-005: the members are added one by one. 06 also has <c>Rule</c>, which the block does not need.</summary>
    public string MembershipMode { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.PolicyGroupMembership</c> (06 ENT-PolicyGroup): a worker in a group from a day, like a membership of a team (D38). A worker can be in
/// several groups at once, never twice in the same one; the rows of a pair never overlap and history is never rewritten.
/// </summary>
internal sealed class PolicyGroupMembership : ITenantOwned, IAudited
{
    public TenantId TenantId { get; set; }

    public Guid PolicyGroupId { get; set; }

    public Guid EmployeeId { get; set; }

    /// <summary>The first day in the group (inclusive).</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day out of the group (exclusive), or null while it lasts.</summary>
    public DateOnly? ValidTo { get; set; }

    /// <summary>Always <c>Manual</c>, like <see cref="PolicyGroup.MembershipMode"/>.</summary>
    public string Source { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.PolicyValue</c> (06 ENT-PolicyValue, RN-220, RN-222): the value of one key of a policy at one level, from a day. The values of a key at
/// a level and a target are a series of versions <c>[ValidFrom, ValidTo)</c> without gaps or overlaps: saving a new one closes the one before it on its first
/// day, and nothing else of a row ever changes (<c>ContentImmutable</c>, only its end).
/// </summary>
internal sealed class PolicyValue : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The policy of the key (<c>Attendance</c>, <c>Verification</c>…).</summary>
    public string Policy { get; set; } = string.Empty;

    /// <summary>The name of the key inside its policy (<c>grace_in_minutes</c>).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary><c>Tenant</c>, <c>Employer</c>, <c>WorkSite</c>, <c>Team</c>, <c>PolicyGroup</c> or <c>Employee</c>.</summary>
    public string ScopeType { get; set; } = string.Empty;

    /// <summary>The employer, work site, team, group or worker; null for <c>Tenant</c>.</summary>
    public Guid? ScopeId { get; set; }

    /// <summary>The value, as the client sent it once checked against the kind of its key.</summary>
    public string ValueJson { get; set; } = "null";

    /// <summary>The first day it applies (inclusive).</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day it no longer applies (exclusive): the first day of the next version, or null while it is the last one.</summary>
    public DateOnly? ValidTo { get; set; }

    /// <summary>Why the administrator changed it (06: <c>nvarchar(400)</c>), shown in the history of the key.</summary>
    public string ChangeReason { get; set; } = string.Empty;

    /// <summary>Who accepted the legal warning of a value that needs it (<c>early_arrival_counts = false</c>, RN-071); null for the others.</summary>
    public UserId? LegalWarningAcceptedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
