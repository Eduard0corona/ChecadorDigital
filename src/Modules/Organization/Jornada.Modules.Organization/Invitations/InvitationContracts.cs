namespace Jornada.Modules.Organization.Invitations;

/// <summary>The workers whose activation codes human resources print (<c>POST /invitations/print</c>, RF-ADM-008, 05 §8.4).</summary>
/// <param name="EmployeeIds">The workers, 1 to 100, without repeats.</param>
internal sealed record PrintInvitationsDraft(IReadOnlyList<Guid>? EmployeeIds);

/// <summary>
/// The sheet of one worker: who it is for, the code to type with its number, the content of its QR and the end of its 7 days. The code is a secret of the
/// worker: it travels only in this response, never in a log, an event or a stored response.
/// </summary>
/// <param name="InvitationId">The invitation it belongs to.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="DisplayName">The name of the worker, so human resources hand each sheet to its person.</param>
/// <param name="EmployeeNumber">Their employee number in force, which they type with the code.</param>
/// <param name="Code">The code as printed, in two groups of four (<c>K7M2-QX9P</c>).</param>
/// <param name="QrPayload">The content of the QR that the app scans: <c>JACT1:{code}:{employeeNumber}</c>.</param>
/// <param name="ExpiresAt">The end of its 7 days (RFC 3339 UTC).</param>
internal sealed record PrintedInvitation(
    Guid InvitationId, Guid EmployeeId, string DisplayName, string EmployeeNumber, string Code, string QrPayload, string ExpiresAt)
{
    /// <inheritdoc />
    public override string ToString() => $"{nameof(PrintedInvitation)} {{ InvitationId = {InvitationId}, EmployeeId = {EmployeeId} }}";
}

/// <summary>The sheets of the workers, in the order they were asked for.</summary>
/// <param name="Items">One per worker.</param>
internal sealed record PrintedInvitations(IReadOnlyList<PrintedInvitation> Items);

/// <summary>An invitation as human resources follow it (RF-ADM-008: invited, active, without activating after N days). Never its code.</summary>
/// <param name="Id">The invitation.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="DisplayName">The name of the worker.</param>
/// <param name="Channel"><c>Email</c>, <c>Sms</c> or <c>Printed</c>.</param>
/// <param name="Status"><c>Sent</c>, <c>Activated</c>, <c>Expired</c> or <c>Revoked</c>; a sent invitation whose code expired reads <c>Expired</c>.</param>
/// <param name="SentAt">When it was last sent or printed (RFC 3339 UTC).</param>
/// <param name="ExpiresAt">The end of the 7 days of its code (RFC 3339 UTC).</param>
/// <param name="ActivatedAt">When the worker activated their account, or null.</param>
/// <param name="ReminderCount">How many times it was sent or printed again.</param>
internal sealed record InvitationView(
    Guid Id, Guid EmployeeId, string DisplayName, string Channel, string Status, string SentAt, string ExpiresAt, string? ActivatedAt, int ReminderCount);

/// <summary>A page of invitations (07 §1.5).</summary>
/// <param name="Items">The invitations of the page, the oldest sending first, then by id.</param>
/// <param name="NextCursor">The cursor of the next page, or null on the last one.</param>
internal sealed record InvitationPage(IReadOnlyList<InvitationView> Items, string? NextCursor);

/// <summary>How to invite a worker (<c>POST /employees/{employeeId}/invitations</c>, RF-ADM-008; BLK-F1-009 part 9e).</summary>
/// <param name="Channel"><c>Email</c> (D58) or <c>Sms</c>, which is not available yet (422 <c>InvitationChannelUnavailable</c>, part 9k).</param>
internal sealed record InviteEmployeeDraft(string? Channel);

/// <summary>The invitations human resources send by e-mail again (<c>POST /invitations/resend</c>, RF-ADM-008 CA2).</summary>
/// <param name="InvitationIds">The invitations, 1 to 100, without repeats, each open and by e-mail.</param>
internal sealed record ResendInvitationsDraft(IReadOnlyList<Guid>? InvitationIds);

/// <summary>
/// The workers whose invitation goes out (202): the worker host issues each code and sends it, so the response carries no code and can be kept with its
/// <c>Idempotency-Key</c> (07 §1.4). <c>GET /invitations</c> shows each invitation once it was sent.
/// </summary>
/// <param name="Channel">The channel: <c>Email</c>.</param>
/// <param name="EmployeeIds">The workers, in the order asked, without repeats.</param>
internal sealed record RequestedInvitations(string Channel, IReadOnlyList<Guid> EmployeeIds);
