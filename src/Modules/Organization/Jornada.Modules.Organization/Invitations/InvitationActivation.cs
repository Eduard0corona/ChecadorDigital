using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Access;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Domain.Invitations;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Organization.Invitations;

/// <summary>
/// What an activation changes in the organization (RF-ADM-008, 07 §5.2; BLK-F1-009 part 9d-4), from <see cref="MembershipActivatedV1"/>: the open
/// invitation of the worker becomes <c>Activated</c> at the moment of the redemption, and the account gets the role <c>Employee</c> with scope
/// <c>Self</c> from today, unless it already has one in force. The worker runs it inside the tenant of the message, once per message (the inbox).
/// </summary>
/// <param name="User">The account that was created.</param>
/// <param name="Employee">The worker of the code.</param>
/// <param name="ActivatedAt">When the code was redeemed.</param>
internal sealed record RecordActivationCommand(UserId User, EmployeeId Employee, Instant ActivatedAt) : ICommand<RecordedActivation>;

/// <summary>What the activation changed.</summary>
/// <param name="InvitationId">The invitation that became <c>Activated</c>, or null when the worker had no open one.</param>
/// <param name="AssignmentId">The new assignment of the role <c>Employee</c>, or null when the account already had one in force.</param>
internal sealed record RecordedActivation(Guid? InvitationId, Guid? AssignmentId);

/// <summary>Consumes <see cref="MembershipActivatedV1"/> with <see cref="RecordActivationCommand"/>; a failure throws, and the delivery is retried.</summary>
internal sealed class MembershipActivatedConsumer(IDispatcher dispatcher) : IIntegrationEventConsumer<MembershipActivatedV1>
{
    public async Task HandleAsync(MembershipActivatedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        var result = await dispatcher.Send(new RecordActivationCommand(integrationEvent.UserId, integrationEvent.EmployeeId, context.OccurredAt), cancellationToken)
            .ConfigureAwait(false);
        if (result.IsFailure)
        {
            // The code only, never the message: it may name a person (05 §3.5, PRV-002).
            throw new InvalidOperationException($"The activation could not be recorded in the organization ({result.Error.Code}).");
        }
    }
}

/// <summary>
/// Records an activation under the lock of the roles of the tenant (<see cref="RoleAssignmentRules.LockAsync"/>): the invitation and the role commit together
/// with the inbox record of the message.
/// </summary>
/// <remarks>
/// SUPUESTO: the role is granted by whoever sent the invitation last (its human resources), or by the account itself when the worker had none; the rows
/// it touches are stamped with the account, whose activation changed them. Nobody checks the membership again: the identity host published the message
/// in the transaction that created it, active and linked to the worker.
/// </remarks>
internal sealed class RecordActivationHandler(OrganizationDbContext context, IAuditTrail audit, ITenantContext tenantContext, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<RecordActivationCommand, RecordedActivation>
{
    private static readonly string Employee = Roles.Employee.Code;

    private static readonly string Self = nameof(AssignmentScope.Self);

    private static readonly string Sent = nameof(InvitationStatus.Sent);

    public async Task<Result<RecordedActivation>> Handle(RecordActivationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await RoleAssignmentRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false) is { } busy)
        {
            return busy;
        }

        var now = timeProvider.GetUtcNow();
        var invitation = await context.Invitations
            .Where(row => row.EmployeeId == command.Employee.Value && row.Status == Sent)
            .OrderByDescending(static row => row.SentAtUtc)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var grantedBy = invitation is null ? command.User : invitation.UpdatedByUserId ?? invitation.CreatedByUserId ?? command.User;
        (Invitation Row, List<AuditChange> Changes)? activated = null;
        if (invitation is not null)
        {
            invitation.Status = nameof(InvitationStatus.Activated);
            invitation.ActivatedAtUtc = command.ActivatedAt.ToDateTimeUtc();
            StructureWrites.Stamp(context, invitation, command.User, timeProvider);
            activated = (invitation, OrganizationAudit.Invitation.Changes(context.Entry(invitation)));
        }

        var today = RoleAssignmentRules.Today(clock);
        var inForce = await context.RoleAssignments.AnyAsync(
            row => row.UserId == command.User && row.Role == Employee && row.ScopeType == Self && row.RevokedAtUtc == null && (row.ValidTo == null || row.ValidTo >= today),
            cancellationToken).ConfigureAwait(false);
        (RoleAssignment Row, List<AuditChange> Changes)? granted = null;
        if (!inForce)
        {
            var assignment = new RoleAssignment
            {
                Id = Guid.CreateVersion7(now),
                UserId = command.User,
                Role = Employee,
                ScopeType = Self,
                ValidFrom = today,
                GrantedByUserId = grantedBy,
                CreatedAtUtc = now.UtcDateTime,
                CreatedByUserId = command.User,
            };
            context.RoleAssignments.Add(assignment);
            granted = (assignment, OrganizationAudit.RoleAssignment.Changes(context.Entry(assignment)));
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (activated is { } invitationChange)
        {
            await audit.RecordAsync(
                OrganizationAudit.Actions.InvitationActivated, OrganizationAudit.Entities.Invitation, invitationChange.Row.Id, invitationChange.Changes, cancellationToken)
                .ConfigureAwait(false);
        }

        if (granted is { } roleChange)
        {
            await audit.RecordAsync(
                OrganizationAudit.Actions.RoleGranted, OrganizationAudit.Entities.RoleAssignment, roleChange.Row.Id, roleChange.Changes, cancellationToken)
                .ConfigureAwait(false);
        }

        return new RecordedActivation(activated?.Row.Id, granted?.Row.Id);
    }
}
