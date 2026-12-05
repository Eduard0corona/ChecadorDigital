using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.Invitation</c> (06 ENT-Invitation, RF-ADM-008): what human resources follow of the invitation of a worker to activate their account,
/// by e-mail, SMS or a printed code. The code itself is a row of <c>identity.ActivationCode</c>, named by <see cref="ActivationCodeId"/> without a foreign
/// key: it lives in the schema of the identity host, which human resources never read. A worker has one open invitation at a time; sending it again
/// gives it a new code and counts a reminder.
/// </summary>
internal sealed class Invitation : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public Guid EmployeeId { get; set; }

    /// <summary><c>Email</c>, <c>Sms</c> or <c>Printed</c> (<see cref="Jornada.Infrastructure.Identity.ActivationChannel"/>).</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>The code of the invitation in <c>identity.ActivationCode</c>; a new sending replaces it.</summary>
    public Guid ActivationCodeId { get; set; }

    /// <summary>A value of <see cref="Domain.Invitations.InvitationStatus"/>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>When it was last sent or printed.</summary>
    public DateTime SentAtUtc { get; set; }

    /// <summary>The end of the 7 days of its code.</summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>When the worker activated their account, only in <c>Activated</c>.</summary>
    public DateTime? ActivatedAtUtc { get; set; }

    /// <summary>How many times it was sent again (RF-ADM-008 CA2: the reminders in batch).</summary>
    public short ReminderCount { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
