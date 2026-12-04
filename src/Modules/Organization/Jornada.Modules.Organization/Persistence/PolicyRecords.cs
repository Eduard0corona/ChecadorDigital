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
