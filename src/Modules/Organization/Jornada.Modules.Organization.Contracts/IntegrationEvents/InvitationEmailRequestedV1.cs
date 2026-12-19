using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Contracts.IntegrationEvents;

/// <summary>
/// Human resources asked to invite a worker by e-mail, or to send their invitation by e-mail again (RF-ADM-008, D58; BLK-F1-009 part 9e:
/// <c>POST /employees/{employeeId}/invitations</c> and <c>POST /invitations/resend</c>). Organization consumes it in the worker, which issues the code and
/// sends the e-mail in one job: the code exists in clear only there, never in this event, the outbox or a stored response. Only ids (05 §3.5); when it was
/// asked travels in the envelope (<c>OccurredAt</c>), and a later sending of the same invitation supersedes it.
/// </summary>
/// <remarks>SUPUESTO: not in the catalog of 07 §5.2, which lists the events between modules; this one stays inside Organization (proposed in the note).</remarks>
/// <param name="EmployeeId">The worker to invite.</param>
/// <param name="RequestedBy">Who asked: their invitation is stamped with them, and whoever activates gets the role <c>Employee</c> from them.</param>
public sealed record InvitationEmailRequestedV1(EmployeeId EmployeeId, UserId RequestedBy);
